using System;
using RuntimeType = NilFramework.CompilerServices.RuntimeType;
namespace System.Reflection {
 // A bound call descriptor, not a runtime method lookup or assembly loader.
 public abstract class MemberInfo {public abstract string Name {get;}}
 public abstract class MethodBase:MemberInfo {
  public bool IsStatic=>true;
  public abstract object Invoke(object target,object[] arguments);
 }
 public sealed class MethodInfo:MethodBase {
  public static bool operator ==(MethodInfo left,MethodInfo right)=>ReferenceEquals(left,right);
  public static bool operator !=(MethodInfo left,MethodInfo right)=>!ReferenceEquals(left,right);
  public override bool Equals(object value)=>ReferenceEquals(this,value);
  public override int GetHashCode()=>base.GetHashCode();
  readonly Func<object[],object> invoke;readonly RuntimeType[] parameters;
  public override string Name {get;}
  internal MethodInfo(string name,RuntimeType[] types,Func<object[],object> callback){
   if(name==null)throw new ArgumentNullException(nameof(name));
   if(types==null)throw new ArgumentNullException(nameof(types));
   if(callback==null)throw new ArgumentNullException(nameof(callback));
   if(name.Length==0 || types.Length>32)throw new ArgumentException("Invalid bounded call descriptor.");
   parameters=new RuntimeType[types.Length];
   for(int i=0;i<types.Length;i++){if(types[i]==null)throw new ArgumentException("A parameter type is null.");parameters[i]=types[i];}
   Name=name;invoke=callback;
  }
  public override object Invoke(object target,object[] arguments){
   // Static invocations ignore the target. Exact types only: no default binder,
   // optional arguments, numeric widening or byref copy-back is provided.
   if(arguments==null){if(parameters.Length!=0)throw new TargetParameterCountException();arguments=Array.Empty<object>();}
   if(arguments.Length!=parameters.Length)throw new TargetParameterCountException();
   for(int i=0;i<parameters.Length;i++){
    object value=arguments[i];var type=parameters[i];
    if(value==null?type.IsValueType:!type.IsInstanceOfType(value))throw new ArgumentException("A bound argument has an incompatible type.");
   }
   try{return invoke(arguments);}catch(Exception error){throw new TargetInvocationException(error);}
  }
 }
 public class TargetInvocationException:ApplicationException {public TargetInvocationException(Exception inner):base("Exception has been thrown by the target of an invocation.",inner){}}
 public class TargetParameterCountException:ApplicationException {public TargetParameterCountException():base("Parameter count mismatch."){}}
}
namespace NilFramework.Reflection {
 public static class MethodBinding {
  // The typed adapter is generated or written at build time. Its delegate field
  // retains captured managed state through ordinary GC maps.
  public static System.Reflection.MethodInfo BindStatic(string name,RuntimeType[] parameterTypes,Func<object[],object> adapter)=>new System.Reflection.MethodInfo(name,parameterTypes,adapter);
 }
}
