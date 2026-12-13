[CmdletBinding()]
param(
    [string]$BoardProfileDir='',
    [ValidateSet('RuntimeSmoke','UartHardwareLoopback','GpioIrqLoopback','GpioBlink','SpiLoopback','SpiDmaLoopback','SpiDmaRecovery','MixedUsbDebug')][string]$Sample='RuntimeSmoke',
    [string]$LlvmBin=$env:NILFRAMEWORK_LLVM_BIN,
    [string]$PicoSdk=$env:PICO_SDK_PATH,
    [string]$ArmToolchain=$env:PICO_TOOLCHAIN_PATH,
    [string]$PicotoolDir=$env:picotool_DIR,
    [string]$Ninja=(Get-Command ninja -ErrorAction SilentlyContinue).Source,
    [string]$Output="$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\builds\runtime-smoke-debug",
    [ValidateSet('Debug','Release')][string]$Configuration='Debug',
    [switch]$OptimizeManaged,
    [switch]$UsbDebug,
    [ValidateSet('A','B')][string]$Package='B',
    [ValidateRange(1024,131072)][int]$ManagedHeapBytes=16384,
    [ValidateSet(0,4096,8192)][int]$StackBytes=0
)
$ErrorActionPreference='Stop'
if ($UsbDebug -and ($Configuration -ne 'Debug' -or $OptimizeManaged)) { throw 'USB agent requires unoptimized Debug configuration' }
if ($UsbDebug -and $Sample -notin @('RuntimeSmoke','MixedUsbDebug')) { throw 'USB debug requires RuntimeSmoke or MixedUsbDebug' }
if ($Sample -eq 'MixedUsbDebug' -and (!$UsbDebug -or !$BoardProfileDir)) { throw 'MixedUsbDebug requires -UsbDebug and -BoardProfileDir' }
. "$PSScriptRoot/board-build.ps1"
if ($BoardProfileDir) { $BoardProfileDir=Assert-HexBoardProfile $BoardProfileDir $Package }
$repo=Split-Path $PSScriptRoot -Parent
$dotnet=(Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (!$dotnet) { $dotnet="$env:USERPROFILE/.dotnet/dotnet.exe" }
$lock=Get-Content "$PSScriptRoot/toolchain-lock.json" -Raw | ConvertFrom-Json
if ($StackBytes -eq 0) { $StackBytes=if ($Configuration -eq 'Debug') { 8192 } else { 4096 } }
if ($Configuration -eq 'Debug' -and $StackBytes -lt 8192) { throw 'RuntimeSmoke Debug needs the 8192-byte stack profile; emulated entry exceeds 4096 bytes' }
foreach ($path in @("$LlvmBin/clang.exe","$ArmToolchain/bin/arm-none-eabi-gcc.exe","$PicoSdk/pico_sdk_init.cmake",$Ninja)) {
    if (!$path -or !(Test-Path $path)) { throw "Missing tool/path: $path" }
}
$version=& "$LlvmBin/clang.exe" --version
if ($LASTEXITCODE -ne 0 -or ($version -join ' ') -notmatch "clang version $([regex]::Escape($lock.llvm.version))\b") { throw 'LLVM version mismatch' }
$sdkCommit=& git -C $PicoSdk rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or $sdkCommit -ne $lock.picoSdkCommit) { throw 'Pico SDK commit mismatch' }
$gccVersion=& "$ArmToolchain/bin/arm-none-eabi-gcc.exe" -dumpfullversion
if ($LASTEXITCODE -ne 0 -or $gccVersion -ne '14.2.1') { throw 'Arm GCC version mismatch' }
$Output=[IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Force -Path $Output | Out-Null
function Invoke-Checked([string]$Executable,[string[]]$Arguments) {
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Executable failed with $LASTEXITCODE" }
}
$savedSdk=$env:PICO_SDK_PATH; $savedToolchain=$env:PICO_TOOLCHAIN_PATH
Push-Location $repo
try {
    if ($BoardProfileDir) { Invoke-Checked $dotnet @('build','compiler/NilFramework.Compiler','-c','Release','--nologo') }
    else { Invoke-Checked $dotnet @('build','NilFramework.slnx','-c','Release','--nologo') }
    $sampleArgs=@('build',"samples/$Sample/$Sample.csproj",'-c',$Configuration,'--nologo')
    if ($BoardProfileDir) { $sampleArgs+=@("-p:NilFrameworkBoardDir=$BoardProfileDir","-p:BaseOutputPath=$Output/managed/bin/","-p:BaseIntermediateOutputPath=$Output/managed/obj/") }
    Invoke-Checked $dotnet $sampleArgs
    $assembly="$repo/samples/$Sample/bin/$Configuration/net10.0/$Sample.dll"
    if ($BoardProfileDir) { $assembly="$Output/managed/bin/$Configuration/net10.0/$Sample.dll" }
    $ir=Join-Path $Output "$Sample.ll"; $obj=Join-Path $Output "$Sample.o"
    $aotArgs=@("$repo/compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll",$assembly,"NilFramework.Samples.$Sample.Program.Main",$ir,'--objects=arm32')
    if ($OptimizeManaged) { $aotArgs+='--optimize' }
    if ($UsbDebug) { $aotArgs+='--usb-debug' }
    Invoke-Checked $dotnet $aotArgs
    if ($OptimizeManaged) {
        $linked=Join-Path $Output "$Sample.optimized.ll"
        Invoke-Checked 'python' @("$repo/tooling/inline-runtime.py",'--input',$ir,'--output',$linked,'--llvm-bin',$LlvmBin,'--profile','arm32')
        $ir=$linked
    }
    $optimization=if ($Configuration -eq 'Release') { '-O2' } else { '-O0' }
    Invoke-Checked "$LlvmBin/clang.exe" @('--target=arm-none-eabi','-mcpu=cortex-m33','-march=armv8-m.main+fp+dsp','-mthumb','-mfloat-abi=softfp','-Wno-override-module','-fstack-usage',$optimization,'-c',$ir,'-o',$obj)
    $benchObject=''
    if ($Sample -eq 'SpiDmaRecovery') {
        $benchObject=Join-Path $Output 'benchmark-clang.o'
        Invoke-Checked "$LlvmBin/clang.exe" @('--target=arm-none-eabi','-mcpu=cortex-m33','-march=armv8-m.main+fp+dsp','-mthumb','-mfloat-abi=softfp','-fshort-enums','-O2','-DBENCH_COMPUTE=hex_bench_compute_clang','-DBENCH_GPIO=hex_bench_gpio_clang','-c',"$repo/platforms/rp2354/spi_dma_recovery/compute.c",'-o',$benchObject)
    }
    $env:PICO_SDK_PATH=(Resolve-Path $PicoSdk).Path
    $env:PICO_TOOLCHAIN_PATH=(Resolve-Path $ArmToolchain).Path
    $packageA=if ($Package -eq 'A') { 1 } else { 0 }
    $usb='ON'
    $firmware=Join-Path $Output 'firmware'
    $cmake=@('-S',"$repo/platforms/rp2354",'-B',$firmware,'-G','Ninja',"-DCMAKE_MAKE_PROGRAM=$Ninja","-DCMAKE_BUILD_TYPE=$Configuration",'-DPICO_BOARD=nilframework_rp2354',"-DPICO_RP2350A=$packageA",'-DNILFRAMEWORK_RUNTIME_SMOKE=ON','-DNILFRAMEWORK_ADAPTERS_ONLY=OFF',"-DNILFRAMEWORK_OBJECT=$obj","-DNILFRAMEWORK_DEMO_USB=$usb","-DNILFRAMEWORK_DEMO_HEAP_BYTES=$ManagedHeapBytes","-DNILFRAMEWORK_DEMO_STACK_BYTES=$StackBytes")
    $cmake += "-DNILFRAMEWORK_BOARD_DIR=$BoardProfileDir"
    $cmake += "-DNILFRAMEWORK_BENCH_OBJECT=$benchObject"
    $cmake+='-DNILFRAMEWORK_DEVICES_DEMO=OFF'
    $cmake+="-DNILFRAMEWORK_MIXED_USB_DEBUG=$(if ($Sample -eq 'MixedUsbDebug') { 'ON' } else { 'OFF' })"
    $cmake+="-DNILFRAMEWORK_USB_DEBUG=$(if ($UsbDebug) { 'ON' } else { 'OFF' })"
    foreach ($selection in @(@('RuntimeSmoke','NILFRAMEWORK_RUNTIME_SMOKE'),@('UartHardwareLoopback','NILFRAMEWORK_UART_LOOPBACK'),@('GpioIrqLoopback','NILFRAMEWORK_GPIO_IRQ_LOOPBACK'),@('GpioBlink','NILFRAMEWORK_GPIO_BLINK'),@('SpiLoopback','NILFRAMEWORK_SPI_LOOPBACK'),@('SpiDmaLoopback','NILFRAMEWORK_SPI_DMA_LOOPBACK'),@('SpiDmaRecovery','NILFRAMEWORK_SPI_DMA_RECOVERY'))) {
        $enabled=if (($Sample -eq $selection[0] -or ($Sample -eq 'MixedUsbDebug' -and $selection[0] -eq 'RuntimeSmoke'))) { 'ON' } else { 'OFF' }
        $cmake+="-D$($selection[1])=$enabled"
    }
    if ($PicotoolDir) { $cmake+="-Dpicotool_DIR=$PicotoolDir" }
    Invoke-Checked 'cmake' $cmake
    $target=@{UartHardwareLoopback='nilframework_uart_loopback';GpioIrqLoopback='nilframework_gpio_irq_loopback';MixedUsbDebug='nilframework_mixed_usb_debug';RuntimeSmoke='nilframework_runtime_smoke';GpioBlink='nilframework_gpio_blink';SpiLoopback='nilframework_spi_loopback';SpiDmaLoopback='nilframework_spi_dma_loopback';SpiDmaRecovery='nilframework_spi_dma_recovery'}[$Sample]
    Invoke-Checked 'cmake' @('--build',$firmware,'--target',$target)
    Invoke-Checked 'python' @("$repo/tooling/bind-debug-map.py",'--map',"$Output/$Sample.nilframework.json",'--elf',"$firmware/$target.elf",'--output',"$firmware/$target.nilframework.json")
    Invoke-Checked 'python' @("$repo/tooling/measure-smoke.py","$ArmToolchain/bin",$firmware,$Configuration,$Package,"$Output/build-report.json",$target)
    Write-Output 'Build only. No firmware has been executed on hardware or flashed.'
} finally {
    Pop-Location
    $env:PICO_SDK_PATH=$savedSdk; $env:PICO_TOOLCHAIN_PATH=$savedToolchain
}
