#!/usr/bin/env python3
"""
tools/tile_kit.py — terrain tile families and autotile masks (plan 12-T4).

    python tools/tile_kit.py out/terrain --out game/assets/terrain

Takes a folder of generated terrain tiles and produces, per family:

    terrain_<family>.png        the packed tile sheet
    terrain_<family>.tres       a Godot TileSet with the 47-tile blob mask assembled
    terrain_<family>.json       the manifest the packer wrote

INPUT LAYOUT
------------
    out/terrain/<family>/base_<n>.png       interior variants (at least one)
    out/terrain/<family>/edge_<mask>.png    optional hand-authored edges
    out/terrain/<family>/decal_<name>.png   crater, trench, wire overlays

Only `base_*` is required. Everything else is generated: the whole point of a tile kit is that a
family is a handful of seamless interiors plus rules, not 47 hand-drawn tiles.

WHY 47 AND NOT 256
------------------
An 8-neighbour blob has 256 combinations, but a corner only matters when both of its edges are
also filled — so the 256 collapse to 47 distinct tiles. This is the standard blob set, and
Godot's terrain system expects exactly it. `blob_index()` below is the collapse, and it is the
one piece of this file worth reading twice.

TILE FLAGS ARE NOT ART
----------------------
Crater, trench and wire decals here MUST correspond to the M3/M4 tile flags of the same name.
The sim decides that a tile has cover; this decides what cover looks like. A decal without a
flag is decoration that lies to the player about what the tile does, which is worse than a plain
tile — so the decal names are checked against the flag list below.

Requires Pillow (`pip install pillow`).
"""

import json
import os
import sys

try:
    from PIL import Image
except ImportError:
    Image = None

TILE_PX = 128

# Must match TileFlag in sim/SimCore/Map/MapGrid.cs. A decal that is not one of these is drawing
# something the simulation does not model.
FLAG_DECALS = {"cover", "trench", "wire", "crossing", "blocked", "nobuild", "forest"}

# The eight neighbours, in the order the blob mask bits are numbered:
# 0 N, 1 NE, 2 E, 3 SE, 4 S, 5 SW, 6 W, 7 NW.
NEIGHBOURS = [(0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1)]


def blob_index(mask):
    """
    Collapses a 256-value 8-neighbour mask to its canonical 47-tile blob value.

    A corner bit only counts when both adjacent side bits are set: a diagonal neighbour with a
    gap beside it is not visually connected, so the tile that would show it is the same tile as
    the one without it. Clearing those bits is what turns 256 into 47.
    """
    result = mask
    for corner in (1, 3, 5, 7):
        before = (corner - 1) % 8
        after = (corner + 1) % 8
        if not (mask & (1 << before)) or not (mask & (1 << after)):
            result &= ~(1 << corner)
    return result


def canonical_blob_set():
    """The 47 distinct blob values, ascending. Order is the packing order in the sheet."""
    values = set()
    for mask in range(256):
        values.add(blob_index(mask))
    return sorted(values)


def load_family(family_dir):
    bases, decals = [], {}
    for name in sorted(os.listdir(family_dir)):
        if not name.endswith(".png"):
            continue
        if name.startswith("base_"):
            bases.append(os.path.join(family_dir, name))
        elif name.startswith("decal_"):
            decals[name[len("decal_"):-len(".png")]] = os.path.join(family_dir, name)
    return bases, decals


def build_sheet(bases, blobs):
    """
    One row of variants per blob value. With no hand-authored edges the blob tiles are the
    interior variants cycled — which looks like a solid field, and is the correct placeholder:
    a wrong edge reads as a bug, a missing edge reads as unfinished.
    """
    columns = max(1, len(bases))
    sheet = Image.new("RGBA", (columns * TILE_PX, len(blobs) * TILE_PX), (0, 0, 0, 0))

    tiles = []
    for path in bases:
        with Image.open(path) as image:
            tiles.append(image.convert("RGBA").resize((TILE_PX, TILE_PX)))

    for row, _ in enumerate(blobs):
        for column in range(columns):
            sheet.paste(tiles[column % len(tiles)], (column * TILE_PX, row * TILE_PX))
    return sheet


def write_tileset(out_dir, family, blobs, columns):
    """
    A Godot TileSet in text form: one atlas source, one tile per (blob, variant) cell, and the
    blob value recorded in custom data so the terrain painter and the sim's tile flags can be
    reconciled by a human reading the file.
    """
    lines = [
        '[gd_resource type="TileSet" load_steps=2 format=3]',
        "",
        '[ext_resource type="Texture2D" path="res://assets/terrain/terrain_%s.png" id="1_sheet"]' % family,
        "",
        '[sub_resource type="TileSetAtlasSource" id="1"]',
        'texture = ExtResource("1_sheet")',
        "texture_region_size = Vector2i(%d, %d)" % (TILE_PX, TILE_PX),
    ]

    for row, blob in enumerate(blobs):
        for column in range(columns):
            lines.append("%d:%d/0 = 0" % (column, row))
            lines.append("%d:%d/0/custom_data_0 = %d" % (column, row, blob))

    lines += [
        "",
        "[resource]",
        "tile_size = Vector2i(%d, %d)" % (TILE_PX, TILE_PX),
        'custom_data_layer_0/name = "blob"',
        "custom_data_layer_0/type = 2",
        'sources/0 = SubResource("1")',
    ]

    path = os.path.join(out_dir, "terrain_%s.tres" % family)
    with open(path, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines))
        handle.write("\n")
    return path


def pack(source_dir, out_dir):
    if not os.path.isdir(source_dir):
        print("no such directory: " + source_dir)
        return 1

    families = [d for d in sorted(os.listdir(source_dir))
                if os.path.isdir(os.path.join(source_dir, d))]
    if not families:
        print("no tile families in " + source_dir)
        return 1

    os.makedirs(out_dir, exist_ok=True)
    blobs = canonical_blob_set()
    failures = 0

    for family in families:
        family_dir = os.path.join(source_dir, family)
        bases, decals = load_family(family_dir)

        print("family %s: %d base tile(s), %d decal(s)" % (family, len(bases), len(decals)))
        if not bases:
            print("  FAIL no base_*.png; a family needs at least one interior tile")
            failures += 1
            continue

        stray = sorted(set(decals) - FLAG_DECALS)
        if stray:
            print("  FAIL decal(s) with no matching tile flag: " + ", ".join(stray))
            print("       a decal the simulation does not model lies to the player about the tile")
            failures += 1
            continue

        sheet = build_sheet(bases, blobs)
        sheet_path = os.path.join(out_dir, "terrain_%s.png" % family)
        sheet.save(sheet_path)

        manifest = {
            "family": family,
            "tilePx": TILE_PX,
            "blobValues": blobs,
            "variants": len(bases),
            "decals": sorted(decals),
            "_note": "Decal names correspond to TileFlag values in MapGrid.cs.",
        }
        with open(os.path.join(out_dir, "terrain_%s.json" % family), "w", encoding="utf-8") as handle:
            json.dump(manifest, handle, indent=2)
            handle.write("\n")

        tres = write_tileset(out_dir, family, blobs, len(bases))
        print("  %s  (%d blob tiles x %d variants)"
              % (os.path.basename(sheet_path), len(blobs), len(bases)))
        print("  " + os.path.basename(tres))

    if failures:
        print("\nFAIL %d family(ies)" % failures)
        return 1

    print("\nPASS %d family(ies)" % len(families))
    print("Remember: every packed asset needs a row in docs/art/provenance.csv before it ships.")
    return 0


def main(argv):
    if Image is None:
        print("Pillow is required: pip install pillow")
        return 1
    if len(argv) < 2:
        print(__doc__)
        return 1

    out = "game/assets/terrain"
    if "--out" in argv:
        out = argv[argv.index("--out") + 1]
    return pack(argv[1], out)


if __name__ == "__main__":
    sys.exit(main(sys.argv))
