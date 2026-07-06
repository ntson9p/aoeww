# M7 — Skirmish AI (HIGH DETAIL)

**Goal:** computer opponents per DESIGN §11: deterministic, non-cheating (below Marshal), fog-honest, personality-driven, and fun to lose to. The AI is a **sim system** — it runs inside the tick pipeline on every client identically, uses only `SimState` + `SimRng`, and emits ordinary Commands. AI commands never touch the network (M8 gets co-op vs AI for free).

**Definition of Done:**
- [ ] `simcli ai-battle --p1 germany:captain --p2 france:captain --games 200` completes desync-free (paired identical-seed runs hash-equal), <5% draws at 60-min cap.
- [ ] Lieutenant defeats the M6 scripted-wave rusher ≥90/100 games; Captain beats Lieutenant ≥65%; General beats Captain ≥65% (headless matrix).
- [ ] AI survives save/load mid-game (its state is in `SimState` — test proves identical continuation).
- [ ] No fog access anywhere: a CI test compiles `AI/` with a poisoned `MapGrid`/entity API surface exposing only `VisibleToPlayer(p)` views (see T1) — direct state reads of enemy entities outside vision are impossible by construction.

## T1 — Architecture & the fog firewall

Files: `AI/AISystem.cs`, `AI/AIPlayerState.cs` (**serialized** — part of SimState), `AI/Perception.cs`, plus one file per manager.

- Pipeline slot: first phase of `Sim.Tick()` (reserved in M2). Cadence: each AI player thinks on `tick % 20 == aiIndex` staggered (1 think/s each, cheap ticks otherwise for reactive squad micro at `tick % 4`).
- **Fog firewall (`Perception`)**: the ONLY API managers may use to learn about enemies:
  - `VisibleEnemies(playerId)` — enemies on visible tiles now (M3 bitsets).
  - `Memory` — `AIPlayerState.KnownEnemyBuildings: List<(defId, tile, lastSeenTick)>` updated when visible, entry dropped if its tile is visible and empty (building gone) or after 3 sim-minutes unrefreshed; same shape for last-seen army composition counts with decay.
  Managers taking `SimState` directly is banned by review + the poisoned-surface test: `AI/` compiles against `SimView` (a readonly façade exposing own-player data fully, enemy data only via Perception).
- `AIPlayerState`: build-order program counter, manager timers, memory lists, squad structs, RNG **uses the sim RNG** (ground rules) — every decision is state-pure.

## T2 — Economy manager

- Target allocation: per-phase gather ratios from faction personality data (e.g., Germany II: F 45 / W 30 / S 25 / Fu 0), continuous re-tasking: idle or misallocated Laborers moved one-per-think toward targets (no thrash: hysteresis band ±2 workers).
- Build-order interpreter: opening book as data (`factions/*.json → ai.opening`): ordered goals `["laborer@loop", "billets@pop-3", "barracks@1", "phase2@labor22", …]` — each goal = (what, trigger predicate). After book exhaustion → dynamic: build farms at Granary ring, expand to nearest safe ore/oil (safety = threat map T5), add production per income formula (AoE2-style: 1 barracks per 8 F-income).
- Reactive: houses before pop-block (headroom ≥ produced-per-loop), rebuild destroyed eco, garrison Laborers on raid alarm (threat within 8 of HQ), re-seed toggle.

## T3 — Strategy & military manager

- Strategy layer (utility scores 0–100, re-eval each think): `Boom / Pressure / AllIn / Defend / Tech` from features (income ratio vs scouted, army-value ratio, junction control, phase delta, personality weights). Hysteresis: switch only on 15-point lead for 3 consecutive thinks (no yo-yo).
- Composition solver: desired army = counter-table lookup (data `ai.counters`: e.g. seen Tank→want AT 2:1 cost; seen MG-heavy→want mortars+grenadiers) blended with personality default comp; production queues fed to match desired mix by largest-deficit-first.
- Attack timing: relative power = Σ own army VS-value × readiness vs remembered enemy value × 1.2 defender bonus; attack when ratio > threshold (difficulty-scaled: Lieutenant 1.6, Captain 1.35, General 1.2) AND a staging point is secured. Retreat squad when local ratio < 0.7 (see T4).
- Objectives priority: defend own eco > contest Junctions (Phase II+) > raid exposed eco > assault main. One primary + one raid squad max concurrently (v1 simplicity).

## T4 — Squads & tactical micro

`Squad { int Id; List<EntityId>; SquadState (Forming/Staging/Advancing/Engaging/Retreating); FixVec2 Objective; }`
- Movement via ordinary Move/AttackMove commands (flow fields come free from M3). Staging at map-analysis waypoints: precomputed at match start — choke tiles (passability erosion), junction ring, approach lanes per enemy start.
- Engagement micro (per 4-tick reactive pass, budget: ≤2 squads' micro per tick): MG teams — set up facing the current threat vector at cover tiles behind the line; artillery — target largest static cluster or Fortification (never inside own-troop blast radius: check friendly count in blast circle = the AI respects friendly fire); Officer — Whistle Charge when ≥6 own pinned within radius; grenadiers — auto-flank order: path to the MG-arc-free side (`Perception` gives arc facing) if flank path ≤ 2× direct; medics trail centroid; retreat = formed withdrawal to previous staging point.
- **No superhuman micro by design:** decisions per squad per second capped (difficulty-scaled 2/4/6 actions); no per-projectile dodging. Difficulty = better *decisions*, not faster hands (DESIGN §11).

## T5 — Scouting & threat map

- Cavalry Scout loop: ring waypoints around own base → enemy ring → junctions, re-issued on idle; replace scout if dead (budget 1–2).
- Threat map: coarse 8×8-tile-cell grid, decayed writes (enemy sightings add cell threat, −10%/s decay) — used by eco expansion safety, retreat pathing bias, staging choice. Stored in AIPlayerState (serialized), updated only from Perception data.

## T6 — Difficulties & personalities

Data-only (in `factions/*.json` + `data/ai/difficulty.json`): Sergeant (no attacks until 20 min, eco slowdown ×0.6, no counters — pure default comp), Lieutenant (full logic, slow thresholds, micro cap 2), Captain (standard), General (sharper thresholds, micro cap 6, opening book variance), **Marshal = General + ×1.5 resource trickle multiplier applied as an EffStats income modifier, honestly labeled in UI** (DESIGN §11). Personalities: weight vectors + opening books per faction (Germany raid-y, France turtle-artillery, GB boom, RU flood).

## T7 — Harness & acceptance matrix

`simcli ai-battle`: headless matches (optionally N processes in parallel — separate Sim instances; in-tick threading still banned), CSV rows (winner, duration, per-minute army/eco curves, desync flag via paired-seed re-run). `tools/ai_report.py` renders the matrix. DoD thresholds above; matrix re-runs become the M11 balance harness (same tooling, different question).

## Pitfalls
1. **Wall-clock leaks**: any `DateTime`/frame-time in AI = desync. Thinks are tick-counted; the float ban scan covers `AI/` like everything else.
2. **Fog cheating creep**: "just read enemy stock to tune difficulty" — never. The poisoned-surface test exists because this is the most-tempting violation in the file.
3. **Unserialized AI memory** (a manager caching a List across ticks outside AIPlayerState) breaks save/load subtly — the mid-game save/load DoD test is the tripwire.
4. **Order spam**: re-issuing identical Move commands every think floods command lists and replays; issue only on target change (idempotence guard per squad).
5. **Draw-death**: two passive AIs turtling forever — the 60-min cap + "Captain must attack by min 25 on even eco" assertion catches regressions.
6. **Difficulty via cheating**: only Marshal touches income, nothing touches vision, ever.

## Interfaces
M8: co-op vs AI works with zero net code (AI in-sim). M10: campaign scenarios override managers via trigger-set AI modes (`ai.mode = "defend_zone"` — small enum implemented here as scriptable objectives). M11: ai-battle harness = balance harness.
