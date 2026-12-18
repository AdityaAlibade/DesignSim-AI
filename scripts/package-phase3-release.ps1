<#
.SYNOPSIS
    Stages the Phase 3 Advanced Mechanical CAD Release Candidate completely isolated from Phase 1 and Phase 2 packages.
.DESCRIPTION
    Outputs cleanly to dist\phase3\DesignSimAI-Phase3 and dist\phase3\DesignSim-AI-<Version>-win-x64.zip
    without overwriting Phase 1 dist\DesignSimAI or Phase 2 dist\phase2\ artifacts.
#>
[CmdletBinding()]
param(
    [string]$Version = "3.0.0-RC1",
    [switch]$RebuildPlugin
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$Phase3DistRoot = Join-Path $RepoRoot "dist\phase3"
$StageDir = Join-Path $Phase3DistRoot "DesignSimAI-Phase3"
$ArchivePath = Join-Path $Phase3DistRoot "DesignSim-AI-$Version-win-x64.zip"
$ArchiveHashPath = "$ArchivePath.sha256"

if (Test-Path $StageDir) { Remove-Item -Path $StageDir -Recurse -Force }
New-Item -ItemType Directory -Path $StageDir -Force | Out-Null

if ($RebuildPlugin) {
    & (Join-Path $PSScriptRoot "package-plugin.ps1") -OutputDir $StageDir
} else {
    & (Join-Path $PSScriptRoot "package-plugin.ps1") -OutputDir $StageDir -SkipBuild
}
if ($LASTEXITCODE -ne 0) { throw "package-plugin.ps1 failed for Phase 3." }

& (Join-Path $PSScriptRoot "package-backend.ps1") -OutputDir $StageDir
if ($LASTEXITCODE -ne 0) { throw "package-backend.ps1 failed for Phase 3." }

$ContractsPhase3Dir = Join-Path $StageDir "contracts\features"
New-Item -ItemType Directory -Path $ContractsPhase3Dir -Force | Out-Null
Get-ChildItem -Path (Join-Path $RepoRoot "contracts\features") -File | ForEach-Object {
    Copy-Item -Path $_.FullName -Destination (Join-Path $ContractsPhase3Dir $_.Name) -Force
}

$PkgReadme = @"
# DesignSim AI ($Version) — Phase 3 Advanced Mechanical CAD Release Candidate

## What's Included
- ``plugin/`` — Release|x64 AutoCAD 2026 plugin featuring automatic internal CAD engine routing, WPF Mechanical Feature Editor, Contextual Thread Detail Selector (Simplified vs Detailed Helical 3D), Assembly Component Viewer, and Native AutoCAD FeatureExecutionEngine (31 allowlisted operations incl. chamfer, fillet, revolve, helix_path, sweep, external_thread, internal_thread, transform, involute_gear_profile).
- ``backend/`` — FastAPI service supporting legacy v1.0, Phase 2 ``/features/*``, mechanical standards registry (``GET /features/standards``), compact mechanical AI extraction, thread/gear engineering validation, and SQLite immutable revision history.
- ``contracts/`` — Synchronized JSON Schemas v1.0 & v2.0 (31 operations).
- ``scripts/`` — ``setup-backend.ps1``, ``start-backend.ps1``, ``smoke-test-backend.ps1``.

## Quick Start
1. Ensure any previously open AutoCAD 2026 process is restarted cleanly before loading updated assemblies.
2. Start Ollama (configured ``gemma4:latest``) and FastAPI backend (``.\scripts\start-backend.ps1``).
3. Open AutoCAD 2026 on a metric drawing (``UNITS`` = Millimeters), run ``NETLOAD`` on ``plugin\DesignSim.Plugin.dll``, and run ``DESIGNSIM``.
"@
Set-Content -Path (Join-Path $StageDir "README.md") -Value $PkgReadme -Encoding UTF8

$Unwanted = Get-ChildItem -Path $StageDir -Recurse -File | Where-Object {
    $_.FullName -match "__pycache__" -or
    $_.Extension -in @(".pyc", ".pyo", ".db", ".sqlite") -or
    $_.Name -eq ".env" -or
    $_.Name -like "*Tests*" -or
    $_.Name -in @("AcCoreMgd.dll", "AcDbMgd.dll", "AcMgd.dll", "AcDbMgdBrep.dll", "AdWindows.dll")
}
if ($Unwanted) {
    throw "Phase 3 staging contains prohibited file(s): $($Unwanted.FullName -join ', ')"
}

$ChecksumsPath = Join-Path $StageDir "RELEASE_CHECKSUMS.sha256"
if (Test-Path $ChecksumsPath) { Remove-Item -Path $ChecksumsPath -Force }
$AllFiles = Get-ChildItem -Path $StageDir -Recurse -File | Sort-Object FullName
$ChecksumLines = foreach ($f in $AllFiles) {
    $rel = $f.FullName.Substring($StageDir.Length).TrimStart("\").Replace("\", "/")
    $hash = (Get-FileHash -Path $f.FullName -Algorithm SHA256).Hash
    "$hash  $rel"
}
Set-Content -Path $ChecksumsPath -Value $ChecksumLines -Encoding UTF8

if (Test-Path $ArchivePath) { Remove-Item -Path $ArchivePath -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($StageDir, $ArchivePath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$ZipHash = (Get-FileHash -Path $ArchivePath -Algorithm SHA256).Hash
Set-Content -Path $ArchiveHashPath -Value "$ZipHash  $(Split-Path -Leaf $ArchivePath)" -Encoding UTF8

Write-Host "Phase 3 Release Candidate staged cleanly at: $StageDir"
Write-Host "Total checksummed files: $($AllFiles.Count)"
Write-Host "Phase 3 Archive: $ArchivePath ($([Math]::Round((Get-Item $ArchivePath).Length / 1KB, 2)) KB)"
Write-Host "Archive SHA256 : $ZipHash"
