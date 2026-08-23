using System.Collections.Generic;

namespace Entrenched.Sim;

// =============================================================================================
// Entity sub-states. One file so the serialization contract is readable in one screen.
// EVERY field here is serialized (Serialize/StateSerializer.cs) in declaration order.
// Nothing that is not serialized may influence a later tick — that is the save/load law.
// =============================================================================================

/// <summary>M3 — path following. Waypoints are tile centers produced by the smoother.</summary>
public sealed class MoveState
{
    public List<FixVec2> Waypoints = new();
    public int WaypointIdx;

    public FixVec2 FinalGoal;
    public MoveKind Kind;

    /// <summary>Map version the current path was computed against; a mismatch triggers a lazy revalidation.</summary>
    public int PathMapVersion;

    public int StuckTicks;
    public int RepathCooldown;
    public int RepathAttempts;

    /// <summary>Distance to the current waypoint when the stuck window opened.</summary>
    public Fix64 StuckReferenceDist;

    public EntityId FollowTarget;
    public FixVec2 FormationOffset;

    /// <summary>-1 means waypoint mode; otherwise the id of the cached flow field last followed (M3-T7).</summary>
    public int FlowFieldId = -1;

    /// <summary>True for army-scale moves: the unit steers by flow field rather than by waypoints.</summary>
    public bool UseFlow;

    /// <summary>Formation-keeping speed cap (the slowest member's speed). Zero means uncapped.</summary>
    public Fix64 GroupSpeedCap;

    /// <summary>Set while a path request is queued and unserved. The unit stands still, deterministically.</summary>
    public bool WaitingForPath;

    /// <summary>True on the tick the unit actually translated — soft collision reads this (M3-T5).</summary>
    public bool MovedThisTick;

    /// <summary>Patrol support: the other end of the beat.</summary>
    public FixVec2 PatrolAnchor;
    public bool PatrolReturning;

    /// <summary>Where a Defensive-stance unit leashes back to.</summary>
    public FixVec2 LeashAnchor;

    public void Clear()
    {
        Waypoints.Clear();
        WaypointIdx = 0;
        Kind = MoveKind.None;
        FollowTarget = EntityId.None;
        FlowFieldId = -1;
        UseFlow = false;
        GroupSpeedCap = Fix64.Zero;
        WaitingForPath = false;
        StuckTicks = 0;
        RepathAttempts = 0;
        FormationOffset = FixVec2.Zero;
    }

    public bool HasPath => WaypointIdx < Waypoints.Count;
    public bool IsMoving => Kind != MoveKind.None;
}

/// <summary>M4 — everything about shooting and being shot at.</summary>
public sealed class CombatState
{
    public EntityId Target;
    public FixVec2 GroundTarget;
    public bool HasGroundTarget;

    /// <summary>A manual order outranks autoscan until it becomes invalid.</summary>
    public bool TargetIsManual;

    public int WindupLeft;
    public int CooldownLeft;

    public AmmoMode AmmoMode;

    public int Suppression;
    public SuppressionState SuppState;

    /// <summary>Position (not a reference) of whatever last suppressed this unit — a dead suppressor is still a place.</summary>
    public FixVec2 LastSuppressorPos;
    public int LastSuppressedTick;

    public DigState DigState;
    public int DigProgress;

    public DeployState DeployState;
    public int DeployProgress;

    /// <summary>Whistle Charge (Officer active): ticks of suppression immunity remaining, and the cooldown.</summary>
    public int ChargeTicksLeft;
    public int ChargeCooldown;

    /// <summary>Gas pulse pacing, so overlapping clouds cannot stack their damage.</summary>
    public int LastGasTick;
    public int LastGasDamageTick;

    /// <summary>Trench segments only: 0=+Y, 1=+X, 2=-Y, 3=-X front facing, set at build time.</summary>
    public byte Facing4;
    public int FacingChangeProgress;

    /// <summary>Trench segments only: who is standing on an empty enemy segment, and for how long.</summary>
    public int CaptureCandidate = -1;
    public int CaptureProgress;
}

/// <summary>M4 — a projectile in flight. Projectiles are entities because they mutate sim state.</summary>
public sealed class ProjectileState
{
    public FixVec2 Vel;
    public FixVec2 AimPoint;
    public EntityId IntendedTarget;
    public EntityId Shooter;
    public ProjectileKind Kind;

    /// <summary>Damage table snapshot taken at fire time, so tech changes mid-flight cannot rewrite history.</summary>
    public int[] Attack = new int[ArmorClasses.Count];

    public int ElevationAtFire;
    public int LifetimeTicks;
    public bool WillMiss;
}

/// <summary>M4 — occupants of a building or trench segment.</summary>
public sealed class GarrisonState
{
    public List<EntityId> Occupants = new();
    public int Capacity;

    /// <summary>Enclosed buildings kill their garrison when destroyed (AoE2). Trenches eject theirs.</summary>
    public bool Enclosed;

    public FixVec2 EjectPoint;
    public bool HasEjectPoint;
}

/// <summary>M4 — a static gas or smoke cloud. No wind drift (DESIGN 8.5, decided and logged).</summary>
public sealed class GasState
{
    public Fix64 Radius;
    public int TtlTicks;
    public bool IsSmoke;
    public int OwnerPlayer;
    /// <summary>Tiles this cloud stamped into MapGrid.SmokeCount, so expiry can decrement exactly the same set.</summary>
    public List<int> StampedTiles = new();
}

/// <summary>M5 — gathering, building and repairing: everything a Laborer or Engineer does.</summary>
public sealed class EconState
{
    public GatherKind GatherKind;
    public EntityId TargetNode;
    public Fix64 Carried;
    public int CarryCap;
    public EntityId DropOff;

    /// <summary>Construction/repair target the unit is channelling into.</summary>
    public EntityId WorkTarget;
    public bool Repairing;

    /// <summary>Carried resource index, so a Laborer switching kinds banks what it already holds.</summary>
    public int CarriedResource = -1;

    /// <summary>Idle tracking for the UI idle-Laborer button and the AI's re-tasking pass.</summary>
    public int IdleTicks;

    /// <summary>Engineer wire-cutting channel: ticks spent, and the tile being cut (-1 when idle).</summary>
    public int WireCutProgress;
    public int WireCutTile = -1;
}

/// <summary>M5 — construction progress and footprint bookkeeping.</summary>
public sealed class BuildingState
{
    public int BuildProgressTicks;
    public int BuildTotalTicks;
    public bool Complete;

    public int FootprintW = 1;
    public int FootprintH = 1;
    /// <summary>Top-left tile of the stamped footprint.</summary>
    public int OriginX;
    public int OriginY;

    /// <summary>Builders channelling this tick; the n-builder rate is computed from the count.</summary>
    public int BuildersThisTick;

    /// <summary>Fractional construction progress, floor-credited into BuildProgressTicks.</summary>
    public Fix64 BuildAccumulator;

    /// <summary>Resources already sunk, for the cancel-refund policy.</summary>
    public int[] PaidCost = new int[SimConstants.RES_COUNT];

    /// <summary>Trench segments only: the drag-line group this segment belongs to (presentation grouping).</summary>
    public int TrenchLineId = -1;
}

/// <summary>M5 — training and research queue. Research shares the queue slots (AoE2 behavior).</summary>
public sealed class ProductionState
{
    /// <summary>Def ids for units; tech ids offset by <see cref="TECH_ID_BASE"/>.</summary>
    public List<int> Queue = new();
    public int ProgressTicks;

    public FixVec2 Rally;
    public bool HasRally;
    public EntityId RallyTarget;

    /// <summary>Queue entries at or above this value are techs, not units.</summary>
    public const int TECH_ID_BASE = 1 << 20;

    /// <summary>Set when a finished unit cannot spawn because the player is at population cap.</summary>
    public bool HousedWaiting;
}

/// <summary>M5 — a resource node (or a farm, which is a node with a building shell).</summary>
public sealed class NodeState
{
    public ResourceNodeKind Kind;
    public int Resource;
    public int Remaining;
    public bool AutoReseed = true;

    /// <summary>Cattle convert to whoever stands closest, AoE2 sheep style.</summary>
    public bool Herdable;

    /// <summary>Gatherers currently assigned; used only for UI and AI hints, never for ordering.</summary>
    public int WorkerCount;
}

/// <summary>M5 — Rail Junction capture progress.</summary>
public sealed class CaptureState
{
    /// <summary>Player currently making progress, or -1 when neutral/contested.</summary>
    public int OwnerCandidate = -1;
    public int Progress;

    /// <summary>Set on the tick a junction changed hands; presentation reads it through events.</summary>
    public bool Contested;

    /// <summary>Fractional Steel accumulator for the trickle (floor-credited, never rounded).</summary>
    public Fix64 TrickleAccumulator;
}

/// <summary>M5 — supply truck trade route.</summary>
public sealed class TradeState
{
    public EntityId HomeExchange;
    public EntityId RemoteExchange;
    public bool Outbound = true;
    public Fix64 RouteDistanceTiles;
}
