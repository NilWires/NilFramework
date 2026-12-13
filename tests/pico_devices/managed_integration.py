"""Use generated ObjectTests artifacts with real adapters + SDK doubles.

No device_simulator.c is linked. Fixtures model the SDK boundary, not hardware.
"""
import ctypes
import pathlib
import subprocess
import sys
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))
from arm_machine import ArmMachine, link

tools, managed, output, profile = map(pathlib.Path, sys.argv[1:])
p = str(profile)
optimization = p[-1]
runtime = [managed / (part + optimization + '.obj') for part in (
    'heap', 'strings', 'exceptions', 'handles', 'statics', 'unwind',
    'memory', 'arm_memory', 'root_bridge')]
adapter = [output / (p + '-' + part + '.obj') for part in ('devices', 'async', 'async_managed', 'adapter_tests', 'dma_model')]
cases = {
    'SpiBytes': (0xa5, lambda a, b: 500036 + ((a & 255) ^ 0xa5) + ((b & 255) ^ 0xa5)),
    'SpiWords': (0xa55a, lambda a, b: ((a & 65535) ^ 0xa55a) + ((b & 65535) ^ 0xa55a)),
    'SpiCleanup': (0xa5, lambda a, b: 100 + 0xa5 + b),
    'SpiPinConflict': (0, lambda a, b: 10 + b),
    'I2cAtomic': (0, lambda a, b: 4262),  # 4*1000 + Full*100 + 11+64+65+22
    'I2cBytes': (0, lambda a, b: 65 + b),
    'I2cCleanup': (0, lambda a, b: 64 + a + b),
}
async_cases = {
    'SpiAsyncBytes': (0xa5, lambda a, b: 137000 + 33 + sum((((a+b+i) & 255) ^ 0xa5) for i in range(137))),
    'SpiAsyncWords': (0xa55a, lambda a, b: 33000 + sum((((a+b+i) & 65535) ^ 0xa55a) for i in range(33))),
    'SpiAsyncCancel': (0, lambda a, b: 290+b),
    'SpiAsyncCleanup': (0xa5, lambda a, b: 265+b),
    'SpiAsyncBusy': (0, lambda a, b: 30+b),
    'I2cAsyncCombined': (0, lambda a, b: 150340),
    'I2cAsyncEmpty': (0, lambda a, b: 100+a+b),
    'I2cAsyncCancel': (0, lambda a, b: 290+b),
}
cases.update(async_cases)
edges = [0, 1, -1, 15, 16, -2147483648, 2147483647]
for name, (mask, oracle) in cases.items():
    entry = output / ('async-' + name + optimization + '.host.o') if name in async_cases else managed / ('objects-' + name + optimization + '.obj')
    dll = output / (p + '-' + name + '.dll')
    subprocess.run([str(tools / 'lld-link.exe'), '/dll', '/noentry',
                    '/export:ha_entry', '/export:test_context', '/export:test_finish',
                    '/export:pico_test_mask', '/export:hex_rp2354_async_bind', '/out:' + str(dll),
                    str(entry),
                    *map(str, runtime + adapter)], check=True)
    lib = ctypes.CDLL(str(dll))
    lib.test_context.restype = ctypes.c_void_p
    lib.ha_entry.argtypes = [ctypes.c_void_p, ctypes.c_int32, ctypes.c_int32]
    lib.test_finish.argtypes = [ctypes.c_void_p]
    lib.hex_rp2354_async_bind.argtypes = [ctypes.c_void_p]
    for a in edges:
        for b in edges:
            lib.pico_test_mask(mask)
            context = lib.test_context()
            assert context, 'runtime init'
            assert lib.hex_rp2354_async_bind(context) == 0, 'async runtime binding'
            actual = lib.ha_entry(context, a, b)
            expected = ctypes.c_int32(oracle(a, b)).value
            assert actual == expected, (name, a, b, actual, expected)
            assert lib.test_finish(context) == 0, (name, 'pending exception/resource/GC leak')
    print('PASS C# -> production adapter -> SDK double:', p, name, '49 vectors, stress GC')
    if name in async_cases:
        arm_entry = output / ('async-' + name + optimization + '.arm.o')
        arm_runtime = [managed / (part + optimization + '.arm.o') for part in (
            'heap', 'strings', 'exceptions', 'handles', 'statics', 'unwind', 'memory', 'arm_memory', 'root_bridge')]
        arm_adapter = [output / (p + '-' + part + '.arm.o') for part in ('devices', 'async', 'async_managed', 'adapter_tests', 'dma_model')]
        machine = ArmMachine(tools, link(tools, output, p + '-' + name, 'ha_entry', [arm_entry] + arm_runtime + arm_adapter))
        for a in edges:
            for b in edges:
                machine.call('pico_test_mask', mask)
                context = machine.call('test_context')
                assert context and machine.call('hex_rp2354_async_bind', context) == 0
                actual = machine.call('ha_entry', context, a, b)
                expected = oracle(a, b) & 0xffffffff
                assert actual == expected, (p, name, a, b, actual, expected)
                assert machine.call('test_finish', context) == 0, (name, 'ARM leak/pending exception')
        print('PASS C# -> Thumb -> DMA adapter + SDK double:', p, name, '49 vectors, stress GC')
