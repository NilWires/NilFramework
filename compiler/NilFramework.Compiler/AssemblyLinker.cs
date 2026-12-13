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
public static class AssemblyLinker
{
    public sealed record Input(string Path,string Identity,string Sha256,string? PdbSha256,string[] References,int TypeCount);
    public sealed record Result(string AssemblyPath,string ManifestPath,Input[] Inputs,bool Cached);
    private sealed record Image(Input Input,string Name,string[] Types);
    private static bool IsReferenceAssembly(MetadataReader metadata) => metadata.GetAssemblyDefinition().GetCustomAttributes().Any(h => {
        var constructor=metadata.GetCustomAttribute(h).Constructor;
        var owner=constructor.Kind==HandleKind.MethodDefinition ? metadata.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType() :
            constructor.Kind==HandleKind.MemberReference ? metadata.GetMemberReference((MemberReferenceHandle)constructor).Parent : default(EntityHandle);
        StringHandle ns,name;
        if(owner.Kind==HandleKind.TypeDefinition) {var type=metadata.GetTypeDefinition((TypeDefinitionHandle)owner);ns=type.Namespace;name=type.Name;}
        else if(owner.Kind==HandleKind.TypeReference) {var type=metadata.GetTypeReference((TypeReferenceHandle)owner);ns=type.Namespace;name=type.Name;}
        else return false;
        return metadata.GetString(ns)=="System.Runtime.CompilerServices" && metadata.GetString(name)=="ReferenceAssemblyAttribute";
    });
    public static void RequireImplementation(string path) {
        using var stream=File.OpenRead(path);using var pe=new PEReader(stream);
        if(pe.HasMetadata && pe.GetMetadataReader() is {IsAssembly:true} metadata && IsReferenceAssembly(metadata))
            throw new CompilationException("Reference assembly cannot be an AOT implementation input: "+path+"; supply the matching lib/ implementation DLL");
    }
    private static string Hash(string path)=>Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
    private static string TypeName(MetadataReader m,TypeDefinitionHandle h) {
        var t=m.GetTypeDefinition(h);var parent=t.GetDeclaringType();
        return parent.IsNil ? (m.GetString(t.Namespace) is {Length:>0} ns ? ns+"." : "")+m.GetString(t.Name) : TypeName(m,parent)+"/"+m.GetString(t.Name);
    }
    private static string ReferenceName(MetadataReader m,AssemblyReference r) {
        var name=new AssemblyName {Name=m.GetString(r.Name),Version=r.Version,CultureName=m.GetString(r.Culture)};
        byte[] key=m.GetBlobBytes(r.PublicKeyOrToken);
        if((r.Flags&AssemblyFlags.PublicKey)!=0)name.SetPublicKey(key);else name.SetPublicKeyToken(key);
        return name.FullName!;
    }
    private static Image Read(string path) {
        path=System.IO.Path.GetFullPath(path);
        using var stream=File.OpenRead(path);using var pe=new PEReader(stream);
        if(!pe.HasMetadata)throw new CompilationException($"Not a managed assembly: {path}");
        var m=pe.GetMetadataReader();if(!m.IsAssembly)throw new CompilationException("Netmodules are outside the library profile");
        if(IsReferenceAssembly(m))throw new CompilationException("Reference assembly cannot be an AOT implementation input: "+path+"; supply the matching lib/ implementation DLL");
        string pdb=System.IO.Path.ChangeExtension(path,".pdb");
        if(File.Exists(pdb)) {
            using var ps=File.OpenRead(pdb);using var provider=MetadataReaderProvider.FromPortablePdbStream(ps);
            var id=new BlobContentId(provider.GetMetadataReader().DebugMetadataHeader!.Id);
            if(!pe.ReadDebugDirectory().Any(d=>d.Type==DebugDirectoryEntryType.CodeView && pe.ReadCodeViewDebugDirectoryData(d).Guid==id.Guid && d.Stamp==id.Stamp))
                throw new CompilationException($"Portable PDB does not match library: {path}");
        }
        var identity=AssemblyName.GetAssemblyName(path);
        return new(new(path,identity.FullName!,Hash(path),File.Exists(pdb) ? Hash(pdb) : null,
            m.AssemblyReferences.Select(h=>ReferenceName(m,m.GetAssemblyReference(h))).ToArray(),m.TypeDefinitions.Count),identity.Name!,
            m.TypeDefinitions.Select(h=>TypeName(m,h)).Where(n=>n!="<Module>" && !n.StartsWith("<PrivateImplementationDetails>")).ToArray());
    }
    private static HashSet<string> FrameworkNames() {
        // Identify framework assemblies by the host's signed identities, never
        // by accepting an arbitrary DLL whose name happens to start System.*.
        var result=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var path in ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(System.IO.Path.PathSeparator)) {
            if(!File.Exists(path))continue;
            var n=AssemblyName.GetAssemblyName(path);
            if(n.Name is "mscorlib" or "netstandard" || n.Name!.StartsWith("System."))result.Add(n.FullName!);
        }
        return result;
    }
    public static Result Link(string application,IEnumerable<string> references,string directory, int maxAssemblies = 32)
    {
        var paths=new[]{application}.Concat(references).Select(System.IO.Path.GetFullPath).ToArray();
        if(paths.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=paths.Length)throw new CompilationException("Duplicate assembly input path");
        if(maxAssemblies is < 1 or > 256)throw new CompilationException("max-assemblies must be between 1 and 256");
        if(paths.Length>maxAssemblies)throw new CompilationException($"Managed library budget exceeded ({maxAssemblies} assemblies); adjust --max-assemblies explicitly");
        var images=paths.Select(Read).ToArray();
        var names=images.GroupBy(i=>i.Name,StringComparer.OrdinalIgnoreCase).FirstOrDefault(g=>g.Count()>1);
        if(names!=null)throw new CompilationException($"Ambiguous assembly identity '{names.Key}': provide exactly one version");
        var framework=FrameworkNames();var index=images.ToDictionary(i=>i.Name,StringComparer.OrdinalIgnoreCase);
        var visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Visit(Image image) {
            if(!visited.Add(image.Name))return;
            foreach(string reference in image.Input.References) {
                var r=new AssemblyName(reference);
                if(index.TryGetValue(r.Name!,out var dependency)) {
                    if(!string.Equals(reference,dependency.Input.Identity,StringComparison.OrdinalIgnoreCase))
                        throw new CompilationException($"Assembly identity mismatch: {image.Name} needs '{reference}', provided '{dependency.Input.Identity}'");
                    Visit(dependency);
                } else if(!framework.Contains(reference))throw new CompilationException($"Missing managed reference '{reference}' required by {image.Name}; pass --reference=<path>");
            }
        }
        Visit(images[0]);
        // Canonical core contracts (Nullable and array interfaces) need not
        // leave an AssemblyRef to their target implementation in application IL.
        // Include the explicitly supplied profile, never discover one by name.
        if (index.TryGetValue("NilFramework.Framework", out var profile)) Visit(profile);
        images=images.Where(i=>visited.Contains(i.Name)).ToArray();
        var duplicates=images.SelectMany(i=>i.Types.Select(t=>(Type:t,Assembly:i.Name))).GroupBy(x=>x.Type).FirstOrDefault(g=>g.Count()>1);
        if(duplicates!=null)throw new CompilationException($"Type name collision '{duplicates.Key}' in {string.Join(", ",duplicates.Select(x=>x.Assembly))}; distinct assembly-scoped homonyms are outside the v1 linker profile");
        images=[images[0],..images.Skip(1).OrderBy(i=>i.Input.Identity,StringComparer.Ordinal)];
        var inputs=images.Select(i=>i.Input).ToArray();
        directory=System.IO.Path.GetFullPath(directory);
        if(paths.Any(p=>string.Equals(System.IO.Path.GetDirectoryName(p),directory,StringComparison.OrdinalIgnoreCase)))throw new CompilationException("Link directory must be separate from input assemblies");
        Directory.CreateDirectory(directory);
        using var lease=new FileStream(System.IO.Path.Combine(directory,"link.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        string output=System.IO.Path.Combine(directory,"NilFramework.Linked.dll"),manifest=System.IO.Path.Combine(directory,"link.manifest.json"),outputPdb=System.IO.Path.ChangeExtension(output,".pdb");
        string key=Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {format=1,linker="ILRepack.Lib/2.0.48",inputs})));
        if(File.Exists(manifest) && File.Exists(output)) {
            try {
                using var cached=JsonDocument.Parse(File.ReadAllText(manifest));var root=cached.RootElement;
                if(root.GetProperty("key").GetString()==key && root.GetProperty("sha256").GetString()==Hash(output) &&
                    root.GetProperty("pdbSha256").GetString()==(File.Exists(outputPdb) ? Hash(outputPdb) : null))return new(output,manifest,inputs,true);
            } catch(Exception ex) when(ex is JsonException or KeyNotFoundException or InvalidOperationException) { /* Rebuild incomplete/corrupt generated cache. */ }
        }
        try {
            new ILRepack(new RepackOptions {InputAssemblies=images.Select(i=>i.Input.Path).ToArray(),OutputFile=output,TargetKind=ILRepack.Kind.Dll,
                DebugInfo=true,Internalize=false,NoRepackRes=true,SkipConfigMerge=true,Parallel=false,
                SearchDirectories=images.Select(i=>System.IO.Path.GetDirectoryName(i.Input.Path)!).Append(RuntimeEnvironment.GetRuntimeDirectory()).Distinct().ToArray()}).Repack();
        } catch(Exception ex) {throw new CompilationException("Managed library normalization failed: "+ex.Message);}
        if(inputs.Any(i=>i.PdbSha256!=null) && !File.Exists(outputPdb))throw new CompilationException("Library normalization lost portable debug symbols");
        File.WriteAllText(manifest,JsonSerializer.Serialize(new {format=1,key,linker="ILRepack.Lib/2.0.48",inputs,sha256=Hash(output),pdbSha256=File.Exists(outputPdb) ? Hash(outputPdb) : null},new JsonSerializerOptions{WriteIndented=true}));
        return new(output,manifest,inputs,false);
    }
}
