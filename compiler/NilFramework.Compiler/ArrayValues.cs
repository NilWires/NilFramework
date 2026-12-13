using System.Reflection.Metadata;
using System.Text;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private bool arrayValueAccess;
    private readonly Dictionary<CliType,MethodModel> arrayGetters=[];
    private string ArrayGetValueRuntime(){arrayValueAccess=true;return "ha_managed_array_getvalue";}
    private void DiscoverArrayValues()
    {
        if(!arrayValueAccess)return;
        var owner=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.ArrayInterfaces`1");
        if(owner.IsNil)throw new CompilationException("Array.GetValue requires the collections profile");
        var handle=metadata.GetTypeDefinition(owner).GetMethods().Single(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)=="get_UntypedItem");
        bool changed;
        do {
            int count=arrayGetters.Count;
            foreach(var array in arrays.Keys.ToArray())
                if(!arrayGetters.ContainsKey(array))arrayGetters.Add(array,Discover(handle,context:new GenericContext([array.Element!],[])));
            changed=count!=arrayGetters.Count;
        }while(changed);
    }
    private void EmitArrayValues(StringBuilder output)
    {
        if(!arrayValueAccess)return;
        output.AppendLine("define private ptr @ha_managed_array_getvalue(ptr %ctx, ptr %array, i32 %index) {\nentry:\n  %nil = icmp eq ptr %array, null\n  br i1 %nil, label %null, label %dispatch\nnull:\n  call void @ha_exception_raise(ptr %ctx, i32 3)\n  ret ptr null\ndispatch:");
        int i=0;
        foreach(var (array,method) in arrayGetters) {
            output.AppendLine($"  %kind{i} = call i32 @ha_object_type_equals(ptr %array, ptr {TypeInfo(array)})\n  %match{i} = icmp ne i32 %kind{i}, 0\n  br i1 %match{i}, label %get{i}, label %next{i}\nget{i}:\n  %value{i} = call ptr @{method.Symbol}(ptr %ctx, ptr %array, i32 %index)\n  ret ptr %value{i}\nnext{i}:");i++;
        }
        output.AppendLine("  call void @ha_exception_raise(ptr %ctx, i32 13)\n  ret ptr null\n}");
    }
}
