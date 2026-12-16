// Interface methods called on arrays.
//
// An array can be used through the collection interfaces (IList<T>, ICollection<T>, IEnumerable<T>, the non-generic
// IList, ICollection, IEnumerable, ...). An array object has no methods of its own to dispatch to; the
// implementations are static methods of framework helper classes (framework/collections) that take the array as
// their first parameter:
//   ArrayInterfaces<T>                        the array is seen with its own element type;
//   CovariantArrayInterfaces<TActual, TView>  an array of TActual references seen as a collection of TView.
// When the dispatch tables are built (DiscoverDispatch in TypeSystem.cs) and the possible receiver of a virtual
// call is an array type, this file picks the helper method that implements the called interface method.
using System.Reflection.Metadata;

namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    /// <summary>
    /// Returns the helper method that implements the interface method <paramref name="target"/> for a receiver
    /// of the array type <paramref name="array"/>, instantiated for the element types involved. Fails when the
    /// helper classes do not contain a method of the required name.
    /// </summary>
    private MethodModel ResolveArrayInterface(CliType array, MethodModel target)
    {
        string name = metadata.GetString(metadata.GetMethodDefinition(target.Handle).Name);
        // The element type as the interface sees it. target.Arguments[0] is the receiver type, that is
        // the interface; for a generic interface with one argument that argument is the view, for a
        // non-generic interface the view is the array's own element type.
        var view = target.Arguments[0].GenericArguments is { Length: 1 } args ? args[0] : array.Element!;
        // The interface is instantiated for another type than the array's element type, for
        // example a string[] called through IEnumerable<object>.
        bool covariant = view != array.Element;
        // The two types differ only in the signedness of an integer of the same width
        // (int[] seen as IList<uint>). The elements are stored identically, so the plain helper instantiated
        // for the view type can work on the array directly.
        bool representationView = covariant && ReducedArrayElement(view, array.Element!);
        // The helper classes are static and cannot have two methods that differ only in the return type, so
        // the non-generic variants have names of their own. First IEnumerable.GetEnumerator, recognized by a
        // return type without generic arguments.
        if (name == "GetEnumerator" && target.Signature.ReturnType.GenericArguments == null)
            name = "GetUntypedEnumerator";
        // Then the members of the non-generic interfaces in System.Collections (IList, ICollection), which
        // take and return object. Names not in the table (for example get_Count) are shared by both forms.
        if (
            TypeName(target.Arguments[0].Definition).StartsWith("System.Collections.", StringComparison.Ordinal)
            && !TypeName(target.Arguments[0].Definition)
                .StartsWith("System.Collections.Generic.", StringComparison.Ordinal)
        )
            name = name switch
            {
                "get_Item" => "get_UntypedItem",
                "set_Item" => "set_UntypedItem",
                "get_IsReadOnly" => "get_UntypedIsReadOnly",
                "IndexOf" => "UntypedIndexOf",
                "Contains" => "UntypedContains",
                "CopyTo" => "UntypedCopyTo",
                "Add" => "UntypedAdd",
                "Insert" => "UntypedInsert",
                "Remove" => "UntypedRemove",
                _ => name,
            };
        // Find the helper class: the covariant one for a true reference conversion, the plain one otherwise.
        // The first method with the required name is taken; the helper's type arguments are
        // [actual element, view] for the covariant class and [view] or [element] for the plain one.
        foreach (var handle in metadata.TypeDefinitions)
        {
            var definition = metadata.GetTypeDefinition(handle);
            if (
                metadata.GetString(definition.Namespace) != "NilFramework.CompilerServices"
                || metadata.GetString(definition.Name)
                    != (covariant && !representationView ? "CovariantArrayInterfaces`2" : "ArrayInterfaces`1")
            )
                continue;
            foreach (var method in definition.GetMethods())
                if (metadata.GetString(metadata.GetMethodDefinition(method).Name) == name)
                    return Discover(
                        method,
                        context: new GenericContext(
                            covariant && !representationView
                                ? [array.Element!, view]
                                : [representationView ? view : array.Element!],
                            []
                        )
                    );
        }
        throw new CompilationException(
            "Array interface helper is missing: " + name + "; reference the NilFramework collections profile"
        );
    }
}
