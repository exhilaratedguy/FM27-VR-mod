param([switch]$Quiet)
$runtime='C:\Program Files (x86)\Steam\steamapps\common\SteamVR'
$env:VR_PATHREG_OVERRIDE="$PSScriptRoot\state\openvrpaths.vrpath"
$env:VR_CONFIG_PATH="$PSScriptRoot\state\config"
$env:VR_LOG_PATH="$PSScriptRoot\state\logs"
$env:VR_OVERRIDE=$runtime
$env:XR_RUNTIME_JSON="$runtime\steamxr_win64.json"
if (!$Quiet) {
    foreach ($key in 'VR_PATHREG_OVERRIDE','VR_CONFIG_PATH','VR_LOG_PATH','VR_OVERRIDE','XR_RUNTIME_JSON') {
        "$key=$([Environment]::GetEnvironmentVariable($key))"
    }
}
