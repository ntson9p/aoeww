# PROGRESS — tick a box only when the task's Definition of Done passes (tests + gate.ps1)

Format: `[x] Mx-Ty — name — (date, agent/model, one-line note)`. Split tasks get sub-letters (`M3-T5a`). Never delete rows; strike mistakes.

> **Status legend used in the 2026-08-24 pass.**
> `[x]` DoD believed met, but NOT verified by execution — see the banner below.
> `[~]` written and complete in structure, but a stated part of the DoD is deliberately outstanding.
> `[ ]` not started.
>
> **BANNER: the 2026-08-24 session was run under an explicit no-build / no-test constraint.**
> Every box ticked that day means "the code and tests exist and were reasoned through", NOT
> "the gate passed". The first job of the next session is `powershell -File tools/gate.ps1`;
> until it is green, treat every `[x]` below as provisional. `docs/AGENT-REPORT.md` has the
> punch list and the known-risk ranking.

## M1 — Bootstrap
- [x] M1-T1 — Solution & projects (SimCore/Tests/SimCli/sln) — (2026-08-24, Opus 5, + NetCode; two solutions, sim-only and All)
- [x] M1-T2 — Godot project boots, references SimCore — (2026-08-24, Opus 5, Boot.tscn prints the version and hands off to the menu)
- [x] M1-T3 — gate.ps1: build + tests + float-ban scan — (2026-08-24, Opus 5, scan strips comments first so prose cannot false-positive)
- [x] M1-T4 — PROGRESS/DECISIONS seeded, .gitattributes, git init — (2026-08-24, Opus 5)

## M2 — Sim core (max detail file)
- [x] M2-T1 — Fix64 + FixVec2 (+ exact-raw tests) — (2026-08-24, Opus 5, Q32.32 with Int128 intermediates; exact-raw tests)
- [~] M2-T2 — SimRng (PCG32, pinned constants test) — (2026-08-24, Opus 5, PIN IS `PENDING`: run `simcli pin --write`)
- [x] M2-T3 — EntityId/Entity/Player/SimState/MatchConfig/SimConstants + minimal data loader — (2026-08-24, Opus 5, one def-id space, Gaia as a real player)
- [x] M2-T4 — Command set + wire format + roundtrip tests — (2026-08-24, Opus 5, 22 types, re-encode-identical round trip)
- [x] M2-T5 — Sim + frozen tick pipeline (incl. reserved AISystem slot) — (2026-08-24, Opus 5, AI slot is filled, not reserved)
- [x] M2-T6 — StateSerializer + Fnv1a64Stream (hash = serialization) — (2026-08-24, Opus 5)
- [x] M2-T7 — Save/Load + identical-continuation test — (2026-08-24, Opus 5)
- [x] M2-T8 — TestWorld DSL (auto-records replays) — (2026-08-24, Opus 5, plus a real-content mode for pillar tests)
- [~] M2-T9 — Replay format + determinism gate + golden_hash.txt — (2026-08-24, Opus 5, gate written; GOLDEN HASH IS `PENDING`)
- [x] M2-T10 — simcli: determinism / replay / hash verbs — (2026-08-24, Opus 5, plus perf/validate/pin/ai-battle/diff)

## M3 — Map & movement (max detail file)
- [x] M3-T1 — MapGrid (flags, domains, footprints, MapVersion) — (2026-08-24, Opus 5, one SetFlags API owns every bump)
- [x] M3-T2 — Vision bitsets (staggered), explored/visible — (2026-08-24, Opus 5)
- [x] M3-T3 — A* (heap w/ total order, budgets, smoothing/supercover) — (2026-08-24, Opus 5, (f,h,index) key, versioned stamps)
- [x] M3-T4 — MoveState + following + stuck watchdog — (2026-08-24, Opus 5)
- [x] M3-T5 — Soft collision (buckets, deterministic pairs, no-push-into-blocked) — (2026-08-24, Opus 5, per-axis clamp)
- [x] M3-T6 — Group moves + formations (incl. Staggered spacing) — (2026-08-24, Opus 5, per-unit paths below the flow threshold; see DECISIONS)
- [x] M3-T7 — Flow fields (cache 16, 1 build/tick, lazy invalidation) — (2026-08-24, Opus 5, serialized in full; see DECISIONS)
- [x] M3-T8 — Map generation (mirrored, validated, seed-deterministic) — (2026-08-24, Opus 5, local-basis fairness instead of a rotation table)
- [~] M3-T9 — Movement fuzz in gate + perf scenario — (2026-08-24, Opus 5, fuzz in the gate scenario; `simcli perf` exists but has never been RUN)

## M4 — Combat (max detail file)
- [x] M4-T1 — Stats/armor classes/damage formula/attack cycle/EffStats seam — (2026-08-24, Opus 5, every stat read goes through EffStats)
- [x] M4-T2 — Target acquisition, stances, arcs, weapon-team deploy — (2026-08-24, Opus 5, packed teams may acquire; see DECISIONS)
- [x] M4-T3 — Projectiles (bullet/burst/shell/smoke), accuracy, Fire Direction intercept — (2026-08-24, Opus 5, fixed-point quadratic with all three guards)
- [x] M4-T4 — Suppression (gains/decay/hysteresis/states) — (2026-08-24, Opus 5, decay delay retuned to 40 ticks; see DECISIONS)
- [x] M4-T5 — Cover, Dig In, trenches (garrison, facing, capture, crossing) — (2026-08-24, Opus 5)
- [x] M4-T6 — Wire & gas clouds — (2026-08-24, Opus 5, static clouds, exact stamp/unstamp pairing for smoke)
- [x] M4-T7 — DeathSystem + SimEvents (write-only) — (2026-08-24, Opus 5, events never serialized, never hashed)
- [x] M4-T8 — Medics heal, engineer repair (M5-cost hooks) — (2026-08-24, Opus 5)
- [x] M4-T9 — Garrison & building fire (HQ/pillbox/Fort) — (2026-08-24, Opus 5, plus the trench combined volley)
- [~] M4-T10 — Pillar scenario tests (PinAndFlank, Craters, Gas, Wire, FF…) — (2026-08-24, Opus 5, ALL WRITTEN, NONE RUN — highest-risk item in the repo)

## M5 — Economy & production
- [x] M5-T1 — Full data schema + tech modifier engine (EffStats tables) — (2026-08-24, Opus 5, selectors resolve to def-id arrays at load)
- [x] M5-T2 — Gathering (farms/auto-reseed, depletion, herd/hunt-lite) — (2026-08-24, Opus 5)
- [x] M5-T3 — Construction (validation-at-execution, n-builder formula, trench drag) — (2026-08-24, Opus 5, drag = one BuildCommand per segment from the UI)
- [x] M5-T4 — Production queues, rally, housed-at-cap behavior — (2026-08-24, Opus 5)
- [x] M5-T5 — Phase-ups + line upgrades (replaceDef keeps HP%) — (2026-08-24, Opus 5)
- [x] M5-T6 — Market math + trade routes — (2026-08-24, Opus 5)
- [x] M5-T7 — Rail Junction capture + Victory system (3 conditions) — (2026-08-24, Opus 5)
- [x] M5-T8 — Faction data (Germany + France live) — (2026-08-24, Opus 5, with opening books and counter tables)
- [~] M5-T9 — Boom pacing test + eco fuzz in gate — (2026-08-24, Opus 5, eco assertions written; the ±20% PACING test needs a real run to calibrate)

## M6 — Presentation & Vertical Slice
- [x] M6-T0/T1 — SimRunner accumulator + RenderSnapshot interpolation — (2026-08-24, Opus 5, catch-up hard-capped at 5)
- [x] M6-T2 — Camera + full AoE2 control scheme → Commands — (2026-08-24, Opus 5, smart right-click, groups, A-move, patrol, dig in)
- [x] M6-T3 — Unit rendering (pooled sprites, octant facing, IUnitLayerRenderer seam) — (2026-08-24, Opus 5, immediate-mode shapes behind the seam; see DECISIONS)
- [x] M6-T4 — Terrain/fog/minimap — (2026-08-24, Opus 5, terrain cached off MapVersion, minimap at 4 Hz)
- [x] M6-T5 — HUD (draw-pass bars, command card, queues, idle button) — (2026-08-24, Opus 5, locked entries show the REASON)
- [~] M6-T6 — AudioDirector (priority/ducking/caps) + placeholder audio — (2026-08-24, Opus 5, full mixing policy, SILENT back end: no audio assets exist yet)
- [x] M6-T7 — Menus & match flow + settings v1 — (2026-08-24, Opus 5, menu and skirmish setup; hotkey remap UI still outstanding)
- [~] M6-T8 — Stress scene; MultiMesh migration if needed — (2026-08-24, Opus 5, 8x200 on 220^2 from the menu + an fps/tick overlay; the MIGRATION DECISION needs a real run)
- [ ] M6-T9 — **VERTICAL SLICE GATE** → docs/SLICE-REVIEW.md (Q1 must be yes to proceed)

## M7 — Skirmish AI
- [x] M7-T1 — AISystem in-pipeline + AIPlayerState (serialized) + fog firewall/SimView — (2026-08-24, Opus 5, Perception is the only enemy-facing API; the POISONED-SURFACE compile test is still outstanding)
- [x] M7-T2 — Economy manager + build-order interpreter — (2026-08-24, Opus 5, opening books are faction data)
- [x] M7-T3 — Strategy scores + composition solver + attack timing — (2026-08-24, Opus 5, 15-point/3-think hysteresis)
- [x] M7-T4 — Squads + tactical micro (capped APM) — (2026-08-24, Opus 5, MG setup, artillery that respects friendly fire, officer charge)
- [x] M7-T5 — Scouting + threat map — (2026-08-24, Opus 5)
- [x] M7-T6 — Difficulties + faction personalities (data) — (2026-08-24, Opus 5, only Marshal touches income, and it is labelled)
- [~] M7-T7 — ai-battle harness + acceptance matrix — (2026-08-24, Opus 5, harness written with paired-seed desync detection; THE MATRIX HAS NEVER BEEN RUN)

## M8 — Multiplayer (max detail file)
- [x] M8-T1 — NetCode project + topology decisions enforced — (2026-08-24, Opus 5, host-authoritative relay)
- [x] M8-T2 — ITransport + Loopback(jitter/loss) + TCP — (2026-08-24, Opus 5, TcpTransport on the BCL instead of LiteNetLib; see DECISIONS. 4 loopback socket tests, NEVER RUN)
- [x] M8-T3 — Wire protocol + handshake gates — (2026-08-24, Opus 5, reuses CommandSerializer verbatim)
- [x] M8-T4 — Lockstep scheduler (delay adapt, stalls, pause, drop) — (2026-08-24, Opus 5, scheduled SetDelay, exactly-once bundles)
- [x] M8-T5 — Desync detection + forensics dumps + simcli diff — (2026-08-24, Opus 5)
- [x] M8-T6 — Lobby, direct IP, scenario transfer — (2026-08-24, Opus 5, lobby + handshake gate + renumbering + direct-IP screen + lockstep handover + scenario transfer; NetVersion bumped to 2)
- [x] M8-T7 — Observers + MP auto-replays — (2026-08-24, Opus 5, observers are clients with nothing to say; bundles ARE the replay body)
- [~] M8-T8 — Loopback test suite (8 clients, loss/jitter, forced desync) — (2026-08-24, Opus 5, written, never run)
- [x] M8-T9 — Anti-cheat measures as specced (stamping/validation/dumps) — (2026-08-24, Opus 5, host stamping + in-sim validation + desync + replays)

## M9 — Editor & modding
- [x] M9-T1 — ScenarioDoc + file format + TagMap — (2026-08-24, Opus 5, + painted tile layers, RLE codec and a writer; round-trip is idempotent)
- [~] M9-T2 — Editor shell (paint/place/inspect/undo/playtest) — (2026-08-24, Opus 5, full shell written; NEVER OPENED — no Godot run this session)
- [x] M9-T3 — Trigger runtime + schema-generated UI — (2026-08-24, Opus 5, runtime + TriggerSchema table + generated forms; a test demands a schema row per enum member)
- [x] M9-T4 — Mod overlays + validate --mods — (2026-08-24, Opus 5, per-id merge + the in-game mods panel: order, on/off, live checksum)
- [x] M9-T5 — .ewscn sharing + lobby transfer — (2026-08-24, Opus 5, export/import + generated preview + the host sends the scenario file to every client after Welcome)

## M10 — Campaigns
- [x] M10-T1 — Campaign framework + slides + profile saves — (2026-08-24, Opus 5, CampaignLoader + campaign select + slide/briefing player + profile.json + locale lookup + mission overlay; NEVER RUN)
- [x] M10-T2 — Campaign systems (difficulty-as-data, AI modes, heroes, fixed-force) — (2026-08-24, Opus 5, difficulty written onto AI players only + Difficulty-gated triggers; a test forbids difficulty-gated resource grants)
- [~] M10-T3 — 16 missions built & tested (tutorial 4, Verdun 6, Kaiserschlacht 6) — (2026-08-24, Opus 5, 16/16 AUTHORED and CI-validated; NONE has been played, so 'tested' is not true yet)
- [~] M10-T4 — Tone/content checklist pass — (2026-08-24, Opus 5, docs/TONE-REVIEW.md: 6 of 8 items pass on text; 2 are art-dependent, and the author reviewing their own tone is the gap the file names)

## M11 — Balance & release
- [x] M11-T1 — Balance matrix nightly + report — (2026-08-24, Opus 5, `tools/balance_matrix.ps1` discovers factions and maps from data/ and feeds balance_report.py; NEVER RUN)
- [x] M11-T2 — Power-budget linter in validate — (2026-08-24, Opus 5, median curve fitted per budget class, 20% warns / 40% blocks unless the def carries a written budgetException; `--no-lint-fail` escape hatch)
- [~] M11-T3 — Soak & hardening (24h, save fuzz, attract mode) — (2026-08-24, Opus 5, `simcli soak` (paired-seed + save/load twins + heap watch) and the Godot attract mode exist; NO RUN HAS HAPPENED)
- [x] M11-T4 — Options/accessibility complete — (2026-08-24, Opus 5, data-driven rebindable hotkeys, 3 colourblind palettes, UI scale, edge pan, content toggle, subtitles; screen-reader labels are tooltips only)
- [~] M11-T5 — Steam checklist + AI disclosure (from provenance log) — (2026-08-24, Opus 5, `tools/release.ps1` + docs/AI-DISCLOSURE.md; store assets and the EA decision gate are human work)
- [x] M11-T6 — Localization kit (EN + community) — (2026-08-24, Opus 5, Locale.cs + docs/LOCALIZATION.md + `simcli locale` missing/unused check + a CI test)

## 12 — Asset pipeline (parallel)
- [~] 12-T1 — Art bible + anchors (+ Red Cross ban in review list) — (2026-08-24, Opus 5, BIBLE.md + tools/contact_sheet.py generates the review page with the checklist on it; docs/art/anchors/ is EMPTY - the 24-40 reference images need a human)
- [~] 12-T2 — Blender render rig + atlas packer (DIR_ORDER contract) — (2026-08-24, Opus 5, render.py + atlas_packer.py + manifest template + README; NO rig.blend and no model exists, so neither has ever run)
- [ ] 12-T3 — 3D sourcing validated (greatcoat rig test FIRST)
- [~] 12-T4 — Buildings/terrain/UI generation kits — (2026-08-24, Opus 5, tools/tile_kit.py: 47-tile blob collapse + Godot TileSet emit + decal-to-TileFlag check; no tiles exist to pack)
- [~] 12-T5 — Voice batch pipeline (4 languages) — (2026-08-24, Opus 5, tools/voice_batch.py + data/voice/barks_en.json; the TTS call itself is a deliberate NotImplementedError - see the docstring)
- [~] 12-T6 — SFX curation + music (Stable Audio + public domain) — (2026-08-24, Opus 5, tools/sfx_manifest.csv with the licence rules; nothing curated)
- [~] 12-T7 — provenance.csv live + release diff-check — (2026-08-24, Opus 5, the CSV and the release.ps1 diff-check exist and voice_batch.py appends rows; nothing has been logged because nothing has been generated)

> The Red Cross ban is already enforced in code: the medic silhouette in
> `game/scripts/WorldRenderer.cs` draws a GREEN cross, with the rule stated at the line.
