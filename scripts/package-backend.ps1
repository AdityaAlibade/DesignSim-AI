<#
.SYNOPSIS
    Stages Member 4's clean FastAPI backend release candidate under dist\DesignSimAI without overwriting plugin binaries.
#>
[CmdletBinding()]
param(
    [string]$OutputDir = ""
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if (-not $OutputDir) {
    $OutputDir = Join-Path $RepoRoot "dist\DesignSimAI"
}

$BackendSrc = Join-Path $RepoRoot "backend"
$BackendDst = Join-Path $OutputDir "backend"
$ScriptsDst = Join-Path $OutputDir "scripts"
$ContractsDst = Join-Path $OutputDir "contracts"

if (-not (Test-Path $OutputDir)) {
    New-Item -ItemType Directory -Path $OutputDir | Out-Null
}
if (Test-Path $BackendDst) {
    Remove-Item -Path $BackendDst -Recurse -Force
}
New-Item -ItemType Directory -Path $BackendDst | Out-Null
New-Item -ItemType Directory -Path (Join-Path $BackendDst "app") | Out-Null
New-Item -ItemType Directory -Path (Join-Path $BackendDst "data") | Out-Null
if (-not (Test-Path $ScriptsDst)) {
    New-Item -ItemType Directory -Path $ScriptsDst | Out-Null
}
if (-not (Test-Path $ContractsDst)) {
    New-Item -ItemType Directory -Path $ContractsDst | Out-Null
}

# Copy backend\app source files excluding __pycache__, *.pyc, *.db, .env
$appSrc = Join-Path $BackendSrc "app"
Get-ChildItem -Path $appSrc -Recurse -File | Where-Object {
    $_.FullName -notmatch "__pycache__" -and $_.Extension -notin @(".pyc", ".pyo", ".db", ".sqlite")
} | ForEach-Object {
    $rel = $_.FullName.Substring($appSrc.Length).TrimStart("\")
    $destFile = Join-Path (Join-Path $BackendDst "app") $rel
    $destParent = Split-Path -Path $destFile -Parent
    if (-not (Test-Path $destParent)) {
        New-Item -ItemType Directory -Path $destParent | Out-Null
    }
    Copy-Item -Path $_.FullName -Destination $destFile -Force
}

Copy-Item -Path (Join-Path $BackendSrc "requirements.txt") -Destination (Join-Path $BackendDst "requirements.txt") -Force
Copy-Item -Path (Join-Path $BackendSrc ".env.example") -Destination (Join-Path $BackendDst ".env.example") -Force
if (Test-Path (Join-Path $BackendSrc "pytest.ini")) {
    Copy-Item -Path (Join-Path $BackendSrc "pytest.ini") -Destination (Join-Path $BackendDst "pytest.ini") -Force
}

foreach ($s in @("setup-backend.ps1", "start-backend.ps1", "smoke-test-backend.ps1")) {
    $srcPath = Join-Path $PSScriptRoot $s
    if (Test-Path $srcPath) {
        Copy-Item -Path $srcPath -Destination (Join-Path $ScriptsDst $s) -Force
    }
}

Get-ChildItem -Path (Join-Path $RepoRoot "contracts") -Recurse -File | ForEach-Object {
    $rel = $_.FullName.Substring((Join-Path $RepoRoot "contracts").Length).TrimStart("\")
    $destFile = Join-Path $ContractsDst $rel
    $destParent = Split-Path -Path $destFile -Parent
    if (-not (Test-Path $destParent)) {
        New-Item -ItemType Directory -Path $destParent | Out-Null
    }
    Copy-Item -Path $_.FullName -Destination $destFile -Force
}

# Generate BACKEND_RELEASE_MANIFEST.json with SHA-256 hashes
$VenvPython = Join-Path $BackendSrc ".venv\Scripts\python.exe"
$manifestPath = Join-Path $OutputDir "BACKEND_RELEASE_MANIFEST.json"
& $VenvPython -c "
import datetime, hashlib, json, pathlib, subprocess, sys
sys.path.insert(0, r'$BackendSrc')
import fastapi, pydantic, uvicorn, sqlite3
from app.db.database import CURRENT_SCHEMA_VERSION
from app.engineering.validator import SUPPORTED_MODEL_TYPES
from app.engineering.materials import MATERIAL_CATALOG

root = pathlib.Path(r'$OutputDir')
backend_files = sorted([p for p in (root / 'backend').rglob('*') if p.is_file()])
checksums = {}
for p in backend_files:
    rel = p.relative_to(root).as_posix()
    checksums[rel] = hashlib.sha256(p.read_bytes()).hexdigest()

git_commit = subprocess.check_output(['git', 'rev-parse', '--short', 'HEAD'], cwd=r'$RepoRoot').decode().strip()
manifest = {
    'package': 'DesignSimAI-Backend',
    'application_version': '0.1.0',
    'git_commit': git_commit,
    'packaged_at_utc': datetime.datetime.now(datetime.timezone.utc).isoformat(),
    'python_version': sys.version.split()[0],
    'fastapi_version': fastapi.__version__,
    'pydantic_version': pydantic.__version__,
    'uvicorn_version': uvicorn.__version__,
    'sqlite_version': sqlite3.sqlite_version,
    'api_schema_version': '1.0',
    'database_schema_version': CURRENT_SCHEMA_VERSION,
    'default_bind_url': 'http://127.0.0.1:8000',
    'supported_model_types': sorted(SUPPORTED_MODEL_TYPES),
    'supported_materials': sorted(MATERIAL_CATALOG.keys()),
    'default_ai_provider': 'ollama',
    'default_ai_model': 'gemma4:latest',
    'secrets_excluded': True,
    'file_count': len(checksums),
    'sha256': checksums,
}
pathlib.Path(r'$manifestPath').write_text(json.dumps(manifest, indent=2), encoding='utf-8')
print('Packaged', len(checksums), 'backend files ->', r'$manifestPath')
"
if ($LASTEXITCODE -ne 0) { throw "Failed to generate BACKEND_RELEASE_MANIFEST.json" }
