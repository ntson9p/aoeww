# M10 — Campaigns (tutorial + Verdun + Kaiserschlacht)

**Goal:** DESIGN §12 shipped: 4-mission tutorial ("The Old Contemptibles"), 6-mission "They Shall Not Pass" (France/Verdun), 6-mission "Kaiserschlacht" (Germany/1918), all built **in the M9 editor** (dogfooding is the point: if a campaign mission needs a mechanism the editor lacks, extend M9 for everyone, never hardcode).

**DoD:** all 16 missions playable at 3 difficulties, completion persisted, narration slides with VO play between missions, historical-briefing screens present, an external playtester finishes the tutorial without instructions, and the content passes the DESIGN §15 tone rules (reviewed against the checklist below).

## T1 — Campaign framework
`data/campaigns/<id>.json`: ordered missions `{scenarioRef, slidesBefore[], slidesAfter[], briefingKey, unlocks}`; profile save (`user://profile.json`): per-mission completion × difficulty, settings. Scenes: campaign select (locked/unlocked states), slide player (full-art image, narrated text w/ letter-home framing, skip, subtitles), historical briefing screen ("what really happened" text + period photo treatment + further-reading lines), post-mission stats.

## T2 — Campaign-specific systems (all generic, editor-exposed)
Difficulty scaling as **scenario data** (per-difficulty spawn-count multipliers & trigger toggles — campaign AI never gets eco cheats; harder = more/smarter scripted forces); `SetAiMode` modes from M7 (defend_zone, timed_waves, hunt_player, escort); hero units = tagged uniques with death-triggers (defeat or narrative branch); fixed-force mission support (production locked via LockTech/building absence); mid-mission saves (M2 save system already handles arbitrary state — just UI).

## T3 — Mission slate (content spec lives in DESIGN §12; build order here)
Tutorial 1 (move/stances/terrain, Mons) → 2 (defense, MGs, Le Cateau) → 3 (eco basics + counterattack, Marne) → 4 (full Phase II kit, First Ypres). Verdun: alternates defense set-pieces with one eco/logistics mission (Voie Sacrée escort) and ends on a retake-the-fort assault. Kaiserschlacht: teaches offense (infiltration no-artillery mission; breakthrough with creeping barrage; **outrunning-supply mission where income shrinks as you advance** — build as junction-trickle triggers; Second Marne reversal; fighting-withdrawal finale). Rule from DESIGN: no two consecutive missions with the same objective archetype; every gimmick uses shipped mechanics.

## T4 — Tone & content checklist (gate before "content complete")
Letters-home narration (no triumphalism); casualties acknowledged both sides; briefings factual with dates/places; no Red Cross emblems in any slide art (DESIGN §15 hard rule); gas missions respect the content toggle (abstract mode swaps naming/VFX via the M6 mechanism, missions still function); German campaign iconography period-correct (no anachronisms); difficulty names/rank flavor consistent across factions.

## Pitfalls
- Trigger scripts that assume the player didn't delete/lose a tagged unit — every tagged-entity trigger needs a dead-branch (M9's UnitsDead conditions exist for this). Playtest each mission trying to break sequence.
- Slides/VO are the schedule risk, not code: lock scripts early, batch VO generation (plan 12) once per language, keep retake cost low by regenerating only changed lines (per-line files).
- Don't balance missions by editing shared `data/` — mission-local overrides only (scenario data), or skirmish balance drifts.
