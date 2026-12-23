$ErrorActionPreference='Stop'
$record="$PSScriptRoot\state\server.json"
if (!(Test-Path $record)) {Write-Output 'No recorded simulator';return}
$info=Get-Content $record -Raw|ConvertFrom-Json
$proc=Get-Process -Id $info.id -ErrorAction SilentlyContinue
if ($proc) {
    if ($proc.Path -ne $info.path -or $proc.ProcessName -ne 'vrserver' -or
        $proc.StartTime.ToUniversalTime().Ticks.ToString() -ne $info.start) {throw 'Server identity has changed'}
    $ev=[Threading.EventWaitHandle]::OpenExisting("Local\SimHMD-stop-$($proc.Id)")
    try { $null=$ev.Set() } finally { $ev.Dispose() }
    if (!$proc.WaitForExit(15000)) {throw 'Simulator is still in use. Close any remaining VR clients.'}
}
Remove-Item -LiteralPath $record
Write-Output 'Simulator stopped'
