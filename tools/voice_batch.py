#!/usr/bin/env python3
"""
tools/voice_batch.py — the voice batch pipeline (plan 12-T5).

    python tools/voice_batch.py --language en                 # dry run: lists what would change
    python tools/voice_batch.py --language en --write         # generates missing lines only
    python tools/voice_batch.py --language en --write --force  # regenerates everything

Reads `data/voice/barks_<lang>.json`, generates one OGG PER LINE, normalises it with ffmpeg to
the dialogue target, and writes it to the path the AudioDirector expects:

    assets/audio/voice/<lang>/<class>_<bark>_<n>.ogg

WHY PER LINE, AND NOT PER SESSION
---------------------------------
Retakes. A voice session that produces one archive per batch makes fixing a single bad line cost
the whole batch, and the line WILL be bad — a name mispronounced, a reading too cheerful for the
scene. One file per line means a retake costs one line, and the diff shows exactly which line
changed. It also means this script can be run again at any time and only produce what is
missing, which is what makes it safe to put in CI.

RULES THIS SCRIPT ENFORCES
--------------------------
1. Commercial licence tier only. Set ENTRENCHED_VOICE_TIER to the tier you are on; a tier this
   script does not recognise as commercial stops the run (research 02 licensing rule).
2. Every generated file gets a provenance row in docs/art/provenance.csv. An asset without one
   does not ship — tools/release.ps1 refuses to build.
3. Barks stay in the speaker's language. This script never translates: barks_de.json holds
   German words written for German soldiers, not a translation of the English (DESIGN 14).
4. Nothing is written without --write. The default is a report.

Requires: ffmpeg on PATH. The TTS call itself is behind `synthesize()` so the provider can be
swapped without touching the pipeline.
"""

import argparse
import json
import os
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

# Dialogue loudness target. Music and effects are mixed under this by the AudioDirector, so if
# this number moves, the whole mix moves with it.
LOUDNESS_LUFS = -16
SAMPLE_RATE = 48000

COMMERCIAL_TIERS = {"creator", "pro", "scale", "business", "enterprise"}

BARK_SLOTS = ["select", "move", "attack", "underFire", "pinned", "dig", "maskOn"]


def barks_path(language):
    return os.path.join(ROOT, "data", "voice", "barks_%s.json" % language)


def out_dir(language):
    return os.path.join(ROOT, "assets", "audio", "voice", language)


def load_barks(language):
    path = barks_path(language)
    if not os.path.exists(path):
        print("no such file: " + path)
        return None
    with open(path, encoding="utf-8") as handle:
        return json.load(handle)


def enumerate_lines(doc):
    """Yields (class, slot, index, text, profile) for every line in the file."""
    for class_id, entry in sorted(doc.get("classes", {}).items()):
        profile = entry.get("profile", "")
        for slot in BARK_SLOTS:
            lines = entry.get(slot)
            if not lines:
                continue
            for i, text in enumerate(lines):
                yield class_id, slot, i + 1, text, profile


def report_missing_slots(doc):
    """A missing slot is usually an oversight, and it is silent in game: the class falls back."""
    for class_id, entry in sorted(doc.get("classes", {}).items()):
        missing = [s for s in BARK_SLOTS if not entry.get(s)]
        if missing:
            print("  note: %s has no %s line(s)" % (class_id, ", ".join(missing)))


def target_path(language, class_id, slot, index):
    return os.path.join(out_dir(language), "%s_%s_%d.ogg" % (class_id, slot, index))


def synthesize(text, profile, raw_path):
    """
    The provider seam. Everything above this function is provider-agnostic on purpose: the
    licensing rules, the loudness target and the file layout outlive any particular vendor.

    Implement against the current API and return True on success. Deliberately NOT implemented
    here: an unverified API call committed to a repository is worse than an obvious gap, and the
    key handling has to be reviewed by a human before the first paid batch.
    """
    raise NotImplementedError(
        "wire up the TTS provider here; it must write a WAV or MP3 to raw_path.\n"
        "Read the key from the environment, never from a file in the repository.")


def normalise(raw_path, ogg_path):
    """ffmpeg: loudness-normalise to the dialogue target and encode to 48 kHz OGG."""
    command = [
        "ffmpeg", "-y", "-hide_banner", "-loglevel", "error",
        "-i", raw_path,
        "-af", "loudnorm=I=%d:TP=-1.5:LRA=11" % LOUDNESS_LUFS,
        "-ar", str(SAMPLE_RATE),
        "-c:a", "libvorbis", "-q:a", "5",
        ogg_path,
    ]
    result = subprocess.run(command, capture_output=True, text=True)
    if result.returncode != 0:
        print("  ffmpeg failed: " + result.stderr.strip())
        return False
    return True


def append_provenance(rows):
    """One row per generated file. The log is what backs the AI disclosure and the licence."""
    path = os.path.join(ROOT, "docs", "art", "provenance.csv")
    with open(path, "a", encoding="utf-8", newline="") as handle:
        for row in rows:
            handle.write(",".join(row) + "\n")


def main():
    parser = argparse.ArgumentParser(description="Generate unit barks, one file per line.")
    parser.add_argument("--language", default="en")
    parser.add_argument("--write", action="store_true", help="actually generate (default: report only)")
    parser.add_argument("--force", action="store_true", help="regenerate lines that already exist")
    parser.add_argument("--date", default="", help="date stamp for provenance rows (YYYY-MM-DD)")
    args = parser.parse_args()

    doc = load_barks(args.language)
    if doc is None:
        return 1

    if doc.get("language") != args.language:
        print("FAIL %s declares language '%s'" % (barks_path(args.language), doc.get("language")))
        return 1

    lines = list(enumerate_lines(doc))
    print("%s: %d line(s) across %d class(es)"
          % (args.language, len(lines), len(doc.get("classes", {}))))
    report_missing_slots(doc)

    existing = 0
    todo = []
    for class_id, slot, index, text, profile in lines:
        path = target_path(args.language, class_id, slot, index)
        if os.path.exists(path) and not args.force:
            existing += 1
            continue
        todo.append((class_id, slot, index, text, profile, path))

    print("  %d already generated, %d to do" % (existing, len(todo)))

    if not args.write:
        for class_id, slot, index, text, profile, path in todo[:20]:
            print("  would generate %s_%s_%d [%s]  %s" % (class_id, slot, index, profile, text))
        if len(todo) > 20:
            print("  ... and %d more" % (len(todo) - 20))
        print("\nDry run. Pass --write to generate.")
        return 0

    tier = os.environ.get("ENTRENCHED_VOICE_TIER", "").lower()
    if tier not in COMMERCIAL_TIERS:
        print("FAIL set ENTRENCHED_VOICE_TIER to your commercial plan tier before generating.")
        print("     Shipped assets must be generated on a commercial tier; there is no way to")
        print("     retro-license a file that was made on a free one.")
        return 1

    if not args.date:
        print("FAIL pass --date YYYY-MM-DD; provenance rows record when a line was generated.")
        return 1

    os.makedirs(out_dir(args.language), exist_ok=True)
    rows = []
    failures = 0

    for class_id, slot, index, text, profile, path in todo:
        raw = path + ".raw"
        try:
            if not synthesize(text, profile, raw):
                failures += 1
                continue
            if not normalise(raw, path):
                failures += 1
                continue
        except NotImplementedError as ex:
            print("FAIL " + str(ex))
            return 1
        finally:
            if os.path.exists(raw):
                os.remove(raw)

        rows.append([
            os.path.relpath(path, ROOT).replace("\\", "/"),
            "tts", profile,
            '"' + text.replace('"', "'") + '"',
            args.date, tier, "loudnorm only",
        ])
        print("  " + os.path.basename(path))

    if rows:
        append_provenance(rows)
        print("wrote %d provenance row(s)" % len(rows))

    print("FAIL %d line(s)" % failures if failures else "PASS")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
