<#
.SYNOPSIS
    Starts the DesignSim AI FastAPI backend server cleanly on localhost.
#>
[CmdletBinding()]
param(
    [string]$BindHost = "127.0.0.1",
    [int]$Port = 8000
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$BackendDir = Join-Path $RepoRoot "backend"
$VenvPython = Join-Path $BackendDir ".venv\Scripts\python.exe"

if (-not (Test-Path $VenvPython)) {
    throw "Backend virtual environment not found at $VenvPython. Run .\scripts\setup-backend.ps1 first."
}

Push-Location $BackendDir
try {
    & $VenvPython -c "import fastapi, uvicorn, pydantic, sqlite3; from app.db.database import initialize_database; ver = initialize_database(); print(f'DB ready schema_version={ver}')"
    if ($LASTEXITCODE -ne 0) {
        throw "Backend startup preflight failed (missing dependencies or SQLite error)."
    }

    Write-Host "=================================================="
    Write-Host "DesignSim AI Backend Starting"
    Write-Host "Backend URL : http://${BindHost}:${Port}"
    Write-Host "Swagger UI  : http://${BindHost}:${Port}/docs"
    Write-Host "Health URL  : http://${BindHost}:${Port}/health"
    Write-Host "=================================================="

    & $VenvPython -m uvicorn app.main:app --host $BindHost --port $Port
    exit $LASTEXITCODE
} finally {
    Pop-Location
}
