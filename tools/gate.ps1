<#
  tools/gate.ps1 — THE gate. Nothing is "done" until this exits 0.

  Steps
    1. build     : dotnet build Entrenched.sln -warnaserror
    2. float ban : regex scan of sim/SimCore for the determinism-hostile token list
    3. test      : dotnet test sim/SimCore.Tests
    4. sim gate  : simcli determinism  (M2-T10 onwards)
    5. godot     : optional headless smoke test (-IncludeGame or when godot is on PATH)

  PowerShell 5.1 compatible on purpose (Windows default shell, no pwsh required).

  Options
    -SkipTests        build + scan only (fast inner loop)
    -IncludeGame      also build game/Entrenched.Game.csproj and run the Godot smoke test
    -UpdateGolden     regenerate pinned constants after a deliberate sim change
#>
[CmdletBinding()]
param(
    [switch]$SkipTests,
    [switch]$IncludeGame,
    [switch]$UpdateGolden
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$script:Failures = New-Object System.Collections.ArrayList

function Write-Step([string]$text) {
    Write-Host ""
    Write-Host "=== $text ===" -ForegroundColor Cyan
}

function Add-Failure([string]$text) {
    [void]$script:Failures.Add($text)
    Write-Host "FAIL: $text" -ForegroundColor Red
}

# ---------------------------------------------------------------- 1. build ---
Write-Step "1/5 build"
& dotnet build "$root\Entrenched.sln" -warnaserror --nologo
if ($LASTEXITCODE -ne 0) { Add-Failure "dotnet build Entrenched.sln" }

if ($IncludeGame) {
    & dotnet build "$root\game\Entrenched.Game.csproj" --nologo
    if ($LASTEXITCODE -ne 0) { Add-Failure "dotnet build game/Entrenched.Game.csproj" }
}

# ------------------------------------------------------- 2. float-ban scan ---
Write-Step "2/5 determinism token scan (sim/SimCore)"

# Each rule: Pattern, Label, and an optional path filter (regex over the repo-relative path).
$rules = @(
    @{ P = '\bfloat\b';              L = 'float'                   ; Path = $null },
    @{ P = '\bdouble\b';             L = 'double'                  ; Path = $null },
    @{ P = '\bdecimal\b';            L = 'decimal'                 ; Path = $null },
    @{ P = '\bMathF\b';              L = 'MathF'                   ; Path = $null },
    @{ P = 'System\.Math';           L = 'System.Math'             ; Path = $null },
    @{ P = 'new\s+Random';           L = 'new Random'              ; Path = $null },
    @{ P = 'System\.Random';         L = 'System.Random'           ; Path = $null },
    @{ P = '\bDateTime\b';           L = 'DateTime'                ; Path = $null },
    @{ P = '\bStopwatch\b';          L = 'Stopwatch'               ; Path = $null },
    @{ P = 'Environment\.TickCount'; L = 'Environment.TickCount'   ; Path = $null },
    @{ P = '\bGuid\b';               L = 'Guid'                    ; Path = $null },
    @{ P = 'GetHashCode\(\)';        L = 'GetHashCode()'           ; Path = $null },
    @{ P = 'System\.Linq';           L = 'System.Linq'             ; Path = $null },
    @{ P = '\.ToString\(\)';         L = 'ToString() in tick path' ; Path = '[\/](Core|Move|Combat|Econ|AI)[\/]' }
)

$simFiles = Get-ChildItem -Path "$root\sim\SimCore" -Filter *.cs -Recurse -File |
            Where-Object { $_.FullName -notmatch '[\/](bin|obj)[\/]' }

$violations = 0
$allowlisted = New-Object System.Collections.ArrayList

foreach ($file in $simFiles) {
    $rel = $file.FullName.Substring($root.Length + 1)

    # Files whose whole job is debug text output are exempt from the ToString rule.
    $isDebugFile = ($rel -match 'Debug[A-Za-z]*\.cs$') -or ($rel -match '[\/]Serialize[\/]')

    $lines = Get-Content -LiteralPath $file.FullName
    $inBlockComment = $false
    $lineNo = 0

    foreach ($rawLine in $lines) {
        $lineNo++
        $code = $rawLine

        # Strip comments before scanning: a banned word in prose is not a determinism bug,
        # and forcing agents to avoid the word "double" in English is a false-positive farm.
        if ($inBlockComment) {
            $end = $code.IndexOf('*/')
            if ($end -lt 0) { continue }
            $code = $code.Substring($end + 2)
            $inBlockComment = $false
        }
        $bs = $code.IndexOf('/*')
        if ($bs -ge 0) {
            $be = $code.IndexOf('*/', $bs)
            if ($be -ge 0) { $code = $code.Substring(0, $bs) + $code.Substring($be + 2) }
            else { $code = $code.Substring(0, $bs); $inBlockComment = $true }
        }
        $ls = $code.IndexOf('//')
        if ($ls -ge 0) { $code = $code.Substring(0, $ls) }

        if ([string]::IsNullOrWhiteSpace($code)) { continue }

        foreach ($rule in $rules) {
            if ($rule.Path -ne $null -and ($rel -notmatch $rule.Path)) { continue }
            if ($rule.L -eq 'ToString() in tick path' -and $isDebugFile) { continue }
            if ($code -match $rule.P) {
                if ($rawLine -match '//\s*SIM-SAFE:') {
                    [void]$allowlisted.Add("$rel($lineNo) [$($rule.L)] $($rawLine.Trim())")
                } else {
                    Write-Host ("BANNED [{0}] {1}({2}): {3}" -f $rule.L, $rel, $lineNo, $rawLine.Trim()) -ForegroundColor Red
                    $violations++
                }
            }
        }
    }
}

if ($allowlisted.Count -gt 0) {
    Write-Host "Allowlisted (// SIM-SAFE) — review these every time:" -ForegroundColor Yellow
    foreach ($a in $allowlisted) { Write-Host "  $a" -ForegroundColor DarkYellow }
}
if ($violations -gt 0) { Add-Failure "$violations determinism token violation(s) in sim/SimCore" }
else { Write-Host "token scan clean ($($simFiles.Count) files)" -ForegroundColor Green }

# ----------------------------------------------------------------- 3. test ---
if (-not $SkipTests) {
    Write-Step "3/5 tests"
    & dotnet test "$root\sim\SimCore.Tests\SimCore.Tests.csproj" --nologo -v minimal
    if ($LASTEXITCODE -ne 0) { Add-Failure "dotnet test sim/SimCore.Tests" }

    # -------------------------------------------------------- 4. sim gate ---
    Write-Step "4/5 simcli determinism"
    $cliArgs = @('run', '--project', "$root\sim\SimCli\SimCli.csproj", '--nologo', '-c', 'Debug', '--', 'determinism')
    if ($UpdateGolden) { $cliArgs += '--update-golden' }
    & dotnet @cliArgs
    if ($LASTEXITCODE -ne 0) { Add-Failure "simcli determinism" }
} else {
    Write-Host "(tests skipped)" -ForegroundColor DarkGray
}

# ---------------------------------------------------------------- 5. godot ---
$godot = Get-Command godot -ErrorAction SilentlyContinue
if ($IncludeGame -and $godot -ne $null) {
    Write-Step "5/5 godot headless smoke"
    & godot --headless --path "$root\game" --quit
    if ($LASTEXITCODE -ne 0) { Add-Failure "godot headless smoke test" }
} else {
    Write-Host ""
    Write-Host "(godot smoke test skipped; pass -IncludeGame with godot on PATH)" -ForegroundColor DarkGray
}

# --------------------------------------------------------------- verdict ---
Write-Host ""
if ($script:Failures.Count -eq 0) {
    Write-Host "GATE PASS" -ForegroundColor Green
    exit 0
} else {
    Write-Host "GATE FAIL" -ForegroundColor Red
    foreach ($f in $script:Failures) { Write-Host "  - $f" -ForegroundColor Red }
    exit 1
}
