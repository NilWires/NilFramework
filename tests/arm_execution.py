"""Execute emitted Thumb code against .NET oracle vectors. Not a board emulator.

Usage: python arm_execution.py <LLVM bin> <test output directory>
Dependency: unicorn==2.1.4. Run NilFramework.Tests first to create objects and vectors.
"""
import json
import pathlib
import subprocess
import sys
from unicorn import Uc, UC_ARCH_ARM, UC_MODE_THUMB, UC_MODE_MCLASS
from unicorn.arm_const import UC_ARM_REG_SP, UC_ARM_REG_LR, UC_ARM_REG_R0, UC_ARM_REG_R1, UC_ARM_REG_PC

tools, output = map(pathlib.Path, sys.argv[1:])
vectors = json.loads((output / "vectors.json").read_text())
groups = {}
for vector in vectors:
    groups.setdefault((vector["Name"], vector["Optimization"]), []).append(vector)

count = 0
for (name, optimization), cases in groups.items():
    stem = output / (name + optimization)
    elf = str(stem) + ".arm.elf"
    binary = str(stem) + ".arm.bin"
    subprocess.run([str(tools / "ld.lld.exe"), "-Ttext=0x10000", "--entry=ha_entry", "-o", elf, str(stem) + ".arm.o"], check=True)
    subprocess.run([str(tools / "llvm-objcopy.exe"), "-O", "binary", "--only-section=.text", elf, binary], check=True)
    symbols = subprocess.check_output([str(tools / "llvm-nm.exe"), "--defined-only", elf], text=True)
    entry = next(int(line.split()[0], 16) for line in symbols.splitlines() if line.split()[-1] == "ha_entry")
    code = pathlib.Path(binary).read_bytes()
    cpu = Uc(UC_ARCH_ARM, UC_MODE_THUMB | UC_MODE_MCLASS)
    cpu.mem_map(0x10000, ((len(code) + 4095) // 4096) * 4096)
    cpu.mem_write(0x10000, code)
    cpu.mem_map(0x20000000, 65536)
    cpu.mem_map(0x30000, 4096)
    for case in cases:
        cpu.reg_write(UC_ARM_REG_SP, 0x20010000)
        cpu.reg_write(UC_ARM_REG_LR, 0x30001)
        cpu.reg_write(UC_ARM_REG_R0, case["A"] & 0xffffffff)
        cpu.reg_write(UC_ARM_REG_R1, case["B"] & 0xffffffff)
        cpu.emu_start(entry | 1, 0x30000, count=200000)
        if cpu.reg_read(UC_ARM_REG_PC) != 0x30000:
            raise AssertionError(f"Instruction limit reached: {name} {case}")
        actual = cpu.reg_read(UC_ARM_REG_R0)
        expected = case["Expected"] & 0xffffffff
        if actual != expected:
            raise AssertionError(f"{name} O{optimization}: {actual:08x} != {expected:08x}; {case}")
        count += 1
    print(f"PASS Thumb execution {name} O{optimization}: {len(cases)} vectors")
print(f"PASS {count} ARM execution comparisons; peripheral/boot/SWD validation still requires hardware")
