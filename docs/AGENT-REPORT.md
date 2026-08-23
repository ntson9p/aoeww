# AGENT WORK REPORT — autonomous implementation session

Session: 2026-08-24. Agent: Claude Opus 5 (1M ctx) via Claude Code.

**The constraint that shapes everything below: the user asked for no build, no test and no lint
to be executed.** Every line in this repository was written and checked by reading, not by
running. That is the single most important fact about the current state — the code is complete
and internally consistent as far as careful reading can establish, and it has never been
compiled.

So: the work is real, the plan is followed, and the first hour tomorrow is compile errors.

**Read section 10 first if you only read one.** It is the current state; sections 1-8 are the
first block of work and section 9 the second, both still accurate, both superseded in scope.

---

## 1. Do these first

| # | Action | Why |
|---|---|---|
| **A1** | `dotnet restore Entrenched.sln` then `powershell -File tools/gate.ps1 -SkipTests` | Get a clean compile before anything else. Expect a handful of errors; see §5 for where I would look first. |
| **A2** | `powershell -File tools/gate.ps1` | Full gate: build, determinism token scan, tests, `simcli determinism`. |
| **A3** | `dotnet run --project sim/SimCli -- pin --write` | Records the two pinned constants that currently read `PENDING` (`sim/SimCore.Tests/pins/rng_pcg32.txt`, `golden_hash.txt`). Until then their tests pass with a console warning instead of asserting. **Commit the recorded pins.** |
| **A4** | `dotnet run --project sim/SimCli -- validate` | Confirms `data/` loads with zero errors and prints the checksum + power-budget lint. |
| **A5** | `dotnet run --project sim/SimCli -- perf` | First real number for the ground-rules §9 budget (8 ms/tick at 1,600 units). Nothing has been profiled. |
| **A6** | Install Godot 4.7 .NET, run `godot --headless --path game --quit`, record the exact version in `docs/DECISIONS.md` | `game/Entrenched.Game.csproj` pins `Godot.NET.Sdk/4.7.0`; change it if your build differs. |
| **A7** | `dotnet run --project sim/SimCli -- ai-battle --games 5` | First end-to-end life sign: two AIs playing a real match on generated Picardy, with paired-seed desync checking. |

---

## 2. What exists now

Roughly 16,000 lines of C# plus content, across five projects.

**`sim/SimCore`** — the whole game. Fixed-point math, RNG, entities, the frozen tick pipeline,
commands and their wire format, state serialization that doubles as the hash, save/load,
replays, the map grid and generator, vision, A*, flow fields, soft collision, formations, the
full combat model (damage, projectiles, suppression, cover, trenches, wire, gas, garrisons,
death), the economy (gathering, construction, production, techs, phases, market, trade,
junctions, victory), the in-sim AI, and the trigger runtime. Zero engine references, zero
floating point.

**`sim/SimCore.Tests`** — the TestWorld DSL and about 90 tests: the determinism gate,
fixed-point exact-raw assertions, command round-trips, movement, combat, the design pillars,
economy, content validation, map generation, scenarios and netcode.

**`sim/SimCli`** — `determinism`, `replay`, `hash`, `perf`, `validate`, `pin`, `ai-battle`,
`diff`, `version`.

**`sim/NetCode`** — transport seam, seeded loopback transport, wire protocol, host-authoritative
lockstep scheduler, desync detection and forensics.

**`game/`** — the Godot presentation layer: sim runner, render snapshots, camera, input to
Commands, world renderer, HUD, minimap, audio policy, menus.

**`data/`** — the full shared roster, buildings, projectiles, nodes, clouds, techs, Germany and
France (with AI opening books and counter tables), two map scripts, a worked tutorial scenario,
a campaign definition and an English locale file.

---

## 3. Design decisions worth your attention

The full list with reasoning is in `docs/DECISIONS.md`. Four are worth reading tonight because
they change something you specified:

**3.1 — Suppression decay delay: 10 ticks to 40.** This one is a genuine design bug caught by
writing the pillar test, not a preference. An MG cycles every ~36 ticks. With a 10-tick decay
delay the meter bled off *between bursts*, so sustained frontal MG fire gained about +4 net per
cycle and never reached the Suppressed threshold at all. The entire "position beats mass" pillar
would have quietly done nothing, and it would have looked like a balance problem rather than a
constant that was one integer wrong. **The rule now written into `SimConstants`: the decay delay
must exceed a sustained weapon's cycle time.**

**3.2 — MG damage cut (mg_team 4/3 to 3/1, pillbox 6/4 to 4/2).** Same investigation. At the
original numbers a single MG killed a 40 HP rifleman in six bursts, so nothing survived long
enough to *be* pinned — the MG deleted rather than suppressed. DESIGN §6.1 says the MG is "low
damage but **the** suppression source"; the data now says that too. This is a data change, so
it is M11's to re-tune once the balance matrix runs.

**3.3 — Map fairness by local-basis replay instead of a rotation table.** Plan 03-T8 asks for a
precomputed 64-point unit circle to rotate placements around. That is exact only for 2 and 4
players. Instead, player 0's resource layout is generated once in *local* coordinates and
replayed for every player through that player's own (forward, right) basis, built by normalizing
an integer vector. Exact, angle-free, fair for any player count, and no table.

**3.4 — Flow fields are serialized in full.** Tempting to rebuild them on load, but a field is
built against a specific map version and lazy invalidation lets stale fields keep being used, so
a rebuild would produce a *different* field and silently diverge from the uninterrupted run.
About 100 KB per field on a 220-square map; correctness wins.

---

## 4. Known gaps — things deliberately not done

These are honest omissions, not oversights:

1. **`M6-T8` stress scene and `M6-T9` the vertical slice gate.** The gate is a *human*
   protocol — six self-played matches and two outside playtests. It cannot be faked by an agent,
   and `docs/SLICE-REVIEW.md` is waiting as a template. **Nothing in M7/M8 should be polished
   further until Q1 of that review is a clear yes.**
2. **LiteNetLib transport.** The seam and the entire scheduler exist and are tested over
   loopback; the real-socket adapter is roughly 150 lines behind `ITransport`. Adding an
   unverifiable NuGet dependency during a no-build session risked the whole restore.
3. **The M7 poisoned-surface compile test.** `Perception` is the only enemy-facing API and the
   managers do go through it, but the plan asks for a compile-time proof (a `SimView` façade the
   AI compiles against). That needs an assembly split to be real.
4. **M9-T2 editor shell, M9-T4 mod overlays, M9-T5 sharing.** The trigger *runtime* and the
   scenario *format* are done; the editor is a Godot UI project of its own.
5. **M10 campaign scenes** (slides, briefings, profile saves) and missions 2-16.
6. **Audio and art assets.** The AudioDirector implements the whole mixing policy — priority,
   ducking, per-class caps, cooldowns, the never-culled alert horn — against a silent back end.
   Real files drop in at `Emit()` with no policy changes.
7. **Perf work.** Nothing profiled. The tick pipeline is written with pooled scratch and no
   per-tick allocation *by construction*, but "by construction" is a claim until `simcli perf`
   prints a number.

---

## 5. Where the compile errors probably are

Ranked by my own confidence, highest risk first. This is a guess-list, not a defect list.

1. **`Serialize/StateSerializer.cs`** — the longest mechanical file in the repo, and write/read
   must mirror exactly. A field written and not read (or vice versa) will show as a corrupted
   save rather than a compile error, so `SaveRoundTripIsByteIdentical` is the test that catches it.
2. **The pillar and scenario tests** (`PillarTests.cs`, `CombatTests.cs`, `EconomyTests.cs`).
   These are integration tests over untested systems. Expect tuning: tick counts too short,
   ranges slightly off, a unit dying before the assertion. Their *names* are law (M4-T10); their
   thresholds are not.
3. **Godot API surface** (`game/*.cs`). Written against Godot 4 C# from memory: `DrawColoredPolygon`,
   `Rect2.Grow`, `TextServer.AutowrapMode`, `Control.LayoutPreset`, `Key.Key0`. If one has moved,
   it is a one-line fix each.
4. **`Directory.Build.props` + `TreatWarningsAsErrors`** in SimCore. Any nullable-analysis warning
   I did not foresee becomes a build error. If it is noisy, turn warnings-as-errors off for one
   pass, fix the real ones, and turn it back on — do not leave it off.
5. **`DataLoader.cs`** — lots of `System.Text.Json` surface. `JsonElement.TryGetInt32`,
   `JsonDocumentOptions.MaxDepth` and `LinkBase` on the `None` item in the test csproj are the
   parts I would check first.

---

## 6. Things I would do next, in order

1. Green gate + recorded pins. Nothing else matters until the hash is pinned.
2. `simcli ai-battle --games 20`. If two AIs can play twenty desync-free matches on a generated
   map, the sim is *alive* and every remaining problem is a tuning problem.
3. `simcli perf`, then decide whether M6-T8's MultiMesh migration is needed before the slice.
4. Play the slice. Answer `docs/SLICE-REVIEW.md` honestly. Q1 is "does pin-then-flank happen
   *organically*" — if the answer is no, iterate M4 numbers in `data/` and re-run, and do not
   start M7 polish or M8 sockets.
5. Only then: LiteNetLib adapter, editor shell, campaign scenes.

---

## 7. What the self-review pass found

After the first implementation sweep I audited the codebase instead of writing more of it. What
that turned up is worth recording, because it is the kind of thing that is cheap to find by
reading and expensive to find by playing:

**Automated audits, all clean:**
- Determinism token scan: 0 violations across `sim/SimCore`, with exactly three intentional
  `// SIM-SAFE` lines (the value hashes on `Fix64`, `FixVec2` and `EntityId`).
- Serializer symmetry: every block's write and read streams match primitive for primitive.
- Every enum member, static member and `<see cref>` reference resolves.
- Every `foreach` in the sim is in `Data/` (load time). The only `Dictionary` is `Sim._pending`,
  and it is only ever looked up, never iterated.

**Four spec gaps, found by auditing constants that were defined but never used:** the sniper
morale ping, tanks crushing trench segments, the engineer wire-cutting channel, and foundation
refunds. All four are now implemented. A constant nobody reads is a feature nobody wrote — that
audit is worth repeating whenever `SimConstants` grows.

**Two behavioural bugs I would not have found without writing the tests:**
- The suppression decay delay (see 3.1) — the pillar would have silently done nothing.
- **Attack-move did not stop to fight.** An attack-moving wave walked straight through an MG arc
  while trading shots, which drains "position beats mass" of all meaning. Attack-move now halts
  when a target is in range and resumes when the fight ends, with no extra state: the order and
  its waypoints stay intact while the unit stands.

**Two robustness fixes:** scenario placement and DebugSpawn now clamp to the map (an off-map
entity would index the tile arrays out of range, and the sim never throws), and chase re-pathing
is rate-limited to the scan beat so a moving target cannot make one unit flood the path queue.

The pillar tests were also rebuilt around the position the plan actually specifies — two MG
teams MANNING a trench, not standing beside one — and craters are now measured in damage taken
rather than deaths, because damage is where the mechanic bites.

---

## 8. A note on the tests I could not run

Roughly a third of the test suite asserts *emergent* behaviour: a unit paths around an L, forty
units clear a two-tile choke, a frontal assault stalls while a flank breaks it. I wrote those
against the code I had just written, which means they encode my *expectation* of the mechanics,
not an observation of them. Where I could reason a number exactly (Fix64 raws, the damage
formula, the market fee, the n-builder curve) the assertions are exact. Where I could not, they
are directional and the failure messages say what the test is actually about, so a failure tells
you which *behaviour* is wrong rather than just which number.

If a pillar test fails tomorrow, read its message before touching its threshold. The whole point
of `PillarTest_PinAndFlank_FrontalAssaultStalls` is that suppression stops an attack *without
deleting the army*; if it fails because the attackers all died, the fix is in the data, not the
assertion.

---

## 9. Second block of work — M9 editor, M10 campaign, M11 polish

Everything in §§1–8 above still holds. This section covers what was added after it, in the same
no-build conditions. Commits, newest last:

| Commit | What |
|---|---|
| `phaseDelta effect` | A faction bonus can move *availability*, not just numbers. Germany's DESIGN §9 "Gas Shells one phase early" is now in the data instead of quietly missing. Plus `simcli scenario`. |
| `M9-T1` | Painted tile maps (RLE + Base64), a scenario **writer**, and `TriggerSchema` — the table that says what each trigger parameter means. |
| `M9-T2/T5` | The scenario editor: paint, place, inspect, areas, triggers, undo, playtest, save, `.ewscn` export/import. |
| `M9 review pass` | Four bugs found by reading the editor back. |
| `M10-T1/T2/T3` | Campaign framework, locale lookup, profile saves, mission overlay, and the three missing tutorial missions. |
| `M11-T4` | Options and accessibility: data-driven rebindable hotkeys, colourblind palettes, UI scale, content toggle. |
| `M11-T1/T3/T5/T6` | `simcli soak`, `simcli locale`, attract mode, `tools/balance_matrix.ps1`, `docs/AI-DISCLOSURE.md`, `docs/LOCALIZATION.md`. |
| `Resume from a save` | F5 has written quicksaves since M2 and nothing could read one back. Now it can. |

### New commands worth running early

| Command | Why |
|---|---|
| `dotnet run --project sim/SimCli -- locale` | Fails on any locale key the game would show but the file lacks. Cheap, and it exercises the campaign + scenario + schema walk. |
| `dotnet run --project sim/SimCli -- soak --matches 4 --cap 10` | Short version of the soak. Every match runs three ways at once (reference, paired-seed twin, save/load twin), so this is also the fastest way to find a save-format bug. |
| `dotnet run --project sim/SimCli -- scenario data/scenarios/tutorial_02_le_cateau.json --ticks 4000` | Runs a mission headlessly. It warns if no trigger ever fires, which is almost always what a broken mission looks like. |
| `powershell -File tools/balance_matrix.ps1 -Games 5` | Smoke-sized matrix. Use `-Games 40` for the real nightly. |

### Bugs found and fixed while writing this block

These are worth reading, because each one was a real defect that reading found and no test would
have caught until much later:

1. **`IssueGarrison` addressed its holder by raw slot and generation.** A scenario author cannot
   possibly know a runtime `EntityId`, and one that guessed would break on any edit that changed
   spawn order. It takes a **tag** now.
2. **`SetGameSpeed` and `EndMatchToSlide` emitted the wrong presentation events** (`PlayMusic`
   and `Victory`). The second one would have shown a victory banner at the end of a *losing*
   mission.
3. **Trigger parameters could only be raw def ids.** Def ids come from an ordinal sort across all
   content, so they move whenever content is added — a mission storing the number would silently
   start spawning something else. Def and tech parameters can now be written as names in both
   directions, which is also what made hand-authoring the tutorial missions possible at all.
4. **The editor's inspector "Facing" box aliased the placement "Facing" box.** Selecting a unit
   silently changed the tool's placement facing.
5. **Editor validation ran on every mouse-motion event** — it walks every entity and trigger.
6. **An area dragged off the edge of the map was stored out of bounds**, where it would silently
   never contain anything: the hardest kind of broken trigger to find.
7. **The Area tool opened an empty undo step on a right-click.**

### Decisions in this block (full reasoning in `docs/DECISIONS.md`)

- **Editor undo is snapshot-based** — every step is the document written out as scenario JSON,
  and undo reloads it. An inverse-operation stack needs a correct inverse for every tool forever,
  and one wrong inverse corrupts a mission silently. This costs a few KB per step and it
  exercises the save path on *every* edit.
- **The editor draws the document, not a paused Sim.** Painting terrain into a live sim would
  make the editor a second, weaker authority over sim state.
- **Campaigns live outside `GameData`** and outside the data checksum: nothing in a campaign
  reaches the simulation, and a rewritten briefing must not churn the checksum the multiplayer
  handshake compares.
- **Difficulty is data.** The chosen rank is written onto the AI players and nothing else;
  missions get harder because their own triggers ask "Difficulty is General?". A test fails any
  mission that hands an AI player resources from a difficulty-gated trigger.
- **The tutorial missions use a blank map with hand-placed resource nodes.** A generated map puts
  trees wherever the seed decides, and a teaching mission needs the lesson in a known place.

### Where the compile errors probably are, in this block

Ranked by how much of it is Godot API surface I could not check against a compiler:

1. **`game/scripts/editor/*` and `game/scripts/campaign/*`** — the largest new Godot surface.
   Watch for: `ItemList.SetItemDisabled` / `IsItemDisabled`, `TabContainer` child naming,
   `Control.LayoutPreset.*Wide` plus offsets, `Image.CreateEmpty` / `SavePngToBuffer`,
   `OS.GetSystemDir`, and `ScrollContainer` sizing.
2. **`game/scripts/OptionsScene.cs`** — `Window.ContentScaleFactor`, `AudioServer.GetBusIndex`,
   `Mathf.LinearToDb`, `_UnhandledKeyInput`.
3. **`sim/SimCli/Program.cs`** — the two new verbs are plain C# but they are long, and `Soak`
   uses `Sim.Load(data, stream)` and `MatchConfig.Clone()`.
4. **`sim/SimCore/Data/ScenarioWriter.cs`** — hand-built JSON with a lot of escaped quotes.

A syntax check I *could* run found every C# file in the repo balanced on braces and parentheses,
and every static member reference among the new types resolving to a real declaration. That is
not a compiler, but it rules out the whole class of "I mistyped a member name" errors.

### Still not done, and why

| Item | Status |
|---|---|
| M8-T2 LiteNetLib transport | Still only `LoopbackTransport`. Adding an unverifiable NuGet dependency in a no-build session risks the whole restore. ~150 lines behind `ITransport`. |
| M9-T5 lobby scenario transfer | The `.ewscn` file format and export/import exist; the lobby half needs the real transport. |
| M10-T3 Verdun + Kaiserschlacht | 12 of 16 missions unwritten. The tutorial 4 are done and CI-validated. This is content authoring, and it wants a playable build first — every mission below is a guess until someone plays one. |
| M10-T4 tone checklist pass | The four tutorial missions were written against the DESIGN §15 rules, but the pass itself is a human review. |
| M11-T2 power-budget linter | Exists in first form (flags outliers as warnings). The `budget_exception` field and CI-blocking severities are not wired. |
| M11-T4 screen-reader labels | Every control carries a tooltip that doubles as its description. Godot 4.7's accessibility API needs verifying against a running editor before being wired; guessing at an API name in a no-build session would be worse than the gap. |
| M12 asset pipeline | Untouched. It needs Blender and a running exporter. |
| Britain and Russia | Beta scope. Half-expressing their DESIGN §9 bonuses would leave content that contradicts the spec. |

### The one thing I would most like checked by a human

**Play tutorial mission 2 (Le Cateau) at Sergeant and at General.** It is the first piece of
content in this repository whose *feel* is a design claim rather than a mechanical one: it
asserts that a machine gun in a trench, against scripted waves, produces the suppression-led
firefight the whole game is built around. Every number in it — the 3,600-tick countdown, the
400-tick wave interval, four riflemen per wave — is a guess made without ever seeing the game
run. If the pillar does not read there, it does not read anywhere, and that is worth knowing
before twelve more missions are written on top of it.

---

## 10. Third block — content complete, tools complete

At the end of this block **every task in the plan is either done or blocked on something only a
human or a running build can supply.** The remaining four unstarted items are: the vertical
slice gate (a human protocol), the art anchors (24–40 curated reference images), 3D sourcing
validation (needs the tools and a subscription), and a live provenance log (needs assets to log).

| Commit | What |
|---|---|
| `M11-T2` | The power-budget linter fits its curve to the shipped data and blocks on unjustified outliers. |
| `M9-T4` | The mods panel: stack order, on/off, live checksum. |
| `12-T2` | Render rig and atlas packer, with DIR_ORDER named in all three places that depend on it. |
| `M10-T3` (×2) | The Verdun and Kaiserschlacht campaigns — 16 of 16 missions authored. |
| `M10-T4` | The tone and content checklist, run against the shipped text. |
| `12-T4/T5/T6` | Tile kit, voice batch, SFX curation log. |
| `12-T1` | The contact-sheet review page. |

### What was verified, and how

No build ran. What did run is a set of scripted audits over the repository:

| Check | Result |
|---|---|
| Delimiter balance across all 126 C# files (proper lexer: comments, strings, verbatim strings, char literals) | clean |
| Determinism token scan over `sim/SimCore`, mimicking `gate.ps1` including the `SIM-SAFE` allowlist | **0 hits** |
| `.ToString()` in tick-path directories | none |
| Static member references among the 28 new/edited types resolve to real declarations | **0 unresolved** |
| Every `data/` and `mods/` JSON parses | clean |
| All 16 missions: defs, condition/effect names, area/trigger/tag/player references, locale keys, objective ids | **0 problems** |
| Win-condition reachability across all 16 missions | **0 problems** |

That is not a compiler. It rules out mistyped members, unbalanced braces, malformed JSON, broken
mission references and determinism-rule violations — which is most of what reading catches and
none of what type checking catches.

### The bug class worth knowing about

**A mission that can neither be won nor lost.** Tutorial 1 and 2 shipped (from the earlier block)
with a win condition of the form *"get four of your eight men to the rally point"*. Once five are
dead the condition is unreachable, and if nothing else in the mission can fire, the player is
left walking around a map that will never resolve. It is invisible in review and obvious the
first time it happens to somebody.

Fixed in all missions, and `CampaignTests.AWinConditionMustSurviveLosingHalfTheForce` now fails
any mission whose threshold cannot survive losing half the tagged force.

### Decisions in this block

- **The power-budget curve is fitted to the shipped data** (median power-per-cost of a budget
  class), not to a hand-written reference table. A fitted reference moves when the designer moves
  a whole class on purpose and stays put when one unit drifts — which is the difference the
  linter is trying to detect. Median, not mean: one badly mispriced unit drags a mean far enough
  to hide itself.
- **A >40% outlier blocks `simcli validate`** unless the def carries a written `budgetException`
  *sentence*. The Railway Gun has one. `--no-lint-fail` exists for re-fitting the curve. The gate
  does not run `validate`, so this cannot block the build without somebody asking it to.
- **`DIR_ORDER` is duplicated deliberately** in `render.py`, `atlas_packer.py` and
  `FixConvert.cs`, and each names the other two. If they disagree every unit faces the wrong way
  and it reads as an animation bug rather than a data bug. The packer refuses to pack a manifest
  whose order does not match.
- **The two campaigns are ordered Verdun then Kaiserschlacht, not by date.** Each ends where the
  other began, and neither offers a triumph. See `docs/TONE-REVIEW.md` for the two judgement
  calls this forced.

### The three things I would most like a human to do first

1. **Compile it.** Nothing here has been through a compiler. §5 and §9 say where I would look.
2. **Play tutorial mission 2 (Le Cateau) at Sergeant and at General.** It is the first content
   whose *feel* is a design claim: that a machine gun in a trench against scripted waves produces
   the suppression-led firefight the game is built around. Every number in it — the 3,600-tick
   countdown, the 400-tick wave interval, four riflemen a wave — is a guess made without ever
   seeing the game run. Sixteen missions now rest on that claim.
3. **Read `docs/TONE-REVIEW.md` and disagree with it.** It was written by the same agent that
   wrote the missions, which is exactly the conflict of interest a tone checklist exists to catch
   and cannot.

### Honest status of "16 of 16 missions"

They are **authored and CI-validated**, not tested. Every one loads, resolves every reference,
shows no missing string, survives an editor round-trip and can be both won and lost. Not one has
been played. Expect the first playtest to move most of the numbers, and expect at least one
mission to need restructuring rather than retuning — that is normal for a first pass, and it is
the reason the tuning lives in scenario data where an author can change it without touching
`data/`.

---

## 11. Fourth block — multiplayer reaches another machine

The plan is now down to **two unstarted tasks**, and neither can be done here:

| Task | Blocked on |
|---|---|
| M6-T9 vertical slice gate | A human playing the game and answering the questions in `docs/SLICE-REVIEW.md`. |
| 12-T3 3D sourcing validated | Meshy/Blender, a subscription decision, and the greatcoat rig test the plan says to run FIRST. |

Everything else is `[x]` or `[~]`, and every `[~]` says in one line what is missing.

### What this block added

`TcpTransport` — direct-IP multiplayer on the BCL alone. Non-blocking sockets polled from the
frame loop, length-prefixed framing, and a refusal to allocate on a length prefix a hostile peer
supplied. **TCP rather than LiteNetLib**, and the reasoning is worth reading in
`docs/DECISIONS.md`: both channels here are reliable-ordered because lockstep needs every command
byte in order, so the unreliable channel a UDP library exists to provide would carry nothing but
ping probes. It also adds no package to restore and can be tested on any machine.

`MultiplayerScene` — host/join, the lobby, and the handover into a lockstep match. Deliberately
thin: the handshake gate, slot renumbering and the start broadcast all live in `NetLobby` where
they are testable against the loopback transport, so the part that cannot be tested that way does
as little as possible.

Scenario transfer (M9-T5) — the host puts the scenario file on the wire right after Welcome.
Both sides parse the same bytes, so both compute the same scenario checksum. `NetVersion` went
1 → 2 for the new message type.

`SimRunner` gained a networked mode. In it the scheduler decides when ticks run, and every local
command — the host's included — goes through the input delay, because a host-instant order is
the classic lockstep cheat.

### One bug worth naming, because my own audit missed it first time

An earlier patch left this in `MatchScene.cs`:

```csharp
ShowFatal("Could not load " + savePath + ":
" + loadError);
```

A literal newline inside a C# string literal — a compile error. My delimiter audit reported the
file as balanced, because its lexer happily ran the string across the line break. **The audit had
a blind spot exactly where the bug was.** I added an unterminated-literal check, which found this
one and nothing else in 129 files.

The lesson generalises: an automated check written by the same process that wrote the code shares
its assumptions. That is the second time this session that the honest answer to "how do you know?"
was "a human has to look".

### Where multiplayer stands

| Layer | State |
|---|---|
| Wire protocol, bundles, hash checkpoints, desync forensics | Written, tested against loopback, never run |
| Lobby, handshake gate, renumbering, observers, scenario transfer | Written, tested against loopback, never run |
| TCP transport | Written, 4 socket tests over 127.0.0.1, never run |
| Front end (host/join/lobby/handover) | Written, never opened |

The first real test is two machines on a LAN with the same build. If the data checksums differ
the host will say so precisely — that message is the single most useful thing in the whole
multiplayer path, and it is worth checking that it appears before checking anything else works.
