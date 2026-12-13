"""Execute actual F4 HAL identity/RTC backup code on mapped ARM storage."""
import argparse,hashlib,json,os,xml.etree.ElementTree as ET
from pathlib import Path
from interop_models import REPO,run,model
p=argparse.ArgumentParser(description=__doc__)
for key in ['output','llvm-bin','arm-toolchain','f4-hal','f4-device','cmsis-core','libc-include']:p.add_argument('--'+key,type=Path,required=True)
p.add_argument('--dotnet',required=True);p.add_argument('--snapshot',type=Path);p.add_argument('--feed',type=Path);p.add_argument('--framework-version',default='0.1.0-preview.30.samples62');p.add_argument('--without-rtc',action='store_true');a=p.parse_args();out=a.output.resolve()
if out.is_relative_to(REPO):p.error('Use external outputs')
out.mkdir(parents=True,exist_ok=True);project=out/'Utilities.csproj';project.write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><NilFrameworkPlatform>STM32</NilFrameworkPlatform><NilFrameworkCollections>true</NilFrameworkCollections><NoWarn>0436</NoWarn></PropertyGroup><ItemGroup><Compile Include="'+str(REPO/'tests/stm32-utilities/Cases.cs')+'"/></ItemGroup><Import Project="'+str(REPO/'framework/compatibility/nanoframework/NilFramework.nanoFramework.props')+'"/></Project>',encoding='utf-8')
tree=ET.parse(project);root=tree.getroot();items=root.find('ItemGroup')
if a.snapshot:
 for path in [REPO/'tests/stm32-utilities/OriginalWrapper.cs',a.snapshot/'samples/Hardware.Stm32/Stm32.BackupMemory/Program.cs',a.snapshot/'samples/Hardware.Stm32/Stm32.ReadDeviceIDs/Program.cs']:ET.SubElement(items,'Compile',Include=str(path))
if a.feed:
 os.environ['RestorePackagesPath']=str(out/'packages');root.remove(root.find('Import'));props=root.find('PropertyGroup');ET.SubElement(props,'RestoreSources').text=str(a.feed.resolve());ET.SubElement(props,'NuGetAudit').text='false';ET.SubElement(items,'PackageReference',Include='NilFramework.Framework.STM32',Version=a.framework_version)
tree.write(project,encoding='utf-8')
(out/'stm32f4xx_hal_conf.h').write_bytes((a.f4_hal/'Inc/stm32f4xx_hal_conf_template.h').read_bytes());a.sanitize=True;a.gc_sections=True;a.model_memory_regions=[(0x40000000,0x40000),(0x1fff7000,0x1000),(0xe0042000,0x1000)];checks=[]
if a.without_rtc:
 config=out/'stm32f4xx_hal_conf.h';config.write_text(config.read_text().replace('#define HAL_RTC_MODULE_ENABLED','/* RTC intentionally disabled */'),encoding='utf-8')
for config in ['Debug','Release']:
 run([a.dotnet,'build',project,'-c',config,'--nologo','-p:ArtifactsPath='+str(out/'managed')],out/(config+'-build.log'));assembly=out/('managed/bin/Utilities/'+config.lower()+'/Utilities.dll')
 references=[]
 if a.feed:
  assets=json.loads((out/'managed/obj/Utilities/project.assets.json').read_text());key=next(k for k in assets['libraries'] if k.startswith('NilFramework.Framework.'));references=['--reference='+str(out/'packages'/assets['libraries'][key]['path']/'lib/net10.0/NilFramework.Framework.dll')]
 for entry in (['Identity','Unavailable'] if a.without_rtc else ['Identity','Values','Bounds','Unavailable'])+(['OriginalIdentity']+([] if a.without_rtc else ['OriginalBackup']) if a.snapshot else []):
  method='Stm32UtilityTests.OriginalWrapper.'+entry[len('Original'):] if entry.startswith('Original') else 'Stm32UtilityTests.Cases.'+entry
  folder=out/(config+'-'+entry);folder.mkdir(exist_ok=True);ir=folder/'Utilities.ll';run([a.dotnet,REPO/'compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll',assembly,method,ir,'--objects=arm32','--resolver=shadow',*references,*(['--optimize'] if config=='Release' else [])],folder/'aot.log');assert all(x['agreement'] for x in json.loads(ir.with_suffix('.nilframework.json').read_text())['resolver']['checks'])
  a.native_flags=['-DNILFRAMEWORK_STM32=1','-DSTM32F407xx',*(['-DBACKUP_UNAVAILABLE=1'] if entry=='Unavailable' else []),'-isystem',str(a.libc_include),*['-I'+str(x) for x in [out,a.f4_hal/'Inc',a.f4_device/'Include',a.cmsis_core/'CMSIS/Core/Include',REPO/'framework/native',REPO/'platforms/stm32']]]
  native=[REPO/'platforms/stm32/utilities.c',a.f4_hal/'Src/stm32f4xx_hal.c',a.f4_hal/'Src/stm32f4xx_hal_rtc_ex.c',REPO/'tests/stm32-utilities/model.c'];result=model(a,folder,ir,native,entry='run_utilities',arch='arm',opt='0' if config=='Debug' else '2');result.update(configuration=config,entry=entry,forcedGc=True);checks.append(result);print('PASS actual F4 HAL',config,entry,flush=True)
(out/'report.json').write_text(json.dumps({'result':'pass','runtimeAbi':5,'hardwareAccessed':False,'rtcModuleEnabled':not a.without_rtc,'originalMainSourcePatches':0 if a.snapshot else None,'originalSources':{str(path.relative_to(a.snapshot)):hashlib.sha256(path.read_bytes()).hexdigest() for path in [a.snapshot/'samples/Hardware.Stm32/Stm32.BackupMemory/Program.cs',a.snapshot/'samples/Hardware.Stm32/Stm32.ReadDeviceIDs/Program.cs']} if a.snapshot else {},'backend':'actual STM32F4 HAL UID/DBGMCU and RTC backup-register read/write code; mapped register storage, explicit BSP handle; no clock/power/reset or battery retention emulation','checks':checks},indent=2)+'\n',encoding='utf-8')
