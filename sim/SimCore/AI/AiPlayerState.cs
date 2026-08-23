using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>What a squad is currently doing (M7-T4).</summary>
public enum SquadState : byte
{
    Forming = 0,
    Staging = 1,
    Advancing = 2,
    Engaging = 3,
    Retreating = 4,
}

/// <summary>The strategic posture the utility layer selected (M7-T3).</summary>
public enum AiPosture : byte
{
    Boom = 0,
    Pressure = 1,
    AllIn = 2,
    Defend = 3,
    Tech = 4,
}

public sealed class AiSquad
{
    public int Id;
    public List<EntityId> Members = new();
    public SquadState State;
    public FixVec2 Objective;
    public FixVec2 StagingPoint;
    public bool IsRaid;
    /// <summary>Last objective an order was issued for, so identical orders are not re-sent every think.</summary>
    public FixVec2 LastIssuedObjective;
    public bool HasIssuedOrder;
    public int LastOrderTick;
}

/// <summary>A remembered enemy building. Memory decays; the AI never reads unseen state.</summary>
public struct AiMemoryEntry
{
    public int DefId;
    public int Tile;
    public int LastSeenTick;
    public int OwnerPlayer;
}

/// <summary>
/// The AI brain for one player. It is part of <see cref="SimState"/> and therefore serialized:
/// an AI that caches anything outside this object breaks save/load subtly (M7 pitfall 3).
/// </summary>
public sealed class AiPlayerState
{
    public int PlayerId;
    public bool Active;

    // ---- build order ----------------------------------------------------------
    /// <summary>Program counter into the faction's opening book.</summary>
    public int OpeningIndex;
    public bool OpeningExhausted;

    // ---- strategy -------------------------------------------------------------
    public AiPosture Strategy;
    public int StrategyHoldThinks;
    public int[] StrategyScore = new int[5];

    // ---- economy --------------------------------------------------------------
    /// <summary>Desired worker allocation per resource, recomputed each think.</summary>
    public int[] DesiredWorkers = new int[SimConstants.RES_COUNT];

    // ---- military -------------------------------------------------------------
    public List<AiSquad> Squads = new();
    public int NextSquadId = 1;
    public int LastAttackTick = -1;

    /// <summary>Desired army composition, def id to wanted count (parallel lists: no dictionaries in state).</summary>
    public List<int> DesiredDefIds = new();
    public List<int> DesiredCounts = new();

    // ---- perception -----------------------------------------------------------
    public List<AiMemoryEntry> KnownEnemyBuildings = new();
    /// <summary>Last-seen enemy unit counts by def id, with a decay tick.</summary>
    public List<int> SeenEnemyDefIds = new();
    public List<int> SeenEnemyCounts = new();
    public List<int> SeenEnemyTicks = new();

    /// <summary>Coarse threat map, one cell per <see cref="SimConstants.AI_THREAT_CELL"/> tiles square.</summary>
    public int[] ThreatMap = System.Array.Empty<int>();
    public int ThreatW;
    public int ThreatH;

    // ---- scouting -------------------------------------------------------------
    public EntityId Scout;
    public int ScoutWaypointIndex;
    public List<FixVec2> ScoutWaypoints = new();

    // ---- staging analysis (computed once at match start, then serialized) -------
    public List<FixVec2> StagingPoints = new();

    // ---- pacing ---------------------------------------------------------------
    public int MicroActionsThisSecond;
    public int LastThinkTick = -1;

    public void AllocateThreatMap(int mapW, int mapH)
    {
        ThreatW = (mapW + SimConstants.AI_THREAT_CELL - 1) / SimConstants.AI_THREAT_CELL;
        ThreatH = (mapH + SimConstants.AI_THREAT_CELL - 1) / SimConstants.AI_THREAT_CELL;
        ThreatMap = new int[ThreatW * ThreatH];
    }
}
