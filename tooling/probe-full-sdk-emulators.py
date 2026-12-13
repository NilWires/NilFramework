"""Run real firmware in QEMU/Renode. Reports partial progress, never flashes.

An INCOMPLETE result is not full SDK/IRQ/DMA validation or a full memory peak.
"""
import argparse,hashlib,json,re,socket,subprocess,time
from pathlib import Path
p=argparse.ArgumentParser(description=__doc__)
for n in ('build','output','qemu','riscv-gdb','renode','arm-gdb'):p.add_argument('--'+n,type=Path,required=True)
a=p.parse_args();repo=Path(__file__).resolve().parents[1];out=a.output.resolve();assert not out.is_relative_to(repo);out.mkdir(parents=True,exist_ok=True)
def port():
 with socket.socket() as s:s.bind(('127.0.0.1',0));return s.getsockname()[1]
def wait_text(path,marker,seconds=15):
 for _ in range(int(seconds*10)):
  if path.exists() and marker in path.read_text(errors='replace'):return
  time.sleep(.1)
 raise RuntimeError('Missing emulator marker '+marker)
def run_gdb(gdb,elf,script,log):
 with log.open('w',encoding='utf-8') as f:
  try:return subprocess.run([str(gdb),'-q','-batch',str(elf),'-x',str(script)],stdout=f,stderr=subprocess.STDOUT,timeout=20).returncode
  except subprocess.TimeoutExpired:return 'timeout'
fw=a.build/'esp32/firmware';image=bytearray(b'\xff'*(4*1024*1024))
for off,name in json.loads((fw/'flasher_args.json').read_text())['flash_files'].items():
 b=(fw/name).read_bytes();n=int(off,16);image[n:n+len(b)]=b
(out/'flash.bin').write_bytes(image);qp=port()
script=f'''set pagination off
set confirm off
set remotetimeout 5
target remote 127.0.0.1:{qp}
tbreak app_main
continue
echo REACHED_REAL_IDF_APP_MAIN\n
set var hex_demo_enable=1
tbreak spi_device_get_trans_result
continue
echo REACHED_REAL_IDF_SPI_WAIT\n
python
import gdb
p=gdb.parse_and_eval('pxCurrentTCBs[0]').dereference()
a=int(p['pxStack']);b=int(p['pxEndOfStack'])+4
buf=bytes(gdb.selected_inferior().read_memory(a,b-a));free=next((i for i,v in enumerate(buf) if v!=0xa5),len(buf))
print('PARTIAL_MAIN_STACK_SPAN_BYTES',b-a,'PARTIAL_MAIN_STACK_WRITTEN_BYTES',len(buf)-free,'PARTIAL_SP_DEPTH_BYTES',b-int(gdb.parse_and_eval('$sp')))
end
set $info=(multi_heap_info_t*)($sp-8192)
echo PARTIAL_8BIT_HEAP\n
call (void)heap_caps_get_info($info,4)
p *$info
echo PARTIAL_DMA_CAPABLE_HEAP\n
call (void)heap_caps_get_info($info,8)
p *$info
p (unsigned)hex_demo_heap_peak
bt
detach
quit
'''
(out/'esp.gdb').write_text(script)
with (out/'qemu.log').open('w') as log:
 proc=subprocess.Popen([str(a.qemu),'-machine','esp32c3','-icount','3','-display','none','-monitor','none','-serial','file:'+str(out/'uart.log'),'-drive','file='+str(out/'flash.bin')+',if=mtd,format=raw','-S','-gdb',f'tcp:127.0.0.1:{qp}'],stdout=log,stderr=log)
 try:
  time.sleep(.5);qcode=run_gdb(a.riscv_gdb,fw/'nilframework_esp32c3.elf',out/'esp.gdb',out/'esp-gdb.log')
 finally:proc.terminate();proc.wait(timeout=10)

root=a.renode.parent;platform=(root/'platforms/cpus/stm32f4.repl').read_text()
platform=platform.replace('systickFrequency: 72000000','systickFrequency: 16000000').replace('size: 0x00040000','size: 0x00020000').replace('size: 0x200000','size: 0x100000')
platform+='\nspi1:\n    DMAReceive -> dma2@0\n'
(out/'stm32f407.repl').write_text(platform);(out/'stack-fill.bin').write_bytes(b'\xa5'*8192);rp=port()
script=f'''mach create "NilFrameworkF407"
machine LoadPlatformDescription @{(out/'stm32f407.repl').as_posix()}
machine LoadPlatformDescriptionFromString "echo: Mocks.EchoI2CDevice @ i2c1 0x30; slave: Mocks.DummySPISlave @ spi1"
sysbus LoadELF @{(a.build/'stm32/nilframework-stm32f407.elf').as_posix()}
sysbus LoadBinary @{(out/'stack-fill.bin').as_posix()} 0x2001e000
emulation RunFor "0.01"
sysbus WriteDoubleWord `sysbus GetSymbolAddress "hex_demo_enable"` 1
emulation RunFor "2"
echo "PARTIAL_REAL_HAL_RUN"
cpu PC
sysbus ReadDoubleWord `sysbus GetSymbolAddress "hex_demo_result"`
machine StartGdbServer {rp}
'''
(out/'stm32.resc').write_text(script)
script=f'''set pagination off
set confirm off
target remote 127.0.0.1:{rp}
info registers sp pc
p (int)hex_demo_result
p (unsigned)hex_demo_heap_peak
p (unsigned)uwTick
x/wx 0xe000e010
bt
dump binary memory {(out/'stm32-stack.bin').as_posix()} 0x2001e000 0x20020000
detach
quit
'''
(out/'stm32.gdb').write_text(script)
with (out/'renode.log').open('w') as log:
 proc=subprocess.Popen([str(a.renode),'--disable-gui','--console','--plain',str(out/'stm32.resc')],cwd=root,stdin=subprocess.PIPE,stdout=log,stderr=log)
 try:
  wait_text(out/'renode.log','GDB server');rcode=run_gdb(a.arm_gdb,a.build/'stm32/nilframework-stm32f407.elf',out/'stm32.gdb',out/'stm32-gdb.log')
 finally:proc.terminate();proc.wait(timeout=10)
stack=None
if rcode==0:
 b=(out/'stm32-stack.bin').read_bytes();first=next((j for j,v in enumerate(b) if v!=0xa5),len(b));stack=len(b)-first
qlog=(out/'esp-gdb.log').read_text(errors='replace');rlog=(out/'renode.log').read_text(errors='replace')
report={'hardwareAccessed':False,'sdkDoublesLinked':False,'fullSuccessfulScenario':False,'fullRamStackPeakMeasured':False,'esp32':{'gdbExit':qcode,'appMainReached':'REACHED_REAL_IDF_APP_MAIN' in qlog,'spiWaitReached':'REACHED_REAL_IDF_SPI_WAIT' in qlog,'blocker':'ESP32-C3 QEMU machine lacks application SPI2 and I2C controllers; GDMA presence does not implement that path'},'stm32':{'gdbExit':rcode,'partialStackWrittenBytes':stack,'unsupportedByteAccess':'Byte write isn' in rlog,'dmaErrors':'Error in DMA configuration' in rlog,'blocker':'Stock F4 I2C lacks byte access/DMA request modeling and DMA stream behavior is incomplete'},'artifactSha256':{str(f):hashlib.sha256(f.read_bytes()).hexdigest() for f in (fw/'nilframework_esp32c3.elf',a.build/'stm32/nilframework-stm32f407.elf',a.qemu,a.renode)},'measurementScope':'Partial real SDK execution only. Heap query writes scratch below SP after the stack watermark was sampled; not a full-run high-water measurement.'}
match=re.search(r'PARTIAL_MAIN_STACK_SPAN_BYTES (\d+) PARTIAL_MAIN_STACK_WRITTEN_BYTES (\d+) PARTIAL_SP_DEPTH_BYTES (\d+)',qlog)
if match:report['esp32']['partialStack']={k:int(v) for k,v in zip(('tcbSpanBytes','writtenWatermarkBytes','currentSpDepthBytes'),match.groups())}
for label in ('8BIT','DMA_CAPABLE'):
 match=re.search('PARTIAL_'+label+r'_HEAP.*?total_free_bytes = (\d+), total_allocated_bytes = (\d+), largest_free_block = (\d+),\s*minimum_free_bytes = (\d+)',qlog,re.S)
 if match:report['esp32']['partialHeap'+label]={k:int(v) for k,v in zip(('freeBytes','allocatedBytes','largestFreeBlockBytes','minimumFreeBytes'),match.groups())}
report['esp32']['capabilityHeapsOverlap']=True
(out/'report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');print(json.dumps(report,indent=2))
raise SystemExit(2) # Explicitly not a passing full-system acceptance test.
