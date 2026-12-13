"""Execute actual DevicesDemo ARM object with SDK doubles; no physical MMIO.

Heap figures are snapshots at application checkpoints. SP minimum is sampled
at every executed instruction in this model, including portable runtime calls.
Neither is a hardware USB/IRQ worst-case measurement.
"""
import json
import pathlib
import struct
import sys
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))
from arm_machine import ArmMachine, link
from unicorn import UC_HOOK_CODE
from unicorn.arm_const import UC_ARM_REG_SP

tools, output, object_path = map(pathlib.Path, sys.argv[1:4])
parts = ('devices','async','async_managed','adapter_tests','dma_model',
         'heap','strings','exceptions','handles','statics','unwind','arm_memory','memory',
         'profile','demo_bridge')
objects = [object_path] + [output / (p+'.o') for p in parts]
elf = link(tools, output, 'devices-demo-model', 'ha_entry', objects)
machine = ArmMachine(tools, elf)
rows = []
profile_names = ('samples','phase','maxObjects','maxAllocatedPayload','minFreePayload',
                 'maxUnavailableHeap','allocations','collections','finalObjects',
                 'finalHandles','finalRoots','exceptionKind')
for stress in (0,1):
    for iteration in (0,1,127,255):
        context = machine.call('demo_test_boot', stress)
        assert context
        low_sp = [0x20082000]
        def sample_sp(cpu, address, size, data):
            sp = cpu.reg_read(UC_ARM_REG_SP)
            if sp < low_sp[0]:
                low_sp[0] = sp
        hook = machine.cpu.hook_add(UC_HOOK_CODE, sample_sp)
        value = machine.call('ha_entry', context, iteration)
        machine.cpu.hook_del(hook)
        expected = (iteration & 1) + sum(((n+iteration) & 255)^0xa5 for n in range(160)) + sum(range(0x40,0x40+80)) + sum(range(0x40,0x44))
        assert value == expected, (iteration, value, expected)
        finish = machine.call('demo_test_finish')
        raw = machine.cpu.mem_read(machine.symbols['hex_demo_profile'],48)
        profile = dict(zip(profile_names,struct.unpack('<12I',raw)))
        assert finish == 0, ('finish', finish, profile)
        rows.append({'stressGc':bool(stress),'iteration':iteration,'checksum':value,
                     'emulatedManagedEntryPeakStackBytes':0x20082000-low_sp[0],**profile})
        print('PASS DevicesDemo Thumb:', rows[-1], flush=True)
# Async address NACK must be returned through the actual C# result path and
# dispose both concurrent operations/devices, not leave handles behind.
context = machine.call('demo_test_boot', 1)
assert context
machine.call('pico_i2c_fault',0,1)
value = machine.call('ha_entry',context,0)
assert value == (-296 & 0xffffffff), value
assert machine.call('demo_test_finish') == 0
print('PASS DevicesDemo concurrent DMA + I2C NACK cleanup',flush=True)
report = {'hardwareValidated':False,'model':'SDK doubles; portable C compiled with LLVM',
          'heapArenaBytes':machine.sizes['hex_demo_arena'],'cases':rows,
          'maxObservedHeapUnavailableBytes':max(r['maxUnavailableHeap'] for r in rows),
          'maxEmulatedEntryStackBytes':max(r['emulatedManagedEntryPeakStackBytes'] for r in rows),
          'notes':['Heap is observed at checkpoints, not an allocation-by-allocation global high-water mark.',
                   'Emulated stack covers the managed entry and model C calls, not SDK startup, USB, IRQ nesting or hardware.',
                   'Actual firmware C is compiled with GCC; this model uses LLVM.']}
(output/'execution-report.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
