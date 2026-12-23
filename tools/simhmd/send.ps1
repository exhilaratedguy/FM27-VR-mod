param([Parameter(Mandatory,Position=0)][string]$Json)
$ErrorActionPreference='Stop'
$null=ConvertFrom-Json -InputObject $Json
$data=[Text.Encoding]::UTF8.GetBytes($Json)
if($data.Length -gt 4096 -or !$Json.TrimStart().StartsWith('{')){throw 'Expected one object up to 4096 bytes'}
$udp=New-Object Net.Sockets.UdpClient
try { $null=$udp.Send($data,$data.Length,'127.0.0.1',28777) } finally { $udp.Dispose() }
