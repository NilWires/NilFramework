[CmdletBinding()]
param(
    [string]$LlvmBin=$env:NILFRAMEWORK_LLVM_BIN,
    [string]$Python="$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\tools\validation-python\Scripts\python.exe",
    [Parameter(Mandatory=$true)][string]$ManagedObject,
    [string]$Output="$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\builds\devices-demo-model",
    [ValidateSet(0,2)][int]$Optimization=2,
    [ValidateRange(1024,131072)][int]$ManagedHeapBytes=8192
)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$Output=[IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$sources=@('platforms/rp2354/devices/devices.c','platforms/rp2354/devices/async.c','platforms/rp2354/devices/async_managed.c',
    'tests/pico_devices/adapter_tests.c','tests/pico_devices/dma_model.c',
    'runtime/src/heap.c','runtime/src/strings.c','runtime/src/exceptions.c','runtime/src/handles.c',
    'runtime/src/statics.c','runtime/src/unwind.c','runtime/src/arm_memory.c','runtime/src/memory.c',
    'platforms/rp2354/demo/profile.c','tests/pico_devices/demo_bridge.c')
foreach ($source in $sources) {
    $name=[IO.Path]::GetFileNameWithoutExtension($source)
    & "$LlvmBin/clang.exe" --target=arm-none-eabi -mcpu=cortex-m33 -mthumb -mfloat-abi=softfp -std=c11 -Wall -Wextra -Werror -ffreestanding -fno-builtin -fno-strict-aliasing -fsanitize=undefined -fsanitize-trap=undefined "-O$Optimization" -DNUM_BANK0_GPIOS=48 "-DHEX_DEMO_HEAP_BYTES=$ManagedHeapBytes" "-I$repo/tests/pico_devices/sdk" "-I$repo/platforms/rp2354/devices/include" "-I$repo/platforms/rp2354/demo" "-I$repo/framework/native" "-I$repo/runtime/include" -c "$repo/$source" -o "$Output/$name.o"
    if ($LASTEXITCODE -ne 0) { throw "Demo model compilation failed: $source" }
}
& $Python -u "$repo/tests/pico_devices/demo_execution.py" $LlvmBin $Output $ManagedObject
if ($LASTEXITCODE -ne 0) { throw 'DevicesDemo execution failed' }
