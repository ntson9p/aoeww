using System.Collections.Generic;
using System.IO;

namespace Entrenched.Sim;

/// <summary>
/// The one wire format for commands, shared by replays, network bundles and tests forever.
///
/// Layout: <c>[byte type][int playerId][payload]</c>. PlayerId travels in the payload so that
/// replay files are self-contained; it is still *stamped* by the authority (local session or
/// M8 host) and never trusted from a remote peer's bytes.
///
/// An unknown type byte on read is fatal for the stream: connection-fatal in multiplayer,
/// file-fatal in a replay. Silently skipping would desync everyone downstream.
/// </summary>
public static class CommandSerializer
{
    public static void Write(BinaryWriter w, Command c)
    {
        w.Write((byte)c.Type);
        w.Write(c.PlayerId);

        switch (c.Type)
        {
            case CommandType.DebugSpawn:
            {
                DebugSpawnCommand x = (DebugSpawnCommand)c;
                w.Write(x.DefId);
                w.Write(x.TargetPlayer);
                WriteVec(w, x.Pos);
                w.Write(x.Count);
                WriteVec(w, x.Facing);
                break;
            }
            case CommandType.Delete:
                WriteUnits(w, ((DeleteCommand)c).Units);
                break;

            case CommandType.Move:
            {
                MoveCommand x = (MoveCommand)c;
                WriteUnits(w, x.Units);
                WriteVec(w, x.Target);
                w.Write((byte)x.Kind);
                w.Write((byte)x.Formation);
                w.Write(x.Queued);
                break;
            }
            case CommandType.AttackTarget:
            {
                AttackTargetCommand x = (AttackTargetCommand)c;
                WriteUnits(w, x.Units);
                WriteId(w, x.Target);
                w.Write(x.Queued);
                break;
            }
            case CommandType.AttackGround:
            {
                AttackGroundCommand x = (AttackGroundCommand)c;
                WriteUnits(w, x.Units);
                WriteVec(w, x.Target);
                w.Write(x.Queued);
                break;
            }
            case CommandType.Stop:
                WriteUnits(w, ((StopCommand)c).Units);
                break;

            case CommandType.Train:
            {
                TrainCommand x = (TrainCommand)c;
                WriteId(w, x.Building);
                w.Write(x.DefId);
                w.Write(x.Count);
                break;
            }
            case CommandType.CancelQueue:
            {
                CancelQueueCommand x = (CancelQueueCommand)c;
                WriteId(w, x.Building);
                w.Write(x.Index);
                break;
            }
            case CommandType.Build:
            {
                BuildCommand x = (BuildCommand)c;
                WriteUnits(w, x.Units);
                w.Write(x.DefId);
                w.Write(x.TileX);
                w.Write(x.TileY);
                w.Write(x.Facing4);
                w.Write(x.Queued);
                break;
            }
            case CommandType.Gather:
            {
                GatherCommand x = (GatherCommand)c;
                WriteUnits(w, x.Units);
                WriteId(w, x.Node);
                w.Write(x.Queued);
                break;
            }
            case CommandType.Research:
            {
                ResearchCommand x = (ResearchCommand)c;
                WriteId(w, x.Building);
                w.Write(x.TechId);
                break;
            }
            case CommandType.SetRally:
            {
                SetRallyCommand x = (SetRallyCommand)c;
                WriteUnits(w, x.Units);
                WriteVec(w, x.Point);
                WriteId(w, x.Target);
                break;
            }
            case CommandType.SetStance:
            {
                SetStanceCommand x = (SetStanceCommand)c;
                WriteUnits(w, x.Units);
                w.Write((byte)x.Stance);
                break;
            }
            case CommandType.SetFormation:
            {
                SetFormationCommand x = (SetFormationCommand)c;
                WriteUnits(w, x.Units);
                w.Write((byte)x.Formation);
                break;
            }
            case CommandType.Garrison:
            {
                GarrisonCommand x = (GarrisonCommand)c;
                WriteUnits(w, x.Units);
                WriteId(w, x.Target);
                break;
            }
            case CommandType.Ungarrison:
                WriteUnits(w, ((UngarrisonCommand)c).Units);
                break;

            case CommandType.Ability:
            {
                AbilityCommand x = (AbilityCommand)c;
                WriteUnits(w, x.Units);
                w.Write((byte)x.Ability);
                WriteVec(w, x.Point);
                WriteId(w, x.Target);
                break;
            }
            case CommandType.Tribute:
            {
                TributeCommand x = (TributeCommand)c;
                w.Write(x.ToPlayer);
                w.Write(x.Resource);
                w.Write(x.Amount);
                break;
            }
            case CommandType.Market:
            {
                MarketCommand x = (MarketCommand)c;
                WriteId(w, x.Exchange);
                w.Write(x.Resource);
                w.Write(x.Buy);
                w.Write(x.Lots);
                break;
            }
            case CommandType.DigIn:
            {
                DigInCommand x = (DigInCommand)c;
                WriteUnits(w, x.Units);
                w.Write(x.DigIn);
                break;
            }
            case CommandType.SetTrenchFacing:
            {
                SetTrenchFacingCommand x = (SetTrenchFacingCommand)c;
                WriteUnits(w, x.Units);
                w.Write(x.Facing4);
                break;
            }
            case CommandType.Resign:
                break;
        }
    }

    /// <summary>Returns null on an unknown type byte; the caller must treat that as fatal.</summary>
    public static Command? Read(BinaryReader r)
    {
        byte typeByte = r.ReadByte();
        int playerId = r.ReadInt32();

        switch ((CommandType)typeByte)
        {
            case CommandType.DebugSpawn:
            {
                DebugSpawnCommand x = new DebugSpawnCommand();
                x.DefId = r.ReadInt32();
                x.TargetPlayer = r.ReadInt32();
                x.Pos = ReadVec(r);
                x.Count = r.ReadInt32();
                x.Facing = ReadVec(r);
                return Stamp(x, playerId);
            }
            case CommandType.Delete:
            {
                DeleteCommand x = new DeleteCommand();
                x.Units = ReadUnits(r);
                return Stamp(x, playerId);
            }
            case CommandType.Move:
            {
                MoveCommand x = new MoveCommand();
                x.Units = ReadUnits(r);
                x.Target = ReadVec(r);
                x.Kind = (MoveOrderKind)r.ReadByte();
                x.Formation = (Formation)r.ReadByte();
                x.Queued = r.ReadBoolean();
                return Stamp(x, playerId);
            }
            case CommandType.AttackTarget:
            {
                AttackTargetCommand x = new AttackTargetCommand();
                x.Units = ReadUnits(r);
                x.Target = ReadId(r);
                x.Queued = r.ReadBoolean();
                return Stamp(x, playerId);
            }
            case CommandType.AttackGround:
            {
                AttackGroundCommand x = new AttackGroundCommand();
                x.Units = ReadUnits(r);
                x.Target = ReadVec(r);
                x.Queued = r.ReadBoolean();
                return Stamp(x, playerId);
            }
            case CommandType.Stop:
            {
                StopCommand x = new StopCommand();
                x.Units = ReadUnits(r);
                return Stamp(x, playerId);
            }
            case CommandType.Train:
            {
                TrainCommand x = new TrainCommand();
                x.Building = ReadId(r);
                x.DefId = r.ReadInt32();
                x.Count = r.ReadInt32();
                return Stamp(x, playerId);
            }
            case CommandType.CancelQueue:
            {
                CancelQueueCommand x = new CancelQueueCommand();
                x.Building = ReadId(r);
                x.Index = r.ReadInt32();
                return Stamp(x, playerId);
            }
            case CommandType.Build:
            {
                BuildCommand x = new BuildCommand();
                x.Units = ReadUnits(r);
                x.DefId = r.ReadInt32();
                x.TileX = r.ReadInt32();
                x.TileY = r.ReadInt32();
                x.Facing4 = r.ReadByte();
                x.Queued = r.ReadBoolean();
                return Stamp(x, playerId);
            }
            case CommandType.Gather:
            {
                GatherCommand x = new GatherCommand();
                x.Units = ReadUnits(r);
                x.Node = ReadId(r);
                x.Queued = r.ReadBoolean();
                return Stamp(x, playerId);
            }
            case CommandType.Research:
            {
                ResearchCommand x = new ResearchCommand();
                x.Building = ReadId(r);
                x.TechId = r.ReadInt32();
                return Stamp(x, playerId);
            }
            case CommandType.SetRally:
            {
                SetRallyCommand x = new SetRallyCommand();
                x.Units = ReadUnits(r);
                x.Point = ReadVec(r);
                x.Target = ReadId(r);
                return Stamp(x, playerId);
            }
            case CommandType.SetStance:
            {
                SetStanceCommand x = new SetStanceCommand();
                x.Units = ReadUnits(r);
                x.Stance = (Stance)r.ReadByte();
                return Stamp(x, playerId);
            }
            case CommandType.SetFormation:
            {
                SetFormationCommand x = new SetFormationCommand();
                x.Units = ReadUnits(r);
                x.Formation = (Formation)r.ReadByte();
                return Stamp(x, playerId);
            }
            case CommandType.Garrison:
            {
                GarrisonCommand x = new GarrisonCommand();
                x.Units = ReadUnits(r);
                x.Target = ReadId(r);
                return Stamp(x, playerId);
            }
            case CommandType.Ungarrison:
            {
                UngarrisonCommand x = new UngarrisonCommand();
                x.Units = ReadUnits(r);
                return Stamp(x, playerId);
            }
            case CommandType.Ability:
            {
                AbilityCommand x = new AbilityCommand();
                x.Units = ReadUnits(r);
                x.Ability = (AbilityId)r.ReadByte();
                x.Point = ReadVec(r);
                x.Target = ReadId(r);
                return Stamp(x, playerId);
            }
            case CommandType.Tribute:
            {
                TributeCommand x = new TributeCommand();
                x.ToPlayer = r.ReadInt32();
                x.Resource = r.ReadInt32();
                x.Amount = r.ReadInt32();
                return Stamp(x, playerId);
            }
            case CommandType.Market:
            {
                MarketCommand x = new MarketCommand();
                x.Exchange = ReadId(r);
                x.Resource = r.ReadInt32();
                x.Buy = r.ReadBoolean();
                x.Lots = r.ReadInt32();
                return Stamp(x, playerId);
            }
            case CommandType.DigIn:
            {
                DigInCommand x = new DigInCommand();
                x.Units = ReadUnits(r);
                x.DigIn = r.ReadBoolean();
                return Stamp(x, playerId);
            }
            case CommandType.SetTrenchFacing:
            {
                SetTrenchFacingCommand x = new SetTrenchFacingCommand();
                x.Units = ReadUnits(r);
                x.Facing4 = r.ReadByte();
                return Stamp(x, playerId);
            }
            case CommandType.Resign:
                return Stamp(new ResignCommand(), playerId);
            default:
                return null;
        }
    }

    private static Command Stamp(Command c, int playerId)
    {
        c.PlayerId = playerId;
        return c;
    }

    // ------------------------------------------------------------- primitives ---

    public static void WriteVec(BinaryWriter w, FixVec2 v)
    {
        w.Write(v.X.Raw);
        w.Write(v.Y.Raw);
    }

    public static FixVec2 ReadVec(BinaryReader r)
    {
        long x = r.ReadInt64();
        long y = r.ReadInt64();
        return new FixVec2(Fix64.FromRaw(x), Fix64.FromRaw(y));
    }

    public static void WriteId(BinaryWriter w, EntityId id)
    {
        w.Write(id.Slot);
        w.Write(id.Spawn);
    }

    public static EntityId ReadId(BinaryReader r)
    {
        int slot = r.ReadInt32();
        int spawn = r.ReadInt32();
        return new EntityId(slot, spawn);
    }

    public static void WriteUnits(BinaryWriter w, EntityId[] units)
    {
        int n = units.Length;
        if (n > SimConstants.MAX_SELECTION) n = SimConstants.MAX_SELECTION;
        w.Write((ushort)n);
        for (int i = 0; i < n; i++) WriteId(w, units[i]);
    }

    public static EntityId[] ReadUnits(BinaryReader r)
    {
        int n = r.ReadUInt16();
        if (n > SimConstants.MAX_SELECTION) n = SimConstants.MAX_SELECTION;
        EntityId[] units = new EntityId[n];
        for (int i = 0; i < n; i++) units[i] = ReadId(r);
        return units;
    }

    // ------------------------------------------------------------ convenience ---

    public static byte[] ToBytes(Command c)
    {
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms))
        {
            Write(w, c);
            w.Flush();
            return ms.ToArray();
        }
    }

    public static Command? FromBytes(byte[] bytes)
    {
        using (MemoryStream ms = new MemoryStream(bytes))
        using (BinaryReader r = new BinaryReader(ms))
        {
            return Read(r);
        }
    }

    public static void WriteList(BinaryWriter w, IReadOnlyList<Command> commands)
    {
        w.Write((ushort)commands.Count);
        for (int i = 0; i < commands.Count; i++) Write(w, commands[i]);
    }

    /// <summary>Returns false if any command failed to decode; the caller aborts the stream.</summary>
    public static bool ReadList(BinaryReader r, List<Command> into)
    {
        int n = r.ReadUInt16();
        for (int i = 0; i < n; i++)
        {
            Command? c = Read(r);
            if (c == null) return false;
            into.Add(c);
        }
        return true;
    }
}
