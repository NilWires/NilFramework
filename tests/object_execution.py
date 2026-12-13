"""Execute compiler-generated C# object programs with stress GC as ARM code.

Usage: python object_execution.py <LLVM bin> <NilFramework.Tests output>
Requires unicorn==2.1.4.
"""
import json
import pathlib
import sys
from arm_machine import ArmMachine, link

tools, output = map(pathlib.Path, sys.argv[1:])
vectors = json.loads((output / "object-vectors.json").read_text())
groups = {}
for vector in vectors:
    groups.setdefault((vector["Name"], vector["Optimization"]), []).append(vector)
count = 0
for (name, optimization), cases in groups.items():
    stem = "objects-" + name + optimization
    objects = [output / (stem + ".arm.o")]
    objects += [output / (part + optimization + ".arm.o") for part in ("heap", "strings", "exceptions", "handles", "statics", "unwind", "memory", "arm_memory", "root_bridge", "device_simulator")]
    machine = ArmMachine(tools, link(tools, output, stem, "ha_entry", objects))
    for case in cases:
        context = machine.call("test_context")
        if not context:
            raise AssertionError("Runtime initialization failed")
        actual = machine.call("ha_entry", context, case["A"], case["B"])
        if actual != (case["Expected"] & 0xffffffff):
            raise AssertionError(f"{name} O{optimization}: {actual:08x} != expected; {case}")
        if machine.call("test_finish", context) != 0:
            raise AssertionError(f"{name}: root/heap leak after return")
        count += 1
    print(f"PASS C# objects Thumb {name} O{optimization}: {len(cases)} vectors, stress GC")
print(f"PASS {count} ARM object comparisons; no hardware peripherals involved")
faults = {"Null": 3, "Oom": 5, "ArrayNegative": 9, "ArrayBounds": 4, "ArrayUpper": 4, "StringBounds": 4, "StringNull": 3, "SubstringBounds": 8, "ArrayHuge": 5, "StringHuge": 5, "CharSliceBounds": 8}
for name, expected_kind in faults.items():
    for optimization in ("0", "2"):
        stem = "fault-" + name + optimization
        objects = [output / (stem + ".arm.o")]
        objects += [output / (part + optimization + ".arm.o") for part in ("heap", "strings", "exceptions", "handles", "statics", "unwind", "memory", "arm_memory", "root_bridge", "device_simulator")]
        machine = ArmMachine(tools, link(tools, output, stem, "ha_entry", objects))
        context = machine.call("test_context")
        machine.call("ha_entry", context, 0, 0)
        actual_kind = machine.call("test_pending_kind", context)
        if actual_kind != expected_kind or machine.call("test_fault_finish", context) != 0:
            raise AssertionError(f"Unhandled exception {name} O{optimization}: kind={actual_kind}, expected={expected_kind}")
        print(f"PASS unhandled exception {name} O{optimization}: kind={expected_kind}, roots cleaned")
