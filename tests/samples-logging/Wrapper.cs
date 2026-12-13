using System;using NilFramework.Diagnostics;using NilFramework.Reflection;using Microsoft.Extensions.Logging;using nanoFramework.Logging;using nanoFramework.Logging.Debug;using System.Reflection;
public static class LoggingChecks {
 sealed class CustomError:Exception {public CustomError(string message):base(message){}}
 sealed class OverriddenError:Exception {public override string ToString()=>"override";}
 sealed class BaseError:Exception {public BaseError():base("details"){}public override string ToString()=>base.ToString()+"|base";}
 sealed class State {public int Calls;public string Format(object[] args){Calls++;return (string)args[0]+"|"+(string)args[3]+"|"+((EventId)args[2]).Id.ToString();}}
 static string Read(){var chars=new char[DebugLog.Capacity];int n=DebugLog.Read(chars,0,chars.Length);return new string(chars,0,n);}
 public static int Run(){
  Exception plain=new Exception("plain");
  if(plain.ToString()!="System.Exception: plain" || ((object)plain).ToString()!="System.Exception: plain")return 11;
  if(new Exception("").ToString()!="System.Exception" || ((object)new InvalidOperationException("bad")).ToString()!="System.InvalidOperationException: bad")return 12;
  if(((object)new CustomError("custom")).ToString()!="LoggingChecks+CustomError: custom" || ((object)new OverriddenError()).ToString()!="override")return 13;
  Exception asBase=new OverriddenError();Exception withBase=new BaseError();
  if(asBase.ToString()!="override" || withBase.ToString()!="LoggingChecks+BaseError: details|base")return 14;
  DebugLog.Clear();LoggerExtensions.MessageFormatter=null;LogDispatcher.LoggerFactory=null;
  Logging.Program.Main();
  string original=Read();if(original.IndexOf("Hello from nanoFramework!")<0 || DebugLog.DroppedCharacters==0)return 1;
  DebugLog.Clear();var state=new State();var types=new Type[]{typeof(string),typeof(LogLevel),typeof(EventId),typeof(string),typeof(Exception)};
  var method=MethodBinding.BindStatic("Format",types,state.Format);types[0]=typeof(int);
  LoggerExtensions.MessageFormatter=method;
  try{
   var logger=new DebugLogger("unit");logger.MinLogLevel=LogLevel.Warning;logger.LogInformation("hidden");if(state.Calls!=0 || DebugLog.PendingCharacters!=0)return 2;
   GC.Collect();logger.LogError(new EventId(42),"ok");if(state.Calls!=1 || Read()!="unit|ok|42\r\n")return 3;
   if(method.Name!="Format" || !method.IsStatic)return 4;
   try{method.Invoke(null,new object[0]);return 5;}catch(TargetParameterCountException){}
   try{method.Invoke(null,new object[]{17,LogLevel.Error,new EventId(0),"text",null});return 6;}catch(ArgumentException){}
   if(state.Calls!=1)return 7;
   var fail=MethodBinding.BindStatic("Fail",Array.Empty<Type>(), args=>throw new InvalidOperationException("inner"));
   try{fail.Invoke(null,null);return 8;}catch(TargetInvocationException error){if(!(error is ApplicationException) || !(error.InnerException is InvalidOperationException) || error.InnerException.Message!="inner")return 9;}
   try{MethodBinding.BindStatic(null,Array.Empty<Type>(),args=>null);return 10;}catch(ArgumentNullException){}
   return 255;
  }finally{LoggerExtensions.MessageFormatter=null;LogDispatcher.LoggerFactory=null;DebugLog.Clear();}
 }
}
