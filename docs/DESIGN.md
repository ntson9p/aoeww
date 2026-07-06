# ENTRENCHED (working title) — Game Design Document

**An Age of Empires II–style real-time strategy game set in World War I.**

- Status: **Draft v0.9** — gameplay design complete; technology & asset sections reference `docs/research/`.
- Audience: the developer and the AI coding agents building the game. Read together with `docs/plan/README.md`.
- Rule for this document: every deviation from AoE2 must state *why*. If a section doesn't say why it changed something, it keeps AoE2's behavior.

---

## 1. Vision & Design Pillars

**One-line pitch:** Age of Empires II's economy, ages and counter system, transplanted into 1914–1918: you start with cavalry scouts and riflemen in open fields, entrench through 1915–16, and end the game breaking trench lines with tanks, stormtroopers and railway guns.

### Pillars (every design decision must serve at least one)

1. **AoE2's soul, WWI's skin.** The proven core loop is sacred: villagers gather 4 stockpiled resources → resources buy units/buildings/techs → ages gate power → armor-class counter math decides fights. We re-theme, we do not re-invent. Any mechanic AoE2 players already know must work the way they expect.
2. **Position beats mass.** WWI combat is ranged, so AoE2's melee-line-vs-archer dance is replaced by an equally readable dance: *firepower pins, assault flanks, artillery breaks*. A smaller army in good positions (trenches, craters, MG arcs) beats a bigger blob walking at it. This is the game's identity statement.
3. **Easy to play, hard to master.** Every mechanic must be readable from the screen in under a second (a pinned unit visibly hugs the ground; an MG's firing arc is a visible cone). Depth comes from combining simple mechanics, never from hidden numbers. Hard cap: **no more than 3 new mechanics on top of AoE2** (suppression, entrenchment/cover, capture points). Everything else is theme.
4. **Determinism first (engineering pillar).** The entire game simulation is a headless, deterministic, fixed-point C# library with zero engine dependencies. The engine (Godot) is only a *viewer* over it. This one decision buys us: lockstep multiplayer, tiny replays, save games, automated balance testing at 1000× speed, desync debugging, and a server-side referee for anti-cheat — and it lets AI coding agents test every change without opening a game window.
5. **Respect the history.** Soldiers are people; the war is a tragedy, not an adventure. No gore-glorification, no atrocity gameplay. Chemical weapons appear as the historical fact they were, with an accessibility/content toggle. Campaign tone: letters home, not heroic conquest.

### What "masterpiece" means here (scope honesty)

AoE2 was built by ~40 people over years. A solo dev + AI agents gets there only by **sequencing**: a vertical slice that is *fun with placeholder art* comes before everything; multiplayer comes before campaign; 2 factions come before 4. The phasing in §16 is part of the design, not an afterthought.

---

## 2. What We Keep From AoE2 (verbatim, re-themed only)

| AoE2 system | Kept as | Notes |
|---|---|---|
| Villagers build/gather/repair, garrison, weak attack | **Laborers** | Identical role. The economy is still villager-centric — this is AoE2's heartbeat. |
| 4 stockpiled resources | Food, Wood, **Steel**, **Fuel** | See §4 for role mapping. |
| 4 Ages gating units/buildings/techs; age-up needs 2 buildings of current age | 4 **Phases** (§5) | Identical structure and pacing intent. |
| Damage = Σ max(0, attack_i − armor_i) per armor class, min 1 | Identical formula | Integer math, bonus damage via armor classes. Proven for 25 years; do not touch. |
| Counter triangle via hidden bonus damage | Identical system | New class list in §8.2. |
| Population from houses; default cap 200 | **Billets** | 5 pop each, identical. |
| Market buy/sell with drifting global prices; trade carts between allied markets | **Supply Exchange** + supply trucks/trains | Identical math. |
| Monks heal | **Medics** heal | Conversion is cut (see §3 — replaced, not deleted). |
| Walls/gates/towers/castles | Trenches / crossings / MG pillboxes / **Forts** | Trench system slightly richer (§8.4). |
| Trebuchet (pack/unpack, building killer) | **Railway Gun** | Identical pattern; also reused for MG setup. |
| Elevation: +25%/−25% damage | Identical | High ground mattered enormously in WWI (ridges at Ypres, Vimy). |
| Fog of war, explored-vs-visible, LoS per unit | Identical | |
| Formations, stances, patrol, attack-move, control groups, shift-queue | Identical | Full AoE2:DE control scheme is the spec. |
| Garrisoning (buildings fire when garrisoned) | Identical | HQ/Fort/pillbox fire rifle/MG volleys. |
| Accuracy % + projectiles that can miss moving targets; Ballistics tech leads targets | Identical | Tech renamed **Fire Direction** (§8.6). |
| Wonder victory, relic-style victory, conquest | Monument / Supply Control / Conquest | §10. |
| Scenario editor with triggers (conditions + effects) | Identical architecture | §13. |
| Numbered taunts, flares, in-game chat | Identical | "11" must still laugh. Community DNA. |

**Explicitly cut from v1.0** (not from the design — from the schedule): naval warfare and water maps (rivers exist with fords/bridges as chokepoints; boats post-1.0), herdable-stealing subtleties, AI-vs-AI diplomacy states beyond ally/enemy. Combat aircraft are Phase-IV stretch content (§7.4).

---

## 3. What Changes for WWI — and Why

Each change exists because the setting *breaks* an AoE2 assumption; the fix restores the same gameplay function in period-correct form.

| AoE2 assumption broken by WWI | Consequence if unaddressed | Our replacement (same function, new form) |
|---|---|---|
| Melee units form a front line that ranged units shoot over | All-ranged armies collapse into one blob trading DPS; biggest blob always wins (Lanchester square law) | **Suppression + MG firing arcs** (§8.3): sustained fire pins infantry in place, so frontal mass attacks stall. **Grenadiers/Trench Raiders** are the "melee" line: short-range burst units that must close distance, restoring the assault-vs-firepower dance. |
| Walls fully block movement; castles dominate a radius | Trench-era turtling would be either useless or unbeatable | **Trenches are occupiable, not just blocking** (§8.4): a manned trench is a strong defensive line, an empty one is a speed bump. Artillery (not rams) is the wall-breaker, and it leaves **craters that become cover** — attacking reshapes the battlefield in the attacker's favor over time. This is the anti-stalemate valve. (*The Great War: Western Front* (2023) proved the stakes: reviewers and players cited repetitive trench stalemate as its core flaw and the studio closed — research 03. Trenches are our *walls*, not our whole game; the match must still resolve on AoE2's decisive arc.) |
| Monk conversion as the high-skill support micro | Converting enemy soldiers mid-battle is thematically absurd in 1916 | **Medics** keep the heal role. The high-skill support micro moves to **Officers** (aura + active "Whistle Charge") and **artillery ground-targeting with friendly fire** — the skill expression AoE2 gets from monks, we get from danger-close fire missions. |
| Relics: carryable map objectives generating gold | Carrying holy relics doesn't fit; but the *function* (fight over map points for trickle income + alternate victory) is core AoE2 | **Rail Junctions** (§4.4): fixed neutral capture points (AoE4 sacred-site style — proximity capture, no carrier unit needed) that trickle Steel and drive the Supply Control victory. |
| Gold is the single "power" resource | Tanks/planes need a distinctly *industrial* scarcity to gate the late game | **Steel** takes gold's role from Age I; **Fuel** (§4) is the new stone-role analog: strictly for vehicles/aircraft, appears on few map nodes, forcing late-game map control exactly like AoE2 stone/gold fights. |
| Siege = rams/mangonels that melee units can chase off | Artillery at range with no drawback would delete the game | **Artillery has friendly fire ON** (AoE2 mangonel rule, kept and emphasized), long minimum range, and slow setup. Cavalry/armored cars keep their AoE2 role as the siege-hunters. |
| Dark Age = quiet eco start | 1914 was *mobile*, not quiet | Perfect match, better than AoE2's: Age I has actual (light) fighting identity — cavalry scouts skirmishing, exactly like Feudal scout openings. Tutorializes naturally. |

**The three new mechanics** (pillar 3's budget): **Suppression** (§8.3), **Entrenchment & cover** (§8.4), **Capture points** (§4.4). Everything else in this document is AoE2 behavior wearing a 1916 uniform.

---

## 4. Resources & Economy

### 4.1 The four resources

| Resource | AoE2 role inherited | Gathered from | Spent on |
|---|---|---|---|
| **Food** | Food (unit fuel; continuous farm reinvestment) | Farms, berry orchards, cattle (herdable), deer/boar (hunt), bread ovens? no — farms are the endgame food source, identical AoE2 arc | All personnel, age-ups, eco techs |
| **Wood** | Wood + *part of stone's defensive role* | Forests (chop trees; woodlines are destructible terrain walls, identical) | Buildings, **trenches** (historically: revetments, duckboards, wire pickets), farms, weapon teams, wire |
| **Steel** | Gold (the power/military currency) | Ore/scrap mines (gold-mine analog nodes), **Rail Junction trickle** (relic analog), **trade** (truck/train routes), Supply Exchange | MGs, artillery, all vehicles, Forts/bunkers, most techs, unique units |
| **Fuel** | Stone's *strategic scarcity* role, shifted late | **Oil derricks** built on seep nodes (few per map, contested — StarCraft-geyser-like placement discipline) | Tanks, armored cars, aircraft, railway gun shots? (no — too fiddly; just unit costs), some Phase III/IV techs |

Why not copy stone literally: stone's job in AoE2 is (a) price turtling separately from army and (b) force map-control fights. Job (a) goes to Wood-for-trenches + Steel-for-forts — making *serious* fortification compete with your army budget is a deliberate, historically resonant tension. Job (b) goes to Fuel and Rail Junctions. Nothing is lost; the names now make sense in 1916.

### 4.2 Costing discipline: villager-seconds

Every price in the game derives from **villager-seconds (VS)**: one Laborer gathering at standard rate for one second. Draft anchor (final numbers from AoE2 baselines in `docs/research/03`, tuned by the balance harness in plan M10):

- Cost of a unit ≈ (combat value budget) × (VS per point) with **Steel VS weighted ~1.6×** Food/Wood VS (mirrors AoE2 where gold income is slower/riskier than food/wood).
- Sanity rule from AoE2: a *trash* unit (no Steel) costs ~60–80 VS total; a power unit (Knight analog = medium tank) ~180–260 VS; a Fort ~1300 VS (AoE2 castle: 650 stone).
- **Power budget rule for designers/agents:** a unit's stat budget = f(total VS cost, age). The plan (M10) includes a validation script that flags any unit whose DPS×EHP×speed product deviates >20% from its cost curve without an explicit `budget_exception` tag and justification.

### 4.3 Economy pacing targets (feel, not numbers)

- Continuous reinvestment: farms deplete and auto-reseed (DE behavior, default ON); mines and derricks deplete → forced expansion, identical to AoE2's woodline/gold crawl.
- Target match arc on 1v1 medium map: Phase II by ~9–11 min, Phase III ~16–20, Phase IV ~28–34, decided by ~40 (AoE2 Arabia pacing).
- Laborer count arc: ~25 by Phase II, ~60–80 by Phase III, ~100–120 late — identical to AoE2 villager arcs. **The economy game IS AoE2's**; if a change makes the eco less like AoE2, revert it.

### 4.4 Rail Junctions (capture points — new mechanic #3)

- 2–6 neutral Rail Junction structures per map (map-size dependent), placed symmetrically by the generator, typically center/contested.
- Captured by keeping only-your military units within radius 6 for 30s (progress bar; progress freezes while contested and decays when abandoned — AoE4 sacred-site rules; no carrier unit, no micro tax).
- Each held Junction: +0.35 Steel/s (relic ≈ 0.5 gold/s baseline) and counts toward **Supply Control victory** (§10).
- Design intent: gives Phase II–III a fighting *reason* in the map center before armies are big — the "relic fight" of this game, and it feeds the resource that builds the late game.

---

## 5. The Four Phases (Ages)

Requirements copy AoE2: pay Food(+Steel), plus own 2 buildings of your current phase. Advancing at the HQ, with AoE2-style research time (a vulnerability window).

| Phase | Year theme | Feel | Unlock headlines |
|---|---|---|---|
| **I — Mobilization** | 1914 | Open, mobile, scrappy. Cavalry scouts, rifle sections, eco build-up. The war of maneuver. | Laborers, Line Infantry (Reservist tier), Cavalry Scout, basic eco buildings, barbed wire |
| **II — Entrenchment** | 1915 | The map hardens. First trenches, MG posts, mortars, grenades. Raids and wire. | Trenches, MG Team, Grenadier, Mortar, Medic tent (basic), eco upgrades t1, **Gas Shells (late-II tech, weak version)** |
| **III — Total War** | 1916 | The AoE2 Castle Age power spike. Forts, field artillery, first tanks, stormtroop tactics, the gas-vs-mask arms race. | Fort (+unique unit), Field Artillery, Medium Tank, Sniper, Officer, Armored Car, Rail trade, Gas Masks, Observation Balloon |
| **IV — Breakthrough** | 1918 | Combined arms or collapse. Heavy armor, elite upgrades, super-heavy guns, (stretch) aircraft. | Heavy Tank, Railway Gun, elite unit upgrades, Victory Monument, Airfield |

Design note — cavalry's arc is a feature: dominant raider in I–II, upgrade path forks in III into **Armored Car** (keeps the raider role) while horse cavalry gets no further upgrades and fades — the game mechanically *tells the story of 1914–1918*. (AoE2 never obsoletes a line; we do it once, deliberately, with a clear upgrade successor so no player investment is stranded.)

---

## 6. Unit Roster (core, shared across factions)

Columns: AoE2 functional analog (the balance anchor), phase, role. Draft stats live in `data/units.json` (plan M4); anchors below are the *design contract*.

### 6.1 Personnel (susceptible to suppression)

| Unit | AoE2 analog | Phase | Role & counters |
|---|---|---|---|
| **Laborer** | Villager | I | Gather/build/repair; can dig trenches. 25 HP, pistol-tier attack. |
| **Line Infantry** (Reservist → Regular → Veteran → Elite) | Militia line | I | The generalist backbone; medium range rifle. Beats: raiders caught in open, grenadiers at range. Loses to: MG fire, artillery, cavalry charge in open (I–II). |
| **Grenadier / Trench Raider** (upgrade path) | Man-at-arms *assault* niche / Eagle-ish | II | Short range, high burst (grenades/shotguns/clubs). **The "melee" line**: must close. Bonus vs Fortification & weapon teams (clears trenches/MGs at close range). Dies to riflemen in open ground. |
| **Machine Gun Team** | Skirmisher(anti-infantry specialist) × pack/unpack | II | Crew-served, sets up (3s), 120° firing arc, long range, low damage but **the** suppression source. Shreds/pins personnel frontally; helpless vs flanks, artillery, tanks. |
| **Anti-Tank Team** (AT rifle → field AT gun) | Spearman line | II (useful III+) | Cheap trash whose whole job is bonus damage vs Motor/Tank. Weak vs personnel. |
| **Mortar Team** | Scorpion-ish | II | Mid-range indirect fire, small AoE, can hit behind cover; counters trench garrisons and MGs from safety. Fragile, slow. |
| **Sniper** | Hand Cannoneer-ish | III | Expensive precision anti-personnel; bonus vs weapon-team crews & Officers; long LoS. Fragile, slow ROF. |
| **Officer** | Monk (support-micro role) | III | No attack worth using. Aura: −50% suppression gain, +10% ROF, radius 6. Active **Whistle Charge** (45s cd): nearby personnel immune to suppression + +30% speed for 6s — the trench-assault button. High priority target (snipers get bonus vs him). |
| **Medic** | Monk (heal role) | II (tent) / III (full) | Heals personnel only (not vehicles — Engineers repair those). No conversion. |
| **Engineer** | Villager-adjacent / Petard-ish utility | II | Repairs vehicles/buildings faster than Laborer, cuts wire, builds forward positions (pillbox, wire, bridge repair), satchel charge vs Fortification (petard function). |
| **Stormtrooper** *(German unique — listed for triangle completeness)* | Woad Raider-ish | III (Fort) | Fast assault infantry, reduced suppression gain, grenade burst. |

### 6.2 Mounted / Motor / Armor (immune to suppression)

| Unit | AoE2 analog | Phase | Role |
|---|---|---|---|
| **Cavalry Scout** (→ Lancer II) | Scout → Light Cav | I | Fast LoS, raider, siege/MG-hunter via flanks. Bonus vs Artillery & weapon teams. Fades after III (see §5). |
| **Armored Car** | Light Cav/Hussar continuation | III | The raider role motorized: fast, MG armament, bonus vs personnel in open; blocked by trenches/craters (rough terrain), countered by AT teams. Costs Fuel. |
| **Medium Tank** | Knight line | III | The power unit: crushes wire, immune to suppression, bonus vs Fortification & weapon teams. Countered by AT teams, field guns firing direct, artillery hits. Slow (speed ~0.75× infantry — *not* AoE2-knight fast; its power is unstoppability, not mobility). Costs Steel+Fuel. |
| **Heavy Tank** | Paladin-ish upgrade | IV | More of the same, breakthrough spearhead. |
| **Supply Truck** | Trade Cart | III | Trades between allied Depots for Steel. |

### 6.3 Artillery (the siege workshop)

| Unit | AoE2 analog | Phase | Role |
|---|---|---|---|
| **Field Gun** | Mangonel line | III | AoE ground-attack, **friendly fire on**, min range, arcs over trenches. The infantry-blob answer and trench-cracker. Can fire **Gas Shells** / **Smoke** with techs. |
| **Heavy Howitzer** | Bombard/Onager hybrid | IV(late III) | Bigger AoE, building bonus, slower. |
| **Railway Gun** | Trebuchet | IV | Pack/unpack, extreme range, massive vs buildings/Forts, blind to close targets. Built at Artillery Park, escorted or dead. |

### 6.4 Air (stretch content — design locked, schedule flexible)

| Unit | AoE2 analog | Phase | Role |
|---|---|---|---|
| **Observation Balloon** | Outpost-ish | III | Tethered at a built site; huge LoS; shootable; slow to replace. The safe version of "air" that ships in v1.0. |
| **Recon Flight** | — (ability, not unit) | IV | Airfield ability on cooldown: reveals a corridor for 15s. Ships in v1.0. |
| **Fighter / Bomber** | — | IV | True units, fly over terrain; only if schedule allows (post-1.0 likely). Nothing else in the design depends on them. |

### 6.5 Readability rules (silhouette contract)

- Weapon teams are always 2–3 figures + a distinct large weapon silhouette; single-figure = individual soldier; anything with wheels/tracks reads as vehicle at min zoom.
- Faction = palette + helmet silhouette (Pickelhaube/Stahlhelm, Adrian, Brodie, Papakha); role = posture + equipment. A colorblind-safe faction palette is mandatory (plan M5).

---

## 7. Buildings

| Building | AoE2 analog | Phase | Notes |
|---|---|---|---|
| **HQ (Headquarters)** | Town Center | I | Laborers, age-up, garrison 15, rifle volleys when garrisoned. Additional HQs in III (like TCs in Castle). |
| **Billets** | House | I | +5 pop. |
| **Granary / Orchard camp** | Mill | I | Drop-off Food; farm techs. Farms placed around it. |
| **Sawmill** | Lumber Camp | I | Drop-off Wood. |
| **Mine Office** | Mining Camp | I | Drop-off Steel (ore/scrap nodes). |
| **Oil Derrick** | — (node extractor) | III | Built ON seep node; Laborers work it like an AoE2 gold mine with a building gate. |
| **Barracks** | Barracks | I | Line Infantry, Grenadiers, Officer; infantry techs. |
| **Weapons Depot** | Archery Range | II | MG, AT, Mortar, Sniper teams. |
| **Motor Pool** | Stable | I(cav)/III(motor) | Cavalry, Armored Car, Supply Truck. |
| **Artillery Park** | Siege Workshop | III | Field Gun, Howitzer, Railway Gun. |
| **Tank Works** | — (splits Stable's knight role) | III | Medium/Heavy tanks. Exists so tank tech/eco pressure is visible & raidable. |
| **Fort** | Castle | III | Garrison 20, MG+rifle volleys, trains faction unique unit, key techs. Costs mostly Steel. |
| **Aid Station** | Monastery | II | Medics, healing garrison, medical techs. |
| **Supply Exchange** | Market | II | Buy/sell (AoE2 price-drift math), trade route endpoint. |
| **R&D Bureau** | University | III | The techy techs (Fire Direction, optics, metallurgy). |
| **Armory** | Blacksmith | II | Attack/armor lines for personnel & vehicles. |
| **Airfield** | — | IV | Balloon (III at Fort? No — balloon site is its own cheap structure in III), Recon Flight, stretch aircraft. |
| **Trench** (+ **Crossing**) | Stone Wall + Gate | II | See §8.4. |
| **Barbed Wire** | Palisade (function shifted) | I | Doesn't block: **slows personnel 60% & disables their attack while crossing**; vehicles/tanks crush it free. Cheap, spammable, counterable (Engineers cut, artillery clears). |
| **MG Pillbox** | Guard Tower | II(III upgrade to concrete) | Tower role with a 240° arc — pure 360° towers would over-reward turtling. |
| **Victory Monument** | Wonder | IV | §10. |

Construction: Laborers build everything; Engineers build only forward/military structures faster. Multiple builders speed construction with AoE2's diminishing formula.

---

## 8. Combat System

### 8.1 The counter web (the AoE2 triangle, WWI edition)

```
            Line Infantry
           ↗ (open ground)  ↘ (suppresses/shreds)
   Grenadiers ←———————————— MG Teams
      │  (close-range burst clears)     ↑ flanks/charges
      │                                  │
      ▼ bonus vs Fortification     Cavalry/Armored Car
   Trenches/MGs                    (also hunts Artillery)
                                         │
   AT Teams —— bonus vs ——→ Tanks ——crush——→ MGs, wire, weapon teams
        ▲                        │
        └── die to personnel     └── artillery & AT fire stop breakthroughs
   Artillery: beats everything static (trenches, MGs, blobs, buildings)
              loses to anything mobile that reaches it (cavalry, cars, raiders)
```

Soft-counter discipline (AoE2's actual tuning): a counter wins its matchup ~2–3× cost-efficiently; nothing is invulnerable; every unit can damage every unit (min 1 damage rule).

### 8.2 Damage model — AoE2's, unchanged

- Integer HP, attack, armor. `damage = max(1, Σ_classes max(0, attack[c] − armor[c]))`.
- Armor classes (≤12): `Personnel, Shock, Cavalry, Motor, Tank, WeaponTeam, Artillery, Building, Fortification, Aircraft, Unique, Base(melee)/Base(pierce)` — mapped in `data/armor_classes.json`.
- Two base channels like AoE2 (melee/pierce → here **blast/ballistic**): ballistic = bullets (reduced by cover/armor plate), blast = shells/grenades (reduced by dispersion/bunkers). Same math as melee/pierce armor.
- Accuracy %, projectile travel, scatter on miss, elevation ±25%, **Fire Direction** tech = AoE2 Ballistics (lead moving targets). Artillery scatter hits whatever it lands on — friendly fire is a rule, not a bug.

### 8.3 Suppression (new mechanic #1) — full spec

Integer meter `suppression: 0–100` on personnel-class units only. Vehicles, artillery *pieces*, buildings immune (artillery **crews** are personnel — counterplay: suppress the crew, gun goes quiet).

**Gain** (per event, values are draft, tuned in M10):
- MG burst landing within radius 1.0 of unit: +12 per burst (only within the MG's 120° arc — flanks are safe).
- Shell/mortar detonation within blast radius ×1.5: +25.
- Sniper kill within radius 3 of allies: +10 (one-time morale ping).
- Multipliers: in trench/dug-in ×0.5; Officer aura ×0.5 (nearest officer only — auras never stack); Veteran-tier and above ×0.75; Stormtrooper ×0.5. Different sources multiply (a dug-in veteran near an officer gains very little suppression — as intended).

**Decay:** −8/s when not gaining; −16/s in trench or in Officer aura.

**States & effects (two thresholds, that's all):**
- `Suppressed` (≥50): −50% move speed, −33% rate of fire, +2 ballistic armor (prone), visible: units crouch, icon.
- `Pinned` (≥90): may only move *away from* the nearest suppression source (crawl, −75% speed), −75% ROF, +3 ballistic armor. Visible: hugging ground, screen-edge alert if off-screen.

**Design function:** frontal infantry mass into an MG arc stalls (pillar 2), but pinned units are *hard to finish* (prone armor) — suppression **stops attacks without deleting armies**, forcing the attacker to answer with flanks (arc), mortars/artillery (immune, AoE), tanks (immune, crush), Officer charge (immunity window), or smoke (blocks LoS). Six counterplays, all readable.

### 8.4 Entrenchment & cover (new mechanic #2)

Three tiers, all visually unmistakable:

1. **Craters** (free, emergent): any artillery detonation flags its tiles `cover=light` and leaves a decal. Personnel standing in light cover: +1 ballistic armor, suppression gain ×0.75. Vehicles: rough terrain (−25% speed). *Battles fertilize the battlefield for the next assault — the anti-stalemate valve.*
2. **Dig In** (ability, any personnel, tech-gated Phase II "Entrenching Tools"): channel 10s → foxhole state: +2 ballistic armor, suppression ×0.5, cannot move until 2s un-dig. Leaves a crater-tier foxhole tile behind.
3. **Trenches** (buildings, wall-analog): built in segments/drag-lines like AoE2 walls. They block wheeled vehicles; tanks cross at −50% speed (that's their job); infantry cross anywhere at −50%; **Crossing** segments remove the penalty and admit wheeled traffic (the "gate"). Personnel garrison *into* segments (4 per segment) — garrisoned units can't be targeted individually; the segment soaks fire like an AoE2 garrisoned building and fires the garrison's combined volley from a 180° front arc, while suppression builds at half rate inside. Blast damage spills 25% to the garrison and grenade/Fortification-bonus damage spills 50% — mortars and grenadiers, not rifles, clear trenches. **Facing:** each segment has a front (set at build, flippable via a short channel); attackers in the rear arc deal ×1.5 damage to the segment — flank trenches, don't face-tank them (Company-of-Heroes directional cover simplified to one bit). A destroyed segment *ejects* its garrison (open earthworks — unlike enclosed buildings, whose garrisons die with them, the AoE2 rule).
- Empty trenches are speed bumps (capturing an empty enemy segment = stand in it 5s uncontested → it's yours). **A trench line is exactly as strong as the men in it** — this sentence is the balance philosophy for all fortification tuning.

### 8.5 Gas (tech-gated ammo, arms-race arc)

- **Gas Shells** (late Phase II tech): Field Guns/Mortars toggle ammo; shell leaves a cloud (radius 2.5, 25s): personnel inside take 2 dmg/s (ignores armor), suppression +8/s, no building damage, blocks nothing visually except it's obviously a cloud.
- **Gas Masks** (Phase III, cheap, one tech): your personnel take 0.5 dmg/s and half suppression in clouds. The historical arc — terror weapon for one age window, then managed nuisance — is built into the tech tree.
- Clouds drift 1 tile with map wind? **No** — cut for readability/determinism-simplicity; static clouds. (Documented as considered-and-rejected: wind adds hidden state players can't read.)
- **Content toggle** (§15): "Period weapons: historical/abstract". Abstract mode renames to Incendiary Shells with fire visuals, identical stats. Default: historical, with a first-run prompt.

### 8.6 Ranged feel & micro

- Bullets are fast projectiles (dodgeable only by luck), shells are slow arcing projectiles (dodgeable by movement — the mangonel dance is preserved exactly: watch the muzzle flash, split your infantry).
- **Fire Direction** (R&D, Phase III) = Ballistics: shooters lead targets. Until then, strafing cavalry genuinely evades rifle fire — Phase I–II cavalry play mirrors early-feudal scout play.
- Stances/formations: AoE2's four stances; formations Line/Box/Staggered/Column with **Staggered as the anti-artillery spacing tool** (increases intra-formation spacing — direct counterplay to blast AoE).

---

## 9. Factions (1.0: four; vertical slice: first two)

AoE2's asymmetry model, exactly: ~85% shared roster; each faction = 1 unique unit (Fort), 1 unique tech per phase III/IV, 3–4 civ bonuses, 1 team bonus, plus tech-tree *gaps* (what a faction LACKS defines it as much as bonuses — e.g., Russia lacks late tank upgrades).

| Faction | Identity (one line) | Unique unit (Fort) | Sample bonuses (draft) | Team bonus | Deliberate gaps |
|---|---|---|---|---|---|
| **German Empire** | Quality infantry & doctrine; the aggressor's toolkit | **Stormtrooper** (fast assault, suppression-resistant) | Infantry Armory techs −33%; Gas Shells available one phase early; MGs +1 range | Barracks units created 10% faster | Weak late tanks (no Heavy Tank upgrade — historical A7V scarcity); expensive Fuel eco |
| **French Republic** | Artillery & fortification; elastic defense | **75mm Field Gun** (fires 2.5× faster, smaller AoE) | Artillery −15% cost; Trenches build instantly-ish (×3 speed); Forts +garrison | Allied artillery +2 LoS | Mediocre cavalry/raiding; late Sniper |
| **British Empire** | Economy, logistics, tanks | **Mark V Landship** (heavy tank with garrison-fire ports) | Trade routes +25%; Tank Works units −15% Fuel; farms +25% food | Allies see Rail Junction capture progress map-wide | Weak Phase I–II aggression (no early Grenadier); expensive Officers |
| **Russian Empire** | Mass over refinement; the horde | **Cossack** (cheap fast cavalry that stays relevant via unique techs) | Personnel −25% cost, −20% HP (quantity ethos); Billets +3 pop; Phase I–II units created faster | Allied cavalry −10% cost | Tech tree truncates hard in IV (no Railway Gun, no elite upgrades — 1917 exit, mechanically told) |

Faction-design guardrail (from AoE2's balance history): bonuses touch *rates and costs*, never new mechanics; unique units obey the shared counter web (a Stormtrooper is still Personnel; a Mark V is still countered by AT). Post-1.0 roster: Austria-Hungary, Ottoman Empire, Italy, USA, Belgium, Serbia.

---

## 10. Game Modes & Victory

- **Skirmish / MP maps:** Random Map (the Arabia analog: "Picardy" — open farmland, woods, 3 Junctions), plus closed (Argonne = Black Forest analog), hybrid river (Marne = fords), resource-rich open (Galicia = steppe). Map scripts data-driven from day one (§13); mirrored/balanced generation is a hard requirement (plan M2).
- **Victory conditions:**
  - **Conquest** (default, AoE2 rules: lose all production buildings+HQs+military = defeat).
  - **Armistice Monument** (Wonder rules: build IV monument, survive 300s countdown, global alert).
  - **Supply Control** (relic-victory analog: hold >½ of Rail Junctions for a 450s countdown).
  - Team games: shared victory; tributes; AoE2 diplomacy-lite (ally/neutral/enemy fixed teams v1).
- **Match settings:** map size/type, resources level, pop cap (25–250), starting phase, reveal map, game speed (0.5×–2× SP; locked 1× MP), AI difficulty per slot.

---

## 11. PvE — Skirmish AI (design contract; implementation in plan M7)

- **Difficulties:** Sergeant (tutorial-tier), Lieutenant (fair, no cheats), Captain (fair, no cheats, sharper micro/macro), General (fair), **Marshal** (resource multiplier ×1.5 — labeled honestly in UI as "receives supplies bonus", the AoE2 "Hard+" tradition done transparently). **No fog cheating at any level** — the AI scouts or doesn't know; its scouting memory decays like a human's.
- **Architecture (summary; full spec in plan):** deterministic, runs *inside* the sim (same fixed-point math, SimRng only — it must not desync MP co-op vs AI):
  - *Strategy layer:* opening book (data-defined build orders per faction/map-type) → mid-game utility scoring over {expand, tech, pressure, defend, all-in} re-evaluated every 5s of sim time from *scouted* info only.
  - *Economy layer:* target-ratio Laborer allocator (like AoE2's civ-specific gather ratios per age), auto re-tasking on depletion, expansion site scoring.
  - *Military layer:* composition solver — counter-table lookup against scouted enemy comp; attack timing by relative-power estimate with hysteresis (no yo-yo attacks); retreat threshold; rally/staging points from map analysis (chokes, Junctions).
  - *Squad micro:* focus-fire by scoring, MG arc placement facing threat vector, artillery target selection (prefers static targets & counter-battery), Officer charge on pinned friendly clusters, medic positioning. Budgeted: micro decisions on 500ms cadence, staggered across squads.
- **Personality hooks:** per-faction weights (Germany raids early; France turtles+artillery; Britain booms; Russia floods) — data, not code.
- Must-pass bar (plan M7): Lieutenant beats the M7 test harness's scripted rusher; Captain beats a competent human newbie; General survives 25+ min vs an intermediate human on even eco.

---

## 12. Campaigns (1.0 scope)

**Format:** AoE2:DE-style — narrated slides (letters home read aloud, period photos/paintings treatment), 6 missions each, historical briefing screen ("what really happened") after each mission. Difficulty selectable; achievements for optional objectives.

1. **Tutorial mini-campaign — "The Old Contemptibles" (BEF, 1914, 4 missions):** Mons (fighting retreat: move/stances/terrain) → Le Cateau (defense: trenches lite, MGs) → the Marne (counterattack: combined arms basics) → First Ypres (hold the line: full Phase II kit). The 1914 maneuver period IS the low-mechanic period — the tutorial is historically shaped.
2. **"They Shall Not Pass" (France, Verdun 1916, 6 missions):** defense-flavored set piece arc (Bois des Caures delaying action; Fort Douaumont; the Voie Sacrée escort/economy mission; Fleury attrition; Mort-Homme; retaking Douaumont). Teaches fortification mastery + artillery duels. Tone anchor: Driant's last stand, letters of the poilus.
3. **"Kaiserschlacht" (Germany, 1918, 6 missions):** the offensive toolkit (stormtroop infiltration mission with no artillery; Operation Michael breakthrough; outrunning supply — a mission where YOUR trickle income shrinks as you advance, mechanically honest about why the offensive died; Second Marne reversal; final mission: fighting withdrawal to the Hindenburg Line, "victory" = an orderly end, epilogue: armistice). No swastikas anywhere obviously (wrong war); Imperial German iconography only, handled matter-of-factly.
- Post-1.0 campaign backlog: Brusilov (Russia), Gallipoli (Ottoman defense), Vimy (Canada), Lawrence of Arabia (asymmetric raiding — the fan favorite in waiting), Isonzo (Italy).
- **Mission design rules** (from AoE2's best): never two identical objective types back-to-back; alternate fixed-force and build-up missions; every mission's gimmick uses a *shipped* mechanic (no campaign-only systems in 1.0); scripted via the same trigger system users get in the editor (§13) — campaigns dogfood the editor.

---

## 13. Map Editor, Modding & Custom Games

- **Editor ships with 1.0** (it's also *our* campaign tool, so it's built by M8 anyway): terrain brush, elevation, resource/doodad placement, player slots/starting objects, and the **Trigger system: lists of {conditions[] → effects[]}** exactly like AoE2's (≈25 condition types, ≈35 effect types — enumerated in plan M8). No scripting needed for AoE2-parity scenarios; triggers are data (JSON), inherently sandbox-safe.
- **Random map scripts:** data-driven generator definitions (JSON: zones, resource quotas per player, symmetry mode, biome) — user-creatable like AoE2 RMS.
- **Data modding:** units/techs/factions are JSON under `data/`; a mod = overlay folder with the same shapes (validated on load against the power-budget linter). Balance mods, total conversions, UI packs all fall out of this for free.
- **Optional Lua (post-1.0):** sandboxed MoonSharp with instruction budget + whitelist API (`SpawnUnit`, `Objective*`, `Dialog*`, no IO/OS/network). Triggers cover 95% of scenarios; Lua is for the mad scientists. (The prior suggestion of a Wasm runtime is over-engineering for a Godot/C# game; noted and rejected.)
- **Sharing v1:** folder-based + zip import/export. Workshop/mod.io integration post-1.0.

## 14. UX, Controls, Audio (the mastery pillar)

- **Controls:** AoE2:DE scheme verbatim is the spec — grid hotkeys default + full remapping, control groups 0–9 (append/steal variants), shift-queue everything, gather-point on resources/units, global queue panel, idle Laborer & idle military cycling, quick-trench drag, select-all-of-type, follow/focus keys, pings/flares, numbered taunts.
- **Readability:** health bars on selection/hotkey-hold; suppression shown as a yellow→red chevron under health; state icons (dug-in, pinned, gassed, masked) max 2 visible at once by priority.
- **Alerts (audio priority queue, plan M5):** hard-capped channels; category ducking (Alert > Voice > Combat > Ambient > Eco); "HQ under attack" horn is sacred and never culled; distinct per-resource gather loops (the eyes-free eco monitoring AoE2 veterans rely on); alert pitch escalates with threat value.
- **Unit voices:** authentic languages per faction (German/French/English/Russian) — AoE2's beloved authenticity; 6–10 barks per class (select ×3, move ×3, attack ×2, under-fire, pinned).
- **Music:** period-instrumented orchestral score, per-phase intensity layers, combat stingers; silence used deliberately after big engagements (tone pillar).

## 15. Tone, Content & Ratings

- Depiction rules: death animations are quick and unglorified (no dismemberment, no executions); civilian structures exist as scenery, never as targets with reward; gas per §8.5 with abstract toggle; campaign text acknowledges casualties on all sides; no atrocity reenactment missions.
- Target ratings: ESRB T / PEGI 16 — verified viable for gas + trench warfare at RTS camera distance (*The Great War: Western Front* precedent; BF1/Verdun are rated M as first-person experiences, not for the subject matter — research 03). WWI Imperial German symbols are not restricted the way WWII symbols are (research 03 confirms USK stance).
- **Legal (hard rule): no Red Cross emblem anywhere** — the red cross on white is protected under the Geneva Conventions and games have been forced to patch it out. Medics/Aid Stations use period-plausible alternates (white armband, green cross, stretcher iconography). This rule is repeated in the asset pipeline plan so generated art never introduces it.
- Multiplayer text chat: standard filtering + mute; names filtered.

## 16. Development Phasing (design-level; the engineering plan is docs/plan/)

1. **Vertical Slice** — 1 map (Picardy), Germany vs France, Phases I–III only, ~12 units, ~12 buildings, skirmish vs scripted-dummy AI, placeholder art. Gate: *is the suppression/trench/artillery dance fun with squares?* Nothing proceeds until yes.
2. **Alpha "Skirmish complete"** — all 4 phases, 2 factions polished, real AI (M7), real art pipeline flowing, map generator, replays.
3. **Beta "Multiplayer"** — lockstep MP 1v1–4v4, relay + lobby, desync tooling, observer, 4 factions, balance harness running nightly.
4. **1.0** — editor polished + campaigns (tutorial + 2), audio/music complete, Steam release.
5. **Post-1.0 backlog (explicitly deferred):** naval+water maps, combat aircraft, more factions/campaigns, ranked ladder + referee anti-cheat server, workshop integration, Lua modding.

## 17. Technology & Asset Pipeline (summaries — authoritative detail in research docs & plan)

- **Engine/stack:** Godot 4.x (rendering/UI/audio only) + **SimCore**: a pure C# .NET deterministic fixed-point simulation library with zero Godot references, plus a headless CLI runner for tests/balance/AI training. Rationale, verified ecosystem status, and alternatives considered (Unity, MonoGame, OpenRA fork, 0 A.D.): `docs/research/01`. Decision log: plan `00-ground-rules.md`.
- **Art:** pre-rendered 3D→2D sprite pipeline (AoE2's own technique, modernized with AI 3D generation + Blender batch rendering) for units/vehicles; direct AI image generation for terrain/UI where consistency pressure is lower. Verified tool choices, costs, and the exact render rig spec: `docs/research/02` + plan `12-asset-pipeline.md`.
- **Audio:** ElevenLabs-class TTS for multilingual barks; hybrid library+AI SFX; music per research doc 02's licensing verdicts (Suno/Udio legal status verified there before any commercial use).

## 18. Open Questions (tracked, non-blocking)

1. Trench garrison UX: click-to-garrison per segment vs drag-select a trench *line* as one garrison target (leaning: line-as-one-target; test in slice).
2. Does Fuel need a 4th-resource UI slot from Phase I, or appear when first relevant (leaning: always visible, AoE2 shows stone from minute 0).
3. Officer aura stacking rules in mass fights (leaning: nearest-officer-only, no stacking).
4. Whether Russia's truncated Phase IV is fun or feels bad in long team games (test at Beta; fallback: "1917 Provisional" side-tech that partially reopens the tree).
5. Observation Balloon: building-tethered vs redeployable (leaning: building + pack/unpack).
6. Post-1.0 candidate (from AoE4's one steal-worthy idea, research 03): landmark-style age-up *choices* — advancing a Phase by choosing one of two Doctrine buildings (e.g., III: "Attrition Doctrine" vs "Breakthrough Doctrine"), each granting a distinct bonus. Adds replay depth but is a 4th new mechanic; explicitly out of the pillar-3 budget for 1.0.

---

## Appendix A — Verified AoE2 baseline anchors (source: docs/research/03, current-patch DE data)

Use these as the calibration table whenever a WWI analog needs a starting number. (Full tables with citations in the research doc.)

| Anchor | AoE2 verified value | Our starting analog |
|---|---|---|
| Villager | 50 Food, 25s train | Laborer: identical |
| Starting stock | 200F / 200W / 100G / 200S | 200F / 200W / 100 Steel / 0 Fuel (Fuel is late-game; see §4.1) |
| Age-ups | Feudal 500F·130s / Castle 800F+200G·160s / Imperial 1000F+800G·190s | Phases II/III/IV: same shape, Steel replacing Gold |
| Gather rates | ≈0.31–0.43 res/s by type (wood 0.39, gold 0.38, stone 0.36) | Same band; Steel ~0.36, Fuel ~0.30 (scarcer) |
| House | 25W → +5 pop | Billets: identical |
| Farm | 60W | identical |
| TC | 275W+100S, garrison 15, fires when garrisoned | HQ: 275W+100 Steel, garrison 15 |
| Militia | 40HP / 4atk / 50F+20G / 21s | Line Infantry (Reservist): 40HP-class, Food+light Steel |
| Archer | 30HP / 4atk / range 4 / 80% acc / 25W+45G | ranged-DPS anchor for cost curves |
| Spear line anti-cav bonus | **+15 / +22 / +32** by tier | AT Team anti-Tank bonus: same escalation shape |
| Knight | 100HP / 10atk / 2-2 armor / 60F+75G | Medium Tank cost-power anchor (≈2× knight VS, slower speed) |
| Mangonel | 40 blast / range 7 / min range 3 / dodgeable | Field Gun: same envelope, friendly fire on |
| Castle | 4800HP / 650 stone / 5→20 arrows w/ garrison | Fort: 4800HP-class, Steel-priced, MG volleys |
| Market | 30% fee → 15% w/ Guilds; ±2g price drift per 100-lot | Supply Exchange: identical math |
| Relic | 0.5 gold/s | Rail Junction: 0.35 Steel/s (shared across fewer, contested nodes) |
| Monk | range 9, conversion 1.2s rolls (min 4, cap 10) | Officer/Medic support ranges calibrated to 6–9 |
| Elevation | ±25% damage | identical |
| Pop / maps | 200 pop; maps 120×120 → 480×480 | 200 pop; maps 144–288 (220 standard 4v4) |

Market-gap note (research 03): no shipped game occupies "AoE2 formula, WWI theme" — mods across three engines prove theme appetite; none rebuilt the formula. The niche this design targets is empty.

---
*Changelog: v1.0 — research integrated (verified AoE2 anchors, TGW:WF stalemate lesson, CoH suppression parity, Red Cross emblem rule, ratings verification); supersedes the exploratory AI conversation (see docs/research/ for corrections to that conversation's claims). v0.9 — first complete draft.*
