param([ValidateSet("before","after")]$Stage="after")
$ErrorActionPreference="Stop"
$paths=@('C:\Program Files (x86)\Steam\config',"$env:LOCALAPPDATA\openvr",'C:\Program Files\PICO Connect')
$dir="$PSScriptRoot\state"
New-Item $dir -ItemType Directory -Force | Out-Null
$out="$dir\$Stage.sha256"
if ($Stage -eq 'before' -and (Test-Path $out)) {throw 'Baseline already exists. Archive it before taking a new baseline.'}
$lines=Get-ChildItem -LiteralPath $paths -File -Force -Recurse | Sort-Object FullName | ForEach-Object {
    "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash)  $($_.FullName)"
}
$lines | Set-Content -Encoding UTF8 $out
Write-Output "$($lines.Count) files, manifest SHA256 $((Get-FileHash $out).Hash)"
if ($Stage -eq "after"){
    $diff=Compare-Object (Get-Content "$dir\before.sha256") $lines
    if ($diff) {$diff | Format-List;throw 'Real files differ'}
    "All real files match"
}
