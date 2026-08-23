using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// Functional role. Systems that need to know "is this a medic" ask this, never a string
/// compare and never a hard-coded def id — content can rename or add units freely.
/// </summary>
public enum UnitRole : byte
{
    None = 0,
    Laborer = 1,
    Engineer = 2,
    Medic = 3,
    Officer = 4,
    Infantry = 5,
    Grenadier = 6,
    MachineGun = 7,
    AntiTank = 8,
    Mortar = 9,
    Sniper = 10,
    Cavalry = 11,
    ArmoredCar = 12,
    Tank = 13,
    Artillery = 14,
    RailwayGun = 15,
    SupplyTruck = 16,
    Balloon = 17,
    // Buildings
    Hq = 40,
    Billets = 41,
    DropOff = 42,
    Production = 43,
    Fort = 44,
    Pillbox = 45,
    Trench = 46,
    Crossing = 47,
    Wire = 48,
    Farm = 49,
    Monument = 50,
    RailJunction = 51,
    SupplyExchange = 52,
    Derrick = 53,
    TechBuilding = 54,
    AidStation = 55,
    BalloonSite = 56,
    Airfield = 57,
}

[System.Flags]
public enum DefFlag : uint
{
    None = 0,
    /// <summary>Personnel-class: gains suppression, uses cover, can garrison trenches.</summary>
    Personnel = 1u << 0,
    /// <summary>Crushes wire on contact and crosses trenches (tracked vehicles).</summary>
    CrushesWire = 1u << 1,
    /// <summary>Reduced suppression gain (Stormtrooper, veteran tiers).</summary>
    SuppressionResistant = 1u << 2,
    /// <summary>Can dig in when the tech is available.</summary>
    CanDigIn = 1u << 3,
    /// <summary>Can build structures.</summary>
    CanBuild = 1u << 4,
    /// <summary>Can gather resources.</summary>
    CanGather = 1u << 5,
    /// <summary>Can repair vehicles and buildings.</summary>
    CanRepair = 1u << 6,
    /// <summary>Can cut barbed wire.</summary>
    CanCutWire = 1u << 7,
    /// <summary>Counts as a military unit for the conquest victory check.</summary>
    Military = 1u << 8,
    /// <summary>Friendly fire is deliberate for this weapon (artillery). Purely documentation: FF is global.</summary>
    AreaWeapon = 1u << 9,
    /// <summary>Immune to suppression (vehicles, guns; their crews are separate personnel).</summary>
    SuppressionImmune = 1u << 10,
    /// <summary>Produces population headroom.</summary>
    ProvidesPop = 1u << 11,
    /// <summary>A building that fires while garrisoned (HQ, Fort).</summary>
    GarrisonFire = 1u << 12,
    /// <summary>Open works: destruction ejects the garrison rather than killing it.</summary>
    OpenWorks = 1u << 13,
    /// <summary>Blocks movement when built.</summary>
    Blocking = 1u << 14,
    /// <summary>Trades between exchanges.</summary>
    Trader = 1u << 15,
}

public sealed class WeaponDef
{
    public Fix64 Range;
    public Fix64 MinRange;
    public int WindupTicks;
    public int CooldownTicks;

    public string ProjectileId = "";
    public int ProjectileDefId = -1;

    public int Accuracy = 100;

    /// <summary>Cosine of the half-angle of the firing cone. -1 means a full 360 degrees.</summary>
    public Fix64 ArcCos = Fix64.FromInt(-1);

    /// <summary>Attack value per armor class, index-aligned with <see cref="ArmorClass"/>.</summary>
    public int[] Attacks = new int[ArmorClasses.Count];

    /// <summary>Indirect fire ignores line of sight (mortars, howitzers).</summary>
    public bool Indirect;

    public bool HasArc => ArcCos > Fix64.FromInt(-1);
}

public sealed class DeployDef
{
    public int SetupTicks;
    public int PackTicks;
}

public sealed class BlastDef
{
    public Fix64 Radius;
    public bool Craters;
}

public sealed class ProjectileBlock
{
    public ProjectileKind Kind = ProjectileKind.Bullet;
    /// <summary>Tiles per second in data; converted to per-tick at load.</summary>
    public Fix64 Speed;
    public Fix64 SpeedPerTick;
    public BlastDef? Blast;
    public int SuppressionPulse;
    public Fix64 SuppressionRadius;
    /// <summary>Ticks before an unresolved projectile self-destructs (safety valve).</summary>
    public int MaxLifetimeTicks = 400;
}

public sealed class BuildingBlock
{
    public int FootprintW = 1;
    public int FootprintH = 1;
    public int BuildTicks = 100;
    public int GarrisonCap;
    /// <summary>Enclosed buildings kill their garrison on destruction (AoE2 rule).</summary>
    public bool Enclosed = true;

    public int PopProvided;

    /// <summary>Resource indices this building accepts as a drop-off point.</summary>
    public bool[] DropOff = new bool[SimConstants.RES_COUNT];

    public List<string> TrainIds = new();
    public List<int> TrainDefIds = new();
    public List<string> TechIds = new();
    public List<int> TechDefIds = new();

    /// <summary>Terrain the footprint must sit on (Derrick on an oil seep), or -1 for anything.</summary>
    public int RequiresTerrain = -1;

    /// <summary>Extra rifle volleys granted per garrisoned unit, capped.</summary>
    public int GarrisonFireCap;
}

public sealed class NodeBlock
{
    public ResourceNodeKind Kind;
    public int Resource;
    public int Amount;
    public bool Herdable;
}

/// <summary>
/// A single def covering units, buildings, projectiles and resource nodes.
/// One def-id space keeps <see cref="PlayerModifiers"/> a dense table and keeps the
/// data checksum trivially total-ordered.
/// </summary>
public sealed class EntityDef
{
    public string Id = "";
    public int DefId = -1;
    public EntityKind Kind = EntityKind.Unit;
    public UnitRole Role = UnitRole.None;
    public DefFlag Flags = DefFlag.None;

    /// <summary>Phase (age) at which this becomes available. 1..4.</summary>
    public int Phase = 1;

    public int Hp = 1;
    public Fix64 Radius = Fix64.FromMilli(400);
    public int Los = 6;
    public MoveDomain Domain = MoveDomain.Foot;

    /// <summary>Tiles per second from data.</summary>
    public Fix64 Speed;
    /// <summary>Precomputed tiles per tick — the only speed the movement system reads.</summary>
    public Fix64 SpeedPerTick;

    public int PopCost;
    public int TrainTicks;
    public int[] Cost = new int[SimConstants.RES_COUNT];

    /// <summary>Producer building def, resolved at load.</summary>
    public string ProducerId = "";
    public int ProducerDefId = -1;

    /// <summary>Line upgrade target (Reservist to Regular to Veteran to Elite).</summary>
    public string UpgradeToId = "";
    public int UpgradeToDefId = -1;

    /// <summary>Unit tier within its line, 0-based. Veteran and above take less suppression.</summary>
    public int Tier;

    public int[] Armor = new int[ArmorClasses.Count];

    /// <summary>Which armor classes this def actually HAS (AoE2: a class only counts if both sides list it).</summary>
    public bool[] HasArmorClass = new bool[ArmorClasses.Count];

    public WeaponDef? Weapon;
    public DeployDef? Deploy;
    public ProjectileBlock? Projectile;
    public BuildingBlock? Build;
    public NodeBlock? Node;

    /// <summary>Resources per second gathered by this unit; converted to per-tick at load.</summary>
    public Fix64 GatherRate;
    public Fix64 GatherRatePerTick;
    public int CarryCap = SimConstants.CARRY_CAP;

    /// <summary>Build/repair points per second; converted to per-tick at load.</summary>
    public Fix64 BuildRate;
    public Fix64 BuildRatePerTick;

    /// <summary>Lower is preferred by target acquisition. Data-driven per def.</summary>
    public int TargetPriority = 100;

    /// <summary>Villager-second cost, precomputed for AI power estimates and the M11 linter.</summary>
    public int VsValue;

    /// <summary>
    /// A written reason this def sits off its role's cost curve (M11-T2). Empty for almost
    /// everything. The linter blocks a large deviation UNLESS one of these is present, so the
    /// field is the difference between a justified outlier and a silenced one — which is why it
    /// holds a sentence rather than a boolean.
    /// </summary>
    public string BudgetException = "";

    public bool IsPersonnel => (Flags & DefFlag.Personnel) != 0;
    public bool IsMilitary => (Flags & DefFlag.Military) != 0;
    public bool IsBuilding => Kind == EntityKind.Building;
    public bool IsUnit => Kind == EntityKind.Unit;
}

public enum TechEffectKind : byte
{
    StatDelta = 0,
    RateMul = 1,
    Flag = 2,
    ReplaceDef = 3,
    Unlock = 4,
    GrantResource = 5,
    PopBonus = 6,
    /// <summary>Shifts when something unlocks. Negative is earlier (DESIGN 9's "one phase early").</summary>
    PhaseDelta = 7,
}

/// <summary>
/// One modifier written into <see cref="PlayerModifiers"/>. Selectors resolve to explicit
/// def-id lists at LOAD time — the tick path never matches strings.
/// </summary>
public sealed class TechEffect
{
    public TechEffectKind Kind;
    public int[] TargetDefIds = System.Array.Empty<int>();

    public int StatSlot = -1;
    public int Delta;

    public int RateSlot = -1;
    public Fix64 Factor = Fix64.One;

    public PlayerFlag Flag;
    public bool FlagValue = true;

    public int ReplaceFromDefId = -1;
    public int ReplaceToDefId = -1;

    public int Resource = -1;
    public int Amount;

    /// <summary>PhaseDelta only: the techs to shift. Defs are shifted through TargetDefIds.</summary>
    public int[] TargetTechIds = System.Array.Empty<int>();
}

public sealed class TechDef
{
    public string Id = "";
    public int TechId = -1;
    public int Phase = 1;

    public string BuildingId = "";
    public int BuildingDefId = -1;

    public int[] Cost = new int[SimConstants.RES_COUNT];
    public int ResearchTicks = 100;

    public List<TechEffect> Effects = new();

    public List<string> RequiresIds = new();
    public List<int> RequiresTechIds = new();

    /// <summary>Phase-up techs are special: they advance the player's phase rather than modify stats.</summary>
    public int AdvancesToPhase = -1;
}

/// <summary>One goal in an AI opening book: "do X when trigger Y holds".</summary>
public struct AiOpeningGoal
{
    public byte Kind;        // 0 train, 1 build, 2 research, 3 phase-up
    public int DefOrTechId;
    public byte TriggerKind; // 0 immediately, 1 at worker count, 2 at phase, 3 at tick
    public int TriggerValue;
    public int Count;
}

public sealed class FactionDef
{
    public string Id = "";
    public int FactionId = -1;
    public string NameKey = "";

    public List<TechEffect> Bonuses = new();

    public List<string> RemovedTechIds = new();
    public List<int> RemovedTechIndices = new();
    public List<string> RemovedDefIds = new();
    public List<int> RemovedDefIndices = new();

    public string UniqueUnitId = "";
    public int UniqueUnitDefId = -1;

    // ---- AI personality (M7-T6) ----------------------------------------------
    /// <summary>Gather ratios per phase (1..4) per resource, in percent, summing to 100.</summary>
    public int[] GatherRatio = new int[4 * SimConstants.RES_COUNT];

    /// <summary>Strategy weight vector: Boom, Pressure, AllIn, Defend, Tech.</summary>
    public int[] StrategyWeights = { 20, 20, 20, 20, 20 };

    public List<AiOpeningGoal> Opening = new();

    /// <summary>Counter table: when the AI sees def A it wants def B. Parallel lists, ordinal order.</summary>
    public List<int> CounterSeen = new();
    public List<int> CounterWant = new();
}

/// <summary>A random-map generator script (M3-T8).</summary>
public sealed class MapScriptDef
{
    public string Id = "";
    public int ScriptId = -1;
    public int Size1v1 = 144;
    public int Size4v4 = 220;

    public Fix64 PlayerRingRadiusFrac = Fix64.FromMilli(380);
    public int PlayerRingJitterTiles = 4;

    public List<MapFeature> PerPlayer = new();
    public List<MapFeature> Global = new();

    public int ElevationAmplitude = 3;
    public int ElevationFeatureSize = 24;
    public string Biome = "picardy";
    public bool Mirror = true;
}

public struct MapFeature
{
    /// <summary>Resolved def id of the thing to place, or -1 for forest blobs.</summary>
    public int DefId;
    public byte Kind;     // 0 ore, 1 berries, 2 forestBlob, 3 railJunction, 4 oilSeep, 5 cattle, 6 deer
    public int Count;
    public int MinR;
    public int MaxR;
    public int Tiles;
    public byte Placement; // 0 annulus, 1 centerBand, 2 midRing
    public bool Mirror;
}
