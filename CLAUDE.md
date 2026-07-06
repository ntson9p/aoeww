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
Planning complete (docs/), implementation not started. First implementation task: `docs/plan/01-M1-bootstrap.md` T1.
