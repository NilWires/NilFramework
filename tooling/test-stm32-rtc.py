"""Execute actual F4 HAL Alarm A code and calendar projection on an ARM model."""
import argparse,json,os,struct,xml.etree.ElementTree as ET
from unicorn import UC_HOOK_MEM_READ
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain','f4-hal','f4-device','cmsis-core','libc-include']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--snapshot',type=Path);p.add_argument('--feed',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples63');p.add_argument('--without-rtc',action='store_true');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);project=out/'Rtc.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>STM32</NilFrameworkPlatform><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/stm32-rtc/Cases.cs')+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>',encoding='utf-8');(out/'stm32f4xx_hal_conf.h').write_bytes((a.f4_hal/'Inc/stm32f4xx_hal_conf_template.h').read_bytes());a.sanitize=True;a.gc_sections=True;a.model_memory_regions=[(0x40000000,0x40000)];checks=[]
tree=ET.parse(project);root=tree.getroot();items=root.find('ItemGroup')
if a.snapshot:
 for source in [REPO/'tests/stm32-rtc/OriginalWrapper.cs',a.snapshot/'samples/Hardware.Stm32/Stm32.TestAlarms/Program.cs']:ET.SubElement(items,'Compile',Include=str(source))
if a.feed:
 os.environ['RestorePackagesPath']=str(out/'packages');root.remove(root.find('Import'));ET.SubElement(root.find('PropertyGroup'),'RestoreSources').text=str(a.feed.resolve());ET.SubElement(root.find('PropertyGroup'),'NuGetAudit').text='false';ET.SubElement(items,'PackageReference',Include='NilFramework.Framework.STM32',Version=a.framework_version)
tree.write(project,encoding='utf-8')
if a.without_rtc:
 config=out/'stm32f4xx_hal_conf.h';config.write_text(config.read_text().replace('#define HAL_RTC_MODULE_ENABLED','/* RTC intentionally disabled */'),encoding='utf-8')
def setup(machine):
 # ALRAWF is hardware-owned/read-only: ordinary RAM would let the vendor's
 # write-zero-to-clear ISR sequence spuriously turn a stuck-ready flag on.
 # Model this one bit explicitly; other clock/IRQ/power behavior is not modeled.
 def read(cpu,access,address,size,value,data):
  fault=struct.unpack('<i',cpu.mem_read(machine.symbols['rtc_model_fault_mode'],4))[0];current=struct.unpack('<I',cpu.mem_read(0x4000280c,4))[0];corrected=current&~1 if fault==2 else current|1;cpu.mem_write(0x4000280c,struct.pack('<I',corrected))
 machine.cpu.hook_add(UC_HOOK_MEM_READ,read,begin=0x4000280c,end=0x4000280f)
if not a.without_rtc:a.model_setup=setup
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/Rtc/'+config.lower()+'/Rtc.dll')
 references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Rtc/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in ['Unavailable'] if a.without_rtc else ['Projection','Failures','Unavailable']+(['Original'] if a.snapshot else []):
  method='Stm32RtcTests.OriginalWrapper.Run' if entry=='Original' else 'Stm32RtcTests.Cases.'+entry
  folder=out/(config+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Rtc.ll';run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,method,ir,'--objects=arm32','--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
  a.native_flags=['-DNILFRAMEWORK_STM32=1','-DSTM32F407xx',*(['-DRTC_UNAVAILABLE=1'] if entry=='Unavailable' else []),*(['-DRTC_ORIGINAL=1'] if entry=='Original' else []),'-isystem',str(a.libc_include),*['-I'+str(x) for x in [out,a.f4_hal/'Inc',a.f4_device/'Include',a.cmsis_core/'CMSIS/Core/Include',REPO/'framework/native',REPO/'platforms/stm32']]]
  native=[REPO/'platforms/stm32/rtc.c',a.f4_hal/'Src/stm32f4xx_hal_rtc.c',REPO/('tests/stm32-rtc/no-rtc-model.c' if a.without_rtc else 'tests/stm32-rtc/model.c')];result=model(a,folder,ir,native,entry='run_rtc',arch='arm',opt='0' if config=='Debug' else '2');result.update(configuration=config,entry=entry,forcedGc=True);checks.append(result);print('PASS actual F4 HAL',config,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'backend':'actual STM32F4 HAL Alarm A/calendar code; mapped RTC/EXTI registers and explicit BSP handle, no physical clock/IRQ/wakeup emulation','checks':checks},indent=2)+'\n',encoding='utf-8')
