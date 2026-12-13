[CmdletBinding()]
param(
    [string]$BoardProfileDir='',
    [string]$AppConfigFile='',
    [string]$LlvmBin=$env:NILFRAMEWORK_LLVM_BIN,
    [string]$PicoSdk=$env:PICO_SDK_PATH,
    [string]$ArmToolchain=$env:PICO_TOOLCHAIN_PATH,
    [string]$PicotoolDir=$env:picotool_DIR,
    [string]$Ninja=(Get-Command ninja -ErrorAction SilentlyContinue).Source,
    [string]$Output="$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\builds\devices-demo-release",
    [ValidateSet('Debug','Release')][string]$Configuration='Release',
    [ValidateSet('Size','Speed')][string]$AotOptimization='Size',
    [ValidateSet('A','B')][string]$Package='B',
    [switch]$UsbStdio,
    [ValidateRange(1024,131072)][int]$ManagedHeapBytes=8192,
    [ValidateSet(0,4096,8192)][int]$StackBytes=0
)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/board-build.ps1"
if ($BoardProfileDir) { $BoardProfileDir=Assert-HexBoardProfile $BoardProfileDir $Package }
$repo=Split-Path $PSScriptRoot -Parent
$dotnet=(Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (!$dotnet) { $dotnet="$env:USERPROFILE/.dotnet/dotnet.exe" }
$lock=Get-Content "$PSScriptRoot/toolchain-lock.json" -Raw | ConvertFrom-Json
if ($StackBytes -eq 0) { $StackBytes=if ($Configuration -eq 'Debug') { 8192 } else { 4096 } }
if ($Configuration -eq 'Debug' -and $StackBytes -lt 8192) { throw 'DevicesDemo Debug needs the 8192-byte stack profile; emulated entry exceeds 4096 bytes' }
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
    $sampleArgs=@('build','samples/DevicesDemo/DevicesDemo.csproj','-c',$Configuration,'--nologo')
    if ($BoardProfileDir) { $sampleArgs+=@("-p:NilFrameworkBoardDir=$BoardProfileDir","-p:BaseOutputPath=$Output/managed/bin/","-p:BaseIntermediateOutputPath=$Output/managed/obj/") }
    if ($AppConfigFile) { $sampleArgs+="-p:NilFrameworkAppConfig=$AppConfigFile" }
    Invoke-Checked $dotnet $sampleArgs
    $assembly="$repo/samples/DevicesDemo/bin/$Configuration/net10.0/DevicesDemo.dll"
    if ($BoardProfileDir) { $assembly="$Output/managed/bin/$Configuration/net10.0/DevicesDemo.dll" }
    $ir=Join-Path $Output 'DevicesDemo.ll'; $obj=Join-Path $Output 'DevicesDemo.o'
    Invoke-Checked $dotnet @("$repo/compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll",$assembly,'NilFramework.Samples.DevicesDemo.Program.Main',$ir,'--objects=arm32')
    $optimization=if ($Configuration -eq 'Debug') { '-O0' } elseif ($AotOptimization -eq 'Size') { '-Oz' } else { '-O2' }
    Invoke-Checked "$LlvmBin/clang.exe" @('--target=arm-none-eabi','-mcpu=cortex-m33','-march=armv8-m.main+fp+dsp','-mthumb','-mfloat-abi=softfp','-Wno-override-module','-fstack-usage',$optimization,'-c',$ir,'-o',$obj)
    $env:PICO_SDK_PATH=(Resolve-Path $PicoSdk).Path
    $env:PICO_TOOLCHAIN_PATH=(Resolve-Path $ArmToolchain).Path
    $packageA=if ($Package -eq 'A') { 1 } else { 0 }
    $usb=if ($UsbStdio) { 'ON' } else { 'OFF' }
    $firmware=Join-Path $Output 'firmware'
    $cmake=@('-S',"$repo/platforms/rp2354",'-B',$firmware,'-G','Ninja',"-DCMAKE_MAKE_PROGRAM=$Ninja","-DCMAKE_BUILD_TYPE=$Configuration",'-DPICO_BOARD=nilframework_rp2354',"-DPICO_RP2350A=$packageA",'-DNILFRAMEWORK_DEVICES_DEMO=ON','-DNILFRAMEWORK_ADAPTERS_ONLY=OFF',"-DNILFRAMEWORK_OBJECT=$obj","-DNILFRAMEWORK_DEMO_USB=$usb","-DNILFRAMEWORK_DEMO_HEAP_BYTES=$ManagedHeapBytes","-DNILFRAMEWORK_DEMO_STACK_BYTES=$StackBytes")
    $cmake += "-DNILFRAMEWORK_BOARD_DIR=$BoardProfileDir"
    if ($PicotoolDir) { $cmake+="-Dpicotool_DIR=$PicotoolDir" }
    Invoke-Checked 'cmake' $cmake
    Invoke-Checked 'cmake' @('--build',$firmware,'--target','nilframework_devices_demo')
    Invoke-Checked 'python' @("$repo/tooling/bind-debug-map.py",'--map',"$Output/DevicesDemo.nilframework.json",'--elf',"$firmware/nilframework_devices_demo.elf",'--output',"$firmware/nilframework_devices_demo.nilframework.json")
    Invoke-Checked 'python' @("$repo/tooling/measure-firmware.py","$ArmToolchain/bin",$firmware,$obj,$assembly,$Configuration,$Package,$usb,"$Output/build-report.json")
    Write-Output 'Build only. No firmware has been executed on hardware or flashed.'
} finally {
    Pop-Location
    $env:PICO_SDK_PATH=$savedSdk; $env:PICO_TOOLCHAIN_PATH=$savedToolchain
}
