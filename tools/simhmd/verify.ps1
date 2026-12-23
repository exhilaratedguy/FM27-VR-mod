$ErrorActionPreference='Stop'
$root=$PSScriptRoot
. "$root\env.ps1" -Quiet
& "$root\start-sim.ps1"
try {
    $out="$root\state"
    $log="$out\probe.txt"
    $client=Start-Process -FilePath "$root\probe.exe" -WindowStyle Hidden -ArgumentList '22' -PassThru -RedirectStandardOutput $log -RedirectStandardError "$out\err.txt"
    $limit=(Get-Date).AddSeconds(12)
    do {
        Start-Sleep -Milliseconds 200
        if ($client.HasExited -or (Get-Date) -gt $limit){throw "No active actions. Check $out\err.txt"}
    } until (Select-String -Quiet -LiteralPath $log -SimpleMatch 'XY=00')
    & "$root\send.ps1" '{"head":{"pos":[0.2,1.8,-0.1],"ypr":[30,-10,0]},"left":{"pos":[-0.4,1.4,-0.6],"ypr":[15,5,0],"trigger":0.75,"grip":0.6,"stick":[0.6,-0.4],"buttons":["x","y","menu","stick"]},"right":{"pos":[0.5,1.3,-0.7],"trigger":0.85,"grip":0.55,"stick":[-0.5,0.7],"buttons":["a","b","stick"]},"over_ms":500}'
    Start-Sleep -Milliseconds 2200
    & "$root\capture.exe" "$out\left.png" "$out\right.png"
    if ($LASTEXITCODE) {throw 'Mirror capture failed'}
    if (!$client.WaitForExit(30000) -or $client.ExitCode) {throw "Probe failed. Check $out\err.txt"}
    foreach ($match in 'L=(-0.032,1.700,0.000)','L=(0.172,1.800,-0.084)','R=(0.228,1.800,-0.116)',
        'left /interaction_profiles/oculus/touch_controller','right /interaction_profiles/oculus/touch_controller',
        'aim=(-0.400,1.400,-0.600)','aim=(0.500,1.300,-0.700)',
        'trigger=0.750 squeeze=0.600 stick=(0.600,-0.400) XY=11 click=1 menu=1',
        'trigger=0.850 squeeze=0.550 stick=(-0.500,0.700) AB=11 click=1') {
        if (!(Select-String -Quiet -SimpleMatch -LiteralPath $log -Pattern $match)){throw "Missing $match in $log"}
    }
    Add-Type -AssemblyName System.Drawing
    foreach($side in 'left','right') {
        $bitmap=[Drawing.Bitmap]::FromFile("$out\$side.png")
        try {
            $color=$bitmap.GetPixel([int]($bitmap.Width*.16),[int]($bitmap.Height*.16))
            if (($side -eq 'left' -and $color.B -le $color.R) -or ($side -eq 'right' -and $color.R -le $color.B)) {
                throw "Unexpected $side eye color"
            }
            $yellow=0
            for($y=.60;$y -lt .78;$y+=.01){
                for($x=.25;$x -lt .75;$x+=.01){
                    $c=$bitmap.GetPixel([int]($bitmap.Width*$x),[int]($bitmap.Height*$y))
                    if($c.R -gt 190 -and $c.G -gt 140 -and $c.B -lt 135){$yellow++}
                }
            }
            if($yellow -lt 20){throw "No yellow quad in $side eye"}
        } finally {$bitmap.Dispose()}
    }
    Get-Content $log -Tail 10
    'Verified stereo views, actions, eye colors and quad'
} finally {
    if($client -and !$client.HasExited -and !$client.WaitForExit(32000)) {$client.Kill();$client.WaitForExit()}
    & "$root\stop-sim.ps1"
}
