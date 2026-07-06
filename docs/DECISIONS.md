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
