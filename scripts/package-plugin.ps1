<#
.SYNOPSIS
    Builds DesignSim AI plugin (Release|x64) and creates a clean portable deployment package + optional AutoCAD bundle.
.DESCRIPTION
    Reproducible Day 6 packaging script for DesignSim.Plugin (AutoCAD 2026, Windows x64).
    Produces dist/DesignSimAI (or custom -OutputDir) without secrets, AutoCAD proprietary DLLs, or test binaries.
#>
[CmdletBinding()]
param(
    [string]$OutputDir = "",
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
$PluginRoot = Join-Path $RepoRoot "plugin"
$SlnPath = Join-Path $PluginRoot "DesignSim.sln"

if (-not (Test-Path $SlnPath)) {
    throw "Could not find DesignSim.sln at '$SlnPath'."
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET SDK ('dotnet') was not found on PATH."
}

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $RepoRoot "dist\DesignSimAI"
}

if (-not $SkipBuild) {
    Write-Host "[1/5] Building DesignSim.sln (Release|x64)..."
    & dotnet build $SlnPath -c Release -p:Platform=x64 --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "Release|x64 build failed with exit code $LASTEXITCODE."
    }
}

$ReleaseBin = Join-Path $PluginRoot "DesignSim.Plugin\bin\x64\Release\net10.0-windows"
if (-not (Test-Path $ReleaseBin)) {
    throw "Expected Release output directory does not exist: '$ReleaseBin'."
}

$RequiredFiles = @(
    "DesignSim.Plugin.dll",
    "DesignSim.CadEngine.dll",
    "DesignSim.Core.dll",
    "DesignSim.Plugin.deps.json",
    "DesignSim.Plugin.config.json",
    "DesignSim.Plugin.config.example.json"
)

foreach ($file in $RequiredFiles) {
    $full = Join-Path $ReleaseBin $file
    if (-not (Test-Path $full)) {
        throw "Missing required Release artifact: '$full'."
    }
}

Write-Host "[2/5] Preparing portable package directory '$OutputDir'..."
if (Test-Path $OutputDir) {
    Remove-Item -Path $OutputDir -Recurse -Force
}

$PkgPluginDir = Join-Path $OutputDir "plugin"
$BundleRoot = Join-Path $OutputDir "DesignSimAI.bundle"
$BundleWinDir = Join-Path $BundleRoot "Contents\Windows"
New-Item -ItemType Directory -Path $PkgPluginDir -Force | Out-Null
New-Item -ItemType Directory -Path $BundleWinDir -Force | Out-Null

foreach ($file in $RequiredFiles) {
    $src = Join-Path $ReleaseBin $file
    Copy-Item -Path $src -Destination (Join-Path $PkgPluginDir $file) -Force
    Copy-Item -Path $src -Destination (Join-Path $BundleWinDir $file) -Force
}

Write-Host "[3/5] Writing AutoCAD ApplicationPlugins bundle metadata & portable docs..."
$PackageContentsXml = @"
<?xml version="1.0" encoding="utf-8"?>
<ApplicationPackage SchemaVersion="1.0"
                    AutodeskProduct="AutoCAD"
                    Name="DesignSim AI"
                    Description="AI-assisted parametric CAD sidebar and native Solid3d generator for AutoCAD 2026"
                    AppVersion="1.0.0"
                    ProductCode="{9F46B6D0-45B2-4F4A-A2CE-7D6C8A202601}"
                    UpgradeCode="{B25E8A14-7D1E-433B-9C45-38F0A5202602}"
                    Author="DesignSim AI Team">
  <CompanyDetails Name="DesignSim AI" />
  <RuntimeRequirements OS="Win64" Platform="AutoCAD*" SeriesMin="R25.0" SeriesMax="R25.1" />
  <Components Description="DesignSim AI AutoCAD 2026 Managed .NET Plugin">
    <RuntimeRequirements OS="Win64" Platform="AutoCAD*" SeriesMin="R25.0" SeriesMax="R25.1" />
    <ComponentEntry AppName="DesignSimAI"
                    Version="1.0.0"
                    ModuleName="./Contents/Windows/DesignSim.Plugin.dll"
                    AppDescription="Loads DESIGNSIM dockable engineering sidebar (optional bundle packaging; native autoload verification deferred to master testing)"
                    LoadOnCommandInvocation="True">
      <Commands GroupName="DESIGNSIM_COMMANDS">
        <Command Local="DESIGNSIM" Global="DESIGNSIM" />
      </Commands>
    </ComponentEntry>
  </Components>
</ApplicationPackage>
"@
Set-Content -Path (Join-Path $BundleRoot "PackageContents.xml") -Value $PackageContentsXml -Encoding UTF8

$InstallMd = @"
# DesignSim AI — Portable Plugin Installation

## Prerequisites
- Windows 10/11 x64
- AutoCAD 2026 (x64, .NET 8 / .NET 10 managed runtime matching AutoCAD 2026.1+)
- Running DesignSim AI FastAPI backend (`http://127.0.0.1:8000` by default)

## Recommended NETLOAD Installation
1. Copy the entire `plugin\` folder to a local location (for example, `C:\ProgramData\DesignSimAI\plugin\`).
2. Keep `DesignSim.Plugin.dll`, `DesignSim.CadEngine.dll`, `DesignSim.Core.dll`, `DesignSim.Plugin.deps.json`, and `DesignSim.Plugin.config.json` in the **same directory**.
3. Open a metric AutoCAD 2026 drawing.
4. Run `NETLOAD` and select `DesignSim.Plugin.dll`.
5. If prompted by AutoCAD security, choose **Load Once** or **Always Load** only for verified builds (do NOT disable `SECURELOAD`).
6. Run `DESIGNSIM` to open the dockable DesignSim AI sidebar.

## Optional AutoCAD Bundle
`DesignSimAI.bundle\` is included for `%ProgramData%\Autodesk\ApplicationPlugins\DesignSimAI.bundle` deployment testing (`LoadOnCommandInvocation=True`). Native bundle autoloading requires combined AutoCAD manual verification.
"@
Set-Content -Path (Join-Path $OutputDir "INSTALL.md") -Value $InstallMd -Encoding UTF8

$ConfigMd = @"
# DesignSim AI — Plugin Configuration

Edit `plugin\DesignSim.Plugin.config.json` (keep `DesignSim.Plugin.config.example.json` as reference):

```json
{
  "backend_url": "http://127.0.0.1:8000",
  "request_timeout_seconds": 60,
  "health_check_timeout_seconds": 5,
  "readonly_retry_count": 1,
  "log_level": "Info"
}
```

- `backend_url`: FastAPI base URL (`http://` or `https://`). Overridden if `DESIGNSIM_BACKEND_URL` environment variable is set to a valid HTTP/HTTPS URL.
- `request_timeout_seconds`: Allowed range `5..300` (default `60`).
- `health_check_timeout_seconds`: Allowed range `1..30` (default `5`).
- `readonly_retry_count`: Bounded retries for GET requests only (`0..2`, default `1`). POST mutations never retry automatically.
- `log_level`: `Debug`, `Info`, `Warning`, or `Error`. Logs are written safely to `%LOCALAPPDATA%\DesignSimAI\logs\designsim-plugin.log` (capped at 1 MB with `.1` backup rotation).
- AI provider API keys remain strictly on the backend and must never be added to plugin configuration.
"@
Set-Content -Path (Join-Path $OutputDir "CONFIGURATION.md") -Value $ConfigMd -Encoding UTF8

$TroubleshootMd = @"
# DesignSim AI — Quick Troubleshooting

- **DESIGNSIM command not found**: Verify `DesignSim.Plugin.dll` loaded via `NETLOAD` and `DesignSim.CadEngine.dll` + `DesignSim.Core.dll` sit beside it.
- **Missing assembly / version mismatch**: Ensure target AutoCAD matches `net10.0-windows` (`acdbmgd.runtimeconfig.json` in AutoCAD 2026 folder).
- **Old DLL stays loaded after rebuild**: AutoCAD cannot unload a .NET assembly mid-session. Save open drawings, close AutoCAD completely, replace files, and restart AutoCAD.
- **Backend offline in sidebar**: Confirm FastAPI Uvicorn is running on `backend_url` (`GET /health`) and click **Reconnect**.
- **AI unavailable while backend online**: Backend deterministic validation/history/restore still operate; verify Ollama or backend AI config on the FastAPI host.
- **Pending synchronization (`Failed`)**: Click **Retry Sync** in Revision History to confirm the revision idempotently without regenerating CAD geometry.
- **Logs location**: Inspect `%LOCALAPPDATA%\DesignSimAI\logs\designsim-plugin.log`.
"@
Set-Content -Path (Join-Path $OutputDir "TROUBLESHOOTING.md") -Value $TroubleshootMd -Encoding UTF8

Write-Host "[4/5] Generating RELEASE_MANIFEST.json with SHA-256 hashes..."
$GitCommit = ""
$HasUncommitted = $false
try {
    $GitCommit = (& git -C $RepoRoot rev-parse HEAD 2>$null | Out-String).Trim()
    $GitStatus = (& git -C $RepoRoot status --porcelain 2>$null | Out-String).Trim()
    $HasUncommitted = -not [string]::IsNullOrWhiteSpace($GitStatus)
} catch {
    $GitCommit = "unknown"
}

$AsmVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $PkgPluginDir "DesignSim.Plugin.dll")).FileVersion
if ([string]::IsNullOrWhiteSpace($AsmVersion)) { $AsmVersion = "1.0.0.0" }

$FileHashes = [ordered]@{}
foreach ($file in $RequiredFiles) {
    $rel = "plugin/$file"
    $hash = (Get-FileHash -Path (Join-Path $PkgPluginDir $file) -Algorithm SHA256).Hash
    $FileHashes[$rel] = $hash
}
$ManifestObject = [ordered]@{
    product_name = "DesignSim AI AutoCAD Plugin"
    product_version = $AsmVersion
    build_configuration = "Release"
    target_framework = "net10.0-windows"
    platform = "x64"
    target_autocad_version = "AutoCAD 2026"
    git_commit = $GitCommit
    contains_uncommitted_changes = $HasUncommitted
    build_timestamp_utc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
    plugin_assembly = "plugin/DesignSim.Plugin.dll"
    required_dependencies = @("plugin/DesignSim.CadEngine.dll", "plugin/DesignSim.Core.dll", "plugin/DesignSim.Plugin.deps.json")
    configuration_files = @("plugin/DesignSim.Plugin.config.json", "plugin/DesignSim.Plugin.config.example.json")
    optional_bundle = "DesignSimAI.bundle/PackageContents.xml"
    file_hashes = $FileHashes
    known_limitations = @(
        "Native AutoCAD 2026 manual NETLOAD, PaletteSet UI scaling, Solid3d MASSPROP, and bundle autoloading are deferred to Day 6 combined master verification.",
        "Drawing-to-design context persistence across full AutoCAD process restarts uses backend SQLite Saved Designs history reload rather than automatic DWG reopen auto-attach."
    )
}
$ManifestJson = $ManifestObject | ConvertTo-Json -Depth 5
Set-Content -Path (Join-Path $OutputDir "RELEASE_MANIFEST.json") -Value $ManifestJson -Encoding UTF8

$CadEngineVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $PkgPluginDir "DesignSim.CadEngine.dll")).FileVersion
if ([string]::IsNullOrWhiteSpace($CadEngineVersion)) { $CadEngineVersion = "1.0.0.0" }
$CadCapabilityManifest = [ordered]@{
    engine_version = $CadEngineVersion
    target_framework = "net10.0-windows"
    platform = "x64"
    supported_autocad_version = "AutoCAD 2026"
    supported_model_types = @(
        "rectangular_plate",
        "mounting_plate",
        "box",
        "cylinder",
        "l_bracket",
        "circular_flange",
        "square_plate",
        "circular_plate",
        "hollow_cylinder"
    )
    supported_parameter_schema = "DesignSpecification schema_version 1.0 (mm canonical units)"
    supported_units = @("mm")
    supported_hole_layouts = @(
        "zero_holes",
        "four_corner_symmetric_edge_offset",
        "center_single_hole",
        "explicit_hole_positions",
        "flange_bolt_circle_pcd"
    )
    supported_transformations = @(
        "rigid_translation_3d",
        "rigid_rotation_z_degrees"
    )
    supported_export_formats = @("dwg", "dxf")
    geometry_tolerance = [ordered]@{
        dimension_tolerance_mm = 1e-6
        min_dimension_mm = 0.0001
        max_dimension_mm = 100000.0
        max_hole_count = 64
        volume_verification_absolute_mm3 = 0.01
        volume_verification_relative = 1e-5
    }
    assembly_hash = $FileHashes["plugin/DesignSim.CadEngine.dll"]
    known_limitations = @(
        "Non-uniform scaling, mirroring, and out-of-plane 3D rotation are explicitly rejected to preserve parametric integrity.",
        "Live native Solid3d MASSPROP, Boolean operations, placement preservation, and Wblock export require AutoCAD 2026 master integration testing."
    )
}
Set-Content -Path (Join-Path $OutputDir "CAD_ENGINE_MANIFEST.json") -Value ($CadCapabilityManifest | ConvertTo-Json -Depth 5) -Encoding UTF8

Write-Host "[5/5] Verifying package closure..."
$BannedPatterns = @("*Tests*", "AcCoreMgd*", "AcDbMgd*", "AcMgd*", "AdWindows*", "*.env", "*.db")
$AllPackaged = Get-ChildItem -Path $OutputDir -Recurse -File
foreach ($pat in $BannedPatterns) {
    $bad = $AllPackaged | Where-Object { $_.Name -like $pat }
    if ($bad) {
        throw "Banned file found in deployment package: $($bad.FullName)"
    }
}

Write-Host "Package ready at: $OutputDir"
Get-ChildItem -Path $PkgPluginDir | Select-Object Name, Length | Format-Table -AutoSize
