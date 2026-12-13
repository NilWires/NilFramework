"""Selected Sleep API through production adapter and real SDK declarations/doubles."""
import argparse,json,os
from pathlib import Path
from interop_models import REPO,run,model
from sleep_sdk import prepare
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain','idf','libc-include']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm']);p.add_argument('--riscv-gcc',type=Path);p.add_argument('--feed',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples61')
a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc required')
out.mkdir(parents=True,exist_ok=True);project=out/'Sleep.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/esp32-sleep/Cases.cs')+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>',encoding='utf-8')
if a.feed:
 os.environ['RestorePackagesPath']=str(out/'packages');project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>ESP32</NilFrameworkPlatform><RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/esp32-sleep/Cases.cs')+'"/><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.framework_version+'"/></ItemGroup></Project>',encoding='utf-8')
a.sanitize=True;a.gc_sections=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/Sleep/'+config.lower()+'/Sleep.dll')
 references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Sleep/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in ['Timers','Causes','Light','UnexpectedDeepReturn']:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Sleep.ll'
   run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,'SleepTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   a.native_flags=prepare(folder/'sdk',a.idf,a.libc_include,host=arch=='host')+['-I'+str(REPO/'platforms/esp32')]
   native=[REPO/'tests/esp32-sleep/model.c',REPO/('tests/esp32-sleep/unexpected-return.c' if entry=='UnexpectedDeepReturn' else 'platforms/esp32/sleep.c')]
   result=model(a,folder,ir,native,entry='run_sleep',arch=arch,opt='0' if config=='Debug' else '2');result.update(entry=entry,configuration=config,forcedGc=True);checks.append(result);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':'actual ESP-IDF sleep declarations and production adapter with SDK call doubles; unexpected-return case intentionally replaces native entry','checks':checks},indent=2)+'\n',encoding='utf-8')
