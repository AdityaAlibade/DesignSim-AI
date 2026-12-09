<#
.SYNOPSIS
    Read-only + deterministic smoke test against a running DesignSim AI backend server.
#>
[CmdletBinding()]
param(
    [string]$BaseUrl = "http://127.0.0.1:8000",
    [switch]$IncludeLiveAi
)

$ErrorActionPreference = "Stop"
$base = $BaseUrl.TrimEnd("/")

Write-Host "[Smoke Test] Probing $base ..."

$root = Invoke-RestMethod -Uri "$base/" -TimeoutSec 5
if ($root.status -ne "running") { throw "Unexpected root status: $($root.status)" }
Write-Host "[PASS] GET / -> $($root.service) v$($root.version)"

$health = Invoke-RestMethod -Uri "$base/health" -TimeoutSec 5
if (-not $health.database_connected) { throw "Database is not connected on /health: $($health | ConvertTo-Json -Compress)" }
Write-Host "[PASS] GET /health -> status=$($health.status) provider=$($health.ai_provider) provider_ready=$($health.provider_ready) db_ver=$($health.database_schema_version)"

$openapi = Invoke-RestMethod -Uri "$base/openapi.json" -TimeoutSec 5
if (-not $openapi.paths."/validate") { throw "OpenAPI missing /validate route" }
Write-Host "[PASS] GET /openapi.json -> openapi=$($openapi.openapi)"

$specPayload = @{
    schema_version = "1.0"
    status = "ready"
    model_type = "mounting_plate"
    units = "mm"
    parameters = @{
        length = 100
        width = 60
        thickness = 5
        hole_diameter = 8
        hole_count = 4
        edge_offset = 10
    }
    material = "aluminium"
    missing_parameters = @()
    clarification_questions = @()
}

$valResp = Invoke-RestMethod -Method Post -Uri "$base/validate" -ContentType "application/json" -Body ($specPayload | ConvertTo-Json -Depth 6) -TimeoutSec 5
if (-not $valResp.valid) { throw "Reference mounting_plate failed /validate" }
Write-Host "[PASS] POST /validate -> valid=True"

$anaReq = @{ specification = $specPayload } | ConvertTo-Json -Depth 6
$anaResp = Invoke-RestMethod -Method Post -Uri "$base/analyze" -ContentType "application/json" -Body $anaReq -TimeoutSec 5
if ([Math]::Abs([double]$anaResp.net_volume_mm3 - 28994.690351) -gt 0.01) {
    throw "Unexpected /analyze net volume: $($anaResp.net_volume_mm3)"
}
Write-Host "[PASS] POST /analyze -> net_volume_mm3=$($anaResp.net_volume_mm3) mass_g=$($anaResp.estimated_mass_grams)"

$hist = Invoke-RestMethod -Uri "$base/history?limit=5" -TimeoutSec 5
if ($null -eq $hist.total) { throw "Invalid /history payload" }
Write-Host "[PASS] GET /history -> total=$($hist.total)"

if ($IncludeLiveAi) {
    $genBody = @{ prompt = "Create a rectangular aluminium plate with length 135 mm, width 75 mm and thickness 7 mm." } | ConvertTo-Json
    $genResp = Invoke-RestMethod -Method Post -Uri "$base/generate/text" -ContentType "application/json" -Body $genBody -TimeoutSec 45
    if ($genResp.status -ne "ready" -or $genResp.model_type -ne "rectangular_plate") {
        throw "Live /generate/text check failed: status=$($genResp.status) model_type=$($genResp.model_type)"
    }
    Write-Host "[PASS] POST /generate/text (live AI) -> 135x75x7 rectangular_plate ready"
}

Write-Host "[Smoke Test] ALL CHECKS PASSED."
