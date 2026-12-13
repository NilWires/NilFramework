"""Explicit managed GC collection through the existing runtime, source/binary profiles and CPU models."""
import argparse,json,os,xml.etree.ElementTree as ET
from pathlib import Path
from interop_models import REPO,run,model,ArmMachine
from unicorn import UC_HOOK_CODE
from unicorn.arm_const import UC_ARM_REG_SP,UC_ARM_REG_C1_C0_2
p=argparse.ArgumentParser(description=__doc__)
for name in ['output','llvm-bin']:p.add_argument('--'+name,type=Path,required=True)
for name in ['arm-toolchain','riscv-gcc','feed','compiler']:p.add_argument('--'+name,type=Path)
p.add_argument('--dotnet',required=True);p.add_argument('--framework-version',default='0.1.0-preview.30')
p.add_argument('--architectures',nargs='+',choices=['host','arm','riscv'],default=['host','arm','riscv'])
p.add_argument('--observe-stack',action='store_true',help='Additional instruction/SP observation pass on ARM only; excludes SDK/IRQ')
p.add_argument('--entries',nargs='+',default=['Roots','Reclaim','Handler','Unwind','NativeApi','Callbacks']);a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
if 'arm' in a.architectures and not a.arm_toolchain:p.error('--arm-toolchain required')
if 'riscv' in a.architectures and not a.riscv_gcc:p.error('--riscv-gcc required')
out.mkdir(parents=True,exist_ok=True);project=ET.Element('Project',Sdk='Microsoft.NET.Sdk');props=ET.SubElement(project,'PropertyGroup')
for k,v in {'TargetFramework':'net10.0','EnableDefaultCompileItems':'false','NoWarn':'0436','Nullable':'enable','CopyLocalLockFileAssemblies':'true'}.items():ET.SubElement(props,k).text=v
items=ET.SubElement(project,'ItemGroup');ET.SubElement(items,'Compile',Include=str(REPO/'tests/gc-api/Cases.cs'))
if a.feed:
 os.environ['NilFrameworkFrameworkFeed']=str(a.feed.resolve());ET.SubElement(props,'RestoreSources').text=str(a.feed.resolve());ET.SubElement(props,'NuGetAudit').text='false'
 ET.SubElement(props,'RestorePackagesPath').text=str(out/'packages');ET.SubElement(items,'PackageReference',Include='NilFramework.Framework.RP2354',Version=a.framework_version)
else:
 for name in ['GC.cs','NativeGC.cs']:ET.SubElement(items,'Compile',Include=str(REPO/'framework/compatibility/nanoframework'/name))
 ET.SubElement(items,'Compile',Include=str(REPO/'framework/interop/NativeCallback.cs'))
ET.ElementTree(project).write(out/'GcApi.csproj');compiler=a.compiler or REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll'
native=[REPO/'tests/gc-api/bridge.c']
a.sanitize=True;checks=[]
for config in ['Debug','Release']:
 run([a.dotnet,'build',out/'GcApi.csproj','-c',config,'--nologo'],out/(config+'-build.log'));refs=[]
 if a.feed:refs=['--reference='+str(out/'bin'/config/'net10.0/NilFramework.Framework.dll')]
 for entry in a.entries:
  for arch in a.architectures:
   folder=out/(config+'-'+arch+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'GcApi.ll'
   run([a.dotnet,compiler,out/'bin'/config/'net10.0/GcApi.dll','GcApiTests.Cases.'+entry,ir,'--objects='+('host64' if arch=='host' else 'arm32'),'--resolver=shadow',*refs,*(['--optimize'] if config=='Release' else [])],folder/'aot.log')
   check=model(a,folder,ir,native,entry='run_gc',arch=arch,opt='0' if config=='Debug' else '2');check.update(configuration=config,entry=entry)
   if a.observe_stack and arch=='arm':
    machine=ArmMachine(a.llvm_bin,folder/'GcApi.arm.elf');machine.cpu.reg_write(UC_ARM_REG_C1_C0_2,0xf00000)
    low=[0x20082000];instructions=[0];collector=[];collect_pc=machine.symbols['ha_collect']&~1
    def observe(cpu,pc,size,user):
     sp=cpu.reg_read(UC_ARM_REG_SP);low[0]=min(low[0],sp);instructions[0]+=1
     if pc==collect_pc:collector.append(0x20082000-sp)
    machine.cpu.hook_add(UC_HOOK_CODE,observe);assert machine.call('run_gc')==0
    check.update(observedPeakStackBytes=0x20082000-low[0],observedInstructions=instructions[0],stackScope='one ARM CPU-model invocation; SDK/startup/IRQ excluded')
    if entry=='NativeApi':
     # run_gc performs one final native-only collection after ha_entry returns;
     # exclude that shallower cleanup frame from the managed loop comparison.
     steady=collector[-33:-1]
     assert len(steady)==32 and len(set(steady))==1,collector
     check['last32ManagedCollectorEntryStackBytes']=steady
   checks.append(check);print('PASS',config,arch,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareValidated':False,'runtimeChanged':False,'profile':'binary' if a.feed else 'source','checks':checks},indent=2)+'\n')
