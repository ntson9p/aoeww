#!/usr/bin/env python3
"""
tools/render_rig/render.py — the unit render rig (plan 12-T2).

Runs INSIDE Blender, headless:

    blender -b tools/render_rig/rig.blend -P tools/render_rig/render.py -- tools/render_rig/units_render.json

It renders one frame per (animation, direction, frame) into a temp folder and writes a manifest
beside it. Assembling those frames into a sheet is `tools/atlas_packer.py`, which is ordinary
Python with Pillow — Blender's bundled interpreter has no image library, and splitting there is
also what lets the packer verify mask registration without re-rendering anything.

THE CONTRACT THIS FILE OWNS
---------------------------
`DIR_ORDER` below is the same order the game's octant picker uses
(`game/scripts/FixConvert.cs: OctantFromFacing`, index 0 = S = toward screen-bottom, then
clockwise). If these two ever disagree every unit in the game faces the wrong way, so the
constant is duplicated deliberately, in exactly two places, and both name the other.

Everything else here is the plan's normative spec, in code rather than in prose:

  camera   orthographic, 30 degrees above horizontal, 8 yaw stops at 45 degrees
  light    fixed key sun from NW-high, shadows fall SE (the AoE2 convention)
  scale    1 tile = 128 px at zoom 1.0; a 1.75 m human reads about 60 px tall
  frames   idle 8, walk 12, attack 10, death 12 at 15 fps, plus class specifics
  output   per unit: colour frames, TEAMCOLOR mask frames, and a manifest

Pitfall 1 from the plan applies to everything downstream: fix the source and re-render. A
hand-painted correction to a sheet destroys the reason this pipeline exists.
"""

import json
import math
import os
import sys

try:
    import bpy
    import mathutils
except ImportError:      # pragma: no cover - only importable inside Blender
    bpy = None
    mathutils = None


# ---------------------------------------------------------------- the contract ---

# Index 0 = S = toward screen-bottom, then CLOCKWISE. Mirrored in FixConvert.cs.
DIR_ORDER = ["S", "SW", "W", "NW", "N", "NE", "E", "SE"]

# Yaw applied to the MODEL (not the camera) so every direction shares one camera and one light
# rig. Direction i is the model rotated by i * 45 degrees.
DIR_YAW_DEGREES = [i * 45.0 for i in range(len(DIR_ORDER))]

CAMERA_ELEVATION_DEGREES = 30.0
SUN_YAW_DEGREES = 315.0            # from the north-west, so shadows fall south-east
SUN_ELEVATION_DEGREES = 55.0

PIXELS_PER_TILE = 128
FPS = 15

# A vertical segment of height h projects to h * cos(elevation) in an orthographic view tilted
# by `elevation` above the horizontal; a horizontal one across the view is unaffected. The tile
# scale is therefore defined on the horizontal axis, and model height is derived from it.
REFERENCE_HUMAN_METRES = 1.75
REFERENCE_HUMAN_PIXELS = 60

DEFAULT_FRAME_SIZES = {
    "infantry": 128,
    "cavalry": 192,
    "gun": 192,
    "vehicle": 256,
}

# Frame counts from the plan. `event` is the frame the muzzle flash or impact belongs on.
# It is a PRESENTATION hint only: combat timing truth is `windupTicks` in the def data, and the
# renderer stretches or holds the animation to fit. Never the other way round (pitfall 4).
DEFAULT_ANIMATIONS = [
    {"name": "idle", "frames": 8},
    {"name": "walk", "frames": 12},
    {"name": "attack", "frames": 10, "event": 4},
    {"name": "death", "frames": 12, "hold_last": True},
]

CLASS_ANIMATIONS = {
    "mg": [{"name": "setup", "frames": 10}],
    "engineer": [{"name": "dig", "frames": 10}],
    "artillery": [{"name": "fire", "frames": 12, "event": 3}],
}


def tiles_per_metre():
    """1 tile in metres, derived from the reference human rather than guessed."""
    human_tiles = REFERENCE_HUMAN_PIXELS / float(PIXELS_PER_TILE)
    human_tiles_unprojected = human_tiles / math.cos(math.radians(CAMERA_ELEVATION_DEGREES))
    return REFERENCE_HUMAN_METRES / human_tiles_unprojected


# ------------------------------------------------------------------- scene set-up ---

def setup_render(scene, frame_px):
    scene.render.resolution_x = frame_px
    scene.render.resolution_y = frame_px
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = True
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.fps = FPS


def setup_camera(scene, frame_px):
    camera = scene.camera
    if camera is None:
        raise RuntimeError("rig.blend has no camera; the rig is not a rig without one")

    camera.data.type = "ORTHO"
    # The frame is frame_px wide, and 128 px is one tile, so the frame covers this many tiles.
    camera.data.ortho_scale = frame_px / float(PIXELS_PER_TILE)

    elevation = math.radians(CAMERA_ELEVATION_DEGREES)
    distance = 20.0
    camera.location = (0.0,
                       -distance * math.cos(elevation),
                       distance * math.sin(elevation))
    # Look down the +Y axis, tilted down by the elevation. X stays screen-right.
    camera.rotation_euler = (math.radians(90.0 - CAMERA_ELEVATION_DEGREES), 0.0, 0.0)
    return camera


def setup_light(scene):
    """
    One sun, fixed forever. Per-model lighting changes are banned by the plan: relighting means
    re-rendering everything, and that is the point — a sheet lit differently from its neighbours
    is visible instantly on the contact sheet and invisible in a diff.
    """
    sun = None
    for obj in scene.objects:
        if obj.type == "LIGHT" and obj.data.type == "SUN":
            sun = obj
            break
    if sun is None:
        raise RuntimeError("rig.blend has no sun lamp")

    yaw = math.radians(SUN_YAW_DEGREES)
    pitch = math.radians(90.0 - SUN_ELEVATION_DEGREES)
    sun.rotation_euler = (pitch, 0.0, yaw)
    return sun


def find_subject(scene, name):
    obj = scene.objects.get(name)
    if obj is None:
        raise RuntimeError("no object named '%s' in the blend file" % name)
    return obj


# --------------------------------------------------------------------- rendering ---

def teamcolor_materials():
    """Materials whose name starts with TEAMCOLOR_ drive the team-colour mask pass."""
    return [m for m in bpy.data.materials if m.name.startswith("TEAMCOLOR_")]


def set_mask_pass(enabled):
    """
    The mask pass renders TEAMCOLOR_* materials white and everything else black, so the packer
    can tint one greyscale channel per player instead of re-rendering per colour. Emission keeps
    it independent of the lighting, which is what makes the mask register pixel-for-pixel with
    the colour pass (pitfall 3).
    """
    for material in bpy.data.materials:
        if not material.use_nodes:
            continue
        output = material.node_tree.nodes.get("Material Output")
        if output is None:
            continue

        emission = material.node_tree.nodes.get("MASK_EMISSION")
        if emission is None:
            emission = material.node_tree.nodes.new("ShaderNodeEmission")
            emission.name = "MASK_EMISSION"
        white = 1.0 if material.name.startswith("TEAMCOLOR_") else 0.0
        emission.inputs[0].default_value = (white, white, white, 1.0)

        material["_mask_link"] = enabled
        links = material.node_tree.links
        if enabled:
            links.new(emission.outputs[0], output.inputs[0])
        else:
            surface = material.node_tree.nodes.get("Principled BSDF")
            if surface is not None:
                links.new(surface.outputs[0], output.inputs[0])


def render_unit(scene, unit, out_dir):
    name = unit["id"]
    frame_px = unit.get("framePx", DEFAULT_FRAME_SIZES.get(unit.get("class", "infantry"), 128))
    subject = find_subject(scene, unit.get("object", name))

    setup_render(scene, frame_px)
    setup_camera(scene, frame_px)
    setup_light(scene)

    animations = list(DEFAULT_ANIMATIONS)
    animations.extend(CLASS_ANIMATIONS.get(unit.get("class"), []))
    animations.extend(unit.get("extraAnimations", []))

    frames_dir = os.path.join(out_dir, name)
    os.makedirs(frames_dir, exist_ok=True)

    for pass_name, mask in (("color", False), ("mask", True)):
        set_mask_pass(mask)

        for anim in animations:
            action = unit.get("actions", {}).get(anim["name"])
            if action is None:
                print("  skip %s/%s: the blend file has no action for it" % (name, anim["name"]))
                continue

            assign_action(subject, action)
            start = int(action.get("start", 1))

            for dir_index, yaw in enumerate(DIR_YAW_DEGREES):
                subject.rotation_euler.z = math.radians(yaw)

                for frame in range(anim["frames"]):
                    scene.frame_set(start + frame)
                    scene.render.filepath = os.path.join(
                        frames_dir,
                        "%s_%s_%s_%02d.png" % (pass_name, anim["name"], DIR_ORDER[dir_index], frame))
                    bpy.ops.render.render(write_still=True)

    set_mask_pass(False)
    write_manifest(unit, frame_px, animations, out_dir)


def assign_action(subject, action):
    """Actions are named in the manifest so one rig file can hold a whole animation library."""
    if subject.animation_data is None:
        subject.animation_data_create()
    blender_action = bpy.data.actions.get(action["action"])
    if blender_action is None:
        raise RuntimeError("no action named '%s' in the blend file" % action["action"])
    subject.animation_data.action = blender_action


def write_manifest(unit, frame_px, animations, out_dir):
    manifest = {
        "id": unit["id"],
        "framePx": frame_px,
        "fps": FPS,
        "dirOrder": DIR_ORDER,
        "pixelsPerTile": PIXELS_PER_TILE,
        "cameraElevationDegrees": CAMERA_ELEVATION_DEGREES,
        "metresPerTile": round(tiles_per_metre(), 4),
        "animations": [
            {
                "name": a["name"],
                "frames": a["frames"],
                "event": a.get("event", -1),
                "holdLast": bool(a.get("hold_last", False)),
            }
            for a in animations
        ],
        "_note": "Frame counts are presentation. Combat timing truth is windupTicks in def data.",
    }

    path = os.path.join(out_dir, unit["id"] + ".manifest.json")
    with open(path, "w", encoding="utf-8") as handle:
        json.dump(manifest, handle, indent=2)
        handle.write("\n")
    print("  manifest: " + path)


# -------------------------------------------------------------------------- main ---

def parse_args(argv):
    if "--" in argv:
        return argv[argv.index("--") + 1:]
    return []


def main():
    if bpy is None:
        print(__doc__)
        print("This script only runs inside Blender.")
        return 1

    args = parse_args(sys.argv)
    if not args:
        print("usage: blender -b rig.blend -P render.py -- <manifest.json> [out_dir]")
        return 1

    with open(args[0], "r", encoding="utf-8") as handle:
        job = json.load(handle)

    out_dir = args[1] if len(args) > 1 else job.get("outDir", "out/render")
    os.makedirs(out_dir, exist_ok=True)

    scene = bpy.context.scene
    units = job.get("units", [])
    print("rendering %d unit(s) at %d fps, %s" % (len(units), FPS, ",".join(DIR_ORDER)))

    for unit in units:
        print("unit: " + unit["id"])
        render_unit(scene, unit, out_dir)

    print("done. next: python tools/atlas_packer.py " + out_dir)
    return 0


if __name__ == "__main__":
    sys.exit(main())
