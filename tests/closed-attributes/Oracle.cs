using System;using System.Linq;using System.Reflection;using System.Text.Json;
using Reflection.CustomAttributes;
class Oracle {
 static object Row(MemberInfo m)=>new {Name=m.Name,attributes=m.GetCustomAttributesData().Select(a=>a.AttributeType.FullName).ToArray()};
 static void Main(){var t=typeof(MyClass1);Console.WriteLine(JsonSerializer.Serialize(new {members=new[]{Row(t)}.Concat(t.GetMethods(BindingFlags.Public|BindingFlags.Instance|BindingFlags.Static|BindingFlags.DeclaredOnly).Select(Row)).Concat(t.GetFields(BindingFlags.Public|BindingFlags.Instance|BindingFlags.Static|BindingFlags.DeclaredOnly).Select(Row)),methodNames=t.GetMethods().Select(m=>m.Name).OrderBy(x=>x,StringComparer.Ordinal).ToArray()}));}
}
