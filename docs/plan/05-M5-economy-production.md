# M5 — Economy, Construction, Production, Techs, Ages, Market, Capture (HIGH DETAIL)

**Goal:** the AoE2 macro game: Laborers gather 4 resources, buildings rise, queues produce, techs modify stats through `EffStats`, phases gate everything, the market and trade run, Rail Junctions capture, victory conditions resolve. After M5 + M4, a full match is playable headlessly.

**Definition of Done:**
- [ ] Scripted 25-minute boom scenario reproduces the DESIGN §4.3 pacing arc within ±20% (test asserts phase timestamps and income bands).
- [ ] All content in `data/` validates; full German + French rosters (DESIGN §6–§7, §9) exist with draft numbers derived from Appendix A anchors.
- [ ] Victory: conquest, Monument countdown, Supply Control countdown all fire correctly in tests.
- [ ] Gate scenario extended (eco fuzz: random gather/build/train); golden updated.

## T1 — Complete data schema & tech modifiers

Extend `data/`: `units.json` (M4 schema + costs `{food,wood,steel,fuel}`, `popCost`, `trainTicks`, `building` (producer id), `phase`, `upgradeTo`, ability flags), `buildings.json` (footprint w×h, buildTicks, cost, `provides` (pop/dropoff/trainList/techList), garrison caps, weapon ref), `techs.json`, `factions/*.json`.

**Tech schema (the modifier engine):**
```jsonc
{ "id": "gas_masks", "phase": 3, "building": "rnd_bureau", "costs": {"food": 300, "steel": 150},
  "researchTicks": 900, "effects": [ {"kind": "flag", "target": "player", "flag": "GasMasks"} ] }
{ "id": "rifles_2", "effects": [ {"kind": "statDelta", "selector": "class:Personnel", "stat": "attack.Ballistic", "delta": 1} ] }
```
Effects apply to `Player.Modifiers` — dense tables `int[defCount, statCount]` deltas + `Fix64` rate multipliers + a flag bitset — read by `EffStats` (M4 built the accessor seam; this task fills it). Selectors resolve **at load time** into def-id lists (no string matching at runtime). Faction bonuses (§T8) reuse the same effect shapes.

## T2 — Gathering

`EconState { GatherKind; EntityId TargetNode; Fix64 Carried; int CarryCap; EntityId DropOff; }`
- Resource nodes are entities (berry bush, ore field, oil seep w/ Derrick gate, trees via forest tiles + tree entities, farm plots). Gather: in range → accumulate `ratePerTick` (Fix64, from data per Appendix A band) into `Carried`; at `CarryCap` (10) → path to nearest own drop-off (deterministic: min (dist², slot)); deposit floor-to-int, remainder stays in accumulator.
- **Farms:** built on 3×3, hold `FoodRemaining = 175`; deplete → **auto-reseed** if player wood ≥ 60 and toggle on (default on — DE behavior, research 03); Granary holds the reseed-queue tech hooks.
- **Depletion:** nodes carry finite stock; on empty: tree ⇒ clear `BlockedStatic` (+MapVersion bump), mine ⇒ remove node, gatherers re-target nearest same-kind node within 8 else idle (idle Laborers tracked for UI/AI).
- **Herdables/hunt (simplified v1):** cattle = capturable slow food node (converts to owner by proximity like AoE2 sheep); deer = static hunt node; **boar-analog cut** (decision logged — hunt micro depth deferred post-slice).

## T3 — Construction

- `BuildCommand(defId, tile, builders[])` — validation **at execution**: footprint passable+unoccupied, `NoBuild` clear, terrain rule (Derrick⇢oilSeep), *tile explored by owner* (AoE2 rule), costs paid at placement (refund 100% on cancel-before-start, 50% after — AoE2-ish, constant in SimConstants).
- Foundation entity (HP ramps 1→max with progress); builders channel: progress per tick = `n`-builder formula `rate × 3/(n+2)` (AoE2's diminishing returns). Footprint stamps at placement (MapVersion bump).
- **Trench drag-build:** UI (M6) sends one `BuildCommand` per segment along the dragged line (server-side cap 40/command); segments auto-link facings perpendicular to the drag direction.

## T4 — Production & queues

`ProductionState { int[] Queue (defIds, cap 15); int ProgressTicks; FixVec2 Rally; EntityId RallyTarget; }`
- `TrainCommand`: validate producer owns def, phase ok, costs, **pop headroom EXCLUDING queued** (AoE2 rule: pop checked at spawn; if capped at completion, unit waits at 100% — exactly AoE2's housed behavior).
- Spawn at first passable tile ring around footprint (deterministic scan order); apply rally (move/gather/garrison per target kind). Cancel refunds 100%.
- Research shares the queue slots (a tech occupies the building's queue — AoE2 behavior).

## T5 — Phases (ages) & upgrades

- `ResearchCommand(phaseUp)` at HQ: costs from Appendix A shape (II: 500F·2600 ticks; III: 800F+200Steel·3200; IV: 1000F+800Steel·3800 — draft, M11 tunes), requires 2 distinct current-phase buildings (AoE2 rule).
- Phase gates checked via `EffStats`-adjacent `Unlocks` table computed at load per faction (faction gaps prune here — a pruned def simply never validates).
- Unit-line upgrades (Reservist→Regular→Veteran→Elite) are techs with `replaceDef` effect: **live units swap DefId in place, keep HP%** (AoE2 behavior), stats re-read through EffStats naturally.

## T6 — Market & trade

- Supply Exchange: AoE2 math verbatim (research 03): buy/sell 100-lots; fee 30% (→15% with `logistics_guilds` tech); price drifts ±2 Steel per lot traded, global per-match, clamped [20, 9999]. Sell food/wood/fuel for Steel; buy with Steel. Integer arithmetic only.
- Trade route: Supply Truck `TradeState`: auto-path between own/allied Exchange pairs; Steel per round trip = AoE2 trade formula shape: `profit = distance_tiles × TRADE_RATE` (draft `0.46` Steel/tile, matches relative AoE2 cart yields), credited on arrival; trucks are raid-bait by design.

## T7 — Rail Junctions & victory

- Junction = neutral entity; `CaptureState { OwnerCandidate; int Progress; }` — only-your military within radius 6 ⇒ +1/tick to 600 (30s); contested (both) ⇒ frozen; empty ⇒ decay 1/tick toward 0/neutral flip rules per DESIGN §4.4. Held: +0.35 Steel/s to owner (Fix64 accumulator + floor-credit).
- `VictorySystem`: **Conquest** — a player with zero HQs AND zero military-production buildings AND zero military units is defeated (checked every 20 ticks); team defeated ⇒ victory others. **Monument** — Monument built ⇒ global alert event + 6000-tick countdown (destroyed ⇒ cancel). **Supply Control** — team holds > half junctions ⇒ shared 9000-tick countdown w/ on-screen state; loses majority ⇒ pause (not reset — decision: pause, logged) … *(v1: reset on loss of majority — simpler to read; logged in DECISIONS both ways, implement reset)*. Match settings flags enable/disable each.

## T8 — Faction data

`data/factions/germany.json`, `france.json` (+ GB/RU at Beta): display info, bonus effect lists (same schema as tech effects, applied at match start), unique unit/tech ids, tech-tree prunes (`"removes": ["heavy_tank_upgrade", …]`), AI personality block (M7 reads). Implement DESIGN §9's German + French columns now; validate the loader rejects unknown ids.

## T9 — Tests
Boom pacing test (DoD); gather-rate golden per resource; farm reseed; housed-at-pop test; market drift determinism; trade profit vs distance; junction contested/decay matrix; all three victories; upgrade-preserves-HP%; faction bonus application (Germany cheaper armory techs measurable via EffStats); eco fuzz into gate scenario.

## Pitfalls
1. **Fractional accumulation**: all per-tick fractional income uses Fix64 accumulators credited by floor — never round, never track floats-of-record. One shared helper `Trickle.Accrue(ref Fix64 acc, Fix64 perTick, ref int stock)`.
2. **Validation at execution, not submission** (commands are 1+ ticks stale by design; MP makes them staler).
3. **Deterministic "nearest"**: every nearest-drop-off/node/spawn-ring choice ends its comparer with slot id.
4. **Refund rounding**: integer halves round down; test asserts totals never create resources from cancel loops.
5. **`replaceDef` swaps**: re-resolve cached radii/speeds (movement reads via EffStats already — verify no system cached def fields at spawn).
6. **Junction trickles and market drift are global mutable state** — they live in `SimState` (serialized), not in system statics (the M2 lineup, again).

## Interfaces
M6 renders queues/rally/prices/capture bars via snapshot; M7 AI drives everything here through the same Commands; M9 triggers read/write resources & spawn via effect API; M11 tunes every number in `data/` without touching code.
