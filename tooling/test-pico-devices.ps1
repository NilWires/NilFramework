[CmdletBinding()]
param(
    [string]$LlvmBin=$env:NILFRAMEWORK_LLVM_BIN,
    [string]$Python="$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\tools\validation-python\Scripts\python.exe",
    [string]$Output="$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\builds\pico-devices-tests",
    [string]$ManagedOutput,
    [switch]$OptimizeManaged
)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
if (!$LlvmBin -or !(Test-Path "$LlvmBin/clang.exe")) { throw 'Provide LLVM bin directory' }
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$Output=[IO.Path]::GetFullPath($Output)
if ($ManagedOutput) {
    $dotnet=(Get-Command dotnet -ErrorAction SilentlyContinue).Source
    if (!$dotnet) { $dotnet="$env:USERPROFILE/.dotnet/dotnet.exe" }
    foreach ($name in @('SpiAsyncBytes','SpiAsyncWords','SpiAsyncCancel','SpiAsyncCleanup','SpiAsyncBusy','I2cAsyncCombined','I2cAsyncEmpty','I2cAsyncCancel')) {
        foreach ($arch in @('host','arm')) {
            $profile=if ($arch -eq 'host') { 'host64' } else { 'arm32' }
            $ir=Join-Path $Output "async-$name.$arch.ll"
            $aotArgs=@("$repo/compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll","$repo/samples/BringUp/bin/Release/net10.0/BringUp.dll","NilFramework.Samples.AsyncCases.$name",$ir,"--objects=$profile")
            if($OptimizeManaged) { $aotArgs+='--optimize' }
            & $dotnet @aotArgs
            if ($LASTEXITCODE -ne 0) { throw "Async C# emission failed: $name" }
            foreach ($opt in @(0,2)) {
                [string[]]$flags=if ($arch -eq 'host') { @('--target=x86_64-pc-windows-msvc') } else { @('--target=arm-none-eabi','-mcpu=cortex-m33','-mthumb','-mfloat-abi=softfp') }
                & "$LlvmBin/clang.exe" @flags -Wno-override-module "-O$opt" -c $ir -o "$Output/async-$name$opt.$arch.o"
                if ($LASTEXITCODE -ne 0) { throw "Async C# compilation failed: $name" }
            }
        }
    }
}
foreach ($pads in @(30,48)) {
    foreach ($optimization in @(0,2)) {
        $stem="adapter-$pads-O$optimization"
        $objects=@()
        foreach ($source in @('platforms/rp2354/devices/devices.c','platforms/rp2354/devices/async.c','platforms/rp2354/devices/async_managed.c','tests/pico_devices/adapter_tests.c','tests/pico_devices/dma_model.c','runtime/src/heap.c','runtime/src/strings.c','runtime/src/exceptions.c','runtime/src/handles.c','runtime/src/statics.c','runtime/src/unwind.c','runtime/src/arm_memory.c','runtime/src/memory.c')) {
            $name=[IO.Path]::GetFileNameWithoutExtension($source)
            $object=Join-Path $Output "$stem-$name.obj"
            & "$LlvmBin/clang.exe" --target=x86_64-pc-windows-msvc -std=c11 -Wall -Wextra -Werror -ffreestanding -fno-builtin -fno-strict-aliasing -fsanitize=undefined -fsanitize-trap=undefined "-O$optimization" "-DNUM_BANK0_GPIOS=$pads" "-I$repo/tests/pico_devices/sdk" "-I$repo/platforms/rp2354/devices/include" "-I$repo/framework/native" "-I$repo/runtime/include" -c "$repo/$source" -o $object
            if ($LASTEXITCODE -ne 0) { throw "Compile failed: $source" }
            $objects+=$object
            & "$LlvmBin/clang.exe" --target=arm-none-eabi -mcpu=cortex-m33 -mthumb -mfloat-abi=softfp -std=c11 -Wall -Wextra -Werror -ffreestanding -fno-builtin -fno-strict-aliasing -fsanitize=undefined -fsanitize-trap=undefined "-O$optimization" "-DNUM_BANK0_GPIOS=$pads" "-I$repo/tests/pico_devices/sdk" "-I$repo/platforms/rp2354/devices/include" "-I$repo/framework/native" "-I$repo/runtime/include" -c "$repo/$source" -o "$Output/$stem-$name.arm.o"
            if ($LASTEXITCODE -ne 0) { throw "ARM compile failed: $source" }
        }
        $dll=Join-Path $Output "$stem.dll"
        & "$LlvmBin/lld-link.exe" /dll /noentry /export:run_pico_device_tests /export:run_pico_async_tests "/out:$dll" @objects
        if ($LASTEXITCODE -ne 0) { throw 'Link failed' }
        & $Python -c 'import ctypes,sys; n=ctypes.CDLL(sys.argv[1]).run_pico_device_tests(); assert n==0, (sys.argv[1],n)' $dll
        if ($LASTEXITCODE -ne 0) { throw 'Adapter contract tests failed' }
        & $Python -c 'import ctypes,sys; n=ctypes.CDLL(sys.argv[1]).run_pico_async_tests(); assert n==0, (sys.argv[1],n)' $dll
        if ($LASTEXITCODE -ne 0) { throw 'Async/DMA contract tests failed' }
        Write-Output "PASS actual adapter + SDK test double: $pads GPIO, O$optimization, UBSan"
        & $Python "$repo/tests/pico_devices/arm_tests.py" $LlvmBin $Output $stem
        if ($LASTEXITCODE -ne 0) { throw 'ARM async/DMA contract tests failed' }
        if ($ManagedOutput) {
            & $Python "$repo/tests/pico_devices/managed_integration.py" $LlvmBin $ManagedOutput $Output $stem
            if ($LASTEXITCODE -ne 0) { throw 'Managed adapter integration failed' }
        }
    }
}
