# Entrenched

**Age of Empires II's economy, ages and counter system, transplanted into 1914-1918.**

You start with cavalry scouts and riflemen in open fields, entrench through 1915-16, and end
the game breaking trench lines with tanks, stormtroopers and railway guns.

## The one-sentence architecture

`SimCore` — pure C#, fixed-point, deterministic, zero engine references — simulates everything.
Godot renders it and submits `Command` objects. Every consumer (renderer, multiplayer, replays,
saves, the AI, balance batches) is just another producer of Commands and reader of `SimState`.

If a change would violate that sentence, stop and re-read `docs/plan/00-ground-rules.md`.

## Layout

| Path | What it is |
|---|---|
| `sim/SimCore` | The game. No Godot, no floating point, no wall clock. |
| `sim/SimCore.Tests` | xunit, the TestWorld DSL, and the determinism gate. |
| `sim/SimCli` | Headless runner: determinism, replays, perf, validation, AI battles, save diffs. |
| `sim/NetCode` | Lockstep scheduler and transports. Wraps the sim; never edits it. |
| `game/` | Godot 4 project. Presentation ONLY. |
| `data/` | All gameplay content as JSON. Balance lives here, never in code. |
| `docs/` | `DESIGN.md` (what the player experiences), `plan/` (how it gets built), `DECISIONS.md`. |
| `tools/` | The gate script, the balance report, the release pipeline. |

## Getting started

```
powershell -File tools/gate.ps1              # build + determinism scan + tests + sim gate
dotnet run --project sim/SimCli -- validate  # load and check data/
dotnet run --project sim/SimCli -- pin --write   # record the pinned constants (once)
godot --headless --path game --quit          # presentation smoke test
```

`tools/gate.ps1` must pass before any task is "done". It is not advisory.

## Reading order for a new contributor

1. `docs/plan/00-ground-rules.md` — the determinism law. Every multiplayer desync, corrupted
   save and broken replay traces back to breaking one of its rules.
2. `docs/DESIGN.md` — the product spec.
3. `docs/plan/README.md` — the milestone index and the task protocol.
4. `docs/AGENT-REPORT.md` — the current state of the work, honestly.

## Current status

See `docs/plan/PROGRESS.md`. Short version: the whole plan is written — sim, presentation, AI,
multiplayer, editor, three campaigns, tooling — but it was all written under a no-build
constraint, so **nothing has been compiled yet**. Getting the gate green is job one;
`docs/AGENT-REPORT.md` has the punch list, and its last section is the current state.

## Two rules that are not negotiable

- **Never weaken a hash or golden test to make it pass.** Hashes have no tolerance. Find the
  nondeterminism; the ground rules list the suspects in order.
- **No Red Cross emblem anywhere.** The red cross on white is protected under the Geneva
  Conventions. Medics use a white armband and a green cross.
