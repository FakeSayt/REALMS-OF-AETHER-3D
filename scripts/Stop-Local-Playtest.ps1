$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
    throw "Docker Desktop is required to stop the local playtest database."
}

docker compose -f docker-compose.playtest.yml down
if ($LASTEXITCODE -ne 0) { throw "Could not stop the local playtest database." }

Write-Host "Local playtest database stopped. Its named volume and test data were preserved."
