using System;using Reflection.CustomAttributes;
[AttributeUsage(AttributeTargets.Method)]sealed class ClosedOriginalEntryAttribute:Attribute {}
public sealed class CountingAttribute:Attribute {public static int Calls;public CountingAttribute(int value){Calls++;}}
[Counting(37)]public class MetadataOnly {[Counting(73)]public int Value;}
public static class AttributeWrapper {
 [ClosedOriginalEntry]static void OriginalMain()=>throw new NotSupportedException("Original entry bridge was not generated.");
 public static int Run(){
  try{OriginalMain();}catch(NotSupportedException e){if(e.Message!="Infinite thread suspension is outside this profile.")throw;}
  var t=typeof(MyClass1);var attrs=t.GetCustomAttributes(true);
  if(attrs.Length!=2 || !(attrs[0] is Attribute2Attribute) || !(attrs[1] is Attribute4Attribute))return 1;
  var methods=t.GetMethods();bool found=false;
  foreach(var method in methods)if(method.Name=="MyMethodWithData"){
   var a=method.GetCustomAttributes(true);if(a.Length!=2)return 2;var row=(DataRowAttribute)a[0];var complex=(ComplexAttribute)a[1];
   if(row.Arguments.Length!=5 || (int)row.Arguments[0]!=-1 || (byte)row.Arguments[1]!=2 || (long)row.Arguments[2]!=345678L || (string)row.Arguments[3]!="A string" || !(bool)row.Arguments[4])return 3;
   if(complex.Max!=0xBEEF || complex.S!="Another string" || complex.B)return 4;found=true;
  }
  if(!found)return 5;
  var field=t.GetField("MyPackedField");var data=field.GetCustomAttributes(false);
  if(data.Length!=2 || ((MaxAttribute)data[0]).Max!=0xDEADBEEF || ((AuthorAttribute)data[1]).Author!="William Shakespeare")return 6;
  if(ReferenceEquals(data[0],field.GetCustomAttributes(false)[0]) || t.GetField("missing")!=null)return 7;
  try{typeof(AttributeWrapper).GetMethods();return 8;}catch(NotSupportedException){}
  var recorded=field.GetCustomAttributesData();
  if(recorded.Count!=2 || recorded[0].AttributeType!=typeof(MaxAttribute) || recorded[0].ConstructorArguments.Count!=1 || recorded[0].ConstructorArguments[0].ArgumentType!=typeof(uint) || (uint)recorded[0].ConstructorArguments[0].Value!=0xDEADBEEF)return 9;
  if(t.GetFields().Length!=1 || methods.Length!=8)return 10;
  try{t.GetField(null);return 11;}catch(ArgumentNullException){}
  try{((Type)null).GetMethods();return 12;}catch(NullReferenceException){}
  CountingAttribute.Calls=0;
  var description=typeof(MetadataOnly).GetField("Value").GetCustomAttributesData();
  if(CountingAttribute.Calls!=0 || description.Count!=1 || description[0].AttributeType!=typeof(CountingAttribute) || (int)description[0].ConstructorArguments[0].Value!=73)return 14;
  var counting=typeof(MetadataOnly).GetCustomAttributes(false);
  if(counting.Length!=1 || CountingAttribute.Calls!=1)return 13;
  return 255;
 }
}
