# Implementation Plan — Index & How To Use

This directory is the build plan for **Entrenched** (AoE2-style WWI RTS). It is written to be executed primarily by AI coding agents, including small/low-tier models. The plan compensates for that: the hardest and most core systems are specified down to data structures, function signatures, algorithms and test cases. Follow it literally.

## Reading order for any agent starting a task

1. **`00-ground-rules.md`** — non-negotiable architecture & coding law. Read every session.
2. **Your milestone file** (below) — read the whole file, then your task.
3. **Only the `docs/DESIGN.md` sections your task cites.** Do not re-design; DESIGN.md is the product spec, milestone files are the engineering spec.
4. **`PROGRESS.md`** — check what's done; tick your task when its Definition of Done is met.

If a milestone file and DESIGN.md conflict: the milestone file wins for *how*, DESIGN.md wins for *what the player experiences*. If genuinely ambiguous: implement the AoE2 behavior, and append the decision to `docs/DECISIONS.md`.

## Milestones

| File | Milestone | Detail level | Depends on |
|---|---|---|---|
| `01-M1-bootstrap.md` | M1 — Repo, solution, CI, empty game boots | normal | — |
| `02-M2-sim-core.md` | M2 — Deterministic sim core (fixed-point, state, commands, tick pipeline, replay, hashing) | **maximum** | M1 |
| `03-M3-map-movement.md` | M3 — Map, terrain, pathfinding, collision, formations, vision | **maximum** | M2 |
| `04-M4-combat.md` | M4 — Combat: damage, projectiles, suppression, cover/trenches, gas | **maximum** | M3 |
| `05-M5-economy-production.md` | M5 — Gathering, construction, production, techs, ages, market, capture points | high | M3 |
| `06-M6-presentation-slice.md` | M6 — Godot presentation layer + **Vertical Slice gate** | high | M2 (starts alongside M3–M5) |
| `07-M7-skirmish-ai.md` | M7 — In-sim skirmish AI (Sergeant→Marshal) | high | M4, M5 |
| `08-M8-multiplayer.md` | M8 — Lockstep multiplayer, relay server, desync tooling | **maximum** | M2 (protocol), M6 |
| `09-M9-editor-modding.md` | M9 — Map editor, trigger system, data modding | normal | M6 |
| `10-M10-campaign.md` | M10 — Campaign tooling + tutorial & 2 campaigns | normal | M9 |
| `11-M11-balance-release.md` | M11 — Balance harness, polish, release checklist | normal | M7, M8 |
| `12-asset-pipeline.md` | Parallel track — art/audio generation pipeline | high | independent |

Milestone = a stable, demonstrable capability. Within a milestone, tasks are ordered `T1..Tn` and each has a **Definition of Done (DoD)**. A task is not done until its DoD checklist passes, including tests.

## The one-sentence architecture

**`SimCore` (pure C#, fixed-point, deterministic, no engine references) simulates everything; Godot renders it and submits `Command` objects; every consumer — renderer, multiplayer, replays, save games, AI harness, balance batches — is just another producer/consumer of Commands and reader of SimState.**

If a change would violate that sentence, stop and re-read `00-ground-rules.md`.

## Task protocol for agents (summary; full version in 00-ground-rules §7)

- Write/extend the specified tests first when the task lists them.
- `dotnet test` (all green) + the determinism gate must pass before a task is "done".
- Touch only files the task lists (plus new files under paths it owns). Note any exception in the task's PROGRESS entry.
- Never introduce `float`/`double`/`Random`/`DateTime`/LINQ-in-tick-path into `sim/` — CI rejects it (M1 sets up the analyzer).
- Commit per task with message `M2-T3: <what>` style.
