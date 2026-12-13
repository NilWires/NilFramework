"""Summarize linked firmware and model observations without conflating SDK execution."""
import argparse,hashlib,json
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__)
for n in ('pico-build','other-build','models','sdk-attempt','output'):p.add_argument('--'+n,type=Path,required=True)
a=p.parse_args();repo=Path(__file__).resolve().parents[1];output=a.output.resolve();assert not output.is_relative_to(repo)
rp=json.loads((a.pico_build/'build-report.json').read_text());rp_model=json.loads((a.models/'rp2354/report.json').read_text())['profile']
others=json.loads((a.models/'stm32-esp32/report.json').read_text())['memoryProfiles'];profiles={'rp2354':rp_model,**{x['target']:x for x in others}}
sdk=json.loads(a.sdk_attempt.read_text());rows=[]
for key,label in (('rp2354','RP2354B'),('stm32','STM32F407'),('esp32','ESP32-C3')):
 m=profiles[key];v=m['vectors'];assert len(v)==8 and all(x['passed'] for x in v)
 if key=='rp2354':
  flash=rp['flashImageBytes'];ram=rp['staticRamBytesIncludingManagedArena'];arena=rp['managedArenaBytesAlreadyInStaticRam'];stack=rp['core0StackReservationBytes'];heap=rp['nativeHeapMinimumReservationBytes'];sdk_level='Pico SDK 2.2.0 compiled/linked only; full SDK not executed'
 else:
  s=json.loads((a.other_build/key/'size.json').read_text());flash=s.get('firmwareBinBytes',s.get('appImageBytes'));ram=s.get('staticRamBytes',s.get('staticRamIncludingIramBytes'));arena=s['managedArenaBytesIncluded'];stack=s.get('reservedStackBytes',s.get('mainTaskStackDynamicBytes'));heap=None;sdk_level='Real SDK booted partially in '+('Renode; incomplete DMA' if key=='stm32' else 'Espressif QEMU; missing SPI2/I2C')
 row={'target':label,'applicationFlashBytes':flash,'staticRamIncludingArenaBytes':ram,'arenaBytes':arena,'configuredMainStackBytes':stack,'nativeHeapMinimumReservationBytes':heap,'modelPeakStackSpBytes':max(x['stack']['main']['spPeakBytes'] for x in v),'modelPeakArenaNormalBytes':max(x['heapPeak']['unavailable'] for x in v if not x['stressGc']),'modelPeakArenaStressBytes':max(x['heapPeak']['unavailable'] for x in v if x['stressGc']),'minimumPassingModelArenaBytes':m['minimumPassingArenaBytes'],'sdkBuildLinked':True,'sdkExecutionLevel':sdk_level,'successfulFullSdkScenario':False,'hardwareValidated':False}
 if key=='stm32':row['partialRealSdkStackWatermarkBytes']=sdk['stm32']['partialStackWrittenBytes']
 if key=='esp32':row['partialRealSdkStackWatermarkBytes']=sdk['esp32']['partialStack']['writtenWatermarkBytes'];row['partialRealSdk8BitHeapAllocatedBytes']=sdk['esp32']['partialHeap8BIT']['allocatedBytes']
 if key!='rp2354':
  elf=a.other_build/key/('nilframework-stm32f407.elf' if key=='stm32' else 'firmware/nilframework_esp32c3.elf')
  digest=hashlib.sha256(elf.read_bytes()).hexdigest()
  row['priorSdkAttemptMatchesCurrentElf']=sdk['artifactSha256'].get(str(elf))==digest
  row['realSdkObservationIsHistoricalAndPartial']=True
 rows.append(row)
checksums=[sorted((x['iteration'],x['stressGc'],x['result']) for x in m['vectors']) for m in profiles.values()];assert checksums[0]==checksums[1]==checksums[2]
r={'hardwareAccessed':False,'sameApplicationBodySha256':hashlib.sha256((repo/'samples/DevicesDemo/Program.cs').read_bytes()).hexdigest(),'sameEchoSpiAndPatternI2cModelChecksums':True,'targets':rows,'notes':['All figures include native runtime plus their platform SDK/HAL linkage','Model stack uses SDK doubles and Clang portable C, not entire SDK stack','Real SDK watermarks are partial, not full successful scenario peaks','ESP RAM includes IRAM; task/TCB/native heap costs are additional; do not add stack twice to native heap','Application binaries have different SDKs and native compiler flags; not an ISA efficiency benchmark']}
output.parent.mkdir(parents=True,exist_ok=True);output.write_text(json.dumps(r,indent=2)+'\n',encoding='utf-8');print(json.dumps(rows,indent=2))
