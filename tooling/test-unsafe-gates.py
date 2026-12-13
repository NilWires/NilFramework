"""Reject raw pointers/stackalloc/calli without replacing prior successful IR."""
import argparse,json,subprocess
from pathlib import Path
from interop_models import REPO,run
p=argparse.ArgumentParser(description=__doc__);p.add_argument('--output',type=Path,required=True);p.add_argument('--dotnet',required=True);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);checks=[]
cases={
 'raw-address':('public static unsafe int Run(nint address)=>*(int*)address;','managed byref'),
 'stackalloc':('public static unsafe int Run(){byte* p=stackalloc byte[16];p[0]=1;return p[0];}',"Unsupported opcode 'localloc'"),
 'function-pointer':('public static unsafe int Run(delegate* unmanaged<int> callback)=>callback();','outside the active profile'),
 'sizeof-reference':('public static unsafe int Run()=>sizeof(object);','scalar unmanaged types only'),
 'sizeof-struct':('private struct Record{public byte A;public long B;}public static unsafe int Run()=>sizeof(Record);','scalar unmanaged types only'),
}
for name,(body,diagnostic) in cases.items():
 folder=out/name;folder.mkdir(exist_ok=True)
 (folder/'Case.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><AllowUnsafeBlocks>true</AllowUnsafeBlocks></PropertyGroup></Project>')
 (folder/'Entry.cs').write_text('public static class Entry{'+body+'}')
 run([a.dotnet,'build',folder/'Case.csproj','-c','Release','--nologo'],folder/'build.log')
 target=folder/'previous.ll';sentinel=b'; prior successful output\n';target.write_bytes(sentinel)
 command=[a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',folder/'bin/Release/net10.0/Case.dll','Entry.Run',target,'--objects=arm32']
 result=subprocess.run(list(map(str,command)),capture_output=True,text=True,encoding='utf-8');(folder/'rejection.log').write_text(result.stdout+result.stderr)
 assert result.returncode==1 and diagnostic in result.stderr and target.read_bytes()==sentinel,(name,result.stderr)
 checks.append({'name':name,'result':'rejected','previousOutputPreserved':True})
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'checks':checks},indent=2)+'\n');print('PASS bounded unsafe rejection',len(checks))
