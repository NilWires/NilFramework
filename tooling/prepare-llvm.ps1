[CmdletBinding()]
param([string]$Root = "$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})")
$ErrorActionPreference = 'Stop'
$lock = Get-Content "$PSScriptRoot/toolchain-lock.json" -Raw | ConvertFrom-Json
$downloads = Join-Path $Root 'downloads'
$tools = Join-Path $Root 'tools'
New-Item -ItemType Directory -Force -Path $downloads,$tools | Out-Null
$archive = Join-Path $downloads "llvm-$($lock.llvm.version).tar.xz"
if (!(Test-Path $archive)) { Invoke-WebRequest $lock.llvm.url -OutFile $archive }
if ((Get-FileHash $archive -Algorithm SHA256).Hash.ToLowerInvariant() -ne $lock.llvm.archiveSha256) {
    throw "LLVM archive hash mismatch: $archive. Existing file has been left intact."
}
$prefix = "clang+llvm-$($lock.llvm.version)-x86_64-pc-windows-msvc"
$clang = Join-Path $tools "$prefix/bin/clang.exe"
if (!(Test-Path $clang)) {
    & tar -xf $archive -C $tools "$prefix/bin" "$prefix/lib/clang"
    if ($LASTEXITCODE -ne 0) { throw 'LLVM extraction failed' }
}
& $clang --version
if ($LASTEXITCODE -ne 0) { throw 'LLVM cannot run' }
Write-Output "NILFRAMEWORK_LLVM_BIN=$(Split-Path $clang)"
