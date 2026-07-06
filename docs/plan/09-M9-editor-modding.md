# M9 — Scenario Editor, Triggers, Modding

**Goal:** AoE2-parity creation tools (DESIGN §13): in-game editor producing shareable scenario files, a data-driven trigger system (also the campaign engine, M10), and data-mod overlays. No user scripting in 1.0 (triggers are data ⇒ inherently sandboxed); MoonSharp Lua is post-1.0.

**DoD:** build a scenario in-editor (terrain, forces, 5+ triggers incl. victory), save, reload, play it SP and in MP lobby transfer; a data mod overlay (e.g. +20% tank HP) loads, checksums differently, and plays; campaign team confirms the trigger set covers the DESIGN §12 tutorial mission 1 script.

## T1 — `ScenarioDoc` & file format
`scenario.json`: metadata (name, author, version, locale strings), map (either generator ref+seed or explicit tile arrays), placed entities `{defId, player, tile, facing, tags[], hpPct}`, player setup (count, factions locked/any, teams, starting stock, starting phase, AI mode), triggers[], victory overrides. Explicit-tile maps serialize `Terrain/Flags/Elevation` arrays base64-RLE. Loading = normal match start with `MatchConfig.Scenario` set; placed entities spawn before tick 0; `tags` fill `SimState.TagMap : tag → List<EntityId>` (sim-side, serialized).

## T2 — Editor shell (Godot, `game/scenes/editor/`)
Separate main scene sharing game rendering: brush terrain paint (type/elevation/flags, sizes 1–8), object palette (all defs + doodads, per-player placement), area select, entity inspector (tags, HP%, facing), player settings panel, minimap nav, undo/redo (command-pattern stack over ScenarioDoc edits — editor-side only, 100 steps), grid/passability overlay toggle, **Playtest button** (launches embedded match from the doc; Esc returns).

## T3 — Trigger system (sim-side runtime + editor UI)
`TriggerSystem` runs in the reserved pipeline slot (before Victory). Trigger = `{ id, enabled, loop, conditions[] (AND), effects[] }`; evaluated in file order (deterministic), max 1 pass/tick.

**Conditions (v1 closed list, 24):** Timer(elapsed/since-trigger), TickInterval, AreaContainsUnits(player/class/tag/count≥), UnitAlive(tag)/UnitsDead(tag), EntityHpBelow(tag,pct), ResourceAmount(player,res,≥/≤), PopulationAmount, PhaseReached, TechResearched, BuildingCount(defId,≥/≤), UnitCount(defId/class), JunctionsHeld(player,≥), PlayerDefeated/Resigned, ObjectiveState(id), TriggerFired(id), VisibleToPlayer(tag), CargoDelivered? (cut, log), Difficulty(is), ChatCommand(dev), Random(pct — uses SimRng), AiModeIs(player), UnitEnteredArea(tag→area, edge-triggered), EscortArrived(tag,area), CountdownExpired(id).

**Effects (v1 closed list, 30):** SpawnUnits(defId,player,area,count,tag), KillUnits(tag/area/player), ChangeOwner(tag,player), MoveUnits? (order: IssueMove/AttackMove/Garrison to tag), SetUnitHp(tag,pct), GiveResources, SetResource, RevealArea(player,radius,ticks), ExploreArea, SetPhase(player), GrantTech, LockTech, SetAiMode(player,mode), SetDiplomacy? (v1 fixed teams — cut, log), DisplayText(localeKey,duration,portrait), PlaySound(key), PlayMusic(key), ObjectiveAdd/Complete/Fail(id,localeKey), StartCountdown(id,ticks,label), Victory(player/team), Defeat(player), EndMatchToSlide(id), CameraPanTo(area/tag, cinematic flag), CameraShake, SetWeatherTint? (presentation event — allowed, write-only), EnableTrigger/DisableTrigger(id), SetRevealAll(bool, observer-style), RunEffectGroup(id — reusable effect lists), SetGameSpeed(SP campaign only).

Presentation-affecting effects (DisplayText, camera, sounds) emit **SimEvents** — sim state untouched; deterministic because emission is, even though only the local client renders its own player-filtered view.

**Editor UI:** list+detail forms generated from a static schema table (`TriggerSchema.cs` describes params/types per condition/effect → forms auto-build; adding a trigger type = schema row + sim case). Area/tag pickers integrate with the map view.

## T4 — Mod overlays
`mods/<name>/` mirrors `data/`; enable-list in profile; loader stacks overlays (last wins per file, per-id merge for lists), recomputes `DataChecksum` (M8 handshake already enforces parity). `simcli validate --mods <list>` runs full data validation + power-budget linter. UI: simple mods panel (order, on/off, checksum display).

## T5 — Sharing v1
Export/import `.ewscn` (zip: scenario.json + preview.png + locale). Folder `Documents/Entrenched/scenarios/`; MP lobby transfer per M8-T6. Workshop/mod.io: post-1.0 (interface kept thin: share = file).

## Pitfalls
- Trigger evaluation must be *edge-safe*: conditions that were true while disabled must not retro-fire on enable (evaluate live state only, no latching except explicitly edge-triggered conditions, which store their armed-state in serialized trigger state).
- `Random(pct)` uses SimRng — never a UI rng (campaign fairness + replay integrity).
- Undo/redo operates on ScenarioDoc, never on a live sim; Playtest always builds a fresh sim from the doc.
- Locale keys, not raw strings, in every player-facing effect (M10 localization depends on it).
- Effects executing mid-pipeline must respect systems' invariants: spawn via the same spawn path as production (ring placement), kill via DeathSystem marking, never direct list surgery.
