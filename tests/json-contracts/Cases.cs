using System;
using System.IO;
using System.Text;
using NilFramework.Json;
using nanoFramework.Json;

public sealed class SensorDocument
{
 public string Name{get;set;}
 public int Count{get;set;}
 public double[] Readings{get;set;}
 public bool Active;
}
public sealed class UnregisteredDocument{public int Value{get;set;}}
public static class JsonChecks
{
 static bool registered;
 static void Register(){if(registered)return;
  JsonContracts.Register(typeof(SensorDocument),()=>new SensorDocument(),new JsonMember[]{
   new JsonMember("Name",typeof(string),false,o=>((SensorDocument)o).Name,(o,v)=>((SensorDocument)o).Name=(string)v),
   new JsonMember("Count",typeof(int),false,o=>((SensorDocument)o).Count,(o,v)=>((SensorDocument)o).Count=(int)v),
   new JsonMember("Active",typeof(bool),true,o=>((SensorDocument)o).Active,(o,v)=>((SensorDocument)o).Active=(bool)v),
   new JsonMember("Readings",typeof(double[]),false,o=>((SensorDocument)o).Readings,(o,v)=>((SensorDocument)o).Readings=(double[])v)
  });
  JsonContracts.RegisterArray(typeof(double),n=>new double[n]);
  JsonContracts.RegisterArray(typeof(SensorDocument),n=>new SensorDocument[n]);
  JsonContracts.RegisterArray(typeof(int),n=>new string[n]);
  registered=true;
 }
 public static int Run(){Register();
  var result=(SensorDocument)JsonConvert.DeserializeObject("{\"Name\":\"α\",\"Count\":3,\"Active\":true}",typeof(SensorDocument));
  if(result.Name!="α" || result.Count!=3 || !result.Active)return 1;
  string serialized=JsonConvert.SerializeObject(result);
  if(!serialized.Contains("\"Name\":\"α\"") || !serialized.Contains("\"Count\":3") || serialized.Contains("Active"))return 2;
  var options=new JsonSerializerOptions{PropertyNameCaseInsensitive=true,ThrowExceptionWhenPropertyNotFound=true};
  var insensitive=(SensorDocument)JsonConvert.DeserializeObject("{\"name\":\"beta\",\"COUNT\":-7,\"active\":false}",typeof(SensorDocument),options);
  if(insensitive.Name!="beta" || insensitive.Count!=-7 || insensitive.Active)return 3;
  using(var stream=new MemoryStream(Encoding.UTF8.GetBytes("{\"Name\":\"中😀\",\"Count\":9}")))using(var reader=new StreamReader(stream)){
   var streamed=(SensorDocument)JsonConvert.DeserializeObject(reader,typeof(SensorDocument));if(streamed.Name!="中😀" || streamed.Count!=9)return 4;
  }
  try{JsonConvert.DeserializeObject("{\"unknown\":3}",typeof(SensorDocument),options);return 5;}catch(DeserializationException){}
  try{JsonConvert.DeserializeObject("{\"Name\":",typeof(SensorDocument));return 6;}catch(DeserializationException){}
  try{JsonConvert.SerializeObject(new UnregisteredDocument());return 7;}catch(NotSupportedException){}
  try{JsonContracts.Register(typeof(SensorDocument),()=>new SensorDocument(),new JsonMember[0]);return 8;}catch(InvalidOperationException){}
  var arrays=(SensorDocument)JsonConvert.DeserializeObject("{\"Name\":\"arrays\",\"Readings\":[1.25,-5.5]}",typeof(SensorDocument));
  if(arrays.Readings.Length!=2 || arrays.Readings[0]!=1.25 || arrays.Readings[1]!=-5.5)return 9;
  var documents=(SensorDocument[])JsonConvert.DeserializeObject("[{\"Name\":\"x\",\"Count\":1}]",typeof(SensorDocument[]));
  if(documents.Length!=1 || documents[0].Name!="x" || documents[0].Count!=1)return 10;
  try{JsonContracts.CreateArray(typeof(int),2);return 11;}catch(InvalidOperationException){}
  try{JsonContracts.CreateArray(typeof(bool),2);return 12;}catch(NotSupportedException){}
  try{JsonContracts.CreateArray(typeof(double),-1);return 13;}catch(ArgumentOutOfRangeException){}
  return 255;
 }
}
