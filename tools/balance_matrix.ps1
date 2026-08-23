<#
  tools/balance_matrix.ps1 — the nightly balance matrix (M11-T1).

  Runs every faction pair over every map at one difficulty, writes one CSV per cell, and hands
  the lot to tools/balance_report.py.

      powershell -File tools/balance_matrix.ps1 -Games 40

  WORKFLOW LAW (plan M11-T1): balance changes edit data/ only, and each change is ONE commit
  whose message carries the before/after matrix rows. Never tune two interacting systems in the
  same commit — suppression numbers and MG cost together produce a delta nobody can read.

  AI-vs-AI is a SMOKE TEST, not truth. It catches magnitude errors and never-used content;
  human playtests decide feel. Do not chase 50.0% mirrors: soft-counter webs oscillate, and the
  band this reports on is 45-55%.
#>
[CmdletBinding()]
param(
    [int]$Games = 40,
    [string]$Difficulty = "captain",
    [string[]]$Maps = @(),
    [string[]]$Factions = @(),
    [string]$OutDir = "out/balance",
    [int]$CapMinutes = 60,
    [switch]$SkipReport
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

function Fail($message) {
    Write-Host "FAIL $message" -ForegroundColor Red
    exit 1
}

# Discover content from the data folder rather than hardcoding it: a new faction should join the
# matrix by existing, not by somebody remembering to edit this script.
if ($Factions.Count -eq 0) {
    $Factions = Get-ChildItem "$root\data\factions\*.json" | ForEach-Object { $_.BaseName }
}
if ($Maps.Count -eq 0) {
    $Maps = Get-ChildItem "$root\data\maps\*.json" | ForEach-Object { $_.BaseName }
}

if ($Factions.Count -lt 2) { Fail "need at least two factions, found $($Factions.Count)" }
if ($Maps.Count -lt 1) { Fail "no maps found in data/maps" }

New-Item -ItemType Directory -Force $OutDir | Out-Null

$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$runDir = Join-Path $OutDir $stamp
New-Item -ItemType Directory -Force $runDir | Out-Null

Write-Host "balance matrix: $($Factions.Count) factions x $($Maps.Count) maps x $Games games" -ForegroundColor Cyan
Write-Host "  output: $runDir"

$cells = 0
$failed = 0

foreach ($map in $Maps) {
    for ($i = 0; $i -lt $Factions.Count; $i++) {
        for ($j = $i; $j -lt $Factions.Count; $j++) {
            $a = $Factions[$i]
            $b = $Factions[$j]
            $name = "$map-$a-vs-$b.csv"
            $csv = Join-Path $runDir $name

            Write-Host "`n  $map : $a vs $b" -ForegroundColor Cyan
            $cells++

            & dotnet run --project "$root\sim\SimCli\SimCli.csproj" --nologo -c Release -- `
                ai-battle --p1 "${a}:${Difficulty}" --p2 "${b}:${Difficulty}" `
                --games $Games --map $map --cap $CapMinutes --csv $csv

            # A non-zero exit from ai-battle means a DESYNC, which is not a balance result at
            # all: the run keeps going so one bad cell does not cost the whole night, but the
            # matrix is reported as failed at the end.
            if ($LASTEXITCODE -ne 0) {
                Write-Host "    *** cell failed (desync or error) ***" -ForegroundColor Red
                $failed++
            }
        }
    }
}

Write-Host "`n$cells cells, $failed failed" -ForegroundColor Cyan

if (-not $SkipReport) {
    $python = Get-Command python -ErrorAction SilentlyContinue
    if ($null -eq $python) {
        Write-Host "python not found; skipping the report. CSVs are in $runDir" -ForegroundColor Yellow
    } else {
        Write-Host "`nreport:" -ForegroundColor Cyan
        & python "$root\tools\balance_report.py" (Get-ChildItem "$runDir\*.csv" | ForEach-Object { $_.FullName })
    }
}

if ($failed -gt 0) { exit 1 }
exit 0
