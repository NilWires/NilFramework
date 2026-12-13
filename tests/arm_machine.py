"""Minimal ELF32/Thumb harness for computation tests; no RP peripherals."""
import pathlib
import struct
import subprocess
from unicorn import Uc, UcError, UC_ARCH_ARM, UC_MODE_THUMB, UC_MODE_MCLASS
from unicorn.arm_const import UC_ARM_REG_SP, UC_ARM_REG_LR, UC_ARM_REG_R0, UC_ARM_REG_R1, UC_ARM_REG_R2, UC_ARM_REG_R3, UC_ARM_REG_PC

LINKER_SCRIPT = """SECTIONS {
 . = 0x10000;
 .text : { *(.text*) }
 .rodata : { *(.rodata*) }
 .ARM.exidx : { *(.ARM.exidx*) }
 . = 0x20000000;
 .data : { *(.data*) }
 .bss (NOLOAD) : { *(.bss*) *(COMMON) }
}
"""


def link(tools, output, stem, entry, objects, gc_sections=False):
    script = output / "managed-tests.ld"
    script.write_text(LINKER_SCRIPT)
    elf = output / (stem + ".arm.elf")
    subprocess.run([str(tools / "ld.lld.exe"), "-T", str(script), "--entry=" + entry, *(['--gc-sections'] if gc_sections else []), "-o", str(elf), *map(str, objects)], check=True)
    return elf


class ArmMachine:
    return_address = 0x10000000  # Separate page: never overlaps a valid ELF segment.
    def __init__(self, tools, elf, stack_top=0x20082000, flash_bytes=0x80000):
        if type(flash_bytes) is not int or not 0x1000<=flash_bytes<=0x1000000 or flash_bytes%0x1000:
            raise ValueError("Model flash must be page aligned, 4 KiB through 16 MiB")
        self.flash_bytes=flash_bytes
        if type(stack_top) is not int or not 0x20000000<stack_top<=0x20082000 or stack_top%8:
            raise ValueError("Stack top must be aligned inside the model RAM mapping")
        self.stack_top=stack_top
        image = pathlib.Path(elf).read_bytes()
        if image[:6] != b"\x7fELF\x01\x01":
            raise ValueError("Expected little-endian ELF32")
        self.cpu = Uc(UC_ARCH_ARM, UC_MODE_THUMB | UC_MODE_MCLASS)
        self.instruction_limit = 500_000_000
        self.cpu.mem_map(0x10000, flash_bytes)
        self.cpu.mem_map(self.return_address, 0x1000)
        self.cpu.mem_map(0x20000000, 0x82000)
        phoff = struct.unpack_from("<I", image, 28)[0]
        phentsize, phnum = struct.unpack_from("<HH", image, 42)
        for i in range(phnum):
            kind, offset, address, _, file_size, memory_size, _, _ = struct.unpack_from("<8I", image, phoff + i * phentsize)
            if kind != 1 or address < 0x10000:
                continue
            if memory_size and not (0x10000 <= address and address + memory_size <= 0x10000+flash_bytes) and not (0x20000000 <= address and address + memory_size <= 0x20082000):
                raise AssertionError("ELF segment exceeds test memory regions")
            if file_size:
                self.cpu.mem_write(address, image[offset:offset + file_size])
        symbols = subprocess.check_output([str(tools / "llvm-nm.exe"), "--defined-only", "--print-size", str(elf)], text=True)
        self.symbols = {line.split()[-1]: int(line.split()[0], 16) for line in symbols.splitlines() if len(line.split()) == 4}
        self.sizes = {line.split()[-1]: int(line.split()[1], 16) for line in symbols.splitlines() if len(line.split()) == 4}

    def call(self, name, *arguments):
        if len(arguments) > 4:
            raise ValueError("Harness supports up to four register arguments")
        self.cpu.reg_write(UC_ARM_REG_SP, self.stack_top)
        self.cpu.reg_write(UC_ARM_REG_LR, self.return_address | 1)
        for register, value in zip((UC_ARM_REG_R0, UC_ARM_REG_R1, UC_ARM_REG_R2, UC_ARM_REG_R3), arguments):
            self.cpu.reg_write(register, value & 0xffffffff)
        try:
            self.cpu.emu_start(self.symbols[name] | 1, self.return_address, count=self.instruction_limit)
        except UcError as error:
            raise AssertionError(f"{name}: {error}; pc={self.cpu.reg_read(UC_ARM_REG_PC):08x}") from error
        if self.cpu.reg_read(UC_ARM_REG_PC) != self.return_address:
            raise AssertionError(f"{name}: instruction limit exceeded")
        return self.cpu.reg_read(UC_ARM_REG_R0)
