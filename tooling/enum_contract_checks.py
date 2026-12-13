"""Reject fake enum profile contracts before modifying a previous AOT module."""
import subprocess
from interop_models import REPO,run

def check_contracts(a,out,compiler):
 folder=out/'contracts';folder.mkdir(parents=True,exist_ok=True)
 (folder/'Contract.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>')
 prefix='using System; public enum Code:byte{A=1} public static class Entry{public static int Run()=>Enum.GetValues<Code>().Length;} namespace NilFramework.CompilerServices { internal static class EnumMetadata<T> where T:struct { public static T[] GetValues(){'
 checks=[]
 for name,call,method in [('bits','FromBits(0)','private static T FromBits(int bits)=>default;'),('count','Count(1)','private static int Count(int unused)=>0;'),('name','Name()','private static string Name()=>"wrong";')]:
  (folder/'Contract.cs').write_text(prefix+call+';return new T[0];}'+method+'}}')
  run([a.dotnet,'build',folder/'Contract.csproj','-c','Release','--nologo'],folder/(name+'-build.log'))
  target=folder/(name+'.ll');sentinel=b'; previous successful module\n';target.write_bytes(sentinel)
  result=subprocess.run(list(map(str,[a.dotnet,compiler,folder/'bin/Release/net10.0/Contract.dll','Entry.Run',target,'--objects=arm32'])),capture_output=True,text=True,encoding='utf-8')
  (folder/(name+'.log')).write_text(result.stdout+result.stderr)
  assert result.returncode==1 and 'enum metadata intrinsic signature' in result.stderr and target.read_bytes()==sentinel,(name,result.stderr)
  checks.append({'contract':name,'result':'rejected','previousModulePreserved':True})
 return checks
