$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
$uv = Join-Path $env:USERPROFILE '.local\bin\uv.exe'
if (!(Test-Path $uv)) { $uv = 'uv' }
& $uv run --locked python -m uvicorn robot_ai.server:app --host 127.0.0.1 --port 8765
exit $LASTEXITCODE
