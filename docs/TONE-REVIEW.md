# Tone and content review (M10-T4)

The DESIGN §15 checklist, run against the shipped campaign text. This is the gate before
"content complete", and it is a **text** pass: every art-dependent line below is marked pending
because no art exists yet.

Reviewed: 16 missions across three campaigns, and every string in `data/locale/en.json`.

| # | Rule | Status | Notes |
|---|---|---|---|
| 1 | Narration is letters home, not triumphalism | **Pass** | Every narration line is first person, past tense, plain. The three campaign-ending lines were the risk and are the most deliberately flat: "Nobody who was there called any of it a victory or a defeat; they said the year, and left it at that." |
| 2 | Casualties acknowledged on both sides | **Pass** | Explicit in six missions. Tutorial 3 and Verdun 4 both put letters and photographs in the captured enemy position; Tutorial 4 and Verdun 6 have both sides recovering their dead from the same ground. |
| 3 | Briefings factual, with dates and places | **Pass** | Every `mission.*.briefing` opens with a place and a date. Every `mission.*.historical` gives figures where figures are known and says "usually put at" where they are contested. Casualty totals appear once, at Verdun, and are attributed as an estimate. |
| 4 | No Red Cross emblem in any slide art | **Pending — no art exists** | The hard rule is recorded in `docs/art/BIBLE.md`, in `docs/AI-DISCLOSURE.md`, and in the render-rig README. Medics in the roster are `medic`, described as armband-and-green-cross; nothing in text references the emblem. |
| 5 | Gas missions respect the content toggle | **Pass** | Gas appears in Verdun 4 only. The mission grants `gas_shells` to the AI and `gas_masks` to the player and reads no toggle at all: `Profile.AbstractGasMode` is presentation-side, so the mission behaves identically in both modes and cannot drift out of parity. |
| 6 | German campaign iconography period-correct | **Pending — no art exists** | Text side is clean: no anachronisms, no post-1918 vocabulary, no symbols. The Kaiserschlacht narration deliberately avoids every phrase later appropriated by the stab-in-the-back myth, and mission 6's historical note names that appropriation rather than leaving the fact bare. |
| 7 | Difficulty names and rank flavour consistent | **Pass** | Sergeant, Lieutenant, Captain, General, Marshal across all factions. Marshal is labelled with its economy bonus in the UI (`ai.marshal.honestLabel`), which is the DESIGN §11 honesty rule. |
| 8 | No player-facing raw strings | **Pass** | Enforced, not reviewed: `simcli locale` fails on any missing key, and `CampaignTests` runs the same check in CI. |

## Two judgement calls worth recording

**The Kaiserschlacht ends without a victory.** Mission 6 is a withdrawal and its win condition is
getting companies across a canal. A campaign about 1918 that let the German player finish on a
triumph would be a different game with different politics, and one that finished on a
humiliation would be equally editorial. Getting an army across a river in order is what actually
happened, and it is the only ending here that is neither.

**The armistice is stated, not dramatised.** Mission 6's closing narration gives it one clause —
"Six weeks later it was over" — and moves straight to the counting. Every draft that made more of
the moment read as either relief or grievance, and both are arguments the game does not need to
make.

## What still needs a human

- Items 4 and 6 cannot be signed off until M12 produces art. Both are per-asset checks and both
  are already in the render-rig review checklist.
- A native-speaker pass on the German and French voice lines, before any voice batch is
  generated (plan 12-T5). None exist yet.
- A read-through by somebody who did not write it. Tone is the one thing an author cannot
  review, and this file was written by the same agent that wrote the missions — which is
  precisely the conflict of interest a checklist is supposed to catch, and cannot.
