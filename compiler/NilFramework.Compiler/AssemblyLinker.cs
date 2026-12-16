// Merging of the application with the libraries it references. AotCompiler reads exactly one assembly and
// resolves every method, field and type through that assembly's metadata tables. When the command line passes
// --reference options, Program.cs calls AssemblyLinker.Link first; it checks that the set of inputs is complete
// and unambiguous, merges them into one DLL with ILRepack, and the compiler then runs on that DLL.
// The merged DLL is kept in a link directory together with a manifest, and reused while the inputs are unchanged.
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using ILRepacking;

namespace NilFramework.Compiler;

// Host-only normalization. The AOT backend keeps one canonical metadata space;
// no assembly loader, ILRepack or reflection is shipped in the firmware.
/// <summary>
/// Validates a closed set of managed assemblies and merges it into the single assembly the compiler reads.
/// </summary>
public static class AssemblyLinker
{
    /// <summary>
    /// What is recorded about one input assembly. The records are part of the cache key, of the link manifest
    /// and of the debug map, which is why they hold content hashes.
    /// </summary>
    /// <param name="Path">Full path of the DLL.</param>
    /// <param name="Identity">Full assembly name: simple name, version, culture and public key token.</param>
    /// <param name="Sha256">SHA-256 of the DLL file, lower-case hexadecimal.</param>
    /// <param name="PdbSha256">SHA-256 of the .pdb file next to the DLL, or null when there is none.</param>
    /// <param name="References">Full names of the assemblies this one references, in metadata order.</param>
    /// <param name="TypeCount">Number of rows in its TypeDef table.</param>
    public sealed record Input(
        string Path,
        string Identity,
        string Sha256,
        string? PdbSha256,
        string[] References,
        int TypeCount
    );

    /// <summary>Outcome of <see cref="Link"/>.</summary>
    /// <param name="AssemblyPath">Path of the merged DLL to compile.</param>
    /// <param name="ManifestPath">Path of the JSON manifest that describes the merged DLL.</param>
    /// <param name="Inputs">The assemblies that were merged, application first.</param>
    /// <param name="Cached">True when an existing merged DLL was still valid and ILRepack did not run.</param>
    public sealed record Result(string AssemblyPath, string ManifestPath, Input[] Inputs, bool Cached);

    /// <summary>An input assembly as loaded for the checks in <see cref="Link"/>.</summary>
    /// <param name="Input">The record that goes into the manifest.</param>
    /// <param name="Name">Simple assembly name; inputs are looked up by it.</param>
    /// <param name="Types">
    /// Full names of the types it defines, nested types as Outer/Inner, without the compiler-generated
    /// &lt;Module&gt; and &lt;PrivateImplementationDetails&gt; types that every assembly may have.
    /// </param>
    private sealed record Image(Input Input, string Name, string[] Types);

    /// <summary>
    /// True when the assembly carries System.Runtime.CompilerServices.ReferenceAssemblyAttribute, that is, it
    /// declares an API surface and has no method bodies to compile.
    /// </summary>
    private static bool IsReferenceAssembly(MetadataReader metadata) =>
        metadata
            .GetAssemblyDefinition()
            .GetCustomAttributes()
            .Any(attributeHandle =>
            {
                // An attribute is identified by its constructor. Find the type that declares the constructor:
                // a MethodDef when the attribute class is defined in this assembly, a MemberRef otherwise.
                var constructor = metadata.GetCustomAttribute(attributeHandle).Constructor;
                var owner =
                    constructor.Kind == HandleKind.MethodDefinition
                        ? metadata.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType()
                    : constructor.Kind == HandleKind.MemberReference
                        ? metadata.GetMemberReference((MemberReferenceHandle)constructor).Parent
                    : default(EntityHandle);
                // Namespace and name of that type, read from whichever table the handle points into.
                StringHandle namespaceHandle,
                    nameHandle;
                if (owner.Kind == HandleKind.TypeDefinition)
                {
                    var type = metadata.GetTypeDefinition((TypeDefinitionHandle)owner);
                    namespaceHandle = type.Namespace;
                    nameHandle = type.Name;
                }
                else if (owner.Kind == HandleKind.TypeReference)
                {
                    var type = metadata.GetTypeReference((TypeReferenceHandle)owner);
                    namespaceHandle = type.Namespace;
                    nameHandle = type.Name;
                }
                else
                    return false;
                return metadata.GetString(namespaceHandle) == "System.Runtime.CompilerServices"
                    && metadata.GetString(nameHandle) == "ReferenceAssemblyAttribute";
            });

    /// <summary>
    /// Throws when the file at <paramref name="path"/> is a reference assembly. The AotCompiler constructor
    /// calls this for the assembly it is about to compile, linked or not. A file without metadata, or a module
    /// that is not an assembly, passes this check.
    /// </summary>
    public static void RequireImplementation(string path)
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        if (pe.HasMetadata && pe.GetMetadataReader() is { IsAssembly: true } metadata && IsReferenceAssembly(metadata))
            throw new CompilationException(
                "Reference assembly cannot be an AOT implementation input: "
                    + path
                    + "; supply the matching lib/ implementation DLL"
            );
    }

    /// <summary>SHA-256 of the whole file, as lower-case hexadecimal.</summary>
    private static string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>
    /// Full name of a type definition: Namespace.Name for a top-level type, Outer/Inner for a nested one (the
    /// namespace then comes from the outermost type).
    /// </summary>
    /// <param name="reader">Metadata of the assembly that defines the type.</param>
    /// <param name="typeHandle">The type definition.</param>
    private static string TypeName(MetadataReader reader, TypeDefinitionHandle typeHandle)
    {
        var definition = reader.GetTypeDefinition(typeHandle);
        var enclosingType = definition.GetDeclaringType();
        return enclosingType.IsNil
            ? (reader.GetString(definition.Namespace) is { Length: > 0 } namespaceName ? namespaceName + "." : "")
                + reader.GetString(definition.Name)
            : TypeName(reader, enclosingType) + "/" + reader.GetString(definition.Name);
    }

    /// <summary>
    /// Formats an AssemblyRef row as a full assembly name, in the same form <c>AssemblyName.FullName</c> gives
    /// for an assembly file, so that a reference can be compared with an <see cref="Input.Identity"/>.
    /// </summary>
    /// <param name="reader">Metadata of the referencing assembly.</param>
    /// <param name="reference">The reference row.</param>
    private static string ReferenceName(MetadataReader reader, AssemblyReference reference)
    {
        var name = new AssemblyName
        {
            Name = reader.GetString(reference.Name),
            Version = reference.Version,
            CultureName = reader.GetString(reference.Culture),
        };
        // The blob is either the full public key or its 8-byte token; a flag of the row says which.
        byte[] keyBytes = reader.GetBlobBytes(reference.PublicKeyOrToken);
        if ((reference.Flags & AssemblyFlags.PublicKey) != 0)
            name.SetPublicKey(keyBytes);
        else
            name.SetPublicKeyToken(keyBytes);
        return name.FullName!;
    }

    /// <summary>
    /// Opens one input assembly, checks that it can be merged and collects what <see cref="Link"/> needs from
    /// it. The file is closed again before the method returns.
    /// </summary>
    private static Image Read(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata)
            throw new CompilationException($"Not a managed assembly: {path}");
        var metadata = pe.GetMetadataReader();
        if (!metadata.IsAssembly)
            throw new CompilationException("Netmodules are outside the library profile");
        if (IsReferenceAssembly(metadata))
            throw new CompilationException(
                "Reference assembly cannot be an AOT implementation input: "
                    + path
                    + "; supply the matching lib/ implementation DLL"
            );
        // A .pdb next to the DLL must be the one built with it. The DLL names its PDB in a CodeView entry of
        // the debug directory (a GUID and a stamp); the PDB carries the same pair as its id.
        string pdbPath = System.IO.Path.ChangeExtension(path, ".pdb");
        if (File.Exists(pdbPath))
        {
            using var pdbStream = File.OpenRead(pdbPath);
            using var provider = MetadataReaderProvider.FromPortablePdbStream(pdbStream);
            var pdbId = new BlobContentId(provider.GetMetadataReader().DebugMetadataHeader!.Id);
            if (
                !pe.ReadDebugDirectory()
                    .Any(debugEntry =>
                        debugEntry.Type == DebugDirectoryEntryType.CodeView
                        && pe.ReadCodeViewDebugDirectoryData(debugEntry).Guid == pdbId.Guid
                        && debugEntry.Stamp == pdbId.Stamp
                    )
            )
                throw new CompilationException($"Portable PDB does not match library: {path}");
        }
        // The arguments below follow the parameters of Image and, nested, of Input.
        var identity = AssemblyName.GetAssemblyName(path);
        return new(
            new(
                path,
                identity.FullName!,
                Hash(path),
                File.Exists(pdbPath) ? Hash(pdbPath) : null,
                metadata
                    .AssemblyReferences.Select(referenceHandle =>
                        ReferenceName(metadata, metadata.GetAssemblyReference(referenceHandle))
                    )
                    .ToArray(),
                metadata.TypeDefinitions.Count
            ),
            identity.Name!,
            metadata
                .TypeDefinitions.Select(typeHandle => TypeName(metadata, typeHandle))
                .Where(typeName => typeName != "<Module>" && !typeName.StartsWith("<PrivateImplementationDetails>"))
                .ToArray()
        );
    }

    /// <summary>
    /// Full names of the mscorlib, netstandard and System.* assemblies of the .NET runtime this compiler is
    /// running on. A reference to one of them needs no --reference input; the compiler maps the types it
    /// supports from them itself and refuses the others when it meets them.
    /// </summary>
    private static HashSet<string> FrameworkNames()
    {
        // Identify framework assemblies by the host's signed identities, never
        // by accepting an arbitrary DLL whose name happens to start System.*.
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // TRUSTED_PLATFORM_ASSEMBLIES is the runtime's own list of the assembly files it was started with,
        // separated like a PATH variable.
        foreach (
            var path in ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(
                System.IO.Path.PathSeparator
            )
        )
        {
            if (!File.Exists(path))
                continue;
            var assemblyName = AssemblyName.GetAssemblyName(path);
            if (assemblyName.Name is "mscorlib" or "netstandard" || assemblyName.Name!.StartsWith("System."))
                result.Add(assemblyName.FullName!);
        }
        return result;
    }

    /// <summary>
    /// Merges the application and the libraries it needs into one assembly.
    /// </summary>
    /// <param name="application">Path of the application assembly; it becomes the primary input.</param>
    /// <param name="references">Paths of the library assemblies offered with --reference.</param>
    /// <param name="directory">
    /// Directory for the generated files: NilFramework.Linked.dll (and .pdb), link.manifest.json and link.lock.
    /// It is created when missing and must not be a directory that holds one of the inputs.
    /// </param>
    /// <param name="maxAssemblies">Largest accepted number of inputs, the application included.</param>
    /// <returns>The merged assembly, either built now or found unchanged from an earlier run.</returns>
    /// <exception cref="CompilationException">
    /// The input set or the link directory is invalid, an input is unusable, a reference is missing or has
    /// another identity than the supplied library, two inputs define a type of the same name, or ILRepack failed.
    /// </exception>
    public static Result Link(
        string application,
        IEnumerable<string> references,
        string directory,
        int maxAssemblies = 32
    )
    {
        // Step 1: the input set. paths[0] is the application; the same file may not be given twice.
        var paths = new[] { application }.Concat(references).Select(System.IO.Path.GetFullPath).ToArray();
        if (paths.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paths.Length)
            throw new CompilationException("Duplicate assembly input path");
        if (maxAssemblies is < 1 or > 256)
            throw new CompilationException("max-assemblies must be between 1 and 256");
        if (paths.Length > maxAssemblies)
            throw new CompilationException(
                $"Managed library budget exceeded ({maxAssemblies} assemblies); adjust --max-assemblies explicitly"
            );
        var images = paths.Select(Read).ToArray();
        // Two files with the same simple assembly name would be two versions of one library.
        var names = images
            .GroupBy(image => image.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1);
        if (names != null)
            throw new CompilationException($"Ambiguous assembly identity '{names.Key}': provide exactly one version");
        // Step 2: walk the reference graph from the application. frameworkNames holds the identities that need
        // no input; visited collects the simple names of the inputs the application really depends on.
        var frameworkNames = FrameworkNames();
        var imagesByName = images.ToDictionary(image => image.Name, StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Depth-first visit of one input and everything it references.
        void Visit(Image image)
        {
            if (!visited.Add(image.Name))
                return;
            foreach (string reference in image.Input.References)
            {
                // The reference is parsed back into name parts, to look the input up by simple name.
                var referenceName = new AssemblyName(reference);
                if (imagesByName.TryGetValue(referenceName.Name!, out var dependency))
                {
                    // A supplied library must be exactly the one referenced: the full names, including
                    // version and public key token, are compared as text.
                    if (!string.Equals(reference, dependency.Input.Identity, StringComparison.OrdinalIgnoreCase))
                        throw new CompilationException(
                            $"Assembly identity mismatch: {image.Name} needs '{reference}', provided '{dependency.Input.Identity}'"
                        );
                    Visit(dependency);
                }
                // Not supplied: acceptable only when it is an assembly of the host runtime's class library.
                else if (!frameworkNames.Contains(reference))
                    throw new CompilationException(
                        $"Missing managed reference '{reference}' required by {image.Name}; pass --reference=<path>"
                    );
            }
        }
        Visit(images[0]);
        // Canonical core contracts (Nullable and array interfaces) need not
        // leave an AssemblyRef to their target implementation in application IL.
        // Include the explicitly supplied profile, never discover one by name.
        if (imagesByName.TryGetValue("NilFramework.Framework", out var profile))
            Visit(profile);
        // Step 3: drop the inputs nothing depends on, then make sure the rest can share one type namespace.
        // After the merge a type is identified by its name alone, so two inputs may not define the same name.
        images = images.Where(image => visited.Contains(image.Name)).ToArray();
        var duplicates = images
            .SelectMany(image => image.Types.Select(typeName => (Type: typeName, Assembly: image.Name)))
            .GroupBy(entry => entry.Type)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicates != null)
            throw new CompilationException(
                $"Type name collision '{duplicates.Key}' in {string.Join(", ", duplicates.Select(entry => entry.Assembly))}; distinct assembly-scoped homonyms are outside the v1 linker profile"
            );
        // Step 4: fix the merge order. The application stays first (ILRepack treats the first input as the
        // primary assembly); the libraries are sorted by identity, so the order of --reference options affects
        // neither the merged assembly's input order nor the cache key computed from `inputs` below.
        images = [images[0], .. images.Skip(1).OrderBy(image => image.Input.Identity, StringComparer.Ordinal)];
        var inputs = images.Select(image => image.Input).ToArray();
        // Step 5: the link directory. It receives generated files only, so it may not hold an input.
        directory = System.IO.Path.GetFullPath(directory);
        if (
            paths.Any(path =>
                string.Equals(System.IO.Path.GetDirectoryName(path), directory, StringComparison.OrdinalIgnoreCase)
            )
        )
            throw new CompilationException("Link directory must be separate from input assemblies");
        Directory.CreateDirectory(directory);
        // link.lock is held open without sharing until this method returns. A second process that links into
        // the same directory meanwhile fails to open it (an IOException, reported by the command line).
        using var lease = new FileStream(
            System.IO.Path.Combine(directory, "link.lock"),
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None
        );
        string output = System.IO.Path.Combine(directory, "NilFramework.Linked.dll"),
            manifest = System.IO.Path.Combine(directory, "link.manifest.json"),
            outputPdb = System.IO.Path.ChangeExtension(output, ".pdb");
        // Step 6: the cache key, a hash over everything that determines the merged assembly: the manifest
        // format, the linker version, and for each input its path, identity, references and content hashes.
        string key = Convert.ToHexStringLower(
            SHA256.HashData(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        format = 1,
                        linker = "ILRepack.Lib/2.0.48",
                        inputs,
                    }
                )
            )
        );
        // Step 7: reuse an earlier result when the manifest was written for the same key and the merged DLL
        // and PDB on disk still have the hashes the manifest recorded (they were not edited or truncated).
        if (File.Exists(manifest) && File.Exists(output))
        {
            try
            {
                using var cached = JsonDocument.Parse(File.ReadAllText(manifest));
                var root = cached.RootElement;
                // A JSON null for pdbSha256 reads as a null string and matches a missing PDB file.
                if (
                    root.GetProperty("key").GetString() == key
                    && root.GetProperty("sha256").GetString() == Hash(output)
                    && root.GetProperty("pdbSha256").GetString() == (File.Exists(outputPdb) ? Hash(outputPdb) : null)
                )
                    return new(output, manifest, inputs, true);
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            { /* Rebuild incomplete/corrupt generated cache. */
            }
        }
        // Step 8: merge. The result is a DLL with merged debug symbols; types keep their visibility
        // (Internalize off). SearchDirectories is where ILRepack looks for assemblies that are referenced but
        // not merged: the directories of the inputs and the directory of the host runtime.
        try
        {
            new ILRepack(
                new RepackOptions
                {
                    InputAssemblies = images.Select(image => image.Input.Path).ToArray(),
                    OutputFile = output,
                    TargetKind = ILRepack.Kind.Dll,
                    DebugInfo = true,
                    Internalize = false,
                    NoRepackRes = true,
                    SkipConfigMerge = true,
                    Parallel = false,
                    SearchDirectories = images
                        .Select(image => System.IO.Path.GetDirectoryName(image.Input.Path)!)
                        .Append(RuntimeEnvironment.GetRuntimeDirectory())
                        .Distinct()
                        .ToArray(),
                }
            ).Repack();
        }
        catch (Exception ex)
        {
            throw new CompilationException("Managed library normalization failed: " + ex.Message);
        }
        // When at least one input came with a PDB, the merge has to produce one; AotCompiler reads source
        // lines and local names from it.
        if (inputs.Any(input => input.PdbSha256 != null) && !File.Exists(outputPdb))
            throw new CompilationException("Library normalization lost portable debug symbols");
        // Step 9: write the manifest last. It records the key and the hashes of the files just produced, which
        // is what the reuse check in step 7 compares on the next run.
        File.WriteAllText(
            manifest,
            JsonSerializer.Serialize(
                new
                {
                    format = 1,
                    key,
                    linker = "ILRepack.Lib/2.0.48",
                    inputs,
                    sha256 = Hash(output),
                    pdbSha256 = File.Exists(outputPdb) ? Hash(outputPdb) : null,
                },
                new JsonSerializerOptions { WriteIndented = true }
            )
        );
        return new(output, manifest, inputs, false);
    }
}
