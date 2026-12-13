[CmdletBinding()]
param(
 [ValidateSet('all','rp2354','stm32','esp32')][string]$Target='all',
 [ValidateSet('esp32c3','esp32c6')][string]$EspChip='esp32c3',
 [string]$Output="$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\builds\target-devices-optimized",
 [ValidateRange(2048,1048576)][int]$HeapBytes=4096,
 [string]$Tools="$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\tools",
 [string]$EspIdf=$env:IDF_PATH
)
$ErrorActionPreference='Stop'
if($Target -eq 'all' -or $Target -eq 'rp2354'){
 & "$PSScriptRoot/build-devices-demo.ps1" -Output "$Output/rp2354" -ManagedHeapBytes $HeapBytes -Configuration Release -Package B -AotOptimization Size -LlvmBin "$Tools/clang+llvm-20.1.8-x86_64-pc-windows-msvc/bin" -PicoSdk "$env:USERPROFILE/.pico-sdk/sdk/2.2.0" -ArmToolchain "$env:USERPROFILE/.pico-sdk/toolchain/14_2_Rel1" -PicotoolDir "$env:USERPROFILE/.pico-sdk/picotool/2.2.0-a4/picotool" -Ninja "$env:USERPROFILE/.pico-sdk/ninja/v1.12.1/ninja.exe"
 if($Target -eq 'rp2354'){return}
}
& python "$PSScriptRoot/build-target-devices.py" --heap-bytes $HeapBytes --esp-chip $EspChip --target $Target --output $Output --llvm-bin "$Tools/clang+llvm-20.1.8-x86_64-pc-windows-msvc/bin" --dotnet "$env:USERPROFILE/.dotnet/dotnet.exe" --arm-toolchain "$env:USERPROFILE/.pico-sdk/toolchain/14_2_Rel1" --stm32-hal "$Tools/stm32f4-hal-v1.8.3" --cmsis-core "$Tools/CMSIS_5" --cmsis-device "$Tools/cmsis-device-f4" --esp-idf $EspIdf --idf-python "$env:USERPROFILE/.espressif/python_env/idf6.1_py3.13_env/Scripts/python.exe" --idf-tools "$env:USERPROFILE/.espressif/tools"
if($LASTEXITCODE -ne 0){throw 'Target firmware build failed; inspect output logs'}
