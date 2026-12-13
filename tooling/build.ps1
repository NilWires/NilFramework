[CmdletBinding()]
param(
    [string]$BoardProfileDir = '',
    [string]$LlvmBin = $env:NILFRAMEWORK_LLVM_BIN,
    [string]$PicoSdk = $env:PICO_SDK_PATH,
    [string]$ArmToolchain = $env:PICO_TOOLCHAIN_PATH,
    [string]$PicotoolDir = $env:picotool_DIR,
    [string]$Output = "$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\builds\rp2354-debug",
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [string]$Board = 'nilframework_rp2354',
    [ValidateSet('A','B')][string]$Package = 'B',
    [switch]$TestsOnly
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/board-build.ps1"
if ($BoardProfileDir) { $BoardProfileDir=Assert-HexBoardProfile $BoardProfileDir $Package }
$repo = Split-Path $PSScriptRoot -Parent
$env:PATH = [Environment]::GetEnvironmentVariable('Path','Machine') + ';' + [Environment]::GetEnvironmentVariable('Path','User') + ';' + $env:PATH
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (!$dotnet -and (Test-Path "$env:USERPROFILE\.dotnet\dotnet.exe")) { $dotnet = "$env:USERPROFILE\.dotnet\dotnet.exe" }
if (!$dotnet) { throw '.NET SDK 10.0.404 is required' }
if (!$LlvmBin -or !(Test-Path (Join-Path $LlvmBin 'clang.exe'))) { throw 'Set NILFRAMEWORK_LLVM_BIN or -LlvmBin to LLVM 20.1.8 bin' }
$LlvmBin = (Resolve-Path $LlvmBin).Path
$lock = Get-Content "$PSScriptRoot/toolchain-lock.json" -Raw | ConvertFrom-Json
$llvmVersion = (& "$LlvmBin/clang.exe" --version | Out-String)
if ($LASTEXITCODE -ne 0 -or $llvmVersion -notmatch "clang version $([regex]::Escape($lock.llvm.version))\b") {
    throw "Expected LLVM $($lock.llvm.version)"
}
$Output = [IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Force -Path $Output | Out-Null

function Invoke-Checked([string]$Executable, [string[]]$Arguments) {
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Executable exited with $LASTEXITCODE" }
}

Push-Location $repo
try {
    if ($BoardProfileDir -and !$TestsOnly) { Invoke-Checked $dotnet @('build','compiler/NilFramework.Compiler','-c','Release','--nologo') }
    else { Invoke-Checked $dotnet @('build', 'tests/NilFramework.Tests', '-c', 'Release', '--nologo') }
    if ($TestsOnly) {
        Invoke-Checked $dotnet @('tests/NilFramework.Tests/bin/Release/net10.0/NilFramework.Tests.dll', $LlvmBin, $Output)
        return
    }
    if (!$PicoSdk -or !(Test-Path "$PicoSdk/pico_sdk_init.cmake")) { throw 'Set PICO_SDK_PATH or -PicoSdk to Pico SDK 2.2.0' }
    if (!$ArmToolchain -or !(Test-Path "$ArmToolchain/bin/arm-none-eabi-gcc.exe")) { throw 'Set PICO_TOOLCHAIN_PATH or -ArmToolchain to Arm GCC root' }
    $env:PICO_SDK_PATH = (Resolve-Path $PicoSdk).Path
    $env:PICO_TOOLCHAIN_PATH = (Resolve-Path $ArmToolchain).Path
    $sdkCommit = & git -C $env:PICO_SDK_PATH rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $sdkCommit -ne $lock.picoSdkCommit) { throw "Pico SDK must match pinned commit $($lock.picoSdkCommit)" }
    if ($BoardProfileDir) {
        Invoke-Checked $dotnet @('build','samples/BringUp/BringUp.csproj','-c','Release','--nologo',"-p:NilFrameworkBoardDir=$BoardProfileDir","-p:BaseOutputPath=$Output/managed/bin/","-p:BaseIntermediateOutputPath=$Output/managed/obj/")
    }
    $assembly='samples/BringUp/bin/Release/net10.0/BringUp.dll'
    if ($BoardProfileDir) { $assembly="$Output/managed/bin/Release/net10.0/BringUp.dll" }
    $ir = Join-Path $Output 'BringUp.ll'
    $obj = Join-Path $Output 'BringUp.o'
    Invoke-Checked $dotnet @('compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll', $assembly, 'NilFramework.Samples.BringUp.Main', $ir)
    $optimization = if ($Configuration -eq 'Debug') { '-O0' } else { '-O2' }
    Invoke-Checked "$LlvmBin/clang.exe" @('--target=arm-none-eabi', '-mcpu=cortex-m33', '-march=armv8-m.main+fp+dsp', '-mthumb', '-mfloat-abi=softfp', '-Wno-override-module', $optimization, '-c', $ir, '-o', $obj)
    $cmakeOutput = Join-Path $Output 'firmware'
    $packageA = if ($Package -eq 'A') { 1 } else { 0 }
    $cmakeArgs = @('-S', "$repo/platforms/rp2354", '-B', $cmakeOutput, '-G', 'Ninja', "-DCMAKE_BUILD_TYPE=$Configuration", "-DPICO_BOARD=$Board", "-DPICO_RP2350A=$packageA", "-DNILFRAMEWORK_OBJECT=$($obj.Replace('\','/'))")
    $cmakeArgs += "-DNILFRAMEWORK_BOARD_DIR=$BoardProfileDir"
    if ($PicotoolDir) { $cmakeArgs += "-Dpicotool_DIR=$($PicotoolDir.Replace('\','/'))" }
    Invoke-Checked 'cmake' $cmakeArgs
    Invoke-Checked 'cmake' @('--build', $cmakeOutput)
    $elf = "$cmakeOutput/nilframework_bringup.elf"
    Invoke-Checked 'python' @("$repo/tooling/bind-debug-map.py",'--map',"$Output/BringUp.nilframework.json",'--elf',$elf,'--output',"$cmakeOutput/nilframework_bringup.nilframework.json")
    $sizes = & "$ArmToolchain/bin/arm-none-eabi-size.exe" -A $elf
    if ($LASTEXITCODE -ne 0) { throw 'Cannot read ELF section sizes' }
    $sizes | Write-Output
    $sections = @{}
    foreach ($line in $sizes) {
        if ($line -match '^\s*(\.\S+)\s+(\d+)\s+\d+\s*$') { $sections[$Matches[1]] = [long]$Matches[2] }
    }
    $symbols = & "$ArmToolchain/bin/arm-none-eabi-nm.exe" $elf
    if ($LASTEXITCODE -ne 0) { throw 'Cannot read ELF symbols' }
    $flash = @{}
    foreach ($line in $symbols) {
        if ($line -match '^([0-9a-fA-F]+)\s+\S\s+(__flash_binary_start|__flash_binary_end)$') { $flash[$Matches[2]] = [Convert]::ToInt64($Matches[1],16) }
    }
    if ($flash.Count -ne 2) { throw 'Missing Flash bounds in linked firmware' }
    $hash = Get-HexFileHash "$cmakeOutput/nilframework_bringup.uf2"
    $staticRam = 0L
    foreach ($section in @('.ram_vector_table','.uninitialized_data','.data','.tdata','.tbss','.bss','.scratch_x','.scratch_y')) { $staticRam += $sections[$section] }
    [ordered]@{
        profile = 'M1: no managed objects or GC'
        board = $Board
        package = $Package
        configuration = $Configuration
        flashImageBytes = $flash['__flash_binary_end'] - $flash['__flash_binary_start']
        staticRamSectionBytes = $staticRam
        heapSectionReservationBytes = $sections['.heap']
        stackDummySectionBytes = $sections['.stack_dummy']
        note = 'Reservations are not measured peak stack/heap use. Debug sections are host-only.'
        uf2Sha256 = $hash.Hash.ToLowerInvariant()
        inputAssemblySha256 = (Get-HexFileHash $assembly).Hash.ToLowerInvariant()
        toolchain = $lock
        hardwareValidated = $false
    } | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $Output 'build-report.json') -Encoding utf8
    Write-Output "UF2: $($hash.Path)"
    Write-Output "SHA256: $($hash.Hash)"
    Write-Output 'Built only. Flashing and physical debug validation have not been performed.'
} finally { Pop-Location }
