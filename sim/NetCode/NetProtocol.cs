using System.Collections.Generic;
using System.IO;
using System.Text;
using Entrenched.Sim;

namespace Entrenched.Net;

/// <summary>Message type byte. Append only — it is a wire contract.</summary>
public enum NetMessage : byte
{
    Hello = 1,
    Welcome = 2,
    LobbyState = 3,
    StartMatch = 4,
    ClientCommands = 5,
    TickBundle = 6,
    HashReport = 7,
    DesyncNotice = 8,
    Ping = 9,
    Pong = 10,
    SetDelay = 11,
    Pause = 12,
    Resume = 13,
    Chat = 14,
    PeerDropped = 15,
    /// <summary>The host's scenario file, sent to a client that has just been welcomed (M9-T5).</summary>
    ScenarioBlob = 16,
}

/// <summary>
/// The wire protocol (M8-T3). All messages are little-endian <c>[byte type][payload]</c>.
///
/// Command payloads reuse <see cref="CommandSerializer"/> VERBATIM: one format for the network,
/// replays and tests, forever. A second command encoder would be a second thing to keep in sync,
/// and the first time they diverged it would look exactly like a desync.
/// </summary>
public static class NetProtocol
{
    /// <summary>MTU-safe bundle cap. Oversize bundles are split; commands beyond the per-tick cap wait.</summary>
    public const int MAX_BUNDLE_BYTES = 1100;

    /// <summary>Commands accepted from one player for one tick. The rest queue locally for the next.</summary>
    public const int MAX_COMMANDS_PER_PLAYER_PER_TICK = 8;

    // ------------------------------------------------------------------ Hello ---

    public static byte[] Hello(ulong dataChecksum, string name)
    {
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write((byte)NetMessage.Hello);
            w.Write(SimInfo.NetVersion);
            w.Write(dataChecksum);
            w.Write(SimInfo.StateVersion);
            w.Write(name);
            w.Flush();
            return ms.ToArray();
        }
    }

    public static void ReadHello(BinaryReader r, out ushort netVersion, out ulong dataChecksum,
                                 out int stateVersion, out string name)
    {
        netVersion = r.ReadUInt16();
        dataChecksum = r.ReadUInt64();
        stateVersion = r.ReadInt32();
        name = r.ReadString();
    }

    // ---------------------------------------------------------------- Welcome ---

    /// <summary>
    /// The host's answer to a Hello. It carries the client's PEER id as well as its player id,
    /// because on a real socket transport a client has no way to learn the id the host filed it
    /// under — and without it, a lobby renumbering (someone leaves, seats close up) would leave
    /// that client unable to recognise its own row and holding a stale player id into the match.
    /// </summary>
    public static byte[] Welcome(int assignedPlayerId, int peerId, string reason)
    {
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write((byte)NetMessage.Welcome);
            w.Write(assignedPlayerId);      // negative means rejected
            w.Write(peerId);
            w.Write(reason);
            w.Flush();
            return ms.ToArray();
        }
    }

    // ------------------------------------------------------------- StartMatch ---

    public static byte[] StartMatch(MatchConfig config, int startDelayTicks)
    {
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write((byte)NetMessage.StartMatch);
            w.Write(startDelayTicks);
            WriteConfig(w, config);
            w.Flush();
            return ms.ToArray();
        }
    }

    public static MatchConfig ReadStartMatch(BinaryReader r, out int startDelayTicks)
    {
        startDelayTicks = r.ReadInt32();
        return ReadConfig(r);
    }

    // --------------------------------------------------------- ClientCommands ---

    public static byte[] ClientCommands(int clientTick, IReadOnlyList<Command> commands)
    {
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write((byte)NetMessage.ClientCommands);
            w.Write(clientTick);
            CommandSerializer.WriteList(w, commands);
            w.Flush();
            return ms.ToArray();
        }
    }

    public static bool ReadClientCommands(BinaryReader r, List<Command> into, out int clientTick)
    {
        clientTick = r.ReadInt32();
        return CommandSerializer.ReadList(r, into);
    }

    // -------------------------------------------------------------- TickBundle ---

    /// <summary>
    /// The authoritative bundle for one tick. An empty bundle is NORMAL and must still be sent:
    /// silence is indistinguishable from a lost packet, and lockstep cannot advance on a guess.
    /// </summary>
    public static byte[] TickBundle(int tick, IReadOnlyList<Command> commands)
    {
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write((byte)NetMessage.TickBundle);
            w.Write(tick);
            CommandSerializer.WriteList(w, commands);
            w.Flush();
            return ms.ToArray();
        }
    }

    public static bool ReadTickBundle(BinaryReader r, List<Command> into, out int tick)
    {
        tick = r.ReadInt32();
        return CommandSerializer.ReadList(r, into);
    }

    // -------------------------------------------------------------- HashReport ---

    public static byte[] HashReport(int tick, ulong stateHash)
    {
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write((byte)NetMessage.HashReport);
            w.Write(tick);
            w.Write(stateHash);
            w.Flush();
            return ms.ToArray();
        }
    }

    public static byte[] DesyncNotice(int tick, ulong expected, ulong got, int playerId)
    {
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write((byte)NetMessage.DesyncNotice);
            w.Write(tick);
            w.Write(expected);
            w.Write(got);
            w.Write(playerId);
            w.Flush();
            return ms.ToArray();
        }
    }

    public static byte[] SetDelay(int fromTick, int delayTicks)
    {
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write((byte)NetMessage.SetDelay);
            w.Write(fromTick);
            w.Write(delayTicks);
            w.Flush();
            return ms.ToArray();
        }
    }

    // -------------------------------------------------------------- scenario ---

    /// <summary>
    /// The host's scenario, verbatim (M9-T5). Sharing v1 is a file, so transferring one is
    /// sending the file: the client parses the same bytes and therefore computes the same
    /// scenario checksum, which is what makes the two Sims identical at tick 0.
    ///
    /// Sent once per client, right after Welcome, on the reliable channel. A mission is tens of
    /// kilobytes and the lobby is not a hot path.
    /// </summary>
    public static byte[] ScenarioBlob(string json)
    {
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write((byte)NetMessage.ScenarioBlob);
            w.Write(json);
            w.Flush();
            return ms.ToArray();
        }
    }

    public static string ReadScenarioBlob(BinaryReader r) => r.ReadString();

    public static byte[] Simple(NetMessage type, int a, long b)
    {
        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write((byte)type);
            w.Write(a);
            w.Write(b);
            w.Flush();
            return ms.ToArray();
        }
    }

    // ------------------------------------------------------------------ config ---

    internal static void WriteConfig(BinaryWriter w, MatchConfig c)
    {
        w.Write(c.MapWidth);
        w.Write(c.MapHeight);
        w.Write(c.Seed);
        w.Write(c.MapScriptId);
        w.Write(c.Players.Length);
        for (int i = 0; i < c.Players.Length; i++)
        {
            PlayerSetup p = c.Players[i];
            w.Write(p.FactionId); w.Write(p.Team); w.Write(p.StartPosIndex);
            w.Write(p.IsAi); w.Write((byte)p.AiDifficulty); w.Write(p.ColorIndex);
        }
        w.Write(c.PopCap);
        for (int i = 0; i < SimConstants.RES_COUNT; i++) w.Write(c.StartingStock[i]);
        w.Write(c.StartingPhase);
        w.Write(c.VictoryConquest);
        w.Write(c.VictoryMonument);
        w.Write(c.VictorySupplyControl);
        w.Write(c.RevealMap);
        w.Write(c.DevCheats);
        w.Write(c.IsScenario);
        w.Write(c.ScenarioChecksum);
    }

    internal static MatchConfig ReadConfig(BinaryReader r)
    {
        MatchConfig c = new MatchConfig();
        c.MapWidth = r.ReadInt32();
        c.MapHeight = r.ReadInt32();
        c.Seed = r.ReadUInt64();
        c.MapScriptId = r.ReadInt32();
        int n = r.ReadInt32();
        c.Players = new PlayerSetup[n];
        for (int i = 0; i < n; i++)
        {
            PlayerSetup p = default;
            p.FactionId = r.ReadInt32(); p.Team = r.ReadInt32(); p.StartPosIndex = r.ReadInt32();
            p.IsAi = r.ReadBoolean(); p.AiDifficulty = (AiDifficulty)r.ReadByte(); p.ColorIndex = r.ReadInt32();
            c.Players[i] = p;
        }
        c.PopCap = r.ReadInt32();
        c.StartingStock = new int[SimConstants.RES_COUNT];
        for (int i = 0; i < SimConstants.RES_COUNT; i++) c.StartingStock[i] = r.ReadInt32();
        c.StartingPhase = r.ReadInt32();
        c.VictoryConquest = r.ReadBoolean();
        c.VictoryMonument = r.ReadBoolean();
        c.VictorySupplyControl = r.ReadBoolean();
        c.RevealMap = r.ReadBoolean();
        c.DevCheats = r.ReadBoolean();
        c.IsScenario = r.ReadBoolean();
        c.ScenarioChecksum = r.ReadUInt64();
        return c;
    }
}
