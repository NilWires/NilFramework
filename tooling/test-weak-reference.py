"""Weak owner/target GC semantics and trace coexistence, CPU models only."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','compiler','llvm-bin','arm-toolchain']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm']);p.add_argument('--riscv-gcc',type=Path);p.add_argument('--dotnet',required=True);p.add_argument('--feed',type=Path);p.add_argument('--version',default='0.1.0-preview.30.samples106')
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);project=out/'Weak.csproj'
properties='<TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn>'
items='<Compile Include="'+str(REPO/'tests/weak-reference/Cases.cs')+'"/>'
imports='<Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/>'
if a.feed:
 os.environ['RestorePackagesPath']=str(out/'packages');properties+='<NilFrameworkPlatform>RP2354</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit>';items+='<PackageReference Include="NilFramework.Framework.RP2354" Version="'+a.version+'"/>';imports=''
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'+properties+'</PropertyGroup><ItemGroup>'+items+'</ItemGroup>'+imports+'</Project>')
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000;a.native_flags=[];checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'))
 references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Weak/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in ['Run','Trace']:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Weak.ll'
   run([a.dotnet,a.compiler,out/('managed/bin/Weak/'+config.lower()+'/Weak.dll'),'WeakCases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   assert ('@hex_stack_trace(' in ir.read_text())==(entry=='Trace')
   result=model(a,folder,ir,[REPO/'tests/stacktrace/model.c',REPO/'tests/weak-reference/model.c'],entry='run_trace',arch=arch,opt='0' if config=='Debug' else '2');result.update(entry=entry,configuration=config);checks.append(result);print('PASS weak',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'checks':checks},indent=2)+'\n')
