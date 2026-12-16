using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.Loader;
using System.Text.Json;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

namespace NilFramework.Experiments.DotNetTypeSystem;

internal static class Program
{
    private static readonly Dictionary<ushort, OpCode> Codes = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(OpCode))
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(op => unchecked((ushort)op.Value));

    private static string Identity(Module module, int token) =>
        module.Assembly.GetName().Name + ":" + token.ToString("x8");

    private static string Identity(EcmaModule module, EntityHandle token) =>
        module.Assembly.GetName().Name + ":" + MetadataTokens.GetToken(token).ToString("x8");

    private static string Shape(Type type)
    {
        if (type.IsByRef)
            return "ref:" + Shape(type.GetElementType()!);
        if (type.IsPointer)
            return "ptr:" + Shape(type.GetElementType()!);
        if (type.IsArray)
            return (type.IsSZArray ? "array:" : "array" + type.GetArrayRank() + ":") + Shape(type.GetElementType()!);
        if (type.IsGenericParameter)
            return (type.DeclaringMethod == null ? "!" : "!!") + type.GenericParameterPosition;
        var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        return Identity(definition.Module, definition.MetadataToken)
            + (type.IsGenericType ? "<" + string.Join(",", type.GetGenericArguments().Select(Shape)) + ">" : "");
    }

    private static string Shape(TypeDesc type)
    {
        if (type is ByRefType byref)
            return "ref:" + Shape(byref.ParameterType);
        if (type is PointerType pointer)
            return "ptr:" + Shape(pointer.ParameterType);
        if (type is ArrayType array)
            return (array.IsSzArray ? "array:" : "array" + array.Rank + ":") + Shape(array.ElementType);
        if (type.GetTypeDefinition() is not EcmaType definition)
            throw new InvalidOperationException("Expected a closed metadata type: " + type);
        return Identity(definition.EcmaModule, definition.Handle)
            + (type.HasInstantiation ? "<" + string.Join(",", Shapes(type.Instantiation)) + ">" : "");
    }

    private static string Shape(MethodBase method)
    {
        var definition = method is MethodInfo info && info.IsGenericMethod ? info.GetGenericMethodDefinition() : method;
        return Identity(definition.Module, definition.MetadataToken)
            + "|"
            + Shape(method.DeclaringType!)
            + "|"
            + (method is MethodInfo result ? Shape(result.ReturnType) : Shape(typeof(void)))
            + "|"
            + string.Join(",", method.GetParameters().Select(p => Shape(p.ParameterType)))
            + "|"
            + (method.IsGenericMethod ? string.Join(",", method.GetGenericArguments().Select(Shape)) : "");
    }

    private static string Shape(MethodDesc method)
    {
        var definition = (EcmaMethod)method.GetTypicalMethodDefinition();
        return Identity(definition.Module, definition.Handle)
            + "|"
            + Shape(method.OwningType)
            + "|"
            + Shape(method.Signature.ReturnType)
            + "|"
            + string.Join(",", Enumerable.Range(0, method.Signature.Length).Select(i => Shape(method.Signature[i])))
            + "|"
            + string.Join(",", Shapes(method.Instantiation));
    }

    private static IEnumerable<string> Shapes(Instantiation arguments) =>
        Enumerable.Range(0, arguments.Length).Select(i => Shape(arguments[i]));

    private static TypeDesc Translate(ResolverContext context, Type type)
    {
        if (type.IsByRef)
            return context.GetByRefType(Translate(context, type.GetElementType()!));
        if (type.IsArray)
            return context.GetArrayType(
                Translate(context, type.GetElementType()!),
                type.IsSZArray ? -1 : type.GetArrayRank()
            );
        var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        var descriptor = context
            .Load(definition.Assembly.Location)
            .GetType(MetadataTokens.EntityHandle(definition.MetadataToken));
        return type.IsGenericType
            ? context.GetInstantiatedType(
                (MetadataType)descriptor,
                new Instantiation(type.GetGenericArguments().Select(t => Translate(context, t)).ToArray())
            )
            : descriptor;
    }

    private static IEnumerable<(int Offset, int Token, OperandType Kind)> Tokens(MethodBase method)
    {
        byte[] bytes = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        for (int offset = 0; offset < bytes.Length; )
        {
            int start = offset;
            ushort code = bytes[offset++];
            if (code == 0xfe)
                code = (ushort)(0xfe00 | bytes[offset++]);
            OpCode opcode = Codes[code];
            if (opcode.OperandType is OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType)
                yield return (start, BitConverter.ToInt32(bytes, offset), opcode.OperandType);
            offset += opcode.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(bytes, offset),
                _ => 4,
            };
        }
    }

    private static IEnumerable<MethodBase> Roots(Assembly application, Assembly library)
    {
        foreach (
            var method in application
                .GetTypes()
                .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
        )
            yield return method;
        Type[] choices = [typeof(int), typeof(string), typeof(long)];
        foreach (Type definition in library.GetTypes())
        {
            if (definition.IsInterface)
                continue;
            Type type = definition.IsGenericTypeDefinition
                ? definition.MakeGenericType(choices.Take(definition.GetGenericArguments().Length).ToArray())
                : definition;
            foreach (
                MethodBase method in type.GetMethods(
                        BindingFlags.Public
                            | BindingFlags.NonPublic
                            | BindingFlags.Instance
                            | BindingFlags.Static
                            | BindingFlags.DeclaredOnly
                    )
                    .Cast<MethodBase>()
                    .Concat(type.GetConstructors())
            )
            {
                if (method is MethodInfo generic && generic.IsGenericMethodDefinition)
                {
                    // Pick valid arguments for constrained roots and the two-argument overload probe.
                    Type argument =
                        generic.Name is "New" or "Device"
                            ? library.GetType("NilFramework.Tests.TypeSystem.Cell`1")!.MakeGenericType(typeof(int))
                        : generic.Name == "Value" ? typeof(int)
                        : typeof(string);
                    Type[] arguments =
                        generic.GetGenericArguments().Length == 2 ? [typeof(long), typeof(string)] : [argument];
                    yield return generic.MakeGenericMethod(arguments);
                }
                else
                    yield return method;
            }
        }
    }

    public static int Main(string[] args)
    {
        if (args.Length is not (3 or 5))
            throw new ArgumentException(
                "Usage: Probe <application.dll> <library.dll> <report.json> [twin.dll forwarder.dll]"
            );
        string appPath = Path.GetFullPath(args[0]),
            libPath = Path.GetFullPath(args[1]);
        var stopwatch = Stopwatch.StartNew();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        var library = AssemblyLoadContext.Default.LoadFromAssemblyPath(libPath);
        var application = AssemblyLoadContext.Default.LoadFromAssemblyPath(appPath);
        var entryType = application.GetType("NilFramework.Tests.TypeSystem.Entry")!;
        int clrResult = (int)entryType.GetMethod("Run")!.Invoke(null, null)!;
        int closedOverloadResult = (int)entryType.GetMethod("ClosedOverloads")!.Invoke(null, null)!;
        if (clrResult != 255 || closedOverloadResult != 124)
            throw new InvalidOperationException("Independent fixture oracle failed");
        using var context = new ResolverContext(
            new[] { appPath, libPath }.Concat(args.Skip(3).Select(Path.GetFullPath))
        );
        var checks = new List<object>();
        foreach (MethodBase root in Roots(application, library))
        {
            var module = context.Load(root.AssemblyLocation());
            Type[] typeArguments = root.DeclaringType!.GetGenericArguments(),
                methodArguments = root.IsGenericMethod ? root.GetGenericArguments() : [];
            var types = new Instantiation(typeArguments.Select(t => Translate(context, t)).ToArray());
            var methods = new Instantiation(methodArguments.Select(t => Translate(context, t)).ToArray());
            foreach (var item in Tokens(root))
            {
                var handle = MetadataTokens.EntityHandle(item.Token);
                string actual,
                    expected;
                if (item.Kind == OperandType.InlineMethod)
                {
                    var resolved = module.GetMethod(handle).InstantiateSignature(types, methods);
                    actual = Shape(resolved);
                    expected = Shape(root.Module.ResolveMethod(item.Token, typeArguments, methodArguments)!);
                }
                else if (item.Kind == OperandType.InlineField)
                {
                    var field = module.GetField(handle).InstantiateSignature(types, methods);
                    var definition = (EcmaField)field.GetTypicalFieldDefinition();
                    actual =
                        Identity(definition.Module, definition.Handle)
                        + "|"
                        + Shape(field.OwningType)
                        + "|"
                        + Shape(field.FieldType);
                    var oracle = root.Module.ResolveField(item.Token, typeArguments, methodArguments)!;
                    expected =
                        Identity(oracle.Module, oracle.MetadataToken)
                        + "|"
                        + Shape(oracle.DeclaringType!)
                        + "|"
                        + Shape(oracle.FieldType);
                }
                else
                {
                    actual = Shape(module.GetType(handle).InstantiateSignature(types, methods));
                    expected = Shape(root.Module.ResolveType(item.Token, typeArguments, methodArguments));
                }
                if (actual != expected)
                    throw new InvalidOperationException(
                        $"{root}, IL_{item.Offset:x4}:\nupstream {actual}\nCLR      {expected}"
                    );
                checks.Add(
                    new
                    {
                        method = root.ToString(),
                        item.Offset,
                        token = item.Token.ToString("x8"),
                        kind = item.Kind.ToString(),
                        resolution = actual,
                    }
                );
            }
        }
        // Constraints are an explicit pass in upstream; token resolution alone does not validate them.
        var functionType = library.GetType("NilFramework.Tests.TypeSystem.Functions")!;
        var cell = library.GetType("NilFramework.Tests.TypeSystem.Cell`1")!.MakeGenericType(typeof(int));
        foreach (string constraint in new[] { "Reference", "Value", "New", "Device" })
        foreach (var type in new[] { typeof(string), typeof(int), typeof(int?), cell })
        {
            var reference = functionType.GetMethod(constraint)!;
            var referenceDefinition = context
                .Load(libPath)
                .GetMethod(MetadataTokens.EntityHandle(reference.MetadataToken));
            bool oracle;
            try
            {
                reference.MakeGenericMethod(type);
                oracle = true;
            }
            catch (ArgumentException)
            {
                oracle = false;
            }
            bool actual = context
                .GetInstantiatedMethod(referenceDefinition, new Instantiation([Translate(context, type)]))
                .CheckConstraints();
            if (actual != oracle)
                throw new InvalidOperationException("Generic constraint disagreement");
            checks.Add(
                new
                {
                    constraint,
                    type = type.FullName,
                    accepted = actual,
                }
            );
        }
        var contract = library.GetType("NilFramework.Tests.TypeSystem.ICell`1")!.MakeGenericType(typeof(int));
        var mapping = cell.GetInterfaceMap(contract);
        var cellType = Translate(context, cell);
        var interfaceType = Translate(context, contract);
        for (int i = 0; i < mapping.InterfaceMethods.Length; i++)
        {
            var declaration = interfaceType.GetMethods().Single(m => m.Name == mapping.InterfaceMethods[i].Name);
            var implementation = context
                .GetVirtualMethodAlgorithmForType(cellType)
                .ResolveInterfaceMethodToVirtualMethodOnType(declaration, cellType);
            if (Shape(implementation) != Shape(mapping.TargetMethods[i]))
                throw new InvalidOperationException("Explicit generic interface mapping disagreement");
            checks.Add(new { explicitInterface = declaration.Name, implementation = Shape(implementation) });
        }
        var baseKind = Translate(context, cell.BaseType!).GetMethods().Single(m => m.Name == "Kind");
        var overrideKind = context
            .GetVirtualMethodAlgorithmForType(cellType)
            .FindVirtualFunctionTargetMethodOnObjectType(baseKind, cellType);
        if (Shape(overrideKind) != Shape(cell.GetMethod("Kind")!))
            throw new InvalidOperationException("Generic base virtual slot disagreement");
        checks.Add(new { virtualOverride = Shape(overrideKind) });
        if (args.Length == 5)
        {
            var twin = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[3]));
            var twinCell = Translate(
                context,
                twin.GetType("NilFramework.Tests.TypeSystem.Cell`1")!.MakeGenericType(typeof(int))
            );
            if (
                ReferenceEquals(cellType, twinCell)
                || Shape(cellType) == Shape(twinCell)
                || !ReferenceEquals(cellType, Translate(context, cell))
            )
                throw new InvalidOperationException("Assembly-scoped identity/interning failed");
            checks.Add(new { assemblyScopedTypes = true, internedClosedTypes = true });
            var forwarder = context.Load(Path.GetFullPath(args[4]));
            var forwarded = forwarder.GetType("NilFramework.Tests.TypeSystem", "Functions", throwIfNotFound: true);
            if (!ReferenceEquals(forwarded, Translate(context, functionType)))
                throw new InvalidOperationException("Type forwarding failed");
            checks.Add(new { typeForwarder = Shape(forwarded) });
        }
        bool missingRejected = false,
            shadowRejected = false,
            budgetRejected = false,
            versionRejected = false,
            targetLayoutRejected = false;
        try
        {
            context.ResolveAssembly(
                AssemblyNameInfo.Parse("Missing.Library, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null")
            );
        }
        catch (FileNotFoundException)
        {
            missingRejected = true;
        }
        try
        {
            using var duplicate = new ResolverContext([appPath, appPath]);
        }
        catch (InvalidOperationException)
        {
            shadowRejected = true;
        }
        var wrongVersion = AssemblyName.GetAssemblyName(libPath);
        wrongVersion.Version = new Version(99, 0, 0, 0);
        try
        {
            context.ResolveAssembly(AssemblyNameInfo.Parse(wrongVersion.FullName!));
        }
        catch (InvalidOperationException)
        {
            versionRejected = true;
        }
        try
        {
            using var bounded = new ResolverContext([appPath], 1);
            bounded.Load(libPath);
        }
        catch (InvalidOperationException)
        {
            budgetRejected = true;
        }
        try
        {
            context.GetLayoutAlgorithmForType((DefType)cellType);
        }
        catch (NotSupportedException)
        {
            targetLayoutRejected = true;
        }
        if (!missingRejected || !shadowRejected || !budgetRejected || !versionRejected || !targetLayoutRejected)
            throw new InvalidOperationException("Resolver input/layout policy failed");
        var report = new
        {
            result = "pass",
            hostOnly = true,
            productionCompilerChanged = false,
            targetLayoutComputed = false,
            loadedModules = context.LoadedModules,
            elapsedMilliseconds = stopwatch.ElapsedMilliseconds,
            managedAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocated,
            clrResult,
            closedOverloadResult,
            missingRejected,
            shadowRejected,
            budgetRejected,
            versionRejected,
            targetLayoutRejected,
            checks,
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2]))!);
        File.WriteAllText(
            args[2],
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }) + "\n"
        );
        Console.WriteLine(
            $"PASS {checks.Count} resolver/constraint/dispatch comparisons; {context.LoadedModules} host modules"
        );
        return 0;
    }

    private static string AssemblyLocation(this MethodBase method) => method.Module.Assembly.Location;
}
