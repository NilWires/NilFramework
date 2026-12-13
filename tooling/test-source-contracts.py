"""Pinned nanoFramework pure managed contracts against their original code and CPU models."""
import argparse,hashlib,json
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','vendor-root','llvm-bin','arm-toolchain','compiler']:p.add_argument('--'+name,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--feed',type=Path);p.add_argument('--version',default='0.1.0-preview.30.samples89')
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm']);p.add_argument('--riscv-gcc',type=Path)
a=p.parse_args();out=a.output.resolve()
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc required for RV32')
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True)
lock=json.loads((REPO/'tests/compatibility/nanoframework-api-sources.lock.json').read_text())
specs=[('CoreLibrary','nf-corelibrary-67',['nanoFramework.CoreLibrary/System/Version.cs']),('System.Device.Gpio','nf-audit89-system-device-gpio',['System.Device.Gpio/'+n+'.cs' for n in ['PinValuePair','WaitForEventResult','PinValue','PinEventTypes']]),('System.Device.Spi','nf-audit89-system-device-spi',['System.Device.Spi/SpiSharingMode.cs'])]
originals=[]
for label,folder,paths in specs:
 repo=next(r for r in lock['repositories'] if r['label']==label)
 for path in paths:
  source=a.vendor_root/folder/path;record=next(f for f in repo['files'] if f['path']==path)
  if hashlib.sha256(source.read_bytes()).hexdigest()!=record['sha256']:raise ValueError('Pinned source mismatch: '+str(source))
  originals.append(source)
def includes(paths):return ''.join('<Compile Include="'+str(p)+'"/>' for p in paths)
source=REPO/'tests/source-contracts/Cases.cs';calendar=REPO/'tests/source-contracts/CalendarCases.cs';entries=['Versions','HardwareValues','Dates','TimeValues'];
def call(entry):return ('SourceContracts.Cases.' if entry in ['Versions','HardwareValues'] else 'SourceContracts.CalendarCases.')+entry
oracle=out/'oracle';oracle.mkdir(exist_ok=True)
(oracle/'Oracle.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NoWarn>0436</NoWarn><DefineConstants>SOURCE_CONTRACT_ORACLE</DefineConstants></PropertyGroup><ItemGroup>'+includes([*originals,source,calendar,oracle/'Program.cs'])+'</ItemGroup></Project>')
(oracle/'Program.cs').write_text('System.Console.WriteLine(string.Join(":",new int[]{'+','.join(call(e)+'()' for e in entries)+'}));')
run([a.dotnet,'build',oracle/'Oracle.csproj','-c','Release','--nologo'],oracle/'build.log')
values=list(map(int,run([a.dotnet,oracle/'bin/Release/net10.0/Oracle.dll'],oracle/'result.log').strip().split(':')));assert values[:2]==[255,255];expected=dict(zip(entries,values))
profile='<ItemGroup><PackageReference Include="NilFramework.Framework.ESP32" Version="'+a.version+'"/></ItemGroup>' if a.feed else '<Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/>'
restore='<RestoreSources>'+str(a.feed.resolve())+'</RestoreSources><NuGetAudit>false</NuGetAudit><RestorePackagesPath>'+str(out/'packages')+'</RestorePackagesPath>' if a.feed else ''
project=out/'Contracts.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn>'+restore+'</PropertyGroup><ItemGroup>'+includes([source,calendar])+'</ItemGroup>'+profile+'</Project>')
a.sanitize=True;a.gc_sections=True;a.native_flags=['-DHA_APP_STRESS_GC=1','-DHA_APP_HEAP_BYTES=32768'];checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/Contracts/'+config.lower()+'/Contracts.dll');references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Contracts/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in entries:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Contracts.ll'
   run([a.dotnet,a.compiler,assembly,call(entry),ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   assert all(r['agreement'] for r in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
   wrapper=folder/'wrapper.c';wrapper.write_text('#include <stdint.h>\nextern int32_t hex_app_run_once(void);extern volatile int32_t hex_app_status;int run_contracts(void){return hex_app_run_once()==(int32_t)UINT32_C('+str(expected[entry]&0xffffffff)+')&&!hex_app_status?0:1;}')
   check=model(a,folder,ir,[REPO/'sdk/app_main.c',wrapper],entry='run_contracts',arch=arch,opt='0' if config=='Debug' else '2');check.update(configuration=config,entry=entry);checks.append(check);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'oracles':{'Versions':'Original locked nanoFramework Version plus desktop exception hierarchy','HardwareValues':'Original locked nanoFramework GPIO/SPI value types; desktop EventHandler/EventArgs and ArrayList copies, with explicit pinned-nanoFramework SyncRoot/private-size BinarySearch policies','Dates':'.NET invariant UTC within selected parser formats','TimeValues':'.NET arithmetic with nanoFramework non-negative Unix factory policy'},'checks':checks},indent=2)+'\n')
