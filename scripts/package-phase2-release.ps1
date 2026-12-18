<#
.SYNOPSIS
    Stages the Phase 2 Feature-Based Parametric CAD Release Candidate completely isolated from Phase 1 artifacts.
.DESCRIPTION
    Outputs cleanly to dist\phase2\DesignSimAI-Phase2 and dist\phase2\DesignSim-AI-<Version>-win-x64.zip
    without overwriting Phase 1 dist\DesignSimAI, dist\DesignSim-AI-1.0.0-RC2-win-x64.zip, or delivery\.
#>
[CmdletBinding()]
param(
    [string]$Version = "2.0.0-RC1",
    [switch]$RebuildPlugin
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$Phase2DistRoot = Join-Path $RepoRoot "dist\phase2"
$StageDir = Join-Path $Phase2DistRoot "DesignSimAI-Phase2"
$ArchivePath = Join-Path $Phase2DistRoot "DesignSim-AI-$Version-win-x64.zip"
$ArchiveHashPath = "$ArchivePath.sha256"

if (Test-Path $StageDir) { Remove-Item -Path $StageDir -Recurse -Force }
New-Item -ItemType Directory -Path $StageDir -Force | Out-Null

if ($RebuildPlugin) {
    & (Join-Path $PSScriptRoot "package-plugin.ps1") -OutputDir $StageDir
} else {
    & (Join-Path $PSScriptRoot "package-plugin.ps1") -OutputDir $StageDir -SkipBuild
}
if ($LASTEXITCODE -ne 0) { throw "package-plugin.ps1 failed for Phase 2." }

& (Join-Path $PSScriptRoot "package-backend.ps1") -OutputDir $StageDir
if ($LASTEXITCODE -ne 0) { throw "package-backend.ps1 failed for Phase 2." }

# Stage Phase 2 contracts & demonstration fixtures
$ContractsPhase2Dir = Join-Path $StageDir "contracts\features"
New-Item -ItemType Directory -Path $ContractsPhase2Dir -Force | Out-Null
Get-ChildItem -Path (Join-Path $RepoRoot "contracts\features") -File | ForEach-Object {
    Copy-Item -Path $_.FullName -Destination (Join-Path $ContractsPhase2Dir $_.Name) -Force
}

$DemoPhase2Dir = Join-Path $StageDir "examples\phase2-features"
New-Item -ItemType Directory -Path $DemoPhase2Dir -Force | Out-Null
Get-ChildItem -Path (Join-Path $RepoRoot "test-data\phase2\feature-specifications") -File -Filter "*.json" | ForEach-Object {
    Copy-Item -Path $_.FullName -Destination (Join-Path $DemoPhase2Dir $_.Name) -Force
}

$PkgReadme = @"
# DesignSim AI ($Version) — Phase 2 Feature-Based Parametric CAD Release Candidate

## What's Included
- ``plugin/`` — Release|x64 AutoCAD 2026 plugin featuring automatic internal CAD engine routing (v1.0 Legacy + v2.0 Parametric Feature Graph), WPF Feature Tree & Parameter Editor, and Native AutoCAD FeatureExecutionEngine (25 allowlisted operations).
- ``backend/`` — FastAPI service supporting ``/generate/*``, ``/validate``, ``/analyze``, ``/history``, ``/report``, AND Phase 2 ``/features/plan``, ``/features/plan-image``, ``/features/validate``, ``/features/modify``, ``/features/analyze``.
- ``contracts/`` — Shared JSON Schemas v1.0 & v2.0 (``contracts/features/``).
- ``examples/phase2-features/`` — All 7 verified demonstration parametric CAD specifications.
- ``scripts/`` — ``setup-backend.ps1``, ``start-backend.ps1``, ``smoke-test-backend.ps1``.

## Quick Start
1. Run ``.\scripts\setup-backend.ps1``.
2. Run ``.\scripts\start-backend.ps1``.
3. Open AutoCAD 2026 (metric ``acadiso.dwt``), ``NETLOAD`` ``plugin\DesignSim.Plugin.dll``, run ``DESIGNSIM``.
4. Enter any part or panel description and click Generate CAD — the system automatically routes standard models and parametric feature graphs internally.
"@
Set-Content -Path (Join-Path $StageDir "README.md") -Value $PkgReadme -Encoding UTF8

# Guard against secrets, DB files, pycache, test binaries, or AutoCAD SDK DLLs
$Unwanted = Get-ChildItem -Path $StageDir -Recurse -File | Where-Object {
    $_.FullName -match "__pycache__" -or
    $_.Extension -in @(".pyc", ".pyo", ".db", ".sqlite") -or
    $_.Name -eq ".env" -or
    $_.Name -like "*Tests*" -or
    $_.Name -in @("AcCoreMgd.dll", "AcDbMgd.dll", "AcMgd.dll", "AcDbMgdBrep.dll", "AdWindows.dll")
}
if ($Unwanted) {
    throw "Phase 2 staging contains prohibited file(s): $($Unwanted.FullName -join ', ')"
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

Write-Host "Phase 2 Release Candidate staged cleanly at: $StageDir"
Write-Host "Total checksummed files: $($AllFiles.Count)"
Write-Host "Phase 2 Archive: $ArchivePath ($([Math]::Round((Get-Item $ArchivePath).Length / 1KB, 2)) KB)"
Write-Host "Archive SHA256 : $ZipHash"
