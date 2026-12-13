"""Run runtime/LLVM root protocol suites as ARM code.

Usage: python runtime_execution.py <LLVM bin> <NilFramework.Tests output>
Requires unicorn==2.1.4.
"""
import pathlib
import sys
from arm_machine import ArmMachine, link

tools, output = map(pathlib.Path, sys.argv[1:])
for suite, optimization in ((s, o) for s in ("runtime", "roots") for o in ("0", "2")):
    entry = "run_heap_tests" if suite == "runtime" else "root_protocol"
    names = ("heap", "strings", "exceptions", "handles", "statics", "unwind", "memory", "arm_memory", "heap_tests", "sequence_tests", "exception_tests", "handle_tests", "unwind_tests", "value_tests") if suite == "runtime" else ("heap", "strings", "exceptions", "handles", "statics", "unwind", "memory", "arm_memory", "root_bridge", "device_simulator", "roots")
    objects = [output / (name + optimization + ".arm.o") for name in names]
    machine = ArmMachine(tools, link(tools, output, suite + optimization, entry, objects))
    result = machine.call(entry)
    if result:
        raise AssertionError(f"{suite} O{optimization}: failure code/line {result}")
    print(f"PASS {suite} Thumb O{optimization}")
