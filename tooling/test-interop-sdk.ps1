[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Output,
    [string]$LlvmBin=$env:NILFRAMEWORK_LLVM_BIN,
    [string]$ArmToolchain=$env:PICO_TOOLCHAIN_PATH,
    [string]$Python='python',
    [string]$Dotnet='dotnet',
    [string]$Gdb='',
    [switch]$Soak
)
$ErrorActionPreference='Stop'
$env:PYTHONUTF8='1'
$repo=Split-Path $PSScriptRoot -Parent
New-Item -ItemType Directory -Force -Path $Output | Out-Null
& $Dotnet build "$repo/compiler/NilFramework.Compiler" -c Release --nologo
if($LASTEXITCODE -ne 0){throw 'Compiler build failed'}
foreach($name in @('library-interop','native-workflow','callback-queue')) {
    & $Python "$PSScriptRoot/test-$name.py" --output "$Output/$name" --dotnet $Dotnet --llvm-bin $LlvmBin --arm-toolchain $ArmToolchain
    if($LASTEXITCODE -ne 0){throw "$name failed"}
}
& $Python "$PSScriptRoot/test-callback-queue.py" --sanitize --output "$Output/queue-sanitized" --dotnet $Dotnet --llvm-bin $LlvmBin --arm-toolchain $ArmToolchain
if($LASTEXITCODE -ne 0){throw 'Queue UBSan failed'}
if($Gdb) {
    & $Python "$PSScriptRoot/test-marshalling-debug.py" --library-example --output "$Output/library-debug" --assembly "$Output/library-interop/managed/bin/App/debug/App.dll" --dotnet $Dotnet --llvm-bin $LlvmBin --arm-toolchain $ArmToolchain --gdb $Gdb
    if($LASTEXITCODE -ne 0){throw 'Cross-library debugger failed'}
}
if($Soak) {
    & $Python "$PSScriptRoot/test-interop-soak.py" --output "$Output/soak" --stack-image "$Output/native-workflow/model-arm-Debug/LibraryInterop.arm.elf" --dotnet $Dotnet --llvm-bin $LlvmBin --arm-toolchain $ArmToolchain
    if($LASTEXITCODE -ne 0){throw 'Interop soak failed'}
}
Write-Output 'PASS library/native SDK/queued callbacks on CPU models. No board accessed.'
