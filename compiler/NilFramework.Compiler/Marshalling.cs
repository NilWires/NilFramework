using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;
using System.Text.RegularExpressions;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler
{
    private readonly Dictionary<CliType,string> marshalStructs=[];
    private readonly Dictionary<CliType,string> marshalCallbacks=[];
    private readonly Dictionary<MethodDefinitionHandle,string> marshalExports=[];
    private bool HasNativeMarshalling(MethodDefinition method) => method.GetCustomAttributes().Any(h=> {
        var c=metadata.GetCustomAttribute(h).Constructor;
        return c.Kind==HandleKind.MethodDefinition && TypeName(metadata.GetMethodDefinition((MethodDefinitionHandle)c).GetDeclaringType())=="NilFramework.Interop.NativeMarshallingAttribute";
    });
    private static bool MarshalArgument(CliType t)=>NativeScalar(t) || t.Kind is TypeKind.String or TypeKind.ValueType;
    private void RememberMarshalType(CliType t,int depth=0,bool field=false)
    {
        if(t.IsNativeInteger)throw new CompilationException("Native-sized integers are supported in scalar C ABI calls; explicit wire marshalling requires a fixed-width integer or an owner-checked native adapter");
        if(depth>8)throw new CompilationException("Native struct nesting exceeds 8");
        if(t==CliType.Void || NativeScalar(t) || t==CliType.String || (field && t.IsInteger))return;
        if(t.Kind!=TypeKind.ValueType || t.Definition.IsNil || (t.GenericArguments?.Length ?? 0)!=0)
            throw new CompilationException("Explicit marshalling supports numeric values, strings and non-generic sequential structs; arrays/classes/pointers need an adapter");
        if(depth+MarshalDepth(t)>=8)throw new CompilationException("Native struct nesting exceeds 8 levels");
        if(marshalStructs.ContainsKey(t))return;
        var definition=metadata.GetTypeDefinition(t.Definition);var packing=definition.GetLayout();
        if((definition.Attributes&TypeAttributes.LayoutMask)!=TypeAttributes.SequentialLayout || packing.PackingSize!=0 || packing.Size!=0 || (definition.Attributes&TypeAttributes.StringFormatMask)!=0 || IsByRefLike(t))
            throw new CompilationException("Marshalled structs require sequential layout, default packing and no explicit Size");
        var layout=Layout(t);
        if(layout.Fields.Count==0 || layout.Fields.Count>32)throw new CompilationException("Marshalled structs require 1..32 fields");
        if(layout.Fields.Select(f=>WireField(f.Name)).Distinct().Count()!=layout.Fields.Count)throw new CompilationException("Native field names collide after C identifier conversion");
        string name="ha_native_"+t.Symbol;
        marshalStructs.Add(t,name);
        foreach(var f in layout.Fields) {
            if(!metadata.GetFieldDefinition(f.Handle).GetMarshallingDescriptor().IsNil)throw new CompilationException("MarshalAs fields are not supported by explicit native marshalling");
            RememberMarshalType(f.Type,depth+1,true);
        }
        if(MeasureMarshalType(t,true).Size>1024 || MeasureMarshalType(t,false).Size>4096)throw new CompilationException("Marshalled struct exceeds the 1024-byte native / 4096-byte managed limit");
    }
    private (int Size,int Align) MeasureMarshalType(CliType t,bool native)
    {
        if(t.Kind==TypeKind.ValueType) {
            int size=0,alignment=1;
            foreach(var f in Layout(t).Fields) {var field=MeasureMarshalType(f.Type,native);alignment=Math.Max(alignment,field.Align);size=(size+field.Align-1)&~(field.Align-1);size+=field.Size;}
            return ((size+alignment-1)&~(alignment-1),alignment);
        }
        if(t==CliType.String)return native ? (pointerBits==32 ? 8 : 16,pointerBits/8) : (pointerBits/8,pointerBits/8);
        int bytes=native && t.Kind is TypeKind.Byte or TypeKind.SByte or TypeKind.Boolean ? 1 : native && t.Kind is TypeKind.Int16 or TypeKind.UInt16 or TypeKind.Char ? 2 : t.Bits/8;
        return (bytes,bytes);
    }
    private string MarshalCallbackName(CliType t)
    {
        var (result,args)=DelegateSignature(t);
        if(!t.Definition.IsNil && metadata.GetTypeDefinition(t.Definition).GetMethods().Select(metadata.GetMethodDefinition)
            .Single(m=>metadata.GetString(m.Name)=="Invoke").GetParameters().Select(metadata.GetParameter)
            .Any(p=>!p.GetMarshallingDescriptor().IsNil || (p.Attributes&(ParameterAttributes.In|ParameterAttributes.Out))!=0))
            throw new CompilationException("Marshalled callbacks use value arguments without MarshalAs/In/Out annotations");
        if(args.Length>4 || args.Any(a=>!MarshalArgument(a)) || (result!=CliType.Void && !MarshalArgument(result)))
            throw new CompilationException("Marshalled callbacks support <=4 numeric/string/sequential-struct arguments and numeric/string/struct/void results");
        foreach(var a in args.Append(result))RememberMarshalType(a);
        if(!marshalCallbacks.TryGetValue(t,out var name))marshalCallbacks.Add(t,name="ha_mcb_"+marshalCallbacks.Count);
        return name;
    }
    private static string Identifier(string name)=>Regex.Replace(name,"[^A-Za-z0-9_]","_");
    private string QualifiedInteropName(TypeDefinitionHandle h) {
        var d=metadata.GetTypeDefinition(h);var parent=d.GetDeclaringType();
        return parent.IsNil ? TypeName(h) : QualifiedInteropName(parent)+"_"+metadata.GetString(d.Name);
    }
    private string WireCName(CliType t)=>"HaNative_"+Identifier(QualifiedInteropName(t.Definition));
    private static string WireField(string name)=>"f_"+Identifier(name);
    private string MarshalTypeInfo(CliType t)=>t.Kind==TypeKind.ValueType ? "ha_mt_"+t.Symbol : "ha_mt_"+(t.Kind switch {
        TypeKind.Void=>"void",TypeKind.Int32=>"i32",TypeKind.UInt32=>"u32",TypeKind.Int64=>"i64",TypeKind.UInt64=>"u64",
        TypeKind.Single=>"f32",TypeKind.Double=>"f64",TypeKind.String=>"string",TypeKind.Byte=>"u8",TypeKind.SByte=>"i8",
        TypeKind.Int16=>"i16",TypeKind.UInt16=>"u16",TypeKind.Char=>"char",TypeKind.Boolean=>"bool",_=>throw new CompilationException("Unsupported marshal type")});
    private string WireType(CliType t)=>t.Kind==TypeKind.ValueType ? "%"+marshalStructs[t] : t.Kind switch {
        TypeKind.String=>"%ha_utf8_view",TypeKind.Byte or TypeKind.SByte or TypeKind.Boolean=>"i8",
        TypeKind.Int16 or TypeKind.UInt16 or TypeKind.Char=>"i16",_=>t.Llvm};
    private string WireCType(CliType t)=>t.Kind==TypeKind.ValueType ? WireCName(t) : t.Kind switch {
        TypeKind.String=>"HaUtf8View",TypeKind.Int32=>"int32_t",TypeKind.UInt32=>"uint32_t",TypeKind.Int64=>"int64_t",TypeKind.UInt64=>"uint64_t",
        TypeKind.Single=>"float",TypeKind.Double=>"double",TypeKind.Byte or TypeKind.Boolean=>"uint8_t",TypeKind.SByte=>"int8_t",
        TypeKind.Int16=>"int16_t",TypeKind.UInt16 or TypeKind.Char=>"uint16_t",TypeKind.Void=>"void",_=>throw new CompilationException("Unsupported C wire type")};
    private static string MarshalImportName(MethodModel m)=>"ha_marshal_import_"+MetadataTokens.GetRowNumber(m.Identity);
    private static bool ComplexMarshal(CliType t)=>t.Kind is TypeKind.String or TypeKind.ValueType;
    private string MarshalDeclaration(MethodModel m) {
        var args=new List<string>{"ptr"};args.AddRange(m.Arguments.Select(t=>t.IsByRef || ComplexMarshal(t) ? "ptr" : t.Llvm));
        if(m.Signature.ReturnType!=CliType.Void)args.Add("ptr");
        return $"declare i32 @{m.Symbol}({string.Join(",",args)})";
    }
    private int MarshalDepth(CliType t)=>Layout(t).Fields.Where(f=>f.Type.Kind==TypeKind.ValueType).Select(f=>1+MarshalDepth(f.Type)).DefaultIfEmpty(0).Max();
    private void EmitMarshallingTypes(StringBuilder o)
    {
        if(!methods.Values.Any(m=>m.Marshalled) && marshalCallbacks.Count==0 && marshalExports.Count==0)return;
        o.AppendLine("%ha_utf8_view = type { ptr,i32 }\n%ha_marshal_field = type { i32,i32,ptr }\n%ha_marshal_type = type { i32,i32,i32,i32,i32,ptr,ptr }\n%ha_marshal_signature = type { ptr,i32,[4 x ptr] }\n%ha_marshal_frame = type { ptr,ptr,i32,i32,i32 }\n%ha_marshal_scope = type { %ha_root_frame,%ha_value_root }");
        foreach(string n in new[]{"void","i32","u32","i64","u64","f32","f64","string","u8","i8","i16","u16","char","bool"})o.AppendLine($"@ha_mt_{n} = external constant %ha_marshal_type");
        o.AppendLine("declare i32 @ha_marshal_scope_enter(ptr,ptr,ptr,ptr)\ndeclare void @ha_marshal_scope_leave(ptr,ptr)\ndeclare i32 @ha_marshal_frame_init(ptr,ptr,ptr,i32)\ndeclare i32 @ha_marshal_pack(ptr,ptr,ptr,ptr,ptr)\ndeclare i32 @ha_marshal_unpack(ptr,ptr,ptr,ptr,ptr)\ndeclare void @ha_marshal_raise(ptr,i32)\ndeclare i32 @ha_callback_register_marshaled(ptr,ptr,ptr,ptr,ptr)");
        o.AppendLine("declare i32 @ha_marshal_ref_disjoint(ptr,ptr,ptr,ptr)");
        o.AppendLine("declare i32 @ha_marshal_export_allowed(ptr)");
        o.AppendLine("declare i32 @ha_marshal_export_storage(ptr,ptr,ptr)\ndeclare void @ha_marshal_export_end(ptr,i32,i32)\ndeclare i32 @ha_marshal_validate(ptr,ptr,ptr,ptr,i32)");
        foreach(var (t,name) in marshalStructs.OrderBy(x=>MarshalDepth(x.Key))) {
            var layout=Layout(t);o.AppendLine($"%{name} = type {{ {string.Join(",",layout.Fields.Select(f=>WireType(f.Type)))} }}");
        }
        foreach(var (t,name) in marshalStructs) {
            var layout=Layout(t);var fields=layout.Fields.Select(f=>$"%ha_marshal_field {{ i32 ptrtoint (ptr getelementptr ({t.Llvm},ptr null,i32 0,i32 {f.Index}) to i32), i32 ptrtoint (ptr getelementptr (%{name},ptr null,i32 0,i32 {f.Index}) to i32), ptr @{MarshalTypeInfo(f.Type)} }}");
            o.AppendLine($"@{name}_fields = private constant [{layout.Fields.Count} x %ha_marshal_field] [{string.Join(",",fields)}]");
            o.AppendLine($"@{MarshalTypeInfo(t)} = constant %ha_marshal_type {{ i32 8, i32 ptrtoint (ptr getelementptr ({t.Llvm},ptr null,i32 1) to i32), i32 ptrtoint (ptr getelementptr (%{name},ptr null,i32 1) to i32), i32 ptrtoint (ptr getelementptr ({{i8,%{name}}},ptr null,i32 0,i32 1) to i32), i32 {layout.Fields.Count},ptr @{name}_fields,ptr {TypeInfo(t)} }}");
        }
    }
    private string EmitMarshalStorage(StringBuilder o,string name,IReadOnlyList<CliType> fields)
    {
        string storage=name+"_storage";o.AppendLine($"%{storage} = type {{ {(fields.Count==0 ? "i8" : string.Join(",",fields.Select(t=>t.Llvm)))} }}");
        var refs=new List<string>();
        for(int i=0;i<fields.Count;i++) {
            var paths=fields[i].IsReference ? new[]{Array.Empty<int>()} : fields[i].Kind==TypeKind.ValueType ? ReferencePaths(Layout(fields[i])) : [];
            foreach(var p in paths)refs.Add($"i32 ptrtoint (ptr getelementptr (%{storage},ptr null,i32 0,i32 {i}{string.Concat(p.Select(n=>",i32 "+n))}) to i32)");
        }
        if(refs.Count!=0)o.AppendLine($"@{storage}_refs = private constant [{refs.Count} x i32] [{string.Join(",",refs)}]");
        o.AppendLine($"@{storage}_info = private constant %ha_type_info {{i32 5,i32 ptrtoint (ptr getelementptr (%{storage},ptr null,i32 1) to i32),i32 {refs.Count},ptr {(refs.Count==0 ? "null" : "@"+storage+"_refs")},i32 4,i32 0,ptr null}}");
        return storage;
    }
    private static bool OutArgument(MetadataReader metadata,MethodModel m,int index)=>metadata.GetMethodDefinition(m.Handle).GetParameters().Select(metadata.GetParameter)
        .Any(p=>p.SequenceNumber==index+1 && (p.Attributes&ParameterAttributes.Out)!=0 && (p.Attributes&ParameterAttributes.In)==0);
    private static void MarshalCheck(StringBuilder o,string expression,int id,string ret,bool scope=true,bool pending=false)
    {
        o.AppendLine($"  %status{id} = {expression}\n  %ok{id} = icmp eq i32 %status{id},0");
        string ok="%ok"+id;
        if(pending) {o.AppendLine($"  %pending{id} = call ptr @ha_exception_pending(ptr %ctx)\n  %clear{id} = icmp eq ptr %pending{id},null\n  %ready{id} = and i1 %ok{id},%clear{id}");ok="%ready"+id;}
        o.AppendLine($"  br i1 {ok},label %next{id},label %fail{id}\nfail{id}:\n  call void @ha_marshal_raise(ptr %ctx,i32 %status{id})");
        if(scope)o.AppendLine("  call void @ha_marshal_scope_leave(ptr %ctx,ptr %scope)");
        o.AppendLine(ret+"\nnext"+id+":");
    }
    private static void MarshalScopeAlloc(StringBuilder o,string storage) {
        o.AppendLine($"  %storage = alloca %{storage},align 8\n  store %{storage} zeroinitializer,ptr %storage\n  %scope = alloca %ha_marshal_scope,align 8\n  store %ha_marshal_scope zeroinitializer,ptr %scope");
    }
    private void EmitMarshalImports(StringBuilder o)
    {
        foreach(var m in methods.Values.Where(m=>m.Marshalled)) {
            string name=MarshalImportName(m);var types=m.Arguments.Select(t=>t.IsByRef ? t.Element! : t).ToList();var result=m.Signature.ReturnType;
            if(result!=CliType.Void)types.Add(result);
            string storage=EmitMarshalStorage(o,name,types),ret=result==CliType.Void ? "  ret void" : $"  ret {result.Llvm} {result.Zero}";
            o.AppendLine($"define internal {result.Llvm} @{name}(ptr %ctx{string.Concat(m.Arguments.Select((t,i)=>", "+t.Llvm+" %a"+i))}) noinline {{\nentry:");
            MarshalScopeAlloc(o,storage);
            for(int i=0;i<types.Count;i++)o.AppendLine($"  %m{i} = getelementptr %{storage},ptr %storage,i32 0,i32 {i}\n  %n{i} = alloca {WireType(types[i])},align 8\n  store {WireType(types[i])} zeroinitializer,ptr %n{i}");
            for(int i=0;i<m.Arguments.Length;i++) {
                var t=m.Arguments[i];
                if(t.IsByRef) {
                    o.AppendLine($"  %address{i} = extractvalue {{ptr,ptr}} %a{i},0");
                    if(!OutArgument(metadata,m,i)){
                        o.AppendLine($"  %input{i} = load {types[i].Llvm},ptr %address{i},align 1");int serial=0;
                        string normalized=NormalizeStorageValue(types[i],"%input"+i,()=>"%normalize_"+i+"_"+serial++,line=>o.AppendLine("  "+line));
                        o.AppendLine($"  store {types[i].Llvm} {normalized},ptr %m{i}");
                    }
                } else o.AppendLine($"  store {t.Llvm} %a{i},ptr %m{i}");
            }
            int id=0;
            MarshalCheck(o,$"call i32 @ha_marshal_scope_enter(ptr %ctx,ptr %scope,ptr %storage,ptr @{storage}_info)",id++,ret,false);
            o.AppendLine("  %frame = alloca %ha_marshal_frame,align 8\n  %scratch = alloca [2048 x i8],align 8");
            MarshalCheck(o,"call i32 @ha_marshal_frame_init(ptr %frame,ptr %ctx,ptr %scratch,i32 2048)",id++,ret);
            for(int i=0;i<m.Arguments.Length;i++)if(m.Arguments[i].IsByRef)
                for(int j=i+1;j<m.Arguments.Length;j++)if(m.Arguments[j].IsByRef)
                    MarshalCheck(o,$"call i32 @ha_marshal_ref_disjoint(ptr @{MarshalTypeInfo(types[i])},ptr %address{i},ptr @{MarshalTypeInfo(types[j])},ptr %address{j})",id++,ret);
            for(int i=0;i<m.Arguments.Length;i++)if(!m.Arguments[i].IsByRef || !OutArgument(metadata,m,i))
                MarshalCheck(o,$"call i32 @ha_marshal_pack(ptr %ctx,ptr %frame,ptr @{MarshalTypeInfo(types[i])},ptr %m{i},ptr %n{i})",id++,ret);
            var args=new List<string>{"ptr %frame"};
            for(int i=0;i<m.Arguments.Length;i++) {
                if(m.Arguments[i].IsByRef || ComplexMarshal(types[i]))args.Add("ptr %n"+i);
                else {o.AppendLine($"  %native{i} = load {WireType(types[i])},ptr %n{i}");args.Add(WireType(types[i])+" %native"+i);}
            }
            if(result!=CliType.Void)args.Add("ptr %n"+m.Arguments.Length);
            MarshalCheck(o,$"call i32 @{m.Symbol}({string.Join(",",args)})",id++,ret,true,true);
            for(int i=0;i<types.Count;i++)if(i==m.Arguments.Length || m.Arguments[i].IsByRef)
                MarshalCheck(o,$"call i32 @ha_marshal_unpack(ptr %ctx,ptr %frame,ptr @{MarshalTypeInfo(types[i])},ptr %n{i},ptr %m{i})",id++,ret);
            for(int i=0;i<m.Arguments.Length;i++)if(m.Arguments[i].IsByRef)o.AppendLine($"  %copy{i} = load {types[i].Llvm},ptr %m{i}\n  store {types[i].Llvm} %copy{i},ptr %address{i},align 1");
            o.AppendLine("  call void @ha_marshal_scope_leave(ptr %ctx,ptr %scope)");
            if(result==CliType.Void)o.AppendLine("  ret void\n}");
            else o.AppendLine($"  %result = load {result.Llvm},ptr %m{m.Arguments.Length}\n  ret {result.Llvm} %result\n}}");
        }
    }
    public string? InteropHeader()=>Invariant(InteropHeaderInvariant);
    private string? InteropHeaderInvariant()
    {
        if(!methods.Values.Any(m=>m.Marshalled) && marshalCallbacks.Count==0 && marshalExports.Count==0)return null;
        var o=new StringBuilder("/* Generated from the same assembly/ABI as the LLVM module. Do not edit. */\n#pragma once\n#include <stddef.h>\n#include \"nilframework_marshalling.h\"\n#ifdef __cplusplus\nextern \"C\" {\n#endif\n");
        if(marshalStructs.Keys.Select(WireCName).Distinct().Count()!=marshalStructs.Count)throw new CompilationException("C wire type names collide");
        foreach(var t in marshalStructs.Keys.OrderBy(MarshalDepth)) {
            var layout=Layout(t);string c=WireCName(t);
            o.AppendLine($"typedef struct {c} {{");foreach(var f in layout.Fields)o.AppendLine($"    {WireCType(f.Type)} {WireField(f.Name)};");o.AppendLine($"}} {c};\nextern const HaMarshalType {MarshalTypeInfo(t)};");
            var tests=new[]{"sizeof("+c+")=="+MarshalTypeInfo(t)+".native_bytes"}.Concat(layout.Fields.Select((f,i)=>$"offsetof({c},{WireField(f.Name)})=={MarshalTypeInfo(t)}.fields[{i}].native_offset"));
            o.AppendLine($"static inline int {c}_layout_valid(void) {{ return {string.Join(" && ",tests)}; }}");
        }
        foreach(var m in methods.Values.Where(m=>m.Marshalled)) {
            var args=new List<string>{"HaMarshalFrame *frame"};args.AddRange(m.Arguments.Select((t,i)=>t.IsByRef ? WireCType(t.Element!)+" *p"+i : ComplexMarshal(t) ? "const "+WireCType(t)+" *p"+i : WireCType(t)+" p"+i));
            if(m.Signature.ReturnType!=CliType.Void)args.Add(WireCType(m.Signature.ReturnType)+" *result");
            o.AppendLine($"int32_t {m.Symbol}({string.Join(", ",args)});");
        }
        foreach(var (identity,entry) in marshalExports) {
            var m=methods[identity];var args=new List<string>{"HaMarshalFrame *frame"};
            args.AddRange(m.Arguments.Select((t,i)=>ComplexMarshal(t) ? "const "+WireCType(t)+" *p"+i : WireCType(t)+" p"+i));
            if(m.Signature.ReturnType!=CliType.Void)args.Add(WireCType(m.Signature.ReturnType)+" *result");
            o.AppendLine($"int32_t {entry}({string.Join(", ",args)});");
        }
        foreach(var (t,name) in marshalCallbacks)o.AppendLine($"extern const HaMarshalSignature {name}_signature;\n#define HA_CALLBACK_SIGNATURE_{(t.Definition.IsNil ? "System_Action" : Identifier(QualifiedInteropName(t.Definition)))} {name}_signature");
        o.AppendLine("#ifdef __cplusplus\n}\n#endif");return o.ToString();
    }
}
