# M1 — Bootstrap: repo, solution, CI, empty game boots

**Goal:** a repository where every later milestone has rails: solution builds, tests run, the float-ban is enforced mechanically, an empty Godot scene boots and calls into SimCore, and progress/decision tracking files exist.

**Definition of Done (milestone):**
- [ ] `git init` done; `.gitignore` covers Godot 4 (`.godot/`), .NET (`bin/`, `obj/`), Blender temp, `*.import` stays tracked? (No — Godot 4 uses `.godot/`; keep `*.import` files tracked under `game/assets/`.)
- [ ] `dotnet build` and `dotnet test` succeed from repo root (solution `Entrenched.sln`).
- [ ] Godot 4.7+ .NET project in `game/` opens and runs: a scene printing SimCore's version string via a C# script (proves the project reference works).
- [ ] CI-style local gate script `tools/gate.ps1` runs: build + tests + float-ban scan; exits nonzero on any failure.
- [ ] `docs/plan/PROGRESS.md` and `docs/DECISIONS.md` exist and are seeded.

## Tasks

### T1 — Solution & projects
Create:
- `sim/SimCore/SimCore.csproj` — `net8.0`, `LangVersion latest`, `Nullable enable`, `TreatWarningsAsErrors true`, `AllowUnsafeBlocks false`. No package references (keep the core dependency-free; xunit lives in the test project).
- `sim/SimCore.Tests/SimCore.Tests.csproj` — xunit + `Microsoft.NET.Test.Sdk`; references SimCore.
- `sim/SimCli/SimCli.csproj` — console app, references SimCore.
- `Entrenched.sln` at repo root referencing all three (the Godot csproj joins in T3).
- `sim/SimCore/SimInfo.cs`: `public static class SimInfo { public const string Version = "0.1.0"; public const int StateVersion = 1; }` (`StateVersion` gates save/replay compat from day one).

### T2 — Godot project
- Install target: Godot 4.7+ **.NET edition** (record exact version in DECISIONS.md).
- `game/project.godot` — project name Entrenched; renderer: Forward+ is fine for 2D... **use `gl_compatibility` only if targeting very old GPUs; default: Forward+** (decision logged; revisit at M6).
- `game/Entrenched.Game.csproj` (created by Godot) gets `<ProjectReference Include="../sim/SimCore/SimCore.csproj" />`.
- `game/scenes/Boot.tscn` + `game/scripts/Boot.cs`: `GD.Print($"SimCore {SimInfo.Version}");` on `_Ready`. Set as main scene.
- Verify: `godot --headless --path game --quit` runs and prints the line (this exact command becomes the presentation smoke test in the gate script).

### T3 — Float ban & analyzer gate
`tools/gate.ps1` (PowerShell 5.1-compatible) steps:
1. `dotnet build Entrenched.sln -warnaserror`
2. `dotnet test sim/SimCore.Tests`
3. **Float scan:** regex scan of `sim/SimCore/**/*.cs` for forbidden tokens: `\bfloat\b`, `\bdouble\b`, `\bdecimal\b`, `MathF`, `System\.Math` (allow `Math.BigMul`? No — not needed with Int128; keep banned), `new Random`, `System\.Random`, `DateTime`, `Stopwatch`, `Environment\.TickCount`, `Guid`, `GetHashCode\(\)`, `\.ToString\(\)` in files under `Core|Move|Combat|Econ|AI` (ToString allowed only in `Serialize/Debug*.cs` and files ending `Debug.cs`).
   - Allowlist mechanism: a line ending in `// SIM-SAFE: <reason>` is skipped; the scan prints every allowlisted line for review.
4. Print `GATE PASS` / fail nonzero.
Add `tools/gate.ps1` invocation instructions to CLAUDE.md (M-final). If/when a GitHub remote is added, mirror this as `.github/workflows/gate.yml` (ubuntu + windows matrix — cross-OS determinism checks become meaningful once M2-T9 exists).

### T4 — Tracking files
- `docs/plan/PROGRESS.md`: table per milestone task: `[ ] M2-T1 — Fix64 — (date, agent, note)`. Seed all tasks from plan files M1–M11 + 12.
- `docs/DECISIONS.md`: append-only log, seeded with the locked decisions from `00-ground-rules.md` §1 (copy the table, add dates).

## Pitfalls
- Do NOT add Godot NuGet packages to SimCore or SimCore.Tests. If a test "needs" Godot, the code under test is in the wrong project.
- Don't let `dotnet format`/IDE auto-add `using System.Linq;` in SimCore files — the gate doesn't catch usings, only usage; still, keep them out.
- Windows line endings: add `.gitattributes` with `* text=auto eol=lf` except `*.ps1 eol=crlf` — serializer golden files (M2) must never be corrupted by EOL translation: mark `*.bin binary`, `*.replay binary`.
- The Godot editor rewrites project files; commit `game/` changes separately from `sim/` changes so sim diffs stay reviewable.
