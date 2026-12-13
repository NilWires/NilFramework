using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler {
 private RuntimeIntrinsic? ArrayListKnownTypeIntrinsic(Instruction instruction){
  if(activeMethod==null || instruction.Op!=OpCodes.Call && instruction.Op!=OpCodes.Callvirt)return null;
  var token=MetadataTokens.EntityHandle(instruction.Operand);TypeDefinitionHandle owner=default;string name;
  if(token.Kind==HandleKind.MethodDefinition){var method=metadata.GetMethodDefinition((MethodDefinitionHandle)token);owner=method.GetDeclaringType();name=metadata.GetString(method.Name);}
  else if(token.Kind==HandleKind.MemberReference){var member=metadata.GetMemberReference((MemberReferenceHandle)token);name=metadata.GetString(member.Name);if(member.Parent.Kind!=HandleKind.TypeReference)return null;var type=metadata.GetTypeReference((TypeReferenceHandle)member.Parent);if(metadata.GetString(type.Namespace)!="System.Collections" || metadata.GetString(type.Name)!="ArrayList")return null;owner=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="System.Collections.ArrayList");}
  else return null;
  if(owner.IsNil || TypeName(owner)!="System.Collections.ArrayList" || name!="ToArray")return null;
  var requested=token.Kind==HandleKind.MethodDefinition?metadata.GetMethodDefinition((MethodDefinitionHandle)token).DecodeSignature(signatures,null):metadata.GetMemberReference((MemberReferenceHandle)token).DecodeMethodSignature(signatures,null);
  if(!requested.Header.IsInstance || requested.GenericParameterCount!=0 || requested.ReturnType!=CliType.ArrayBase || requested.ParameterTypes.Length!=1 || requested.ParameterTypes[0].Definition.IsNil || ProfileTypeName(requested.ParameterTypes[0].Definition)!="System.Type")return null;
  var handleCall=activeMethod.Instructions.LastOrDefault(i=>i.Next==instruction.Offset);if(handleCall==null || handleCall.Op!=OpCodes.Call)return null;
  if(activeMethod.Instructions.Any(i=>i.BranchTargets.Contains(instruction.Offset) || i.BranchTargets.Contains(handleCall.Offset)))return null;
  var handleToken=MetadataTokens.EntityHandle(handleCall.Operand);string handleName,handleOwner;
  if(handleToken.Kind==HandleKind.MemberReference){var method=metadata.GetMemberReference((MemberReferenceHandle)handleToken);handleName=metadata.GetString(method.Name);if(method.Parent.Kind!=HandleKind.TypeReference)return null;var type=metadata.GetTypeReference((TypeReferenceHandle)method.Parent);handleOwner=metadata.GetString(type.Namespace)+"."+metadata.GetString(type.Name);}
  else if(handleToken.Kind==HandleKind.MethodDefinition){var method=metadata.GetMethodDefinition((MethodDefinitionHandle)handleToken);handleName=metadata.GetString(method.Name);handleOwner=ProfileTypeName(method.GetDeclaringType());}
  else return null;
  if(handleName!="GetTypeFromHandle" || handleOwner!="System.Type")return null;
  var literal=activeMethod.Instructions.LastOrDefault(i=>i.Next==handleCall.Offset);if(literal==null || literal.Op!=OpCodes.Ldtoken)return null;
  // Conservatively preserve every virtual override, including subclasses that
  // discovery has not reached yet. Direct base calls do not dispatch virtually.
  if(instruction.Op==OpCodes.Callvirt && metadata.TypeDefinitions.Where(h=>h!=owner).SelectMany(h=>metadata.GetTypeDefinition(h).GetMethods()).Any(h=>{var m=metadata.GetMethodDefinition(h);return metadata.GetString(m.Name)=="ToArray" && (m.Attributes&MethodAttributes.Virtual)!=0 && m.GetParameters().Any(p=>metadata.GetParameter(p).SequenceNumber==1); }))return null;
  var helper=metadata.GetTypeDefinition(owner).GetMethods().SingleOrDefault(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)=="ToArrayKnown");if(helper.IsNil)return null;
  var elementToken=MetadataTokens.EntityHandle(literal.Operand);
  if(elementToken.Kind==HandleKind.TypeReference){var type=metadata.GetTypeReference((TypeReferenceHandle)elementToken);if(metadata.GetString(type.Namespace)=="System" && metadata.GetString(type.Name)=="Void")return null;}
  var element=TokenType(literal);
  var implementation=Discover(helper,context:new GenericContext([], [element]));
  if(implementation.IsStatic || implementation.Signature.ReturnType!=CliType.ArrayBase || !implementation.Arguments.SequenceEqual(new[]{DefinedType(owner),requested.ParameterTypes[0]}))throw new CompilationException("Invalid known-type ArrayList helper contract");
  return new(implementation.Symbol,implementation.Arguments,CliType.ArrayBase,Receiver:true);
 }
}
