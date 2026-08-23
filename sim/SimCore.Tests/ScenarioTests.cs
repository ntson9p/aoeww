using System.IO;
using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// M9: scenarios are DATA, which is what makes them inherently sandbox-safe and what lets the
/// campaign dogfood the editor. These tests check the format loads, the triggers fire in file
/// order, and a mid-mission save resumes exactly.
/// </summary>
[Trait("kind", "scenario")]
public class ScenarioTests
{
    private static string? ScenarioPath(string name)
    {
        string? dir = TestWorld.FindDataDirectory();
        if (dir == null) return null;
        string path = Path.Combine(dir, "scenarios", name);
        return File.Exists(path) ? path : null;
    }

    [Fact]
    public void ShippedTutorialScenarioLoadsCleanly()
    {
        GameData? data = TestWorld.TryLoadRealData();
        Assert.NotNull(data);

        string? path = ScenarioPath("tutorial_01_mons.json");
        Assert.NotNull(path);

        ScenarioDoc doc = ScenarioLoader.Load(File.ReadAllText(path!), data!);
        if (!doc.Ok)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < doc.Errors.Count; i++) sb.AppendLine("  " + doc.Errors[i]);
            Assert.Fail("tutorial scenario failed to load:\n" + sb);
        }

        Assert.True(doc.Entities.Count >= 8, "the mission should place a section and an opposing force");
        Assert.True(doc.Scenario.Triggers.Count >= 4);
        Assert.True(doc.Scenario.Areas.Count >= 3);
        Assert.NotEqual(0UL, doc.Scenario.Checksum);
    }

    [Fact]
    public void PlacedEntitiesAppearWithTheirTags()
    {
        GameData? data = TestWorld.TryLoadRealData();
        Assert.NotNull(data);
        string? path = ScenarioPath("tutorial_01_mons.json");
        Assert.NotNull(path);

        ScenarioDoc doc = ScenarioLoader.Load(File.ReadAllText(path!), data!);
        Assert.True(doc.Ok);

        Sim sim = new Sim(data!, doc.Config);
        ScenarioLoader.ApplyTo(sim, data!, doc);

        System.Collections.Generic.List<EntityId>? section = sim.State.Tags.Get(10);
        Assert.NotNull(section);
        Assert.True(section!.Count >= 6, "the rifle section should be tagged for the trigger scripts");

        foreach (EntityId id in section)
        {
            Entity e;
            Assert.True(sim.State.TryGetAlive(id, out e));
            Assert.Equal(0, e.PlayerId);
        }
    }

    [Fact]
    public void TriggersFireAndDoNotRefireWhenNotLooping()
    {
        GameData data = GateScenario.BuildData();
        MatchConfig cfg = GateScenario.BuildConfig(1);

        Scenario scenario = new Scenario { Id = "test" };
        TriggerDef trigger = new TriggerDef { Id = 1, StartEnabled = true, Loop = false };
        trigger.Conditions.Add(new ConditionDef { Kind = ConditionKind.Timer, P = new TriggerParam { A = 10 } });
        trigger.Effects.Add(new EffectDef
        {
            Kind = EffectKind.GiveResources,
            P = new TriggerParam { A = 0, B = SimConstants.RES_FOOD, C = 100 },
        });
        scenario.Triggers.Add(trigger);

        Sim sim = new Sim(data, cfg);
        sim.State.Scenario = scenario;

        int before = sim.State.Players[0].Stock[SimConstants.RES_FOOD];
        for (int i = 0; i < 200; i++) sim.Tick();

        Assert.Equal(before + 100, sim.State.Players[0].Stock[SimConstants.RES_FOOD]);
    }

    [Fact]
    public void LoopingTriggerFiresRepeatedly()
    {
        GameData data = GateScenario.BuildData();
        Scenario scenario = new Scenario { Id = "test" };

        TriggerDef trigger = new TriggerDef { Id = 1, StartEnabled = true, Loop = true };
        trigger.Conditions.Add(new ConditionDef { Kind = ConditionKind.TickInterval, P = new TriggerParam { A = 20 } });
        trigger.Effects.Add(new EffectDef
        {
            Kind = EffectKind.GiveResources,
            P = new TriggerParam { A = 0, B = SimConstants.RES_WOOD, C = 5 },
        });
        scenario.Triggers.Add(trigger);

        Sim sim = new Sim(data, GateScenario.BuildConfig(1));
        sim.State.Scenario = scenario;

        int before = sim.State.Players[0].Stock[SimConstants.RES_WOOD];
        for (int i = 0; i < 200; i++) sim.Tick();

        Assert.True(sim.State.Players[0].Stock[SimConstants.RES_WOOD] >= before + 40,
            "a looping trigger on a 20-tick interval should have fired about ten times");
    }

    [Fact]
    public void DisabledTriggerNeverFires()
    {
        // M9 pitfall 1, first half: a disabled trigger evaluates nothing at all. The second half
        // (a condition true while disabled must not retro-fire on enable) is handled by the armed
        // flag on UnitEnteredArea, which lives in serialized TriggerRuntime state.
        GameData data = GateScenario.BuildData();
        Scenario scenario = new Scenario { Id = "test" };
        scenario.Areas.Add(new ScenarioArea { Id = 1, MinX = 0, MinY = 0, MaxX = 63, MaxY = 63 });

        TriggerDef watcher = new TriggerDef { Id = 1, StartEnabled = false, Loop = false };
        watcher.Conditions.Add(new ConditionDef
        {
            Kind = ConditionKind.UnitEnteredArea,
            P = new TriggerParam { A = 7, B = 1 },
        });
        watcher.Effects.Add(new EffectDef
        {
            Kind = EffectKind.GiveResources,
            P = new TriggerParam { A = 0, B = SimConstants.RES_STEEL, C = 999 },
        });
        scenario.Triggers.Add(watcher);

        Sim sim = new Sim(data, GateScenario.BuildConfig(1));
        sim.State.Scenario = scenario;

        int before = sim.State.Players[0].Stock[SimConstants.RES_STEEL];
        for (int i = 0; i < 60; i++) sim.Tick();
        Assert.Equal(before, sim.State.Players[0].Stock[SimConstants.RES_STEEL]);
    }

    [Fact]
    public void CountdownsTickAndExpire()
    {
        GameData data = GateScenario.BuildData();
        Scenario scenario = new Scenario { Id = "test" };

        TriggerDef starter = new TriggerDef { Id = 1, StartEnabled = true, Loop = false };
        starter.Conditions.Add(new ConditionDef { Kind = ConditionKind.Timer, P = new TriggerParam { A = 5 } });
        starter.Effects.Add(new EffectDef
        {
            Kind = EffectKind.StartCountdown,
            P = new TriggerParam { A = 42, B = 40 },
        });
        scenario.Triggers.Add(starter);

        TriggerDef payoff = new TriggerDef { Id = 2, StartEnabled = true, Loop = false };
        payoff.Conditions.Add(new ConditionDef { Kind = ConditionKind.CountdownExpired, P = new TriggerParam { A = 42 } });
        payoff.Effects.Add(new EffectDef
        {
            Kind = EffectKind.GiveResources,
            P = new TriggerParam { A = 0, B = SimConstants.RES_FUEL, C = 50 },
        });
        scenario.Triggers.Add(payoff);

        Sim sim = new Sim(data, GateScenario.BuildConfig(1));
        sim.State.Scenario = scenario;

        for (int i = 0; i < 30; i++) sim.Tick();
        Assert.Equal(0, sim.State.Players[0].Stock[SimConstants.RES_FUEL]);

        for (int i = 0; i < 100; i++) sim.Tick();
        Assert.Equal(50, sim.State.Players[0].Stock[SimConstants.RES_FUEL]);
    }

    [Fact]
    public void MidMissionSaveResumesIdentically()
    {
        GameData data = GateScenario.BuildData();
        Scenario scenario = new Scenario { Id = "test" };
        TriggerDef trigger = new TriggerDef { Id = 1, StartEnabled = true, Loop = true };
        trigger.Conditions.Add(new ConditionDef { Kind = ConditionKind.TickInterval, P = new TriggerParam { A = 17 } });
        trigger.Effects.Add(new EffectDef
        {
            Kind = EffectKind.GiveResources,
            P = new TriggerParam { A = 0, B = SimConstants.RES_FOOD, C = 3 },
        });
        scenario.Triggers.Add(trigger);

        MatchConfig cfg = GateScenario.BuildConfig(9);

        Sim reference = new Sim(data, cfg);
        reference.State.Scenario = scenario;
        for (int i = 0; i < 300; i++) reference.Tick();
        ulong expected = reference.StateHash();

        Sim twin = new Sim(data, cfg);
        twin.State.Scenario = scenario;
        for (int i = 0; i < 150; i++) twin.Tick();

        byte[] saved;
        using (MemoryStream ms = new MemoryStream()) { twin.Save(ms); saved = ms.ToArray(); }

        SimLoadResult loaded;
        using (MemoryStream ms = new MemoryStream(saved)) loaded = Sim.Load(data, ms);
        Assert.True(loaded.Ok, loaded.Error);

        // The scenario DEFINITION is an input, like GameData: the host reattaches it after load.
        loaded.Sim!.State.Scenario = scenario;
        for (int i = 0; i < 150; i++) loaded.Sim.Tick();

        Assert.Equal(expected, loaded.Sim.StateHash());
    }

    // ------------------------------------------------- editor format (M9-T1/T2) ---

    [Fact]
    public void RleRoundTripsEveryByteValueAndLongRuns()
    {
        // Deliberately mixes 255-long runs (the encoder cap) with single bytes, because the
        // run-splitting boundary is the only place this codec can plausibly be wrong.
        byte[] source = new byte[1000];
        for (int i = 0; i < 300; i++) source[i] = 7;
        for (int i = 300; i < 900; i++) source[i] = 3;
        for (int i = 900; i < 1000; i++) source[i] = (byte)(i % 256);

        string encoded = RleCodec.Encode(source);
        Assert.True(encoded.Length > 0);

        byte[] decoded;
        Assert.True(RleCodec.TryDecode(encoded, source.Length, out decoded));
        Assert.Equal(source, decoded);
    }

    [Fact]
    public void RleRejectsCorruptOrMisSizedPayloads()
    {
        byte[] source = new byte[64];
        string encoded = RleCodec.Encode(source);

        byte[] decoded;
        Assert.False(RleCodec.TryDecode(encoded, 65, out decoded));       // wrong tile count
        Assert.False(RleCodec.TryDecode("not base64 at all!!", 64, out decoded));
        Assert.False(RleCodec.TryDecode("", 64, out decoded));
    }

    [Fact]
    public void ElevationRoundTripsThroughNegativeValues()
    {
        sbyte[] source = new sbyte[16];
        for (int i = 0; i < source.Length; i++) source[i] = (sbyte)(i - 8);

        sbyte[] decoded;
        Assert.True(RleCodec.TryDecodeSigned(RleCodec.EncodeSigned(source), source.Length, out decoded));
        Assert.Equal(source, decoded);
    }

    [Fact]
    public void ScenarioSurvivesAWriteLoadWriteRoundTrip()
    {
        GameData? data = TestWorld.TryLoadRealData();
        Assert.NotNull(data);
        string? path = ScenarioPath("tutorial_01_mons.json");
        Assert.NotNull(path);

        ScenarioDoc first = ScenarioLoader.Load(File.ReadAllText(path!), data!);
        Assert.True(first.Ok);

        string written = ScenarioWriter.Write(first, data!);
        ScenarioDoc second = ScenarioLoader.Load(written, data!);
        if (!second.Ok)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < second.Errors.Count; i++) sb.AppendLine("  " + second.Errors[i]);
            Assert.Fail("editor-written scenario does not load back:\n" + sb + "\n" + written);
        }

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.Entities.Count, second.Entities.Count);
        Assert.Equal(first.Scenario.Areas.Count, second.Scenario.Areas.Count);
        Assert.Equal(first.Scenario.Triggers.Count, second.Scenario.Triggers.Count);

        for (int i = 0; i < first.Entities.Count; i++)
        {
            Assert.Equal(first.Entities[i].DefId, second.Entities[i].DefId);
            Assert.Equal(first.Entities[i].Player, second.Entities[i].Player);
            Assert.Equal(first.Entities[i].TileX, second.Entities[i].TileX);
            Assert.Equal(first.Entities[i].TileY, second.Entities[i].TileY);
            Assert.Equal(first.Entities[i].Tag, second.Entities[i].Tag);
            Assert.Equal(first.Entities[i].HpPercent, second.Entities[i].HpPercent);
        }

        for (int t = 0; t < first.Scenario.Triggers.Count; t++)
        {
            TriggerDef a = first.Scenario.Triggers[t];
            TriggerDef b = second.Scenario.Triggers[t];
            Assert.Equal(a.Id, b.Id);
            Assert.Equal(a.Loop, b.Loop);
            Assert.Equal(a.StartEnabled, b.StartEnabled);
            Assert.Equal(a.Conditions.Count, b.Conditions.Count);
            Assert.Equal(a.Effects.Count, b.Effects.Count);

            for (int c = 0; c < a.Conditions.Count; c++)
            {
                Assert.Equal(a.Conditions[c].Kind, b.Conditions[c].Kind);
                AssertSameParams(a.Conditions[c].P, b.Conditions[c].P);
            }
            for (int e = 0; e < a.Effects.Count; e++)
            {
                Assert.Equal(a.Effects[e].Kind, b.Effects[e].Kind);
                AssertSameParams(a.Effects[e].P, b.Effects[e].P);
            }
        }

        // The writer must be a FIXED POINT: saving twice changes nothing. Without this an
        // editor session slowly rewrites files it did not really edit and every save is a diff.
        Assert.Equal(written, ScenarioWriter.Write(second, data!));
    }

    private static void AssertSameParams(TriggerParam a, TriggerParam b)
    {
        Assert.Equal(a.A, b.A);
        Assert.Equal(a.B, b.B);
        Assert.Equal(a.C, b.C);
        Assert.Equal(a.D, b.D);
        Assert.Equal(a.Point.X.Raw, b.Point.X.Raw);
        Assert.Equal(a.Point.Y.Raw, b.Point.Y.Raw);
    }

    [Fact]
    public void PaintedTilesReplaceTheGeneratedMap()
    {
        GameData? data = TestWorld.TryLoadRealData();
        Assert.NotNull(data);

        const int W = 48, H = 48;
        ScenarioTiles tiles = new ScenarioTiles(W, H);
        for (int i = 0; i < tiles.Terrain.Length; i++) tiles.Terrain[i] = (byte)TerrainType.Mud;
        tiles.Flags[10 * W + 10] = TileFlag.Wire;
        tiles.Elevation[10 * W + 11] = 3;

        ScenarioDoc doc = new ScenarioDoc();
        doc.Id = "painted";
        doc.Config.MapWidth = W;
        doc.Config.MapHeight = H;
        doc.Config.MapScriptId = -1;
        doc.Config.IsScenario = true;
        doc.Config.Players = new PlayerSetup[]
        {
            new PlayerSetup { FactionId = 0, Team = 0, ColorIndex = 0 },
            new PlayerSetup { FactionId = 0, Team = 1, ColorIndex = 1 },
        };
        doc.Tiles = tiles;

        string json = ScenarioWriter.Write(doc, data!);
        ScenarioDoc reloaded = ScenarioLoader.Load(json, data!);
        Assert.True(reloaded.Ok);
        Assert.NotNull(reloaded.Tiles);

        Sim sim = new Sim(data!, reloaded.Config);
        int versionBefore = sim.State.Map.MapVersion;
        ScenarioLoader.ApplyTo(sim, data!, reloaded);

        Assert.Equal((byte)TerrainType.Mud, sim.State.Map.Terrain[0]);
        Assert.True(sim.State.Map.HasFlag(10, 10, TileFlag.Wire));
        Assert.Equal(3, sim.State.Map.ElevationAt(11, 10));
        Assert.True(sim.State.Map.MapVersion > versionBefore, "a repaint must invalidate cached flow fields");
    }

    [Fact]
    public void PaintedTilesAndAMapScriptIsALoadError()
    {
        GameData? data = TestWorld.TryLoadRealData();
        Assert.NotNull(data);
        Assert.True(data!.MapScripts.Length > 0);

        ScenarioTiles tiles = new ScenarioTiles(32, 32);
        string json =
            "{ \"id\": \"ambiguous\", \"map\": { \"width\": 32, \"height\": 32, \"script\": \"" +
            data.MapScripts[0].Id + "\", \"tiles\": { \"terrain\": \"" + RleCodec.Encode(tiles.Terrain) +
            "\" } }, \"players\": [ { \"faction\": \"\" } ] }";

        ScenarioDoc doc = ScenarioLoader.Load(json, data);
        Assert.False(doc.Ok, "a scenario that both paints tiles and names a generator is ambiguous");
    }

    [Fact]
    public void EveryConditionAndEffectHasASchemaRow()
    {
        // The plan says adding a trigger type is "a schema row plus a case". This test is what
        // makes that true: a new enum member with no schema row fails here, not in the editor.
        foreach (ConditionKind kind in System.Enum.GetValues<ConditionKind>())
        {
            TriggerSpec spec = TriggerSchema.Condition(kind);
            Assert.False(string.IsNullOrEmpty(spec.Name), kind.ToString() + " has no schema row");
            Assert.NotEqual(kind.ToString(), spec.Name);
            Assert.False(string.IsNullOrEmpty(spec.Summary));
            AssertLabelled(spec, kind.ToString());
        }

        foreach (EffectKind kind in System.Enum.GetValues<EffectKind>())
        {
            TriggerSpec spec = TriggerSchema.Effect(kind);
            Assert.False(string.IsNullOrEmpty(spec.Name), kind.ToString() + " has no schema row");
            Assert.NotEqual(kind.ToString(), spec.Name);
            Assert.False(string.IsNullOrEmpty(spec.Summary));
            AssertLabelled(spec, kind.ToString());
        }
    }

    private static void AssertLabelled(TriggerSpec spec, string what)
    {
        AssertLabelled(spec.A, what);
        AssertLabelled(spec.B, what);
        AssertLabelled(spec.C, what);
        AssertLabelled(spec.D, what);
        if (spec.UsesPoint) Assert.False(string.IsNullOrEmpty(spec.PointLabel), what + " point has no label");
    }

    private static void AssertLabelled(ParamSpec p, string what)
    {
        if (p.Type == ParamType.Unused) Assert.Equal("", p.Label);
        else Assert.False(string.IsNullOrEmpty(p.Label), what + " has an unlabelled parameter");
    }
}
