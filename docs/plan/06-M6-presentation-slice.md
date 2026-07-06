# M6 — Godot Presentation Layer + VERTICAL SLICE GATE (HIGH DETAIL)

**Goal:** the game becomes visible, audible and playable. Godot renders SimCore state (placeholder art), turns input into Commands, and the **Vertical Slice gate** (§T9) decides whether the design is fun before we invest in AI/MP/campaign. Presentation code may use floats/engine features freely — but only *reads* sim state and only *writes* Commands.

**Definition of Done:** the T9 gate checklist, executed and answered in `docs/SLICE-REVIEW.md`.

## T0 — Threading & lifecycle model (read first)

Sim runs on the main thread (v1), driven by `SimRunner : Node`:
```csharp
public override void _Process(double delta) {
    _accum += delta * _speed;                       // floats fine HERE (presentation clock)
    double step = 1.0 / SimConstants.SIM_TPS;
    int safety = 0;
    while (_accum >= step && safety++ < 5) {        // hard cap: never spiral after a hitch
        _local.FlushCommandsInto(_sim);             // pending player commands → this tick
        _sim.Tick();
        _snapshots.Push(_sim);                      // copy render-relevant state (T1)
        _accum -= step;
    }
    _renderAlpha = (float)(_accum / step);
}
```
Wall-clock drives *how many* ticks run; nothing inside SimCore ever sees the clock (M8 replaces the flush with the lockstep scheduler — same seam).

## T1 — Render snapshots & interpolation

`RenderSnapshot`: per entity `(slot, spawn, defId, playerId, posPrev, posCurr, facing, hpFrac, suppState, digState, animCue)` + per-player HUD scalars + drained `SimEvents`. Copied into a pooled double buffer after each tick (no allocation; arrays sized to slot count). Renderer draws at `lerp(posPrev, posCurr, alpha)` — Fix64→float conversion happens exactly here, one-way (`ToFloat()` extension lives in `game/`, not SimCore). Never hold live `Entity` references in nodes; everything by slot into the snapshot.

## T2 — Camera & input → Commands

- Camera2D: WASD/edge-pan/MMB-drag, 4 zoom steps, map-bounds clamp, screen-shake hook (events).
- **Smart right-click** (AoE2 contract): context from target under cursor — enemy⇒AttackTarget, resource/farm⇒Gather, own building⇒Garrison/repair(Laborer), trench⇒Garrison, ground⇒Move (Shift=queue). Left-drag box-select (own units priority), double-click select-type-on-screen, Ctrl+#/# control groups (steal/append variants per DE), grid-hotkey command card, Stop/StandGround/stances, A-move, Patrol, DigIn, SetTrenchFacing, Delete w/ confirm.
- Every input handler ends in exactly one thing: `_local.Queue(Command)` — quantizing mouse world coords via milli-tiles (ground-rules §3 example). Grep-able rule: presentation never calls any `Sim` mutator besides `SubmitCommands`.

## T3 — Unit & building rendering (placeholder-first)

- v-slice art = flat-colored polygons/rects per class (infantry dot-with-helmet silhouette, MG wedge, gun cross, tank block) tinted by player color — readability rehearsal, not programmer laziness: if roles read at a glance as shapes, real sprites only improve it.
- Pooled `Sprite2D` per visible entity (pool grows, never shrinks), `SpriteFrames` chosen by defId; 8-direction row selected from facing vector (largest-|component| octant math, no atan); anim state from `animCue` (Idle/Move/Attack/Die) + Death events spawn corpse fade nodes (presentation-only). Y-sort container; team color via shader `modulate`-mask (real sprites: palette-mask channel per plan 12).
- **Perf ladder (decision pre-made):** pooled Sprite2D until a 1,600-unit stress scene (T8) drops under 60 fps → then migrate *unit layer only* to `MultiMeshInstance2D` per atlas (instance `CUSTOM` data = frame index + team color; vertex shader offsets UVs). The interface seam (`IUnitLayerRenderer`) is written now so the swap is contained; research 01 says per-node dies around ~1k animated nodes, so expect the swap before Beta.

## T4 — Terrain, fog, minimap

- Terrain: `TileMapLayer` painted from MapGrid at load; flags (craters/wire/trench) as an overlay TileMapLayer updated from `MapVersion`-diff events, not per-frame rescans.
- **Fog:** one `Image` (R8: 0 unexplored / 128 explored / 255 visible) per local player updated from sim bitsets every 4th tick (matches VisionSystem cadence), uploaded as texture; full-screen shader multiplies scene (smooth-step edge). Enemy units: drawn only if their tile's visible bit is set (read from snapshot-included player bitset — the *renderer* never decides visibility policy, it just masks).
- Minimap: 256² `Image` — terrain base + per-frame unit dots (team colors, 2px) + fog mask + alert pings + camera frustum; click/drag to move camera; alert flare API.

## T5 — HUD

Top bar: 4 resources + pop + phase + idle-Laborer button (cycles). Bottom left: selection panel (multi-select grid, health bars); bottom center: command card (grid hotkeys, greyed = phase/tech-locked with tooltip reason — pull from `Unlocks`); bottom right: minimap. Production buildings: queue chips + progress; global queue panel toggle (DE QoL, research 03). **Health/status bars: one `CanvasItem._Draw()` pass over visible units** — never per-unit Control nodes (the classic Godot HUD perf trap). Suppression chevron (yellow≥50/red≥90) + dig-in/gas/mask icons, max 2 by priority (DESIGN §14).

## T6 — Audio skeleton

Buses: Master/Music/SFX/Voice/Alerts/Ambient. `AudioDirector` drains SimEvents: priority classes (Alert > Voice > Combat > Ambient > Eco), per-class simultaneous-voice caps (combat 8, blended), per-sound cooldowns, "HQ under attack" horn never culled + minimap flare. Positional: `AudioStreamPlayer2D` pool at event positions with distance attenuation; off-screen events route to the alert channel instead. Placeholder beeps/clicks now; real assets via plan 12 drop-in (path conventions locked here: `assets/audio/{sfx,voice/{en,de,fr},music}/`).

## T7 — Menus & match flow

Boot → Main menu → Skirmish setup (map/size/factions/AI slots/victory toggles/pop cap) → loading (map gen progress) → match → pause menu (SP pauses sim; settings; resign) → post-match stats screen (timeline graphs from per-minute stat snapshots the sim already keeps for M11). Settings v1: resolution/window, audio sliders, hotkey remap table (serialized json), colorblind palettes, content toggle (gas naming — DESIGN §8.5), autosave-replay-on-exit.

## T8 — Stress & perf scenes

Dev scene: load 220² map, spawn 8×200 mixed units via DevCheats, camera scripted sweep; HUD shows fps/tick-ms/draw-calls. Budget check per ground-rules §9; outcome logged in PROGRESS (this scene decides the T3 MultiMesh migration).

## T9 — THE VERTICAL SLICE GATE

Build: Picardy 144², Germany vs France, Phases I–III, roster per DESIGN §16 item 1, **scripted-wave dummy AI** (data-scripted spawns/attacks — deliberately not M7). Protocol: ≥6 self-played matches + ≥2 by an outside human; answer in `docs/SLICE-REVIEW.md`:
1. Does pin→flank→break happen *organically* (not staged)? Did you ever brute-force a defended line profitably (fail)?
2. Is the eco plate-spinning itch present (farms/expansion/junction tension)?
3. Do fights read at a glance (who's pinned, where arcs face)?
4. 3 changes that would most improve fun; 3 things confirmed fun.
5. Any AoE2 muscle-memory violation (control feel)?
**Gate rule:** proceed to M7/M8 only when Q1 is a clear yes; otherwise iterate M4 numbers (data-only where possible) and re-run. Budget 2–4 iterations; record each.

## Pitfalls
1. The catch-up loop cap (T0 `safety < 5`) — without it a debugger pause becomes a sim death-spiral.
2. Reading sim collections live from `_Process` mid-tick — everything through snapshots; the one legal read is building the snapshot right after `Tick()`.
3. Per-unit Control nodes / AnimationPlayers — draw passes and pooled sprites only.
4. Fog decisions in the renderer ("looks visible to me") — visibility is the sim's bitset, full stop.
5. `Image` uploads per frame (fog/minimap) — throttle to vision cadence / 4 Hz respectively.
6. Forgetting `-- headless` smoke test still passes (M1's boot check) after menu work — CI runs it.
