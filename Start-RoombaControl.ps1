# Roomba Control launcher — builds the SPA (if needed) and runs the backend,
# which serves the dashboard at http://localhost:5180.
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$wwwroot = Join-Path $root 'RoombaControl.Api\wwwroot'

# Build the Vue SPA into wwwroot if it hasn't been built yet.
if (-not (Test-Path (Join-Path $wwwroot 'index.html'))) {
    Write-Host 'Building dashboard...' -ForegroundColor Cyan
    Push-Location (Join-Path $root 'RoombaControl.Web')
    if (-not (Test-Path 'node_modules')) { npm install }
    npm run build
    Pop-Location
}

Write-Host 'Starting Roomba Control at http://localhost:5180 ...' -ForegroundColor Green
Start-Process 'http://localhost:5180'
Push-Location (Join-Path $root 'RoombaControl.Api')
dotnet run --no-launch-profile --urls 'http://localhost:5180'
Pop-Location
