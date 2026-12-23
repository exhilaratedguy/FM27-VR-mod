param([ValidateSet(72,90)][int]$Hz=90,[ValidateRange(512,8192)][int]$Size=2160)
$ErrorActionPreference='Stop'
. "$PSScriptRoot\env.ps1" -Quiet
if (Get-Process -Name vrserver,vrcompositor,vrmonitor,vrstartup,vrdashboard -ErrorAction SilentlyContinue) {
    throw 'SteamVR already running. Refusing to share its IPC session.'
}
foreach($file in 'simhmd\bin\win64\driver_simhmd.dll','capture.exe','openvr_api.dll','simhmd\resources\input\pico_4s_controller_profile.json'){
    if(!(Test-Path "$PSScriptRoot\$file")){throw "Missing $file. Run bootstrap and build."}
}
$env:SIMHMD_ACTIVE='1'
$env:SIMHMD_HZ="$Hz"
$env:SIMHMD_SIZE="$Size"
node "$PSScriptRoot\configure.cjs"
if($LASTEXITCODE){throw 'Isolated configuration failed'}
$bin="$runtime\bin\win64"
$exe="$bin\vrserver.exe"
$proc=Start-Process -FilePath $exe -WorkingDirectory $bin -WindowStyle Hidden -ArgumentList '-disablewatchdogs','-noAutoRestart','-earlyload' -PassThru
$record="$PSScriptRoot\state\server.json"
@{id=$proc.Id;path=$exe;start=$proc.StartTime.ToUniversalTime().Ticks.ToString()} | ConvertTo-Json | Set-Content -Encoding ASCII $record
$holder=$null
try {
    for ($i=0;$i -lt 60;$i++) {
        Start-Sleep -Milliseconds 500
        if ($proc.HasExited) {throw "vrserver exited $($proc.ExitCode)"}
        if (!$holder) {
            $marker=$null
            if (![Threading.EventWaitHandle]::TryOpenExisting("Local\SimHMD-stop-$($proc.Id)",[ref]$marker)){continue}
            $marker.Dispose()
            $holder=Start-Process -FilePath "$PSScriptRoot\capture.exe" -WindowStyle Hidden -ArgumentList '--hold',$proc.Id -PassThru
        }
        if ($holder -and $holder.HasExited) {throw "Lifetime client failed $($holder.ExitCode)"}
        if ($i -eq 4 -and !(Get-Process vrcompositor -ErrorAction SilentlyContinue)) {
            Start-Process -FilePath "$bin\vrcompositor.exe" -WorkingDirectory $bin -WindowStyle Hidden -ArgumentList '-disablewatchdogs'
        }
        if ($holder -and (Get-Process vrcompositor -ErrorAction SilentlyContinue)) {
            & "$PSScriptRoot\capture.exe" --ready
            if ($LASTEXITCODE -eq 0) {Write-Output "Ready. vrserver PID $($proc.Id)";return}
        }
    }
    throw "Timeout waiting for simulated HMD. Check $env:VR_LOG_PATH"
} catch {
    if (!$proc.HasExited) {
        try { & "$PSScriptRoot\stop-sim.ps1" } catch {
            # Driver has not loaded. This handle is the server this invocation created.
            if (!$holder -and !$proc.HasExited) { $proc.Kill(); $proc.WaitForExit() }
        }
    }
    throw
} finally {
    Remove-Item Env:SIMHMD_ACTIVE,Env:SIMHMD_HZ,Env:SIMHMD_SIZE -ErrorAction SilentlyContinue
}

