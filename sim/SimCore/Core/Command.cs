namespace Entrenched.Sim;

/// <summary>
/// The complete command set. Values are a WIRE CONTRACT: append only, never renumber.
/// Replays and network bundles both use these bytes.
/// </summary>
public enum CommandType : byte
{
    DebugSpawn = 1,
    Delete = 2,
    Move = 3,
    AttackTarget = 4,
    AttackGround = 5,
    Stop = 6,
    Train = 7,
    CancelQueue = 8,
    Build = 9,
    Gather = 10,
    Research = 11,
    SetRally = 12,
    SetStance = 13,
    SetFormation = 14,
    Garrison = 15,
    Ungarrison = 16,
    Ability = 17,
    Tribute = 18,
    Market = 19,
    DigIn = 20,
    SetTrenchFacing = 21,
    Resign = 22,
}

/// <summary>Which flavour of move a <see cref="MoveCommand"/> is. Kept inside Move so the type enum stays frozen.</summary>
public enum MoveOrderKind : byte
{
    Move = 0,
    AttackMove = 1,
    Patrol = 2,
}

/// <summary>Abilities are data-light and dispatched by id, so adding one is not a wire change.</summary>
public enum AbilityId : byte
{
    None = 0,
    WhistleCharge = 1,
    ReconFlight = 2,
    Deploy = 3,
    Pack = 4,
    CutWire = 5,
    SetAmmoStandard = 6,
    SetAmmoGas = 7,
    SetAmmoSmoke = 8,
    Repair = 9,
    Heal = 10,
}

/// <summary>
/// The only input the simulation accepts. AI players, network peers, the UI, replay playback
/// and campaign triggers all speak Command; if a feature seems to need another input channel,
/// the design is wrong.
///
/// <see cref="PlayerId"/> is stamped by the authority (the local session, or the M8 host relay)
/// and is never trusted from a remote payload.
/// </summary>
public abstract class Command
{
    public int PlayerId;

    public abstract CommandType Type { get; }
}

/// <summary>Base for the very common "do X with this selection" shape.</summary>
public abstract class UnitsCommand : Command
{
    /// <summary>Capped at <see cref="SimConstants.MAX_SELECTION"/> by the serializer.</summary>
    public EntityId[] Units = System.Array.Empty<EntityId>();
}

// =================================================================================================

/// <summary>Dev/test only: gated behind <c>MatchConfig.DevCheats</c>. TestWorld spawns through this.</summary>
public sealed class DebugSpawnCommand : Command
{
    public override CommandType Type => CommandType.DebugSpawn;
    public int DefId;
    public int TargetPlayer;
    public FixVec2 Pos;
    public int Count = 1;
    public FixVec2 Facing = FixVec2.UnitX;
}

public sealed class DeleteCommand : UnitsCommand
{
    public override CommandType Type => CommandType.Delete;
}

public sealed class MoveCommand : UnitsCommand
{
    public override CommandType Type => CommandType.Move;
    public FixVec2 Target;
    public MoveOrderKind Kind;
    public Formation Formation;
    /// <summary>Shift-queued orders append instead of replacing (AoE2 contract).</summary>
    public bool Queued;
}

public sealed class AttackTargetCommand : UnitsCommand
{
    public override CommandType Type => CommandType.AttackTarget;
    public EntityId Target;
    public bool Queued;
}

public sealed class AttackGroundCommand : UnitsCommand
{
    public override CommandType Type => CommandType.AttackGround;
    public FixVec2 Target;
    public bool Queued;
}

public sealed class StopCommand : UnitsCommand
{
    public override CommandType Type => CommandType.Stop;
}

public sealed class TrainCommand : Command
{
    public override CommandType Type => CommandType.Train;
    public EntityId Building;
    public int DefId;
    public int Count = 1;
}

public sealed class CancelQueueCommand : Command
{
    public override CommandType Type => CommandType.CancelQueue;
    public EntityId Building;
    /// <summary>-1 cancels the last entry (AoE2's shift-click-the-front behavior lands elsewhere).</summary>
    public int Index = -1;
}

public sealed class BuildCommand : UnitsCommand
{
    public override CommandType Type => CommandType.Build;
    public int DefId;
    public int TileX;
    public int TileY;
    /// <summary>Trench segments: 0=+Y, 1=+X, 2=-Y, 3=-X front facing, chosen by the drag direction.</summary>
    public byte Facing4;
    public bool Queued;
}

public sealed class GatherCommand : UnitsCommand
{
    public override CommandType Type => CommandType.Gather;
    public EntityId Node;
    public bool Queued;
}

public sealed class ResearchCommand : Command
{
    public override CommandType Type => CommandType.Research;
    public EntityId Building;
    public int TechId;
}

public sealed class SetRallyCommand : UnitsCommand
{
    public override CommandType Type => CommandType.SetRally;
    public FixVec2 Point;
    public EntityId Target;
}

public sealed class SetStanceCommand : UnitsCommand
{
    public override CommandType Type => CommandType.SetStance;
    public Stance Stance;
}

public sealed class SetFormationCommand : UnitsCommand
{
    public override CommandType Type => CommandType.SetFormation;
    public Formation Formation;
}

public sealed class GarrisonCommand : UnitsCommand
{
    public override CommandType Type => CommandType.Garrison;
    public EntityId Target;
}

public sealed class UngarrisonCommand : UnitsCommand
{
    public override CommandType Type => CommandType.Ungarrison;
}

public sealed class AbilityCommand : UnitsCommand
{
    public override CommandType Type => CommandType.Ability;
    public AbilityId Ability;
    public FixVec2 Point;
    public EntityId Target;
}

public sealed class TributeCommand : Command
{
    public override CommandType Type => CommandType.Tribute;
    public int ToPlayer;
    public int Resource;
    public int Amount;
}

public sealed class MarketCommand : Command
{
    public override CommandType Type => CommandType.Market;
    public EntityId Exchange;
    public int Resource;
    /// <summary>True buys the resource with Steel; false sells it for Steel.</summary>
    public bool Buy;
    public int Lots = 1;
}

public sealed class DigInCommand : UnitsCommand
{
    public override CommandType Type => CommandType.DigIn;
    /// <summary>False orders the un-dig channel.</summary>
    public bool DigIn = true;
}

public sealed class SetTrenchFacingCommand : UnitsCommand
{
    public override CommandType Type => CommandType.SetTrenchFacing;
    public byte Facing4;
}

public sealed class ResignCommand : Command
{
    public override CommandType Type => CommandType.Resign;
}
