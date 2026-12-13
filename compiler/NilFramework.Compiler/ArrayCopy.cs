using System.Reflection.Metadata;
using System.Reflection.Emit;
using System.Text;
namespace NilFramework.Compiler;

public sealed partial class AotCompiler
{
    private bool managedArrayCopy;
    private string ArrayCopyRuntime() {
        if(metadata.TypeDefinitions.Any(h=>TypeName(h)=="NilFramework.CompilerServices.ArrayCopy`2")) { managedArrayCopy=true; return "ha_managed_array_copy"; }
        return "ha_array_copy";
    }
    private readonly Dictionary<(CliType Source,CliType Target),MethodModel?> arrayCopies=[];
    private readonly HashSet<(CliType Source,CliType Target)> arrayCopySites=[];
    internal void RememberArrayCopySite(CliType source,CliType target) => arrayCopySites.Add((source,target));
    private static bool UnsignedArrayNumber(CliType t) => t.Kind is TypeKind.Byte or TypeKind.UInt16 or TypeKind.Char or TypeKind.UInt32 or TypeKind.UInt64;
    private static bool ArrayNumber(CliType t) => t.IsFloat || t.IsInteger && !t.IsNativeInteger && t.Kind!=TypeKind.Boolean;
    private bool CopyInterfaceType(CliType type) => type==CliType.Disposable || !type.Definition.IsNil && IsInterface(type.Definition);
    private bool CanCopyArrayElement(CliType source,CliType target)
    {
        if(source==target) return true;
        if(source.IsNativeInteger && target.IsNativeInteger)return source.Bits==target.Bits;
        if(ArrayNumber(source) && ArrayNumber(target)) {
            if(source.IsFloat) return source.Kind==TypeKind.Single && target.Kind==TypeKind.Double;
            if(target.IsFloat) return true;
            int from=ElementBytes(source),to=ElementBytes(target);
            if(from==to) return !(source.Kind==TypeKind.Char && target.Kind==TypeKind.Int16 || target.Kind==TypeKind.Char && source.Kind==TypeKind.Int16);
            return to>from && (UnsignedArrayNumber(source) || !UnsignedArrayNumber(target));
        }
        if(source.IsReference && target.IsReference)
            return Accepts(source,target) || Accepts(target,source) || CopyInterfaceType(source) || CopyInterfaceType(target);
        if(!source.IsReference && target.IsReference) return Accepts(target,new(TypeKind.Boxed,Element:NullableElement(source) ?? source));
        if(source.IsReference && !target.IsReference) return source==CliType.Object || Accepts(source,new(TypeKind.Boxed,Element:NullableElement(target) ?? target));
        return false;
    }
    private void DiscoverArrayCopies()
    {
        if(!managedArrayCopy) return;
        var owner=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.ArrayCopy`2");
        if(owner.IsNil) throw new CompilationException("General Array.Copy requires the NilFramework collections profile");
        var handle=metadata.GetTypeDefinition(owner).GetMethods().Single(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)=="Copy");
        bool changed;
        do {
            int count=arrayCopies.Count;
            foreach(var source in arrays.Keys.ToArray()) foreach(var target in arrays.Keys.ToArray()) {
                var key=(source,target);
                if(arrayCopies.ContainsKey(key) || !arrayCopySites.Any(site=>Accepts(site.Source,source) && Accepts(site.Target,target)) || !CanCopyArrayElement(source.Element!,target.Element!)) continue;
                // Preserve the existing ABI-5 memmove path for compatible
                // byte representations instead of emitting managed byte loops.
                if(source.Element!.IsInteger && target.Element!.IsInteger && ElementBytes(source.Element)==1 && ElementBytes(target.Element)==1) {
                    arrayCopies.Add(key,null);continue;
                }
                var implementation=Discover(handle,context:new GenericContext([source.Element!,target.Element!],[]));
                if(!implementation.IsStatic || implementation.Native || implementation.Signature.ReturnType!=CliType.Void || !implementation.Arguments.SequenceEqual(new[]{source,CliType.Int32,target,CliType.Int32,CliType.Int32}))
                    throw new CompilationException("Array.Copy profile helper requires static void Copy(TSource[],int,TTarget[],int,int)");
                arrayCopies.Add(key,implementation);
            }
            DiscoverDispatch();changed=count!=arrayCopies.Count;
        } while(changed);
    }
    private RuntimeIntrinsic? ArrayConversionIntrinsic(Instruction instruction)
    {
        var token=System.Reflection.Metadata.Ecma335.MetadataTokens.EntityHandle(instruction.Operand);
        if(token.Kind!=HandleKind.MemberReference) return null;
        var member=metadata.GetMemberReference((MemberReferenceHandle)token);
        if(member.Parent.Kind!=HandleKind.TypeSpecification || metadata.GetString(member.Name) is not ("Convert" or "RejectNull")) return null;
        var owner=ResolveOwner(member.Parent,activeMethod?.Generic ?? GenericContext.Empty);
        if(owner.Definition.IsNil || TypeName(owner.Definition)!="NilFramework.CompilerServices.ArrayCopy`2" || owner.GenericArguments is not {Length:2} args) return null;
        var signature=member.DecodeMethodSignature(signatures,new GenericContext(args,[]));
        bool reject=metadata.GetString(member.Name)=="RejectNull";
        if(signature.Header.IsInstance || signature.GenericParameterCount!=0 || signature.ReturnType!=(reject?CliType.Boolean:args[1]) || !signature.ParameterTypes.SequenceEqual(reject?Array.Empty<CliType>():new[]{args[0]}))
            throw new CompilationException("Invalid Array.Copy conversion helper contract");
        if(metadata.GetString(member.Name)=="RejectNull") return new("",[],CliType.Boolean,Special:"enum_constant",ExceptionKind:!args[1].IsReference && NullableElement(args[1])==null?1:0);
        if(ArrayNumber(args[0]) && ArrayNumber(args[1]) && !CanCopyArrayElement(args[0],args[1])) throw new CompilationException("Unsupported primitive array conversion");
        if(args[0]==args[1] || args[0].IsNativeInteger && args[1].IsNativeInteger || ArrayNumber(args[0]) && ArrayNumber(args[1])) return new("",[args[0]],args[1],Special:"array_convert",NullableResult:args[1].IsReference);
        return null;
    }
    private void EmitArrayCopies(StringBuilder output)
    {
        if(!managedArrayCopy) return;
        output.AppendLine("""
define private void @ha_managed_array_copy(ptr %ctx, ptr %source, i32 %si, ptr %target, i32 %ti, i32 %count) {
entry:
  %snil = icmp eq ptr %source, null
  %tnil = icmp eq ptr %target, null
  %nil = or i1 %snil, %tnil
  br i1 %nil, label %null, label %length
null:
  call void @ha_exception_raise(ptr %ctx, i32 7)
  ret void
length:
  %negative = icmp slt i32 %count, 0
  %snegative = icmp slt i32 %si, 0
  %tnegative = icmp slt i32 %ti, 0
  %indices = or i1 %snegative, %tnegative
  %bad = or i1 %negative, %indices
  br i1 %bad, label %badlength, label %bounds
badlength:
  call void @ha_exception_raise(ptr %ctx, i32 8)
  ret void
bounds:
  %slength = call i32 @ha_sequence_length(ptr %ctx, ptr %source)
  %tlength = call i32 @ha_sequence_length(ptr %ctx, ptr %target)
  %supper = icmp ugt i32 %si, %slength
  %tupper = icmp ugt i32 %ti, %tlength
  %sremaining = sub i32 %slength, %si
  %tremaining = sub i32 %tlength, %ti
  %scount = icmp ugt i32 %count, %sremaining
  %tcount = icmp ugt i32 %count, %tremaining
  %range = or i1 %supper, %tupper
  %counts = or i1 %scount, %tcount
  %invalid = or i1 %range, %counts
  br i1 %invalid, label %badrange, label %dispatch
badrange:
  call void @ha_exception_raise(ptr %ctx, i32 6)
  ret void
dispatch:
""");
        int i=0;
        foreach(var (pair,method) in arrayCopies) {
            output.AppendLine($"  %source{i} = call i32 @ha_object_type_equals(ptr %source, ptr {TypeInfo(pair.Source)})\n  %target{i} = call i32 @ha_object_type_equals(ptr %target, ptr {TypeInfo(pair.Target)})\n  %both{i} = and i32 %source{i}, %target{i}\n  %match{i} = icmp ne i32 %both{i}, 0\n  br i1 %match{i}, label %copy{i}, label %next{i}\ncopy{i}:\n  call void @{(method==null?"ha_array_copy":method.Symbol)}(ptr %ctx, ptr %source, i32 %si, ptr %target, i32 %ti, i32 %count)\n  ret void\nnext{i}:");i++;
        }
        output.AppendLine("  call void @ha_array_mismatch(ptr %ctx)\n  ret void\n}");
    }
}
