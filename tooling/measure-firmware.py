"""Measure load image and RAM reservations; GNU size's aggregate text is not Flash size."""
import hashlib
import json
import pathlib
import re
import subprocess
import sys

gcc, folder, managed_object, assembly = map(pathlib.Path, sys.argv[1:5])
configuration, package, usb, report_path = sys.argv[5:]
elf = folder / 'nilframework_devices_demo.elf'

def tool(name, *args):
    return subprocess.check_output([str(gcc / ('arm-none-eabi-' + name + '.exe')), *map(str, args)], text=True)

symbols = {}
sizes = {}
nm = tool('nm', '--defined-only', '--print-size', elf)
for line in nm.splitlines():
    parts = line.split()
    if len(parts) in (3, 4):
        symbols[parts[-1]] = int(parts[0], 16)
        if len(parts) == 4:
            sizes[parts[-1]] = int(parts[1], 16)
sections = {}
for line in tool('size', '-A', elf).splitlines():
    m = re.match(r'^\s*(\.\S+)\s+(\d+)\s+(\d+)\s*$', line)
    if m:
        sections[m[1]] = {'size': int(m[2]), 'address': int(m[3])}

def section(name):
    return sections.get(name, {}).get('size', 0)

required = ('ha_entry', 'ha_alloc', 'ha_collect', 'hex_gpio_write', 'hex_spi_transfer',
            'hex_i2c_transfer', 'hex_rp2354_spi_start', 'hex_rp2354_i2c_start',
            'hex_managed_async_poll', 'hex_demo_arena', '__StackTop', '__StackBottom',
            '__flash_binary_start', '__flash_binary_end')
assert all(s in symbols for s in required), [s for s in required if s not in symbols]
flash = symbols['__flash_binary_end'] - symbols['__flash_binary_start']
static_names = ('.ram_vector_table', '.uninitialized_data', '.data', '.tdata', '.tbss',
                '.bss', '.scratch_x', '.scratch_y')
static_ram = sum(section(s) for s in static_names)
stack = symbols['__StackTop'] - symbols['__StackBottom']
assert symbols['__StackBottom'] >= symbols['__HeapLimit'], 'native heap and core 0 stack regions overlap'
assert sections['.heap']['address']+section('.heap') <= symbols['__HeapLimit'], 'native heap minimum does not fit'
arena = sizes['hex_demo_arena']
files = {}
for suffix in ('elf', 'bin', 'uf2', 'elf.map'):
    path = folder / ('nilframework_devices_demo.' + suffix)
    data = path.read_bytes()
    files[suffix] = {'path': str(path), 'bytes': len(data), 'sha256': hashlib.sha256(data).hexdigest()}
assert files['bin']['bytes'] == flash, (files['bin']['bytes'], flash)
ram_budget = static_ram + section('.heap') + stack + section('.stack1_dummy')
report = {
    'profile': 'C# DevicesDemo + runtime ABI 5 + GPIO/SPI/I2C/DMA + Pico SDK',
    'configuration': configuration, 'package': package, 'usbStdio': usb == 'ON',
    'hardwareValidated': False, 'autorun': False,
    'flashImageBytes': flash,
    'staticRamBytesIncludingManagedArena': static_ram,
    'managedArenaBytesAlreadyInStaticRam': arena,
    'staticRamBytesExcludingManagedArena': static_ram-arena,
    'core0StackReservationBytes': stack,
    'core0StackBottom': hex(symbols['__StackBottom']),
    'core0StackTop': hex(symbols['__StackTop']),
    'nativeHeapLimit': hex(symbols['__HeapLimit']),
    'core1StackReservationBytes': section('.stack1_dummy'),
    'nativeHeapMinimumReservationBytes': section('.heap'),
    'totalRamSectionsAndMinimumReservationsBytes': ram_budget,
    'nativeAllocatorLinkedSymbols': [s for s in ('malloc', '_malloc_r', 'calloc', 'realloc') if s in symbols],
    'managedObjectBytes': managed_object.stat().st_size,
    'managedEntryMachineCodeBytes': sizes['ha_entry'],
    'inputAssemblySha256': hashlib.sha256(assembly.read_bytes()).hexdigest(),
    'toolchainLock': json.loads((pathlib.Path(__file__).resolve().parents[1]/'tooling/toolchain-lock.json').read_text(encoding='utf-8')),
    'sections': sections, 'artifacts': files,
    'notes': ['Flash comes from linker image bounds and is checked against BIN length.',
              'Managed arena is part of BSS; do not add it again.',
              'Stack and native heap reservations are not measured runtime peaks.',
              'SDK native heap minimum does not cap sbrk; HeapLimit remains SDK-defined.',
              'USB and interrupt stack peaks require hardware validation.'],
}
pathlib.Path(report_path).write_text(json.dumps(report, indent=2)+'\n', encoding='utf-8')
print(json.dumps({k: v for k, v in report.items() if k not in ('sections', 'artifacts', 'notes')}, indent=2))
