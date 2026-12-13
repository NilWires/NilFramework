"""Optional compiler/GC trace profile; real managed frames, weak exception ownership, no hardware."""
import argparse,json,shutil
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','compiler','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc']:p.add_argument('--'+name,type=Path)
p.add_argument('--dotnet',required=True);p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm'])
p.add_argument('--entries',nargs='+',default=['Nested','Rethrow','NativeAndFilters','Truncation','Soak'])
p.add_argument('--edge-cases',action='store_true');p.add_argument('--without-pdb',action='store_true')
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
project=out/'Trace.csproj'
source=REPO/'tests/stacktrace'/('EdgeCases.cs' if a.edge_cases else 'Cases.cs')
project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><Compile Include="'+str(source)+'"/></ItemGroup></Project>')
a.sanitize=True;a.gc_sections=True;a.model_instruction_limit=2000000000;a.native_flags=[];checks=[]
for configuration in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',configuration,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(configuration+'-build.log'))
 assembly=out/('managed/bin/Trace/'+configuration.lower()+'/Trace.dll')
 if a.without_pdb:
  destination=out/('without-pdb-'+configuration);destination.mkdir(exist_ok=True);shutil.copy2(assembly,destination/'Trace.dll');assembly=destination/'Trace.dll'
 for entry in a.entries:
  for arch in a.architectures:
   folder=out/(configuration+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Trace.ll'
   run([a.dotnet,a.compiler,assembly,'StackTraceTests.'+('EdgeCases' if a.edge_cases else 'Cases')+'.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*(['--optimize'] if configuration=='Release' else [])],folder/'aot.log')
   assert all(row['agreement'] for row in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   native=[REPO/'tests/stacktrace/model.c',*([REPO/'tests/stacktrace/edge_model.c'] if a.edge_cases else [])]
   result=model(a,folder,ir,native,entry='run_trace',arch=arch,opt='0' if configuration=='Debug' else '2')
   result.update(entry=entry,configuration=configuration,forcedGc=True,weakRecords=True);checks.append(result);print('PASS trace',configuration,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'baselineRuntimeModified':False,'hardwareAccessed':False,'traceFrameLimit':16,'checks':checks},indent=2)+'\n')
