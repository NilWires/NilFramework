// The debug map: the file <output>.nilframework.json that Program.cs writes next to the LLVM module.
//
// The DWARF information in the module describes functions, lines and local variables, but the generated code
// stores managed objects in a form a native debugger does not understand. The debug map tells the debugger
// (the debug adapter under debugger/) what DWARF does not: the managed name of each generated function, the
// names and managed types of arguments and locals, the fields of each class, struct and static storage block
// with their byte offsets, which descriptor symbol identifies which type, where the USB debug points are, and
// some facts about the compilation itself.
//
// The offsets are not read back from LLVM. The functions DebugShape and DebugLayout compute them from the
// compiler's own layouts with the usual C rule (each field at the next multiple of its alignment), which is
// what LLVM applies to the struct types the emitter declares.
//
// DebugMap() has to be called after Compile(), on the same compiler instance.
using System.Security.Cryptography;
using System.Text.Json;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>Rounds <paramref name="value"/> up to a multiple of <paramref name="align"/>.</summary>
    private static int DebugAlign(int value, int align) => (value + align - 1) / align * align;

    /// <summary>The size and the alignment, in bytes, of a field or variable of this type in memory.</summary>
    private (int Bytes, int Align) DebugShape(CliType type)
    {
        // A struct is stored inline; its shape is that of its fields.
        if (type.Kind == TypeKind.ValueType)
            return DebugLayout(Layout(type)).Shape;
        // A managed reference to a location is two pointers wide.
        if (type.IsByRef)
            return (pointerBits / 4, pointerBits / 8);
        if (type.IsReference)
            return (pointerBits / 8, pointerBits / 8);
        // Primitives are stored at the width they have on the evaluation stack: 4 bytes, or 8 for the 64-bit
        // types. Bits reports 32 for the small integer types as well.
        return (type.Bits / 8, type.Bits / 8);
    }

    /// <summary>
    /// Computes where the fields of a class or struct lie in memory.
    /// </summary>
    /// <returns>
    /// Shape: the total size (rounded up to the alignment, at least 1) and the alignment. Fields: one JSON
    /// object per instance field with its name, byte offset from the start of the object and type hint; for a
    /// class the fields of the base classes come first.
    /// </returns>
    private ((int Bytes, int Align) Shape, List<object> Fields) DebugLayout(ClassLayout layout)
    {
        // offset: where the next field would start. align: the largest alignment seen so far.
        int offset = 0,
            align = 1;
        var fields = new List<object>();
        // A struct starts at offset 0. An object starts with whatever its base contributes.
        if (!layout.ValueType)
        {
            // A base class defined in this assembly: its fields come first, and the derived fields follow
            // its (padded) size.
            if (layout.Base is { Definition.IsNil: false } parent)
            {
                var inherited = DebugLayout(Layout(parent));
                offset = inherited.Shape.Bytes;
                align = inherited.Shape.Align;
                fields.AddRange(inherited.Fields);
            }
            // A class that derives directly from one of the runtime's built-in exception types: the object
            // starts with the runtime's HaException. The sizes listed are those of its members in order:
            // type descriptor, message, inner exception, parameter name (pointers), the 32-bit default-message
            // word, the pointer to the type's message text and its 32-bit length. Each member is as aligned
            // as it is large.
            else if (layout.Base?.Kind == TypeKind.Exception)
            {
                foreach (
                    int size in new[]
                    {
                        pointerBits / 8,
                        pointerBits / 8,
                        pointerBits / 8,
                        pointerBits / 8,
                        4,
                        pointerBits / 8,
                        4,
                    }
                )
                {
                    offset = DebugAlign(offset, size) + size;
                    align = Math.Max(align, size);
                }
                offset = DebugAlign(offset, align);
            }
            // Any other class: the object header alone, which is the pointer to the type descriptor.
            else
            {
                offset = align = pointerBits / 8;
            }
        }
        // The class's or struct's own fields, each at the next offset that satisfies its alignment.
        foreach (var field in layout.Fields)
        {
            var shape = DebugShape(field.Type);
            offset = DebugAlign(offset, shape.Align);
            fields.Add(
                new
                {
                    name = field.Name,
                    offset,
                    type = DebugHint(field.Type),
                }
            );
            offset += shape.Bytes;
            align = Math.Max(align, shape.Align);
        }
        return ((DebugAlign(Math.Max(offset, 1), align), align), fields);
    }

    /// <summary>
    /// Describes a type for the debugger as a JSON object: <c>kind</c> is the name of the
    /// <see cref="TypeKind"/>; <c>name</c> the full name of the type definition, or the kind again for a
    /// built-in type; <c>symbol</c> the symbol of its type descriptor when it has a definition and is not a
    /// delegate; <c>element</c> the same description of the element type of an array, managed pointer or box.
    /// </summary>
    private object DebugHint(CliType type) =>
        new
        {
            kind = type.Kind.ToString(),
            name = type.Definition.IsNil ? type.Kind.ToString() : TypeName(type.Definition),
            symbol = type.Definition.IsNil || type.Kind == TypeKind.Delegate ? null : type.Symbol + "_info",
            element = type.Element == null ? null : DebugHint(type.Element),
        };

    /// <summary>
    /// The name under which the runtime context pointer of a method is visible to the debugger. The emitter
    /// declares an artificial DWARF local variable of this name for it (LlvmEmitter.cs), and the debug map
    /// lists the name per function. The name is <c>__nilframework_context</c>, extended with underscores until
    /// it differs from every parameter and every local variable of the method.
    /// </summary>
    private string DebugContextName(MethodModel method)
    {
        // The parameter names from the metadata plus, when a PDB is available, the local variable names.
        var names = metadata
            .GetMethodDefinition(method.Handle)
            .GetParameters()
            .Select(metadata.GetParameter)
            .Select(parameter => metadata.GetString(parameter.Name))
            .ToHashSet();
        if (pdb != null)
            foreach (var scope in pdb.GetLocalScopes(method.Handle))
            foreach (var localHandle in pdb.GetLocalScope(scope).GetLocalVariables())
                names.Add(pdb.GetString(pdb.GetLocalVariable(localHandle).Name));
        string name = "__nilframework_context";
        while (names.Contains(name))
            name += "_";
        return name;
    }

    /// <summary>
    /// Returns the debug map of the compiled program as indented JSON text. Call it after
    /// <see cref="Compile"/>: it reports the state the compilation left behind. The text does not depend on
    /// the culture of the host.
    /// </summary>
    public string DebugMap() => Invariant(DebugMapInvariant);

    /// <summary>Builds the debug map; <see cref="DebugMap"/> runs it under the invariant culture.</summary>
    private string DebugMapInvariant()
    {
        // "methods": generated function symbol -> full managed method name. Imported native functions have
        // no generated body and are left out here and below.
        var methodNames = methods
            .Values.Where(method => !method.Native)
            .ToDictionary(method => method.Symbol, method => method.Name);
        // "scopedVariables": per function, the PDB's local variables with the source line range of their scope.
        var scopedVariables = new Dictionary<string, List<object>>();
        // "variables": per function, the type hint of every argument and local by name.
        var variables = new Dictionary<string, Dictionary<string, object>>();
        foreach (var method in methods.Values.Where(method => !method.Native))
        {
            var names = new Dictionary<string, object>();
            // Arguments. method.Arguments includes "this" at index 0 for an instance method, while the Param table
            // numbers the declared parameters from 1 (sequence 0 is the return value). So argument i is
            // parameter i + 1 of a static method and parameter i of an instance method. A parameter without a
            // row in the Param table is called arg<i>.
            for (int i = 0; i < method.Arguments.Length; i++)
            {
                int sequence = method.IsStatic ? i + 1 : i;
                string name =
                    !method.IsStatic && i == 0
                        ? "this"
                        : metadata
                            .GetMethodDefinition(method.Handle)
                            .GetParameters()
                            .Select(metadata.GetParameter)
                            .Where(parameter => parameter.SequenceNumber == sequence)
                            .Select(parameter => metadata.GetString(parameter.Name))
                            .FirstOrDefault()
                            ?? $"arg{i}";
                names[name] = DebugHint(method.Arguments[i]);
            }
            var scopes = new List<object>();
            // The sequence points of the method (IL offset -> source line), without the hidden ones.
            // Empty when there is no PDB.
            var points = pdb?.GetMethodDebugInformation(method.Handle)
                .GetSequencePoints()
                .Where(point => !point.IsHidden)
                .ToArray()
                ?? [];
            // Local slot index -> name, from the PDB. Two variables in different scopes can share
            // a slot; the first name found is kept here, and every variable is listed in "scopedVariables".
            var localNames = new Dictionary<int, string>();
            if (pdb != null)
                foreach (var scope in pdb.GetLocalScopes(method.Handle))
                foreach (var localHandle in pdb.GetLocalScope(scope).GetLocalVariables())
                {
                    var local = pdb.GetLocalVariable(localHandle);
                    localNames.TryAdd(local.Index, pdb.GetString(local.Name));
                    // A scope is a range of IL offsets. Translate it to source lines: the line of the last
                    // sequence point at or before its start, and of the last one before its end. With no such
                    // point the default value gives line 0.
                    var localScope = pdb.GetLocalScope(scope);
                    int start = points.LastOrDefault(point => point.Offset <= localScope.StartOffset).StartLine;
                    int end = points
                        .LastOrDefault(point => point.Offset < localScope.StartOffset + localScope.Length)
                        .StartLine;
                    scopes.Add(
                        new
                        {
                            name = pdb.GetString(local.Name),
                            type = DebugHint(method.Locals[local.Index]),
                            startLine = start,
                            endLine = end,
                        }
                    );
                }
            // Locals, by PDB name or local<i> when the PDB has none (a compiler-generated temporary, or no PDB).
            for (int i = 0; i < method.Locals.Length; i++)
                names[localNames.GetValueOrDefault(i, $"local{i}")] = DebugHint(method.Locals[i]);
            variables[method.Symbol] = names;
            scopedVariables[method.Symbol] = scopes;
        }
        // "types": descriptor symbol -> name, kind, size and fields of every class and struct that has a layout.
        var types = layouts
            .Values.ToArray()
            .ToDictionary(
                classLayout => classLayout.Symbol + "_info",
                classLayout =>
                {
                    var layout = DebugLayout(classLayout);
                    return new
                    {
                        name = classLayout.Name,
                        kind = classLayout.ValueType ? "struct" : "object",
                        size = layout.Shape.Bytes,
                        fields = layout.Fields,
                    };
                }
            );
        // "staticTypes": the same for the block that holds the static fields of a class. The block starts with
        // the runtime's HaStatic header (StaticInitialization.cs declares the matching LLVM type): three
        // pointers (type descriptor, next block, an error object) and a 32-bit state, so the first field
        // can start at three pointer sizes plus 4, rounded up to its alignment.
        var staticTypes = statics.Values.ToDictionary(
            staticLayout => staticLayout.Symbol + "_info",
            staticLayout =>
            {
                int pointerBytes = pointerBits / 8,
                    offset = pointerBytes * 3 + 4,
                    align = pointerBytes;
                var fields = new List<object>();
                foreach (var field in staticLayout.Fields)
                {
                    var shape = DebugShape(field.Type);
                    offset = DebugAlign(offset, shape.Align);
                    fields.Add(
                        new
                        {
                            name = metadata.GetString(metadata.GetFieldDefinition(field.Handle).Name),
                            offset,
                            type = DebugHint(field.Type),
                        }
                    );
                    offset += shape.Bytes;
                    align = Math.Max(align, shape.Align);
                }
                return new
                {
                    name = TypeName(staticLayout.Type.Definition),
                    size = DebugAlign(offset, align),
                    fields,
                };
            }
        );
        // "boxes": descriptor symbol of a boxed value type -> the type inside the box.
        var boxes = boxedValues.ToDictionary(boxedType => BoxSymbol(boxedType) + "_info", DebugHint);
        // "contextVariables": per function, the name of the variable that holds the runtime context. Only
        // code compiled with the object profile has a context.
        var contextVariables = objects
            ? methods.Values.Where(method => !method.Native).ToDictionary(method => method.Symbol, DebugContextName)
            : new Dictionary<string, string>();
        // "entryPoint": the result kind and argument kinds of the entry function ha_entry. A Main(string[])
        // is entered without arguments.
        var entryMethod = methods.Values.Single(method => method.Symbol == "ha_entry");
        var entryPoint = new
        {
            returnKind = entryMethod.Signature.ReturnType.Kind.ToString(),
            arguments = EntryTakesArguments(entryMethod)
                ? []
                : entryMethod.Arguments.Select(argument => argument.Kind.ToString()).ToArray(),
        };
        // "compilation": size figures of this compilation, the limits it ran under and which optional runtime
        // features the program turned out to use.
        var compilation = new
        {
            reachableMethods = methods.Count,
            constructedGenericTypes = signatures.ConstructedTypeCount,
            limits,
            stackTrace = stackTraceEnabled,
            weakReferences = weakReferencesEnabled,
        };
        // "resolver": how method, field and dispatch bindings were resolved (ResolverBridge.cs): the mode, the
        // resolver's name, the counters of the legacy code paths and the record of every resolver query.
        var resolver = new
        {
            mode = resolverMode.ToString(),
            provider = bindingResolver?.Name,
            declarationSignatureSelections,
            legacyMethodBindings,
            legacyFieldBindings,
            legacyDispatchBindings,
            checks = bindingAudit,
        };
        // The document. Besides the parts built above: the C names of the methods exported to native code, the
        // USB debug points (UsbDebug.cs), the pointer width and the SHA-256 of the compiled assembly, by which
        // a consumer can tell whether the map belongs to a given assembly. MaxDepth is set to 16384; the
        // serializer's default is 64 levels of nesting.
        return JsonSerializer.Serialize(
            new
            {
                schemaVersion = 1,
                entryPoint,
                compilation,
                resolver,
                nativeExports = marshalExports.Values.ToArray(),
                usbDebug,
                usbPoints = usbPoints.Select(point => new
                {
                    symbol = point.Symbol,
                    method = point.Method,
                    file = point.File,
                    line = point.Line,
                }),
                scopedVariables,
                staticTypes,
                boxes,
                contextVariables,
                pointerBits,
                assemblySha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(assemblyPath))),
                methods = methodNames,
                variables,
                types,
            },
            new JsonSerializerOptions { WriteIndented = true, MaxDepth = 16384 }
        );
    }
}
