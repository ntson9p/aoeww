namespace Entrenched.Sim;

/// <summary>
/// One simulated thing. Deliberately NOT an ECS: a class with nullable plain sub-state objects,
/// each owned by the milestone that introduced it. Field declaration order below IS the
/// serialization order (Serialize/StateSerializer.cs); appending a field means bumping
/// <see cref="SimInfo.StateVersion"/>.
/// </summary>
public sealed class Entity
{
    public EntityId Id;

    /// <summary>
    /// Owning player index. Neutral things (resource nodes, Rail Junctions, scenery) belong to
    /// Gaia, which is a REAL player at index <c>SimState.GaiaPlayerIndex</c> rather than an
    /// owner id of -1 — that removes every negative-owner special case from the systems.
    /// </summary>
    public int PlayerId;

    public int DefId;

    public FixVec2 Pos;

    /// <summary>Always normalized (or the fallback axis) after spawn — MG, pillbox and trench arcs depend on it.</summary>
    public FixVec2 Facing;

    public int Hp;

    public Stance Stance;

    /// <summary>Tick this entity was created. Used for age-based rules and debug dumps only.</summary>
    public int SpawnTick;

    /// <summary>Marked by DeathSystem/effects; the entity is removed at the end of the death phase.</summary>
    public bool PendingDestroy;

    /// <summary>The building or trench segment this unit is inside, or None.</summary>
    public EntityId GarrisonedIn;

    // ---- sub-states: null until the owning system needs them -------------------

    public MoveState? Move;              // M3
    public CombatState? Combat;          // M4
    public GarrisonState? Garrison;      // M4 (buildings and trench segments)
    public ProjectileState? Projectile;  // M4
    public GasState? Gas;                // M4
    public EconState? Econ;              // M5 (gatherers, builders, repairers)
    public BuildingState? Building;      // M5
    public ProductionState? Production;  // M5
    public NodeState? Node;              // M5 (resource nodes and farms)
    public CaptureState? Capture;        // M5 (Rail Junctions)
    public TradeState? Trade;            // M5 (supply trucks)

    public bool IsAlive => !PendingDestroy && Hp > 0;
}
