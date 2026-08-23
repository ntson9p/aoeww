#!/usr/bin/env python3
"""
tools/atlas_packer.py — sheets, mask verification and Godot SpriteFrames (plan 12-T2).

    python tools/atlas_packer.py out/render [--out game/assets/units]

Takes what `tools/render_rig/render.py` left in a render folder — one PNG per animation,
direction and frame, plus a manifest — and produces:

    unit_<id>.png             rows = 8 directions, columns = frames, animations stacked
    unit_<id>_mask.png        the team-colour mask, pixel-registered with the sheet
    unit_<id>.manifest.json   the manifest, extended with the sheet layout
    unit_<id>.tres            a Godot SpriteFrames resource, one animation per direction

The mask check is the reason this is a separate tool rather than a step inside Blender. Team
colour is applied by tinting the mask and compositing it over the sheet, so a single pixel of
drift shows up in game as colour bleeding around a silhouette (pitfall 3). The packer asserts
registration instead of trusting it, and it FAILS rather than warns: a misregistered mask is not
something anybody notices until it is in a build.

Requires Pillow (`pip install pillow`).
"""

import json
import os
import sys

# Built rather than escaped, so no line in this file has to carry a literal newline escape.
NEWLINE = chr(10)

try:
    from PIL import Image, ImageChops
except ImportError:
    Image = None
    ImageChops = None


# Index 0 = S = toward screen-bottom, then clockwise. Mirrored in render.py and FixConvert.cs.
DIR_ORDER = ["S", "SW", "W", "NW", "N", "NE", "E", "SE"]

# A mask pixel outside the sheet's silhouette is drift. A handful can come from anti-aliasing at
# the very edge, which is why this is a small budget rather than zero.
MASK_DRIFT_BUDGET = 8
ALPHA_THRESHOLD = 24


def load_manifests(render_dir):
    manifests = []
    for name in sorted(os.listdir(render_dir)):
        if not name.endswith(".manifest.json"):
            continue
        with open(os.path.join(render_dir, name), "r", encoding="utf-8") as handle:
            manifests.append(json.load(handle))
    return manifests


def frame_path(render_dir, unit_id, pass_name, anim, direction, index):
    return os.path.join(render_dir, unit_id,
                        "%s_%s_%s_%02d.png" % (pass_name, anim, direction, index))


def sheet_layout(manifest):
    """
    Rows are directions, columns are frames, and animations stack downward in manifest order —
    so a sheet is 8 rows per animation and the row for (anim, direction) is arithmetic, not a
    lookup table. Column count is the widest animation; short ones leave transparent tail cells.
    """
    columns = max(a["frames"] for a in manifest["animations"])
    rows = len(DIR_ORDER) * len(manifest["animations"])
    return columns, rows


def build_sheet(render_dir, manifest, pass_name):
    frame_px = manifest["framePx"]
    columns, rows = sheet_layout(manifest)

    sheet = Image.new("RGBA", (columns * frame_px, rows * frame_px), (0, 0, 0, 0))
    missing = []

    for anim_index, anim in enumerate(manifest["animations"]):
        for dir_index, direction in enumerate(DIR_ORDER):
            row = anim_index * len(DIR_ORDER) + dir_index
            for frame in range(anim["frames"]):
                path = frame_path(render_dir, manifest["id"], pass_name, anim["name"], direction, frame)
                if not os.path.exists(path):
                    missing.append(path)
                    continue
                with Image.open(path) as image:
                    sheet.paste(image.convert("RGBA"), (frame * frame_px, row * frame_px))

    return sheet, missing


def check_mask_registration(sheet, mask):
    """
    Every lit mask pixel must sit inside the sheet's silhouette. Counting the ones that do not is
    a direct measure of drift, and it catches the two ways this goes wrong: a mask rendered at a
    different camera or a mask rendered from a different frame.
    """
    if sheet.size != mask.size:
        return -1

    def binarize(channel):
        return channel.point(lambda v: 255 if v > ALPHA_THRESHOLD else 0)

    silhouette = binarize(sheet.getchannel("A"))
    lit = binarize(mask.convert("L"))

    # Lit in the mask, empty in the sheet. Whole-image ops rather than a Python pixel loop: a
    # 1536x4096 sheet is six million pixels and this runs for every unit in the roster.
    outside = ImageChops.subtract(lit, silhouette)
    histogram = outside.histogram()
    return sum(histogram[1:])


def write_sprite_frames(out_dir, manifest):
    """
    A Godot SpriteFrames resource with one animation per (animation, direction) pair, named
    `<anim>_<dir>` — which is what the unit layer asks for once it stops drawing shapes.
    Written as text so it diffs, and so a human can read what the packer decided.
    """
    unit_id = manifest["id"]
    frame_px = manifest["framePx"]
    columns, _ = sheet_layout(manifest)
    texture_path = "res://assets/units/unit_%s.png" % unit_id

    lines = []
    regions = []

    resource_count = 1
    for anim_index, anim in enumerate(manifest["animations"]):
        for dir_index, direction in enumerate(DIR_ORDER):
            row = anim_index * len(DIR_ORDER) + dir_index
            for frame in range(anim["frames"]):
                resource_count += 1
                regions.append((resource_count, frame * frame_px, row * frame_px, frame_px))

    lines.append('[gd_resource type="SpriteFrames" load_steps=%d format=3]' % (resource_count + 1))
    lines.append("")
    lines.append('[ext_resource type="Texture2D" path="%s" id="1_sheet"]' % texture_path)
    lines.append("")

    for resource_id, x, y, size in regions:
        lines.append('[sub_resource type="AtlasTexture" id="%d"]' % resource_id)
        lines.append('atlas = ExtResource("1_sheet")')
        lines.append("region = Rect2(%d, %d, %d, %d)" % (x, y, size, size))
        lines.append("")

    lines.append("[resource]")
    lines.append("animations = [")

    cursor = 2
    entries = []
    for anim in manifest["animations"]:
        for direction in DIR_ORDER:
            frames = []
            for _ in range(anim["frames"]):
                frames.append('{"duration": 1.0, "texture": SubResource("%d")}' % cursor)
                cursor += 1

            entry = [
                "{",
                '"frames": [%s],' % ", ".join(frames),
                '"loop": %s,' % ("false" if anim.get("holdLast") else "true"),
                '"name": &"%s_%s",' % (anim["name"], direction),
                '"speed": %.1f' % manifest["fps"],
                "}",
            ]
            entries.append(NEWLINE.join(entry))

    # No trailing comma: the Godot variant parser is not guaranteed to forgive one.
    lines.append(("," + NEWLINE).join(entries))
    lines.append("]")

    path = os.path.join(out_dir, "unit_%s.tres" % unit_id)
    with open(path, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines))
        handle.write("\n")
    return path


def pack(render_dir, out_dir):
    manifests = load_manifests(render_dir)
    if not manifests:
        print("no *.manifest.json in " + render_dir)
        return 1

    os.makedirs(out_dir, exist_ok=True)
    failures = 0

    for manifest in manifests:
        unit_id = manifest["id"]
        print("packing " + unit_id)

        if manifest.get("dirOrder") != DIR_ORDER:
            print("  FAIL manifest direction order is %s, expected %s"
                  % (manifest.get("dirOrder"), DIR_ORDER))
            print("       this is the contract with the game's octant picker; nothing else matters"
                  " if it is wrong")
            failures += 1
            continue

        sheet, missing_sheet = build_sheet(render_dir, manifest, "color")
        mask, missing_mask = build_sheet(render_dir, manifest, "mask")

        for path in missing_sheet[:5]:
            print("  WARN missing frame " + path)
        if len(missing_sheet) > 5:
            print("  WARN ... and %d more missing frames" % (len(missing_sheet) - 5))

        drift = check_mask_registration(sheet, mask)
        if drift < 0:
            print("  FAIL mask is a different size from the sheet")
            failures += 1
            continue
        if drift > MASK_DRIFT_BUDGET:
            print("  FAIL mask drifts from the silhouette by %d pixels (budget %d)"
                  % (drift, MASK_DRIFT_BUDGET))
            print("       re-render both passes from the same camera; do not hand-fix the mask")
            failures += 1
            continue

        sheet_path = os.path.join(out_dir, "unit_%s.png" % unit_id)
        mask_path = os.path.join(out_dir, "unit_%s_mask.png" % unit_id)
        sheet.save(sheet_path)
        mask.save(mask_path)

        columns, rows = sheet_layout(manifest)
        manifest["sheet"] = {
            "columns": columns,
            "rows": rows,
            "rowsPerAnimation": len(DIR_ORDER),
            "widthPx": columns * manifest["framePx"],
            "heightPx": rows * manifest["framePx"],
        }
        manifest["maskDriftPixels"] = drift

        with open(os.path.join(out_dir, "unit_%s.manifest.json" % unit_id), "w", encoding="utf-8") as handle:
            json.dump(manifest, handle, indent=2)
            handle.write("\n")

        tres = write_sprite_frames(out_dir, manifest)
        print("  %s  (%dx%d, mask drift %d px)"
              % (os.path.basename(sheet_path), columns, rows, drift))
        print("  " + os.path.basename(tres))

    if failures:
        print("\nFAIL %d unit(s)" % failures)
        return 1

    print("\nPASS %d unit(s)" % len(manifests))
    print("Remember: every packed asset needs a row in docs/art/provenance.csv before it ships.")
    return 0


def main(argv):
    if Image is None:
        print("Pillow is required: pip install pillow")
        return 1
    if len(argv) < 2:
        print(__doc__)
        return 1

    render_dir = argv[1]
    out_dir = "game/assets/units"
    if "--out" in argv:
        out_dir = argv[argv.index("--out") + 1]

    return pack(render_dir, out_dir)


if __name__ == "__main__":
    sys.exit(main(sys.argv))
