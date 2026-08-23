namespace Entrenched.Sim;

/// <summary>What an entity fundamentally is. Derived from its def; drives which systems touch it.</summary>
public enum EntityKind : byte
{
    Unit = 0,
    Building = 1,
    Projectile = 2,
    ResourceNode = 3,
    GasCloud = 4,
    Prop = 5,
}

/// <summary>
/// How an entity traverses the grid. Foot crosses everything slowly; Wheeled is stopped by
/// earthworks and rough ground; Tracked crosses wire and trenches by crushing them.
/// </summary>
public enum MoveDomain : byte
{
    Foot = 0,
    Wheeled = 1,
    Tracked = 2,
    /// <summary>Buildings, nodes and clouds — never pathed.</summary>
    Static = 3,
}

/// <summary>
/// The closed armor-class list (DESIGN 8.2). AoE2 semantics exactly: an attack class only
/// counts if it appears in BOTH the attacker's attack table and the defender's armor table.
/// The order here is the wire order and the data-file order; adding a class is a StateVersion bump.
/// </summary>
public enum ArmorClass : byte
{
    Ballistic = 0,
    Blast = 1,
    Personnel = 2,
    Shock = 3,
    Cavalry = 4,
    Motor = 5,
    Tank = 6,
    WeaponTeam = 7,
    Artillery = 8,
    Building = 9,
    Fortification = 10,
    Unique = 11,
}

public static class ArmorClasses
{
    public const int Count = 12;

    /// <summary>Canonical names, in enum order. The loader validates data/armor_classes.json against this.</summary>
    public static readonly string[] Names =
    {
        "Ballistic", "Blast", "Personnel", "Shock", "Cavalry", "Motor",
        "Tank", "WeaponTeam", "Artillery", "Building", "Fortification", "Unique",
    };

    public static int IndexOf(string name)
    {
        for (int i = 0; i < Names.Length; i++)
            if (string.Equals(Names[i], name, System.StringComparison.Ordinal)) return i;
        return -1;
    }
}

/// <summary>AoE2's four stances, unchanged.</summary>
public enum Stance : byte
{
    Aggressive = 0,
    Defensive = 1,
    StandGround = 2,
    NoAttack = 3,
}

public enum Formation : byte
{
    Line = 0,
    Box = 1,
    /// <summary>Wide spacing: the anti-artillery tool (DESIGN 8.6).</summary>
    Staggered = 2,
    Column = 3,
}

/// <summary>What a MoveState is trying to achieve. Drives arrival behavior and re-acquisition.</summary>
public enum MoveKind : byte
{
    None = 0,
    Move = 1,
    AttackMove = 2,
    Follow = 3,
    /// <summary>Approach a target in order to attack it.</summary>
    Engage = 4,
    BuildAt = 5,
    GatherAt = 6,
    ReturnResource = 7,
    GarrisonInto = 8,
    Repair = 9,
    Heal = 10,
    Patrol = 11,
    Trade = 12,
}

public enum PathOutcome : byte
{
    None = 0,
    Success = 1,
    /// <summary>Budget ran out or the goal is unreachable: walk as close as possible (AoE2 behavior).</summary>
    Partial = 2,
    Failed = 3,
}

/// <summary>Suppression state, with hysteresis between bands (M4-T4).</summary>
public enum SuppressionState : byte
{
    Calm = 0,
    Suppressed = 1,
    Pinned = 2,
}

public enum DigState : byte
{
    None = 0,
    Digging = 1,
    DugIn = 2,
    Undigging = 3,
}

/// <summary>Deployable weapon teams: the AoE2 trebuchet pack/unpack pattern.</summary>
public enum DeployState : byte
{
    Packed = 0,
    Deploying = 1,
    Deployed = 2,
    Packing = 3,
}

public enum ProjectileKind : byte
{
    Bullet = 0,
    /// <summary>A bullet that always lands a suppression pulse, damage roll notwithstanding.</summary>
    MgBurst = 1,
    Shell = 2,
    Smoke = 3,
    GasShell = 4,
}

/// <summary>Selected ammunition; gated by techs (M5).</summary>
public enum AmmoMode : byte
{
    Standard = 0,
    Gas = 1,
    Smoke = 2,
}

public enum GatherKind : byte
{
    None = 0,
    Food = 1,
    Wood = 2,
    Steel = 3,
    Fuel = 4,
}

public enum ResourceNodeKind : byte
{
    None = 0,
    Berries = 1,
    Tree = 2,
    OreField = 3,
    OilSeep = 4,
    Farm = 5,
    Cattle = 6,
    Deer = 7,
}

/// <summary>Player-scoped boolean unlocks written by tech effects and read through EffStats.</summary>
public enum PlayerFlag : byte
{
    GasMasks = 0,
    GasShells = 1,
    SmokeShells = 2,
    FireDirection = 3,
    EntrenchingTools = 4,
    LogisticsGuilds = 5,
    Ballistics2 = 6,
    Count = 7,
}

public enum VictoryKind : byte
{
    None = 0,
    Conquest = 1,
    Monument = 2,
    SupplyControl = 3,
}

/// <summary>Scripted objectives an AI player can be pushed into by campaign triggers (M9/M10).</summary>
public enum AiMode : byte
{
    Normal = 0,
    Passive = 1,
    DefendZone = 2,
    TimedWaves = 3,
    HuntPlayer = 4,
    Escort = 5,
}

public enum AiDifficulty : byte
{
    Sergeant = 0,
    Lieutenant = 1,
    Captain = 2,
    General = 3,
    /// <summary>General plus an honestly-labeled income multiplier. The only level that touches economy.</summary>
    Marshal = 4,
}
