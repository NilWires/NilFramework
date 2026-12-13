using System;
using System.Threading;
using NilFramework.Json;
using JsonConfigurationStore;

public static class JsonConfigurationChecks
{
 static bool ready;
 public static int Run(){
  if(!ready){JsonContracts.Register(typeof(Configuration),()=>new Configuration(),new JsonMember[]{
   new JsonMember("SerialNumber",typeof(string),false,o=>((Configuration)o).SerialNumber,(o,v)=>((Configuration)o).SerialNumber=(string)v),
   new JsonMember("ModelNumber",typeof(string),false,o=>((Configuration)o).ModelNumber,(o,v)=>((Configuration)o).ModelNumber=(string)v),
   new JsonMember("Setting1",typeof(string),false,o=>((Configuration)o).Setting1,(o,v)=>((Configuration)o).Setting1=(string)v),
   new JsonMember("Setting2",typeof(string),false,o=>((Configuration)o).Setting2,(o,v)=>((Configuration)o).Setting2=(string)v),
   new JsonMember("Setting3",typeof(string),false,o=>((Configuration)o).Setting3,(o,v)=>((Configuration)o).Setting3=(string)v),
   new JsonMember("Setting4",typeof(string),false,o=>((Configuration)o).Setting4,(o,v)=>((Configuration)o).Setting4=(string)v)
  });ready=true;}
  bool parked=false;
  try{JsonConfigurationStore.Program.Main();}
  catch(NotSupportedException error){if(error.Message!="Infinite thread suspension is outside this profile.")throw;parked=true;}
  if(!parked)return 1;
  var store=new ConfigurationStore();var loaded=store.GetConfig();
  // The pinned StringConverter intentionally normalizes JSON null to empty.
  if(loaded.Setting1!="Setting 1 value" || loaded.Setting2!="Setting 2 value" || loaded.Setting3!="Setting 3 value" || loaded.Setting4!="")return 2;
  store.ClearConfig();return store.IsConfigFileExisting?3:255;
 }
}
