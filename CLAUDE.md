# Entrenched — AI agent quick-start

AoE2-style RTS set in WWI. Godot 4.7+ (.NET) presentation over a **pure C# deterministic fixed-point simulation library** (`sim/SimCore`). You are probably here to implement a task from the plan.

## Read in this order (do not skip 1)
1. `docs/plan/00-ground-rules.md` — architecture & coding LAW (determinism rules; float ban in sim).
2. `docs/plan/README.md` — milestone index + task protocol.
3. Your milestone file (`docs/plan/0X-…`) — fully, then your task.
4. Only the `docs/DESIGN.md` sections your task cites (that file is the product spec).
5. `docs/plan/PROGRESS.md` — what's done; tick your task when its DoD passes.

## The one-sentence architecture
SimCore (no Godot refs, no floats, fixed-point Fix64, tick-based) simulates everything; Godot only renders state and submits Commands; multiplayer/replays/saves/AI/balance-tests are all just command streams — if your change breaks that sentence, stop and re-read the ground rules.

## Commands you will use
- Build+test+float-ban gate: `powershell -File tools/gate.ps1` (must pass before any task is "done")
- Tests only: `dotnet test sim/SimCore.Tests`
- Determinism check: `dotnet run --project sim/SimCli -- determinism`
- Godot smoke test: `godot --headless --path game --quit`

## Hard rules most often broken (full list: ground rules §3)
- No float/double/Random/DateTime/LINQ-in-tick-path anywhere under `sim/SimCore` — gate.ps1 scans for them.
- All sim randomness = `SimState.Rng` (PCG32); all sim time = the tick counter.
- Iteration/sort order is part of the spec: ascending slot order; comparers end with an id tiebreak.
- Systems are stateless static classes — ALL state lives in `SimState` (or save/load breaks).
- Never weaken a hash/golden test to make it pass; find the nondeterminism (suspect list: M2 pitfalls).
- Fixed-point values in JSON data are quoted strings (`"speed": "1.25"`), never bare numbers.
- Record irreversible/ambiguous choices in `docs/DECISIONS.md` (append-only).

## Repo map
`sim/SimCore` game logic · `sim/SimCore.Tests` xunit + determinism gate · `sim/SimCli` headless runner (replays, AI battles, perf, balance) · `game/` Godot project (presentation ONLY) · `data/` all gameplay content JSON · `docs/` design + plan + research · `tools/` gate script, render rig, packers.

## Current status

**The implementation is written end to end (2026-08-24) and has NEVER BEEN COMPILED** — that
session ran under an explicit no-build constraint. Every task in the plan is now done or
partially done except two that need a human: the M6-T9 vertical slice gate, and 12-T3 3D
sourcing validation.

Written: the deterministic sim core, map and movement, combat, economy, the Godot presentation
layer, the in-sim AI, lockstep multiplayer over both a loopback and a real TCP transport, the
scenario editor and trigger runtime, three campaigns totalling 16 missions, options and
accessibility, and the asset-pipeline tooling. `data/` carries the full German and French
rosters.

**Before doing anything else: run `powershell -File tools/gate.ps1` and get it green.**
Then `dotnet run --project sim/SimCli -- pin --write` to record the golden hash and the RNG
sequence (they ship as `PENDING`).

`docs/AGENT-REPORT.md` is the handover: what exists, the decisions taken, the known gaps, where
the compile errors probably are, and what to do next. `docs/plan/PROGRESS.md` marks every ticked
box as provisional until the gate passes.

The next real milestone is **M6-T9, the Vertical Slice gate** (`docs/SLICE-REVIEW.md`) — a human
protocol, and nothing else should be polished until its Q1 is a clear yes.

The single most valuable thing after the gate: **play tutorial mission 2 (Le Cateau) at two
difficulties.** It is the first content whose *feel* is a design claim rather than a mechanical
one, and fifteen other missions are built on top of that claim.
