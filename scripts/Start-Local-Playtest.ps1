param(
    [switch]$SkipDatabase,
    [string]$DatabaseConnectionString = "Host=localhost;Port=5433;Database=realms_dev;Username=realms_dev;Password=local_dev_only_change_me"
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET 10 SDK is required. Install it from https://dotnet.microsoft.com/download/dotnet/10.0"
}

if (-not $SkipDatabase) {
    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
        throw "Docker Desktop is required for the bundled local database. Install Docker Desktop, start it, then rerun this script."
    }

    Write-Host "Starting isolated PostgreSQL 17 playtest database..."
    docker compose -f docker-compose.playtest.yml up -d --wait
    if ($LASTEXITCODE -ne 0) { throw "PostgreSQL container did not become healthy." }
}

$env:REALMS_DATABASE = $DatabaseConnectionString
Write-Host ""
Write-Host "REALMS OF AETHER 3D local API"
Write-Host "Health check: http://localhost:5000/health"
Write-Host "Keep this PowerShell window open while playing."
Write-Host "Press Ctrl+C to stop the API."
Write-Host ""

dotnet run --project backend/Realms.Api --urls http://localhost:5000
if ($LASTEXITCODE -ne 0) { throw "The backend API stopped with an error." }
