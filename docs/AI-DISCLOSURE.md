# AI content disclosure (M11-T5)

This is the source text for the Steam store page's AI-content disclosure, and the reasoning
behind it. It is a working document: **it must be re-checked against Steam's current policy
immediately before submission**, because that policy has changed more than once and this file
was written against the version described in `docs/research/02-*`.

## What Steam asks for

Two tiers:

1. **Pre-generated content** — anything created with AI tooling during development and shipped
   as a fixed asset. Disclosed on the store page; a description of what was generated and how it
   was reviewed.
2. **Live-generated content** — anything the game generates with AI *at runtime*, on the
   player's machine or on a server. Requires a stronger disclosure and guardrails.

**Entrenched has no live-generated content of any kind.** The game ships fixed assets and a
deterministic simulation; there is no model in the build and no inference at runtime. This is
worth stating plainly on the store page, because it is the tier players ask about.

## Draft store text

> Some art, sound and voice assets in Entrenched were produced with AI tools and then selected,
> edited and assembled by hand. Every shipped asset is logged with the tool, the version and the
> source prompt or reference. The game contains no AI-generated content at runtime: nothing is
> generated on your machine or on a server while you play, and no player input is sent anywhere
> for generation.
>
> Categories produced with AI assistance: [FILL FROM PROVENANCE LOG BEFORE SUBMISSION]
>
> Categories produced without AI tooling: game design, simulation code, balance data, mission
> scripts and campaign writing.

The bracketed line is filled from `docs/art/provenance.csv` at release time — not from memory.
Being specific is the whole point of the disclosure; a vague one is worse than none, because it
reads as evasion and it is not checkable.

## Why the provenance log is the backing evidence

`docs/art/provenance.csv` carries one row per shipped asset: file, tool, version, prompt or
source, date, licence tier, and whether a human edited it. `tools/release.ps1` refuses to build
a release if an asset exists without a row (plan 12-T7).

That log backs two separate things:

- **The disclosure.** It is the only way to say precisely what was generated without guessing.
- **The copyright posture.** Raw generated output is not copyrightable on its own; what can be
  protected is the human selection, editing and compilation. The log is the record of that human
  work, per asset.

Two rules the log enforces, both non-negotiable:

- The licence tier at generation time must be a **commercial** tier. No CC-BY-NC anywhere in the
  build, ever, for any asset.
- Every visual asset passes the review checklist, which includes the **Red Cross emblem scan**.
  The emblem is protected under the Geneva Conventions and national law; it does not appear in
  this game (DESIGN §15, hard rule). Generative tools volunteer it constantly for medical
  subjects in this period, so this is checked per asset rather than trusted.

## Current status

At the time of writing the vertical slice draws its placeholder art in code, so no asset has
been generated and the provenance log is empty. The disclosure text above cannot be finalised
until the M12 asset pipeline has produced the shipping assets.

## Before submission — checklist

- [ ] Re-read Steam's current AI disclosure policy; this file is out of date by default.
- [ ] Fill the category list from `docs/art/provenance.csv`, not from memory.
- [ ] Confirm the "no runtime generation" claim still holds for the shipping build.
- [ ] Confirm every provenance row names a commercial licence tier at generation time.
- [ ] Confirm the Red Cross scan is signed off for every visual asset.
- [ ] Record the final store text and the submission date in `docs/DECISIONS.md`.
