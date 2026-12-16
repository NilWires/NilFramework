// Array.SetValue(object value, int index).
//
// The call is made on a System.Array reference with a boxed value, so both the element type and the value type
// are known only at run time. The compiler emits the function ha_managed_array_setvalue, which compares the
// run-time type of the array (and, for numbers, of the boxed value) with the types the program uses and calls a
// framework method instantiated for that case (framework/collections):
//   - ArrayInterfaces<T>.set_UntypedItem stores a value that already has the element type (or null);
//   - ArrayAssignment<TSource, TTarget>.Set stores a boxed number of a narrower type into an array of a wider
//     numeric type; its placeholder method Convert is replaced by an inline conversion (ArrayAssignmentIntrinsic).
// Array.GetValue is handled the same way in ArrayValues.cs.
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>True when the program calls Array.SetValue, so the generated function is needed.</summary>
    private bool arraySetValue;

    /// <summary>For each array type, the instantiation of <c>set_UntypedItem</c> that stores into it.</summary>
    private readonly Dictionary<CliType, MethodModel> arraySetters = [];

    /// <summary>
    /// For an array type and a different numeric type a boxed value can have, the instantiation of
    /// <c>ArrayAssignment.Set</c> that widens the value to the element type and stores it.
    /// </summary>
    private readonly Dictionary<(CliType Array, CliType Source), MethodModel> arrayAssignments = [];

    /// <summary>
    /// Returns the name of the function an Array.SetValue call site calls and notes that it is needed.
    /// </summary>
    private string ArraySetValueRuntime()
    {
        arraySetValue = true;
        return "ha_managed_array_setvalue";
    }

    /// <summary>
    /// Whether Array.SetValue stores a boxed <paramref name="source"/> into an array whose element type is
    /// <paramref name="target"/>: the same type, an enum into an array of its underlying type, or one of the
    /// widening numeric conversions in the table. Nothing but the enum itself is stored into an enum array.
    /// </summary>
    private static bool CanSetArrayNumber(CliType source, CliType target)
    {
        if (source == target)
            return true;
        if (target.IsEnum || !ArrayNumber(source) || !ArrayNumber(target))
            return false;
        if (source.IsEnum && source.Kind == target.Kind)
            return true;
        // Rows are the type of the value, the listed kinds the element types it widens to. The test is on the
        // kind, so an enum value follows the row of its underlying type.
        return source.Kind switch
        {
            TypeKind.SByte => target.Kind
                is TypeKind.Int16
                    or TypeKind.Int32
                    or TypeKind.Int64
                    or TypeKind.Single
                    or TypeKind.Double,
            TypeKind.Byte => target.Kind
                is TypeKind.Int16
                    or TypeKind.UInt16
                    or TypeKind.Char
                    or TypeKind.Int32
                    or TypeKind.UInt32
                    or TypeKind.Int64
                    or TypeKind.UInt64
                    or TypeKind.Single
                    or TypeKind.Double,
            TypeKind.Int16 => target.Kind is TypeKind.Int32 or TypeKind.Int64 or TypeKind.Single or TypeKind.Double,
            TypeKind.UInt16 or TypeKind.Char => target.Kind
                is TypeKind.UInt16
                    or TypeKind.Char
                    or TypeKind.Int32
                    or TypeKind.UInt32
                    or TypeKind.Int64
                    or TypeKind.UInt64
                    or TypeKind.Single
                    or TypeKind.Double,
            TypeKind.Int32 => target.Kind is TypeKind.Int32 or TypeKind.Int64 or TypeKind.Single or TypeKind.Double,
            TypeKind.UInt32 => target.Kind
                is TypeKind.UInt32
                    or TypeKind.Int64
                    or TypeKind.UInt64
                    or TypeKind.Single
                    or TypeKind.Double,
            TypeKind.Int64 => target.Kind is TypeKind.Int64 or TypeKind.Single or TypeKind.Double,
            TypeKind.UInt64 => target.Kind is TypeKind.UInt64 or TypeKind.Single or TypeKind.Double,
            TypeKind.Single => target.Kind == TypeKind.Double,
            _ => false,
        };
    }

    /// <summary>
    /// Fills <see cref="arraySetters"/> and <see cref="arrayAssignments"/> for the array types and boxed value
    /// types known so far. Called from the discovery loop of the compilation after each round of verification,
    /// since the methods discovered here are verified in the next round and may add array types.
    /// </summary>
    private void DiscoverArrayAssignments()
    {
        if (!arraySetValue)
            return;
        var setterOwner = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices.ArrayInterfaces`1"
        );
        var conversionOwner = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices.ArrayAssignment`2"
        );
        if (setterOwner.IsNil || conversionOwner.IsNil)
            throw new CompilationException("Array.SetValue requires the array assignment collections profile");
        var setter = metadata
            .GetTypeDefinition(setterOwner)
            .GetMethods()
            .Single(methodHandle =>
                metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "set_UntypedItem"
            );
        var convertingSetter = metadata
            .GetTypeDefinition(conversionOwner)
            .GetMethods()
            .Single(methodHandle => metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "Set");
        bool changed;
        do
        {
            int count = arraySetters.Count + arrayAssignments.Count;
            foreach (var array in arrays.Keys.ToArray())
            {
                var target = array.Element!;
                // The generated function compares the value with the boxed form of the element type (of the
                // underlying type for a Nullable element), so that box type needs a descriptor.
                if (target.IsInteger || target.IsFloat)
                    RememberBox(target);
                if (NullableElement(target) is { } underlying)
                    RememberBox(underlying);
                if (!arraySetters.ContainsKey(array))
                    arraySetters.Add(array, Discover(setter, context: new GenericContext([target], [])));
                // A widening routine for every boxed type of the program that may be stored into this array
                // after conversion.
                foreach (var source in boxedValues.ToArray())
                {
                    if (source == target || !CanSetArrayNumber(source, target))
                        continue;
                    var key = (array, source);
                    if (!arrayAssignments.ContainsKey(key))
                        arrayAssignments.Add(
                            key,
                            Discover(convertingSetter, context: new GenericContext([source, target], []))
                        );
                }
            }
            changed = count != arraySetters.Count + arrayAssignments.Count;
        } while (changed);
    }

    /// <summary>
    /// Recognizes, inside an instantiation of the framework helper <c>ArrayAssignment&lt;TSource, TTarget&gt;</c>,
    /// the call of its placeholder method <c>Convert(TSource)</c> and replaces it with an inline numeric
    /// conversion from TSource to TTarget. Returns null for any other call.
    /// </summary>
    private RuntimeIntrinsic? ArrayAssignmentIntrinsic(Instruction instruction)
    {
        var token = MetadataTokens.EntityHandle(instruction.Operand);
        if (token.Kind != HandleKind.MemberReference)
            return null;
        var member = metadata.GetMemberReference((MemberReferenceHandle)token);
        if (member.Parent.Kind != HandleKind.TypeSpecification || metadata.GetString(member.Name) != "Convert")
            return null;
        // The declaring class with the type arguments of the method being compiled: args[0] is TSource,
        // args[1] is TTarget.
        var owner = metadata
            .GetTypeSpecification((TypeSpecificationHandle)member.Parent)
            .DecodeSignature(signatures, activeMethod?.Generic);
        if (
            owner.Definition.IsNil
            || TypeName(owner.Definition) != "NilFramework.CompilerServices.ArrayAssignment`2"
            || owner.GenericArguments is not { Length: 2 } args
        )
            return null;
        var signature = member.DecodeMethodSignature(signatures, new GenericContext(args, []));
        if (
            signature.Header.IsInstance
            || signature.GenericParameterCount != 0
            || signature.ReturnType != args[1]
            || !signature.ParameterTypes.SequenceEqual(new[] { args[0] })
            || !CanSetArrayNumber(args[0], args[1])
        )
            throw new CompilationException("Invalid Array.SetValue numeric helper contract");
        // "array_convert" is the same inline conversion the Array.Copy helper uses (ArrayCopy.cs).
        return new("", [args[0]], args[1], Special: "array_convert");
    }

    /// <summary>
    /// Emits <c>ha_managed_array_setvalue(ctx, array, value, index)</c> and its helper
    /// <c>ha_array_assignment_primitive(value)</c>.
    /// </summary>
    private void EmitArrayAssignments(StringBuilder output)
    {
        if (!arraySetValue)
            return;
        // ha_array_assignment_primitive: nonzero when the object is a box of one of the program's integer,
        // enum or floating-point types. It ORs together one exact-type test per such type; "aggregate" is the
        // name of the running result and starts as the constant 0.
        output.AppendLine("define private i32 @ha_array_assignment_primitive(ptr %value) {\nentry:");
        int primitive = 0;
        string aggregate = "0";
        foreach (var type in boxedValues.Where(valueType => valueType.IsInteger || valueType.IsFloat))
        {
            output.AppendLine(
                $"  %p{primitive} = call i32 @ha_object_type_equals(ptr %value, ptr {TypeInfo(new CliType(TypeKind.Boxed, Element: type))})\n  %r{primitive} = or i32 {aggregate}, %p{primitive}"
            );
            aggregate = "%r" + primitive++;
        }
        output.AppendLine($"  ret i32 {aggregate}\n}}");
        // ha_managed_array_setvalue starts with the index check: an unsigned comparison with the length, so a
        // negative index fails too; failure raises kind 4 (HA_EX_INDEX, IndexOutOfRangeException). The call
        // site has already checked the array for null. The "dispatch" block is a chain of type tests; i
        // numbers them to keep the LLVM names unique.
        output.AppendLine(
            "define private void @ha_managed_array_setvalue(ptr %ctx, ptr %array, ptr %value, i32 %index) {\nentry:\n  %length = call i32 @ha_sequence_length(ptr %ctx, ptr %array)\n  %valid = icmp ult i32 %index, %length\n  br i1 %valid, label %dispatch, label %invalid\ninvalid:\n  call void @ha_exception_raise(ptr %ctx, i32 4)\n  ret void\ndispatch:"
        );
        int i = 0;
        // First the widening cases: this exact array type and a box of this exact other numeric type.
        foreach (var (key, method) in arrayAssignments)
        {
            output.AppendLine(
                $"  %array{i} = call i32 @ha_object_type_equals(ptr %array, ptr {TypeInfo(key.Array)})\n  %value{i} = call i32 @ha_object_type_equals(ptr %value, ptr {TypeInfo(new CliType(TypeKind.Boxed, Element: key.Source))})\n  %both{i} = and i32 %array{i}, %value{i}\n  %match{i} = icmp ne i32 %both{i}, 0\n  br i1 %match{i}, label %set{i}, label %next{i}\nset{i}:\n  call void @{method.Symbol}(ptr %ctx, ptr %array, i32 %index, ptr %value)\n  ret void\nnext{i}:"
            );
            i++;
        }
        // Then one case per array type for a value that needs no numeric conversion.
        foreach (var (array, method) in arraySetters)
        {
            output.AppendLine(
                $"  %array{i} = call i32 @ha_object_type_equals(ptr %array, ptr {TypeInfo(array)})\n  %match{i} = icmp ne i32 %array{i}, 0\n  br i1 %match{i}, label %set{i}, label %next{i}\nset{i}:"
            );
            var target = array.Element!;
            // Enum and Nullable elements: the value has to be null or a box of exactly the enum type (of the
            // underlying type for a Nullable). Anything else raises kind 17 (HA_EX_INVALID_CAST).
            if (target.IsEnum || NullableElement(target) != null)
            {
                var exactTarget = NullableElement(target) ?? target;
                output.AppendLine(
                    $"  %nil{i} = icmp eq ptr %value, null\n  %typed{i} = call i32 @ha_object_type_equals(ptr %value, ptr {TypeInfo(new CliType(TypeKind.Boxed, Element: exactTarget))})\n  %exact{i} = icmp ne i32 %typed{i}, 0\n  %valid{i} = or i1 %nil{i}, %exact{i}\n  br i1 %valid{i}, label %store{i}, label %cast{i}\ncast{i}:\n  call void @ha_exception_raise(ptr %ctx, i32 17)\n  ret void\nstore{i}:"
                );
            }
            // Numeric elements: a boxed number of another type reaches this point only when no widening case
            // above took it, so it is not storable and raises kind 6 (HA_EX_ARGUMENT, ArgumentException).
            // A box of the element type itself, null and non-numeric objects go on to the setter.
            if (!target.IsEnum && (target.IsInteger || target.IsFloat))
            {
                output.AppendLine(
                    $"  %primitive{i} = call i32 @ha_array_assignment_primitive(ptr %value)\n  %exact{i} = call i32 @ha_object_type_equals(ptr %value, ptr {TypeInfo(new CliType(TypeKind.Boxed, Element: target))})\n  %notexact{i} = xor i32 %exact{i}, 1\n  %blocked{i} = and i32 %primitive{i}, %notexact{i}\n  %bad{i} = icmp ne i32 %blocked{i}, 0\n  br i1 %bad{i}, label %widen{i}, label %store{i}\nwiden{i}:\n  call void @ha_exception_raise(ptr %ctx, i32 6)\n  ret void\nstore{i}:"
                );
            }
            // set_UntypedItem stores the default value for null and otherwise casts the object to the element
            // type, which throws InvalidCastException when the object is of another type.
            output.AppendLine(
                $"  call void @{method.Symbol}(ptr %ctx, ptr %array, i32 %index, ptr %value)\n  ret void\nnext{i}:"
            );
            i++;
        }
        // The array is of a type the compiler did not register: kind 13 (HA_EX_NOT_SUPPORTED).
        output.AppendLine("  call void @ha_exception_raise(ptr %ctx, i32 13)\n  ret void\n}");
    }
}
