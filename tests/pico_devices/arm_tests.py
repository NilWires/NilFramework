import pathlib
import sys
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))
from arm_machine import ArmMachine, link

tools, output, stem = map(pathlib.Path, sys.argv[1:])
parts = ('devices', 'async', 'async_managed', 'adapter_tests', 'dma_model',
         'heap', 'strings', 'exceptions', 'handles', 'statics', 'unwind', 'arm_memory', 'memory')
objects = [output / (str(stem) + '-' + p + '.arm.o') for p in parts]
elf = link(tools, output, str(stem), 'run_pico_device_tests', objects)
for suite in ('run_pico_device_tests', 'run_pico_async_tests'):
    machine = ArmMachine(tools, elf)
    result = machine.call(suite)
    assert result == 0, (suite, 'adapter_tests.c:' + str(result))
    print('PASS Cortex-M33 + SDK doubles:', stem, suite)
