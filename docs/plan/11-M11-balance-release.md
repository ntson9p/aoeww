# M11 — Balance Harness, Polish, Release

**Goal:** tune the game with data, harden it, ship it on Steam.

**DoD:** balance matrix green (below), soak clean, options complete, store checklist done.

## T1 — Balance harness (the M7 tool, aimed at design)
`simcli ai-battle` matrix runs: all faction pairs × 3 maps × 40 games (Captain mirror) nightly → `tools/balance_report.py`: win rates (flag outside 45–55% pairwise), match duration distribution (flag <18 or >45 min medians), unit usage/K-D per cost (flag never-built units and >3× cost-efficiency outliers), phase-timing drift vs DESIGN §4.3 targets. **Workflow law:** balance changes edit `data/` only; each change = one commit with the before/after matrix rows in the message. AI-vs-AI is a *smoke test* for balance, not truth — human playtests decide feel; the matrix catches magnitude errors and never-used content.

## T2 — Power-budget linter (DESIGN §4.2)
`simcli validate` addition: fit cost-vs-stat curve per role class from current data (reference curve anchored to Appendix A analogs); flag units deviating >20% (warning) / >40% or `severity:error` tags (CI-blocking) without a `budget_exception: "<reason>"` field. It lints *pricing sanity*, not balance — the matrix does balance.

## T3 — Soak & hardening
24h looped AI battles (rotating maps/factions/speeds ×8) headless: zero desyncs (paired seeds), zero leaks (RSS flat), zero unhandled exceptions. 8-player 220² stress at ×2 speed. Save/load fuzz (save every 30s, load-continue, hash-compare vs uninterrupted twin). Godot presentation soak: 4h attract-mode (scripted camera over AI match) for VRAM/node leaks.

## T4 — Options & accessibility completeness
Full rebindable hotkeys incl. grid presets (AoE2:DE default layout as `hotkeys/aoe2de.json`), colorblind palettes (verified vs the DESIGN §6.5 faction colors), UI scale, edge-pan toggle/speed, camera zoom limits, content toggle (§8.5) surfaced in first-run flow, subtitles everywhere VO plays, screen-reader labels on menus (Godot a11y), replay/observer UI polish.

## T5 — Steam release checklist
Build pipeline (`tools/release.ps1`): version stamp, three OS exports, symbol archive, data checksum manifest. **AI-content disclosure per Steam's current policy (research 02: two-tier disclosure; be accurate and specific — list generated art/VO/music categories and human-curation process; keep the provenance log, plan 12-T7, as backing evidence).** Store assets, demo build (Phases I–II, 1 map, 1 faction pair — cheap: match-settings preset), achievements deferred post-1.0, price/regionals, wishlist beta → Early Access decision gate documented in DECISIONS.md. Crash reporting: Godot crash handler + opt-in upload; privacy note.

## T6 — Localization
All UI/campaign text via locale keys (M9/M10 enforced); ship EN + community-translation kit (`locale/` JSON + context comments); VO EN-only at 1.0 with subtitles for DE/FR barks kept authentic-language by design (they're flavor, not information — DESIGN §14).

## Pitfalls
- Don't chase 50.0% mirrors: soft-counter webs oscillate; act on persistent >±5 drift with the *smallest* data lever (cost before stats, stats before mechanics).
- Never tune two interacting systems in one commit (suppression numbers + MG cost = unreadable matrix delta).
- The linter is a tripwire, not a designer: a flagged-and-justified exception (Railway Gun) is fine; a silent suppression of the linter is not.
- Release builds must run the determinism gate against the *shipping* data checksum — a last-minute data edit that skips CI is how launch-day desyncs happen.
