# M4 — Combat: damage, projectiles, suppression, cover, gas (MAXIMUM DETAIL)

**Goal:** the full WWI combat sandbox per DESIGN §8: AoE2 damage math, projectile weapons with accuracy/leading, the suppression system, cover/dig-in/trenches, wire, gas/smoke, garrisons, healing/repair, death. After M4 the game is *fightable* headlessly.

**Definition of Done:**
- [ ] TestWorld scenarios pass for: counter math, MG arc suppression & flank, pin-and-flank beats frontal mass (the pillar test §T10), artillery craters enabling a second assault, trench garrison + rear-arc, gas + masks, wire vs infantry vs tank.
- [ ] Combat fuzz added to gate scenario; golden hash updated; `simcli perf combat` (500v500) within budget.
- [ ] All stat reads go through `EffStats` accessors (tech-modifier ready for M5).

---

## T1 — Stats, armor classes, damage formula, attack cycle

Files: `Combat/CombatState.cs`, `Combat/DamageCalc.cs`, `Combat/EffStats.cs`, `Data/UnitDef.cs` (extend), `data/armor_classes.json`.

**Def schema additions** (all Fix64 as quoted strings — M2 rule):

```jsonc
{ "id": "mg_team", "hp": 45, "speed": "0.7", "radius": "0.45", "los": 9,
  "personnel": true, "domain": "Foot",
  "weapon": { "range": "8", "minRange": "0", "windupTicks": 6, "cooldownTicks": 30,
              "projectile": "mgBurst", "accuracy": 80, "arcCos": "0.5",   // 120° cone; omit = 360°
              "attacks": { "Ballistic": 4, "Personnel": 3 } },
  "armor":  { "Ballistic": 0, "Blast": 0, "Personnel": 0, "WeaponTeam": 0 } }
```

Armor classes (`data/armor_classes.json`, closed list): `Ballistic, Blast, Personnel, Shock, Cavalry, Motor, Tank, WeaponTeam, Artillery, Building, Fortification, Unique`. **AoE2 semantics exactly:** damage counts a class only if it appears in BOTH attacker's `attacks` and defender's `armor`; every def lists `Ballistic` and `Blast`.

```csharp
// DamageCalc.Damage(attacker, defender, elevationDelta) — pure function of defs+mods:
int total = 0;
for (int c = 0; c < ClassCount; c++) {                       // fixed class index order
    int atk = EffStats.Attack(att, c), arm = EffStats.Armor(def, c, coverBonus);
    if (atk > 0 && def.HasArmorClass(c)) total += Max(0, atk - arm);
}
if (elevationDelta > 0) total = total * 5 / 4;               // +25% high ground
else if (elevationDelta < 0) total = total * 3 / 4;          // −25%
return Max(1, total);
```

**`EffStats` (build it NOW):** every stat read in combat/movement goes through `EffStats.Attack/Armor/Speed/Range/LoS(state, entity, …)` which composes: base def → player tech modifiers (M5 fills; empty table now) → status modifiers (suppression, dig-in, cover, trench). No system reads `def.X` directly — this is the hook that makes M5 techs a data change instead of a rewrite.

**Attack cycle** (`CombatState { EntityId Target; FixVec2 GroundTarget; int WindupLeft, CooldownLeft; byte AmmoMode; int Suppression; byte SuppState; FixVec2 LastSuppressorPos; int LastSuppressedTick; byte DigState; }`): cooldown ticks down always; when target valid & in `[minRange, range]` (edge-to-edge: `dist − targetRadius`) & LoS ok & cooldown 0 ⇒ windup (moving cancels windup, not cooldown — AoE2 rule); windup end ⇒ spawn projectile + cooldown = `EffStats.CooldownTicks` (suppression multiplies here). **Direct fire needs supercover LoS** (blocked by `BlockedStatic` and smoke tiles, not by units); **indirect** (`"indirect": true` — mortars/artillery) ignores LoS; unit-targets require the owner's `Visible` bit at target tile, ground-targets require `Explored`.

## T2 — Target acquisition & stances

Every `SCAN_PERIOD = 8` ticks, staggered `slot % 8`: ring-search spatial buckets outward to LoS; candidates = enemy ∧ visible ∧ weapon-legal (arc check for MGs: `facing.Dot(to) > to.Length * def.ArcCos`) ∧ domain-targetable. Score = `(priorityClassWeight from def.targetPriority, dist², Id.Slot)` lexicographic min. Stances (AoE2): Aggressive (chase freely), Defensive (leash 8 tiles from anchor, return), StandGround (no chase), NoAttack. Manual orders override autoscan; target dropped when dead, invisible, or out of leash. AttackMove = Move whose per-waypoint scan may acquire (engage, then resume path when no candidates).

**Deployable weapon teams** (`"deploy": {"setupTicks": 60, "packTicks": 20}` on MG / heavy mortar defs — the AoE2 trebuchet pattern): the unit can only fire while **Deployed**. Deploy = setup channel that fixes `Facing` toward the ordered target (or current facing); any move order triggers the pack channel first. The T1 `arcCos` cone is evaluated against the deployed facing — re-facing means re-deploying, which is exactly the flank window the design wants (DESIGN §8.3). Artillery reuses the flag with longer channels; Railway Gun uses 300/300.

## T3 — Projectiles (bullets, bursts, shells) + accuracy + Fire Direction

Projectiles are sim entities (they mutate state): `ProjectileState { FixVec2 Pos, Vel, AimPoint; int OwnerPlayer; EntityId IntendedTarget; int DefId; }` advanced FIRST in CombatSystem (sub-order law: (1) advance+impact existing projectiles, (2) unit attack cycles spawn new ones — which fly next tick, (3) building attacks).

- **Aiming:** aim point = target position at fire time; with **Fire Direction** tech (M5): linear intercept — solve `|T + V·t − P| = s·t` (quadratic in t via Fix64; discriminant < 0 or t ≤ 0 ⇒ aim at current position). Accuracy roll (`Rng.NextInt(100) < EffStats.Accuracy`): miss ⇒ scatter aim point by `Rng.NextInUnitDisc() × (SCATTER_BASE + dist × SCATTER_PER_TILE)` (per-projectile-def Fix64 constants).
- **Bullet** (speed 20 t/s): on reaching AimPoint: hit `IntendedTarget` if within 0.35 of aim, else the lowest-slot enemy unit within 0.35 (accidental hits — AoE2 behavior), else nothing.
- **MG burst**: bullet that ALWAYS applies a suppression pulse (+12, radius 1.0) at impact to personnel in the *shooter's* arc-independent area — damage may miss, suppression doesn't. This is the mechanical heart of DESIGN §8.3.
- **Shell** (speed 5 t/s, `"blast": {"radius": "1.5", "craters": true}`): at AimPoint detonate: all entities (ANY owner — friendly fire is law) within radius: full damage ≤ r/2, half ≤ r (integer bands); suppression pulse +25 within r×1.5; destroy `Wire` flags in r; flag `CoverLight` on detonation tile + 4-neighbors when `craters` (skip already-flagged); rough-terrain effect on Wheeled comes free via the flag. Trench segments take Fortification-class damage normally.
- **Smoke shell** (`AmmoMode = Smoke`, tech M5): spawns SmokeCloud (TTL 300 ticks) — maintain `byte[] SmokeCount` per tile (inc on spawn, dec on expiry — deterministic pairing); supercover LoS treats `SmokeCount > 0` as blocking.

## T4 — Suppression (DESIGN §8.3 — normative numbers here)

Field on personnel only (`def.personnel`). **Gains** (CombatSystem impact code): MG burst +12 / shell +25 / sniper-kill morale ping +10 r=3. Multipliers, multiplicative with floor, min +1 if any: ×0.5 in trench or DugIn; ×0.5 officer aura (no stacking — nearest officer only); ×0.75 unit tier ≥ Veteran; ×0.5 Stormtrooper flag. Record `LastSuppressedTick`, `LastSuppressorPos`.
**Decay** (StatusSystem): if `Tick − LastSuppressedTick > 10`: −2 per 5 ticks (−8/s); doubled in trench/aura.
**States with hysteresis:** enter Suppressed ≥50 / exit <40; enter Pinned ≥90 / exit <75. Effects (read via EffStats/Movement): Suppressed ⇒ speed ×1/2, cooldown ×3/2, +2 Ballistic armor. Pinned ⇒ movement only where `moveDir.Dot(pos − LastSuppressorPos) > 0` (away), speed ×1/4, cooldown ×4, +3 Ballistic armor. UI reads `SuppState` (M6 chevron).

## T5 — Cover, Dig In, Trenches

- **CoverLight tile** (craters/foxholes): personnel on flagged tile ⇒ +1 Ballistic armor, suppression ×0.75 (checked in DamageCalc/pulse code via unit's tile).
- **Dig In** (`DigInCommand`, tech-gated M5): channel 200 ticks → `DigState = DugIn` (+2 Ballistic, suppr ×0.5, cannot move); un-dig channel 40 ticks; completing DugIn flags the tile CoverLight permanently.
- **Trenches**: building entities, 1 tile per segment (M5 provides drag-build; sim mechanics here): `GarrisonState { EntityId[] Slots (4); }`, facing = 4-dir byte set at build, `SetTrenchFacingCommand` = 60-tick channel. Garrisoned personnel are untargetable; segment fires a volley = Σ garrison ranged attacks ×0.8 from segment center, 180° front arc. Damage to segment: attacker in rear semicircle (`toAttacker.Dot(facingVec) < 0`) ⇒ ×3/2. Blast damage spills 25% to garrison (slot order); Fortification-bonus (grenadier) damage spills 50%. Destroyed segment: garrison *ejects* to nearest passable tiles (slot order) — trenches are open works; **enclosed buildings kill their garrison on destruction** (AoE2 rule, implemented in T7). Empty enemy segment: enemy personnel standing on it 100 uncontested ticks ⇒ ownership flips (both sides present ⇒ timer frozen).
- Movement interplay (M3 flags): `TrenchLine` blocks Wheeled; Foot crosses at ×0.5 speed; Tracked crosses at ×0.5 and deals crush damage to the segment (flat, per entry).

## T6 — Wire & Gas

- **Wire** (buildable M5; flag `Wire`): personnel crossing: speed ×0.4 and cannot fire while on the tile; Engineers clear a tile in 60 ticks (channel); Tracked entering destroys it free; blast removes it (T3).
- **GasCloud** entity: radius 2.5, TTL 500 ticks, no stacking (per-unit `LastGasTick` guard): personnel inside per 10 ticks: no `GasMasks` tech ⇒ −1 HP (armor-ignoring) and +4 suppression (=+8/s); with masks ⇒ −1 HP per 40 ticks, +2 per 10. Ignores buildings/vehicles. Clouds are static (no wind — DESIGN §8.5 rejection note). Content-toggle renaming is presentation-only (M6): sim id stays `gas`.

## T7 — Death & sim events

- `DeathSystem`: HP ≤ 0 (in slot order): building ⇒ garrison dies (AoE2), footprint unstamped (MapVersion bump); trench ⇒ eject per T5; unit ⇒ drop from any garrison/queues; emit event; `DestroyEntity`.
- **`SimEvents`** (new, M4): `state.Events` — per-tick buffer of POD event structs (Death, Impact, MuzzleFlash, BuildingFall, GasSpawn…). **Cleared every tick; NEVER serialized, NEVER hashed, NEVER read by sim code** — write-only for presentation/audio (M6 drains it). A sim system reading Events is a determinism review flag.

## T8 — Healing & repair (StatusSystem)

- **Medic**: autocast — nearest wounded allied personnel within 6 (order: lowest HP‰, then slot); move to range 2, heal +3 HP per 20 ticks. One patient at a time; heals never target vehicles.
- **Engineer/Laborer repair**: channel on building/vehicle: +hp per tick from def build rate ×(Engineer 2×); resource cost hooks tagged `M5-cost` (mechanics now, prices when economy lands).

## T9 — Garrison & building fire

`GarrisonCommand/Ungarrison` (rally-eject point). Buildings with weapons acquire targets like units (reuse T2). HQ: innate light attack + 1 bonus rifle volley per garrisoned rifle-armed unit (cap 10). Pillbox: innate MG (240° arc — facing at build). Fort: innate heavy volleys + garrison bonus (cap 20). Garrisoned personnel inside enclosed buildings heal +1 HP/40 ticks (AoE2-ish).

## T10 — Scenario tests (the design pillars, executable)

Mandatory TestWorld scenarios (names are law): `CounterTriangle_ATBeatsTank_TankBeatsMG_MGBeatsInfantry` (cost-normalized kill outcomes); `MgArc_FrontalInfantryPinned_FlankInfantryNot`; `PillarTest_PinAndFlank`: 20 infantry frontal into 2 MGs+trench = attack stalls with <30% attacker losses, attackers pinned (proves suppression stops without deleting); same attack + 6 grenadiers on flank ⇒ position falls (proves the designed counterplay); `Craters_SecondAssaultCheaper`: pre-shelled approach lane reduces attacker losses ≥25% vs unshelled control (asserts the anti-stalemate valve works mechanically); `Gas_MasksTechNeutralizes`; `Wire_TankCrush_InfantrySlowed`; `TrenchRearArc_FlankDamageBonus`; `FriendlyFire_OwnBarrageHurts`.

## Pitfalls
1. **Sub-order inside CombatSystem is law** (projectiles → units → buildings); impacts in projectile slot order. Reordering = new golden hash = justify or revert.
2. **Percent modifiers**: implement as ×num/den integer ops with floor and explicit min-clamps; never Fix64-multiply HP/damage (they're ints).
3. **Intercept quadratic**: guard discriminant < 0, t ≤ 0, and divide-by-zero (relative speed 0) ⇒ aim at current position.
4. **Events are write-only** (T7). The moment AI or combat reads an event, replays and MP are broken in a way tests may miss for weeks.
5. **Facing updates**: facing = last nonzero movement direction; set at spawn toward map center. MG/pillbox/trench arcs depend on it; a zero facing must be impossible after spawn.
6. **Hysteresis** on suppression states — without it units flicker at the threshold and micro feels random.
7. **`LastSuppressorPos` of a dead suppressor** is still a position, not an entity ref — no stale EntityId bugs by construction. Don't "improve" it into a reference.
8. **Scan staggering by slot** (`slot % 8`) not by anything time-derived; and scans must tolerate 4-tick-stale Visible bits (M3).

## Interfaces M5+ builds on
`EffStats` modifier tables (M5 techs write them), `AmmoMode` + tech gating (M5), DigIn tech gate, repair `M5-cost` hooks, `SimEvents` (M6 presentation), trench build-drag (M5 UI → segments), Fort unique-unit production (M5), scan/bucket queries (M7 AI reuses).
