function Get-HexFileHash([string]$Path) {
    $absolute=[IO.Path]::GetFullPath($Path)
    $sha=[Security.Cryptography.SHA256]::Create()
    try { $hash=[BitConverter]::ToString($sha.ComputeHash([IO.File]::ReadAllBytes($absolute))).Replace('-','').ToLowerInvariant() }
    finally { $sha.Dispose() }
    return [PSCustomObject]@{Path=$absolute;Hash=$hash}
}
function Assert-HexBoardProfile([string]$Directory,[string]$Package) {
    $absolute=[IO.Path]::GetFullPath($Directory)
    $selected=Get-Content "$absolute/board.manifest.json" -Raw | ConvertFrom-Json
    if ($selected.profile.package -ne $Package) { throw 'Board profile and Package disagree' }
    foreach ($file in $selected.files.PSObject.Properties) {
        if ((Get-HexFileHash (Join-Path $absolute $file.Name)).Hash -ne $file.Value) { throw "Generated board file changed: $($file.Name)" }
    }
    return $absolute
}
