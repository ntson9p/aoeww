# 00 — Ground Rules (read every session; violations are bugs by definition)

## 1. Locked technology decisions

| Decision | Choice | Why (evidence: docs/research/01, /02) |
|---|---|---|
| Engine | **Godot 4.7+ (.NET edition)**, desktop targets only (Win/Linux/macOS) | C# desktop export production-proven (Slay the Spire 2); best-in-class 2D pipeline; free/MIT. **C# web export does not exist** — never promise a web build. |
| Sim language | **C# (net8.0+) class library `SimCore`** with **zero Godot references** | Deterministic integer math cross-platform; testable headless; AI agents write C# well. |
| Numbers in sim | **Q32.32 fixed-point (`Fix64` over `long`)**, vendored from FixPointCS (fallback: inline impl in plan 02) | float/double are non-deterministic across CPUs/JITs; integer ops are exact. |
| Pathfinding/physics | **Our own** grid A* + flow fields + soft collision (plan 03) | Godot NavigationServer/physics are float-based and non-deterministic (verified — Godot issue #112976). **Never call them from sim logic.** |
| Networking | Deterministic lockstep, input-delay model; **host-collects-and-broadcasts** (Factorio model) over **LiteNetLib**; Steam Datagram Relay via Facepunch.Steamworks later | Only inputs cross the wire; bandwidth is tiny; relay avoids P2P NAT pain. (plan 08) |
| UI/rendering/audio | Godot scenes/servers, C# scripts in `game/` | Presentation may use floats freely — it never feeds numbers back into sim. |
| Data | JSON files under `data/`, loaded by SimCore at match start; schema-validated | Modding (§8) and balance tuning without recompiles. |
| Art | Pre-rendered 3D → 8-direction sprite sheets (plan 12) | Research 02 verdict; consistency + vehicles + relighting. |

Changing any locked decision requires an entry in `docs/DECISIONS.md` with justification — not a silent refactor.

## 2. Repository layout

```
aoeww/
  CLAUDE.md                  # agent quick-start (points here)
  docs/                      # DESIGN.md, plan/, research/, DECISIONS.md
  sim/
    SimCore/                 # THE GAME. Pure C#. No Godot, no IO except data loading via injected provider.
      Math/                  #   Fix64, FixVec2, FixMath, SimRng
      Core/                  #   Sim, SimState, Command types, EntityId, tick pipeline
      Map/                   #   grid, terrain, vision
      Move/                  #   pathfinding, flow fields, collision, formations
      Combat/                #   attacks, projectiles, suppression, cover, gas
      Econ/                  #   gathering, construction, production, tech, market, capture
      AI/                    #   skirmish AI (runs INSIDE the sim)
      Data/                  #   data-file POCOs + loader + validators
      Serialize/             #   binary state serializer, hasher, replay
    SimCore.Tests/           # xunit; includes the determinism gate
    SimCli/                  # headless runner: scenarios, replays, balance batches, perf
  game/                      # Godot 4 project (presentation only)
    scenes/  scripts/  assets/  shaders/
  data/                      # units.json, buildings.json, techs.json, armor_classes.json,
                             # factions/*.json, maps/*.json, locale/*.json
  tools/                     # Blender render rig, atlas packer, budget linter (python allowed here)
```

Dependency rule (enforced by project references + CI): `game → SimCore → nothing`. `SimCli → SimCore`. `SimCore.Tests → SimCore`. Nothing references `game`.

## 3. THE DETERMINISM LAW

The sim must produce **bit-identical state** given identical (data files, map seed, command stream) on any machine, any OS, any run. Every multiplayer desync, broken replay and corrupted save traces back to a violation of one of these rules:

1. **No `float`, `double`, `decimal` anywhere in `SimCore`.** All quantities are `int`, `long`, `Fix64`, or `FixVec2`. CI greps for the tokens (M1-T3). Presentation converts `Fix64 → float` at the view boundary only, one-way.
2. **No `System.Math`/`MathF` on non-integers, no `System.Random`, no `Guid`, no `DateTime`/`Stopwatch`/`Environment.TickCount` in SimCore.** Randomness exists only as `SimRng` instances stored inside `SimState`. Time exists only as the tick counter.
3. **No angles in sim.** Directions are `FixVec2`; comparisons use dot/cross products; "is target inside the MG's 120° arc" = `dot(facing, toTarget) > |toTarget| * COS_60` precomputed as Fix64 constant. This removes any need for trig and its LUT-correctness risk.
4. **Iteration order is part of the spec.** Entities are processed in ascending slot order. Pairwise interactions are processed ordered by `(min(idA,idB), max(idA,idB))`. **Never iterate a `Dictionary`/`HashSet` in a way that affects sim state** (lookup by key is fine). `string.GetHashCode()` is per-process randomized — never persist or order by it; data-string → int id mapping happens once at load, alphabetically.
5. **No LINQ, no `foreach` over lazy sequences, no allocation in per-tick paths.** Explicit `for` loops over arrays/Lists. LINQ is allowed in load-time and test code only. (Reason: hidden allocations → GC pauses, plus laziness makes evaluation order non-obvious.) `List.Sort` is UNSTABLE — every sim sort must use a comparer with a total order ending in entity id tiebreak.
6. **Sim never throws in release.** Invalid commands are dropped (debug-logged). Division guards (`Fix64.DivSafe`). Array indices bounds-checked at system entry, not per-element trust.
7. **One-way data flow.** Godot reads `SimState` (via the render snapshot, plan 06) and submits `Command` objects. Godot never mutates sim state, never passes floats in commands (commands carry Fix64/ints), and sim never reads scene-tree state.
8. **The tick pipeline order is law** (plan 02 §4). Inserting/reordering a phase requires a DECISIONS.md entry and a save/replay version bump.
9. **No threading inside a tick** (v1). The sim is single-threaded by design; parallelism, if ever, comes later as a designed, deterministic job split — not as a `Parallel.For` "optimization". Async pathfinding is budgeted *by tick counting*, never by wall time (plan 03 §6).
10. **Every PR passes the determinism gate**: the standard test scenario runs twice for 3,000 ticks, asserting equal state-hash per tick; plus a replay recorded on the branch must replay to the same final hash. (M2-T9 builds the gate; CI runs it always.)

### Violation examples (memorize these shapes)

```csharp
// ❌ float sneaks in via Godot math at the boundary
sim.Submit(new MoveCommand(units, new FixVec2((Fix64)mouseWorld.X, ...)));  // (Fix64)float = nondeterministic input!
// ✅ quantize deliberately at the boundary, document the quantum
FixVec2 target = FixVec2.FromMilliTiles((long)(mouseWorld.X * 1000f), (long)(mouseWorld.Y * 1000f));

// ❌ dictionary order decides who gets the last spot in a trench
foreach (var kv in unitsById) { TryEnterTrench(kv.Value); }
// ✅ ascending slot order
for (int slot = 0; slot < state.Units.Count; slot++) { var u = state.Units[slot]; if (u != null) TryEnterTrench(u); }

// ❌ unstable sort ties broken by memory layout
candidates.Sort((a,b) => a.Dist.CompareTo(b.Dist));
// ✅ total order
candidates.Sort((a,b) => { int c = a.Dist.CompareTo(b.Dist); return c != 0 ? c : a.Id.CompareTo(b.Id); });
```

## 4. Architecture contracts

- **`Sim`** owns a `SimState` and exposes exactly: `Sim(GameData data, MatchConfig cfg)` · `void SubmitCommands(int tick, IReadOnlyList<Command> cmds)` · `void Tick()` · `ulong StateHash()` · `void Save(Stream)` / `static Sim Load(...)` · read-only state access for views. Nothing else is public.
- **Commands are the only input.** AI players, network peers, the UI, replay playback and campaign triggers all speak Command. If a feature "needs" another input channel, the design is wrong.
- **Render snapshots:** presentation reads through `RenderSnapshot` structs copied at tick boundaries (plan 06) — it never holds live references into sim collections across ticks.
- **Determinism boundary for data:** `GameData` is immutable after load; a checksum of the loaded data participates in the match handshake (mods/mismatched data can't silently desync).

## 5. C# standards for SimCore

- net8.0, `LangVersion latest`, nullable enabled, warnings as errors.
- Entities are classes with plain sub-state objects (`MoveState`, `CombatState`, …) — **no ECS framework**; clarity beats cleverness for this team.
- Pre-allocate: pooled `List<T>` scratch buffers per system (`_scratchUnits.Clear()` pattern); zero steady-state allocations per tick is the M6 perf gate target.
- All tunables come from `data/*.json` or `SimConstants.cs` (one file, documented constants) — no magic numbers inline.
- Names: systems end in `System`, commands in `Command`, Fix64 constants in `SimConstants` as `SCREAMING_CASE`.

## 6. Testing protocol

- Framework: xunit. Every sim task's DoD lists tests; write them first when listed.
- **TestWorld DSL** (built in M2-T8) makes sim tests 5 lines, and every agent must use it:

```csharp
var w = TestWorld.Blank(64, 64).WithPlayers(2);
var mg  = w.Spawn("mg_team",  1, at:(20, 20), facing:(1, 0));
var inf = w.Spawn("line_infantry", 2, at:(30, 20));
w.Command(2, Cmd.AttackMove(inf, (20, 20)));
w.RunTicks(200);
Assert.True(w.Unit(inf).Suppression >= 50);   // walked into the arc → suppressed
```

- Categories: `[Trait("kind","determinism")]` (gate), `unit`, `scenario`, `perf` (perf excluded from default run, run by SimCli).
- Golden hashes: a few tests assert exact `StateHash()` constants; when a legitimate sim change alters them, update the constant **in the same commit** with a one-line justification.

## 7. Task protocol for AI agents

1. Read this file + your milestone file + the DESIGN.md sections it cites. Do not read the whole repo into context.
2. Restate the task's DoD in your own words before coding. If you cannot, the task is ambiguous — check DESIGN.md, then choose the AoE2-faithful behavior and log it in `docs/DECISIONS.md` (append-only: date, task, decision, why).
3. Tests first where the task lists them; `dotnet test` all-green + determinism gate before "done".
4. Touch only paths the task owns. New files go under the task's stated directories.
5. Update `docs/plan/PROGRESS.md` (tick the box, one-line note, date).
6. Commit per task: `M3-T4: flow field integration cache`.
7. **Never** "fix" a desync/golden-hash failure by weakening the test or widening a tolerance. Hashes have no tolerance. Find the nondeterminism; §3's list is the suspect lineup.
8. If a task takes >3 sessions, split it and record the split in PROGRESS.md rather than leaving it half-merged.

## 8. Data-driven content rules

- All gameplay content (units, buildings, techs, factions, armor classes, map scripts) is JSON in `data/`; SimCore loads via `IDataProvider` (test injects strings; game injects files; **sim never touches the filesystem directly**).
- String ids in data (`"line_infantry"`); ints in runtime (assigned at load, alphabetical order for determinism). Cross-references validated at load; unknown id = load error, not runtime surprise.
- Every numeric field participates in the **power-budget linter** (plan 11): cost-vs-stats curve check runs in CI as a warning, blocking only on `severity: error` anomalies.

## 9. Performance budgets (checked by SimCli perf scenarios, plan 06/08 gates)

- Sim tick: **≤ 8 ms** at 1,600 units / 8 players / 220×220 map on a mid-tier 2020 CPU (Ryzen 3600-class); ≤ 2 ms typical 1v1 mid-game.
- Steady-state allocations per tick: **0 bytes** target, ≤ 1 KB tolerated pre-Beta.
- Render: 60 fps with 400 units on screen (pooled sprites path), 1,600 via MultiMesh path (plan 06 §7) before Beta.
- Pathfinding: amortized — global budget 8,000 A* node expansions per tick, 4,000 per request (plan 03 T3); flow field rebuilds budgeted likewise (1 build/tick).

## 10. Glossary

- **Tick**: one sim step. `SIM_TPS = 20`. All rates in data are per-second; loader converts to per-tick fixed-point once.
- **Phase**: an age (I Mobilization / II Entrenchment / III Total War / IV Breakthrough).
- **VS (villager-second)**: cost unit ≈ one Laborer gathering for 1s (DESIGN §4.2).
- **Slice**: the M6 Vertical Slice gate build (DESIGN §16).
- **Personnel / Vehicle / Weapon team**: suppression-susceptible infantry-class / suppression-immune motorized / crewed heavy weapons (crew = personnel).
