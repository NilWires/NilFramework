// Array.GetValue(int index).
//
// The call is made on a System.Array reference and returns the element as an object, boxed when it is a value.
// How to read and box an element depends on the element type, which is known only at run time. The compiler
// emits the function ha_managed_array_getvalue, which compares the run-time type of the array with every array
// type of the program and calls the framework method ArrayInterfaces<T>.get_UntypedItem
// (framework/collections/ArrayInterfaces.cs) instantiated for the matching element type.
// Array.SetValue is handled in ArrayAssignments.cs.
using System.Reflection.Metadata;
using System.Text;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>True when the program calls Array.GetValue, so the generated function is needed.</summary>
    private bool arrayValueAccess;

    /// <summary>For each array type, the instantiation of <c>get_UntypedItem</c> that reads from it.</summary>
    private readonly Dictionary<CliType, MethodModel> arrayGetters = [];

    /// <summary>
    /// Returns the name of the function an Array.GetValue call site calls and notes that it is needed.
    /// </summary>
    private string ArrayGetValueRuntime()
    {
        arrayValueAccess = true;
        return "ha_managed_array_getvalue";
    }

    /// <summary>
    /// Instantiates <c>get_UntypedItem</c> for every array type known so far. Called from the discovery loop of
    /// the compilation after each round of verification, because new methods can add array types.
    /// </summary>
    private void DiscoverArrayValues()
    {
        if (!arrayValueAccess)
            return;
        var owner = metadata.TypeDefinitions.FirstOrDefault(typeHandle =>
            TypeName(typeHandle) == "NilFramework.CompilerServices.ArrayInterfaces`1"
        );
        if (owner.IsNil)
            throw new CompilationException("Array.GetValue requires the collections profile");
        var handle = metadata
            .GetTypeDefinition(owner)
            .GetMethods()
            .Single(methodHandle =>
                metadata.GetString(metadata.GetMethodDefinition(methodHandle).Name) == "get_UntypedItem"
            );
        // Repeat until a pass adds nothing: discovering a getter can register further array types.
        bool changed;
        do
        {
            int count = arrayGetters.Count;
            foreach (var array in arrays.Keys.ToArray())
                if (!arrayGetters.ContainsKey(array))
                    arrayGetters.Add(array, Discover(handle, context: new GenericContext([array.Element!], [])));
            changed = count != arrayGetters.Count;
        } while (changed);
    }

    /// <summary>Emits <c>ha_managed_array_getvalue(ctx, array, index)</c> when the program needs it.</summary>
    private void EmitArrayValues(StringBuilder output)
    {
        if (!arrayValueAccess)
            return;
        // A null array raises kind 3 (HA_EX_NULL_REFERENCE). Then a chain of tests, numbered by i: when the
        // array's descriptor is that of this array type, call its getter and return the object; otherwise go
        // on to the next type. The getter does the index check and the boxing.
        output.AppendLine(
            "define private ptr @ha_managed_array_getvalue(ptr %ctx, ptr %array, i32 %index) {\nentry:\n  %nil = icmp eq ptr %array, null\n  br i1 %nil, label %null, label %dispatch\nnull:\n  call void @ha_exception_raise(ptr %ctx, i32 3)\n  ret ptr null\ndispatch:"
        );
        int i = 0;
        foreach (var (array, method) in arrayGetters)
        {
            output.AppendLine(
                $"  %kind{i} = call i32 @ha_object_type_equals(ptr %array, ptr {TypeInfo(array)})\n  %match{i} = icmp ne i32 %kind{i}, 0\n  br i1 %match{i}, label %get{i}, label %next{i}\nget{i}:\n  %value{i} = call ptr @{method.Symbol}(ptr %ctx, ptr %array, i32 %index)\n  ret ptr %value{i}\nnext{i}:"
            );
            i++;
        }
        // The array is of a type the compiler did not register: kind 13 (HA_EX_NOT_SUPPORTED).
        output.AppendLine("  call void @ha_exception_raise(ptr %ctx, i32 13)\n  ret ptr null\n}");
    }
}
