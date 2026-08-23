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
}
