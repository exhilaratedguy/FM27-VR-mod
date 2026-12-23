<#
Packs the files in dist\ into release\FM27VR-<version>.zip, ready to upload.
The zip has the same folders as the game, so people only move its BepInEx folder into the game folder.
Run build.ps1 first if the source changed.
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$version = ([xml](Get-Content "$PSScriptRoot\src\Directory.Build.props" -Raw)).SelectSingleNode('//Version').InnerText
$files = 'dist\FM27VR.dll', 'dist\FM27VR.Core.dll', 'dist\openxr_loader.dll', 'LICENSE', 'THIRD_PARTY_NOTICES.md'

New-Item -ItemType Directory -Force "$PSScriptRoot\release" | Out-Null
$zip = "$PSScriptRoot\release\FM27VR-$version.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
$archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
try {
    foreach ($f in $files) {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, "$PSScriptRoot\$f", "BepInEx/plugins/FM27VR/$(Split-Path $f -Leaf)", 'Optimal')
    }
}
finally { $archive.Dispose() }
Write-Host "$zip  $([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB"
Write-Host "SHA256 $((Get-FileHash $zip -Algorithm SHA256).Hash)"
