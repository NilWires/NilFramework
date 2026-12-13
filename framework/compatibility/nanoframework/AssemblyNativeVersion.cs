using System;
namespace System.Reflection;

// Source metadata compatibility only. NilFramework links native functions explicitly;
// this attribute does not install a nanoCLR InternalCall implementation.
[AttributeUsage(AttributeTargets.Assembly | AttributeTargets.Class, Inherited=false)]
public sealed class AssemblyNativeVersionAttribute : Attribute {
 public string NativeVersion {get;}
 public AssemblyNativeVersionAttribute(string version){
  if(version==null)throw new ArgumentNullException(nameof(version));
  NativeVersion=version;
 }
}
