using System.IO;
using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// THE GATE (M2-T9). Every one of these must pass on every commit, on every OS.
///
/// Never "fix" a failure here by weakening the assertion. Hashes have no tolerance. The suspect
/// lineup, in order: a JSON number that should be a quoted fixed-point string; a system holding
/// state; a field added but not serialized; dictionary iteration in a tick path; an Entity
/// reference cached across ticks; a List.Sort without a total order.
/// </summary>
[Trait("kind", "determinism")]
public class DeterminismGateTests
{
    public const string GoldenFile = "golden_hash.txt";
    private const ulong Seed = 20260824;

    // A shorter run keeps the default suite fast; the CLI runs the full 3,000-tick gate.
    private const int Ticks = 1200;

    [Fact]
    public void TwoRunsIdentical()
    {
        GameData data = GateScenario.BuildData();
        GateScenario.RunResult a = GateScenario.Run(data, Seed, Ticks);
        GateScenario.RunResult b = GateScenario.Run(data, Seed, Ticks);

        Assert.Equal(a.PerTickHash.Length, b.PerTickHash.Length);
        for (int t = 0; t < a.PerTickHash.Length; t++)
        {
            if (a.PerTickHash[t] != b.PerTickHash[t])
                Assert.Fail("state diverged at tick " + t + ": " +
                            a.PerTickHash[t].ToString("X16") + " vs " + b.PerTickHash[t].ToString("X16"));
        }
        Assert.Equal(a.FinalHash, b.FinalHash);
    }

    [Fact]
    public void SaveLoadIdentical()
    {
        GameData data = GateScenario.BuildData();
        MatchConfig cfg = GateScenario.BuildConfig(Seed);

        // Reference run: uninterrupted.
        Sim reference = new Sim(data, cfg);
        SeedArmies(reference, data, Seed);
        for (int i = 0; i < 400; i++) reference.Tick();
        ulong midHash = reference.StateHash();
        for (int i = 0; i < 400; i++) reference.Tick();
        ulong endHash = reference.StateHash();

        // Twin run: saved at the midpoint, reloaded, continued.
        Sim twin = new Sim(data, cfg);
        SeedArmies(twin, data, Seed);
        for (int i = 0; i < 400; i++) twin.Tick();
        Assert.Equal(midHash, twin.StateHash());

        byte[] saved;
        using (MemoryStream ms = new MemoryStream())
        {
            twin.Save(ms);
            saved = ms.ToArray();
        }

        SimLoadResult loaded;
        using (MemoryStream ms = new MemoryStream(saved))
            loaded = Sim.Load(data, ms);

        Assert.True(loaded.Ok, loaded.Error);
        Assert.Equal(midHash, loaded.Sim!.StateHash());

        for (int i = 0; i < 400; i++) loaded.Sim.Tick();
        Assert.Equal(endHash, loaded.Sim.StateHash());
    }

    [Fact]
    public void SaveRoundTripIsByteIdentical()
    {
        GameData data = GateScenario.BuildData();
        Sim sim = new Sim(data, GateScenario.BuildConfig(Seed));
        SeedArmies(sim, data, Seed);
        for (int i = 0; i < 250; i++) sim.Tick();

        byte[] first;
        using (MemoryStream ms = new MemoryStream()) { sim.Save(ms); first = ms.ToArray(); }

        SimLoadResult loaded;
        using (MemoryStream ms = new MemoryStream(first)) loaded = Sim.Load(data, ms);
        Assert.True(loaded.Ok, loaded.Error);

        byte[] second;
        using (MemoryStream ms = new MemoryStream()) { loaded.Sim!.Save(ms); second = ms.ToArray(); }

        Assert.Equal(first.Length, second.Length);
        Assert.Equal(first, second);
    }

    [Fact]
    public void ReplayIdentical()
    {
        GameData data = GateScenario.BuildData();
        GateScenario.RunResult run = GateScenario.Run(data, Seed, Ticks);

        byte[] bytes = run.Replay.ToBytes(run.FinalHash, Ticks);
        ReplayFile file = ReplayFile.FromBytes(bytes);
        Assert.True(file.Ok, file.Error);

        ReplayVerifyResult verdict = ReplayPlayer.Play(data, file, true);
        if (!verdict.Ok)
        {
            Assert.Fail("replay diverged first at tick " + verdict.FirstDivergentTick +
                        " (expected " + verdict.ExpectedHash.ToString("X16") +
                        ", got " + verdict.ActualHash.ToString("X16") + ")");
        }
        Assert.Equal(run.FinalHash, verdict.FinalHash);
    }

    [Fact]
    public void GoldenHash()
    {
        GameData data = GateScenario.BuildData();
        GateScenario.RunResult run = GateScenario.Run(data, Seed, GateScenario.DEFAULT_TICKS, false);
        string actual = run.FinalHash.ToString("X16");

        ulong? pinned = Pins.ReadHex64(GoldenFile);
        if (pinned == null)
        {
            Pins.WarnPending(GoldenFile, actual);
            return;
        }
        Assert.True(pinned.Value == run.FinalHash,
            "GOLDEN HASH MISMATCH. Expected " + pinned.Value.ToString("X16") + ", got " + actual + ".\n" +
            "If a sim change legitimately caused this, update sim/SimCore.Tests/pins/golden_hash.txt " +
            "IN THE SAME COMMIT with a one-line justification. Never widen the assertion.");
    }

    [Fact]
    public void DataChecksumIsStableAcrossLoads()
    {
        GameData a = GateScenario.BuildData();
        GameData b = GateScenario.BuildData();
        Assert.Equal(a.DataChecksum, b.DataChecksum);
        Assert.NotEqual(0UL, a.DataChecksum);
    }

    [Fact]
    public void LoadRejectsMismatchedData()
    {
        GameData data = GateScenario.BuildData();
        Sim sim = new Sim(data, GateScenario.BuildConfig(Seed));
        sim.Tick();

        byte[] saved;
        using (MemoryStream ms = new MemoryStream()) { sim.Save(ms); saved = ms.ToArray(); }

        GameData tampered = GateScenario.BuildData();
        tampered.DataChecksum ^= 0xDEADBEEFUL;

        SimLoadResult loaded;
        using (MemoryStream ms = new MemoryStream(saved)) loaded = Sim.Load(tampered, ms);
        Assert.False(loaded.Ok);
        Assert.Contains("checksum", loaded.Error);
    }

    /// <summary>Mirrors the gate scenario's opening spawn so the save tests exercise real entities.</summary>
    private static void SeedArmies(Sim sim, GameData data, ulong seed)
    {
        SimRng script = new SimRng(seed, 99);
        System.Collections.Generic.List<Command> batch = new System.Collections.Generic.List<Command>();
        int blob = data.DefId("blob");

        for (int p = 0; p < GateScenario.PLAYERS; p++)
        {
            for (int i = 0; i < 20; i++)
            {
                batch.Add(new DebugSpawnCommand
                {
                    PlayerId = p,
                    TargetPlayer = p,
                    DefId = blob,
                    Pos = FixVec2.TileCenter(2 + script.NextInt(GateScenario.MAP_SIZE - 4),
                                             2 + script.NextInt(GateScenario.MAP_SIZE - 4)),
                    Count = 1,
                });
            }
        }
        sim.SubmitCommands(0, batch);
    }
}
