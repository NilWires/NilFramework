"""Reject spoofed floating point profile methods without overwriting prior output."""
import subprocess
from interop_models import run

def check_contracts(a,out,compiler):
 folder=out/'contracts';folder.mkdir(parents=True,exist_ok=True)
 (folder/'Contract.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>')
 prefix='public static class Entry{public static int Run()=>1.25.ToString().Length;} namespace NilFramework.CompilerServices {internal static class FloatingFormat {'
 checks=[]
 cases={'formatter':'public static int FormatDouble(double value,string format)=>0;',
        'missing':'public static string WrongName(double value,string format)=>"wrong";',
        'overloads':'public static string FormatDouble(double value,string format)=>"wrong";public static string FormatDouble(double value)=>"wrong";',
        'bits':'public static string FormatDouble(double value,string format){DoubleBits(value);return "wrong";}private static uint DoubleBits(double value)=>0;'}
 for name,body in cases.items():
  (folder/'Contract.cs').write_text(prefix+body+'}}')
  run([a.dotnet,'build',folder/'Contract.csproj','-c','Release','--nologo'],folder/(name+'-build.log'))
  target=folder/(name+'.ll');sentinel=b'; previous successful module\n';target.write_bytes(sentinel)
  result=subprocess.run(list(map(str,[a.dotnet,compiler,folder/'bin/Release/net10.0/Contract.dll','Entry.Run',target,'--objects=arm32'])),capture_output=True,text=True,encoding='utf-8')
  (folder/(name+'.log')).write_text(result.stdout+result.stderr)
  assert result.returncode==1 and 'floating point' in result.stderr and 'contract' in result.stderr and target.read_bytes()==sentinel,(name,result.stderr)
  checks.append({'contract':name,'result':'rejected','previousModulePreserved':True})
 return checks
