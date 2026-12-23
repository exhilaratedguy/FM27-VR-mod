$ErrorActionPreference="Stop"
Set-Location $PSScriptRoot
function Get-Dependency($Url, $File) {
    curl.exe -fsSL --retry 3 $Url -o $File
    if ($LASTEXITCODE) {throw "Download failed $Url"}
}
New-Item .toolchain -ItemType Directory -Force | Out-Null
Push-Location .toolchain
try {
    if (!(Test-Path zig-x86_64-windows-0.14.1\zig.exe)) {
        Get-Dependency https://ziglang.org/download/index.json index.json
        $z=(Get-Content index.json -Raw|ConvertFrom-Json).'0.14.1'.'x86_64-windows'
        Get-Dependency $z.tarball zig.zip
        if ((Get-FileHash zig.zip).Hash -ne $z.shasum){throw 'bad Zig hash'}
        tar.exe -xf zig.zip
        if ($LASTEXITCODE){throw 'Zig extraction failed'}
    }
    $raw='https://raw.githubusercontent.com'
    foreach($f in 'src/vrcore/vrpathregistry_public.cpp','src/vrcore/vrpathregistry_public.h','headers/openvr_driver.h','headers/openvr.h','bin/win64/openvr_api.dll','lib/win64/openvr_api.lib','LICENSE'){
        Get-Dependency "$raw/ValveSoftware/openvr/89a78f2224fae83a99334ee87609be92daed17f1/$f" (Split-Path $f -Leaf)
    }
    foreach($f in 'openxr.h','openxr_platform.h','openxr_platform_defines.h'){
        Get-Dependency "$raw/KhronosGroup/OpenXR-SDK/24a1f2b92d212501a2b1b8d30ffd53abf55fcfa8/include/openxr/$f" $f
    }
    foreach($f in 'cJSON.h','cJSON.c'){Get-Dependency "$raw/DaveGamble/cJSON/v1.7.18/$f" $f}
    Get-Dependency "$raw/nothings/stb/21866938dc8288aec83f31bb02e655a0d3847cd7/stb_image_write.h" stb_image_write.h
    Get-Dependency https://api.nuget.org/v3-flatcontainer/openxr.loader/1.0.10.2/openxr.loader.1.0.10.2.nupkg xr.zip
    tar.exe -xf xr.zip native/x64 OpenXR.Loader.nuspec
    if ($LASTEXITCODE){throw 'OpenXR extraction failed'}
} finally {Pop-Location}
. "$PSScriptRoot\resources.ps1"

