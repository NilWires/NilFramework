using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
namespace NilFramework.Compiler;
public sealed partial class AotCompiler {
 private RuntimeIntrinsic? StringAlgorithmIntrinsic(Instruction instruction){
  var token=MetadataTokens.EntityHandle(instruction.Operand);if(token.Kind!=HandleKind.MemberReference)return null;
  var member=metadata.GetMemberReference((MemberReferenceHandle)token);if(!IsStringType(member.Parent))return null;
  string name=metadata.GetString(member.Name);
  if(name is "Compare" or "CompareOrdinal") {
   var sig=member.DecodeMethodSignature(signatures,null);
   if(sig.Header.IsInstance || sig.GenericParameterCount!=0 || sig.ReturnType!=CliType.Int32 || !sig.ParameterTypes.SequenceEqual(new[]{CliType.String,CliType.String}))return null;
   var owner=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.StringAlgorithms");
   if(owner.IsNil)throw new CompilationException("String comparison requires the framework ordinal string profile");
   var method=metadata.GetTypeDefinition(owner).GetMethods().Single(h=>metadata.GetString(metadata.GetMethodDefinition(h).Name)=="CompareOrdinal");
   return new(Discover(method).Symbol,[CliType.String,CliType.String],CliType.Int32,Special:"string_algorithm");
  }
  if(name=="Format"){
   var sig=member.DecodeMethodSignature(signatures,null);var p=sig.ParameterTypes.ToArray();
   if(sig.Header.IsInstance || sig.GenericParameterCount!=0 || sig.ReturnType!=CliType.String || p.Length<2 || p[0]!=CliType.String)return null;
   bool supported=p.Length==2 && p[1].Kind==TypeKind.Array && p[1].Element==CliType.Object || p.Length is >=2 and <=4 && p.Skip(1).All(t=>t==CliType.Object);
   if(!supported)return null;
   var type=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.CompositeFormatting");
   if(type.IsNil)throw new CompilationException("String.Format requires the framework composite layout profile");
   var methods=metadata.GetTypeDefinition(type).GetMethods().Where(h=>{var m=metadata.GetMethodDefinition(h);var actual=m.DecodeSignature(signatures,null);return metadata.GetString(m.Name)=="Format" && !actual.Header.IsInstance && actual.ReturnType==sig.ReturnType && actual.ParameterTypes.SequenceEqual(p);}).ToArray();
   if(methods.Length!=1)throw new CompilationException("Invalid composite layout helper contract");
   return new(Discover(methods[0]).Symbol,p,CliType.String,Special:"string_algorithm");
  }
  if(name is not ("StartsWith" or "EndsWith" or "Contains" or "IndexOf" or "LastIndexOf" or "IndexOfAny" or "Replace" or "CompareTo" or "Split" or "Trim" or "TrimStart" or "TrimEnd" or "ToLower" or "ToUpper" or "ToLowerInvariant" or "ToUpperInvariant"))return null;
  var requested=member.DecodeMethodSignature(signatures,null);if(!requested.Header.IsInstance || requested.GenericParameterCount!=0)return null;
  // Match the complete closed signature; unsupported overloads keep a diagnostic.
  var arguments=new[]{CliType.String}.Concat(requested.ParameterTypes).ToArray();
  var helper=metadata.TypeDefinitions.FirstOrDefault(h=>TypeName(h)=="NilFramework.CompilerServices.StringAlgorithms");
  if(helper.IsNil)throw new CompilationException("String algorithms require the framework string profile");
  var matches=metadata.GetTypeDefinition(helper).GetMethods().Where(h=>{
   var definition=metadata.GetMethodDefinition(h);if(metadata.GetString(definition.Name)!=name)return false;
   var actual=definition.DecodeSignature(signatures,null);
   return !actual.Header.IsInstance && actual.GenericParameterCount==0 && actual.ReturnType==requested.ReturnType && actual.ParameterTypes.SequenceEqual(arguments);
  }).ToArray();
  if(matches.Length==0)return null;if(matches.Length!=1)throw new CompilationException("Invalid string algorithm helper contract");
  return new(Discover(matches[0]).Symbol,arguments,requested.ReturnType,Receiver:true,Special:"string_algorithm");
 }
}
