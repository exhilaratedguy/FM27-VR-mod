<#
Builds the mod into dist\. Needs the .NET SDK (8 or newer) and a game folder in which BepInEx has run once,
because the mod is compiled against the libraries BepInEx generates from your own copy of the game.
#>
param([string]$GameDir = 'C:\Program Files (x86)\Steam\steamapps\common\Football Manager 27', [string]$Out = "$PSScriptRoot\dist")
$ErrorActionPreference = 'Stop'
if (!(Test-Path "$GameDir\BepInEx\interop\FM.Match.dll")) { throw 'Start the game once with BepInEx installed, then build.' }
$tmp = Join-Path ([IO.Path]::GetTempPath()) "fm27vr-build-$PID"
New-Item -ItemType Directory -Force $Out, $tmp | Out-Null
try {
    foreach ($p in 'Loader', 'Core') {
        dotnet build "$PSScriptRoot\src\$p\$p.csproj" -c Release -o "$tmp\$p" "-p:GameDir=$GameDir" -v q --nologo
        if ($LASTEXITCODE) { throw "Building $p failed" }
    }
    Copy-Item "$tmp\Loader\FM27VR.dll", "$tmp\Core\FM27VR.Core.dll" $Out -Force
}
finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
Get-ChildItem $Out -Filter *.dll | Format-Table Name, Length, LastWriteTime
