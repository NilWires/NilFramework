using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler {
 private bool weakReferencesEnabled;
 private RuntimeIntrinsic? WeakReferenceIntrinsic(Instruction instruction){
  var token=MetadataTokens.EntityHandle(instruction.Operand);
  if(token.Kind!=HandleKind.MethodDefinition)return null;
  var method=metadata.GetMethodDefinition((MethodDefinitionHandle)token);
  if(TypeName(method.GetDeclaringType())!="NilFramework.CompilerServices.WeakMetadata")return null;
  var signature=method.DecodeSignature(signatures,null);var name=metadata.GetString(method.Name);
  bool bind=name=="Bind";if(!bind && name!="Read")return null;
  if(signature.Header.IsInstance || signature.GenericParameterCount!=0 || signature.ReturnType!=(bind?CliType.Void:CliType.Object) || !signature.ParameterTypes.SequenceEqual(bind?new[]{CliType.Object,CliType.Object}:new[]{CliType.Object}))throw new CompilationException("Invalid weak reference intrinsic contract");
  weakReferencesEnabled=true;
  return new(bind?"hex_weak_bind":"hex_weak_read",signature.ParameterTypes.ToArray(),signature.ReturnType,NullableResult:!bind);
 }
}
