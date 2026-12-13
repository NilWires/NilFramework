using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler {
 private MethodModel IntegerFormatter(CliType type){
  var helper=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.IntegerFormat");if(helper.IsNil)throw new CompilationException("Integer text requires the framework formatting profile");
  var candidates=metadata.GetTypeDefinition(helper).GetMethods().Where(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)=="Format"+type.Kind).ToArray();if(candidates.Length!=1)throw new CompilationException("Invalid integer formatter contract");
  var definition=metadata.GetMethodDefinition(candidates[0]);var actual=definition.DecodeSignature(signatures,null);
  if((definition.Attributes&MethodAttributes.Static)==0||actual.GenericParameterCount!=0||actual.ReturnType!=CliType.String||!actual.ParameterTypes.SequenceEqual(new[]{type,CliType.String}))throw new CompilationException("Invalid integer formatter signature");
  return Discover(candidates[0]);
 }
 private RuntimeIntrinsic? IntegerFormatIntrinsic(Instruction instruction){
  var token=MetadataTokens.EntityHandle(instruction.Operand);if(token.Kind!=HandleKind.MemberReference)return null;
  var member=metadata.GetMemberReference((MemberReferenceHandle)token);if(member.Parent.Kind!=HandleKind.TypeReference||metadata.GetString(member.Name)!="ToString")return null;
  var owner=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);if(metadata.GetString(owner.Namespace)!="System")return null;
  string name=metadata.GetString(owner.Name);CliType? type=name switch {"Byte"=>CliType.Byte,"SByte"=>CliType.SByte,"Int16"=>CliType.Int16,"UInt16"=>CliType.UInt16,"Int32"=>CliType.Int32,"UInt32"=>CliType.UInt32,"Int64"=>CliType.Int64,"UInt64"=>CliType.UInt64,_=>null};if(type==null)return null;
  var requested=member.DecodeMethodSignature(signatures,null);if(!requested.Header.IsInstance||requested.GenericParameterCount!=0||requested.ReturnType!=CliType.String||!requested.ParameterTypes.SequenceEqual(new[]{CliType.String}))return null;
  // Reuse the byref scalar load + managed string helper lowering. No native ABI.
  return new(IntegerFormatter(type).Symbol,[new CliType(TypeKind.ByRef,Element:type,ReadOnly:true),CliType.String],CliType.String,Receiver:true,Special:"scalar_string");
 }
 private MethodModel? ResolveIntegerFormat(Instruction instruction,MethodModel caller){
  var token=MetadataTokens.EntityHandle(instruction.Operand);if(token.Kind!=HandleKind.MemberReference)return null;
  var member=metadata.GetMemberReference((MemberReferenceHandle)token);
  if(member.Parent.Kind!=HandleKind.TypeSpecification || metadata.GetString(member.Name)!="FormatValue")return null;
  var owner=ResolveOwner(member.Parent,caller.Generic);
  if(owner.Definition.IsNil || TypeName(owner.Definition)!="NilFramework.CompilerServices.EnumFormatting`1" || owner.GenericArguments is not {Length:1} args || args[0].IsEnum)return null;
  var type=args[0];if(type.Kind is not (TypeKind.Byte or TypeKind.SByte or TypeKind.Int16 or TypeKind.UInt16 or TypeKind.Int32 or TypeKind.UInt32 or TypeKind.Int64 or TypeKind.UInt64))return null;
  var signature=member.DecodeMethodSignature(signatures,new GenericContext(args,[]));
  if(signature.Header.IsInstance || signature.GenericParameterCount!=0 || signature.ReturnType!=CliType.String || !signature.ParameterTypes.SequenceEqual(new[]{type,CliType.String}))throw new CompilationException("Invalid generic integer formatter contract");
  return IntegerFormatter(type);
 }
}
