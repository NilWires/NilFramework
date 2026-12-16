using System.Security.Cryptography;
using System.Text.Json;
using Mono.Cecil;

if (args.Length == 4 && args[0] == "generate-closed-attributes")
{
    ClosedAttributes.Generate(args[1], args[2], args[3]);
    return 0;
}
if (args.Length == 4 && args[0] == "lower-closed-attributes")
{
    ClosedAttributes.Lower(args[1], args[2], args[3]);
    return 0;
}
if (args.Length == 4 && args[0] == "bind-internalcalls")
{
    InteropBindings.Bind(args[1], args[2], args[3]);
    return 0;
}
if (args.Length == 3 && args[0] == "normalize-types")
{
    bool symbols = File.Exists(Path.ChangeExtension(args[1], ".pdb"));
    using var image = AssemblyDefinition.ReadAssembly(args[1], new ReaderParameters { ReadSymbols = symbols });
    var aliases = image
        .MainModule.Types.Where(t =>
            t.Namespace == "NilFramework.CompilerServices" && t.Name is "RuntimeType" or "RuntimeTypeHandle"
        )
        .ToArray();
    if (
        aliases.Length != 2
        || image.MainModule.Types.Any(t => t.Namespace == "System" && t.Name is "Type" or "RuntimeTypeHandle")
    )
        throw new InvalidOperationException(
            "Supply the framework source implementation/reference with both unique type aliases."
        );
    foreach (var type in aliases)
    {
        type.Namespace = "System";
        if (type.Name == "RuntimeType")
            type.Name = "Type";
    }
    // A stream writer keeps CodeView's PDB name relative. File-path writers
    // would embed the task output directory and break reproducible packages.
    using var symbolStream = new MemoryStream();
    image.Write(
        args[2],
        new WriterParameters
        {
            WriteSymbols = symbols,
            SymbolStream = symbols ? symbolStream : null,
            SymbolWriterProvider = symbols ? new Mono.Cecil.Cil.PortablePdbWriterProvider() : null,
        }
    );
    if (symbols)
        File.WriteAllBytes(Path.ChangeExtension(args[2], ".pdb"), symbolStream.ToArray());
    return 0;
}

if (args.Length == 2 && args[0] == "inspect")
{
    using var image = AssemblyDefinition.ReadAssembly(args[1]);
    Console.WriteLine(
        JsonSerializer.Serialize(
            new
            {
                identity = image.Name.FullName,
                referenceAssembly = image.CustomAttributes.Any(a =>
                    a.AttributeType.FullName == "System.Runtime.CompilerServices.ReferenceAssemblyAttribute"
                ),
                types = image.MainModule.GetTypes().Select(t => t.FullName).ToArray(),
                references = image.MainModule.AssemblyReferences.Select(a => a.FullName).ToArray(),
            }
        )
    );
    return 0;
}
if (args.Length == 2 && args[0] == "surface")
{
    using var image = AssemblyDefinition.ReadAssembly(args[1]);
    bool Visible(TypeDefinition type) =>
        type.DeclaringType == null
            ? type.IsPublic
            : (type.IsNestedPublic || type.IsNestedFamily || type.IsNestedFamilyOrAssembly)
                && Visible(type.DeclaringType);
    bool Member(MethodDefinition? method) =>
        method != null && (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly || method.HasOverrides);
    var surface = image
        .MainModule.GetTypes()
        .Where(Visible)
        .OrderBy(t => t.FullName, StringComparer.Ordinal)
        .Select(t => new
        {
            name = t.FullName,
            kind = t.IsInterface ? "interface"
            : t.IsEnum ? "enum"
            : t.IsValueType ? "struct"
            : "class",
            baseType = t.BaseType?.FullName,
            interfaces = t.Interfaces.Select(i => i.InterfaceType.FullName).Order(StringComparer.Ordinal).ToArray(),
            methods = t
                .Methods.Where(Member)
                .Select(m => new
                {
                    signature = m.FullName,
                    isStatic = m.IsStatic,
                    visibility = m.IsPublic ? "public"
                    : m.IsFamily || m.IsFamilyOrAssembly ? "protected"
                    : "explicit-interface",
                })
                .OrderBy(m => m.signature, StringComparer.Ordinal)
                .ToArray(),
            properties = t
                .Properties.Where(p => Member(p.GetMethod) || Member(p.SetMethod))
                .Select(p => p.FullName)
                .Order(StringComparer.Ordinal)
                .ToArray(),
            events = t
                .Events.Where(e => Member(e.AddMethod) || Member(e.RemoveMethod))
                .Select(e => e.FullName)
                .Order(StringComparer.Ordinal)
                .ToArray(),
            fields = t
                .Fields.Where(f => f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly)
                .Select(f => f.FullName)
                .Order(StringComparer.Ordinal)
                .ToArray(),
        })
        .ToArray();
    Console.WriteLine(
        JsonSerializer.Serialize(
            new
            {
                format = 1,
                identity = image.Name.FullName,
                sha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(args[1]))),
                canonicalCompilerContracts = surface
                    .Where(t => CoreContracts.IsContract(t.name))
                    .Select(t => t.name)
                    .ToArray(),
                types = surface,
            },
            new JsonSerializerOptions { WriteIndented = true }
        )
    );
    return 0;
}
string? providerManifest = null;
if (args.Length == 5 && args[0] == "with-providers")
{
    providerManifest = args[4];
    args = [args[1], args[2], args[3]];
}
if (args.Length != 3)
{
    Console.Error.WriteLine("Usage: ReferenceProfile <framework-ref.dll> <desktop-ref-directory> <external-output>");
    return 2;
}
string frameworkPath = Path.GetFullPath(args[0]),
    source = Path.GetFullPath(args[1]),
    output = Path.GetFullPath(args[2]);
if (
    string.Equals(output, source, StringComparison.OrdinalIgnoreCase)
    || output.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
)
    throw new InvalidOperationException("Never modify the installed reference pack");
if (providerManifest != null && Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
    throw new InvalidOperationException("Use a new empty provider profile output directory");
Directory.CreateDirectory(output);
using var framework = AssemblyDefinition.ReadAssembly(
    frameworkPath,
    new ReaderParameters { ReadingMode = ReadingMode.Immediate }
);
if (
    !framework.CustomAttributes.Any(a =>
        a.AttributeType.FullName == "System.Runtime.CompilerServices.ReferenceAssemblyAttribute"
    )
)
    throw new InvalidOperationException("Supply the compiler-generated framework reference assembly");
var types = framework
    .MainModule.GetTypes()
    .Where(t => (t.IsPublic || t.IsNestedPublic) && t.FullName.StartsWith("System.", StringComparison.Ordinal))
    .ToDictionary(t => t.FullName);
var providers = new List<AssemblyDefinition>();
var providerRecords = new List<object>();
if (providerManifest != null)
{
    using var document = JsonDocument.Parse(File.ReadAllText(providerManifest));
    var spec = document.RootElement;
    if (
        spec.EnumerateObject().Count() != 2
        || spec.EnumerateObject().Select(p => p.Name).Except(new[] { "format", "assemblies" }).Any()
        || spec.GetProperty("format").GetInt32() != 1
    )
        throw new InvalidOperationException("Invalid provider manifest schema");
    var entries = spec.GetProperty("assemblies").EnumerateArray().ToArray();
    if (entries.Length is < 1 or > 16)
        throw new InvalidOperationException("Specify 1..16 reference providers");
    var names = Directory
        .GetFiles(source, "*.dll")
        .Select(Path.GetFileNameWithoutExtension)
        .Append(framework.Name.Name)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);
    foreach (var entry in entries)
    {
        if (
            entry.EnumerateObject().Count() != 2
            || entry.EnumerateObject().Select(p => p.Name).Except(new[] { "path", "sha256" }).Any()
        )
            throw new InvalidOperationException("Invalid provider entry schema");
        string path = Path.GetFullPath(entry.GetProperty("path").GetString()!);
        string hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
        if (hash != entry.GetProperty("sha256").GetString())
            throw new InvalidOperationException("Provider reference hash mismatch");
        var provider = AssemblyDefinition.ReadAssembly(
            path,
            new ReaderParameters { ReadingMode = ReadingMode.Immediate }
        );
        providers.Add(provider);
        if (
            !provider.CustomAttributes.Any(a =>
                a.AttributeType.FullName == "System.Runtime.CompilerServices.ReferenceAssemblyAttribute"
            )
        )
            throw new InvalidOperationException("Provider must be a reference assembly, not an implementation");
        if (!names.Add(provider.Name.Name))
            throw new InvalidOperationException(
                "Provider assembly identity collides with another provider, framework or desktop assembly"
            );
        var additions = provider
            .MainModule.GetTypes()
            .Where(t => (t.IsPublic || t.IsNestedPublic) && t.FullName.StartsWith("System.", StringComparison.Ordinal))
            .ToArray();
        if (additions.Length == 0)
            throw new InvalidOperationException("Provider has no public System namespace surface");
        foreach (var type in additions)
        {
            if (
                type.Namespace == "System"
                || CoreContracts.IsContract(type.FullName)
                || !types.TryAdd(type.FullName, type)
            )
                throw new InvalidOperationException(
                    "Provider collides with an owned or core contract type: " + type.FullName
                );
        }
        providerRecords.Add(
            new
            {
                path,
                sha256 = hash,
                identity = provider.Name.FullName,
                types = additions.Select(t => t.FullName).Order().ToArray(),
            }
        );
    }
}

// Roslyn recognizes array conversions and nullable syntax only against these
// canonical corelib contracts. The target implementation remains in lib/.
foreach (var name in types.Keys.Where(CoreContracts.IsContract).ToArray())
    types.Remove(name);
CoreContracts.Canonicalize(framework, Path.Combine(output, "NilFramework.Framework.reference.dll"));
string Hash(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
var files = new List<object>();
using var profileResolver = new DefaultAssemblyResolver();
profileResolver.AddSearchDirectory(source);
profileResolver.AddSearchDirectory(Path.GetDirectoryName(frameworkPath)!);
foreach (string path in Directory.GetFiles(source, "*.dll").Order())
{
    using var assembly = AssemblyDefinition.ReadAssembly(
        path,
        new ReaderParameters { ReadingMode = ReadingMode.Immediate, AssemblyResolver = profileResolver }
    );
    var module = assembly.MainModule;
    // Roslyn opportunistically lowers string + char through desktop span
    // overloads. The compact profile has SpanByte, not System.ReadOnlySpan<T>.
    // Hide only this optimization surface so ordinary source concatenation
    // uses the existing supported string/object overloads instead.
    int trimmedSpanConcat = 0,
        trimmedSplitOverloads = 0;
    var textType = module.Types.FirstOrDefault(t => t.FullName == "System.String");
    if (textType != null)
        foreach (var method in textType.Methods.Where(m => m.Name == "Concat").ToArray())
        {
            if (
                method.Parameters.Any(p =>
                    p.ParameterType is GenericInstanceType g
                    && g.ElementType.FullName == "System.ReadOnlySpan`1"
                    && g.GenericArguments.Count == 1
                    && g.GenericArguments[0].FullName == "System.Char"
                )
            )
            {
                textType.Methods.Remove(method);
                trimmedSpanConcat++;
            }
        }
    if (textType != null)
        foreach (var method in textType.Methods.Where(m => m.Name == "Split").ToArray())
        {
            // Keep the compact char/char[] surface and its implemented option
            // overloads. Exclude desktop string/span separator variants.
            var p = method.Parameters;
            bool supported =
                p.Count is 1 or 2
                && p[0].ParameterType.FullName == "System.Char[]"
                && (p.Count == 1 || p[1].ParameterType.FullName == "System.Int32");
            supported |=
                p.Count is 2 or 3
                && p[0].ParameterType.FullName is "System.Char" or "System.Char[]"
                && p[^1].ParameterType.FullName == "System.StringSplitOptions"
                && (p.Count == 2 || p[1].ParameterType.FullName == "System.Int32");
            if (!supported)
            {
                textType.Methods.Remove(method);
                trimmedSplitOverloads++;
            }
        }
    var removed = module.Types.Where(t => types.ContainsKey(t.FullName)).ToArray();
    string destination = Path.Combine(output, Path.GetFileName(path));
    if (removed.Length == 0 && trimmedSpanConcat == 0 && trimmedSplitOverloads == 0)
        File.Copy(path, destination, true);
    else if (removed.Length == 0)
    {
        assembly.Write(destination);
        files.Add(
            new
            {
                name = Path.GetFileName(path),
                inputSha256 = Hash(path),
                sha256 = Hash(destination),
                trimmedSpanConcat,
                trimmedSplitOverloads,
            }
        );
        continue;
    }
    else
    {
        bool core = module.AssemblyReferences.Count == 0 && module.Types.Any(t => t.FullName == "System.Object");
        if (core)
        {
            // Roslyn's core library must stay dependency-free. It cannot
            // forward to a framework that itself references System.Object.
            var excluded = types.Keys.ToHashSet();
            bool Touches(TypeReference t) =>
                excluded.Contains(t.FullName)
                || (t.DeclaringType != null && Touches(t.DeclaringType))
                || (t is GenericInstanceType g && g.GenericArguments.Any(Touches))
                || (t is TypeSpecification spec && Touches(spec.ElementType));
            bool Argument(CustomAttributeArgument arg) =>
                Touches(arg.Type)
                || (arg.Value is TypeReference t && Touches(t))
                || (arg.Value is CustomAttributeArgument[] list && list.Any(Argument));
            void CleanAttributes(ICustomAttributeProvider provider)
            {
                foreach (var attribute in provider.CustomAttributes.ToArray())
                    if (
                        Touches(attribute.AttributeType)
                        || attribute.ConstructorArguments.Any(Argument)
                        || attribute.Fields.Any(f => Argument(f.Argument))
                        || attribute.Properties.Any(p => Argument(p.Argument))
                    )
                        provider.CustomAttributes.Remove(attribute);
            }
            bool changed;
            do
            {
                changed = false;
                foreach (var type in module.GetTypes())
                    if (
                        (type.BaseType != null && Touches(type.BaseType))
                        || type.GenericParameters.Any(g => g.Constraints.Any(c => Touches(c.ConstraintType)))
                    )
                        changed |= excluded.Add(type.FullName);
            } while (changed);
            foreach (var type in module.Types.ToArray())
                if (excluded.Contains(type.FullName))
                    module.Types.Remove(type);
            foreach (var type in module.GetTypes())
            {
                foreach (var iface in type.Interfaces.ToArray())
                    if (Touches(iface.InterfaceType))
                        type.Interfaces.Remove(iface);
                foreach (var field in type.Fields.ToArray())
                    if (Touches(field.FieldType))
                        type.Fields.Remove(field);
                foreach (var property in type.Properties.ToArray())
                    if (Touches(property.PropertyType) || property.Parameters.Any(p => Touches(p.ParameterType)))
                        type.Properties.Remove(property);
                foreach (var evt in type.Events.ToArray())
                    if (Touches(evt.EventType))
                        type.Events.Remove(evt);
                foreach (var method in type.Methods.ToArray())
                {
                    if (
                        Touches(method.ReturnType)
                        || method.Parameters.Any(p => Touches(p.ParameterType))
                        || method.GenericParameters.Any(g => g.Constraints.Any(c => Touches(c.ConstraintType)))
                    )
                    {
                        type.Methods.Remove(method);
                        continue;
                    }
                    foreach (var declaration in method.Overrides.ToArray())
                        if (Touches(declaration.DeclaringType))
                            method.Overrides.Remove(declaration);
                    CleanAttributes(method);
                }
                CleanAttributes(type);
            }
            CleanAttributes(assembly);
            CleanAttributes(module);
            assembly.Write(destination);
            files.Add(
                new
                {
                    name = Path.GetFileName(path),
                    inputSha256 = Hash(path),
                    sha256 = Hash(destination),
                    trimmedCore = removed.Select(t => t.FullName).ToArray(),
                }
            );
            continue;
        }
        AssemblyNameReference Owner(TypeDefinition type)
        {
            string identity = type.Module.Assembly.Name.FullName;
            var reference = module.AssemblyReferences.SingleOrDefault(r => r.FullName == identity);
            if (reference == null)
            {
                reference = AssemblyNameReference.Parse(identity);
                module.AssemblyReferences.Add(reference);
            }
            return reference;
        }
        foreach (var type in removed)
        {
            module.Types.Remove(type);
            module.ExportedTypes.Add(
                new ExportedType(type.Namespace, type.Name, module, Owner(types[type.FullName]))
                {
                    Attributes = TypeAttributes.Public | TypeAttributes.Forwarder,
                }
            );
        }
        TypeReference Map(TypeReference t)
        {
            if (t is GenericParameter)
                return t;
            if (t is GenericInstanceType generic)
            {
                var result = new GenericInstanceType(Map(generic.ElementType));
                foreach (var argument in generic.GenericArguments)
                    result.GenericArguments.Add(Map(argument));
                return result;
            }
            if (t is ArrayType array)
                return new ArrayType(Map(array.ElementType), array.Rank);
            if (t is ByReferenceType byref)
                return new ByReferenceType(Map(byref.ElementType));
            if (t is PointerType pointer)
                return new PointerType(Map(pointer.ElementType));
            if (t is OptionalModifierType optional)
                return new OptionalModifierType(Map(optional.ModifierType), Map(optional.ElementType));
            if (t is RequiredModifierType required)
                return new RequiredModifierType(Map(required.ModifierType), Map(required.ElementType));
            if (types.TryGetValue(t.FullName, out var replacement))
                return module.ImportReference(replacement);
            return t;
        }
        void Attributes(ICustomAttributeProvider provider)
        {
            foreach (var attribute in provider.CustomAttributes)
            {
                CustomAttributeArgument Argument(CustomAttributeArgument arg) =>
                    new(
                        Map(arg.Type),
                        arg.Value is TypeReference type ? Map(type)
                            : arg.Value is CustomAttributeArgument[] list ? list.Select(Argument).ToArray()
                            : arg.Value
                    );
                for (int i = 0; i < attribute.ConstructorArguments.Count; i++)
                    attribute.ConstructorArguments[i] = Argument(attribute.ConstructorArguments[i]);
                for (int i = 0; i < attribute.Fields.Count; i++)
                {
                    var arg = attribute.Fields[i];
                    attribute.Fields[i] = new(arg.Name, Argument(arg.Argument));
                }
                for (int i = 0; i < attribute.Properties.Count; i++)
                {
                    var arg = attribute.Properties[i];
                    attribute.Properties[i] = new(arg.Name, Argument(arg.Argument));
                }
            }
        }
        MethodReference Method(MethodReference method)
        {
            var result = new MethodReference(method.Name, Map(method.ReturnType), Map(method.DeclaringType))
            {
                HasThis = method.HasThis,
                ExplicitThis = method.ExplicitThis,
                CallingConvention = method.CallingConvention,
            };
            foreach (var generic in method.GenericParameters)
                result.GenericParameters.Add(new GenericParameter(generic.Name, result));
            foreach (var arg in method.Parameters)
                result.Parameters.Add(new ParameterDefinition(Map(arg.ParameterType)));
            return result;
        }
        foreach (var type in module.GetTypes())
        {
            if (type.BaseType != null)
                type.BaseType = Map(type.BaseType);
            foreach (var iface in type.Interfaces)
                iface.InterfaceType = Map(iface.InterfaceType);
            foreach (var field in type.Fields)
            {
                field.FieldType = Map(field.FieldType);
                Attributes(field);
            }
            foreach (var property in type.Properties)
            {
                property.PropertyType = Map(property.PropertyType);
                foreach (var arg in property.Parameters)
                    arg.ParameterType = Map(arg.ParameterType);
                Attributes(property);
            }
            foreach (var evt in type.Events)
            {
                evt.EventType = Map(evt.EventType);
                Attributes(evt);
            }
            foreach (var method in type.Methods)
            {
                // Facades are compile-only ReferenceAssembly images. A retained
                // desktop derived constructor may still call the removed local
                // EndPoint::.ctor MethodDef in its stub IL. Drop all executable
                // IL rather than preserving a foreign owner or importing desktop
                // implementation behavior into the MCU profile.
                if (method.HasBody)
                {
                    method.Body.Instructions.Clear();
                    method.Body.ExceptionHandlers.Clear();
                    method.Body.Variables.Clear();
                    method.Body.InitLocals = false;
                    method.Body.MaxStackSize = 1;
                    method.Body.Instructions.Add(Mono.Cecil.Cil.Instruction.Create(Mono.Cecil.Cil.OpCodes.Ldnull));
                    method.Body.Instructions.Add(Mono.Cecil.Cil.Instruction.Create(Mono.Cecil.Cil.OpCodes.Throw));
                }
                method.ReturnType = Map(method.ReturnType);
                foreach (var arg in method.Parameters)
                {
                    arg.ParameterType = Map(arg.ParameterType);
                    Attributes(arg);
                }
                foreach (var generic in method.GenericParameters)
                foreach (var constraint in generic.Constraints)
                    constraint.ConstraintType = Map(constraint.ConstraintType);
                for (int i = 0; i < method.Overrides.Count; i++)
                    method.Overrides[i] = Method(method.Overrides[i]);
                Attributes(method);
            }
            foreach (var generic in type.GenericParameters)
            foreach (var constraint in generic.Constraints)
                constraint.ConstraintType = Map(constraint.ConstraintType);
            Attributes(type);
        }
        Attributes(assembly);
        Attributes(module);
        assembly.Write(destination);
    }
    files.Add(
        new
        {
            name = Path.GetFileName(path),
            inputSha256 = Hash(path),
            sha256 = Hash(destination),
            forwarded = removed.Select(t => t.FullName).ToArray(),
        }
    );
}
File.WriteAllText(
    Path.Combine(output, "profile.json"),
    JsonSerializer.Serialize(
        new
        {
            format = 1,
            framework = framework.Name.FullName,
            frameworkReferenceSha256 = Hash(Path.Combine(output, "NilFramework.Framework.reference.dll")),
            types = types.Keys.Order().ToArray(),
            providers = providerRecords,
            files,
        },
        new JsonSerializerOptions { WriteIndented = true }
    )
);
foreach (var provider in providers)
    provider.Dispose();
Console.WriteLine($"PROFILE {types.Count} System types -> {framework.Name.Name}");
return 0;
