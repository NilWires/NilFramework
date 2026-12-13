using System.Reflection.Metadata;
using System.Text;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private readonly Dictionary<MethodDefinitionHandle,MethodModel> delegatePointers=[];
    private readonly Dictionary<MethodDefinitionHandle,MethodModel> virtualDelegatePointers=[];
    internal CliType DelegateReceiver(MethodModel method)
    {
        var type=method.Arguments[0];
        return type.IsByRef?new(TypeKind.Boxed,Element:type.Element):type;
    }
    private static string DelegatePointerSymbol(MethodModel method)=>method.IsStatic?method.Symbol:method.Symbol+"_delegate_bound";
    private void RememberDelegatePointer(MethodModel method,bool virtualPointer)
    {
        if(method.Native)throw new CompilationException("Native method pointers require an explicit managed adapter");
        if(virtualPointer && method.IsStatic)throw new CompilationException("ldvirtftn requires an instance method");
        if(virtualPointer && IsVirtual(method) && !method.Arguments[0].IsByRef){virtualDelegatePointers.TryAdd(method.Identity,method);return;}
        if(IsAbstract(method))throw new CompilationException("Cannot bind an abstract method without virtual dispatch");
        if(method.IsStatic)return;
        if(method.Arguments[0].IsByRef)RememberBox(method.Arguments[0].Element!);
        else if(!method.Arguments[0].IsReference)throw new CompilationException("Delegate receiver requires a reference or boxed value");
        var receiver=DelegateReceiver(method);if(InterfaceTest(receiver))interfaceTests.Add(receiver);
        delegatePointers.TryAdd(method.Identity,method);
    }
    private void PrepareDelegatePointers()
    {
        foreach(var target in virtualDelegatePointers.Values)
            foreach(var entry in dispatch.GetValueOrDefault(target.Identity)??[])RememberDelegatePointer(entry.Implementation,false);
    }
    private void EmitDelegatePointers(StringBuilder output)
    {
        foreach(var method in delegatePointers.Values){
            var receiver=DelegateReceiver(method);var result=method.Signature.ReturnType;
            var formals=new[]{"ptr %ctx","ptr %receiver"}.Concat(method.Arguments.Skip(1).Select((t,i)=>t.Llvm+" %a"+i));
            output.AppendLine($"define private {result.Llvm} @{DelegatePointerSymbol(method)}({string.Join(",",formals)}) {{\nentry:");
            string test=InterfaceTest(receiver)?$"@{InterfaceTestSymbol(receiver)}(ptr %receiver)":$"@ha_object_is(ptr %receiver,ptr {TypeInfo(receiver)})";
            output.AppendLine($"  %valid = call i32 {test}\n  %ok = icmp ne i32 %valid,0\n  br i1 %ok,label %invoke,label %invalid\ninvalid:\n  call void @ha_exception_raise(ptr %ctx,i32 12)\n  ret {result.Llvm}{(result==CliType.Void?"":" "+result.Zero)}\ninvoke:");
            string value=method.Arguments[0].IsByRef?EmitBoxedReceiver(output,receiver,"%receiver","bound"):"%receiver";
            var arguments=new[]{"ptr %ctx",method.Arguments[0].Llvm+" "+value}.Concat(method.Arguments.Skip(1).Select((t,i)=>t.Llvm+" %a"+i));
            output.AppendLine($"  {(result==CliType.Void?"":"%result = ")}call {result.Llvm} @{method.Symbol}({string.Join(",",arguments)})\n  ret {result.Llvm}{(result==CliType.Void?"":" %result")}\n}}");
        }
        foreach(var target in virtualDelegatePointers.Values){
            output.AppendLine($"define private ptr @{target.Symbol}_delegate_resolve(ptr %ctx,ptr %receiver) {{\nentry:");int index=0;
            foreach(var entry in dispatch.GetValueOrDefault(target.Identity)??[]){
                output.AppendLine($"  %match{index} = call i32 @ha_object_type_equals(ptr %receiver,ptr {TypeInfo(entry.Type)})\n  %ok{index} = icmp ne i32 %match{index},0\n  br i1 %ok{index},label %found{index},label %next{index}\nfound{index}:\n  ret ptr @{DelegatePointerSymbol(entry.Implementation)}\nnext{index}:");index++;
            }
            output.AppendLine("  call void @ha_exception_raise(ptr %ctx,i32 12)\n  ret ptr null\n}");
        }
    }
}
