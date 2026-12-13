[CmdletBinding()]
param(
 [string]$Build="$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\builds\target-devices-optimized",
 [string]$PicoBuild='',
 [string]$Output="$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\builds\all-target-memory",
 [string]$Tools="$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\tools",
 [string]$Python="$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\tools\validation-python\Scripts\python.exe",
 [string]$RiscvGcc="$env:USERPROFILE/.espressif/tools/riscv32-esp-elf/esp-15.2.0_20251204/riscv32-esp-elf/bin/riscv32-esp-elf-gcc.exe"
)
$ErrorActionPreference='Stop'
if(!$PicoBuild){$PicoBuild="$Build/rp2354"}
& $Python "$PSScriptRoot/test-pico-demo-memory.py" --build $PicoBuild --output "$Output/rp2354" --llvm-bin "$Tools/clang+llvm-20.1.8-x86_64-pc-windows-msvc/bin"
if($LASTEXITCODE -ne 0){throw 'RP2354 memory model failed'}
& $Python "$PSScriptRoot/test-target-devices.py" --profile-memory --build $Build --output "$Output/stm32-esp32" --llvm-bin "$Tools/clang+llvm-20.1.8-x86_64-pc-windows-msvc/bin" --riscv-gcc $RiscvGcc
if($LASTEXITCODE -ne 0){throw 'STM32/ESP32 memory models failed'}
Write-Output 'PASS all three target objects with SDK doubles; this is not full SDK emulation or hardware validation.'
