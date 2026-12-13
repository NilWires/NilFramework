"""Read-only size/hash report for the no-application-GPIO runtime smoke."""
import hashlib,json,subprocess,sys
from pathlib import Path
gcc,folder=map(Path,sys.argv[1:3]); config,package,output=sys.argv[3:6]; target=sys.argv[6] if len(sys.argv)>6 else 'nilframework_runtime_smoke'; elf=folder/(target+'.elf')
def tool(name,*args): return subprocess.check_output([str(gcc/('arm-none-eabi-'+name+'.exe')),*map(str,args)],text=True)
symbols={}; sizes={}
for line in tool('nm','--defined-only','--print-size',elf).splitlines():
    parts=line.split()
    if len(parts) in (3,4): symbols[parts[-1]]=int(parts[0],16)
    if len(parts)==4: sizes[parts[-1]]=int(parts[1],16)
sections={}
for line in tool('size','-A',elf).splitlines():
    parts=line.split()
    if len(parts)==3 and parts[0].startswith('.'): sections[parts[0]]={'size':int(parts[1]),'address':int(parts[2])}
arena='hex_mixed_arena' if target=='nilframework_mixed_usb_debug' else 'hex_smoke_arena'
for required in ['ha_entry','ha_alloc','ha_collect','ha_debug_exception','__StackTop','__StackBottom','__HeapLimit',arena]: assert required in symbols,required
assert symbols['__StackBottom']>=symbols['__HeapLimit']
files={}
for suffix in ['elf','bin','uf2','nilframework.json']:
    p=folder/(target+'.'+suffix);files[suffix]={'path':str(p),'bytes':p.stat().st_size,'sha256':hashlib.sha256(p.read_bytes()).hexdigest()}
report={'profile':'RuntimeSmoke: managed AOT/GC/exception/byref/boxing; USB, no application GPIO','configuration':config,'package':package,'expectedChecks':255,'hardwareValidated':False,'flashImageBytes':symbols['__flash_binary_end']-symbols['__flash_binary_start'],'staticRamBytes':sum(sections.get(s,{}).get('size',0) for s in ['.ram_vector_table','.uninitialized_data','.data','.tdata','.tbss','.bss','.scratch_x','.scratch_y']),'managedArenaBytes':sizes[arena],'stackReservationBytes':symbols['__StackTop']-symbols['__StackBottom'],'files':files,'note':'RAM/stack are reservations, not measured hardware peak usage; see boardProfile for chip/crystal/flash selection'}
if target=='nilframework_mixed_usb_debug':
    report.update(profile='MixedUsbDebug: C# -> native GPIO capability query / nested C arithmetic -> C#; Debug-only USB agent; no application pin changes')
if target=='nilframework_uart_loopback':
    report.update(profile='UartHardwareLoopback: physical UART1 TX4 RX5 via COM1, 115200 8N1, bytes UTF8 events timeout reopen',expectedChecks=255)
if target=='nilframework_gpio_irq_loopback':
    report.update(profile='GpioIrqLoopback: external GPIO7 to GPIO4 hardware IRQ, ValueChanged, captured-time debounce and lifecycle',expectedChecks=255)
if target=='nilframework_gpio_blink':
    report.update(profile='GpioBlink: C# GPIO25 active-high LED, 500ms state hold, real pad readback and USB',expectedChecks=None)
if target=='nilframework_spi_loopback':
    report.update(profile='SpiLoopback: C# SPI0 1MHz mode0, 256 rotating bytes, external GPIO7-to-GPIO4 wire and USB',expectedChecks=None)
if target=='nilframework_spi_dma_loopback':
    report.update(profile='SpiDmaLoopback: C# SPI0 Begin/Poll DMA, 1025 bytes, actual BUSY/DREQ observation and GC while pending',expectedChecks=None)
if target=='nilframework_spi_dma_recovery':
    report.update(profile='SpiDmaRecovery: cancel/timeout/dispose/restart, resource/heap stability, DWT C#/C benchmarks',expectedChecks=None)
Path(output).write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8');print(json.dumps(report,indent=2))
