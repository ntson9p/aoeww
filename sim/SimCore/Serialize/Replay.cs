using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Entrenched.Sim;

/// <summary>
/// Replay file format (M2-T9).
///
/// Header: magic "EWR1", StateVersion, DataChecksum, MatchConfig.
/// Body: <c>[int tick][ushort n][n commands]</c> records in submission order, interleaved with
/// <c>[int -2][int tick][ulong hash]</c> checkpoints every 100 ticks.
/// Trailer: <c>[int -1][ulong finalHash][int finalTick]</c>.
///
/// The checkpoints are what turn "the replay diverged" into "the replay diverged at tick 1400",
/// which is the difference between fixing a desync in hours and fixing it in weeks.
/// </summary>
public static class ReplayFormat
{
    public const uint MAGIC = 0x31525745;   // "EWR1"
    public const int RECORD_END = -1;
    public const int RECORD_CHECKPOINT = -2;
    public const int CHECKPOINT_PERIOD = 100;
}

public sealed class ReplayWriter
{
    private readonly List<int> _ticks = new();
    private readonly List<Command> _commands = new();
    private readonly List<int> _counts = new();

    private readonly List<int> _checkpointTicks = new();
    private readonly List<ulong> _checkpointHashes = new();

    public MatchConfig Config = new();
    public ulong DataChecksum;

    public int RecordCount => _ticks.Count;

    public void Record(int tick, IReadOnlyList<Command> cmds)
    {
        if (cmds.Count == 0) return;
        _ticks.Add(tick);
        _counts.Add(cmds.Count);
        for (int i = 0; i < cmds.Count; i++) _commands.Add(cmds[i]);
    }

    public void Checkpoint(int tick, ulong hash)
    {
        _checkpointTicks.Add(tick);
        _checkpointHashes.Add(hash);
    }

    public void Write(Stream stream, ulong finalHash, int finalTick)
    {
        using (BinaryWriter w = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            w.Write(ReplayFormat.MAGIC);
            w.Write(SimInfo.StateVersion);
            w.Write(DataChecksum);
            WriteConfig(w, Config);

            int commandCursor = 0;
            int checkpointCursor = 0;

            for (int r = 0; r < _ticks.Count; r++)
            {
                int tick = _ticks[r];

                // Interleave checkpoints in tick order so a reader can verify as it goes.
                while (checkpointCursor < _checkpointTicks.Count && _checkpointTicks[checkpointCursor] <= tick)
                {
                    w.Write(ReplayFormat.RECORD_CHECKPOINT);
                    w.Write(_checkpointTicks[checkpointCursor]);
                    w.Write(_checkpointHashes[checkpointCursor]);
                    checkpointCursor++;
                }

                w.Write(tick);
                int n = _counts[r];
                w.Write((ushort)n);
                for (int i = 0; i < n; i++) CommandSerializer.Write(w, _commands[commandCursor + i]);
                commandCursor += n;
            }

            while (checkpointCursor < _checkpointTicks.Count)
            {
                w.Write(ReplayFormat.RECORD_CHECKPOINT);
                w.Write(_checkpointTicks[checkpointCursor]);
                w.Write(_checkpointHashes[checkpointCursor]);
                checkpointCursor++;
            }

            w.Write(ReplayFormat.RECORD_END);
            w.Write(finalHash);
            w.Write(finalTick);
        }
    }

    public byte[] ToBytes(ulong finalHash, int finalTick)
    {
        using (MemoryStream ms = new MemoryStream())
        {
            Write(ms, finalHash, finalTick);
            return ms.ToArray();
        }
    }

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
}

/// <summary>One tick's worth of recorded commands.</summary>
public sealed class ReplayRecord
{
    public int Tick;
    public List<Command> Commands = new();
}

public sealed class ReplayFile
{
    public MatchConfig Config = new();
    public ulong DataChecksum;
    public int StateVersion;

    public List<ReplayRecord> Records = new();
    public List<int> CheckpointTicks = new();
    public List<ulong> CheckpointHashes = new();

    public ulong FinalHash;
    public int FinalTick;

    public string Error = "";
    public bool Ok => Error.Length == 0;

    public static ReplayFile Read(Stream stream)
    {
        ReplayFile f = new ReplayFile();
        try
        {
            using (BinaryReader r = new BinaryReader(stream, Encoding.UTF8, true))
            {
                uint magic = r.ReadUInt32();
                if (magic != ReplayFormat.MAGIC) { f.Error = "not an Entrenched replay"; return f; }
                f.StateVersion = r.ReadInt32();
                if (f.StateVersion != SimInfo.StateVersion)
                {
                    f.Error = "replay state version " + f.StateVersion + " does not match this build";
                    return f;
                }
                f.DataChecksum = r.ReadUInt64();
                f.Config = ReadConfig(r);

                while (true)
                {
                    int tick = r.ReadInt32();
                    if (tick == ReplayFormat.RECORD_END)
                    {
                        f.FinalHash = r.ReadUInt64();
                        f.FinalTick = r.ReadInt32();
                        break;
                    }
                    if (tick == ReplayFormat.RECORD_CHECKPOINT)
                    {
                        f.CheckpointTicks.Add(r.ReadInt32());
                        f.CheckpointHashes.Add(r.ReadUInt64());
                        continue;
                    }

                    ReplayRecord rec = new ReplayRecord { Tick = tick };
                    if (!CommandSerializer.ReadList(r, rec.Commands))
                    {
                        f.Error = "replay contains an unknown command type at tick " + tick;
                        return f;
                    }
                    f.Records.Add(rec);
                }
            }
        }
        catch (EndOfStreamException)
        {
            f.Error = "replay is truncated";
        }
        catch (IOException ex)
        {
            f.Error = "IO error reading replay: " + ex.Message;
        }
        return f;
    }

    private static MatchConfig ReadConfig(BinaryReader r)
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

    public static ReplayFile FromBytes(byte[] bytes)
    {
        using (MemoryStream ms = new MemoryStream(bytes)) return Read(ms);
    }
}

/// <summary>Result of replaying a file: where (if anywhere) it stopped matching.</summary>
public sealed class ReplayVerifyResult
{
    public bool Ok;
    public ulong FinalHash;
    public int FinalTick;
    public int FirstDivergentTick = -1;
    public ulong ExpectedHash;
    public ulong ActualHash;
    public string Error = "";
}

public static class ReplayPlayer
{
    /// <summary>
    /// Replays a file and, when <paramref name="verify"/> is set, checks every checkpoint. The
    /// first divergent tick is the single most useful number in a desync investigation.
    /// </summary>
    public static ReplayVerifyResult Play(GameData data, ReplayFile file, bool verify)
    {
        ReplayVerifyResult result = new ReplayVerifyResult();

        if (!file.Ok) { result.Error = file.Error; return result; }
        if (file.DataChecksum != data.DataChecksum)
        {
            result.Error = "replay was recorded against different game data (checksum mismatch)";
            return result;
        }

        Sim sim = new Sim(data, file.Config);

        int recordCursor = 0;
        int checkpointCursor = 0;

        while (sim.State.Tick <= file.FinalTick)
        {
            int tick = sim.State.Tick;

            while (recordCursor < file.Records.Count && file.Records[recordCursor].Tick == tick)
            {
                sim.SubmitCommands(tick, file.Records[recordCursor].Commands);
                recordCursor++;
            }

            if (verify && checkpointCursor < file.CheckpointTicks.Count
                && file.CheckpointTicks[checkpointCursor] == tick)
            {
                ulong actual = sim.StateHash();
                ulong expected = file.CheckpointHashes[checkpointCursor];
                if (actual != expected && result.FirstDivergentTick < 0)
                {
                    result.FirstDivergentTick = tick;
                    result.ExpectedHash = expected;
                    result.ActualHash = actual;
                }
                checkpointCursor++;
            }

            if (tick == file.FinalTick) break;
            sim.Tick();
        }

        result.FinalHash = sim.StateHash();
        result.FinalTick = sim.State.Tick;
        result.Ok = result.FirstDivergentTick < 0 && result.FinalHash == file.FinalHash;
        if (!result.Ok && result.FirstDivergentTick < 0 && result.FinalHash != file.FinalHash)
            result.FirstDivergentTick = file.FinalTick;
        return result;
    }
}
