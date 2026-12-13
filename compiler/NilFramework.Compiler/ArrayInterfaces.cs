using System.Reflection.Metadata;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private MethodModel ResolveArrayInterface(CliType array, MethodModel target)
    {
        string name=metadata.GetString(metadata.GetMethodDefinition(target.Handle).Name);
        var view=target.Arguments[0].GenericArguments is {Length:1} args ? args[0] : array.Element!;
        bool covariant=view!=array.Element;
        bool representationView=covariant && ReducedArrayElement(view,array.Element!);
        if(name=="GetEnumerator" && target.Signature.ReturnType.GenericArguments==null) name="GetUntypedEnumerator";
        if(TypeName(target.Arguments[0].Definition).StartsWith("System.Collections.",StringComparison.Ordinal) && !TypeName(target.Arguments[0].Definition).StartsWith("System.Collections.Generic.",StringComparison.Ordinal))
            name=name switch {
                "get_Item"=>"get_UntypedItem","set_Item"=>"set_UntypedItem","get_IsReadOnly"=>"get_UntypedIsReadOnly",
                "IndexOf"=>"UntypedIndexOf","Contains"=>"UntypedContains","CopyTo"=>"UntypedCopyTo","Add"=>"UntypedAdd","Insert"=>"UntypedInsert","Remove"=>"UntypedRemove",_=>name
            };
        foreach(var handle in metadata.TypeDefinitions) {
            var definition=metadata.GetTypeDefinition(handle);
            if(metadata.GetString(definition.Namespace)!="NilFramework.CompilerServices" || metadata.GetString(definition.Name)!=(covariant && !representationView?"CovariantArrayInterfaces`2":"ArrayInterfaces`1")) continue;
            foreach(var method in definition.GetMethods())
                if(metadata.GetString(metadata.GetMethodDefinition(method).Name)==name)
                    return Discover(method,context:new GenericContext(covariant && !representationView?[array.Element!,view]:[representationView?view:array.Element!],[]));
        }
        throw new CompilationException("Array interface helper is missing: "+name+"; reference the NilFramework collections profile");
    }
}
