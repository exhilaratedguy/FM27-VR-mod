param([ValidateSet("driver","capture","probe","all")]$Only="all")
$ErrorActionPreference="Stop"
Set-Location $PSScriptRoot
$tc="$PSScriptRoot\.toolchain"
$env:ZIG_GLOBAL_CACHE_DIR="$tc\cache"
$env:ZIG_LOCAL_CACHE_DIR="$tc\local"
$zig="$tc\zig-x86_64-windows-0.14.1\zig.exe"
$common=@("c++","-target","x86_64-windows-gnu","-O2","-g0","-fno-exceptions","-fno-rtti","-I.toolchain","-Wno-ignored-attributes")
function Invoke-Build {
    & $zig @common @args
    if ($LASTEXITCODE) {throw "Compilation failed"}
}
if ($Only -in "driver","all") {
    # MinGW returns large records with (out,this,...), SteamVR uses (this,out,...).
    # Make the MS x64 hidden return pointer explicit in the two driver callbacks.
    $header=[IO.File]::ReadAllText("$tc\openvr_driver.h")
    $header=$header.Replace("virtual DriverPose_t GetPose()","virtual DriverPose_t* GetPose(DriverPose_t* out)")
    $header=$header.Replace("virtual DistortionCoordinates_t ComputeDistortion(","virtual DistortionCoordinates_t* ComputeDistortion(DistortionCoordinates_t* out,")
    if (!$header.Contains('DriverPose_t* GetPose(DriverPose_t* out)') -or
        !$header.Contains('DistortionCoordinates_t* ComputeDistortion(DistortionCoordinates_t* out,')) {
        throw 'Review OpenVR driver ABI before rebuilding with this SDK'
    }
    [IO.File]::WriteAllText("$tc\driver_abi.h",$header)
    $out="simhmd\bin\win64"
    New-Item -ItemType Directory -Force $out | Out-Null
    Invoke-Build -shared driver.cpp .toolchain/cJSON.c -lws2_32 -o "$out\driver_simhmd.dll"
}
if ($Only -in "capture","all") {
    Copy-Item "$tc\openvr_api.dll" .
    Invoke-Build capture.cpp .toolchain/openvr_api.lib -ld3d11 -ldxgi -o capture.exe
}
if ($Only -in "probe","all") {
    Copy-Item "$tc\native\x64\release\bin\openxr_loader.dll" .
    Invoke-Build probe.cpp .toolchain/native/x64/release/lib/openxr_loader.lib -ld3d11 -ldxgi -o probe.exe
}


