# Engine & Architecture Research — WW1 Isometric RTS (AoE2-style)

**Date:** 2026-07-05. **Scope:** lock the tech stack for a 2D isometric lockstep RTS (8 players, ~1600 units, solo dev, Windows, AI-assisted).
**Method:** web research July 2026. Items marked **[verified]** have a cited source; items marked **[judgment]** are my assessment.

---

## Executive summary — recommended stack

1. **Engine: Godot 4.7 (.NET edition)** — current stable (June 2026), C# desktop export is production-proven at scale (Slay the Spire 2, EA March 2026, 400k+ concurrent players).
2. **Simulation: a pure C# class library, zero Godot types inside it.** Deterministic fixed-point (Q32.32) integer math only. Godot renders and reads sim state; it never computes it.
3. **Fixed-point math: vendor FixPointCS (copy-source, s32.32) or FixedMathSharp (NuGet, Q32.32 + vectors)**; study Klotho (Apache-2.0, Godot 4.4+/.NET, lockstep + deterministic navmesh/ORCA) for patterns — do not hard-depend on it yet (v0.5.x, "experimental").
4. **Do NOT use Godot physics, NavigationServer, or NavigationAgent2D in sim logic** — Godot physics is confirmed non-deterministic even on one machine; navigation is float32-based. Build own grid collision + flow-field/A* pathfinding (AoE2 does the same conceptually).
5. **Netcode: deterministic lockstep with input delay; host-validates-and-broadcasts relay topology (Factorio model), not full P2P mesh.** Transport: LiteNetLib (active, v2.1.3 Apr 2026); Steam release adds Steam Datagram Relay via Facepunch.Steamworks (the SteamNetGodot combo is prior art).
6. **Rendering 1600 units:** CanvasItem batching first; escalate to MultiMesh2D / RenderingServer direct calls if profiling demands. 1600 is comfortably below what Godot 2D games ship with (Halls of Torment: thousands).
7. **Web build: off the table for now** — Godot C# web export still unshipped as of 4.7 (prototype exists; realistically 4.8+). The engine-agnostic sim library keeps the door open.
8. **Ship desktop Windows first, Linux/macOS nearly free.** Sync-hash + full replay recording from week 1 — it is the only way to debug desyncs.
9. **Rejected alternatives:** Unity (viable, but no advantage without Photon Quantum money/lock-in), MonoGame/FNA (too DIY for solo isometric RTS), Bevy (pre-1.0 churn, no editor), OpenRA fork (GPLv3 engine + C&C economy model is months of rework), 0 A.D./openage (C++/WIP — reference reading only).
10. **Top 3 risks:** (1) any float leaking into sim → desync hell; (2) building own pathfinding/collision is the single biggest engineering item; (3) C#/GC discipline at 1600 units × 8 players in Godot 2D — manageable but must be designed for (zero-alloc tick, batched rendering).

---

## 1. Godot 4.x status (July 2026)

**Current version.** Godot **4.7 stable** is current — endoflife.date lists release 2026-06-18 (another source says announced 1 July 2026); 4.6 released 26 Jan 2026; 4.5 Sep 2025. 3.6 remains the LTS 3.x branch. **[verified]**
- https://endoflife.date/godot , https://godotengine.org/download/archive/
- 4.6 features: https://digitalproduction.com/2026/01/28/godot-4-6-arrives-with-major-cg-friendly-updates/ ; 4.7 beta overview: https://ziva.sh/blogs/godot-4-7

**(a) C#/.NET desktop export: solid.** Desktop (Win/Linux/macOS) has been the fully supported C# platform since early 4.x (official platform-state article). Flagship proof: **Slay the Spire 2** — Godot 4 + C#, Early Access March 2026 on Win/macOS/Linux, >400k concurrent players, ~3M sales in week 1. Mega Crit migrated from Unity mid-project. **[verified]**
- https://godotengine.org/article/platform-state-in-csharp-for-godot-4-2/
- https://godotengine.org/showcase/slay-the-spire-2/ , https://en.wikipedia.org/wiki/Slay_the_Spire_II

**(b) C# web export: still NOT officially supported as of 4.7.** Long-standing issue #70796; a .NET-web prototype was shown at GodotCon Boston (May 2025); official quote: *"we cannot commit to a specific timeline yet"*; active PR #106125; forum consensus expects 4.7-or-more-likely-4.8; an unofficial community build (godot-dotnet-web-export) exists, Windows-only tooling. Plan for **no browser build**. **[verified]**
- https://github.com/godotengine/godot/issues/70796
- https://forum.godotengine.org/t/is-there-an-update-on-exporting-c-projects-to-web/128821
- https://github.com/ComplexRobot/godot-dotnet-web-export

**(c) 2D rendering at unit scale.** Naive per-node Sprite2D scenes degrade at a few hundred–1k animated sprites (forum reports); the standard fixes are MultiMesh (single draw call for thousands of instances; animate via shader/custom instance data) or direct RenderingServer usage. A 2025 write-up measures per-node CharacterBody breaking down ~50 units while MultiMesh renders thousands at 60 FPS (3D case, but the node-overhead lesson transfers). **Shipped proof at higher counts than we need:** Halls of Torment (Godot, Chasing Carrots) pushes thousands of animated on-screen enemies — they hit walls and fixed them via C++ hot paths and threading (open engine let them). Our budget (~1600 units total, ~10–20 Hz sim + interpolation) is below their peak; C# sim replaces their C++ modules. **[verified facts; sizing is judgment]**
- https://docs.godotengine.org/en/latest/tutorials/performance/using_multimesh.html
- https://forum.godotengine.org/t/performance-problems-when-rendering-many-2d-sprites/85055
- https://www.slashskill.com/godot-4-characterbody3d-vs-multimesh-scaling-hundreds-of-units-without-killing-performance/
- https://godotengine.org/showcase/halls-of-torment/ , https://fullcleared.com/features/inside-halls-of-torment-an-interview-with-chasing-carrots/ , https://godotfest.com/talks/a-peek-under-the-hood-technical-learnings-from-halls-of-torment/

**(c2) RTS on Godot 4.** No flagship *commercial* RTS shipped on Godot 4 that I could verify (absence of evidence after several searches — treat as "unproven niche", not "impossible"). Exists: **godot-open-rts** (open-source RTS showcase/template, Godot 4), an RTS framework plugin, and Klotho's RTS-grade deterministic samples. Godot's Steam footprint roughly doubles yearly (≈2,864 titles 2025–26). **[verified links; conclusion judgment]**
- https://github.com/lampe-games/godot-open-rts , https://github.com/rluders/rts-framework

**(d) Determinism pitfalls — confirmed.**
- **Godot physics is non-deterministic**, officially acknowledged: issue #112976 shows 2D physics diverging *within the same instance on the same computer* (≥3-body contacts); docs issue #5202 exists to document that none of Godot's physics engines are deterministic. **[verified]**
  - https://github.com/godotengine/godot/issues/112976 , https://github.com/godotengine/godot-docs/issues/5202
- **NavigationServer/NavigationAgent2D:** float32 Vector2 API, RVO-based avoidance, async server sync — not designed for cross-machine determinism; the Klotho project exists precisely because deterministic nav must be reimplemented (its pitch: fixed-point navmesh + A* + funnel + ORCA). **[float API verified; "unusable for lockstep" is strongly-supported judgment]**
  - https://docs.godotengine.org/en/stable/tutorials/navigation/navigation_using_navigationservers.html , https://github.com/xpTURN/Klotho
- **Conclusion:** Godot nodes/servers are presentation only. Sim owns positions as fixed-point ints; Godot lerps sprites toward them.

## 2. Determinism ecosystem

**(a) SG Physics 2D (David Snopek).** Fixed-point (64-bit int, 16 fractional bits) deterministic 2D physics; Godot 3 = engine module, **Godot 4 = GDExtension port exists**. README copyright reads 2021–2023; examples are GDScript-only, no C# story; site labels it Alpha/Beta. **[verified]** Judgment: fine as a reference/for GDScript rollback games (it was built for Snopek's rollback netcode work), wrong shape for a C#-core RTS — our sim needs library-level collision, not scene-tree physics.
- https://gitlab.com/snopek-games/sg-physics-2d , https://www.snopekgames.com/tutorial/2021/getting-started-sg-physics-2d-and-deterministic-physics-godot/

**(b) C# fixed-point libraries.**
| Library | Format | State (mid-2026) | Notes |
|---|---|---|---|
| **FixPointCS** (XMunkki) | s16.16 & s32.32 core ops | Stable, copy-source-into-project model | Multi-language (C#/C++/Java), built as a *core* for higher-level libs; battle-tested provenance. **[verified]** |
| **FixedMathSharp** (mrdav30) | Q32.32 (Fixed64) | NuGet through v2.0.0; active | Batteries included: vectors, matrices, quaternions, bounds, trig; same author also has a WIP LockstepRTSEngine. **[verified]** |
| **FixedMath.Net** (asik) | Q31.32 | Old, many forks (OpenSAGE keeps one) | Historic default; less maintained than the two above. **[verified]** |
- https://github.com/XMunkki/FixPointCS , https://github.com/mrdav30/FixedMathSharp , https://www.nuget.org/packages/FixedMathSharp , https://github.com/asik/FixedMath.Net
Judgment: **FixPointCS as the vendored core (auditable, no dependency risk), or FixedMathSharp if you want vectors/trig out of the box.** Soft-float libs not needed at our scale.

**(c) C# integer determinism: yes.** Integer arithmetic (`int`/`long`/`Int128`, shifts, division/modulo semantics) is exactly specified by the C#/CLI spec — bit-identical across x64/ARM64, JIT versions, debug/release. The hazards are exclusively floating-point: JIT may emit different float instruction sequences per runtime version/platform/debugger; x64 vs ARM (FMA contraction) differs; `System.Math` on doubles is not guaranteed bit-identical cross-platform; .NET Core 3.0 even changed float formatting/parsing to IEEE-correct behavior. Rules: no `float`/`double`/`decimal`, no `System.Math`, no float↔string in sim; also fix RNG (own xorshift/PCG) and never iterate unordered `Dictionary`/`HashSet` into sim state. **[verified for float hazards; integer claim is spec-level, high confidence]**
- https://randomascii.wordpress.com/2013/07/16/floating-point-determinism/ , https://www.yosoygames.com.ar/wp/2013/07/on-floating-point-determinism/ , https://gafferongames.com/post/floating_point_determinism/ , https://devblogs.microsoft.com/dotnet/floating-point-parsing-and-formatting-improvements-in-net-core-3-0/

**(d) Lockstep frameworks worth mining.**
- **Klotho** (xpTURN) — Apache-2.0, pure-C# deterministic core (FP64 32.32, ECS, physics, navmesh+ORCA, replays), adapters for Unity 2022.3+ and **Godot 4.4+ (.NET)**; P2P lockstep, rollback, and server-authority models; v0.5.1 released 3 July 2026 but self-declared experimental/unstable APIs. Best single pattern source for this project. **[verified]** https://github.com/xpTURN/Klotho
- **LockstepFramework** (John Pan lineage) — abandoned (Unity 2019-era) but readable deterministic 2D physics/pathfinding/behaviours. https://github.com/nibsbin/LockstepFramework
- **LockstepRTSEngine** (mrdav30) — WIP revival by the FixedMathSharp author. https://github.com/mrdav30/LockstepRTSEngine
- **Corrade/netcode-lockstep** — small, clear input-delay lockstep reference. https://github.com/Corrade/netcode-lockstep
- **Photon Quantum 3** (commercial benchmark of the architecture): Unity-verified deterministic ECS with stateless fixed-point math/physics/nav libraries; free ≤100 CCU, paid tiers above. Reference for API shape only — Unity-locked. **[verified]** https://doc.photonengine.com/quantum/current/quantum-intro , https://www.photonengine.com/quantum/pricing

## 3. Networking

**(a) Transports.** **LiteNetLib: healthy** — NuGet v2.1.3 (18 Apr 2026), v2.0.2 (Feb 2026), automated release pipeline; the de-facto C# reliable-UDP default. **Riptide:** MIT, v2.2.1 (Jul 2025), no deprecation notice but donation-funded single maintainer, slower cadence. **ENet-CSharp:** original nxrighthere repo archived (sporadic releases, 2.5.x 2024); community fork SoftwareGuy/ENet-CSharp carries it — native DLL packaging is a chore. ValveSockets-CSharp bindings: not re-verified this pass. Judgment: **LiteNetLib.** **[verified]**
- https://github.com/RevenantX/LiteNetLib , https://www.nuget.org/packages/LiteNetLib , https://github.com/RiptideNetworking/Riptide , https://github.com/SoftwareGuy/ENet-CSharp
**(b) Steam relay from Godot C#: yes, commonly done.** Because Godot C# consumes plain NuGet/.NET DLLs, both Steamworks.NET (faithful wrapper) and Facepunch.Steamworks (C#-idiomatic; issues active into Feb 2026) work directly. Shipped-pattern prior art: **SteamNetGodot = Facepunch.Steamworks + LiteNetLib** for Godot 4.3 (Overfort Games, for their online game Taverna); GodotSteam (GDExtension) documents SteamNetworkingSockets/SDR relay ("prevents IP addresses from being revealed") for the GDScript side. **[verified]**
- https://github.com/OverfortGames/SteamNetGodot , https://wiki.facepunch.com/steamworks/ , https://godotsteam.com/classes/networking_sockets/ , https://github.com/PolyNebulaSoftware/Godot-Facepunch.Steamworks
**(c) What shipped games do: relay, not mesh.** **Factorio**: deterministic lockstep; every input goes to the server, which validates then broadcasts; desync = resync event, hard to cheat state. **OpenRA**: order-relaying game server (player-hosted or dedicated). Industry writing (Joost van Dongen/Awesomenauts; Glenn Fiedler-school posts) converges on: full P2P mesh multiplies connections and NAT pain; a thin relay with tick authority also detects lag-switching. AoE1's 1500-archers P2P is the historical exception, not modern practice. Judgment: **listen-host relay for LAN/direct, SDR-backed relay on Steam; optional cheap VPS relay for ranked.** **[verified sources; recommendation judgment]**
- https://wiki.factorio.com/Desynchronization , https://factorio.com/blog/post/fff-188 , http://joostdevblog.blogspot.com/2014/09/core-network-structures-for-games.html , https://mas-bandwidth.com/choosing-the-right-network-model-for-your-multiplayer-game/

## 4. Alternatives sanity check

**(a) Unity.** Runtime fee cancelled Sep 2024; Personal free to $200k revenue; Unity 6.4 (Mar 2026) ships ECS/DOTS as core packages; indie sentiment "cautiously watching", modest growth. It would beat Godot here only via **Photon Quantum 3** (turnkey determinism) — at the cost of per-CCU pricing, closed source, and Unity governance risk history. For a from-scratch C# deterministic core, Unity adds nothing Godot lacks, and Godot's open source + lighter 2D workflow wins for solo AI-assisted dev. **[facts verified; verdict judgment]** https://unity.com/blog/unity-is-canceling-the-runtime-fee , https://www.strayspark.studio/blog/unity-engine-2026-state-comeback-runtime-fee-aftermath

**(b) MonoGame/FNA.** Alive but slow: current line 3.8.x, 3.9 overdue ~a year, XNA-content-pipeline replacement (4.0) far out; FNA is strict XNA preservation, desktop-focused. Maximum control and trivially deterministic-friendly (it's just .NET), but you hand-roll editor tooling, UI, particles, audio graph, atlasing — months of non-game work for a solo dev. Fallback option, not the pick. **[verified status; verdict judgment]** https://docs.monogame.net/roadmap/ , https://fna-xna.github.io/docs/appendix/Appendix-D:-MonoGame/

**(c) Bevy (Rust).** 0.19 (19 Jun 2026): scene system rework, GPU-driven rendering gains, Feathers UI as groundwork for a still-unshipped editor. Impressive velocity, but pre-1.0 API churn each cycle, no editor, and Rust forfeits your C# familiarity + the AI-assistant training density around Godot/C#. Not for this project. **[verified status; verdict judgment]** https://bevy.org/news/ , https://bevyengine.github.io/bevy_editor_prototypes/roadmap.html

**(d) Forking OpenRA.** C# (SDL/OpenGL), GPLv3; complete as an engine: deterministic order-synced lockstep MP, replays, in-game map editor, Mod SDK, trait-based unit system. Commercial precedent exists but hasn't shipped: **D.O.R.F.** (3-person team, heavily modified fork, Steam page live, target late 2027/28) — the FAQ explicitly frames commercial use as allowed under GPL-3; OpenHV and the KKnD remake are free standalones; Romanov's Vengeance is a free RA2 mod, not commercial. GPLv3 consequence: your engine fork **and any C# mod assemblies linking it** must ship source; art/YAML/maps stay proprietary. Bending C&C into AoE2 mechanics (multi-resource villager economy with drop-off buildings, 4 ages, wall/gate construction, garrisons, formations) fights the harvester-economy assumptions baked into traits — significant rework on an unfamiliar 15-year codebase. Judgment: **read it, don't fork it** — and don't copy GPL code into a proprietary codebase (ideas/algorithms fine, expression not). **[facts verified; effort estimate judgment]**
- https://github.com/OpenRA/OpenRA , https://steamcommunity.com/app/2388620/discussions/0/3801653351435882082/ , https://www.moddb.com/mods/romanovs-vengeance

**(e) 0 A.D. / Pyrogenesis.** Confirmed: simulation runs on **CFixed_15_16** — 32-bit int, 1 sign + 15 integer + 16 fractional bits (source/maths/Fixed.h, with overflow-check macros and fixed-point sqrt/atan2/sin/cos) — deterministic synchronized sim, famously single-threaded. C++ core + SpiderMonkey JS gameplay; GPL code. Useful reference reading for fixed-point trig, hierarchical pathfinder split (long-range/short-range), and AoE-like economy sim; not a base for a C# project. **[verified]**
- https://github.com/0ad/0ad/blob/master/source/maths/Fixed.h , https://news.ycombinator.com/item?id=17113320 , https://play0ad.com/

**(f) openage.** Still WIP: "gameplay is currently non-functional", internal sim being rebuilt, ~milestone 3 with multiplayer at milestone 17. Its asset converter and nyan data-format docs are useful for studying AoE2's data model; nothing to build on. **[verified]** https://github.com/SFTtech/openage

## 5. Reference implementations to mine

- **Emerson, "Crowd Pathfinding and Steering Using Flow Field Tiles"** (Game AI Pro ch.23; the Supreme Commander 2 system: sectors+portals+flow tiles) — https://www.gameaipro.com/GameAIPro/GameAIPro_Chapter23_Crowd_Pathfinding_and_Steering_Using_Flow_Field_Tiles.pdf
- **SupCom2 flowfield background** (fan-engineering + wiki) — https://supcom2.fandom.com/wiki/Path_finding
- **How to RTS** blog series (flow fields, steering, group movement, minimal code) — https://howtorts.github.io/
- **yoreei/crowd_pathfinder** — modern C++ UE implementation of Emerson's flow tiles — https://github.com/yoreei/crowd_pathfinder
- **Sunshine-Hill, "RVO and ORCA: How They Really Work"** (Game AI Pro 3 ch.19) — why velocity-obstacle avoidance is fiddly; stock RVO2 is float-based, so lockstep needs a fixed-point port (Klotho ships one) or, better for AoE2 feel, simple push/slide collision — https://www.gameaipro.com/GameAIPro3/GameAIPro3_Chapter19_RVO_and_ORCA_How_They_Really_Work.pdf
- **AoE2:DE pathfinding retrospectives** — Update 141935 (10 Apr 2025, villager pathing rework): https://ageofempires.fandom.com/wiki/Update_141935 ; Update 153015 (12 Aug 2025, "first of two major pathfinding patches", unit unstacking, escape behavior): https://www.ageofempires.com/news/age-of-empires-ii-definitive-edition-update-153015/ ; Feb 2024 fixes recap: https://ageofnotes.com/news/pathfinding-issues-has-finally-been-fixed-in-february-24th-patch/ ; Rich Geldreich on DE pathing internals: http://richg42.blogspot.com/2018/02/on-age-des-pathingmovement.html
- **Pottinger, "Coordinated Unit Movement" / "Implementing Coordinated Movement"** (Ensemble/AoE, 1999 — still the villager/formation movement bible) — https://www.gamasutra.com/view/feature/131720/coordinated_unit_movement.php
- **"1500 Archers on a 28.8" (Bettner & Terrano)** — the original AoE lockstep paper (turn-based command scheduling) — https://www.gamedeveloper.com/programming/1500-archers-on-a-28-8-network-programming-in-age-of-empires-and-beyond *(URL from prior knowledge, not re-fetched)*
- **Factorio desync engineering** — https://wiki.factorio.com/Desynchronization , https://factorio.com/blog/post/fff-188
- **Boids (Craig Reynolds)** — canonical flocking reference for formation cohesion/separation — https://www.red3d.com/cwr/boids/ *(stable URL, from prior knowledge)*
- **Snopek: deterministic physics in Godot tutorial** (why + how of fixed point in Godot) — https://www.snopekgames.com/tutorial/2021/getting-started-sg-physics-2d-and-deterministic-physics-godot/

## Risk table

| # | Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|---|
| 1 | Float leakage into sim (Godot Vector2, System.Math, LINQ ordering, RNG) → cross-machine desyncs | High if undisciplined | Fatal | Sim = separate assembly with zero Godot refs; analyzer/CI ban on float types; per-tick state hash exchanged in-band; replay files from day 1 |
| 2 | Own pathfinding/collision (flow fields + A* + push resolution) is the biggest single build item | Certain (by design) | High (schedule) | Mine Emerson/AoE2/Klotho/0 A.D.; grid sim at AoE2-like tile granularity; ship simple first (A* + group leader paths), flow fields for large groups later |
| 3 | 1600 animated units in Godot C#: GC spikes, per-node overhead | Medium | Medium | Zero-alloc tick (structs, pooled arrays); render via MultiMesh2D/RenderingServer; interpolate at render rate; profile early with a 2k-unit stress scene |
| 4 | Ecosystem immaturity: Klotho experimental, SG Physics 2D quiet, FixedMathSharp single-author | Medium | Medium | Vendor sources into repo; depend on patterns not packages; fixed-point core is small enough to own |
| 5 | No C# web export (demo/marketing channel lost) | Certain today | Low-Med | Engine-agnostic sim could later pair with a JS/WASM front end; re-evaluate at Godot 4.8 |
| 6 | Godot C# RTS at this exact shape is unproven (no shipped commercial Godot 4 RTS found) | — | Medium | StS2 proves C# desktop; Halls of Torment proves 2D scale; risk is integration, covered by early vertical slice: 8-bot 1600-unit desync-checked skirmish |
| 7 | Solo-dev scope (RTS = pathfinding + netcode + UI + AI + balance) | High | High | Lockstep keeps net payload tiny; AI-assisted codegen thrives on pure-C# deterministic core (testable, replayable); cut: 1 biome, 2 factions at v1 |

## Sources (primary)

Godot: https://endoflife.date/godot · https://godotengine.org/download/archive/ · https://godotengine.org/article/platform-state-in-csharp-for-godot-4-2/ · https://github.com/godotengine/godot/issues/70796 · https://forum.godotengine.org/t/is-there-an-update-on-exporting-c-projects-to-web/128821 · https://github.com/godotengine/godot/issues/112976 · https://github.com/godotengine/godot-docs/issues/5202 · https://docs.godotengine.org/en/latest/tutorials/performance/using_multimesh.html · https://godotengine.org/showcase/slay-the-spire-2/ · https://godotengine.org/showcase/halls-of-torment/
Determinism: https://gitlab.com/snopek-games/sg-physics-2d · https://github.com/xpTURN/Klotho · https://github.com/XMunkki/FixPointCS · https://github.com/mrdav30/FixedMathSharp · https://github.com/asik/FixedMath.Net · https://randomascii.wordpress.com/2013/07/16/floating-point-determinism/ · https://gafferongames.com/post/floating_point_determinism/ · https://doc.photonengine.com/quantum/current/quantum-intro
Networking: https://github.com/RevenantX/LiteNetLib · https://github.com/RiptideNetworking/Riptide · https://github.com/SoftwareGuy/ENet-CSharp · https://github.com/OverfortGames/SteamNetGodot · https://godotsteam.com/classes/networking_sockets/ · https://wiki.factorio.com/Desynchronization · https://factorio.com/blog/post/fff-188 · http://joostdevblog.blogspot.com/2014/09/core-network-structures-for-games.html
Alternatives: https://unity.com/blog/unity-is-canceling-the-runtime-fee · https://www.strayspark.studio/blog/unity-engine-2026-state-comeback-runtime-fee-aftermath · https://docs.monogame.net/roadmap/ · https://bevy.org/news/ · https://github.com/OpenRA/OpenRA · https://steamcommunity.com/app/2388620/discussions/0/3801653351435882082/ · https://github.com/0ad/0ad/blob/master/source/maths/Fixed.h · https://github.com/SFTtech/openage
Pathfinding refs: listed inline in section 5.
