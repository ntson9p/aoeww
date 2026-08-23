using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// Stat slots addressable by tech and faction effects. The index space is fixed and
/// serialized, so inserting a slot in the middle is a StateVersion bump.
/// </summary>
public static class StatSlot
{
    /// <summary>Attack values, one per armor class: slots 0..11.</summary>
    public const int AttackBase = 0;
    /// <summary>Armor values, one per armor class: slots 12..23.</summary>
    public const int ArmorBase = ArmorClasses.Count;

    public const int MaxHp = ArmorClasses.Count * 2;      // 24
    public const int Range = MaxHp + 1;                   // 25
    public const int MinRange = MaxHp + 2;                // 26
    public const int Los = MaxHp + 3;                     // 27
    public const int Accuracy = MaxHp + 4;                // 28
    public const int CooldownTicks = MaxHp + 5;           // 29
    public const int PopCost = MaxHp + 6;                 // 30
    /// <summary>Shifts the phase a def unlocks at. Negative makes it available EARLIER.</summary>
    public const int Phase = MaxHp + 7;                   // 31
    public const int Count = MaxHp + 8;                   // 32

    public static int Attack(int armorClass) => AttackBase + armorClass;
    public static int Armor(int armorClass) => ArmorBase + armorClass;
}

/// <summary>Fixed-point multiplier slots (applied as a ratio against 1.0).</summary>
public static class RateSlot
{
    public const int Speed = 0;
    public const int WorkRate = 1;
    public const int TrainSpeed = 2;
    public const int BuildSpeed = 3;
    public const int ResearchSpeed = 4;
    public const int CostMultiplier = 5;
    public const int Count = 6;
}

/// <summary>
/// The dense modifier tables techs and faction bonuses write into, and
/// <see cref="EffStats"/> reads. Selectors are resolved to def-id lists at LOAD time —
/// no string matching ever happens during a tick.
/// </summary>
public sealed class PlayerModifiers
{
    public readonly int DefCount;

    /// <summary>Flattened [defId * StatSlot.Count + slot] additive deltas.</summary>
    public int[] StatDelta;

    /// <summary>Flattened [defId * RateSlot.Count + slot] multipliers, 1.0 by default.</summary>
    public Fix64[] RateMul;

    /// <summary>Player-scoped booleans (gas masks, fire direction, ...).</summary>
    public bool[] Flags;

    /// <summary>Techs already researched (index = techId).</summary>
    public bool[] TechDone;

    /// <summary>Techs currently blocked for this player (faction tech-tree prunes, LockTech effect).</summary>
    public bool[] TechLocked;

    /// <summary>Defs this player may ever build/train (faction prunes remove entries).</summary>
    public bool[] DefAllowed;

    /// <summary>
    /// Per-tech phase shift, negative for earlier. Techs need their own table because they are
    /// not defs and so have no StatSlot row (Germany's early Gas Shells is the reason this exists).
    /// </summary>
    public int[] TechPhaseDelta;

    public PlayerModifiers(int defCount, int techCount)
    {
        DefCount = defCount;
        StatDelta = new int[defCount * StatSlot.Count];
        RateMul = new Fix64[defCount * RateSlot.Count];
        for (int i = 0; i < RateMul.Length; i++) RateMul[i] = Fix64.One;
        Flags = new bool[(int)PlayerFlag.Count];
        TechDone = new bool[techCount];
        TechLocked = new bool[techCount];
        DefAllowed = new bool[defCount];
        for (int i = 0; i < defCount; i++) DefAllowed[i] = true;
        TechPhaseDelta = new int[techCount];
    }

    public int GetStat(int defId, int slot) => StatDelta[defId * StatSlot.Count + slot];
    public void AddStat(int defId, int slot, int delta) => StatDelta[defId * StatSlot.Count + slot] += delta;

    public Fix64 GetRate(int defId, int slot) => RateMul[defId * RateSlot.Count + slot];
    public void MulRate(int defId, int slot, Fix64 factor)
    {
        int i = defId * RateSlot.Count + slot;
        RateMul[i] = RateMul[i] * factor;
    }

    public bool HasFlag(PlayerFlag f) => Flags[(int)f];
    public void SetFlag(PlayerFlag f, bool v) => Flags[(int)f] = v;
}

/// <summary>One player slot: stockpile, population, vision bitsets, tech state and AI hookup.</summary>
public sealed class Player
{
    public int Index;
    public int FactionId;
    public int Team;

    public bool Alive = true;
    public bool Resigned;
    /// <summary>Set when a network peer dropped: the player is defeated but its units hold position (M8 policy).</summary>
    public bool Dropped;

    /// <summary>Food, Wood, Steel, Fuel — indices are SimConstants.RES_*.</summary>
    public int[] Stock = new int[SimConstants.RES_COUNT];

    /// <summary>Fractional income accumulators (junction trickle, Marshal bonus). Floor-credited, never rounded.</summary>
    public Fix64[] Trickle = new Fix64[SimConstants.RES_COUNT];

    public int PopUsed;
    public int PopCap;
    /// <summary>Population headroom granted by Billets etc., before the match pop cap is applied.</summary>
    public int PopProvided;

    /// <summary>1..4 (Mobilization, Entrenchment, Total War, Breakthrough).</summary>
    public int Phase = 1;

    /// <summary>Set while the HQ is researching a phase-up: the AoE2 vulnerability window.</summary>
    public bool AdvancingPhase;

    // ---- vision (M3-T2): one bit per tile ------------------------------------
    public ulong[] Visible = System.Array.Empty<ulong>();
    public ulong[] Explored = System.Array.Empty<ulong>();

    // ---- tech / modifiers (M5) -----------------------------------------------
    public PlayerModifiers Mods = null!;

    // ---- AI (M7) --------------------------------------------------------------
    public bool IsAi;
    public AiDifficulty AiDifficulty = AiDifficulty.Captain;
    public AiMode AiMode = AiMode.Normal;

    // ---- running tallies used by victory checks and stats ---------------------
    public int JunctionsHeld;
    public int HqCount;
    public int MilitaryProductionCount;
    public int MilitaryUnitCount;

    /// <summary>Cumulative resources gathered, for the post-match graphs (M6-T7) and balance harness.</summary>
    public int[] TotalGathered = new int[SimConstants.RES_COUNT];
    public int UnitsLost;
    public int UnitsKilled;

    public bool IsAllyOf(Player other) => Team == other.Team;

    public bool CanAfford(int[] cost)
    {
        for (int i = 0; i < SimConstants.RES_COUNT; i++)
            if (Stock[i] < cost[i]) return false;
        return true;
    }

    public void Pay(int[] cost)
    {
        for (int i = 0; i < SimConstants.RES_COUNT; i++) Stock[i] -= cost[i];
    }

    public void Refund(int[] cost, int percent)
    {
        for (int i = 0; i < SimConstants.RES_COUNT; i++) Stock[i] += cost[i] * percent / 100;
    }

    // ---- vision bitset helpers ----------------------------------------------

    public bool IsVisible(int tileIndex)
    {
        int w = tileIndex >> 6;
        if (w < 0 || w >= Visible.Length) return false;
        return (Visible[w] & (1UL << (tileIndex & 63))) != 0;
    }

    public bool IsExplored(int tileIndex)
    {
        int w = tileIndex >> 6;
        if (w < 0 || w >= Explored.Length) return false;
        return (Explored[w] & (1UL << (tileIndex & 63))) != 0;
    }

    public void SetVisible(int tileIndex)
    {
        int w = tileIndex >> 6;
        if (w < 0 || w >= Visible.Length) return;
        ulong bit = 1UL << (tileIndex & 63);
        Visible[w] |= bit;
        Explored[w] |= bit;
    }

    public void AllocateVision(int tileCount)
    {
        int words = (tileCount + 63) / 64;
        Visible = new ulong[words];
        Explored = new ulong[words];
    }

    public void RevealAll()
    {
        for (int i = 0; i < Explored.Length; i++) { Explored[i] = ulong.MaxValue; Visible[i] = ulong.MaxValue; }
    }
}

/// <summary>Per-minute snapshot kept by the sim for post-match graphs and the balance harness.</summary>
public struct StatSample
{
    public int Tick;
    public int PlayerId;
    public int PopUsed;
    public int ArmyValue;
    public int EcoWorkers;
    public int TotalResources;
}

/// <summary>Global market prices, drifting exactly like AoE2's.</summary>
public sealed class MarketState
{
    /// <summary>Steel price per 100-lot for Food, Wood, (Steel unused), Fuel.</summary>
    public int[] Price = new int[SimConstants.RES_COUNT];

    public MarketState()
    {
        for (int i = 0; i < Price.Length; i++) Price[i] = SimConstants.MARKET_PRICE_START;
    }
}

/// <summary>Global victory bookkeeping (countdowns are ticks, never wall clock).</summary>
public sealed class VictoryState
{
    public bool Decided;
    public int WinningTeam = -1;
    public VictoryKind Kind;

    /// <summary>Per-player monument countdowns; -1 when no monument stands.</summary>
    public int[] MonumentCountdown = System.Array.Empty<int>();

    /// <summary>Per-team supply-control countdowns; -1 when the team does not hold the majority.</summary>
    public int[] SupplyCountdown = System.Array.Empty<int>();

    public List<int> DefeatedPlayers = new();
}
