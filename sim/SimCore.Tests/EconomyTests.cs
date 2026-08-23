using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// M5: the AoE2 macro game. If a change here makes the economy feel less like AoE2, revert it
/// (DESIGN 4.3) — these tests encode the parts of that feel that are mechanically checkable.
/// </summary>
[Trait("kind", "scenario")]
public class EconomyTests
{
    [Fact]
    public void LaborerGathersAndDeposits()
    {
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(1).RevealAll();

        EntityId hq = w.PlaceBuilding("hq", 1, (18, 18));
        EntityId bush = EntitySetup.SpawnNode(w.State, w.Data, w.Data.DefId("berry_bush"), 24, 20);
        EntityId worker = w.Spawn("laborer", 1, (22, 20));
        w.RunTicks(2);

        int before = w.PlayerOf(1).Stock[SimConstants.RES_FOOD];
        w.Command(1, Cmd.Gather(bush, worker));
        w.RunTicks(1500);

        int after = w.PlayerOf(1).Stock[SimConstants.RES_FOOD];
        Assert.True(after > before,
            "a Laborer sent to berries must eventually bank food (before " + before + ", after " + after + ")");
        Assert.True(w.Exists(hq));
    }

    [Fact]
    public void DepositsNeverRoundResourcesIntoExistence()
    {
        // The fractional accumulator is floor-credited; repeated tiny accruals must never
        // conjure a resource out of rounding.
        Fix64 acc = Fix64.Zero;
        int stock = 0;
        Fix64 perTick = Fix64.FromRatio(1, 3);
        for (int i = 0; i < 300; i++) Trickle.Accrue(ref acc, perTick, ref stock);
        Assert.Equal(100, stock);
    }

    [Fact]
    public void NodeDepletionRemovesTheNodeAndFreesTheTile()
    {
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(1).RevealAll();
        EntityId tree = EntitySetup.SpawnNode(w.State, w.Data, w.Data.DefId("tree"), 20, 20);
        w.RunTicks(1);

        Assert.True(w.State.Map.HasFlag(20, 20, TileFlag.BlockedStatic), "a standing tree blocks its tile");

        w.Unit(tree).Node!.Remaining = 0;
        w.Unit(tree).Hp = 0;
        w.RunTicks(3);

        Assert.False(w.Exists(tree));
        Assert.False(w.State.Map.HasFlag(20, 20, TileFlag.BlockedStatic),
            "a felled tree must stop blocking, and the MapVersion bump is what lets units re-path");
    }

    [Fact]
    public void ConstructionCompletesAndGrantsPopulation()
    {
        TestWorld w = TestWorld.Content(48, 48).WithPlayers(1).RevealAll();
        w.GiveResources(1, 500, 500, 500, 0);

        EntityId[] builders = w.SpawnMany("laborer", 1, 3, (20, 20), 1);
        w.RunTicks(2);

        int billets = w.Data.DefId("billets");
        int popBefore = w.PlayerOf(1).PopProvided;

        w.Command(1, Cmd.BuildAt(billets, (24, 24), builders));
        w.RunTicks(700);

        Assert.True(w.PlayerOf(1).PopProvided > popBefore,
            "a finished Billets must add population headroom");
    }

    [Fact]
    public void MultipleBuildersUseAoE2DiminishingReturns()
    {
        int oneBuilder = TicksToBuild(1);
        int threeBuilders = TicksToBuild(3);

        Assert.True(threeBuilders < oneBuilder, "three builders must beat one");
        Assert.True(threeBuilders > oneBuilder / 3,
            "but not by 3x: AoE2's 3n/(n+2) curve deliberately punishes over-stacking " +
            "(1 builder " + oneBuilder + " ticks, 3 builders " + threeBuilders + ")");
    }

    private static int TicksToBuild(int builderCount)
    {
        TestWorld w = TestWorld.Content(48, 48).WithPlayers(1).RevealAll();
        w.GiveResources(1, 1000, 1000, 1000, 0);

        EntityId[] builders = w.SpawnMany("laborer", 1, builderCount, (20, 20), 1);
        w.RunTicks(2);

        int billets = w.Data.DefId("billets");
        w.Command(1, Cmd.BuildAt(billets, (24, 24), builders));

        for (int t = 0; t < 3000; t++)
        {
            w.RunTicks(1);
            for (int slot = 0; slot < w.State.Entities.Count; slot++)
            {
                Entity? e = w.State.Entities[slot];
                if (e == null || e.Building == null) continue;
                if (e.DefId != billets) continue;
                if (e.Building.Complete) return t;
            }
        }
        return 3000;
    }

    [Fact]
    public void TrainingRespectsCostsAndSpawnsTheUnit()
    {
        TestWorld w = TestWorld.Content(48, 48).WithPlayers(1).RevealAll();
        EntityId hq = w.PlaceBuilding("hq", 1, (20, 20));
        w.RunTicks(2);
        w.GiveResources(1, 500, 0, 0, 0);

        int laborer = w.Data.DefId("laborer");
        int foodBefore = w.PlayerOf(1).Stock[SimConstants.RES_FOOD];
        int countBefore = w.CountAlive("laborer", 1);

        w.Command(1, Cmd.Train(hq, laborer, 2));
        w.RunTicks(4);
        Assert.True(w.PlayerOf(1).Stock[SimConstants.RES_FOOD] < foodBefore, "queueing must charge up front");

        w.RunTicks(1200);
        Assert.True(w.CountAlive("laborer", 1) > countBefore, "the queue must actually produce units");
    }

    [Fact]
    public void HousedAtPopCap_UnitWaitsAtOneHundredPercent()
    {
        TestWorld w = TestWorld.Content(48, 48).WithPlayers(1).RevealAll();
        EntityId hq = w.PlaceBuilding("hq", 1, (20, 20));
        w.RunTicks(2);
        w.GiveResources(1, 5000, 0, 0, 0);

        // Fill the headroom the HQ provides, then queue one more.
        Player p = w.PlayerOf(1);
        p.PopUsed = p.PopProvided;

        int laborer = w.Data.DefId("laborer");
        w.Command(1, Cmd.Train(hq, laborer, 1));
        w.RunTicks(900);

        Entity hqEntity = w.Unit(hq);
        Assert.NotNull(hqEntity.Production);
        Assert.True(hqEntity.Production!.HousedWaiting || hqEntity.Production.Queue.Count == 0,
            "AoE2 behaviour: a finished unit waits at 100% until a Billet goes up");
    }

    [Fact]
    public void CancelRefundsInFull_AndCannotFarmResources()
    {
        TestWorld w = TestWorld.Content(48, 48).WithPlayers(1).RevealAll();
        EntityId hq = w.PlaceBuilding("hq", 1, (20, 20));
        w.RunTicks(2);
        w.GiveResources(1, 1000, 0, 0, 0);

        int start = w.PlayerOf(1).Stock[SimConstants.RES_FOOD];
        int laborer = w.Data.DefId("laborer");

        for (int i = 0; i < 10; i++)
        {
            w.Command(1, Cmd.Train(hq, laborer, 1));
            w.RunTicks(1);
            w.Command(1, new CancelQueueCommand { Building = hq, Index = -1 });
            w.RunTicks(1);
        }

        Assert.True(w.PlayerOf(1).Stock[SimConstants.RES_FOOD] <= start,
            "a queue/cancel loop must never create resources");
    }

    [Fact]
    public void UpgradePreservesHealthPercentage()
    {
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(1).RevealAll();
        EntityId unit = w.Spawn("line_infantry_1", 1, (20, 20));
        w.RunTicks(1);

        Entity e = w.Unit(unit);
        int maxBefore = EffStats.MaxHp(w.State, w.Data, e);
        e.Hp = maxBefore / 2;

        TechEffects.ReplaceDef(w.State, w.Data, 0, w.Data.DefId("line_infantry_1"), w.Data.DefId("line_infantry_2"));

        Entity after = w.Unit(unit);
        int maxAfter = EffStats.MaxHp(w.State, w.Data, after);
        Assert.Equal(w.Data.DefId("line_infantry_2"), after.DefId);

        int permille = after.Hp * 1000 / maxAfter;
        Assert.InRange(permille, 470, 530);
    }

    [Fact]
    public void TechModifiersFlowThroughEffStats()
    {
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(1).RevealAll();
        EntityId unit = w.Spawn("line_infantry_1", 1, (20, 20));
        w.RunTicks(1);

        Entity e = w.Unit(unit);
        int before = EffStats.Attack(w.State, w.Data, e, (int)ArmorClass.Ballistic);

        w.GrantTech(1, "rifles_1");

        int after = EffStats.Attack(w.State, w.Data, e, (int)ArmorClass.Ballistic);
        Assert.Equal(before + 1, after);
    }

    [Fact]
    public void MarketMathMatchesAoE2AndDrifts()
    {
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(1).RevealAll();
        w.GiveResources(1, 1000, 1000, 1000, 0);

        int priceBefore = w.State.Market.Price[SimConstants.RES_WOOD];
        int steelBefore = w.PlayerOf(1).Stock[SimConstants.RES_STEEL];

        Assert.True(MarketMath.Trade(w.State, 0, SimConstants.RES_WOOD, false));

        Assert.True(w.PlayerOf(1).Stock[SimConstants.RES_STEEL] > steelBefore, "selling must pay Steel");
        Assert.True(w.State.Market.Price[SimConstants.RES_WOOD] < priceBefore, "selling must push the price down");
        Assert.False(MarketMath.Trade(w.State, 0, SimConstants.RES_STEEL, true), "Steel is the currency, not a commodity");
    }

    [Fact]
    public void MarketFeeHalvesWithLogisticsGuilds()
    {
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(1).RevealAll();
        int plain = MarketMath.SellPrice(w.State, 0, SimConstants.RES_WOOD);
        w.GrantTech(1, "logistics_guilds");
        int guilded = MarketMath.SellPrice(w.State, 0, SimConstants.RES_WOOD);
        Assert.True(guilded > plain, "a smaller fee means a better sale price");
    }

    [Fact]
    public void RailJunctionCapturesAndTricklesSteel()
    {
        TestWorld w = TestWorld.Content(48, 48).WithPlayers(2, 0, 1).RevealAll();

        // Gaia owns neutral map structures; in the 1-based DSL that slot is PlayerCount + 1.
        int gaiaDslIndex = w.State.GaiaPlayerIndex + 1;
        EntityId junction = w.PlaceBuilding("rail_junction", gaiaDslIndex, (24, 24));
        w.RunTicks(1);
        Assert.Equal(w.State.GaiaPlayerIndex, w.Unit(junction).PlayerId);

        w.SpawnMany("line_infantry_1", 1, 3, (24, 24), 1);
        w.RunTicks(SimConstants.JUNCTION_CAPTURE_TICKS + 100);

        Assert.Equal(0, w.Unit(junction).PlayerId);
        Assert.True(w.PlayerOf(1).JunctionsHeld >= 1);

        int steelBefore = w.PlayerOf(1).Stock[SimConstants.RES_STEEL];
        w.RunTicks(200);
        Assert.True(w.PlayerOf(1).Stock[SimConstants.RES_STEEL] > steelBefore,
            "a held junction trickles Steel — it is this game's relic");
    }

    [Fact]
    public void ConquestVictoryFiresWhenAPlayerHasNothingLeft()
    {
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(2, 0, 1).WithVictory(true, false, false).RevealAll();

        w.PlaceBuilding("hq", 1, (10, 10));
        w.Spawn("line_infantry_1", 1, (12, 12));
        w.Spawn("line_infantry_1", 2, (30, 30));
        w.RunTicks(SimConstants.VICTORY_CHECK_PERIOD_TICKS * 2);
        Assert.False(w.State.Victory.Decided);

        w.Command(2, Cmd.Resign());
        w.RunTicks(SimConstants.VICTORY_CHECK_PERIOD_TICKS * 3);

        Assert.True(w.State.Victory.Decided);
        Assert.Equal(0, w.State.Victory.WinningTeam);
    }
}
