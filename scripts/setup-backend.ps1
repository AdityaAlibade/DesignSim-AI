<#
.SYNOPSIS
    Non-destructive setup and dependency verification for the DesignSim AI FastAPI backend.
.DESCRIPTION
    Locates the repository relative to this script, creates backend\.venv if absent,
    installs runtime dependencies from backend\requirements.txt, verifies pip integrity,
    creates backend\.env from .env.example only if missing, and initializes SQLite safely.
#>
[CmdletBinding()]
param(
    [switch]$SkipInstall
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$BackendDir = Join-Path $RepoRoot "backend"
$VenvDir = Join-Path $BackendDir ".venv"
$VenvPython = Join-Path $VenvDir "Scripts\python.exe"
$ReqFile = Join-Path $BackendDir "requirements.txt"
$EnvExample = Join-Path $BackendDir ".env.example"
$EnvFile = Join-Path $BackendDir ".env"

Write-Host "[DesignSim Setup] Repository: $RepoRoot"

$pyCmd = Get-Command python -ErrorAction SilentlyContinue
if (-not (Test-Path $VenvPython)) {
    if (-not $pyCmd) {
        throw "Python executable not found in PATH. Install Python 3.12+ (tested 3.14.0) and retry."
    }
    Write-Host "[DesignSim Setup] Creating virtual environment at $VenvDir ..."
    & $pyCmd.Source -m venv $VenvDir
    if ($LASTEXITCODE -ne 0) { throw "Failed to create virtual environment." }
}

if (-not $SkipInstall) {
    Write-Host "[DesignSim Setup] Installing dependencies from $ReqFile ..."
    & $VenvPython -m pip install -r $ReqFile
    if ($LASTEXITCODE -ne 0) { throw "pip install failed." }
}

Write-Host "[DesignSim Setup] Verifying dependency consistency (pip check) ..."
& $VenvPython -m pip check
if ($LASTEXITCODE -ne 0) { throw "pip dependency consistency check failed." }

if (-not (Test-Path $EnvFile) -and (Test-Path $EnvExample)) {
    Copy-Item -Path $EnvExample -Destination $EnvFile
    Write-Host "[DesignSim Setup] Created $EnvFile from .env.example (existing configurations preserved)."
} elseif (Test-Path $EnvFile) {
    Write-Host "[DesignSim Setup] Preserved existing $EnvFile."
}

$DataDir = Join-Path $BackendDir "data"
if (-not (Test-Path $DataDir)) {
    New-Item -ItemType Directory -Path $DataDir | Out-Null
}

Push-Location $BackendDir
try {
    Write-Host "[DesignSim Setup] Verifying FastAPI imports and non-destructive SQLite schema ..."
    & $VenvPython -c "from app.main import app; from app.db.database import initialize_database; ver = initialize_database(); print(f'OK schema_version={ver} routes={len(app.routes)}')"
    if ($LASTEXITCODE -ne 0) { throw "Backend import/database initialization check failed." }
} finally {
    Pop-Location
}

Write-Host "[DesignSim Setup] AI Provider Reminder: Ensure Ollama is installed and 'gemma4:latest' is available ('ollama list'), or configure Gemini in backend\.env."
Write-Host "[DesignSim Setup] Completed successfully."
