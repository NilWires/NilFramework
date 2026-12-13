[CmdletBinding()]
param(
    [string]$LlvmBin = $env:NILFRAMEWORK_LLVM_BIN,
    [string]$Python = "$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\tools\validation-python\Scripts\python.exe",
    [string]$Output = "$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\builds\m2-tests"
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
if (!(Test-Path -LiteralPath $Python)) { throw 'Provide -Python with unicorn==2.1.4 installed' }
& $Python -c "import unicorn; assert unicorn.__version__ == '2.1.4', unicorn.__version__"
if ($LASTEXITCODE -ne 0) { throw 'Python validation requires unicorn==2.1.4' }
New-Item -ItemType Directory -Force -Path $Output | Out-Null
& "$PSScriptRoot/build.ps1" -TestsOnly -LlvmBin $LlvmBin -Output $Output | Tee-Object "$Output/host-tests.log"
foreach ($script in @('arm_execution.py','runtime_execution.py','object_execution.py')) {
    & $Python -u "$repo/tests/$script" $LlvmBin $Output | Tee-Object "$Output/$script.log"
    if ($LASTEXITCODE -ne 0) { throw "$script failed: $LASTEXITCODE" }
}
$managedTestFlags=@{}
if($env:NILFRAMEWORK_TEST_OPTIMIZE -eq '1') { $managedTestFlags.OptimizeManaged=$true }
& "$PSScriptRoot/test-pico-devices.ps1" -LlvmBin $LlvmBin -Python $Python -Output "$Output/pico-devices" -ManagedOutput $Output @managedTestFlags
if ($env:NILFRAMEWORK_TEST_OPTIMIZE -eq '1') {
    # Compile the actual C accessor too, then stress temporary owners and faults.
    $optimizationDotnet=(Get-Command dotnet -ErrorAction SilentlyContinue).Source
    if (!$optimizationDotnet) { $optimizationDotnet="$env:USERPROFILE/.dotnet/dotnet.exe" }
    & $Python "$PSScriptRoot/test-managed-optimization.py" --output "$Output/optimization-safety" --llvm-bin $LlvmBin --runtime-objects $Output --dotnet $optimizationDotnet
    if ($LASTEXITCODE -ne 0) { throw "Managed optimization safety failed: $LASTEXITCODE" }
}
Write-Output 'PASS host + scalar ARM + runtime ARM + object ARM + Pico adapter contracts. No physical board required.'
