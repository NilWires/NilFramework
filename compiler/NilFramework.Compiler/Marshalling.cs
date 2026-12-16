// Explicit native marshalling: the wire contract between managed code and the statically linked C code.
//
// A DllImport marked [NativeMarshalling], a method marked [NativeExport] and a delegate registered with
// CallbackRuntime.RegisterMarshalled do not pass strings and structs in their managed layout. They use a "wire"
// form: a string is a UTF-8 view (pointer + length, HaUtf8View in C) and a sequential struct is a C struct with
// fixed-width fields. This file holds the part of the contract that the three cases share:
//   - validation and registration of the types that cross the boundary (RememberMarshalType),
//   - the names and the LLVM and C spellings of the wire types,
//   - the LLVM descriptors (%ha_marshal_type) that the runtime functions ha_marshal_pack and ha_marshal_unpack
//     walk to convert a value between the managed and the wire form (EmitMarshallingTypes),
//   - the wrapper functions of marshalled imports (EmitMarshalImports),
//   - the C header (.interop.h) that states the same contract for the C side (InteropHeader).
// Exports are emitted by MarshalExports.cs and marshalled callbacks by MarshalCallbacks.cs. The runtime side is
// runtime/src/marshalling.c with the declarations in runtime/include/nilframework_marshalling.h.
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;
using System.Text.RegularExpressions;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// The structs that cross the native boundary, each with the name of its LLVM wire struct type
    /// ("ha_native_" + type symbol, without the leading '%'). Filled by <see cref="RememberMarshalType"/>.
    /// </summary>
    private readonly Dictionary<CliType, string> marshalStructs = [];

    /// <summary>
    /// The delegate types registered as marshalled callbacks, each with the base name ("ha_mcb_N") of the
    /// symbols that <see cref="EmitMarshalCallbacks"/> generates for it.
    /// </summary>
    private readonly Dictionary<CliType, string> marshalCallbacks = [];

    /// <summary>
    /// The methods marked [NativeExport], each with the C function name under which it is exported.
    /// Filled by <see cref="DiscoverMarshalExports"/>.
    /// </summary>
    private readonly Dictionary<MethodDefinitionHandle, string> marshalExports = [];

    /// <summary>
    /// Tells whether a method carries NilFramework.Interop.NativeMarshallingAttribute. Only an attribute whose
    /// constructor is a method definition of the compiled assembly is recognised.
    /// </summary>
    private bool HasNativeMarshalling(MethodDefinition method) =>
        method
            .GetCustomAttributes()
            .Any(attributeHandle =>
            {
                var constructor = metadata.GetCustomAttribute(attributeHandle).Constructor;
                return constructor.Kind == HandleKind.MethodDefinition
                    && TypeName(metadata.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType())
                        == "NilFramework.Interop.NativeMarshallingAttribute";
            });

    /// <summary>
    /// Tells whether a type may be a by-value argument or the result of a marshalled callback or export:
    /// a scalar of the native call ABI (see <see cref="NativeScalar"/>), a string or a struct. A struct still
    /// has to pass <see cref="RememberMarshalType"/>.
    /// </summary>
    private static bool MarshalArgument(CliType type) =>
        NativeScalar(type) || type.Kind is TypeKind.String or TypeKind.ValueType;

    /// <summary>
    /// Checks that a type can cross the native boundary and, for a struct, registers it in
    /// <see cref="marshalStructs"/> together with every struct nested in its fields.
    /// </summary>
    /// <param name="type">The managed type of an argument, a result or a struct field.</param>
    /// <param name="depth">The number of structs that enclose <paramref name="type"/>; 0 for a signature type.</param>
    /// <param name="field">True when <paramref name="type"/> is the type of a struct field.</param>
    private void RememberMarshalType(CliType type, int depth = 0, bool field = false)
    {
        // IntPtr/UIntPtr have no fixed wire width, so they are refused here although the scalar ABI takes them.
        if (type.IsNativeInteger)
            throw new CompilationException(
                "Native-sized integers are supported in scalar C ABI calls; explicit wire marshalling requires a fixed-width integer or an owner-checked native adapter"
            );
        if (depth > 8)
            throw new CompilationException("Native struct nesting exceeds 8");
        // Types with a descriptor supplied by the runtime need no registration. A struct field may also be one of
        // the narrow integer kinds (byte, sbyte, short, ushort, char, bool), which have 1- and 2-byte wire types.
        if (type == CliType.Void || NativeScalar(type) || type == CliType.String || (field && type.IsInteger))
            return;
        // What remains must be a non-generic struct defined in the compiled assembly.
        if (type.Kind != TypeKind.ValueType || type.Definition.IsNil || (type.GenericArguments?.Length ?? 0) != 0)
            throw new CompilationException(
                "Explicit marshalling supports numeric values, strings and non-generic sequential structs; arrays/classes/pointers need an adapter"
            );
        // The nesting above this struct plus the nesting inside it must stay under 8 levels; the runtime
        // refuses deeper descriptors (valid() in marshalling.c).
        if (depth + MarshalDepth(type) >= 8)
            throw new CompilationException("Native struct nesting exceeds 8 levels");
        // The struct was validated and registered by an earlier use.
        if (marshalStructs.ContainsKey(type))
            return;
        var definition = metadata.GetTypeDefinition(type.Definition);
        // The explicit Pack and Size of [StructLayout]; both are 0 when the attribute does not set them.
        var packing = definition.GetLayout();
        // The wire struct is laid out by the C compiler's default rules, so the managed declaration must not ask
        // for anything else: sequential layout, no Pack, no Size, the default CharSet, and not a ref struct.
        if (
            (definition.Attributes & TypeAttributes.LayoutMask) != TypeAttributes.SequentialLayout
            || packing.PackingSize != 0
            || packing.Size != 0
            || (definition.Attributes & TypeAttributes.StringFormatMask) != 0
            || IsByRefLike(type)
        )
            throw new CompilationException(
                "Marshalled structs require sequential layout, default packing and no explicit Size"
            );
        var layout = Layout(type);
        // The runtime accepts 1..32 fields in a struct descriptor.
        if (layout.Fields.Count == 0 || layout.Fields.Count > 32)
            throw new CompilationException("Marshalled structs require 1..32 fields");
        // Two managed field names may differ only in characters that Identifier() replaces by '_'.
        if (layout.Fields.Select(structField => WireField(structField.Name)).Distinct().Count() != layout.Fields.Count)
            throw new CompilationException("Native field names collide after C identifier conversion");
        string name = "ha_native_" + type.Symbol;
        marshalStructs.Add(type, name);
        // Check every field type one nesting level deeper; nested structs are registered by the recursion.
        foreach (var structField in layout.Fields)
        {
            if (!metadata.GetFieldDefinition(structField.Handle).GetMarshallingDescriptor().IsNil)
                throw new CompilationException("MarshalAs fields are not supported by explicit native marshalling");
            RememberMarshalType(structField.Type, depth + 1, true);
        }
        // The same size limits are enforced by the runtime when it validates a descriptor.
        if (MeasureMarshalType(type, true).Size > 1024 || MeasureMarshalType(type, false).Size > 4096)
            throw new CompilationException("Marshalled struct exceeds the 1024-byte native / 4096-byte managed limit");
    }

    /// <summary>
    /// Computes the size and alignment in bytes of a marshalled type, in its wire form when
    /// <paramref name="native"/> is true and in its managed storage form otherwise. The compiler uses the result
    /// only for the size limits; the offsets in the emitted descriptors are computed by LLVM.
    /// </summary>
    private (int Size, int Align) MeasureMarshalType(CliType type, bool native)
    {
        if (type.Kind == TypeKind.ValueType)
        {
            // C struct layout: each field starts at the next multiple of its alignment, and the total size is
            // rounded up to the largest field alignment.
            int size = 0,
                alignment = 1;
            foreach (var structField in Layout(type).Fields)
            {
                var field = MeasureMarshalType(structField.Type, native);
                alignment = Math.Max(alignment, field.Align);
                size = (size + field.Align - 1) & ~(field.Align - 1);
                size += field.Size;
            }
            return ((size + alignment - 1) & ~(alignment - 1), alignment);
        }
        // A wire string is HaUtf8View { pointer, int32 length }: 8 bytes with 32-bit pointers, 16 with 64-bit
        // ones. A managed string is one object reference.
        if (type == CliType.String)
            return native ? (pointerBits == 32 ? 8 : 16, pointerBits / 8) : (pointerBits / 8, pointerBits / 8);
        // The narrow integer kinds take 1 or 2 bytes on the wire; every other case uses the width from Bits.
        int bytes =
            native && type.Kind is TypeKind.Byte or TypeKind.SByte or TypeKind.Boolean ? 1
            : native && type.Kind is TypeKind.Int16 or TypeKind.UInt16 or TypeKind.Char ? 2
            : type.Bits / 8;
        return (bytes, bytes);
    }

    /// <summary>
    /// Validates a delegate type for CallbackRuntime.RegisterMarshalled, registers the types of its signature
    /// and returns the base name of the symbols generated for it (see <see cref="EmitMarshalCallbacks"/>).
    /// </summary>
    private string MarshalCallbackName(CliType type)
    {
        var (result, args) = DelegateSignature(type);
        // For a delegate declared in the compiled assembly, look at the parameters of its Invoke method:
        // MarshalAs and [In]/[Out] would ask for a conversion that this contract does not perform.
        if (
            !type.Definition.IsNil
            && metadata
                .GetTypeDefinition(type.Definition)
                .GetMethods()
                .Select(metadata.GetMethodDefinition)
                .Single(method => metadata.GetString(method.Name) == "Invoke")
                .GetParameters()
                .Select(metadata.GetParameter)
                .Any(parameter =>
                    !parameter.GetMarshallingDescriptor().IsNil
                    || (parameter.Attributes & (ParameterAttributes.In | ParameterAttributes.Out)) != 0
                )
        )
            throw new CompilationException(
                "Marshalled callbacks use value arguments without MarshalAs/In/Out annotations"
            );
        // The runtime callback signature (HaMarshalSignature) has room for four arguments.
        if (
            args.Length > 4
            || args.Any(argumentType => !MarshalArgument(argumentType))
            || (result != CliType.Void && !MarshalArgument(result))
        )
            throw new CompilationException(
                "Marshalled callbacks support <=4 numeric/string/sequential-struct arguments and numeric/string/struct/void results"
            );
        foreach (var signatureType in args.Append(result))
            RememberMarshalType(signatureType);
        // One set of symbols per delegate type, numbered in the order of first use.
        if (!marshalCallbacks.TryGetValue(type, out var name))
            marshalCallbacks.Add(type, name = "ha_mcb_" + marshalCallbacks.Count);
        return name;
    }

    /// <summary>Turns a metadata name into a C identifier by replacing every other character with '_'.</summary>
    private static string Identifier(string name) => Regex.Replace(name, "[^A-Za-z0-9_]", "_");

    /// <summary>
    /// Returns the name of a type as <see cref="TypeName"/> gives it for a top-level type, with the names of
    /// nested types appended after '_'. The result is not yet a C identifier; see <see cref="Identifier"/>.
    /// </summary>
    private string QualifiedInteropName(TypeDefinitionHandle typeHandle)
    {
        var definition = metadata.GetTypeDefinition(typeHandle);
        var parent = definition.GetDeclaringType();
        return parent.IsNil
            ? TypeName(typeHandle)
            : QualifiedInteropName(parent) + "_" + metadata.GetString(definition.Name);
    }

    /// <summary>The C typedef name of the wire struct of a marshalled struct, as written to the header.</summary>
    private string WireCName(CliType type) => "HaNative_" + Identifier(QualifiedInteropName(type.Definition));

    /// <summary>The C member name of a managed field in the wire struct.</summary>
    private static string WireField(string name) => "f_" + Identifier(name);

    /// <summary>
    /// The symbol of the %ha_marshal_type descriptor of a type. A struct has a descriptor generated by
    /// <see cref="EmitMarshallingTypes"/>; every other type uses a constant defined by the runtime.
    /// </summary>
    private string MarshalTypeInfo(CliType type) =>
        type.Kind == TypeKind.ValueType
            ? "ha_mt_" + type.Symbol
            : "ha_mt_"
                + (
                    type.Kind switch
                    {
                        // The suffixes are the names of the ha_mt_* constants in marshalling.c.
                        TypeKind.Void => "void",
                        TypeKind.Int32 => "i32",
                        TypeKind.UInt32 => "u32",
                        TypeKind.Int64 => "i64",
                        TypeKind.UInt64 => "u64",
                        TypeKind.Single => "f32",
                        TypeKind.Double => "f64",
                        TypeKind.String => "string",
                        TypeKind.Byte => "u8",
                        TypeKind.SByte => "i8",
                        TypeKind.Int16 => "i16",
                        TypeKind.UInt16 => "u16",
                        TypeKind.Char => "char",
                        TypeKind.Boolean => "bool",
                        _ => throw new CompilationException("Unsupported marshal type"),
                    }
                );

    /// <summary>
    /// The LLVM type of the wire form of a marshalled type. Requires a struct to be registered in
    /// <see cref="marshalStructs"/>.
    /// </summary>
    private string WireType(CliType type) =>
        type.Kind == TypeKind.ValueType
            ? "%" + marshalStructs[type]
            : type.Kind switch
            {
                TypeKind.String => "%ha_utf8_view",
                TypeKind.Byte or TypeKind.SByte or TypeKind.Boolean => "i8",
                TypeKind.Int16 or TypeKind.UInt16 or TypeKind.Char => "i16",
                _ => type.Llvm,
            };

    /// <summary>The C type of the wire form of a marshalled type, as written to the header.</summary>
    private string WireCType(CliType type) =>
        type.Kind == TypeKind.ValueType
            ? WireCName(type)
            : type.Kind switch
            {
                TypeKind.String => "HaUtf8View",
                TypeKind.Int32 => "int32_t",
                TypeKind.UInt32 => "uint32_t",
                TypeKind.Int64 => "int64_t",
                TypeKind.UInt64 => "uint64_t",
                TypeKind.Single => "float",
                TypeKind.Double => "double",
                TypeKind.Byte or TypeKind.Boolean => "uint8_t",
                TypeKind.SByte => "int8_t",
                TypeKind.Int16 => "int16_t",
                TypeKind.UInt16 or TypeKind.Char => "uint16_t",
                TypeKind.Void => "void",
                _ => throw new CompilationException("Unsupported C wire type"),
            };

    /// <summary>
    /// The symbol of the wrapper that <see cref="EmitMarshalImports"/> generates for a marshalled import. Managed
    /// callers call this wrapper in place of the C function; the number is the metadata row of the method.
    /// </summary>
    private static string MarshalImportName(MethodModel method) =>
        "ha_marshal_import_" + MetadataTokens.GetRowNumber(method.Identity);

    /// <summary>
    /// Tells whether a value crosses the boundary as a pointer to its wire form (a string or a struct) and not
    /// by value as a scalar.
    /// </summary>
    private static bool ComplexMarshal(CliType type) => type.Kind is TypeKind.String or TypeKind.ValueType;

    /// <summary>
    /// Returns the LLVM declaration of the C function behind a marshalled import. Its shape is fixed by the
    /// contract: it returns an i32 status (0 is success), takes the marshal frame first, then one parameter per
    /// managed argument (a scalar by value, a ref/out argument, a string or a struct as a pointer), and last a
    /// pointer that receives the result when the managed method is not void.
    /// </summary>
    private string MarshalDeclaration(MethodModel method)
    {
        var args = new List<string> { "ptr" };
        args.AddRange(
            method.Arguments.Select(argumentType =>
                argumentType.IsByRef || ComplexMarshal(argumentType) ? "ptr" : argumentType.Llvm
            )
        );
        if (method.Signature.ReturnType != CliType.Void)
            args.Add("ptr");
        return $"declare i32 @{method.Symbol}({string.Join(",", args)})";
    }

    /// <summary>
    /// The number of struct nesting levels inside a struct: 0 when no field is a struct, otherwise one more than
    /// the deepest struct field.
    /// </summary>
    private int MarshalDepth(CliType type) =>
        Layout(type)
            .Fields.Where(structField => structField.Type.Kind == TypeKind.ValueType)
            .Select(structField => 1 + MarshalDepth(structField.Type))
            .DefaultIfEmpty(0)
            .Max();

    /// <summary>
    /// Emits the LLVM types, runtime declarations and per-struct descriptors that the marshalling wrappers refer
    /// to. Emits nothing when the program has no marshalled import, callback or export.
    /// </summary>
    private void EmitMarshallingTypes(StringBuilder output)
    {
        if (
            !methods.Values.Any(method => method.Marshalled)
            && marshalCallbacks.Count == 0
            && marshalExports.Count == 0
        )
            return;
        // LLVM mirrors of the C types in nilframework_marshalling.h:
        //   %ha_utf8_view         HaUtf8View         { data, length }
        //   %ha_marshal_field     HaMarshalField     { managed_offset, native_offset, type }
        //   %ha_marshal_type      HaMarshalType      { kind, managed_bytes, native_bytes, native_alignment,
        //                                              field_count, fields, managed_type }
        //   %ha_marshal_signature HaMarshalSignature { result, count, arguments[4] }
        //   %ha_marshal_frame     HaMarshalFrame     { context, data, capacity, used, active }
        //   %ha_marshal_scope     HaMarshalScope     { root frame, value root }
        output.AppendLine(
            "%ha_utf8_view = type { ptr,i32 }\n%ha_marshal_field = type { i32,i32,ptr }\n%ha_marshal_type = type { i32,i32,i32,i32,i32,ptr,ptr }\n%ha_marshal_signature = type { ptr,i32,[4 x ptr] }\n%ha_marshal_frame = type { ptr,ptr,i32,i32,i32 }\n%ha_marshal_scope = type { %ha_root_frame,%ha_value_root }"
        );
        // The descriptors of the non-struct types are constants defined by the runtime.
        foreach (
            string suffix in new[]
            {
                "void",
                "i32",
                "u32",
                "i64",
                "u64",
                "f32",
                "f64",
                "string",
                "u8",
                "i8",
                "i16",
                "u16",
                "char",
                "bool",
            }
        )
            output.AppendLine($"@ha_mt_{suffix} = external constant %ha_marshal_type");
        // The runtime entry points called by the generated wrappers.
        output.AppendLine(
            "declare i32 @ha_marshal_scope_enter(ptr,ptr,ptr,ptr)\ndeclare void @ha_marshal_scope_leave(ptr,ptr)\ndeclare i32 @ha_marshal_frame_init(ptr,ptr,ptr,i32)\ndeclare i32 @ha_marshal_pack(ptr,ptr,ptr,ptr,ptr)\ndeclare i32 @ha_marshal_unpack(ptr,ptr,ptr,ptr,ptr)\ndeclare void @ha_marshal_raise(ptr,i32)\ndeclare i32 @ha_callback_register_marshaled(ptr,ptr,ptr,ptr,ptr)"
        );
        output.AppendLine("declare i32 @ha_marshal_ref_disjoint(ptr,ptr,ptr,ptr)");
        output.AppendLine("declare i32 @ha_marshal_export_allowed(ptr)");
        output.AppendLine(
            "declare i32 @ha_marshal_export_storage(ptr,ptr,ptr)\ndeclare void @ha_marshal_export_end(ptr,i32,i32)\ndeclare i32 @ha_marshal_validate(ptr,ptr,ptr,ptr,i32)"
        );
        // The wire struct type of every marshalled struct, in order of nesting depth so that the type of a nested
        // struct is written before the type that contains it.
        foreach (var (structType, name) in marshalStructs.OrderBy(entry => MarshalDepth(entry.Key)))
        {
            var layout = Layout(structType);
            output.AppendLine(
                $"%{name} = type {{ {string.Join(",", layout.Fields.Select(structField => WireType(structField.Type)))} }}"
            );
        }
        // The descriptor of every marshalled struct. Offsets and sizes are not computed here: the expression
        // "ptrtoint (getelementptr (T, ptr null, ...))" makes LLVM evaluate them for the target data layout.
        foreach (var (structType, name) in marshalStructs)
        {
            var layout = Layout(structType);
            // One %ha_marshal_field per field: its offset in the managed struct, its offset in the wire struct
            // and the descriptor of its type.
            var fields = layout.Fields.Select(structField =>
                $"%ha_marshal_field {{ i32 ptrtoint (ptr getelementptr ({structType.Llvm},ptr null,i32 0,i32 {structField.Index}) to i32), i32 ptrtoint (ptr getelementptr (%{name},ptr null,i32 0,i32 {structField.Index}) to i32), ptr @{MarshalTypeInfo(structField.Type)} }}"
            );
            output.AppendLine(
                $"@{name}_fields = private constant [{layout.Fields.Count} x %ha_marshal_field] [{string.Join(",", fields)}]"
            );
            // The struct descriptor: kind 8 (HA_MARSHAL_STRUCT), the managed size, the wire size, the wire
            // alignment (the offset of the second member of { i8, wire struct }), the field count, the field
            // table and the managed %ha_type_info of the struct.
            output.AppendLine(
                $"@{MarshalTypeInfo(structType)} = constant %ha_marshal_type {{ i32 8, i32 ptrtoint (ptr getelementptr ({structType.Llvm},ptr null,i32 1) to i32), i32 ptrtoint (ptr getelementptr (%{name},ptr null,i32 1) to i32), i32 ptrtoint (ptr getelementptr ({{i8,%{name}}},ptr null,i32 0,i32 1) to i32), i32 {layout.Fields.Count},ptr @{name}_fields,ptr {TypeInfo(structType)} }}"
            );
        }
    }

    /// <summary>
    /// Emits the type of a stack block that holds the managed values of one call (its arguments and, last, its
    /// result) and a %ha_type_info constant that tells the garbage collector where the object references in that
    /// block are. A wrapper registers the block as a value root, so the values survive a collection that a
    /// conversion or the callee triggers. Also used for the argument block of managed delegate calls.
    /// </summary>
    /// <param name="output">The module text.</param>
    /// <param name="name">The prefix of the emitted symbols.</param>
    /// <param name="fields">The managed types of the slots, in slot order.</param>
    /// <returns>
    /// The name of the storage type without '%'; the descriptor is "@" + that name + "_info".
    /// </returns>
    private string EmitMarshalStorage(StringBuilder output, string name, IReadOnlyList<CliType> fields)
    {
        string storage = name + "_storage";
        // An LLVM struct with one member per slot; a call without arguments and result gets one i8 so that
        // the type is not empty.
        output.AppendLine(
            $"%{storage} = type {{ {(fields.Count == 0 ? "i8" : string.Join(",", fields.Select(slotType => slotType.Llvm)))} }}"
        );
        // One byte offset, as an LLVM constant expression, for every object reference in the block.
        var referenceOffsets = new List<string>();
        for (int i = 0; i < fields.Count; i++)
        {
            // The member index paths to the references inside slot i. A reference slot is the reference
            // (the empty path); a struct slot contributes one path per reference field, nested ones included.
            var paths =
                fields[i].IsReference ? new[] { Array.Empty<int>() }
                : fields[i].Kind == TypeKind.ValueType ? ReferencePaths(Layout(fields[i]))
                : [];
            foreach (var path in paths)
                referenceOffsets.Add(
                    $"i32 ptrtoint (ptr getelementptr (%{storage},ptr null,i32 0,i32 {i}{string.Concat(path.Select(memberIndex => ",i32 " + memberIndex))}) to i32)"
                );
        }
        if (referenceOffsets.Count != 0)
            output.AppendLine(
                $"@{storage}_refs = private constant [{referenceOffsets.Count} x i32] [{string.Join(",", referenceOffsets)}]"
            );
        // HaType { abi_version 5, size of the block, reference count, reference offsets, kind 4 (HA_TYPE_VALUE),
        // element_bytes 0, no base type }.
        output.AppendLine(
            $"@{storage}_info = private constant %ha_type_info {{i32 5,i32 ptrtoint (ptr getelementptr (%{storage},ptr null,i32 1) to i32),i32 {referenceOffsets.Count},ptr {(referenceOffsets.Count == 0 ? "null" : "@" + storage + "_refs")},i32 4,i32 0,ptr null}}"
        );
        return storage;
    }

    /// <summary>
    /// Tells whether argument <paramref name="index"/> (zero-based) of a marshalled import is declared
    /// <c>out</c>: the parameter row has the Out flag and not the In flag. The incoming value of such an
    /// argument is not read. Parameter sequence numbers start at 1, hence the "+ 1".
    /// </summary>
    private static bool OutArgument(MetadataReader metadata, MethodModel method, int index) =>
        metadata
            .GetMethodDefinition(method.Handle)
            .GetParameters()
            .Select(metadata.GetParameter)
            .Any(parameter =>
                parameter.SequenceNumber == index + 1
                && (parameter.Attributes & ParameterAttributes.Out) != 0
                && (parameter.Attributes & ParameterAttributes.In) == 0
            );

    /// <summary>
    /// Emits one checked step of a marshalling wrapper: a call that returns an i32 status, and a branch that
    /// continues at a fresh label when the status is 0 and otherwise raises the managed exception for the
    /// status (ha_marshal_raise), unwinds the wrapper and returns.
    /// </summary>
    /// <param name="output">The module text.</param>
    /// <param name="expression">The LLVM call expression that yields the status.</param>
    /// <param name="id">A number unique within the wrapper, used in the value and label names.</param>
    /// <param name="failureExit">The instructions that end the failure path, ending in a <c>ret</c>.</param>
    /// <param name="scope">
    /// True when the marshal scope is entered at this point, so the failure path must leave it.
    /// </param>
    /// <param name="pending">
    /// True when a pending managed exception after the call also counts as a failure, whatever the status.
    /// </param>
    private static void MarshalCheck(
        StringBuilder output,
        string expression,
        int id,
        string failureExit,
        bool scope = true,
        bool pending = false
    )
    {
        output.AppendLine($"  %status{id} = {expression}\n  %ok{id} = icmp eq i32 %status{id},0");
        // The name of the i1 value that selects the success path.
        string ok = "%ok" + id;
        if (pending)
        {
            // Success now also requires that ha_exception_pending returns null.
            output.AppendLine(
                $"  %pending{id} = call ptr @ha_exception_pending(ptr %ctx)\n  %clear{id} = icmp eq ptr %pending{id},null\n  %ready{id} = and i1 %ok{id},%clear{id}"
            );
            ok = "%ready" + id;
        }
        // The failure block. ha_marshal_raise maps the status to an exception kind and does nothing when the
        // status is 0 or an exception is already pending.
        output.AppendLine(
            $"  br i1 {ok},label %next{id},label %fail{id}\nfail{id}:\n  call void @ha_marshal_raise(ptr %ctx,i32 %status{id})"
        );
        if (scope)
            output.AppendLine("  call void @ha_marshal_scope_leave(ptr %ctx,ptr %scope)");
        output.AppendLine(failureExit + "\nnext" + id + ":");
    }

    /// <summary>
    /// Emits the two stack blocks every marshalling wrapper starts with, both zero-filled: <c>%storage</c>, the
    /// managed value block of type <paramref name="storage"/> (see <see cref="EmitMarshalStorage"/>), and
    /// <c>%scope</c>, the HaMarshalScope that ha_marshal_scope_enter uses to register the block with the
    /// garbage collector.
    /// </summary>
    private static void MarshalScopeAlloc(StringBuilder output, string storage)
    {
        output.AppendLine(
            $"  %storage = alloca %{storage},align 8\n  store %{storage} zeroinitializer,ptr %storage\n  %scope = alloca %ha_marshal_scope,align 8\n  store %ha_marshal_scope zeroinitializer,ptr %scope"
        );
    }

    /// <summary>
    /// Emits, for every marshalled import, the wrapper that managed code calls. The wrapper has the managed
    /// signature of the method. It copies the arguments into a rooted block, converts them to the wire form,
    /// calls the C function, converts the result and the ref/out arguments back and only then writes the
    /// ref/out values to the caller. Any failure raises a managed exception and returns the zero value.
    /// </summary>
    private void EmitMarshalImports(StringBuilder output)
    {
        foreach (var method in methods.Values.Where(method => method.Marshalled))
        {
            string name = MarshalImportName(method);
            // The managed type of every slot. Slot i belongs to argument i (for a ref/out argument, the
            // type it points to); when the method returns a value, the last slot belongs to the result.
            var slotTypes = method
                .Arguments.Select(argumentType => argumentType.IsByRef ? argumentType.Element! : argumentType)
                .ToList();
            var result = method.Signature.ReturnType;
            if (result != CliType.Void)
                slotTypes.Add(result);
            // Every failure path returns the zero value of the result type.
            string storage = EmitMarshalStorage(output, name, slotTypes),
                failureReturn = result == CliType.Void ? "  ret void" : $"  ret {result.Llvm} {result.Zero}";
            // The wrapper takes the context and the managed arguments %a0, %a1, ...
            output.AppendLine(
                $"define internal {result.Llvm} @{name}(ptr %ctx{string.Concat(method.Arguments.Select((argumentType, i) => ", " + argumentType.Llvm + " %a" + i))}) noinline {{\nentry:"
            );
            MarshalScopeAlloc(output, storage);
            // For every slot: %m{i} is the address of the managed value in %storage and %n{i} is a zero-filled
            // stack slot for its wire form.
            for (int i = 0; i < slotTypes.Count; i++)
                output.AppendLine(
                    $"  %m{i} = getelementptr %{storage},ptr %storage,i32 0,i32 {i}\n  %n{i} = alloca {WireType(slotTypes[i])},align 8\n  store {WireType(slotTypes[i])} zeroinitializer,ptr %n{i}"
                );
            // Copy the incoming managed values into the block.
            for (int i = 0; i < method.Arguments.Length; i++)
            {
                var argumentType = method.Arguments[i];
                if (argumentType.IsByRef)
                {
                    // A managed byref is the pair { address, owning object }; member 0 is the address.
                    output.AppendLine($"  %address{i} = extractvalue {{ptr,ptr}} %a{i},0");
                    // A ref argument (not out) is read through the address. The loaded value is normalized
                    // because a narrow integer occupies an i32 slot of which a byref may have written only
                    // the low bytes (see NormalizeStorageValue).
                    if (!OutArgument(metadata, method, i))
                    {
                        output.AppendLine($"  %input{i} = load {slotTypes[i].Llvm},ptr %address{i},align 1");
                        // Numbers the temporaries that the normalization of this argument needs.
                        int serial = 0;
                        string normalized = NormalizeStorageValue(
                            slotTypes[i],
                            "%input" + i,
                            () => "%normalize_" + i + "_" + serial++,
                            line => output.AppendLine("  " + line)
                        );
                        output.AppendLine($"  store {slotTypes[i].Llvm} {normalized},ptr %m{i}");
                    }
                }
                else
                    output.AppendLine($"  store {argumentType.Llvm} %a{i},ptr %m{i}");
            }
            // Numbers the checked steps of this wrapper (see MarshalCheck).
            int id = 0;
            // Register the block as a garbage collection root. The scope is not entered when this step fails,
            // so its failure path does not leave it.
            MarshalCheck(
                output,
                $"call i32 @ha_marshal_scope_enter(ptr %ctx,ptr %scope,ptr %storage,ptr @{storage}_info)",
                id++,
                failureReturn,
                false
            );
            // The marshal frame is a bump allocator over a 2048-byte stack buffer (HA_MARSHAL_SCRATCH_BYTES in
            // the runtime header). The UTF-8 bytes of converted strings are allocated from it, and the C
            // function receives the frame as its first argument.
            output.AppendLine("  %frame = alloca %ha_marshal_frame,align 8\n  %scratch = alloca [2048 x i8],align 8");
            MarshalCheck(
                output,
                "call i32 @ha_marshal_frame_init(ptr %frame,ptr %ctx,ptr %scratch,i32 2048)",
                id++,
                failureReturn
            );
            // Every pair of ref/out arguments must point to memory that does not overlap; the runtime check
            // fails with HA_MARSHAL_ARGUMENT otherwise.
            for (int i = 0; i < method.Arguments.Length; i++)
                if (method.Arguments[i].IsByRef)
                    for (int j = i + 1; j < method.Arguments.Length; j++)
                        if (method.Arguments[j].IsByRef)
                            MarshalCheck(
                                output,
                                $"call i32 @ha_marshal_ref_disjoint(ptr @{MarshalTypeInfo(slotTypes[i])},ptr %address{i},ptr @{MarshalTypeInfo(slotTypes[j])},ptr %address{j})",
                                id++,
                                failureReturn
                            );
            // Convert every input (each argument that is not out) from the managed block to its wire slot.
            for (int i = 0; i < method.Arguments.Length; i++)
                if (!method.Arguments[i].IsByRef || !OutArgument(metadata, method, i))
                    MarshalCheck(
                        output,
                        $"call i32 @ha_marshal_pack(ptr %ctx,ptr %frame,ptr @{MarshalTypeInfo(slotTypes[i])},ptr %m{i},ptr %n{i})",
                        id++,
                        failureReturn
                    );
            // Build the argument list of the C function as declared by MarshalDeclaration: the frame, then a
            // pointer to the wire slot for ref/out arguments, strings and structs, or the scalar loaded from
            // its wire slot, and last the wire slot of the result.
            var args = new List<string> { "ptr %frame" };
            for (int i = 0; i < method.Arguments.Length; i++)
            {
                if (method.Arguments[i].IsByRef || ComplexMarshal(slotTypes[i]))
                    args.Add("ptr %n" + i);
                else
                {
                    output.AppendLine($"  %native{i} = load {WireType(slotTypes[i])},ptr %n{i}");
                    args.Add(WireType(slotTypes[i]) + " %native" + i);
                }
            }
            if (result != CliType.Void)
                args.Add("ptr %n" + method.Arguments.Length);
            // Call the C function. It fails when it returns a non-zero status or leaves a managed exception
            // pending (for example one raised by an export or a callback that it invoked).
            MarshalCheck(
                output,
                $"call i32 @{method.Symbol}({string.Join(",", args)})",
                id++,
                failureReturn,
                true,
                true
            );
            // Convert the outputs back from wire to managed form: the result slot (index Arguments.Length)
            // and every ref/out argument.
            for (int i = 0; i < slotTypes.Count; i++)
                if (i == method.Arguments.Length || method.Arguments[i].IsByRef)
                    MarshalCheck(
                        output,
                        $"call i32 @ha_marshal_unpack(ptr %ctx,ptr %frame,ptr @{MarshalTypeInfo(slotTypes[i])},ptr %n{i},ptr %m{i})",
                        id++,
                        failureReturn
                    );
            // Write the ref/out values to the caller's locations. This happens after every conversion has
            // succeeded, so a failed call leaves the caller's variables as they were.
            for (int i = 0; i < method.Arguments.Length; i++)
                if (method.Arguments[i].IsByRef)
                    output.AppendLine(
                        $"  %copy{i} = load {slotTypes[i].Llvm},ptr %m{i}\n  store {slotTypes[i].Llvm} %copy{i},ptr %address{i},align 1"
                    );
            output.AppendLine("  call void @ha_marshal_scope_leave(ptr %ctx,ptr %scope)");
            if (result == CliType.Void)
                output.AppendLine("  ret void\n}");
            else
                output.AppendLine(
                    $"  %result = load {result.Llvm},ptr %m{method.Arguments.Length}\n  ret {result.Llvm} %result\n}}"
                );
        }
    }

    /// <summary>
    /// Returns the text of the C header (.interop.h) that describes the marshalling contract of the compiled
    /// program, or null when the program uses no explicit marshalling. Call after <see cref="Compile"/>, which
    /// collects the imports, exports, callbacks and structs. The text is produced under the invariant culture.
    /// </summary>
    public string? InteropHeader() => Invariant(InteropHeaderInvariant);

    /// <summary>The body of <see cref="InteropHeader"/>.</summary>
    private string? InteropHeaderInvariant()
    {
        if (
            !methods.Values.Any(method => method.Marshalled)
            && marshalCallbacks.Count == 0
            && marshalExports.Count == 0
        )
            return null;
        // The header starts with an include of the runtime's marshalling header, which defines HaUtf8View,
        // HaMarshalType, HaMarshalFrame and HaMarshalSignature.
        var header = new StringBuilder(
            "/* Generated from the same assembly/ABI as the LLVM module. Do not edit. */\n#pragma once\n#include <stddef.h>\n#include \"nilframework_marshalling.h\"\n#ifdef __cplusplus\nextern \"C\" {\n#endif\n"
        );
        // Two managed type names can map to the same C identifier once Identifier() has replaced characters.
        if (marshalStructs.Keys.Select(WireCName).Distinct().Count() != marshalStructs.Count)
            throw new CompilationException("C wire type names collide");
        // The wire structs, least nested first, because C requires a struct to be complete before it is used
        // as a member.
        foreach (var structType in marshalStructs.Keys.OrderBy(MarshalDepth))
        {
            var layout = Layout(structType);
            string typedefName = WireCName(structType);
            header.AppendLine($"typedef struct {typedefName} {{");
            foreach (var structField in layout.Fields)
                header.AppendLine($"    {WireCType(structField.Type)} {WireField(structField.Name)};");
            header.AppendLine($"}} {typedefName};\nextern const HaMarshalType {MarshalTypeInfo(structType)};");
            // A C function <name>_layout_valid() that compares the C compiler's sizeof and offsetof of the
            // struct with the sizes and offsets in the descriptor that this compiler emitted.
            var tests = new[]
            {
                "sizeof(" + typedefName + ")==" + MarshalTypeInfo(structType) + ".native_bytes",
            }.Concat(
                layout.Fields.Select(
                    (structField, i) =>
                        $"offsetof({typedefName},{WireField(structField.Name)})=={MarshalTypeInfo(structType)}.fields[{i}].native_offset"
                )
            );
            header.AppendLine(
                $"static inline int {typedefName}_layout_valid(void) {{ return {string.Join(" && ", tests)}; }}"
            );
        }
        // Prototypes of the C functions behind marshalled imports; the C side implements them. A ref/out
        // argument is a writable pointer to the wire value, a string or struct passed by value is a const
        // pointer, a scalar is passed by value, and the result is written through the trailing pointer.
        foreach (var method in methods.Values.Where(method => method.Marshalled))
        {
            var args = new List<string> { "HaMarshalFrame *frame" };
            args.AddRange(
                method.Arguments.Select(
                    (argumentType, i) =>
                        argumentType.IsByRef ? WireCType(argumentType.Element!) + " *p" + i
                        : ComplexMarshal(argumentType) ? "const " + WireCType(argumentType) + " *p" + i
                        : WireCType(argumentType) + " p" + i
                )
            );
            if (method.Signature.ReturnType != CliType.Void)
                args.Add(WireCType(method.Signature.ReturnType) + " *result");
            header.AppendLine($"int32_t {method.Symbol}({string.Join(", ", args)});");
        }
        // Prototypes of the exports: functions defined by the generated module (see EmitMarshalExports) that
        // C code calls. Exports have no ref/out arguments.
        foreach (var (identity, exportName) in marshalExports)
        {
            var method = methods[identity];
            var args = new List<string> { "HaMarshalFrame *frame" };
            args.AddRange(
                method.Arguments.Select(
                    (argumentType, i) =>
                        ComplexMarshal(argumentType)
                            ? "const " + WireCType(argumentType) + " *p" + i
                            : WireCType(argumentType) + " p" + i
                )
            );
            if (method.Signature.ReturnType != CliType.Void)
                args.Add(WireCType(method.Signature.ReturnType) + " *result");
            header.AppendLine($"int32_t {exportName}({string.Join(", ", args)});");
        }
        // For every marshalled callback delegate type: the signature constant that C passes to
        // ha_callback_invoke_marshaled, and a macro that names it after the delegate type. A delegate type
        // without a definition in the compiled assembly is named System_Action.
        foreach (var (delegateType, name) in marshalCallbacks)
            header.AppendLine(
                $"extern const HaMarshalSignature {name}_signature;\n#define HA_CALLBACK_SIGNATURE_{(delegateType.Definition.IsNil ? "System_Action" : Identifier(QualifiedInteropName(delegateType.Definition)))} {name}_signature"
            );
        header.AppendLine("#ifdef __cplusplus\n}\n#endif");
        return header.ToString();
    }
}
