[CmdletBinding()]
param(
    [string]$LlvmBin=$env:NILFRAMEWORK_LLVM_BIN,
    [string]$Python='python',
    [string]$Output="$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\builds\compatibility-probes",
    [string]$Manifest
)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
if (!$Manifest) { $Manifest="$repo/tests/compatibility/libraries.lock.json" }
$Manifest=[IO.Path]::GetFullPath($Manifest)
if (!$LlvmBin -or !(Test-Path "$LlvmBin/clang.exe")) { throw 'Provide -LlvmBin pointing to LLVM bin' }
$dotnet=(Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (!$dotnet) { $dotnet="$env:USERPROFILE/.dotnet/dotnet.exe" }
$Output=[IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$inputs=Join-Path $Output 'upstream'
& $Python "$repo/tooling/prepare-compatibility-libraries.py" --output $inputs --manifest $Manifest
if ($LASTEXITCODE -ne 0) { throw 'Pinned source preparation failed' }
& $dotnet build "$repo/compiler/NilFramework.Compiler/NilFramework.Compiler.csproj" -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw 'Compiler build failed' }
$lock=Get-Content $Manifest -Raw | ConvertFrom-Json
$reports=@()
foreach ($fixture in $lock.fixtures) {
    $dir=Join-Path $Output $fixture.id
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $items=@()
    foreach ($source in $fixture.sources) {
        $path=Join-Path (Join-Path $inputs $fixture.repositoryId) $source
        $items+="<Compile Include=`"$([Security.SecurityElement]::Escape($path))`" />"
    }
    $import=''
    if ($fixture.profile -eq 'nanoframework') {
        $harness=if ($fixture.PSObject.Properties.Name -contains 'harness') { $fixture.harness } elseif ($fixture.id -eq 'nf-at24c32') { 'At24Probe.cs' } else { 'McpProbe.cs' }
        if ($harness) { $items+="<Compile Include=`"$([Security.SecurityElement]::Escape("$repo/tests/compatibility/$harness"))`" />" }
        $import="<Import Project=`"$([Security.SecurityElement]::Escape("$repo/framework/compatibility/nanoframework/NilFramework.nanoFramework.props"))`" />"
    }
    $outputType=if ($fixture.outputType) { $fixture.outputType } else { 'Library' }
    if ($outputType -notin @('Library','Exe')) { throw 'Unsupported outputType in probe manifest' }
    $project="<Project Sdk=`"Microsoft.NET.Sdk`"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>$outputType</OutputType><EnableDefaultCompileItems>false</EnableDefaultCompileItems><ImplicitUsings>disable</ImplicitUsings><Nullable>enable</Nullable><Optimize>false</Optimize></PropertyGroup><ItemGroup>$($items -join '')</ItemGroup>$import</Project>"
    [IO.File]::WriteAllText("$dir/Probe.csproj",$project,[Text.UTF8Encoding]::new($false))
    & $dotnet build "$dir/Probe.csproj" -c Release --nologo *> "$dir/csharp.log"
    $csharp=$LASTEXITCODE
    $stage='blocked-csharp'; $diagnostic=''; $armObject=$false
    if ($csharp -eq 0 -and $fixture.entry) {
        & $dotnet "$repo/compiler/NilFramework.Compiler/bin/Release/net10.0/NilFramework.Compiler.dll" "$dir/bin/Release/net10.0/Probe.dll" $fixture.entry "$dir/Probe.ll" --objects=arm32 *> "$dir/aot.log"
        if ($LASTEXITCODE -eq 0) {
            $stage='aot-compile'
            & "$LlvmBin/clang.exe" --target=arm-none-eabi -mcpu=cortex-m33 -mthumb -mfloat-abi=softfp -Wno-override-module -O2 -c "$dir/Probe.ll" -o "$dir/Probe.o" *> "$dir/clang.log"
            if ($LASTEXITCODE -ne 0) { throw "ARM emission failed: $dir/clang.log" }
            $armObject=$true
        } else { $stage='blocked-aot'; $diagnostic=(Get-Content "$dir/aot.log" | Where-Object { $_ -match 'HA0001' }) -join ' ' }
    } elseif ($csharp -eq 0) { $stage='csharp-compile' }
    else { $diagnostic=(Get-Content "$dir/csharp.log" | Where-Object { $_ -match 'error CS' } | Select-Object -First 2) -join ' ' }
    $reports+=[ordered]@{ id=$fixture.id;stage=$stage;armObjectEmitted=$armObject;execution='not-run';hardwareValidated=$false;diagnostic=$diagnostic }
    Write-Output "$($fixture.id): $stage"
    if ($stage -ne $fixture.expectedCurrentGate) { throw "Baseline changed for $($fixture.id): expected $($fixture.expectedCurrentGate), got $stage; review the matrix" }
}
$reports | ConvertTo-Json -Depth 5 | Set-Content "$Output/probe-report.json" -Encoding utf8
Write-Output 'Compile probes only. No upstream driver has been certified or executed on hardware.'
$global:LASTEXITCODE=0 # Expected negative probes must not masquerade as script failure.
