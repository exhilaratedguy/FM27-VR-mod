$ErrorActionPreference="Stop"
$source='C:\Program Files\PICO Connect\openvr_driver\resources'
$dest="$PSScriptRoot\simhmd\resources"
foreach ($dir in 'icons','rendermodels','input'){New-Item "$dest\$dir" -ItemType Directory -Force|Out-Null}
foreach ($name in '4s_controller_left.svg','4s_controller_right.svg','headset.svg'){
    Copy-Item "$source\icons\$name" "$dest\icons"
}
Copy-Item "$source\rendermodels\pico_4s_*" "$dest\rendermodels" -Recurse -Force
foreach ($name in 'pico_4s_controller_profile.json','pico_hmd_profile.json','legacy_bindings_pico*.json','pico_controller_remapping.json','*_bindings_pico.json'){
    Get-ChildItem "$source\input\$name" | ForEach-Object {
        $json=[IO.File]::ReadAllText($_.FullName).Replace('{pico}','{simhmd}') -replace '("(?:resource_root|driver_name)"\s*:\s*)"pico"','$1"simhmd"'
        if ($_.Name -eq 'pico_4s_controller_profile.json') {
            $json=$json.Replace('"/input/system": {','"/input/menu": {"type":"button","side":"left","click":true,"binding_image_point":[55,33]}, "/input/system": {')
        }
        [IO.File]::WriteAllText("$dest\input\$($_.Name)",$json)
    }
}
