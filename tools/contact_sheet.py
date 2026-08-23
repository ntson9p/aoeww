#!/usr/bin/env python3
"""
tools/contact_sheet.py — the style-drift review page (plan 12-T1).

    python tools/contact_sheet.py game/assets/units --out docs/art/sheets

Builds one HTML page showing every packed sheet's idle-south frame side by side, at the size the
game actually draws it, plus the same row at 60 px.

WHY THIS EXISTS
---------------
Style drift is invisible one asset at a time and obvious in a row. A unit generated three weeks
after its neighbours will be a shade warmer, or a little more detailed, or lit half a stop
brighter, and nobody notices while looking at it alone in a viewer — they notice in game, months
later, when it is expensive to fix. The plan's rule is that every accepted asset joins a contact
sheet, and this is that sheet.

THE 60-PIXEL ROW IS THE POINT
-----------------------------
The readability test from the art bible is: can you tell what it is at 60 px, in silhouette,
against mud. The page shows that row first, because an asset that fails it fails regardless of
how good it looks at full size — and full size is not a size this game ever draws.

Requires Pillow (`pip install pillow`).
"""

import json
import os
import sys

try:
    from PIL import Image
except ImportError:
    Image = None

THUMB_PX = 128
READ_TEST_PX = 60

# The mud the readability test is judged against, not a neutral grey: a silhouette that reads on
# white and vanishes on the actual battlefield has passed the wrong test.
BACKGROUND = (74, 66, 54)


def load_manifests(asset_dir):
    out = []
    for name in sorted(os.listdir(asset_dir)):
        if not name.endswith(".manifest.json"):
            continue
        with open(os.path.join(asset_dir, name), encoding="utf-8") as handle:
            out.append(json.load(handle))
    return out


def idle_south(asset_dir, manifest):
    """
    The first frame of the first animation, facing S — index 0 of the direction order, which is
    row 0 of the sheet. One frame per unit, always the same frame, or the sheet compares poses
    instead of styles.
    """
    path = os.path.join(asset_dir, "unit_%s.png" % manifest["id"])
    if not os.path.exists(path):
        return None

    size = manifest["framePx"]
    with Image.open(path) as sheet:
        return sheet.convert("RGBA").crop((0, 0, size, size))


def composite(frame, size):
    """Flattens onto the mud so the alpha edge is judged the way the game will show it."""
    scaled = frame.resize((size, size))
    plate = Image.new("RGBA", (size, size), BACKGROUND + (255,))
    plate.alpha_composite(scaled)
    return plate.convert("RGB")


def build(asset_dir, out_dir):
    manifests = load_manifests(asset_dir)
    if not manifests:
        print("no *.manifest.json in " + asset_dir)
        return 1

    os.makedirs(out_dir, exist_ok=True)
    thumbs_dir = os.path.join(out_dir, "thumbs")
    os.makedirs(thumbs_dir, exist_ok=True)

    rows = []
    missing = 0

    for manifest in manifests:
        frame = idle_south(asset_dir, manifest)
        if frame is None:
            print("  WARN no sheet for " + manifest["id"])
            missing += 1
            continue

        big = os.path.join(thumbs_dir, "%s_128.png" % manifest["id"])
        small = os.path.join(thumbs_dir, "%s_60.png" % manifest["id"])
        composite(frame, THUMB_PX).save(big)
        composite(frame, READ_TEST_PX).save(small)

        rows.append({
            "id": manifest["id"],
            "big": os.path.relpath(big, out_dir).replace("\\", "/"),
            "small": os.path.relpath(small, out_dir).replace("\\", "/"),
            "frames": sum(a["frames"] for a in manifest.get("animations", [])),
            "drift": manifest.get("maskDriftPixels", 0),
        })

    html = ["<!doctype html><meta charset='utf-8'><title>Entrenched contact sheet</title>",
            "<style>",
            "body{background:#1b1a18;color:#ddd;font:14px/1.5 system-ui,sans-serif;margin:32px}",
            "h1{font-size:20px;letter-spacing:.08em;text-transform:uppercase}",
            "p{max-width:60em;color:#aaa}",
            ".row{display:flex;flex-wrap:wrap;gap:12px;margin:16px 0 32px}",
            ".cell{text-align:center;font-size:11px;color:#999}",
            ".cell img{display:block;image-rendering:pixelated;border:1px solid #333}",
            "</style>",
            "<h1>Contact sheet</h1>",
            "<p>Every packed unit, idle, facing south, on mud. The 60&nbsp;px row is the",
            "readability test from the art bible: if you cannot tell what it is here, it does not",
            "matter how it looks at full size, because full size is not a size this game draws.",
            "Style drift is invisible one asset at a time and obvious in a row &mdash; scan across,",
            "not down.</p>",
            "<h2>Readability &mdash; 60&nbsp;px</h2><div class='row'>"]

    for row in rows:
        html.append("<div class='cell'><img src='%s' width='%d' height='%d'>%s</div>"
                    % (row["small"], READ_TEST_PX, READ_TEST_PX, row["id"]))

    html.append("</div><h2>Style &mdash; 128&nbsp;px</h2><div class='row'>")
    for row in rows:
        label = row["id"]
        if row["drift"]:
            label += " (mask drift %d px)" % row["drift"]
        html.append("<div class='cell'><img src='%s' width='%d' height='%d'>%s</div>"
                    % (row["big"], THUMB_PX, THUMB_PX, label))
    html.append("</div>")

    html.append("<p>%d unit(s). Review checklist for every asset on this page: silhouette reads "
                "at 60&nbsp;px; palette matches its neighbours; weathering level matches its "
                "neighbours; team-colour mask registers; <strong>no Red Cross emblem "
                "anywhere</strong>.</p>" % len(rows))

    path = os.path.join(out_dir, "index.html")
    with open(path, "w", encoding="utf-8") as handle:
        handle.write("\n".join(html))
        handle.write("\n")

    print("wrote %s (%d unit(s)%s)"
          % (path, len(rows), ", %d missing" % missing if missing else ""))
    return 0


def main(argv):
    if Image is None:
        print("Pillow is required: pip install pillow")
        return 1
    if len(argv) < 2:
        print(__doc__)
        return 1

    out = "docs/art/sheets"
    if "--out" in argv:
        out = argv[argv.index("--out") + 1]
    return build(argv[1], out)


if __name__ == "__main__":
    sys.exit(main(sys.argv))
