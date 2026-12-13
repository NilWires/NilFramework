using System;
namespace NilFramework.CompilerServices;
// nanoFramework Exception.ToString: type name plus a nonempty Message.
// Inner exceptions/stack traces are queried separately in the compact profile.
internal static class ExceptionFormatting {
 internal static string Format(Exception error){
  string name=error.GetType().FullName;
  string message=error.Message;
  return message!=null && message.Length!=0?string.Concat(name,string.Concat(": ",message)):name;
 }
}
