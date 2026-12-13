using System.Text;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private void EmitMarshalCallbacks(StringBuilder o)
    {
        foreach(var (type,name) in marshalCallbacks) {
            var (result,parameters)=DelegateSignature(type);
            var types=parameters.ToList();if(result!=CliType.Void)types.Add(result);
            string storage=EmitMarshalStorage(o,name,types);
            var descriptors=parameters.Select(t=>"ptr @"+MarshalTypeInfo(t)).Concat(Enumerable.Repeat("ptr null",4-parameters.Length));
            o.AppendLine($"@{name}_signature = constant %ha_marshal_signature {{ptr @{MarshalTypeInfo(result)},i32 {parameters.Length},[4 x ptr] [{string.Join(",",descriptors)}]}}");
            o.AppendLine($"define internal i32 @{name}_register(ptr %ctx,ptr %delegate) {{\nentry:\n  %token = call i32 @ha_callback_register_marshaled(ptr %ctx,ptr %delegate,ptr {TypeInfo(type)},ptr @{name}_signature,ptr @{name}_marshal_visit)\n  ret i32 %token\n}}");
            // An ordinary managed delegate Invoke uses managed storage directly;
            // it never serializes strings merely to call another C# method.
            o.AppendLine($"define internal void @{name}_managed_visit(ptr %ctx,ptr %method,ptr %target,i32 %static,ptr %args,ptr %result) noinline {{\nentry:");
            for(int i=0;i<parameters.Length;i++)o.AppendLine($"  %p{i} = getelementptr %{storage},ptr %args,i32 0,i32 {i}\n  %a{i} = load {parameters[i].Llvm},ptr %p{i}");
            o.AppendLine("  %is_static = icmp ne i32 %static,0\n  br i1 %is_static,label %static_call,label %instance_call");
            foreach(bool isStatic in new[]{true,false}) {
                string label=isStatic ? "static" : "instance";var args=new List<string>{"ptr %ctx"};if(!isStatic)args.Add("ptr %target");
                args.AddRange(parameters.Select((p,i)=>p.Llvm+" %a"+i));
                o.AppendLine($"{label}_call:\n  {(result==CliType.Void ? "" : "%"+label+"_result = ")}call {result.Llvm} %method({string.Join(",",args)})");
                if(result!=CliType.Void)o.AppendLine($"  store {result.Llvm} %{label}_result,ptr %result");
                o.AppendLine("  ret void");
            }
            o.AppendLine("}");
            o.AppendLine($"define internal void @{name}_marshal_visit(ptr %ctx,ptr %method,ptr %target,i32 %static,ptr %args,ptr %result) noinline {{\nentry:");
            MarshalScopeAlloc(o,storage);
            o.AppendLine("  %frame_slot = getelementptr i64,ptr %args,i32 4\n  %frame = load ptr,ptr %frame_slot,align 8");
            for(int i=0;i<types.Count;i++)o.AppendLine($"  %m{i} = getelementptr %{storage},ptr %storage,i32 0,i32 {i}");
            int id=0;MarshalCheck(o,$"call i32 @ha_marshal_scope_enter(ptr %ctx,ptr %scope,ptr %storage,ptr @{storage}_info)",id++,"  ret void",false);
            for(int i=0;i<parameters.Length;i++) {
                o.AppendLine($"  %slot{i} = getelementptr i64,ptr %args,i32 {i}");
                string source="%slot"+i;
                if(ComplexMarshal(parameters[i])) {o.AppendLine($"  %wire{i} = load ptr,ptr %slot{i},align 8");source="%wire"+i;}
                MarshalCheck(o,$"call i32 @ha_marshal_unpack(ptr %ctx,ptr %frame,ptr @{MarshalTypeInfo(parameters[i])},ptr {source},ptr %m{i})",id++,"  ret void");
            }
            string output=result==CliType.Void ? "null" : "%m"+parameters.Length;
            o.AppendLine($"  call void @{name}_managed_visit(ptr %ctx,ptr %method,ptr %target,i32 %static,ptr %storage,ptr {output})\n  %pending = call ptr @ha_exception_pending(ptr %ctx)\n  %clear = icmp eq ptr %pending,null\n  br i1 %clear,label %pack_result,label %done\npack_result:");
            if(result!=CliType.Void) {
                string target="%result";
                if(ComplexMarshal(result)){o.AppendLine("  %wire_result = load ptr,ptr %result,align 8");target="%wire_result";}
                MarshalCheck(o,$"call i32 @ha_marshal_pack(ptr %ctx,ptr %frame,ptr @{MarshalTypeInfo(result)},ptr {output},ptr {target})",id++,"  ret void");
            }
            o.AppendLine("  br label %done\ndone:\n  call void @ha_marshal_scope_leave(ptr %ctx,ptr %scope)\n  ret void\n}");
            var formals=new[]{"ptr %ctx","ptr %delegate"}.Concat(parameters.Select((p,i)=>p.Llvm+" %v"+i));
            o.AppendLine($"define internal {result.Llvm} @{name}_invoke({string.Join(",",formals)}) {{\nentry:");
            MarshalScopeAlloc(o,storage);
            for(int i=0;i<types.Count;i++)o.AppendLine($"  %m{i} = getelementptr %{storage},ptr %storage,i32 0,i32 {i}");
            for(int i=0;i<parameters.Length;i++)o.AppendLine($"  store {parameters[i].Llvm} %v{i},ptr %m{i}");
            string ret=result==CliType.Void ? "  ret void" : $"  ret {result.Llvm} {result.Zero}";
            MarshalCheck(o,$"call i32 @ha_marshal_scope_enter(ptr %ctx,ptr %scope,ptr %storage,ptr @{storage}_info)",0,ret,false);
            o.AppendLine($"  call void @ha_delegate_visit(ptr %ctx,ptr %delegate,ptr {TypeInfo(type)},ptr @{name}_managed_visit,ptr %storage,ptr {output})\n  call void @ha_marshal_scope_leave(ptr %ctx,ptr %scope)");
            if(result==CliType.Void)o.AppendLine("  ret void\n}");
            else o.AppendLine($"  %value = load {result.Llvm},ptr {output}\n  ret {result.Llvm} %value\n}}");
        }
    }
}
