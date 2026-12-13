using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Text;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private readonly Dictionary<CliType,string> callbackThunks=[];
    private (CliType Result,CliType[] Parameters) DelegateSignature(CliType type)
    {
        if(type.Kind!=TypeKind.Delegate)throw new CompilationException("A concrete delegate type is required");
        if(type.Definition.IsNil)return (CliType.Void,type.Token==0 ? [] :
            [CliType.Object,DefinedType(metadata.TypeDefinitions.Single(h=>TypeName(h)=="System.Device.Gpio.PinValueChangedEventArgs"))]);
        var s=metadata.GetTypeDefinition(type.Definition).GetMethods().Select(metadata.GetMethodDefinition)
            .Single(m=>metadata.GetString(m.Name)=="Invoke").DecodeSignature(signatures,TypeContext(type));
        bool Valid(CliType t)=>t.IsInteger || t.IsFloat || t.IsReference || t.Kind==TypeKind.ValueType && !IsByRefLike(t);
        if(s.ParameterTypes.Length>4 || s.ParameterTypes.Any(t=>!Valid(t)) || s.ReturnType!=CliType.Void && !Valid(s.ReturnType))
            throw new CompilationException("Managed delegates support at most four value/reference arguments; byref/ref-like signatures require an explicit adapter");
        return (s.ReturnType,s.ParameterTypes.ToArray());
    }
    private string CallbackName(CliType type)
    {
        var signature=DelegateSignature(type);
        if(signature.Parameters.Length>4 || signature.Parameters.Any(t=>!NativeScalar(t)) || (signature.Result!=CliType.Void && !NativeScalar(signature.Result)))
            throw new CompilationException("Native callbacks support <=4 int/uint/long/ulong/float/double arguments and a numeric/void result; reference, byref and aggregate callbacks need an explicit adapter");
        if(!callbackThunks.TryGetValue(type,out var name))callbackThunks.Add(type,name="ha_cb_"+callbackThunks.Count);
        return name;
    }
    private RuntimeIntrinsic? CallbackIntrinsic(Instruction instruction,EntityHandle handle)
    {
        if(instruction.Op!=OpCodes.Call)return null;
        CliType[] generic=[];
        if(handle.Kind==HandleKind.MethodSpecification) {
            var spec=metadata.GetMethodSpecification((MethodSpecificationHandle)handle);
            generic=spec.DecodeSignature(signatures,activeMethod?.Generic).ToArray();handle=spec.Method;
        }
        if(handle.Kind!=HandleKind.MethodDefinition)return null;
        var method=metadata.GetMethodDefinition((MethodDefinitionHandle)handle);
        if(TypeName(method.GetDeclaringType())!="NilFramework.Interop.CallbackRuntime")return null;
        if((method.Attributes&MethodAttributes.Static)==0)throw new CompilationException("Callback intrinsics must be static");
        string name=metadata.GetString(method.Name);
        var signature=method.DecodeSignature(signatures,new GenericContext([],generic));
        if(name=="RegisterMarshalled" && generic.Length==1 && signature.ParameterTypes.SequenceEqual(generic) && signature.ReturnType==CliType.Int32)
            return new(MarshalCallbackName(generic[0])+"_register",generic,CliType.Int32);
        if(name=="Register" && generic.Length==1 && signature.ParameterTypes.SequenceEqual(generic) && signature.ReturnType==CliType.Int32)
            return new(CallbackName(generic[0])+"_register",generic,CliType.Int32);
        if(generic.Length!=0 || !signature.ParameterTypes.SequenceEqual(new[]{CliType.Int32}))throw new CompilationException("Invalid callback intrinsic signature");
        return name switch {
            "Unregister" when signature.ReturnType==CliType.Int32 => new("ha_callback_unregister",[CliType.Int32],CliType.Int32),
            "IsRegistered" when signature.ReturnType==CliType.Int32 => new("ha_callback_is_registered",[CliType.Int32],CliType.Int32),
            "TakeException" when signature.ReturnType==CliType.Exception => new("ha_callback_take_exception",[CliType.Int32],CliType.Exception,NullableResult:true),
            _ => throw new CompilationException("Unknown callback intrinsic")
        };
    }
    private static int CallbackKind(CliType type)=>type.Kind switch {
        TypeKind.Void=>0,TypeKind.Int32=>1,TypeKind.UInt32=>2,TypeKind.Int64=>3,TypeKind.UInt64=>4,TypeKind.Single=>5,TypeKind.Double=>6,
        _=>throw new CompilationException("Unsupported native callback scalar")
    };
    private void EmitCallbackThunks(StringBuilder o)
    {
        if(callbackThunks.Count==0)return;
        o.AppendLine("%ha_callback_signature = type { i32, i32, [4 x i32] }\ndeclare i32 @ha_callback_register(ptr,ptr,ptr,ptr,ptr)");
        foreach(var (type,name) in callbackThunks) {
            var (result,parameters)=DelegateSignature(type);
            var kinds=parameters.Select(CallbackKind).Concat(Enumerable.Repeat(0,4-parameters.Length));
            o.AppendLine($"@{name}_signature = private constant %ha_callback_signature {{ i32 {CallbackKind(result)}, i32 {parameters.Length}, [4 x i32] [{string.Join(", ",kinds.Select(k=>"i32 "+k))}] }}");
            o.AppendLine($"define internal i32 @{name}_register(ptr %ctx,ptr %delegate) {{\nentry:\n  %token = call i32 @ha_callback_register(ptr %ctx,ptr %delegate,ptr {TypeInfo(type)},ptr @{name}_signature,ptr @{name}_visit)\n  ret i32 %token\n}}");
            o.AppendLine($"define internal void @{name}_visit(ptr %ctx,ptr %method,ptr %target,i32 %static,ptr %args,ptr %result) noinline {{\nentry:");
            for(int i=0;i<parameters.Length;i++)o.AppendLine($"  %p{i} = getelementptr i64,ptr %args,i32 {i}\n  %a{i} = load {parameters[i].Llvm},ptr %p{i},align 8");
            o.AppendLine("  %is_static = icmp ne i32 %static,0\n  br i1 %is_static,label %static_call,label %instance_call");
            foreach(bool isStatic in new[]{true,false}) {
                string label=isStatic ? "static" : "instance";
                var args=new List<string>{"ptr %ctx"};if(!isStatic)args.Add("ptr %target");
                args.AddRange(parameters.Select((p,i)=>p.Llvm+" %a"+i));
                o.AppendLine($"{label}_call:\n  {(result==CliType.Void ? "" : "%"+label+"_result = ")}call {result.Llvm} %method({string.Join(", ",args)})");
                if(result!=CliType.Void)o.AppendLine($"  store {result.Llvm} %{label}_result,ptr %result,align 8");
                o.AppendLine("  ret void");
            }
            o.AppendLine("}");
            var formals=new[]{"ptr %ctx","ptr %delegate"}.Concat(parameters.Select((p,i)=>p.Llvm+" %v"+i));
            o.AppendLine($"define internal {result.Llvm} @{name}_invoke({string.Join(", ",formals)}) {{\nentry:\n  %args = alloca [4 x i64],align 8\n  %result = alloca i64,align 8\n  store i64 0,ptr %result,align 8");
            for(int i=0;i<parameters.Length;i++)o.AppendLine($"  %p{i} = getelementptr [4 x i64],ptr %args,i32 0,i32 {i}\n  store {parameters[i].Llvm} %v{i},ptr %p{i},align 8");
            o.AppendLine($"  call void @ha_delegate_visit(ptr %ctx,ptr %delegate,ptr {TypeInfo(type)},ptr @{name}_visit,ptr %args,ptr %result)");
            if(result==CliType.Void)o.AppendLine("  ret void\n}");
            else o.AppendLine($"  %value = load {result.Llvm},ptr %result,align 8\n  ret {result.Llvm} %value\n}}");
        }
    }
}
