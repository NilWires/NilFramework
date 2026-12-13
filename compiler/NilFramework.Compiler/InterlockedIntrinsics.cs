using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler {
 private RuntimeIntrinsic? InterlockedIntrinsic(Instruction instruction){
  var token=MetadataTokens.EntityHandle(instruction.Operand);MethodSignature<CliType> signature;string name;
  if(token.Kind==HandleKind.MethodDefinition){var method=metadata.GetMethodDefinition((MethodDefinitionHandle)token);if(TypeName(method.GetDeclaringType())!="System.Threading.Interlocked")return null;signature=method.DecodeSignature(signatures,null);name=metadata.GetString(method.Name);}
  else if(token.Kind==HandleKind.MemberReference){var member=metadata.GetMemberReference((MemberReferenceHandle)token);if(member.Parent.Kind!=HandleKind.TypeReference)return null;var owner=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);if(metadata.GetString(owner.Namespace)!="System.Threading" || metadata.GetString(owner.Name)!="Interlocked")return null;signature=member.DecodeMethodSignature(signatures,null);name=metadata.GetString(member.Name);}
  else return null;
  if(name is not ("Increment" or "Decrement" or "Exchange" or "CompareExchange"))return null;
  int count=name=="CompareExchange"?3:name=="Exchange"?2:1;var args=signature.ParameterTypes.ToArray();
  if(signature.Header.IsInstance || signature.GenericParameterCount!=0 || signature.ReturnType!=CliType.Int32 || args.Length!=count || !args[0].IsByRef || args[0].ReadOnly || args[0].Element!=CliType.Int32 || args.Skip(1).Any(t=>t!=CliType.Int32))throw new CompilationException("Interlocked requires the mutable Int32 reference profile");
  return new("",args,CliType.Int32,Special:"interlocked_"+name);
 }
}
