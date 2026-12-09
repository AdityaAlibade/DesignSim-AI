<#
.SYNOPSIS
    Assembles the Day 7 Final Delivery directory (delivery\DesignSim-AI-Final) and Release Candidate archive (dist\DesignSim-AI-1.0.0-RC2-win-x64.zip).
.DESCRIPTION
    Follows Section 74-79 strict separation: includes clean Release|x64 plugin DLLs, clean FastAPI backend,
    deployment scripts, contracts, validated examples, documentation, reports, presentation, demo scripts,
    RELEASE_MANIFEST.json, and SHA256SUMS.txt. Excludes .env, *.db, __pycache__, .venv, *Tests*, and Autodesk SDK DLLs.
#>
[CmdletBinding()]
param(
    [string]$Version = "1.0.0-RC2"
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$DistRoot = Join-Path $RepoRoot "dist"
$StageTemp = Join-Path $DistRoot "DesignSimAI"
$DeliveryDir = Join-Path $RepoRoot "delivery\DesignSim-AI-Final"
$ArchivePath = Join-Path $DistRoot "DesignSim-AI-$Version-win-x64.zip"
$ArchiveHashPath = "$ArchivePath.sha256"

# 1. Refresh clean Release|x64 plugin + clean backend in dist\DesignSimAI
& (Join-Path $PSScriptRoot "package-release.ps1") -Version $Version
if ($LASTEXITCODE -ne 0) { throw "package-release.ps1 failed." }

# 2. Populate structured delivery\DesignSim-AI-Final hierarchy (Section 74)
if (Test-Path $DeliveryDir) { Remove-Item -Path $DeliveryDir -Recurse -Force }
New-Item -ItemType Directory -Path $DeliveryDir -Force | Out-Null

$ProductDir = Join-Path $DeliveryDir "product"
New-Item -ItemType Directory -Path $ProductDir -Force | Out-Null
Copy-Item -Path (Join-Path $StageTemp "plugin") -Destination (Join-Path $ProductDir "plugin") -Recurse -Force
Copy-Item -Path (Join-Path $StageTemp "DesignSimAI.bundle") -Destination (Join-Path $ProductDir "DesignSimAI.bundle") -Recurse -Force
Copy-Item -Path (Join-Path $StageTemp "backend") -Destination (Join-Path $ProductDir "backend") -Recurse -Force
Copy-Item -Path (Join-Path $StageTemp "scripts") -Destination (Join-Path $ProductDir "scripts") -Recurse -Force
Copy-Item -Path (Join-Path $StageTemp "contracts") -Destination (Join-Path $ProductDir "contracts") -Recurse -Force

# Examples (excluding any fake DWGs; cad/ contains README.md guide)
$ExDst = Join-Path $DeliveryDir "examples"
New-Item -ItemType Directory -Path $ExDst -Force | Out-Null
foreach ($sub in @("cad", "sketches", "prompts", "specifications")) {
    $srcSub = Join-Path $RepoRoot "examples\$sub"
    if (Test-Path $srcSub) {
        Copy-Item -Path $srcSub -Destination (Join-Path $ExDst $sub) -Recurse -Force
    }
}

# Documentation subdirs
$DocInstall = Join-Path $DeliveryDir "documentation\installation"
$DocUser = Join-Path $DeliveryDir "documentation\user-guide"
$DocTech = Join-Path $DeliveryDir "documentation\technical"
$DocArch = Join-Path $DeliveryDir "documentation\architecture"
New-Item -ItemType Directory -Path $DocInstall, $DocUser, $DocTech, $DocArch -Force | Out-Null

foreach ($f in @("PLUGIN_INSTALLATION_GUIDE.md", "PLUGIN_CONFIGURATION_GUIDE.md", "BACKEND_DEPLOYMENT_GUIDE.md", "DAY6_INSTALLATION_GUIDE.md")) {
    Copy-Item (Join-Path $RepoRoot "docs\$f") $DocInstall -Force
}
foreach ($f in @("USER_MANUAL.md", "UI_WORKFLOW_GUIDE.md", "PLUGIN_TROUBLESHOOTING.md", "BACKEND_TROUBLESHOOTING.md", "CAD_EXPORT_GUIDE.md")) {
    Copy-Item (Join-Path $RepoRoot "docs\$f") $DocUser -Force
}
foreach ($f in @("API_DOCUMENTATION.md", "openapi.json", "DATABASE_SCHEMA.md", "ENGINEERING_VALIDATION.md", "ENGINEERING_CALCULATIONS.md", "GEOMETRY_SPECIFICATION.md", "AI_PROMPT_SPECIFICATION.md", "COMPUTER_VISION_PIPELINE.md", "REVISION_LIFECYCLE.md", "SYNCHRONIZATION_RECOVERY.md", "DATABASE_BACKUP_RECOVERY.md", "CAD_REGENERATION_AND_ROLLBACK.md", "AI_LIMITATIONS.md", "CAD_ENGINE_LIMITATIONS.md", "FUTURE_SCOPE.md")) {
    Copy-Item (Join-Path $RepoRoot "docs\$f") $DocTech -Force
}
foreach ($f in @("CAD_ENGINE_ARCHITECTURE.md", "AI_ARCHITECTURE.md", "BACKEND_ARCHITECTURE.md", "DATABASE_ER_DIAGRAM.md", "FINAL_PROJECT_REPORT.md")) {
    Copy-Item (Join-Path $RepoRoot "docs\$f") $DocArch -Force
}

# Reports subdirs
$RepAi = Join-Path $DeliveryDir "reports\ai-benchmark"
$RepGeo = Join-Path $DeliveryDir "reports\geometry-accuracy"
$RepPerf = Join-Path $DeliveryDir "reports\performance"
$RepTest = Join-Path $DeliveryDir "reports\testing"
$RepDb = Join-Path $DeliveryDir "reports\database"
New-Item -ItemType Directory -Path $RepAi, $RepGeo, $RepPerf, $RepTest, $RepDb -Force | Out-Null

foreach ($f in @("AI_BENCHMARK_FINAL.md", "DAY6_AI_BENCHMARK_REPORT.md", "AI_RAW_RESPONSE_EXAMPLES.md")) {
    Copy-Item (Join-Path $RepoRoot "docs\$f") $RepAi -Force
}
foreach ($f in @("NATIVE_GEOMETRY_ACCURACY_REPORT.md", "DAY6_GEOMETRY_VERIFICATION_REPORT.md")) {
    Copy-Item (Join-Path $RepoRoot "docs\$f") $RepGeo -Force
}
foreach ($f in @("AI_PERFORMANCE_FINAL.md", "DAY6_PERFORMANCE_REPORT.md", "DAY6_BACKEND_PERFORMANCE_REPORT.md")) {
    Copy-Item (Join-Path $RepoRoot "docs\$f") $RepPerf -Force
}
foreach ($f in @("DAY7_REGRESSION_REPORT.md", "DAY7_INTEGRATION_REPORT.md", "DAY7_MASTER_ACCEPTANCE_MATRIX.md", "DAY7_MASTER_BUG_TRACKER.md", "DAY7_MASTER_MANUAL_TESTING_GUIDE.md", "DAY7_MASTER_MANUAL_TEST_RESULTS.md", "DAY7_CLEAN_INSTALLATION_REPORT.md", "DAY7_FINAL_VERIFICATION.md", "FINAL_PROJECT_APPROVAL.md")) {
    if (Test-Path (Join-Path $RepoRoot "docs\$f")) { Copy-Item (Join-Path $RepoRoot "docs\$f") $RepTest -Force }
}
foreach ($f in @("DAY6_DATABASE_INTEGRITY_REPORT.md", "DAY6_DATABASE_BACKUP_RECOVERY.md", "DAY6_BACKEND_SECURITY_REPORT.md")) {
    Copy-Item (Join-Path $RepoRoot "docs\$f") $RepDb -Force
}

# Presentation & Demonstration
$PresDir = Join-Path $DeliveryDir "presentation"
$DemoDir = Join-Path $DeliveryDir "demonstration"
New-Item -ItemType Directory -Path $PresDir, $DemoDir -Force | Out-Null
foreach ($f in @("FINAL_PRESENTATION.md", "FINAL_TEAM_CONTRIBUTIONS.md", "MENTOR_TECHNICAL_QA.md", "MENTOR_AI_TECHNICAL_QA.md", "MENTOR_HANDOVER.md", "MENTOR_SUBMISSION_MESSAGE.md")) {
    Copy-Item (Join-Path $RepoRoot "docs\$f") $PresDir -Force
}
foreach ($f in @("FINAL_DEMONSTRATION_SCRIPT.md", "DEMONSTRATION_VIDEO_STORYBOARD.md", "CAD_DEMONSTRATION_GUIDE.md", "UI_SCREENSHOT_CHECKLIST.md")) {
    Copy-Item (Join-Path $RepoRoot "docs\$f") $DemoDir -Force
}

# Top-level files
Copy-Item (Join-Path $RepoRoot "README.md") (Join-Path $DeliveryDir "README.md") -Force
Copy-Item (Join-Path $RepoRoot "docs\RELEASE_NOTES.md") (Join-Path $DeliveryDir "RELEASE_NOTES.md") -Force
Copy-Item (Join-Path $RepoRoot "docs\KNOWN_LIMITATIONS.md") (Join-Path $DeliveryDir "KNOWN_LIMITATIONS.md") -Force

# Guard against prohibited artifacts inside delivery tree
$Unwanted = Get-ChildItem -Path $DeliveryDir -Recurse -File | Where-Object {
    $_.FullName -match "__pycache__" -or $_.Extension -in @(".pyc", ".pyo", ".db", ".sqlite", ".pdb") -or $_.Name -eq ".env" -or $_.Name -like "*Tests*" -or $_.Name -in @("AcCoreMgd.dll", "AcDbMgd.dll", "AcMgd.dll", "AdWindows.dll")
}
if ($Unwanted) {
    throw "Prohibited artifact detected in delivery tree: $($Unwanted.FullName -join ', ')"
}

# Generate unified RELEASE_MANIFEST.json + SHA256SUMS.txt (excluding SHA256SUMS.txt itself)
$SumPath = Join-Path $DeliveryDir "SHA256SUMS.txt"
$ManifestPath = Join-Path $DeliveryDir "RELEASE_MANIFEST.json"
if (Test-Path $SumPath) { Remove-Item $SumPath -Force }
if (Test-Path $ManifestPath) { Remove-Item $ManifestPath -Force }

$GitCommit = (& git -C $RepoRoot rev-parse HEAD).Trim()
$VenvPy = Join-Path $RepoRoot "backend\.venv\Scripts\python.exe"
$PluginDll = Join-Path $ProductDir "plugin\DesignSim.Plugin.dll"
$CadDll = Join-Path $ProductDir "plugin\DesignSim.CadEngine.dll"
$CoreDll = Join-Path $ProductDir "plugin\DesignSim.Core.dll"

$DeliveryFiles = Get-ChildItem -Path $DeliveryDir -Recurse -File | Sort-Object FullName
$ManifestObj = [ordered]@{
    project_name = "DesignSim AI"
    version = $Version
    release_status = "Engineering Prototype Release Candidate (Combined Manual Verification Pending)"
    git_commit = $GitCommit
    generated_at_utc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
    build_configuration = "Release"
    platform = "x64"
    target_framework = "net10.0-windows (Plugin/CadEngine) / net8.0-windows (Core)"
    tested_autocad_version = "AutoCAD 2026 (R25.1.179.0.0)"
    python_version = "3.14.0"
    api_schema_version = "1.0"
    database_schema_version = 2
    ai_provider = "ollama"
    ai_model = "gemma4:latest"
    file_count = $DeliveryFiles.Count
    key_hashes_sha256 = [ordered]@{
        "product/plugin/DesignSim.Plugin.dll" = (Get-FileHash $PluginDll -Algorithm SHA256).Hash
        "product/plugin/DesignSim.CadEngine.dll" = (Get-FileHash $CadDll -Algorithm SHA256).Hash
        "product/plugin/DesignSim.Core.dll" = (Get-FileHash $CoreDll -Algorithm SHA256).Hash
    }
    known_limitations = @(
        "Frozen 9 parametric shapes; no assemblies/FEA/STEP/IGES/STL",
        "Gemini cloud provider unconfigured (BLOCKED)",
        "Interactive AutoCAD 2026 manual tests (MT-01..MT-35) and sample DWGs pending team session"
    )
}
Set-Content -Path $ManifestPath -Value ($ManifestObj | ConvertTo-Json -Depth 6) -Encoding UTF8

$FinalFilesForHash = Get-ChildItem -Path $DeliveryDir -Recurse -File | Sort-Object FullName
$SumLines = foreach ($f in $FinalFilesForHash) {
    $rel = $f.FullName.Substring($DeliveryDir.Length).TrimStart("\").Replace("\", "/")
    $h = (Get-FileHash -Path $f.FullName -Algorithm SHA256).Hash
    "$h  $rel"
}
Set-Content -Path $SumPath -Value $SumLines -Encoding UTF8

# Build final RC2 archive of product+docs delivery
if (Test-Path $ArchivePath) { Remove-Item $ArchivePath -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($DeliveryDir, $ArchivePath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$ZipHash = (Get-FileHash -Path $ArchivePath -Algorithm SHA256).Hash
Set-Content -Path $ArchiveHashPath -Value "$ZipHash  $(Split-Path -Leaf $ArchivePath)" -Encoding UTF8

Write-Host "Final Delivery Directory : $DeliveryDir"
Write-Host "Total Checksummed Files  : $($FinalFilesForHash.Count)"
Write-Host "Final Release Archive    : $ArchivePath ($([Math]::Round((Get-Item $ArchivePath).Length / 1KB, 2)) KB)"
Write-Host "Archive SHA256           : $ZipHash"
