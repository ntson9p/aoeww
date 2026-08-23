using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// The entire simulation. If it is not in here, it does not survive a save, does not
/// participate in the hash, and must not influence a later tick. Systems are stateless
/// static classes precisely so that this is the only place state can hide.
/// </summary>
public sealed class SimState
{
    // ------------------------------------------------------------------ core ---

    public int Tick;

    /// <summary>The one and only sim RNG. Systems take <c>ref state.Rng</c>.</summary>
    public SimRng Rng;

    public MatchConfig Config = new();

    /// <summary>
    /// Player slots. Index <c>Config.PlayerCount</c> is Gaia (neutral): resource nodes,
    /// Rail Junctions and scenery belong to it, which removes every -1 owner special case.
    /// </summary>
    public Player[] Players = System.Array.Empty<Player>();

    /// <summary>Sparse; null entries are free slots. Iterated in ascending slot order, always.</summary>
    public List<Entity?> Entities = new();

    /// <summary>Freed slots, reused LIFO (pop from the end).</summary>
    public List<int> FreeSlots = new();

    public int NextSpawnId = 1;

    public MapGrid Map = new();

    // ---------------------------------------------------------- serialized subsystems ---

    /// <summary>FIFO of unserved path requests. Serialized: a save must resume the same queue.</summary>
    public List<PathRequest> PathQueue = new();

    /// <summary>Flow field cache. Serialized in full — see DECISIONS.md (a rebuild-on-load would diverge).</summary>
    public FlowFieldCache FlowCache = new();

    public MarketState Market = new();

    public VictoryState Victory = new();

    /// <summary>AI brains — part of the state so save/load and lockstep are automatic (M7-T1).</summary>
    public AiPlayerState[] AiStates = System.Array.Empty<AiPlayerState>();

    /// <summary>Per-minute samples for post-match graphs and the balance harness.</summary>
    public List<StatSample> Stats = new();

    /// <summary>Scenario tag to entity list (M9). Serialized so triggers survive a save.</summary>
    public TagMap Tags = new();

    /// <summary>Trigger runtime state (M9). Empty in a skirmish.</summary>
    public List<TriggerRuntime> Triggers = new();

    /// <summary>Scenario countdown timers keyed by id (M9 StartCountdown / CountdownExpired).</summary>
    public List<ScenarioCountdown> Countdowns = new();

    // ---------------------------------------------------- volatile (NOT serialized) ---

    /// <summary>
    /// Write-only presentation channel. Cleared every tick, never serialized, never hashed,
    /// never read by sim code. A system reading Events is a determinism review flag.
    /// </summary>
    public SimEvents Events = new();

    /// <summary>Rebuilt from scratch every tick in slot order; pure derived data.</summary>
    public SpatialIndex Spatial = new();

    /// <summary>
    /// The authoritative command list for the tick currently executing. Filled from the
    /// pending queue, then appended to by the AI, then consumed by CommandExecutor.
    /// Transient within one tick, so not serialized.
    /// </summary>
    public List<Command> TickCommands = new();

    /// <summary>Reusable scratch buffers. Cleared at every system entry; content never crosses ticks.</summary>
    public SimScratch Scratch = new();

    /// <summary>A* working memory. Version-stamped, so nothing survives a search. Not serialized.</summary>
    public PathScratch PathScratch = new();

    /// <summary>Dijkstra flood working memory for flow-field builds. Not serialized.</summary>
    public FlowWork FlowScratch = new();

    /// <summary>
    /// Immutable scenario definition (M9). Like GameData it is an INPUT: the host attaches it
    /// after constructing or loading a Sim, and the sim only ever mutates the Triggers runtime
    /// list. Not serialized — its checksum travels in MatchConfig instead.
    /// </summary>
    public Scenario? Scenario;

    // ------------------------------------------------------------- accessors ---

    public int GaiaPlayerIndex => Config.PlayerCount;

    public int EntityCount => Entities.Count;

    public Entity? EntityAt(int slot)
    {
        if (slot < 0 || slot >= Entities.Count) return null;
        return Entities[slot];
    }

    public bool TryGet(EntityId id, out Entity entity)
    {
        entity = null!;
        if (id.Slot < 0 || id.Slot >= Entities.Count) return false;
        Entity? e = Entities[id.Slot];
        if (e == null) return false;
        if (e.Id.Spawn != id.Spawn) return false;
        entity = e;
        return true;
    }

    /// <summary>Resolves an id to a living, non-destroyed entity. The standard command-time check.</summary>
    public bool TryGetAlive(EntityId id, out Entity entity)
    {
        if (!TryGet(id, out entity)) return false;
        if (!entity.IsAlive) { entity = null!; return false; }
        return true;
    }

    public Player PlayerOf(Entity e) => Players[e.PlayerId];

    public bool IsEnemy(int playerA, int playerB)
    {
        if (playerA == playerB) return false;
        if (playerA < 0 || playerB < 0 || playerA >= Players.Length || playerB >= Players.Length) return false;
        if (playerA == GaiaPlayerIndex || playerB == GaiaPlayerIndex) return false;
        return Players[playerA].Team != Players[playerB].Team;
    }

    public bool IsAllyOrSelf(int playerA, int playerB)
    {
        if (playerA == playerB) return true;
        if (playerA < 0 || playerB < 0 || playerA >= Players.Length || playerB >= Players.Length) return false;
        if (playerA == GaiaPlayerIndex || playerB == GaiaPlayerIndex) return false;
        return Players[playerA].Team == Players[playerB].Team;
    }

    // -------------------------------------------------------------- lifecycle ---

    /// <summary>
    /// Creates an entity. Slot reuse is LIFO from <see cref="FreeSlots"/>; the spawn counter
    /// makes any surviving reference to the old occupant detectably stale.
    /// </summary>
    public EntityId SpawnEntity(int defId, int playerId, FixVec2 pos)
    {
        int slot;
        if (FreeSlots.Count > 0)
        {
            slot = FreeSlots[FreeSlots.Count - 1];
            FreeSlots.RemoveAt(FreeSlots.Count - 1);
        }
        else
        {
            if (Entities.Count >= SimConstants.MAX_ENTITIES) return EntityId.None;
            slot = Entities.Count;
            Entities.Add(null);
        }

        Entity e = new Entity();
        e.Id = new EntityId(slot, NextSpawnId++);
        e.PlayerId = playerId;
        e.DefId = defId;
        e.Pos = pos;
        e.Facing = FixVec2.UnitX;
        e.GarrisonedIn = EntityId.None;
        e.SpawnTick = Tick;
        Entities[slot] = e;
        return e.Id;
    }

    /// <summary>The removal primitive. Death POLICY (garrison, footprints, events) lives in DeathSystem.</summary>
    public void DestroyEntity(int slot)
    {
        if (slot < 0 || slot >= Entities.Count) return;
        if (Entities[slot] == null) return;
        Entities[slot] = null;
        FreeSlots.Add(slot);
    }

    /// <summary>Deterministic ordering helper: FreeSlots must be sorted after deserialization.</summary>
    public void NormalizeFreeSlots()
    {
        FreeSlots.Sort();
    }
}

/// <summary>Pooled scratch buffers. Cleared at entry by every system that borrows one.</summary>
public sealed class SimScratch
{
    public readonly List<int> Tiles = new();
    public readonly List<int> Tiles2 = new();
    public readonly List<int> Slots = new();
    public readonly List<int> Slots2 = new();
    public readonly List<EntityId> Ids = new();
    public readonly List<FixVec2> Points = new();
    public readonly List<long> Keys = new();

    // Order-issuing scratch (MoveOrders). Cleared at entry; never crosses a tick.
    public readonly List<int> MoveSubgroup = new();
    public readonly List<FixVec2> MoveOffsets = new();
    public readonly List<int> MoveAssign = new();
    public readonly List<int> OrderUnits = new();

    // Combat scratch: attack tables assembled per shot. Cleared by the writer, never read stale.
    public readonly int[] AttackScratch = new int[ArmorClasses.Count];
    public readonly int[] AttackScratch2 = new int[ArmorClasses.Count];
    public readonly int[] CostScratch = new int[SimConstants.RES_COUNT];
    public readonly int[] CostScratch2 = new int[SimConstants.RES_COUNT];
}
