# DECISIONS — append-only log

Every locked or ambiguous-and-resolved decision gets a row. Never edit old rows; supersede with a new one.

| Date | Decision | Why / evidence |
|---|---|---|
| 2026-07-06 | Engine: Godot 4.7+ (.NET), desktop only; no web build promises | C# desktop proven at scale; C# web export doesn't exist (research/01) |
| 2026-07-06 | Sim = pure C# lib `SimCore`, zero Godot refs; Godot renders only | Determinism, headless testing, MP/replays/AI harness all depend on it (plan 00) |
| 2026-07-06 | Fixed-point Q32.32 `Fix64`; vendor FixPointCS core or inline impl in plan 02 | float/double nondeterministic cross-platform (research/01) |
| 2026-07-06 | No angles in sim — vectors + dot/cross only | Removes trig/LUT correctness risk entirely (plan 00 §3.3) |
| 2026-07-06 | Own pathfinding/collision; Godot Navigation/physics banned from sim | Both float-based & nondeterministic (Godot issue #112976; research/01) |
| 2026-07-06 | No RVO/ORCA; AoE2-style soft push collision | Float-native, complexity unjustified (plan 03 T5) |
| 2026-07-06 | SIM_TPS = 20, render interpolation | Micro feel vs CPU; constant, revisit only via this log |
| 2026-07-06 | MP: lockstep + input delay, host-authoritative relay over LiteNetLib; no host migration v1; drop ⇒ defeat + StandGround | Factorio model; research/01 (plan 08 T1) |
| 2026-07-06 | Anti-cheat: honesty doctrine — no client map-hack prevention possible in lockstep; stamping+validation+desync+replays v1; referee server = post-1.0 ranked only | plan 08 T9 |
| 2026-07-06 | Resources: Food / Wood / Steel / Fuel (Fuel = late strategic scarcity; Wood prices trenches; Steel prices forts) | DESIGN §4 role mapping |
| 2026-07-06 | New-mechanics budget: exactly 3 (suppression, entrenchment/cover+craters, capture points); everything else is AoE2 re-themed | Pillar 3 (DESIGN §1) |
| 2026-07-06 | Trench garrison model = AoE2 garrison (untargetable occupants, segment HP, spill damage, rear-arc ×1.5, eject on destruction) | Proven model; aligned DESIGN §8.4 ↔ plan 04 T5 |
| 2026-07-06 | Gas clouds are static (no wind drift); content toggle renames to Incendiary, stats identical | Readability + determinism simplicity (DESIGN §8.5) |
| 2026-07-06 | Naval + combat aircraft: post-1.0; balloon + recon-flight ship in 1.0 | Scope (DESIGN §2/§6.4) |
| 2026-07-06 | Boar-analog hunt micro cut from v1; cattle+deer stay | Depth-vs-scope (plan 05 T2) |
| 2026-07-06 | Supply Control countdown resets on losing junction majority (not pause) | Readability (plan 05 T7) |
| 2026-07-06 | Art: HD pre-rendered 3D→sprite pipeline (Meshy→Blender rig); pixel-art route rejected | Consistency incl. vehicles; re-render-ability (research/02, plan 12) |
| 2026-07-06 | Music: Stable Audio 3.0 + pre-1926 public-domain recordings; **Udio banned** (walled garden), Suno = residual-lawsuit risk, AudioCraft banned (NC license) | research/02 legal findings |
| 2026-07-06 | **No Red Cross emblem anywhere** (Geneva Conventions protection); medic iconography = white armband/green cross | research/03; DESIGN §15 |
| 2026-07-06 | Ratings target ESRB T / PEGI 16; gas + trench warfare at RTS distance is precedented | research/03 (TGW:WF precedent) |
| 2026-07-06 | Scenario scripting v1 = data triggers only; MoonSharp Lua post-1.0; Wasm sandbox rejected as over-engineering | plan 09 / DESIGN §13 |
| 2026-07-06 | AI runs inside the sim pipeline (first phase); AI commands never cross the network; no fog access below Marshal; Marshal = ×1.5 income, honestly labeled | plan 07 T1/T6 |

## Session 2026-08-24 — first implementation pass (agent: Claude Opus 5, no-build constraint)

Everything below was decided while writing code against the plan. Where the plan already
dictated an answer, no row exists — these are the places the plan left a choice, or where
following it literally would have caused a problem.

| Date | Decision | Why / evidence |
|---|---|---|
| 2026-08-24 | One flat namespace `Entrenched.Sim` for all of SimCore; directories organize files only | A namespace called `Math` would shadow `System.Math` inside it, and per-directory namespaces buy nothing when the whole library is one cohesive unit. Fewer using-directives, fewer resolution traps. |
| 2026-08-24 | `SimMath` (integer-only Min/Max/Abs/Clamp/Isqrt/Octile10) instead of `System.Math` anywhere in SimCore | Integer Math is deterministic, but banning the qualified name outright and routing through one greppable helper means the gate scan can stay a blunt instrument. |
| 2026-08-24 | ONE def type (`EntityDef`) covering units, buildings, projectiles, nodes and clouds, in a single def-id space assigned by ordinal sort across ALL content files | `PlayerModifiers` is a dense `[defId, statSlot]` table, which needs one contiguous id space; and one space makes the data checksum trivially total-ordered. |
| 2026-08-24 | Gaia is a real Player at index `PlayerCount`, not owner id -1 | Removes every `if (owner < 0)` special case from systems that index `Players[]`. AoE2 does the same thing. |
| 2026-08-24 | `Entrenched.sln` holds the sim projects only; `Entrenched.All.sln` adds the Godot project; `gate.ps1` builds the sim solution and only touches Godot behind `-IncludeGame` | The determinism gate must not require the Godot .NET SDK to be restorable. SimCore's whole point is that it does not need an engine. |
| 2026-08-24 | Flow fields are SERIALIZED IN FULL (integration values included), not rebuilt on load | A field is built against a specific map version and lazy invalidation lets stale fields keep being used, so recomputing it at load would produce a *different* field and diverge from the uninterrupted run. Size (about 100 KB per field on a 220-square map) is the price of correctness. |
| 2026-08-24 | Small-group moves path PER UNIT to each unit's own formation slot, rather than sharing one A* result from the subgroup centroid (plan 03-T6) | A shared path needs an ownership structure that would itself have to be serialized; per-unit A* is bounded by the existing global expansion budget and puts each unit on its actual destination. Cost: up to 11 searches for a sub-threshold group. |
| 2026-08-24 | Map fairness by LOCAL-BASIS REPLAY rather than by rotating placements around a circle (plan 03-T8) | Rotation needs a trig table and only lands exactly for 2 and 4 players. Generating player 0's layout in local coordinates and replaying it through each player's own (forward, right) basis — built by normalizing an integer vector — is exact, angle-free, and fair for ANY player count. Global features still mirror by exact point reflection; elevation is point-symmetric. |
| 2026-08-24 | Start positions sit on the perimeter of a centred SQUARE ring, evenly spaced by perimeter distance | Integer-exact and evenly spaced for any player count, with no trig table. |
| 2026-08-24 | Oil seeps are TERRAIN (`TerrainType.OilSeep`), not node entities; the Derrick is built on the seep and becomes the node | A node entity would occupy the tile and make the Derrick unbuildable on it. Matches DESIGN 4.1 ("like an AoE2 gold mine with a building gate"). |
| 2026-08-24 | `SUPP_DECAY_DELAY_TICKS` raised from 10 to 40 | **Found by writing the pillar test.** An MG cycles every ~36 ticks; with a 10-tick decay delay the meter bled off between bursts and sustained fire could never accumulate, which silently deleted the entire suppression pillar. The delay must exceed a sustained weapon's cycle time. |
| 2026-08-24 | MG damage cut (mg_team 4/3 to 3/1, pillbox 6/4 to 4/2) | Same test: at the original numbers an MG killed a rifleman in six bursts, so nothing ever lived long enough to be pinned. DESIGN 6.1 says the MG is "low damage but THE suppression source"; the data now says that too. |
| 2026-08-24 | Weapon teams may ACQUIRE a target while packed, and only the FIRING check requires Deployed | Otherwise a packed MG deadlocks: no target so it never sets up, not set up so it never sees a target. The arc test is also skipped while packed, because a packed team has no fixed arc yet. |
| 2026-08-24 | Commands serialize their own `PlayerId` (`[byte type][int playerId][payload]`) | Replay files must be self-contained. The id is still STAMPED by the authority — the M8 host overwrites it on every relayed command, so a client still cannot speak for another player. |
| 2026-08-24 | TestWorld uses 1-BASED player numbers (matching the plan's DSL examples); everything else is 0-based | The plan's examples read `w.Spawn("mg_team", 1, ...)`. Keeping the DSL faithful is worth one conversion at the boundary. |
| 2026-08-24 | Godot scenes are built IN CODE from near-empty `.tscn` stubs | The whole layout stays reviewable in one file and cannot silently drift when the editor rewrites a scene. Revisit if/when an artist needs to edit scenes visually. |
| 2026-08-24 | The vertical-slice unit layer draws flat shapes in IMMEDIATE MODE behind `IUnitLayerRenderer`, rather than pooled Sprite2D | Plan M6-T3 specifies placeholder shapes anyway; immediate-mode drawing skips the SpriteFrames resource plumbing entirely, and the seam the plan actually cares about (for the MultiMesh migration) is still there. |
| 2026-08-24 | NetCode ships WITHOUT a LiteNetLib package reference; only `LoopbackTransport` is implemented | The transport seam and the entire scheduler are testable with zero sockets. Adding an unverifiable NuGet dependency during a no-build session would have risked the whole restore. The adapter is roughly 150 lines behind `ITransport`. |
| 2026-08-24 | NetCode tests live in `SimCore.Tests` rather than a separate `NetCode.Tests` project | One test project, one `dotnet test` invocation in the gate. Split it if the netcode suite grows past a few hundred tests. |
| 2026-08-24 | Pinned constants (golden hash, RNG sequence) ship as `PENDING`; the tests pass with a loud console warning until recorded | They can only be produced by RUNNING the code, and this session could not. Failing a test for a reason the developer cannot act on is worse than a warning. `simcli pin --write` records them. |
| 2026-08-24 | `Scenario` (trigger definitions) is an immutable INPUT held on `SimState` but NOT serialized; only `TriggerRuntime` state is | Exactly the same treatment as `GameData`: definitions are an input the host supplies, state is what the save carries. The scenario checksum travels in `MatchConfig`. |
| 2026-08-24 | Supply Control victory RESETS on losing the majority (not pause) | The plan text records the decision both ways and instructs "implement reset". Implemented as reset; it reads more clearly on a countdown bar. |
| 2026-08-24 | New effect kind `phaseDelta`, with a per-tech shift table (`PlayerModifiers.TechPhaseDelta`) alongside the per-def `StatSlot.Phase` | DESIGN §9 lists Germany's "Gas Shells available one phase early", and the effect model could only change stats, rates, flags and unlocks — so the bonus had been silently dropped. Techs are not defs and have no `StatSlot` row, hence the second table. DESIGN §9 explicitly allows a bonus to move AVAILABILITY; this is the lever that makes that sentence true, and Britain/Russia will need it at Beta. |
| 2026-08-24 | Editor undo is SNAPSHOT-based (each step stores the document as scenario JSON; undo reloads it), with consecutive edits to one field coalesced into a single step | An inverse-operation stack needs a correct inverse for every tool forever, and one wrong inverse corrupts a mission silently and undetectably. A snapshot costs a few kilobytes (painted terrain is nothing but RLE runs) and it exercises the save/load path on EVERY edit, so a document the editor cannot reload is caught the instant it happens rather than at save time. Coalescing exists because a spin-box drag emits a value change per pixel. |
| 2026-08-24 | The editor draws the DOCUMENT directly (EditorRenderer) instead of hosting a paused Sim | Painting terrain in a live Sim means keeping map, flow fields and entity slots consistent with an editor's arbitrary edits — a second, weaker authority over sim state. The document is the only truth, and Playtest always builds a fresh Sim from it (M9 pitfall 3). |
| 2026-08-24 | Editor validation is author-facing and NEVER blocks a save | Half-finished work must always be savable; a mission with a dangling area id is a problem to show, not a reason to refuse to write the file. |
