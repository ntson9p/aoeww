# Localization kit (M11-T6)

Entrenched ships in English and takes community translations. This file is the whole contract.

## The rule the code enforces

**No player-facing string is ever written in code or in a mission.** Menus, missions, briefings
and slides all reference a *locale key*, and the key is resolved once, at the last possible
moment, by `game/scripts/Locale.cs`.

Inside the simulation this is not a style preference, it is a hard requirement: a `DisplayText`
trigger effect carries the number `1101`, never a sentence. The sim is deterministic and
hash-compared across machines, so it cannot contain text that differs by language.

Two checks keep it true:

- `dotnet run --project sim/SimCli -- locale [--language en]` — lists every key the game will
  show and every string the file holds, and fails on any key that is missing.
- `sim/SimCore.Tests/CampaignTests.cs` runs the same check in CI for every shipped campaign.

## File format

`data/locale/<language>.json`:

```json
{
  "language": "en",
  "strings": {
    "1101": "26th August. We stopped at a low ridge outside Le Cateau...",
    "mission.tutorial_02_le_cateau.name": "Le Cateau",
    "campaign.tutorial.name": "The Old Contemptibles"
  }
}
```

Keys come in two shapes:

| Shape | Used by | Example |
|---|---|---|
| Numeric | Trigger effects inside a mission (`DisplayText`, `ObjectiveAdd`, `StartCountdown`) | `"1101"` |
| Dotted | Anything the front end shows | `"mission.tutorial_02_le_cateau.name"` |

Numeric ranges are allocated per mission so two authors never collide:

| Range | Owner |
|---|---|
| 1000–1099 | Tutorial mission 1 (Mons) |
| 1100–1199 | Tutorial mission 2 (Le Cateau) |
| 1200–1299 | Tutorial mission 3 (the Marne) |
| 1300–1399 | Tutorial mission 4 (First Ypres) |
| 2000–2999 | Verdun campaign (reserved) |
| 3000–3999 | Kaiserschlacht campaign (reserved) |
| 9000+ | Community scenarios |

## Translating

1. Copy `data/locale/en.json` to `data/locale/<your language>.json` and change `"language"`.
2. Translate the values. **Leave the keys exactly as they are.**
3. Run `dotnet run --project sim/SimCli -- locale --language <your language>`.
4. Anything you have not reached yet falls back to English line by line — a partial translation
   is a usable translation, and the game will never show a bracketed key just because a file is
   incomplete. `[like.this]` in-game means the key is missing from *both* files.

Select the language in Options; it is stored in `user://profile.json`.

## Scenario-local strings

A shared scenario carries its own text. Put it in `<scenario id>.locale.json`, in the same shape,
beside the scenario file; `.ewscn` packages carry it as `locale/en.json` and unpack it there. The
strings merge on top of the base language when that scenario loads.

## What is deliberately NOT translated

Voice barks stay in the speaker's own language — German units speak German, French units speak
French — because they are flavour rather than information (DESIGN §14). Subtitles for them are
translated, and subtitles can be turned off in Options.

Faction names use locale keys (`faction.germany.name`) and *are* translated; unit and building
ids (`line_infantry_1`) are internal identifiers and never appear on screen.

## Notes for translators

- Narration is written as letters home: plain, first person, past tense, no triumphalism. Keep
  that register — it is the tone rule the whole campaign is reviewed against (DESIGN §15).
- Briefings are factual and carry dates and place names. Keep the dates.
- Casualties are acknowledged on both sides. Do not sharpen the language against one side.
- Countdown labels (`"Nightfall in"`) are followed by a clock, so they must read as a prefix.
