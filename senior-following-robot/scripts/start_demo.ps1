$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
Set-Location $projectRoot
$serverReady = $false
try { $serverReady = (Invoke-RestMethod 'http://127.0.0.1:8765/health' -TimeoutSec 2).status -eq 'ok' } catch {}
if (!$serverReady) {
    Start-Process powershell.exe -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-NoExit', '-File', ('"' + (Join-Path $PSScriptRoot 'start_server.ps1') + '"'))
    for ($attempt = 0; $attempt -lt 60; $attempt++) {
        Start-Sleep -Seconds 1
        try { $serverReady = (Invoke-RestMethod 'http://127.0.0.1:8765/health' -TimeoutSec 1).status -eq 'ok' } catch {}
        if ($serverReady) { break }
    }
}
if (!$serverReady) { throw 'Python server did not start. Check the server window.' }
$exe = Join-Path $projectRoot 'Build\SeniorFollowingRobot.exe'
if (Test-Path $exe) { Start-Process $exe; exit }
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.3.26f1\Editor\Unity.exe'
Start-Process $unity -ArgumentList @('-projectPath', ('"' + (Join-Path $projectRoot 'UnityProject') + '"'))
Write-Host 'Open Assets/Scenes/Apartment.unity and press Play.'
