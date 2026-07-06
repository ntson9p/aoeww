# PROGRESS — tick a box only when the task's Definition of Done passes (tests + gate.ps1)

Format: `[x] Mx-Ty — name — (date, agent/model, one-line note)`. Split tasks get sub-letters (`M3-T5a`). Never delete rows; strike mistakes.

## M1 — Bootstrap
- [ ] M1-T1 — Solution & projects (SimCore/Tests/SimCli/sln)
- [ ] M1-T2 — Godot project boots, references SimCore
- [ ] M1-T3 — gate.ps1: build + tests + float-ban scan
- [ ] M1-T4 — PROGRESS/DECISIONS seeded, .gitattributes, git init

## M2 — Sim core (max detail file)
- [ ] M2-T1 — Fix64 + FixVec2 (+ exact-raw tests)
- [ ] M2-T2 — SimRng (PCG32, pinned constants test)
- [ ] M2-T3 — EntityId/Entity/Player/SimState/MatchConfig/SimConstants + minimal data loader
- [ ] M2-T4 — Command set + wire format + roundtrip tests
- [ ] M2-T5 — Sim + frozen tick pipeline (incl. reserved AISystem slot)
- [ ] M2-T6 — StateSerializer + Fnv1a64Stream (hash = serialization)
- [ ] M2-T7 — Save/Load + identical-continuation test
- [ ] M2-T8 — TestWorld DSL (auto-records replays)
- [ ] M2-T9 — Replay format + determinism gate + golden_hash.txt
- [ ] M2-T10 — simcli: determinism / replay / hash verbs

## M3 — Map & movement (max detail file)
- [ ] M3-T1 — MapGrid (flags, domains, footprints, MapVersion)
- [ ] M3-T2 — Vision bitsets (staggered), explored/visible
- [ ] M3-T3 — A* (heap w/ total order, budgets, smoothing/supercover)
- [ ] M3-T4 — MoveState + following + stuck watchdog
- [ ] M3-T5 — Soft collision (buckets, deterministic pairs, no-push-into-blocked)
- [ ] M3-T6 — Group moves + formations (incl. Staggered spacing)
- [ ] M3-T7 — Flow fields (cache 16, 1 build/tick, lazy invalidation)
- [ ] M3-T8 — Map generation (mirrored, validated, seed-deterministic)
- [ ] M3-T9 — Movement fuzz in gate + perf scenario

## M4 — Combat (max detail file)
- [ ] M4-T1 — Stats/armor classes/damage formula/attack cycle/EffStats seam
- [ ] M4-T2 — Target acquisition, stances, arcs, weapon-team deploy
- [ ] M4-T3 — Projectiles (bullet/burst/shell/smoke), accuracy, Fire Direction intercept
- [ ] M4-T4 — Suppression (gains/decay/hysteresis/states)
- [ ] M4-T5 — Cover, Dig In, trenches (garrison, facing, capture, crossing)
- [ ] M4-T6 — Wire & gas clouds
- [ ] M4-T7 — DeathSystem + SimEvents (write-only)
- [ ] M4-T8 — Medics heal, engineer repair (M5-cost hooks)
- [ ] M4-T9 — Garrison & building fire (HQ/pillbox/Fort)
- [ ] M4-T10 — Pillar scenario tests (PinAndFlank, Craters, Gas, Wire, FF…)

## M5 — Economy & production
- [ ] M5-T1 — Full data schema + tech modifier engine (EffStats tables)
- [ ] M5-T2 — Gathering (farms/auto-reseed, depletion, herd/hunt-lite)
- [ ] M5-T3 — Construction (validation-at-execution, n-builder formula, trench drag)
- [ ] M5-T4 — Production queues, rally, housed-at-cap behavior
- [ ] M5-T5 — Phase-ups + line upgrades (replaceDef keeps HP%)
- [ ] M5-T6 — Market math + trade routes
- [ ] M5-T7 — Rail Junction capture + Victory system (3 conditions)
- [ ] M5-T8 — Faction data (Germany + France live)
- [ ] M5-T9 — Boom pacing test + eco fuzz in gate

## M6 — Presentation & Vertical Slice
- [ ] M6-T0/T1 — SimRunner accumulator + RenderSnapshot interpolation
- [ ] M6-T2 — Camera + full AoE2 control scheme → Commands
- [ ] M6-T3 — Unit rendering (pooled sprites, octant facing, IUnitLayerRenderer seam)
- [ ] M6-T4 — Terrain/fog/minimap
- [ ] M6-T5 — HUD (draw-pass bars, command card, queues, idle button)
- [ ] M6-T6 — AudioDirector (priority/ducking/caps) + placeholder audio
- [ ] M6-T7 — Menus & match flow + settings v1
- [ ] M6-T8 — Stress scene; MultiMesh migration if needed
- [ ] M6-T9 — **VERTICAL SLICE GATE** → docs/SLICE-REVIEW.md (Q1 must be yes to proceed)

## M7 — Skirmish AI
- [ ] M7-T1 — AISystem in-pipeline + AIPlayerState (serialized) + fog firewall/SimView
- [ ] M7-T2 — Economy manager + build-order interpreter
- [ ] M7-T3 — Strategy scores + composition solver + attack timing
- [ ] M7-T4 — Squads + tactical micro (capped APM)
- [ ] M7-T5 — Scouting + threat map
- [ ] M7-T6 — Difficulties + faction personalities (data)
- [ ] M7-T7 — ai-battle harness + acceptance matrix

## M8 — Multiplayer (max detail file)
- [ ] M8-T1 — NetCode project + topology decisions enforced
- [ ] M8-T2 — ITransport + LiteNetLib + Loopback(jitter/loss)
- [ ] M8-T3 — Wire protocol + handshake gates
- [ ] M8-T4 — Lockstep scheduler (delay adapt, stalls, pause, drop)
- [ ] M8-T5 — Desync detection + forensics dumps + simcli diff
- [ ] M8-T6 — Lobby, direct IP, scenario transfer
- [ ] M8-T7 — Observers + MP auto-replays
- [ ] M8-T8 — Loopback test suite (8 clients, loss/jitter, forced desync)
- [ ] M8-T9 — Anti-cheat measures as specced (stamping/validation/dumps)

## M9 — Editor & modding
- [ ] M9-T1 — ScenarioDoc + file format + TagMap
- [ ] M9-T2 — Editor shell (paint/place/inspect/undo/playtest)
- [ ] M9-T3 — Trigger runtime + schema-generated UI
- [ ] M9-T4 — Mod overlays + validate --mods
- [ ] M9-T5 — .ewscn sharing + lobby transfer

## M10 — Campaigns
- [ ] M10-T1 — Campaign framework + slides + profile saves
- [ ] M10-T2 — Campaign systems (difficulty-as-data, AI modes, heroes, fixed-force)
- [ ] M10-T3 — 16 missions built & tested (tutorial 4, Verdun 6, Kaiserschlacht 6)
- [ ] M10-T4 — Tone/content checklist pass

## M11 — Balance & release
- [ ] M11-T1 — Balance matrix nightly + report
- [ ] M11-T2 — Power-budget linter in validate
- [ ] M11-T3 — Soak & hardening (24h, save fuzz, attract mode)
- [ ] M11-T4 — Options/accessibility complete
- [ ] M11-T5 — Steam checklist + AI disclosure (from provenance log)
- [ ] M11-T6 — Localization kit (EN + community)

## 12 — Asset pipeline (parallel)
- [ ] 12-T1 — Art bible + anchors (+ Red Cross ban in review list)
- [ ] 12-T2 — Blender render rig + atlas packer (DIR_ORDER contract)
- [ ] 12-T3 — 3D sourcing validated (greatcoat rig test FIRST)
- [ ] 12-T4 — Buildings/terrain/UI generation kits
- [ ] 12-T5 — Voice batch pipeline (4 languages)
- [ ] 12-T6 — SFX curation + music (Stable Audio + public domain)
- [ ] 12-T7 — provenance.csv live + release diff-check
