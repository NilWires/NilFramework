using System.Reflection.Metadata.Ecma335;
using System.Text;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private readonly Dictionary<CliType,string> managedDelegates=[];
    private static string DelegateDescriptor(CliType type)=>"ha_delegate_"+MetadataTokens.GetRowNumber(type.Definition)+(type.GenericArguments==null?"":"_g"+type.Token)+"_info";
    private string ManagedDelegateName(CliType type)
    {
        var signature=DelegateSignature(type);
        foreach(var argument in signature.Parameters.Append(signature.Result)){
            RememberArrayTypes(argument);
            if(argument.Kind==TypeKind.ValueType)Layout(argument);
        }
        interfaceTests.Add(type);
        if(!managedDelegates.TryGetValue(type,out var name))managedDelegates.Add(type,name="ha_managed_delegate_"+managedDelegates.Count);
        return name;
    }
    private void EmitManagedDelegates(StringBuilder output)
    {
        if(needsObjectEquality){
            output.AppendLine("define private i32 @ha_delegate_object_equals(ptr %ctx,ptr %left,ptr %right) {\nentry:\n  %type = load ptr,ptr %left\n  %match = call i32 @ha_object_type_equals(ptr %right,ptr %type)\n  %same_type = icmp ne i32 %match,0\n  br i1 %same_type,label %compare,label %different\ndifferent:\n  ret i32 0\ncompare:\n  %equal = call i32 @ha_delegate_equal(ptr %ctx,ptr %left,ptr %right)\n  ret i32 %equal\n}");
            output.AppendLine($"define private void @ha_delegate_hash_visit(ptr %ctx,ptr %method,ptr %target,i32 %static,ptr %args,ptr %result) {{\nentry:\n  %method_bits = ptrtoint ptr %method to {SizeType}\n  %target_bits = ptrtoint ptr %target to {SizeType}\n  %bits = xor {SizeType} %method_bits,%target_bits");
            if(pointerBits==64)output.AppendLine("  %high = lshr i64 %bits,32\n  %folded = xor i64 %bits,%high\n  %part = trunc i64 %folded to i32");
            string part=pointerBits==64?"%part":"%bits";
            output.AppendLine($"  %previous = load i32,ptr %result\n  %mixed = mul i32 %previous,31\n  %hash = xor i32 %mixed,{part}\n  store i32 %hash,ptr %result\n  ret void\n}}\ndefine private i32 @ha_delegate_hash(ptr %ctx,ptr %delegate) {{\nentry:\n  %result = alloca i32,align 4\n  store i32 17,ptr %result\n  %type = load ptr,ptr %delegate\n  call void @ha_delegate_visit(ptr %ctx,ptr %delegate,ptr %type,ptr @ha_delegate_hash_visit,ptr null,ptr %result)\n  %hash = load i32,ptr %result\n  ret i32 %hash\n}}");
        }
        foreach(var (type,name) in managedDelegates){
            var (result,parameters)=DelegateSignature(type);
            var fields=parameters.ToList();if(result!=CliType.Void)fields.Add(result);
            string storage=EmitMarshalStorage(output,name,fields);
            string destination=result==CliType.Void?"null":"%result_slot";
            output.AppendLine($"define internal void @{name}_visit(ptr %ctx,ptr %method,ptr %target,i32 %static,ptr %args,ptr %result) noinline {{\nentry:");
            for(int i=0;i<parameters.Length;i++)output.AppendLine($"  %p{i} = getelementptr %{storage},ptr %args,i32 0,i32 {i}\n  %a{i} = load {parameters[i].Llvm},ptr %p{i}");
            output.AppendLine("  %is_static = icmp ne i32 %static,0\n  br i1 %is_static,label %static_call,label %instance_call");
            foreach(bool isStatic in new[]{true,false}){
                string label=isStatic?"static":"instance";
                var arguments=new List<string>{"ptr %ctx"};if(!isStatic)arguments.Add("ptr %target");
                arguments.AddRange(parameters.Select((p,i)=>p.Llvm+" %a"+i));
                output.AppendLine($"{label}_call:\n  {(result==CliType.Void?"":"%"+label+"_result = ")}call {result.Llvm} %method({string.Join(",",arguments)})");
                if(result!=CliType.Void)output.AppendLine($"  store {result.Llvm} %{label}_result,ptr %result");
                output.AppendLine("  ret void");
            }
            output.AppendLine("}");
            var formals=new[]{"ptr %ctx","ptr %delegate"}.Concat(parameters.Select((p,i)=>p.Llvm+" %v"+i));
            string ret=result==CliType.Void?"  ret void":$"  ret {result.Llvm} {result.Zero}";
            output.AppendLine($"define internal {result.Llvm} @{name}_invoke({string.Join(",",formals)}) {{\nentry:\n  %storage = alloca %{storage},align 8\n  store %{storage} zeroinitializer,ptr %storage\n  %frame = alloca %ha_root_frame,align 8\n  store %ha_root_frame zeroinitializer,ptr %frame\n  %root = alloca %ha_value_root,align 8\n  store %ha_value_root zeroinitializer,ptr %root");
            for(int i=0;i<parameters.Length;i++)output.AppendLine($"  %p{i} = getelementptr %{storage},ptr %storage,i32 0,i32 {i}\n  store {parameters[i].Llvm} %v{i},ptr %p{i}");
            if(result!=CliType.Void)output.AppendLine($"  %result_slot = getelementptr %{storage},ptr %storage,i32 0,i32 {parameters.Length}");
            output.AppendLine($"  %valid = call i32 @{InterfaceTestSymbol(type)}(ptr %delegate)\n  %compatible = icmp ne i32 %valid,0\n  br i1 %compatible,label %push,label %invalid\ninvalid:\n  call void @ha_exception_raise(ptr %ctx,i32 6)\n{ret}\npush:\n  %push_status = call i32 @ha_roots_push(ptr %ctx,ptr %frame,ptr null,{SizeType} 0)\n  %pushed = icmp eq i32 %push_status,0\n  br i1 %pushed,label %value_root,label %push_failed\npush_failed:\n  call void @ha_exception_raise_status(ptr %ctx,i32 %push_status)\n{ret}\nvalue_root:\n  %root_status = call i32 @ha_value_root_push(ptr %ctx,ptr %root,ptr %frame,ptr %storage,ptr @{storage}_info)\n  %rooted = icmp eq i32 %root_status,0\n  br i1 %rooted,label %invoke,label %root_failed\nroot_failed:\n  call i32 @ha_roots_pop(ptr %ctx,ptr %frame)\n  call void @ha_exception_raise_status(ptr %ctx,i32 %root_status)\n{ret}\ninvoke:\n  %actual = load ptr,ptr %delegate\n  call void @ha_delegate_visit(ptr %ctx,ptr %delegate,ptr %actual,ptr @{name}_visit,ptr %storage,ptr {destination})\n  call i32 @ha_roots_pop(ptr %ctx,ptr %frame)");
            if(result==CliType.Void)output.AppendLine("  ret void\n}");
            else output.AppendLine($"  %value = load {result.Llvm},ptr %result_slot\n  ret {result.Llvm} %value\n}}");
        }
    }
}
