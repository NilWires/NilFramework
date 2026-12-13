using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler {
 private bool memberwiseClone;
 private RuntimeIntrinsic? MemberwiseCloneIntrinsic(Instruction instruction){
  var token=MetadataTokens.EntityHandle(instruction.Operand);if(token.Kind!=HandleKind.MemberReference)return null;
  var member=metadata.GetMemberReference((MemberReferenceHandle)token);
  if(member.Parent.Kind!=HandleKind.TypeReference || metadata.GetString(member.Name)!="MemberwiseClone")return null;
  var owner=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);
  if(metadata.GetString(owner.Namespace)!="System" || metadata.GetString(owner.Name)!="Object")return null;
  var signature=member.DecodeMethodSignature(signatures,null);
  if(!signature.Header.IsInstance || signature.GenericParameterCount!=0 || signature.ParameterTypes.Length!=0 || signature.ReturnType!=CliType.Object)throw new CompilationException("Invalid MemberwiseClone contract");
  memberwiseClone=true;return new("hex_object_clone",[CliType.Object],CliType.Object,Receiver:true);
 }
}
