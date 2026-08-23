namespace Entrenched.Sim;

/// <summary>
/// Every cross-system tunable that is NOT content. Content (unit stats, costs, tech effects)
/// lives in <c>data/*.json</c>; this file holds the numbers the engine itself is built around.
/// One file, documented, no magic numbers anywhere else.
/// </summary>
public static class SimConstants
{
    // ------------------------------------------------------------------ time ---

    /// <summary>Simulation ticks per second. Locked (see DECISIONS.md). All data rates are per second and converted once at load.</summary>
    public const int SIM_TPS = 20;

    /// <summary>Ticks in one simulated minute — used by pacing tests and AI timers.</summary>
    public const int TICKS_PER_MINUTE = SIM_TPS * 60;

    // ------------------------------------------------------------- resources ---

    public const int RES_FOOD = 0;
    public const int RES_WOOD = 1;
    public const int RES_STEEL = 2;
    public const int RES_FUEL = 3;
    public const int RES_COUNT = 4;

    // ------------------------------------------------------------- entities ---

    /// <summary>Hard cap on units addressed by one command (wire format uses a ushort count).</summary>
    public const int MAX_SELECTION = 256;

    /// <summary>Hard ceiling on live entity slots. Guards runaway spawns; far above any real match.</summary>
    public const int MAX_ENTITIES = 65536;

    /// <summary>Default population cap when the match config does not override it.</summary>
    public const int DEFAULT_POP_CAP = 200;

    // ------------------------------------------------------------------ map ---

    public const int MAX_MAP_SIZE = 1024;

    /// <summary>Vision refresh period in ticks; each player is staggered by <c>tick % VISION_PERIOD</c>.</summary>
    public const int VISION_PERIOD = 4;

    /// <summary>Largest line-of-sight radius the precomputed offset tables cover.</summary>
    public const int MAX_LOS_RADIUS = 24;

    /// <summary>Elevation advantage needed for the cheap line-of-sight bonus (M3-T2).</summary>
    public const int ELEVATION_LOS_BONUS_DELTA = 2;

    // ---------------------------------------------------------- pathfinding ---

    /// <summary>Per-request expansion cap. Exceeding it returns the best partial path (AoE2 behavior).</summary>
    public const int PATH_MAX_EXPANSIONS = 4000;

    /// <summary>Global per-tick expansion budget shared by the whole path queue.</summary>
    public const int PATH_TICK_BUDGET = 8000;

    /// <summary>Cost of a straight step and a diagonal step, in tenths of a tile.</summary>
    public const int STEP_COST_STRAIGHT = 10;
    public const int STEP_COST_DIAGONAL = 14;

    /// <summary>Below this unit count a group shares one A* path; at or above it, a flow field is used.</summary>
    public const int FLOW_THRESHOLD = 12;

    /// <summary>Flow field cache size and build rate (one whole-map Dijkstra per tick, maximum).</summary>
    public const int FLOW_CACHE_SIZE = 16;
    public const int FLOW_BUILDS_PER_TICK = 1;

    /// <summary>Distance from the goal at which flow-field followers switch to direct seek.</summary>
    public static readonly Fix64 FLOW_DIRECT_SEEK_RANGE = Fix64.FromInt(6);

    // -------------------------------------------------------------- movement ---

    /// <summary>Arrival tolerance around the final goal (or formation slot).</summary>
    public static readonly Fix64 ARRIVE_RADIUS = Fix64.FromMilli(350);

    /// <summary>Stuck watchdog: progress is sampled over this window.</summary>
    public const int STUCK_WINDOW_TICKS = 40;
    public const int REPATH_COOLDOWN_TICKS = 30;
    public const int MAX_REPATH_ATTEMPTS = 3;

    /// <summary>Maximum soft-collision displacement applied to one unit in one tick.</summary>
    public static readonly Fix64 MAX_PUSH = Fix64.FromMilli(200);

    /// <summary>Push resistance: a unit that moved this tick is harder to shove aside.</summary>
    public const int PUSH_MOVING_NUM = 3;
    public const int PUSH_MOVING_DEN = 10;

    /// <summary>StandGround stance resists pushes almost completely.</summary>
    public const int PUSH_STANDGROUND_NUM = 1;
    public const int PUSH_STANDGROUND_DEN = 10;

    // ------------------------------------------------------------ formations ---

    public const int FORMATION_ROW_WIDTH = 10;
    public static readonly Fix64 FORMATION_SPACING_LINE = Fix64.FromMilli(800);
    public static readonly Fix64 FORMATION_SPACING_BOX = Fix64.FromMilli(900);

    /// <summary>The anti-artillery formation: wide spacing so one shell catches fewer bodies.</summary>
    public static readonly Fix64 FORMATION_SPACING_STAGGERED = Fix64.FromMilli(1600);
    public static readonly Fix64 FORMATION_SPACING_COLUMN = Fix64.FromMilli(700);

    // ---------------------------------------------------------------- combat ---

    /// <summary>Target re-acquisition period; units are staggered by <c>slot % SCAN_PERIOD</c>.</summary>
    public const int SCAN_PERIOD = 8;

    /// <summary>High-ground and low-ground damage multipliers (AoE2's +-25%).</summary>
    public const int ELEVATION_UP_NUM = 5;
    public const int ELEVATION_UP_DEN = 4;
    public const int ELEVATION_DOWN_NUM = 3;
    public const int ELEVATION_DOWN_DEN = 4;

    /// <summary>Minimum damage of any successful hit (AoE2 rule).</summary>
    public const int MIN_DAMAGE = 1;

    /// <summary>Radius within which a projectile is considered to have reached its aim point.</summary>
    public static readonly Fix64 PROJECTILE_HIT_RADIUS = Fix64.FromMilli(350);

    /// <summary>Scatter applied to a missed shot: base plus a per-tile-of-range term.</summary>
    public static readonly Fix64 SCATTER_BASE = Fix64.FromMilli(400);
    public static readonly Fix64 SCATTER_PER_TILE = Fix64.FromMilli(60);

    /// <summary>Defensive stance leash: how far a unit will chase from where it was told to stand.</summary>
    public static readonly Fix64 DEFENSIVE_LEASH = Fix64.FromInt(8);

    // ----------------------------------------------------------- suppression ---

    public const int SUPP_MAX = 100;
    public const int SUPP_GAIN_MG_BURST = 12;
    public const int SUPP_GAIN_SHELL = 25;
    public const int SUPP_GAIN_SNIPER_KILL = 10;
    public const int SUPP_GAIN_GAS_PER_PULSE = 4;
    public const int SUPP_GAIN_GAS_PER_PULSE_MASKED = 2;

    public static readonly Fix64 SUPP_MG_BURST_RADIUS = Fix64.One;
    public static readonly Fix64 SUPP_SNIPER_PING_RADIUS = Fix64.FromInt(3);

    /// <summary>
    /// Ticks of quiet before suppression starts bleeding off.
    /// THIS MUST EXCEED A SUSTAINED WEAPON'S CYCLE TIME. An MG fires every ~36 ticks; with a
    /// shorter delay the meter decays between bursts and continuous fire never accumulates,
    /// which quietly deletes the entire suppression pillar. 40 ticks (2 s) clears the MG cycle.
    /// </summary>
    public const int SUPP_DECAY_DELAY_TICKS = 40;
    /// <summary>Decay: 2 points every 5 ticks == 8 per second; doubled in cover or an officer's aura.</summary>
    public const int SUPP_DECAY_PERIOD_TICKS = 5;
    public const int SUPP_DECAY_AMOUNT = 2;

    public const int SUPP_ENTER_SUPPRESSED = 50;
    public const int SUPP_EXIT_SUPPRESSED = 40;
    public const int SUPP_ENTER_PINNED = 90;
    public const int SUPP_EXIT_PINNED = 75;

    /// <summary>Suppressed: half speed, two thirds rate of fire, +2 ballistic armor (prone).</summary>
    public const int SUPPRESSED_SPEED_NUM = 1, SUPPRESSED_SPEED_DEN = 2;
    public const int SUPPRESSED_COOLDOWN_NUM = 3, SUPPRESSED_COOLDOWN_DEN = 2;
    public const int SUPPRESSED_BALLISTIC_ARMOR = 2;

    /// <summary>Pinned: quarter speed and only away from the suppressor, quarter rate of fire, +3 armor.</summary>
    public const int PINNED_SPEED_NUM = 1, PINNED_SPEED_DEN = 4;
    public const int PINNED_COOLDOWN_NUM = 4, PINNED_COOLDOWN_DEN = 1;
    public const int PINNED_BALLISTIC_ARMOR = 3;

    /// <summary>Officer aura: halves suppression gain, doubles decay, +10% rate of fire. Nearest officer only.</summary>
    public static readonly Fix64 OFFICER_AURA_RADIUS = Fix64.FromInt(6);
    public const int WHISTLE_CHARGE_TICKS = 120;      // 6 seconds of immunity
    public const int WHISTLE_CHARGE_COOLDOWN = 900;   // 45 seconds
    public const int WHISTLE_CHARGE_SPEED_NUM = 13, WHISTLE_CHARGE_SPEED_DEN = 10;

    // ------------------------------------------------------ cover & trenches ---

    public const int COVER_LIGHT_BALLISTIC_ARMOR = 1;
    public const int DUGIN_BALLISTIC_ARMOR = 2;

    public const int DIG_IN_TICKS = 200;
    public const int UN_DIG_TICKS = 40;
    public const int TRENCH_FACING_CHANGE_TICKS = 60;

    public const int TRENCH_GARRISON_SLOTS = 4;
    /// <summary>Garrison volley strength relative to the sum of the garrison's own attacks.</summary>
    public const int TRENCH_VOLLEY_NUM = 4, TRENCH_VOLLEY_DEN = 5;
    /// <summary>Attacks landing in the rear semicircle of a segment hit 50% harder.</summary>
    public const int TRENCH_REAR_ARC_NUM = 3, TRENCH_REAR_ARC_DEN = 2;
    /// <summary>Blast spill into a garrison; the Fortification-bonus variant spills twice as much.</summary>
    public const int GARRISON_BLAST_SPILL_PCT = 25;
    public const int GARRISON_FORTIFICATION_SPILL_PCT = 50;
    /// <summary>Uncontested ticks standing in an empty enemy segment before it flips owner.</summary>
    public const int TRENCH_CAPTURE_TICKS = 100;

    /// <summary>Crossing penalties expressed as speed multipliers.</summary>
    public const int TRENCH_CROSS_SPEED_NUM = 1, TRENCH_CROSS_SPEED_DEN = 2;
    public const int WIRE_CROSS_SPEED_NUM = 2, WIRE_CROSS_SPEED_DEN = 5;
    public const int ROUGH_TERRAIN_WHEELED_NUM = 3, ROUGH_TERRAIN_WHEELED_DEN = 4;

    public const int WIRE_CUT_TICKS = 60;
    /// <summary>Flat damage a tracked vehicle deals to a trench segment each time it enters one.</summary>
    public const int TANK_TRENCH_CRUSH_DAMAGE = 12;

    // -------------------------------------------------------------------- gas ---

    public static readonly Fix64 GAS_CLOUD_RADIUS = Fix64.FromMilli(2500);
    public const int GAS_CLOUD_TTL_TICKS = 500;
    public const int GAS_PULSE_PERIOD_TICKS = 10;
    public const int GAS_MASKED_DAMAGE_PERIOD_TICKS = 40;
    public const int SMOKE_TTL_TICKS = 300;
    public static readonly Fix64 SMOKE_RADIUS = Fix64.FromInt(2);

    // ------------------------------------------------------- heal and repair ---

    public static readonly Fix64 MEDIC_SEARCH_RADIUS = Fix64.FromInt(6);
    public static readonly Fix64 MEDIC_HEAL_RANGE = Fix64.FromInt(2);
    public const int MEDIC_HEAL_PERIOD_TICKS = 20;
    public const int MEDIC_HEAL_AMOUNT = 3;
    public const int GARRISON_HEAL_PERIOD_TICKS = 40;
    public const int GARRISON_HEAL_AMOUNT = 1;
    public const int ENGINEER_REPAIR_MULTIPLIER = 2;

    // ------------------------------------------------------------- economy ---

    /// <summary>Laborer carry capacity, AoE2's 10.</summary>
    public const int CARRY_CAP = 10;

    /// <summary>Farm food stock and the wood price of an automatic reseed.</summary>
    public const int FARM_FOOD = 175;
    public const int FARM_RESEED_WOOD = 60;

    /// <summary>Search radius for re-targeting after a resource node runs dry.</summary>
    public static readonly Fix64 RETARGET_RADIUS = Fix64.FromInt(8);

    /// <summary>Construction with n builders: rate * 3 / (n + 2) per builder — AoE2's diminishing returns.</summary>
    public const int BUILD_RATE_NUM = 3;
    public const int BUILD_RATE_DEN_OFFSET = 2;

    /// <summary>Refunds: full before work starts, half afterwards. Integer halves round down.</summary>
    public const int REFUND_BEFORE_START_PCT = 100;
    public const int REFUND_AFTER_START_PCT = 50;

    public const int PRODUCTION_QUEUE_CAP = 15;
    /// <summary>Server-side cap on segments produced by one drag-built trench command.</summary>
    public const int TRENCH_DRAG_CAP = 40;

    // --------------------------------------------------------------- market ---

    public const int MARKET_LOT = 100;
    public const int MARKET_FEE_PCT = 30;
    public const int MARKET_FEE_PCT_WITH_GUILDS = 15;
    public const int MARKET_PRICE_START = 100;
    public const int MARKET_PRICE_DRIFT = 2;
    public const int MARKET_PRICE_MIN = 20;
    public const int MARKET_PRICE_MAX = 9999;

    /// <summary>Steel per tile of trade-route distance, per round trip.</summary>
    public static readonly Fix64 TRADE_RATE_PER_TILE = Fix64.FromMilli(460);

    // ------------------------------------------------- junctions and victory ---

    public static readonly Fix64 JUNCTION_CAPTURE_RADIUS = Fix64.FromInt(6);
    public const int JUNCTION_CAPTURE_TICKS = 600;   // 30 s
    public const int JUNCTION_DECAY_PER_TICK = 1;
    /// <summary>Steel per second granted by each held Rail Junction (AoE2 relic is 0.5 gold/s).</summary>
    public static readonly Fix64 JUNCTION_TRICKLE_PER_SECOND = Fix64.FromMilli(350);

    public const int VICTORY_CHECK_PERIOD_TICKS = 20;
    public const int MONUMENT_COUNTDOWN_TICKS = 6000;   // 300 s
    public const int SUPPLY_CONTROL_COUNTDOWN_TICKS = 9000; // 450 s

    // ------------------------------------------------------------------- AI ---

    /// <summary>AI strategic think period; each AI player is staggered inside it.</summary>
    public const int AI_THINK_PERIOD = 20;
    /// <summary>AI reactive (squad micro) period.</summary>
    public const int AI_REACT_PERIOD = 4;
    /// <summary>Ticks after which an unrefreshed memory entry about an enemy building is forgotten.</summary>
    public const int AI_MEMORY_TTL_TICKS = TICKS_PER_MINUTE * 3;
    /// <summary>Coarse threat map cell size, in tiles.</summary>
    public const int AI_THREAT_CELL = 8;

    // ---------------------------------------------------------------- angles ---

    /// <summary>cos(60 degrees) — half-angle of a 120 degree weapon cone. Angle-free arc tests use this.</summary>
    public static readonly Fix64 COS_60 = Fix64.FromMilli(500);
    /// <summary>cos(120 degrees) — half-angle of a 240 degree pillbox arc.</summary>
    public static readonly Fix64 COS_120 = Fix64.FromMilli(-500);
    /// <summary>cos(90 degrees) — a 180 degree front arc, e.g. a trench segment's field of fire.</summary>
    public static readonly Fix64 COS_90 = Fix64.Zero;
}
