# ART BIBLE (plan 12-T1)

**Status: skeleton.** The pipeline this describes is not built yet; this file exists so that the
first generated asset has something to be judged against, rather than the other way round.

## The look, in one sentence

AoE2:DE's HD lineage: pre-rendered 3D at a fixed orthographic camera, muted Picardy earth
palette, readability over realism, silhouettes that resolve at minimum zoom.

## Hard rules

1. **No Red Cross emblem. Anywhere.** The red cross on white is protected under the Geneva
   Conventions and games have been forced to patch it out. Medics and Aid Stations use a white
   armband, a green cross, or stretcher iconography. This is checked in the review pass for
   every asset, and the placeholder renderer already draws a GREEN cross
   (`game/scripts/WorldRenderer.cs`).
2. **Fix the source, re-render.** Hand-painting over a rendered sheet destroys the pipeline's
   reason to exist. A bad sheet is a bug report against the model, the rig or the prompt.
3. **No period-inappropriate iconography.** Imperial German symbols only; this is 1914-1918, and
   the WWII vocabulary belongs to a different war.
4. **Commercial licence tiers only**, logged in `provenance.csv` at generation time.

## Camera and scale (the contract with the renderer)

- Orthographic, 30 degrees above horizontal, 8 yaw stops at 45 degrees.
- `DIR_ORDER = S, SW, W, NW, N, NE, E, SE`. Index 0 is S, toward screen-bottom. This constant
  lives in exactly two places: the render manifest and `game/` — see
  `FixConvert.OctantFromFacing`.
- 1 tile = 128 px at zoom 1.0. Reference human 1.75 m is about 60 px tall.
- Frames: infantry 128 square, cavalry and guns 192, vehicles 256, buildings footprint x 128
  plus overhang.
- Key light from NW-high so shadows fall SE (the AoE2 convention). Lighting NEVER changes
  per model: relighting means re-rendering everything, by design.

## Readability contract (DESIGN 6.5)

- Weapon teams: always 2-3 figures plus a distinct large weapon silhouette.
- Single figure = individual soldier. Wheels or tracks = vehicle, at minimum zoom.
- Faction reads as palette plus helmet silhouette: Pickelhaube/Stahlhelm, Adrian, Brodie,
  Papakha. Role reads as posture plus equipment.
- The faction palette must be colourblind-safe. The placeholder palette in
  `FixConvert.PlayerColors` is the current candidate and needs verification.

## The test that matters

If a unit's role cannot be read from its silhouette at 60 px, no amount of texture will save it.
The vertical slice deliberately ships flat shapes for exactly this reason: if roles read as
shapes, real sprites can only improve it.

## Anchors

`docs/art/anchors/` holds the 24-40 curated reference images every generation prompt cites.
Empty until the pipeline starts.
