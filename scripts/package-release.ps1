<#
.SYNOPSIS
    Assembles the combined Day 6 Release Candidate staging directory, SHA-256 checksums, and zip archive.
.DESCRIPTION
    Orchestrates package-plugin.ps1 + package-backend.ps1, adds reference examples, portable docs,
    RELEASE_CHECKSUMS.sha256 (excluding itself), and DesignSim-AI-1.0.0-RC1-win-x64.zip.
    Excludes secrets (.env), private SQLite databases (*.db), __pycache__, test binaries, and AutoCAD SDK DLLs.
#>
[CmdletBinding()]
param(
    [string]$Version = "1.0.0-RC1",
    [switch]$RebuildPlugin
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$DistRoot = Join-Path $RepoRoot "dist"
$StageDir = Join-Path $DistRoot "DesignSimAI"
$ArchivePath = Join-Path $DistRoot "DesignSim-AI-$Version-win-x64.zip"
$ArchiveHashPath = "$ArchivePath.sha256"

if ($RebuildPlugin) {
    & (Join-Path $PSScriptRoot "package-plugin.ps1") -OutputDir $StageDir
} else {
    & (Join-Path $PSScriptRoot "package-plugin.ps1") -OutputDir $StageDir -SkipBuild
}
if ($LASTEXITCODE -ne 0) { throw "package-plugin.ps1 failed." }

& (Join-Path $PSScriptRoot "package-backend.ps1") -OutputDir $StageDir
if ($LASTEXITCODE -ne 0) { throw "package-backend.ps1 failed." }

# Stage safe reference examples (no private user sketches or databases)
$ExamplesDir = Join-Path $StageDir "examples"
$ExamplesJsonDir = Join-Path $ExamplesDir "json"
$ExamplesPromptsDir = Join-Path $ExamplesDir "prompts"
$ExamplesSketchesDir = Join-Path $ExamplesDir "sketches"
New-Item -ItemType Directory -Path $ExamplesJsonDir -Force | Out-Null
New-Item -ItemType Directory -Path $ExamplesPromptsDir -Force | Out-Null
New-Item -ItemType Directory -Path $ExamplesSketchesDir -Force | Out-Null

Get-ChildItem -Path (Join-Path $RepoRoot "contracts\examples") -File -Filter "*.json" | ForEach-Object {
    Copy-Item -Path $_.FullName -Destination (Join-Path $ExamplesJsonDir $_.Name) -Force
}
foreach ($p in @("01_mounting_plate.txt", "02_l_bracket.txt", "03_circular_flange.txt", "04_missing_dimensions.txt", "05_invalid_dimensions.txt", "06_unsupported_geometry.txt")) {
    $src = Join-Path $RepoRoot "test-data\prompts\$p"
    if (Test-Path $src) { Copy-Item -Path $src -Destination (Join-Path $ExamplesPromptsDir $p) -Force }
}
foreach ($s in @("synthetic_rect_plate_100x60x5.png", "synthetic_dimensioned_mounting_plate.png", "synthetic_rect_plate_no_thickness.png", "synthetic_conflicting_dims_sketch.png")) {
    $src = Join-Path $RepoRoot "test-data\sketches\$s"
    if (Test-Path $src) { Copy-Item -Path $src -Destination (Join-Path $ExamplesSketchesDir $s) -Force }
}

# Stage portable documentation inside dist\DesignSimAI\docs and top-level README.md
$DocsDir = Join-Path $StageDir "docs"
New-Item -ItemType Directory -Path $DocsDir -Force | Out-Null
foreach ($docName in @("INSTALL.md", "CONFIGURATION.md", "TROUBLESHOOTING.md")) {
    $srcDoc = Join-Path $StageDir $docName
    if (Test-Path $srcDoc) {
        Copy-Item -Path $srcDoc -Destination (Join-Path $DocsDir $docName) -Force
    }
}

$PkgReadme = @"
# DesignSim AI ($Version) — Portable Release Candidate

## Package Contents
- ``plugin/`` — Release|x64 AutoCAD 2026 assemblies (``NETLOAD`` ``plugin\DesignSim.Plugin.dll``) and ``DesignSim.Plugin.config.json``
- ``DesignSimAI.bundle/`` — Optional Autodesk ApplicationPlugins bundle layout
- ``backend/`` — Clean FastAPI + Pydantic + SQLite WAL + Ollama/Gemini backend source (no ``.env``, ``.db``, or ``__pycache__``)
- ``scripts/`` — ``setup-backend.ps1``, ``start-backend.ps1``, ``smoke-test-backend.ps1``
- ``contracts/`` — Shared JSON Schema v1.0 & canonical fixtures
- ``examples/`` — Reference JSON specs, prompts, and synthetic test sketches
- ``docs/`` — Installation, configuration, user guide, troubleshooting, and known limitations

## Quick Start (Clean Environment)
1. Ensure Python 3.12+ (tested ``3.14.0``), Ollama ``0.40.21`` (with ``gemma4:latest``), and AutoCAD 2026 (x64) are installed.
2. Run ``.\scripts\setup-backend.ps1``.
3. Run ``.\scripts\start-backend.ps1``.
4. Verify in another terminal: ``.\scripts\smoke-test-backend.ps1 -IncludeLiveAi``.
5. Open AutoCAD 2026 (metric ``acadiso.dwt``), run ``NETLOAD`` on ``plugin\DesignSim.Plugin.dll``, and run ``DESIGNSIM``.
"@
Set-Content -Path (Join-Path $StageDir "README.md") -Value $PkgReadme -Encoding UTF8

$UserGuideMd = @"
# DesignSim AI — Quick User Guide

1. Start the backend service (``.\scripts\start-backend.ps1``) and ensure Ollama is running (``ollama ls``).
2. In AutoCAD 2026, run ``DESIGNSIM`` to open the dockable sidebar.
3. **Text-to-CAD**: Enter an explicit engineering prompt (e.g., ``Create an aluminium mounting plate 100 x 60 x 5 mm with four 8 mm holes 10 mm from edges.``) and click **Generate**.
4. **Clarification**: Answer any missing or conflicting dimension prompts in Section 7; CAD generation waits until deterministic validation passes.
5. **Sketch-to-CAD**: Upload a clean dimensioned ``.png``/``.jpg`` sketch and supply missing parameters if prompted.
6. **Direct Editing & NL Modification**: Edit fields in Section 5 or enter a change request in Section 6 (e.g., ``Increase thickness to 8 mm``).
7. **History, Restoration & Reports**: Inspect Revisions (Section 9), click **Restore** to reinstate an earlier revision safely as a new immutable revision, or export engineering reports and ``.dwg``/``.dxf`` geometry.
"@
Set-Content -Path (Join-Path $DocsDir "USER_GUIDE.md") -Value $UserGuideMd -Encoding UTF8

$KnownLimitsMd = @"
# DesignSim AI — Known Limitations ($Version)

- **Supported Geometries**: ``rectangular_plate``, ``mounting_plate``, ``box``, ``cylinder``, ``l_bracket``, ``circular_flange``, ``square_plate``, ``circular_plate``, ``hollow_cylinder``. Complex assemblies, gears, threads, bearings, and FEA/CFD simulations are out of scope.
- **Units & Materials**: Canonical metric ``mm`` CAD generation (inputs convert from ``cm``, ``m``, ``in``, ``inch``). Density/mass values use nominal reference constants; unknown materials yield ``estimated_mass_grams = null``.
- **AI / Vision Scope**: Default local model ``gemma4:latest`` achieved ``83.33%`` (``10/12``) on digital synthetic sketches and ``100%`` (``18/18``) on complete text prompts; real camera photographs are not benchmarked. Gemini cloud provider is unconfigured by default.
- **Native AutoCAD Persistence**: Tracked geometry identity uses AutoCAD handles during an open drawing session and SQLite history reload across sessions; automatic DWG reopen auto-attach is deferred. Non-uniform scaling/mirroring of tracked solids is rejected.
- **Export Formats**: Selected-entity ``Wblock`` ``.dwg``/``.dxf`` export and ``.json``/``.txt``/``.md`` reports only (STEP/IGES/STL not implemented).
"@
Set-Content -Path (Join-Path $DocsDir "KNOWN_LIMITATIONS.md") -Value $KnownLimitsMd -Encoding UTF8

# Guard against unwanted files before computing final checksums and zipping
$Unwanted = Get-ChildItem -Path $StageDir -Recurse -File | Where-Object {
    $_.FullName -match "__pycache__" -or $_.Extension -in @(".pyc", ".pyo", ".db", ".sqlite") -or $_.Name -eq ".env" -or $_.Name -like "*Tests*" -or $_.Name -in @("AcCoreMgd.dll", "AcDbMgd.dll", "AcMgd.dll", "AdWindows.dll")
}
if ($Unwanted) {
    throw "Staging contains prohibited file(s): $($Unwanted.FullName -join ', ')"
}

# Write unified recursive SHA-256 checksum manifest (excluding itself)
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

Write-Host "Release Candidate staged cleanly at: $StageDir"
Write-Host "Total checksummed files: $($AllFiles.Count)"
Write-Host "Release Archive: $ArchivePath ($([Math]::Round((Get-Item $ArchivePath).Length / 1KB, 2)) KB)"
Write-Host "Archive SHA256 : $ZipHash"
