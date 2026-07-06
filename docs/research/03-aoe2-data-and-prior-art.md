# 03 — AoE2 Reference Data & WWI Prior Art

Research compiled 2026-07 for the "AoE2 formula, WWI theme" RTS.
Primary stat source: **aoe2techtree.net dataset** (SiegeEngineers/aoe2techtree `data/data.json`, retrieved 2026-07 — reflects the current AoE2:DE balance patch; browse at https://aoe2techtree.net). Cited below as **[TT]**.
ageofempires.fandom.com blocked our fetcher (Cloudflare), so fandom-sourced items were verified via search excerpts; anything not directly confirmed is tagged **UNVERIFIED**.

---

## PART A — AoE2:DE REFERENCE NUMBERS

### A1. Economy

**Villager** [TT]: 25 HP, 3 attack (+3 vs buildings, +6 vs stone defense), 0/0 armor, speed 0.8, LOS 4, cost **50 food**, trained at TC in **25 s**.

Gather rates (resources/sec, effective in-game rates as measured by the community — the canonical table on the fandom [Villager page](https://ageofempires.fandom.com/wiki/Villager_(Age_of_Empires_II)); fandom fetch blocked, values **UNVERIFIED against live page** but universally quoted):

| Task | rate (res/s) | Notes |
|---|---|---|
| Sheep/herdables | ~0.33 | 100 food per sheep |
| Forage bush (berries) | ~0.31 | 125 food per bush |
| Deer (hunt) | ~0.41 | 140 food |
| Boar (hunt) | ~0.41 | 340 food; lure to TC |
| Farm | ~0.53 theoretical, ~0.32–0.35 practical | farm has an inherent work-rate cap (~0.4 f/s per [fandom Farm page](https://ageofempires.fandom.com/wiki/Farm_(Age_of_Empires_II)) excerpt); walking/drop-off lowers it |
| Shore fish | ~0.43 | |
| Wood (lumberjack) | ~0.39 | after chop-down |
| Gold mining | ~0.38 | |
| Stone mining | ~0.36 | |

Raw `.dat` *work rates* differ (wood 0.55, forage 0.45, farm 0.45, hunt 0.4725, gold/stone 0.5175 — [official forum thread](https://forums.ageofempires.com/t/villager-resource-gather-rates/33158)); animation + drop-off walking turn those into the effective rates above. **For our clone, tune to the effective column.**

**Starting resources (standard/"low" default):** 200 food, 200 wood, 100 gold, 200 stone; 3 villagers + 1 scout ([fandom Early Economy](https://ageofempires.fandom.com/wiki/Early_Economy_(Age_of_Empires_II)) via search; standard knowledge).

**Age advancement** [TT, tech ids 101/102/103]:

| Age up | Cost | Research time | Prerequisite |
|---|---|---|---|
| → Feudal | 500 F | 130 s | 2 Dark Age buildings |
| → Castle | 800 F + 200 G | 160 s | 2 Feudal buildings |
| → Imperial | 1000 F + 800 G | 190 s | 2 Castle-age buildings (Castle counts as both — standard rule, UNVERIFIED detail) |

**Key buildings & eco techs** [TT]:

| Item | Cost | Build/research time | Notes |
|---|---|---|---|
| House | 25 W | 25 s | 550 HP; **+5 population** |
| Town Center (additional) | 275 W + 100 S | 100 s | 2400 HP; +5 pop; garrison 15 |
| Farm | 60 W | 15 s | base **175 food** (classic value; UNVERIFIED vs current patch) |
| Mill | 100 W | 35 s | 600 HP |
| Lumber/Mining Camp | 100 W | 35 s | 600 HP |
| Market | 175 W | 60 s | 1800 HP |
| Horse Collar | 75 F + 75 W | 20 s | farm +75 food |
| Heavy Plow | 125 F + 125 W | 40 s | farm +125 food |
| Crop Rotation | 250 F + 250 W | 70 s | farm +175 food |
| Loom | 50 G | 25 s | vill +15 HP, +1/+2 armor |
| Wheelbarrow | 175 F + 50 W | 75 s | +10% speed, +25% carry |
| Hand Cart | 300 F + 200 W | 55 s | +10% speed, +50% carry |

### A2. Core unit & building stats (current DE patch) [TT]

Format: HP / attack (reload s) / melee-pierce armor / range (min) / accuracy / speed / LOS / cost / train s.

| Unit | HP | Atk (rld) | Arm | Range | Acc | Spd | LOS | Cost | Train | Key bonuses |
|---|---|---|---|---|---|---|---|---|---|---|
| Militia | 40 | 4 (2.0) | 0/1 | melee | — | 0.9 | 4 | 50F 20G | 21 s | — |
| Man-at-Arms | 45 | 6 (2.0) | 0/1 | melee | — | 0.96 | 4 | 50F 20G | 21 s | +2 vs Eagles, +2 vs bldgs |
| Long Swordsman | 60 | 9 (2.0) | 1/1 | melee | — | 0.96 | 4 | 50F 20G | 21 s | +6 Eagles, +3 bldgs |
| Two-Handed Sw. | 65 | 12 (2.0) | 1/1 | melee | — | 0.96 | 5 | 50F 20G | 21 s | +8 Eagles, +4 bldgs |
| Champion | 70 | 14 (2.0) | 1/1 | melee | — | 0.96 | 5 | 50F 20G | 21 s | +8 Eagles, +4 bldgs |
| Spearman | 45 | 3 (3.0) | 0/0 | melee | — | 1.0 | 4 | 35F 25W | 22 s | **+15 vs cavalry**, +15 war eleph., +12 camels, +9 ships |
| Pikeman | 55 | 4 (3.0) | 0/0 | melee | — | 1.0 | 4 | 35F 25W | 22 s | **+22 vs cavalry**, +25 eleph., +18 camels |
| Halberdier | 60 | 6 (3.0) | 0/0 | melee | — | 1.0 | 4 | 35F 25W | 22 s | **+32 vs cavalry**, +28 eleph., +26 camels |
| Archer | 30 | 4 (2.0) | 0/0 | 4 | 80% | 0.96 | 6 | 25W 45G | 35 s | +3 vs Spearmen |
| Crossbowman | 35 | 5 (2.0) | 0/0 | 5 | 85% | 0.96 | 7 | 25W 45G | 27 s | +3 vs Spearmen |
| Arbalester | 40 | 6 (2.0) | 0/0 | 5 | 90% | 0.96 | 7 | 25W 45G | 27 s | +3 vs Spearmen |
| Skirmisher | 30 | 2 (3.0) | 0/3 | 4 (min 1) | 90% | 0.96 | 6 | 25F 35W | 26 s | **+3 vs Archers**, +3 Spearmen |
| Elite Skirmisher | 35 | 3 (3.0) | 0/4 | 5 (min 1) | 90% | 0.96 | 7 | 25F 35W | 22 s | **+4 vs Archers**, +4 Spearmen, +2 Cav Archers |
| Scout Cavalry | 45 | 3 (2.0) | 0/2 | melee | — | 1.2 | 4* | 80F | 30 s | +6 vs Monks; *+2 LOS & +0.35 spd per-age scout bonus (UNVERIFIED exact) |
| Light Cavalry | 60 | 7 (2.0) | 0/2 | melee | — | 1.5 | 4* | 80F | 30 s | +10 vs Monks |
| Hussar | 75 | 7 (1.9) | 0/2 | melee | — | 1.5 | 4* | 80F | 30 s | +12 vs Monks |
| Knight | 100 | 10 (1.8) | 2/2 | melee | — | 1.35 | 4 | 60F 75G | 30 s | — |
| Cavalier | 120 | 12 (1.8) | 2/2 | melee | — | 1.35 | 4 | 60F 75G | 30 s | — |
| Mangonel | 50 | 40 (6.0) | 0/6 | 7 (min 3) | 100%† | 0.6 | 9 | 160W 135G | 46 s | +35 vs bldgs, +12 vs siege; blast width 1; †slow projectile, dodgeable, friendly fire |
| Onager | 60 | 50 (6.0) | 0/7 | 8 (min 3) | 100%† | 0.6 | 10 | 160W 135G | 46 s | +45 vs bldgs; blast 1.25 |
| Battering Ram | 175 | 2 (5.0) | −3/**180** | melee | — | 0.6 | 3 | 160W 75G | 36 s | +150 vs bldgs, +40 vs siege; garrison 6 |
| Monk | 30 | conversion | 0/0 | 9 | — | 0.7 | 11 | 100G | 51 s | see A3 |
| Trade Cart | 70 | — | 0/0 | — | — | 1.25 | 7 | 100W 50G | 51 s | gold ∝ distance between markets |

Note: militia-line cost is 50F 20G in current data (classic was 60F 20G with the Supplies tech discount; DE folded a cost cut into the base line — treat 50F 20G as baseline).

| Building | HP | Atk (rld) | Arm | Range | LOS | Cost | Build | Garrison |
|---|---|---|---|---|---|---|---|---|
| Town Center | 2400 | 5 (2.0) | 4/6 | 6 | 8 | 275W 100S | 100 s | 15 |
| Castle | 4800 | 11 (2.0) | 8/11 | 8 (min 1) | 11 | 650 S | 200 s | 20 |
| Watch Tower | 850 | 5 (2.0) | 1/7 | 8 (min 1) | 10 | 35W 125S | 80 s | 5 |
| Guard Tower (+100F 250W upgr.) | 1500 | 7 (2.0) | 2/8 | 8 (min 1) | 10 | 35W 125S | 80 s | 5 |
| Keep (+500F 350W upgr.) | 2250 | 8 (2.0) | 3/9 | 8 (min 1) | 10 | 35W 125S | 80 s | 5 |
| Outpost | 500 | — | 0/0 | — | 6 | 25W 5S | 15 s | — |
| Palisade Wall | 150 | — | 2/5 | — | 2 | 3 W | 7 s | — |
| Stone Wall | 1080‡ | — | 8/10 | — | 2 | 5 S | 10 s | ‡current data; classic 1800 — DE rebalanced feudal walls (age-scaling UNVERIFIED) |
| Fortified Wall (upgr. 200F 100W) | 3000 | — | 12/12 | — | 2 | 5 S | 10 s | — |
| Gate | 1650 | — | 0/0 | — | 6 | 30 S | 70 s | — |
| Barracks / Range / Stable | 1200–1500 | — | ~1/7–8 | — | 6 | 175 W | 50 s | 10 |
| Siege Workshop | 1500 | — | 1/8 | — | 6 | 200 W | 40 s | 10 |
| Blacksmith | 1800 | — | 0/7 | — | 6 | 150 W | 40 s | — |
| Monastery | 2100 | — | 0/7 | — | 6 | 175 W | 40 s | 10 |
| University | 2100 | — | 2/9 | — | 6 | 200 W | 60 s | — |
| Wonder | 4800 | — | 3/10 | — | 8 | 1000W 1000G 1000S | 3500 s | — |

**Blacksmith upgrade ladder** [TT] (per tier: infantry/cav attack +1..+2..+2; archer attack +1/+1/+1; armors +1/+1 → +1/+2 → +1/+2): Forging 150F/50s, Iron Casting 220F 120G/75s; Fletching 100F 50G/30s, Bodkin 200F 100G/35s, Bracer 300F 200G/40s; infantry armor 100F → 200F 100G → 300F 150G; archer/cav armor lines similar. Ballistics 300W 175G/60s; Thumb Ring 300F 250W/45s; Bloodlines (+20 cav HP) 150F 100G/50s; Gambesons (+1 militia PA) 50F 100G/25s.

**Damage formula** ([fandom Attack](https://ageofempires.fandom.com/wiki/Attack), standard genie-engine rule): every attack is a set of (armor-class, amount) components; damage = Σ over components of max(0, attack − matching armor), where base melee hits melee armor, base pierce hits pierce armor, and bonus components hit hidden armor classes (Spearmen, Archers, Cavalry, Ships, Std Buildings…). **Total is floored at minimum 1 damage per hit.** Elevation multiplier applied after (see A3). The bonus lists in the unit table above are the exact class-vs-class numbers from [TT].

**Accuracy & ballistics** ([fandom Accuracy](https://ageofempires.fandom.com/wiki/Accuracy), [Ballistics](https://ageofempires.fandom.com/wiki/Ballistics_(Age_of_Empires_II)); accuracy %s verified in [TT]): accuracy % = chance the projectile is aimed dead-on; misses scatter around the target and can still connect (large targets eat "misses"). Projectiles are physical: shots aimed at a moving unit land where it *was* — micro-dodging works — until **Ballistics** (University, 300W 175G) makes shooters lead moving targets. **Thumb Ring** sets archer accuracy to 100% and speeds fire. Mangonel shots always "hit" the aimed tile (100% acc) but fly slowly and are dodgeable; friendly fire applies to siege blast.

### A3. Systems parameters

- **Elevation**: attacking from higher ground ×1.25 damage, from lower ground ×0.75 — flat ±25% regardless of height difference ([fandom Elevation](https://ageofempires.fandom.com/wiki/Elevation), [Steam guide](https://steamcommunity.com/sharedfiles/filedetails/?id=637133974)). Civ exceptions exist (Tatars +50% downhill; Georgians −40% received uphill).
- **Garrison arrows** ([fandom Garrison](https://ageofempires.fandom.com/wiki/Garrison), [Castle page](https://ageofempires.fandom.com/wiki/Castle_(Age_of_Empires_II)), [aoe2database garrison page](https://www.aoe2database.com/garrison_mechanics/en)): TC/towers/Castle fire more arrows when archers/villagers garrison. **Castle: 5 arrows empty, up to +20 extra arrows** (each garrisoned unit contributes arrows proportional to its own DPS; ~2.5 DPS per villager). **TC: garrison 15; villager arrow contribution capped at 10 villagers.** Towers garrison 5. Extra arrows do less damage than the primary (secondary-projectile damage lower — exact per-arrow damage UNVERIFIED).
- **Market** ([fandom Market](https://ageofempires.fandom.com/wiki/Market_(Age_of_Empires_II)) via search): commodities trade in **lots of 100**; base **fee 30%** (you pay price×1.3 buying, receive price×0.7 selling); **Guilds → 15%**, Saracens bonus 5%, Hindustanis UT 10%. Each 100-lot trade moves that commodity's **global** price by **±2 gold** (shared across all players). Starting exchange ≈100 g per 100 F/W (stone starts higher, ~130 — exact starting prices UNVERIFIED). Trade Carts generate gold ∝ distance between allied markets (Caravan +50% speed, 200F 200G).
- **Relics**: each relic garrisoned in a Monastery generates **0.5 gold/s = 30 gold/min**, infinite ([fandom Relic](https://ageofempires.fandom.com/wiki/Relic_(Age_of_Empires_II)) via search). Collecting all relics starts a countdown victory (~200 in-game years — UNVERIFIED exact).
- **Monk conversion** ([fandom Conversion](https://ageofempires.fandom.com/wiki/Conversion), [aoe2database conversion page](https://www.aoe2database.com/conversion_mechanics/en)): range 9 [TT]; conversion rolls in **1.2 s intervals** with ~25% success chance per roll, but **no success possible before interval 4** and **guaranteed by interval 10** (units) → unit conversions take ~5–15 s; buildings (needs Redemption, 475G) take ~18–30 s. Monk must be at 100% Faith to start; Faith drains on success and regenerates slowly. Block Printing +3 range (200G); Sanctity +15 monk HP (175G); Fervor +15% speed (140G); Atonement converts enemy monks (325G). Light-cav +10/+12 anti-monk bonus is the designed counter [TT].
- **Population**: House/TC each +5 pop; default cap **200** in DE (lobby-selectable 25–500). Standard competitive settings: 200 pop, Conquest, standard resources.
- **Map sizes** ([Liquipedia Maps](https://liquipedia.net/ageofempires/Maps), Steam discussion): Tiny **120×120** (2p), Small **144×144** (3p), Medium **168×168** (4p), Normal **200×200** (6p), Large **220×220** (8p), Giant **240×240**, LudiKRIS **480×480**.
- **Fog of war / LOS**: three states (black unexplored → fogged remembers terrain/buildings → visible). LOS radii from [TT]: Villager 4, Militia 4, Archer 6, Crossbow 7, Knight 4, Monk 11, Mangonel 9, TC 8, Castle 11, Towers 10, most production buildings 6. Scout line gets per-age LOS growth (+2/age, UNVERIFIED exact). Town Watch (+4 building LOS, 75F) / Town Patrol (+4 more, 300F 100G).

### A4. AoE2:DE quality-of-life baseline (mandatory for a 2026 clone)

Compiled from [ScreenRant's DE changes list](https://screenrant.com/age-of-empires-2-biggest-changes-improvements-remaster/), [Windows Central review](https://www.windowscentral.com/age-empires-ii-definitive-edition-review), [Wikipedia](https://en.wikipedia.org/wiki/Age_of_Empires_II:_Definitive_Edition), and official [update notes](https://www.ageofempires.com/news/age-of-empires-ii-definitive-edition-update-153015/):

- **Global production queue** strip (added post-launch; now considered essential).
- **Auto-reseed farms** toggle + farm/fish-trap queue at Mill/Dock.
- **Idle villager button/hotkey** (prominent, next to resources) + select-all-idle-military.
- **Villagers-per-resource counters** in the HUD.
- Gather-point onto a resource auto-tasks new villagers; **shift-queued villager tasks**; rally to garrison.
- **Zoom**, remappable **full hotkeys + grid layout**, select-all-TCs / select-all-military-buildings hotkeys.
- **Auto-scout**, attack-move, patrol, formations, control-group append/steal options.
- **Spectator mode + replays**, ranked ladder + lobby browser, crossplay, in-game tech tree.
- Quick-walling with foundations (villagers path around own foundations; drag-wall placement) — emergent but expected.
- Accessibility: colorblind palettes, text-to-speech chat, UI scale; non-cheating AI with difficulty tiers.

---

## PART B — PRIOR ART & DESIGN LESSONS

### B1. The Great War: Western Front (Petroglyph, 2023)

Two-layer wargame: a turn-based theater map (play as Allied/Central supreme commander, 1914–1919, managing supply, research, and **National Will** — the real victory resource) feeding into RTS battles over **persistent, scarring battlefields**: you dig trench networks, lay wire/MG nests, pre-plan artillery barrages, unlock gas and tanks; craters and destroyed trenches persist between battles fought on the same sector ([Wikipedia](https://en.wikipedia.org/wiki/The_Great_War:_Western_Front), [Steam](https://store.steampowered.com/app/2109370/The_Great_War_Western_Front/)). Their answer to the "stalemate vs fun" tension: **battles are attrition exchanges, not annihilation** — a battle "won" at too high a cost still loses you the war layer, so the RTS layer is about efficiency, not map control. Military historian Bret Devereaux ([ACOUP review](https://acoup.blog/2023/05/05/collections-the-great-war-western-front-a-gain-of-inches/)) praised it as the first RTS to get the "race to the parapet" and attritional logic right. Critics: Metacritic "mixed" (~low-70s PC, [Metacritic](https://metacritic.com/game/pc/the-great-war-western-front)); RPS and others called the UI clunky and the battles **repetitive** — every fight is the same mud rectangle, and authenticity of stalemate became monotony. Commercially it underperformed: publisher Frontier closed the Frontier Foundry label in June 2023 after a strategic review, taking a £16.9M impairment on publishing titles ([Frontier FY24 annual report](https://cms-cdn.zaonce.net/2024-11/annual_report_and_accounts_2024.pdf), [Wikipedia — Frontier](https://en.wikipedia.org/wiki/Frontier_Developments)).
**Lesson for our game: don't simulate the stalemate inside every skirmish — keep AoE2's decisive, mobile match arc and spend the WWI trench fantasy in *optional* defensive tools (trenches as our walls, barrages as our siege), or repetition will kill it like it killed TGW:WF.**

### B2. Company of Heroes 1/2/3 — suppression & directional cover

Mechanics (CoH wiki [Suppression](https://companyofheroes.fandom.com/wiki/Suppression); numbers from [coh2.org community stat threads](https://www.coh2.org/topic/9182/infantry-cover-modifier)): automatic weapons (esp. HMGs, in a firing cone) build an invisible **suppression meter** on squads. Threshold 1 = **Suppressed**: squad drops prone, moves at a crawl, big accuracy penalty, can still retreat; continued fire → threshold 2 = **Pinned**: cannot move except crawl/retreat, negligible return fire. Suppression decays when fire stops. **Cover is directional** (only counts against fire from the covered arc, so flanking negates it) with four states: heavy/green ≈ **−50% incoming accuracy and −50% damage** from small arms plus ~**90% less suppression accumulation**; light/yellow partially reduces accuracy and slows suppression gain; negative/red (roads) increases damage taken; garrisoned buildings ≈ heavy cover. This system is why MGs feel like WWI MGs without any scripting.
**Lesson for our game: adapt a simplified 2-state version — MG-class units apply suppression (slow + accuracy debuff, then pin) and cover/trenches give directional damage reduction — as the WWI flavor layer on top of AoE2's counter triangle, with flanking as the built-in counterplay.**

### B3. Iron Harvest (King Art, 2020)

CoH-style squad RTS in a dieselpunk 1920+ alt-WWI setting; Metacritic **76** ([Metacritic](https://www.metacritic.com/game/iron-harvest/)). Praised: art direction, mech readability, destructible cover. Criticized: sluggish campaign **pacing**, dull AI, **few maps**, uneven difficulty, infantry fights hard to read, and shallow depth vs Company of Heroes ([TechRaptor](https://techraptor.net/gaming/reviews/iron-harvest-review), [AusGamers](https://www.ausgamers.com/news/read/3629741/iron-harvest-review-a-company-of-mechanised-heroes)). It launched, plateaued quickly, and its MP scene evaporated — theme and production values could not compensate for thin systems and weak long-term content.
**Lesson for our game: a great WWI coat of paint buys attention, not retention — ship with strong skirmish AI, map variety, and instantly readable unit silhouettes/factions, or the audience bounces within a month.**

### B4. Streaming (BAR/SupCom) vs stockpile (AoE2) economy

Beyond All Reason / Supreme Commander use a **flow economy**: income and expenditure are continuous rates (metal/energy per second), construction drains resources over its build time, and the core skill is managing stall/overflow curves ([BAR economy guide](https://www.beyondallreason.info/guide/in-depth-look-at-economy)). It rewards macro mastery but is opaque to newcomers — you manage derivatives, not amounts. AoE2's **stockpile economy** (discrete lump costs, paid upfront, gathered by physical villagers who can be raided) is what makes AoE2 legible and dramatic: every decision is "can I afford X *right now*", every raid converts directly into concrete lost lumps and idle-worker time, and build orders are teachable scripts. Our WWI theme adds no argument for flow.
**Lesson for our game: keep AoE2's stockpile economy and physical villager-equivalents (work crews) untouched — it is the single most load-bearing piece of the formula.**

### B5. Age of Empires 4 (2021→2026) — what it changed and what stuck

Changes vs AoE2: **Landmarks** replace generic age-up (pick 1 of 2 civ-specific bonus buildings — widely **praised** as strategic and thematic); **Sacred Sites** capture-victory (mixed; intrusive UI); heavily **asymmetric civs** (praised by newcomers, but ends AoE2's "one shared tech tree, small twists" clarity); **homing arrows** — projectiles always hit, no Ballistics research, no dodge micro (**contentious**: AoE2 players saw removal of a beloved skill layer — [forum thread](https://forums.ageofempires.com/t/another-post-about-arrows/173535)); softer unit collision → blobby fights and weaker formation feel; standardized unit visuals across civs (readability praised, flavor criticized); launch gaps (no ranked, editor, or observer tools at release) drew lasting damage. Naval was weak at launch and needed repeated rework. Community comparison summary: [AOEDB AoE2 vs AoE4](https://aoedb.net/blog/age-of-empires-2-vs-4-complete-comparison/), [AoE2 players on AoE4](https://forums.ageofempires.com/t/what-aoe2-players-think-of-aoe4/269879). AoE2:DE retained a larger player base through 2026 — the formula's stickiness is the moat.
**Lesson for our game: "AoE2-ness" lives in dodgeable physical projectiles, crisp collision/formations, a shared tech tree with light faction twists, and full competitive tooling at launch — steal AoE4's landmark *choice* idea (e.g., choosing a doctrine per age-up) without breaking those.**

### B6. WWI setting sensitivity: tone, gas, ratings

Verified ratings: **Battlefield 1** — ESRB **M** (Blood, Strong Language, Violence; [ESRB](https://www.esrb.org/ratings/34629/battlefield-1/)), PEGI 18 — but that's first-person gore, and its respectful tone (War Stories, named-soldier death screens) was universally praised. **Verdun** — ESRB M / PEGI 18 (FPS gore). **Valiant Hearts** — ESRB **T** / PEGI 12 despite depicting gas, executions, and Verdun itself ([ESRB](https://www.esrb.org/ratings/10008609/valiant-hearts-the-great-war/)). Most relevant precedent: **The Great War: Western Front** — an RTS with chlorine/mustard gas, flamethrowers, and mass death — rated ESRB **T** (Drug Reference, Mild Blood, Use of Tobacco, Violence; [ESRB](https://www.esrb.org/ratings/39080/the-great-war-western-front/)) and PEGI 16. Conclusion: **at RTS camera distance, gas as a mechanic is T/PEGI-16 territory**; no ESRB/PEGI category or platform policy specifically restricts chemical weapons. Germany/USK: §86a StGB and USK scrutiny target *unconstitutional* (Nazi/WWII) symbols; WWI Imperial German imagery (Iron Cross, Reichskriegsflagge of 1914) is unrestricted, and since 2018 USK even allows WWII symbols contextually — no WWI-specific issue found (verified by absence in searches; no source claims otherwise). One real legal constraint: the **Red Cross emblem is protected by the Geneva Conventions** — use a neutral medic symbol (UNVERIFIED as litigation risk, but industry standard practice).
**Lesson for our game: gas, artillery, and trench death are shippable at T/PEGI 16 with a sober, non-glorifying tone (TGW:WF precedent); avoid Nazi-era symbols entirely (trivially — wrong war), avoid the Red Cross emblem, and treat gas with Valiant-Hearts-style gravity in campaign framing.**

### B7. Existing WWI mods / "AoE2 in another era" prior art

- **The Great War 1918** — full WWI total conversion of *Company of Heroes: Opposing Fronts* (BEF vs German Empire; trenches, poison gas, melee, 1918 tactics, trench-system maps; long-lived, popular — [ModDB](https://www.moddb.com/mods/the-great-war-1918)). Proves squad-RTS chassis carries WWI convincingly, and that trench maps + gas + tanks are enough theme.
- **OpenRA: The Great War — WWI** mod ([ModDB](https://www.moddb.com/mods/openra-the-great-war-wwi-mod)) — C&C-style base-building RTS reskinned to WWI: demonstrates classic harvest/build/attack formula accepts the theme without redesign.
- **AoE2:DE Steam Workshop "The Great War (WW1 Mod)"** ([Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=2986228209)) — 40+ weapons, 35+ units across German Empire, Austria-Hungary, Ottomans, France, Britain, US, Russia, Italy. It is an asset/data pack, not a rebalanced game — evidence of *demand* for WWI-in-AoE2 and of sprite feasibility, while leaving "AoE2 formula rebalanced for WWI" unshipped by anyone.
- Adjacent: *Aufmarsch 1914-1918* (Red Orchestra 2), *The Great War* (Napoleon: Total War) — both show WWI thrives in mod scenes when the host game supplies the systems.
**Lesson for our game: the exact niche — AoE2's economy/counter/age formula as a standalone WWI RTS — is empty; mods prove theme fit (villagers→work crews, militia→riflemen, skirms→...that mapping is ours to define) but none rebalanced the formula, which is precisely our product.**

---

*Compiled by research agent, 2026-07. Stats tagged [TT] are exact current-patch values from the aoe2techtree dataset; UNVERIFIED items should be spot-checked in-game or on the wiki before being baked into balance code.*
