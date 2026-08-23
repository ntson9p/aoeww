# The render rig (plan 12-T2)

Turns 3D models into the 8-direction sprite sheets the game draws. This folder is the normative
spec in executable form; `docs/plan/12-asset-pipeline.md` is the prose version.

## Running it

```
blender -b tools/render_rig/rig.blend -P tools/render_rig/render.py -- tools/render_rig/units_render.json
python tools/atlas_packer.py out/render --out game/assets/units
```

The first command renders one PNG per animation, direction and frame, plus a manifest. The second
assembles the sheets, **verifies mask registration**, and writes Godot `SpriteFrames` resources.

They are separate on purpose: Blender's bundled Python has no image library, and splitting there
is also what lets the packer re-check a drop without re-rendering it.

## The one contract that matters

```
DIR_ORDER = S, SW, W, NW, N, NE, E, SE      (index 0 = S = toward screen-bottom, then clockwise)
```

It appears in exactly three places, and each one names the other two:

| Where | What it is |
|---|---|
| `tools/render_rig/render.py` | the order rows are rendered in |
| `tools/atlas_packer.py` | the order rows are packed in, asserted against the manifest |
| `game/scripts/FixConvert.cs` — `OctantFromFacing` | the order the game indexes rows by |

If these disagree, every unit in the game faces the wrong way, and it will look like an animation
bug rather than a data bug. The packer refuses to pack a manifest whose order does not match.

## The rest of the spec, in one table

| Thing | Value | Why |
|---|---|---|
| Camera | orthographic, 30° above horizontal | AoE2 lineage; flat enough to read at zoom, tall enough to show a trench |
| Yaw stops | 8, every 45° | The model rotates, not the camera, so all directions share one light rig |
| Light | one sun, NW-high, shadows fall SE | AoE2 convention. **Never change it per model:** relighting means re-rendering everything, by design |
| Scale | 1 tile = 128 px at zoom 1.0 | Fixed by the game's `FixConvert.TILE_PX` |
| Reference | a 1.75 m human ≈ 60 px tall | The scale everything else is judged against; `render.py` derives metres-per-tile from it rather than guessing |
| Frames | idle 8, walk 12, attack 10, death 12 at 15 fps | Plus class specifics: MG setup 10, engineer dig 10, artillery fire 12 |
| Frame size | infantry 128², cavalry/guns 192², vehicles 256² | Buildings snap to footprint × 128 plus an overhang margin |
| Team colour | a mask pass over `TEAMCOLOR_*` materials | One greyscale mask tinted per player, rather than a sheet per colour |

## Rules that are not negotiable

1. **Fix the source and re-render.** Hand-painting a correction onto a sheet destroys the reason
   this pipeline exists — the next re-render silently loses the fix, and nobody finds out until
   the animation changes.
2. **Regenerate whole families, never one stray unit.** Style drift between sessions is the
   failure mode that ruins a sprite set, and it is invisible one unit at a time.
3. **`windupTicks` in the def data is combat timing truth.** The renderer stretches or holds an
   animation to fit it. If an attack reads wrong at that speed, change the animation, not the
   balance data.
4. **An asset without a row in `docs/art/provenance.csv` does not ship.** `tools/release.ps1`
   enforces it. The log backs both the Steam AI disclosure and the copyright posture.
5. **The Red Cross emblem never appears** (DESIGN §15). Medics use a white armband or a green
   cross. Generative tools volunteer the red cross constantly for this period, so it is checked
   per asset rather than trusted.

## Status

No `rig.blend` exists yet, and no model has been generated. `units_render.json` is a template
whose ids already match `data/units.json`, so the first rig that lands can be rendered without
anybody deciding the roster again.

The first thing to test, before subscribing to anything for a year, is a **greatcoated soldier**:
long coats and slings are the known weak point of automatic rigging, and they are most of this
game's roster.
