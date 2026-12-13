"""Sequential semantics on CPU models and CLR oracle, emitted real atomic instructions."""
import argparse,json,os,hashlib
from pathlib import Path
from interop_models import REPO,run,model
import subprocess
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','compiler','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--core-source',type=Path);p.add_argument('--feed',type=Path);p.add_argument('--version',default='0.1.0-preview.30.samples107');p.add_argument('--external-interlocked',action='store_true');p.add_argument('--dotnet',required=True);p.add_argument('--riscv-gcc',type=Path);p.add_argument('--architectures',nargs='+',default=['host','arm'],choices=['host','arm','riscv'])
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);source=REPO/'tests/interlocked/Cases.cs'
extraction=None
if a.core_source:
 lock=json.loads((REPO/'tests/compatibility/core-interlocked.lock.json').read_text());original=a.core_source/lock['path'];raw=original.read_bytes();assert hashlib.sha256(raw).hexdigest()==lock['sha256'];text=raw.decode('utf-8-sig').replace('\r\n','\n');members=[]
 for item in lock['methods']:
  start=text.index('public void '+item['name']+'(');brace=text.index('{',start);depth=1;end=brace+1
  while depth:
   depth+=(text[end]=='{')-(text[end]=='}');end+=1
  member=text[start:end];assert hashlib.sha256(member.encode()).hexdigest()==item['normalizedMemberSha256'];members.append(member)
 source=out/'SelectedUpstream.cs';source.write_text('// Licensed to the .NET Foundation under the MIT license.\nusing System;using System.Threading;class SelectedUpstream {'+'\n'.join(members)+'}\nstatic class OutputHelper {public static void WriteLine(string message)=>throw new Exception(message);}public static class AtomicCases {public static int Run(){var test=new SelectedUpstream();'+''.join('test.'+item['name']+'();' for item in lock['methods'])+'return 255;}}')
 extraction={'source':str(original),'lock':lock,'scope':'two unchanged member bodies; other methods and thread-dependent tests excluded','loggingAdapter':'any failure WriteLine throws instead of logging and returning','originalModified':False}
project=out/'Atomics.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/><Compile Include="'+str(REPO/'tests/interlocked/IntrinsicFacade.cs')+'"/></ItemGroup></Project>')
if a.feed or a.external_interlocked:
 properties='<TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems>'
 items='<Compile Include="'+str(source)+'"/>'
 if a.feed:
  os.environ['RestorePackagesPath']=str(out/'packages');properties+='<NilFrameworkPlatform>RP2354</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>';items+='<PackageReference Include="NilFramework.Framework.RP2354" Version="'+a.version+'"/>'
 project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+properties+'</PropertyGroup><ItemGroup>'+items+'</ItemGroup></Project>')
(out/'Program.cs').write_text('System.Console.WriteLine("RESULT:"+AtomicCases.Run());')
(out/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><EnableDefaultCompileItems>false</EnableDefaultCompileItems><Nullable>enable</Nullable></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/><Compile Include="'+str(out/'Program.cs')+'"/></ItemGroup></Project>')
run([a.dotnet,'build',out/'Oracle.csproj','-c','Release','--nologo','-p:ArtifactsPath='+str(out/'oracle')],out/'oracle-build.log');assert 'RESULT:255' in run([a.dotnet,out/'oracle/bin/Oracle/release/Oracle.dll'],out/'oracle.log')
a.sanitize=True;a.gc_sections=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Atomics/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for arch in a.architectures:
  folder=out/(config+'-'+arch);folder.mkdir(exist_ok=True);ir=folder/'Atomics.ll'
  run([a.dotnet,a.compiler,out/('managed/bin/Atomics/'+config.lower()+'/Atomics.dll'),'AtomicCases.Run',ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
  text=ir.read_text();assert 'atomicrmw' in text and 'cmpxchg' in text and 'seq_cst' in text
  result=model(a,folder,ir,[REPO/'tests/interlocked/model.c'],entry='run_atomics',arch=arch,opt='0' if config=='Debug' else '2');result.update(configuration=config);checks.append(result);print('PASS atomics',config,arch,flush=True)
contracts={}
if not a.core_source:
 ir=out/'Trim.ll';run([a.dotnet,a.compiler,out/'managed/bin/Atomics/release/Atomics.dll','AtomicCases.Baseline',ir,'--objects=arm32'],out/'trim.log');trimmed=ir.read_text();assert 'atomicrmw' not in trimmed and 'cmpxchg' not in trimmed
 contracts['unusedAtomicsTrimmed']=True
negative=out/'negative';negative.mkdir(exist_ok=True)
(negative/'Bad.cs').write_text('public static class Bad {static long value;public static long Run()=>System.Threading.Interlocked.Increment(ref value);}')
(negative/'Bad.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>')
run([a.dotnet,'build',negative/'Bad.csproj','-c','Release','--nologo','-p:ArtifactsPath='+str(out/'negative-managed')],out/'negative-build.log')
command=[a.dotnet,str(a.compiler),str(out/'negative-managed/bin/Bad/release/Bad.dll'),'Bad.Run',str(negative/'Bad.ll'),'--objects=arm32'];rejected=subprocess.run(command,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True);(out/'negative.log').write_text(rejected.stdout)
assert rejected.returncode!=0 and 'Interlocked requires the mutable Int32 reference profile' in rejected.stdout and not (negative/'Bad.ll').exists()
contracts['unsupportedInt64Rejected']=True
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'checks':checks,'concurrentManagedThreadsTested':False,'externalMemberReferences':a.external_interlocked,'binaryFramework':bool(a.feed),'upstreamSelection':extraction,'contracts':contracts},indent=2)+'\n')
