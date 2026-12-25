<#
  tools/release.ps1 — the release build pipeline (M11-T5).

  Steps
    1. Refuse to build unless the determinism gate passes AGAINST THE SHIPPING DATA. A
       last-minute data edit that skipped CI is exactly how launch-day desyncs happen.
    2. Stamp the version.
    3. Stage data/ under the Godot project so res://data resolves in an exported build.
    4. Export the three desktop targets.
    5. Write a manifest: version, data checksum, golden hash, git commit.
    6. Check the provenance log covers every shipped asset.

  Requires: dotnet, godot (with export templates installed), git.
#>
[CmdletBinding()]
param(
    [string]$Version = "0.1.0",
    [string]$OutDir = "out/release",
    [switch]$SkipGate,
    [switch]$SkipExport
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

function Fail([string]$message) {
    Write-Host "RELEASE ABORTED: $message" -ForegroundColor Red
    exit 1
}

Write-Host "Entrenched release $Version" -ForegroundColor Cyan

# ------------------------------------------------------------------- 1. gate ---
if (-not $SkipGate) {
    Write-Host "`n[1/6] determinism gate against the shipping data" -ForegroundColor Cyan
    & powershell -NoProfile -File "$root\tools\gate.ps1"
    if ($LASTEXITCODE -ne 0) { Fail "the gate is not green" }

    & dotnet run --project "$root\sim\SimCli\SimCli.csproj" --nologo -c Release -- validate
    if ($LASTEXITCODE -ne 0) { Fail "data/ failed validation" }
} else {
    Write-Host "`n[1/6] gate SKIPPED — do not ship a build made this way" -ForegroundColor Yellow
}

# ---------------------------------------------------------------- 2. version ---
Write-Host "`n[2/6] version stamp" -ForegroundColor Cyan
$simInfo = Get-Content "$root\sim\SimCore\SimInfo.cs" -Raw
if ($simInfo -notmatch [regex]::Escape("Version = `"$Version`"")) {
    Write-Host "  SimInfo.Version does not match -Version $Version" -ForegroundColor Yellow
    Write-Host "  Update sim/SimCore/SimInfo.cs and re-run; the version is part of the handshake." -ForegroundColor Yellow
    Fail "version mismatch"
}

# ------------------------------------------------------------------- 3. data ---
Write-Host "`n[3/6] staging data/ under the Godot project" -ForegroundColor Cyan
$gameData = "$root\game\data"
if (Test-Path $gameData) { Remove-Item $gameData -Recurse -Force }
Copy-Item "$root\data" $gameData -Recurse
Write-Host "  staged $((Get-ChildItem $gameData -Recurse -File).Count) files"

# ----------------------------------------------------------------- 4. export ---
$targets = @(
    @{ Preset = "Windows Desktop"; Out = "$OutDir/windows/Entrenched.exe" },
    @{ Preset = "Linux/X11";       Out = "$OutDir/linux/Entrenched.x86_64" },
    @{ Preset = "macOS";           Out = "$OutDir/macos/Entrenched.zip" }
)

if (-not $SkipExport) {
    Write-Host "`n[4/6] godot exports" -ForegroundColor Cyan
    $godot = Get-Command godot -ErrorAction SilentlyContinue
    if ($godot -eq $null) { Fail "godot is not on PATH" }

    foreach ($t in $targets) {
        $full = Join-Path $root $t.Out
        New-Item -ItemType Directory -Force -Path (Split-Path $full) | Out-Null
        Write-Host "  $($t.Preset) -> $($t.Out)"
        & godot --headless --path "$root\game" --export-release $t.Preset $full
        if ($LASTEXITCODE -ne 0) { Fail "export failed for $($t.Preset)" }
    }
} else {
    Write-Host "`n[4/6] exports SKIPPED" -ForegroundColor Yellow
}

# --------------------------------------------------------------- 5. manifest ---
Write-Host "`n[5/6] manifest" -ForegroundColor Cyan
$commit = (& git rev-parse HEAD).Trim()
$dirty = (& git status --porcelain)
$goldenPath = "$root\sim\SimCore.Tests\pins\golden_hash.txt"
$golden = "UNRECORDED"
if (Test-Path $goldenPath) {
    $golden = (Get-Content $goldenPath | Where-Object { $_ -notmatch '^\s*#' -and $_.Trim() -ne '' } | Select-Object -First 1)
}

$manifestDir = Join-Path $root $OutDir
New-Item -ItemType Directory -Force -Path $manifestDir | Out-Null
$manifest = @"
Entrenched $Version
commit        $commit
working tree  $(if ($dirty) { "DIRTY - do not ship" } else { "clean" })
golden hash   $golden
built         (stamp added by CI; this script stays clock-free so it is reproducible)
"@
Set-Content -Path (Join-Path $manifestDir "MANIFEST.txt") -Value $manifest -Encoding utf8
Write-Host $manifest

if ($dirty) { Fail "the working tree is dirty" }

# ------------------------------------------------------------- 6. provenance ---
Write-Host "`n[6/6] asset provenance" -ForegroundColor Cyan
$provenance = "$root\docs\art\provenance.csv"
$assets = "$root\game\assets"

if (-not (Test-Path $provenance)) {
    Write-Host "  docs/art/provenance.csv is missing." -ForegroundColor Yellow
    Write-Host "  An asset without a provenance row does not ship (plan 12-T7): the log backs" -ForegroundColor Yellow
    Write-Host "  the Steam AI disclosure and the copyright posture." -ForegroundColor Yellow
    if (Test-Path $assets) { Fail "assets exist but there is no provenance log" }
} elseif (Test-Path $assets) {
    $logged = @{}
    Import-Csv $provenance | ForEach-Object { $logged[$_.file] = $true }

    $missing = @()
    Get-ChildItem $assets -Recurse -File | ForEach-Object {
        $rel = $_.FullName.Substring($root.Length + 1).Replace('\', '/')
        if (-not $logged.ContainsKey($rel)) { $missing += $rel }
    }
    if ($missing.Count -gt 0) {
        Write-Host "  $($missing.Count) shipped asset(s) have no provenance row:" -ForegroundColor Red
        $missing | Select-Object -First 20 | ForEach-Object { Write-Host "    $_" -ForegroundColor Red }
        Fail "provenance log is incomplete"
    }
    Write-Host "  every shipped asset has a provenance row"
} else {
    Write-Host "  no assets yet (placeholder art is drawn in code)"
}

Write-Host "`nRELEASE OK -> $OutDir" -ForegroundColor Green
exit 0
