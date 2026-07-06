# 12 — Asset Pipeline (parallel track, HIGH DETAIL)

**Goal:** turn research 02's verified 2026 tool landscape into a repeatable factory: consistent 8-direction animated unit sprites, buildings/terrain/UI, multilingual voice, SFX, music — with licensing hygiene good enough for a commercial Steam release. Runs in parallel with M4–M8; the game consumes drops via the M6 path conventions.

**Art style (locked):** HD pre-rendered look (AoE2:DE lineage) via **3D models batch-rendered to sprites** — the technique AoE2 itself used, modernized with AI model generation. Rejected alternative (logged): direct 2D/pixel generation (PixelLab/Retro Diffusion) — viable and cheaper, but style-consistent 8-direction *vehicles* defeat 2D generators, and re-render-ability (new anims, palette, lighting fixes) is the pipeline's whole value.

## T1 — Art bible & anchors
`docs/art/BIBLE.md` + `docs/art/anchors/` (24–40 curated images): muted earth palette + per-faction accent (colorblind-checked set from DESIGN §6.5), silhouette rules (§6.5), readability-over-realism doctrine, weathering level, **hard rule: no Red Cross emblem** (DESIGN §15 — medics use white armband/green cross). Every generation prompt cites anchor images; every accepted asset joins a contact-sheet review page (style drift is caught in the sheet, not in-game).

## T2 — The render rig (normative spec)
`tools/render_rig/` — Blender LTS + Python, manifest-driven, headless (`blender -b rig.blend -P render.py -- units_render.json`).
- **Camera:** orthographic, elevation 30° above horizontal, 8 yaw stops at 45°; **direction order in sheets = S, SW, W, NW, N, NE, E, SE (index 0 = S = toward screen-bottom)** — this exact order is the contract with M6's octant picker; it lives in one constant (`DIR_ORDER`) in both the render manifest and `game/` code.
- **Light:** fixed key sun from NW-high (shadows fall SE — AoE2 convention), soft fill, no per-model lighting changes ever (relight = re-render everything, by design).
- **Scale:** 1 tile = 128 px at zoom 1.0; reference human 1.75 m ≈ 60 px tall; frame sizes: infantry 128², cavalry/guns 192², vehicles 256², buildings snapped to footprint × 128 + overhang margin. Shadow: baked via shadow-catcher pass composited under the sprite.
- **Animation set (per unit class, frame counts at 15 fps):** idle 8, walk 12, attack 10 (**`eventFrame` tagged in manifest** — but combat *timing* truth is `windupTicks` in def data; the renderer stretches/holds animation to fit, never the reverse), death 12 (hold last), plus class-specifics (MG setup 10, dig 10, artillery fire+recoil 12).
- **Output:** per unit: `unit_<id>.png` sheet (rows = 8 dirs, cols = frames, anims stacked in manifest order), `unit_<id>_mask.png` (team-color grayscale — from materials named `TEAMCOLOR_*` rendered in a mask pass), `unit_<id>.manifest.json` (frame size, DIR_ORDER, anim table w/ fps + eventFrame). `tools/atlas_packer.py` converts manifests → Godot SpriteFrames `.tres` + verifies mask alignment.

## T3 — 3D model sourcing (per research 02)
- **Humanoids:** concept image (frontier image model or Scenario w/ style anchors, T-pose orthographic prompt) → **Meshy Pro** image-to-3D → its auto-rig + preset animation library for the T2 set; export FBX→Blender. Quality gates: silhouette read at 60 px, ≤15k tris, rig sanity (greatcoats/capes are the known auto-rig weak point — test the greatcoat soldier FIRST, before subscribing a year).
- **Vehicles/guns:** image→3D static mesh; simple manual armatures in Blender (turret yaw, wheel spin, recoil slide — 30 min each, reused across variants).
- **Fallbacks:** Tripo (cleaner topology), TRELLIS.2 local (free, no per-asset cost) — evaluate quarterly; **AccuRIG 2** if Meshy rigging disappoints (Mixamo is alive-but-abandoned; don't build on it).
- Faction variants = material/texture swaps + helmet meshes on shared rigs (Pickelhaube/Adrian/Brodie/Papakha per DESIGN §6.5) — one soldier rig family serves ~20 units.

## T4 — Buildings, terrain, UI (direct 2D)
Buildings: single-view generation (Scenario custom-trained on the bible, or frontier model + anchors), perspective-corrected to T2 camera geometry (checker-overlay QA step), damage states (intact/damaged/rubble) generated as edits of the accepted base. Terrain: seamless tile families (Picardy grass/mud/chalk, Flanders mud, snow post-1.0) + crater/trench/wire overlay decals matching M3/M4 tile flags; Godot terrain-autotile masks assembled by `tools/tile_kit.py`. UI: icon grammar (64 px, 2 px outline, role-first silhouettes), 9-patch panels, cursors; generated per-family in one batch each to hold style.

## T5 — Voice (ElevenLabs, per research 02)
`data/voice/barks_<lang>.json`: per class × {select ×3, move ×3, attack ×2, underFire, pinned, dig, mask-on} + campaign narration lines (M10). One cast: 3–4 voice profiles per faction language (EN/DE/FR/RU), period-neutral wording (native-speaker review pass before batch). `tools/voice_batch.py`: API batch → OGG 48 kHz → ffmpeg loudnorm (dialog −16 LUFS) → `assets/audio/voice/<lang>/<class>_<bark>_<n>.ogg`. Regeneration is per-line (files, not sessions) so retakes are cheap. Commercial tier only (research 02 licensing rule).

## T6 — SFX & music
- SFX: **library-first** — Sonniss GDC bundles + Freesound **CC0-only** curation into `tools/sfx_manifest.csv` (source, license, edit note); AI gap-fill (ElevenLabs SFX / Stable Audio SFX) for the weird ones (gas hiss under wind, trench dig loop, period tank clatter). Sharp weapon sounds get layered mixes (mechanical + body + tail) — the M6 AudioDirector expects 2–3 variants each.
- Music: **Stable Audio 3.0** (open weights, licensed training data — the low-risk option per research 02; **Udio is unusable, Suno still carries live-lawsuit risk — decision logged**) for the orchestral score (per-phase intensity layers + stingers, M6 hooks), **plus pre-1926 public-domain recordings** (US PD since 2026: period songs — Tipperary, Madelon, gramophone-flavored menu/credits tracks) sourced from Library of Congress National Jukebox; keep provenance rows for each.

## T7 — Provenance & disclosure (non-optional)
`docs/art/provenance.csv` — one row per shipped asset: file, tool+version, prompt/seed or source URL, date, license tier at generation time, human-edit description. This backs (a) Steam's AI disclosure (two-tier policy per research 02 — the disclosure text is drafted in M11-T5 and kept current from this log) and (b) the copyright posture (raw AI output is uncopyrightable per the 2026 cert denial — human selection/edits/compilation are what we can protect; the log proves them). Rules: paid/commercial tiers only for shipped assets; no CC-BY-NC anywhere (AudioCraft is banned for this reason); review checklist includes the Red Cross scan.

## Pitfalls
1. **Fix the source, re-render** — hand-painting over rendered sheets destroys the pipeline's reason to exist. A sheet edit is a bug report against the model/rig/prompt.
2. Style drift across sessions: regenerate whole families with pinned settings/seeds, never one stray unit "real quick".
3. Mask misalignment (team color bleeding) — atlas packer asserts pixel-registration between sheet and mask.
4. Animation/timing drift: def-data `windupTicks` is truth; if an attack anim reads wrong at that speed, change the anim, not the data.
5. Meshy rig on long coats/slings — validated FIRST (T3); budget manual Blender rig fixes for the 10% failures rather than fighting the generator.
6. Licensing amnesia: an asset without a provenance row doesn't ship; the release script (M11) diff-checks `assets/` against the CSV.
