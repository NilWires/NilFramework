using System.Reflection.Metadata;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private void DiscoverMarshalExports()
    {
        foreach(var handle in metadata.MethodDefinitions)foreach(var attribute in metadata.GetMethodDefinition(handle).GetCustomAttributes()) {
            var a=metadata.GetCustomAttribute(attribute);
            if(a.Constructor.Kind!=HandleKind.MethodDefinition || TypeName(metadata.GetMethodDefinition((MethodDefinitionHandle)a.Constructor).GetDeclaringType())!="NilFramework.Interop.NativeExportAttribute")continue;
            if(!objects)throw new CompilationException("NativeExport requires the managed profile");
            var blob=metadata.GetBlobReader(a.Value);
            if(blob.ReadUInt16()!=1)throw new CompilationException("Invalid NativeExport metadata");
            string? entry=blob.ReadSerializedString();
            if(entry==null || !Regex.IsMatch(entry,"^[A-Za-z_][A-Za-z0-9_]*$") || entry.StartsWith("ha_") || blob.ReadUInt16()!=0 || blob.RemainingBytes!=0 || marshalExports.Values.Contains(entry))throw new CompilationException("NativeExport requires one unique non-reserved C identifier");
            var m=Discover(handle);
            if(metadata.GetMethodDefinition(handle).GetParameters().Select(metadata.GetParameter)
                .Any(p=>!p.GetMarshallingDescriptor().IsNil || (p.Attributes&(ParameterAttributes.In|ParameterAttributes.Out))!=0))
                throw new CompilationException("NativeExport uses value arguments without MarshalAs/In/Out annotations");
            if(m.Native || !m.IsStatic || m.Arguments.Any(t=>!MarshalArgument(t)) || (m.Signature.ReturnType!=CliType.Void && !MarshalArgument(m.Signature.ReturnType)))
                throw new CompilationException("NativeExport supports static methods with value numeric/string/struct parameters and numeric/string/struct/void results; byrefs need an adapter");
            foreach(var t in m.Arguments.Append(m.Signature.ReturnType))RememberMarshalType(t);
            marshalExports.Add(m.Identity,entry);
        }
        if(methods.Values.Any(m=>m.Native && marshalExports.Values.Contains(m.Symbol)))throw new CompilationException("Native import and export symbols must be distinct; use a C bridge or managed direct call");
    }
    private void EmitMarshalExports(StringBuilder o)
    {
        foreach(var (identity,entry) in marshalExports) {
            var m=methods[identity];var result=m.Signature.ReturnType;var types=m.Arguments.ToList();if(result!=CliType.Void)types.Add(result);
            string storage=EmitMarshalStorage(o,"ha_export_"+entry,types);
            var formals=new List<string>{"ptr %frame"};formals.AddRange(m.Arguments.Select((t,i)=>(ComplexMarshal(t) ? "ptr" : t.Llvm)+" %a"+i));
            if(result!=CliType.Void)formals.Add("ptr %native_result");
            o.AppendLine($"define i32 @{entry}({string.Join(",",formals)}) noinline {{\nentry:\n  %export_allowed = call i32 @ha_marshal_export_allowed(ptr %frame)\n  %can_enter = icmp ne i32 %export_allowed,0\n  br i1 %can_enter,label %allowed,label %rejected\nrejected:\n  ret i32 1\nallowed:\n  %context_address = getelementptr %ha_marshal_frame,ptr %frame,i32 0,i32 0\n  %ctx = load ptr,ptr %context_address\n  %incoming = call ptr @ha_exception_pending(ptr %ctx)\n  %clear = icmp eq ptr %incoming,null\n  br i1 %clear,label %begin,label %pending\npending:\n  ret i32 4\nbegin:");
            if(result!=CliType.Void)o.AppendLine("  %valid_result = icmp ne ptr %native_result,null\n  br i1 %valid_result,label %storage_begin,label %rejected\nstorage_begin:");
            o.AppendLine("  %used_address = getelementptr %ha_marshal_frame,ptr %frame,i32 0,i32 3\n  %checkpoint = load i32,ptr %used_address\n  %active_address = getelementptr %ha_marshal_frame,ptr %frame,i32 0,i32 4\n  %active = load i32,ptr %active_address\n  %active_next = add i32 %active,1\n  store i32 %active_next,ptr %active_address");
            string failure="  call void @ha_marshal_export_end(ptr %frame,i32 %checkpoint,i32 4)\n  ret i32 4";
            MarshalScopeAlloc(o,storage);
            for(int i=0;i<types.Count;i++)o.AppendLine($"  %m{i} = getelementptr %{storage},ptr %storage,i32 0,i32 {i}");
            int id=0;MarshalCheck(o,$"call i32 @ha_marshal_scope_enter(ptr %ctx,ptr %scope,ptr %storage,ptr @{storage}_info)",id++,failure,false);
            if(result!=CliType.Void)MarshalCheck(o,$"call i32 @ha_marshal_export_storage(ptr %frame,ptr @{MarshalTypeInfo(result)},ptr %native_result)",id++,failure);
            for(int i=0;i<m.Arguments.Length;i++)if(ComplexMarshal(types[i])) {
                string forbidden=result==CliType.Void ? "null" : "%native_result";
                string bytes=result==CliType.Void ? "0" : $"ptrtoint (ptr getelementptr ({WireType(result)},ptr null,i32 1) to i32)";
                MarshalCheck(o,$"call i32 @ha_marshal_validate(ptr %frame,ptr @{MarshalTypeInfo(types[i])},ptr %a{i},ptr {forbidden},i32 {bytes})",id++,failure);
            }
            for(int i=0;i<m.Arguments.Length;i++) {
                if(ComplexMarshal(types[i]))MarshalCheck(o,$"call i32 @ha_marshal_unpack(ptr %ctx,ptr %frame,ptr @{MarshalTypeInfo(types[i])},ptr %a{i},ptr %m{i})",id++,failure);
                else o.AppendLine($"  store {types[i].Llvm} %a{i},ptr %m{i}");
            }
            var actual=new List<string>{"ptr %ctx"};
            for(int i=0;i<m.Arguments.Length;i++){o.AppendLine($"  %v{i} = load {types[i].Llvm},ptr %m{i}");actual.Add(types[i].Llvm+" %v"+i);}
            o.AppendLine("  %boundary = alloca %ha_eh_boundary\n  call void @ha_eh_boundary_enter(ptr %ctx,ptr %boundary)");
            o.AppendLine($"  {(result==CliType.Void ? "" : "%value = ")}call {result.Llvm} @{m.Symbol}({string.Join(",",actual)})\n  call void @ha_eh_boundary_leave(ptr %ctx,ptr %boundary)");
            if(result!=CliType.Void)o.AppendLine($"  store {result.Llvm} %value,ptr %m{m.Arguments.Length}");
            o.AppendLine("  %exception = call ptr @ha_exception_pending(ptr %ctx)\n  %success = icmp eq ptr %exception,null\n  br i1 %success,label %pack,label %exceptional\nexceptional:\n  call void @ha_exception_restore(ptr %ctx,ptr %exception)\n  call void @ha_marshal_scope_leave(ptr %ctx,ptr %scope)\n  call void @ha_marshal_export_end(ptr %frame,i32 %checkpoint,i32 4)\n  ret i32 4\npack:");
            if(result!=CliType.Void) {
                o.AppendLine($"  %wire = alloca {WireType(result)},align 8\n  store {WireType(result)} zeroinitializer,ptr %wire");
                MarshalCheck(o,$"call i32 @ha_marshal_pack(ptr %ctx,ptr %frame,ptr @{MarshalTypeInfo(result)},ptr %m{m.Arguments.Length},ptr %wire)",id++,failure);
                o.AppendLine($"  %copied = load {WireType(result)},ptr %wire\n  store {WireType(result)} %copied,ptr %native_result,align 1");
            }
            o.AppendLine("  call void @ha_marshal_scope_leave(ptr %ctx,ptr %scope)\n  call void @ha_marshal_export_end(ptr %frame,i32 %checkpoint,i32 0)\n  ret i32 0\n}");
        }
    }
}
