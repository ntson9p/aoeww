# AGENT WORK REPORT — autonomous implementation session

Session: 2026-08-24. Agent: Claude Opus 5 (1M ctx) via Claude Code.

**The constraint that shapes everything below: the user asked for no build, no test and no lint
to be executed.** Every line in this repository was written and checked by reading, not by
running. That is the single most important fact about the current state — the code is complete
and internally consistent as far as careful reading can establish, and it has never been
compiled.

So: the work is real, the plan is followed, and the first hour tomorrow is compile errors.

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
