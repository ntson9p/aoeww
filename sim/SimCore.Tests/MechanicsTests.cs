using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// Exactly-checkable mechanics: integer and fixed-point arithmetic whose right answer can be
/// worked out on paper. These are the assertions that are allowed to be strict — the emergent
/// scenario tests are directional, these are not.
/// </summary>
[Trait("kind", "unit")]
public class MechanicsTests
{
    // Cost vectors are indexed FOOD, WOOD, STEEL, FUEL (SimConstants.RES_*).
    private static readonly int[] CostExactlyAffordable = { 100, 0, 10, 0 };
    private static readonly int[] CostOneFoodTooMany    = { 101, 0, 10, 0 };
    private static readonly int[] CostOneSteelTooMany   = { 100, 0, 11, 0 };
    private static readonly int[] CostOneUnheldWood     = { 0, 1, 0, 0 };

    // ------------------------------------------------------------- integers ---

    [Fact]
    public void OctileDistanceMatchesTheCostModel()
    {
        // Straight steps cost 10, diagonals 14 — the pathfinder's exact metric.
        Assert.Equal(0, SimMath.Octile10(0, 0));
        Assert.Equal(30, SimMath.Octile10(3, 0));
        Assert.Equal(30, SimMath.Octile10(0, -3));
        Assert.Equal(42, SimMath.Octile10(3, 3));
        Assert.Equal(14 * 2 + 10 * 3, SimMath.Octile10(5, 2));
    }

    [Fact]
    public void IsqrtFloors()
    {
        Assert.Equal(0, SimMath.Isqrt(0));
        Assert.Equal(1, SimMath.Isqrt(1));
        Assert.Equal(1, SimMath.Isqrt(3));
        Assert.Equal(2, SimMath.Isqrt(4));
        Assert.Equal(9, SimMath.Isqrt(99));
        Assert.Equal(10, SimMath.Isqrt(100));
        Assert.Equal(0, SimMath.Isqrt(-7));
    }

    // ------------------------------------------------------------ formations ---

    [Fact]
    public void LineFormationCentresItsRows()
    {
        System.Collections.Generic.List<FixVec2> offsets = new System.Collections.Generic.List<FixVec2>();
        Formations.ComputeOffsets(Formation.Line, 10, FixVec2.UnitX, offsets);

        Assert.Equal(10, offsets.Count);

        // Facing +X means "right" is -Y, so a centred row of ten spans -4.5 to +4.5 spacings.
        Fix64 spacing = SimConstants.FORMATION_SPACING_LINE;
        Fix64 expectedFirst = Fix64.MulDiv(spacing, -9, 2);
        Fix64 expectedLast = Fix64.MulDiv(spacing, 9, 2);

        FixVec2 right = FixVec2.UnitX.PerpCw();
        Assert.Equal((right * expectedFirst).Y.Raw, offsets[0].Y.Raw);
        Assert.Equal((right * expectedLast).Y.Raw, offsets[9].Y.Raw);

        // The whole rank is at zero depth.
        for (int i = 0; i < offsets.Count; i++) Assert.Equal(0L, offsets[i].X.Raw);
    }

    [Fact]
    public void StaggeredIsTheWidestFormation()
    {
        // It is the anti-artillery tool, so it MUST space wider than everything else (DESIGN 8.6).
        Assert.True(Formations.Spacing(Formation.Staggered) > Formations.Spacing(Formation.Line));
        Assert.True(Formations.Spacing(Formation.Staggered) > Formations.Spacing(Formation.Box));
        Assert.True(Formations.Spacing(Formation.Staggered) > Formations.Spacing(Formation.Column));
        Assert.Equal(2, Formations.RowWidth(Formation.Column, 20));
        Assert.Equal(5, Formations.RowWidth(Formation.Box, 25));
    }

    // --------------------------------------------------------------- trenches ---

    [Fact]
    public void TrenchFacingRoundTrips()
    {
        for (byte f = 0; f < 4; f++)
        {
            FixVec2 v = TrenchSystem.Facing4ToVec(f);
            Assert.Equal(Fix64.One.Raw, v.LengthSquared.Raw);
            Assert.Equal(f, TrenchSystem.VecToFacing4(v));
        }

        Assert.Equal(0, TrenchSystem.VecToFacing4(new FixVec2(Fix64.Zero, Fix64.One)));
        Assert.Equal(1, TrenchSystem.VecToFacing4(new FixVec2(Fix64.One, Fix64.Zero)));
        Assert.Equal(2, TrenchSystem.VecToFacing4(new FixVec2(Fix64.Zero, -Fix64.One)));
        Assert.Equal(3, TrenchSystem.VecToFacing4(new FixVec2(-Fix64.One, Fix64.Zero)));
    }

    // ---------------------------------------------------------------- terrain ---

    [Fact]
    public void MovementDomainsDifferExactlyWhereTheDesignSaysTheyDo()
    {
        MapGrid map = new MapGrid(16, 16);

        // Open ground: everyone passes.
        Assert.True(map.IsPassable(4, 4, MoveDomain.Foot));
        Assert.True(map.IsPassable(4, 4, MoveDomain.Wheeled));
        Assert.True(map.IsPassable(4, 4, MoveDomain.Tracked));

        // A trench blocks WHEELS only. Foot and tracks cross it (slowly).
        map.SetFlags(5, 5, TileFlag.TrenchLine, TileFlag.None);
        Assert.True(map.IsPassable(5, 5, MoveDomain.Foot));
        Assert.False(map.IsPassable(5, 5, MoveDomain.Wheeled));
        Assert.True(map.IsPassable(5, 5, MoveDomain.Tracked));

        // A Crossing is the gate: it readmits wheeled traffic.
        map.SetFlags(5, 5, TileFlag.Crossing, TileFlag.None);
        Assert.True(map.IsPassable(5, 5, MoveDomain.Wheeled));

        // Craters are rough ground: wheels cannot use them at all.
        map.SetFlags(6, 6, TileFlag.CoverLight, TileFlag.None);
        Assert.True(map.IsPassable(6, 6, MoveDomain.Foot));
        Assert.False(map.IsPassable(6, 6, MoveDomain.Wheeled));

        // A static blocker stops everything.
        map.SetFlags(7, 7, TileFlag.BlockedStatic, TileFlag.None);
        Assert.False(map.IsPassable(7, 7, MoveDomain.Foot));
        Assert.False(map.IsPassable(7, 7, MoveDomain.Tracked));

        // Water is impassable in v1 (boats are post-1.0).
        map.Terrain[8 * 16 + 8] = (byte)TerrainType.Water;
        Assert.False(map.IsPassable(8, 8, MoveDomain.Foot));

        // Off the map is not passable, and does not throw.
        Assert.False(map.IsPassable(-1, 4, MoveDomain.Foot));
        Assert.False(map.IsPassable(4, 99, MoveDomain.Foot));
    }

    [Fact]
    public void WireHalvesFootSpeedAndTrenchesSlowCrossings()
    {
        MapGrid map = new MapGrid(16, 16);
        int num, den;

        map.TerrainSpeedRatio(3, 3, MoveDomain.Foot, out num, out den);
        Assert.Equal(1, num);
        Assert.Equal(1, den);

        map.SetFlags(3, 3, TileFlag.Wire, TileFlag.None);
        map.TerrainSpeedRatio(3, 3, MoveDomain.Foot, out num, out den);
        Assert.Equal(SimConstants.WIRE_CROSS_SPEED_NUM, num);
        Assert.Equal(SimConstants.WIRE_CROSS_SPEED_DEN, den);

        // Wire does not slow tracks: they crush it.
        map.TerrainSpeedRatio(3, 3, MoveDomain.Tracked, out num, out den);
        Assert.Equal(1, num);
        Assert.Equal(1, den);

        map.SetFlags(4, 4, TileFlag.TrenchLine, TileFlag.None);
        map.TerrainSpeedRatio(4, 4, MoveDomain.Foot, out num, out den);
        Assert.Equal(SimConstants.TRENCH_CROSS_SPEED_NUM, num);
        Assert.Equal(SimConstants.TRENCH_CROSS_SPEED_DEN, den);

        // A Crossing removes the penalty — that is the whole point of a gate.
        map.SetFlags(4, 4, TileFlag.Crossing, TileFlag.None);
        map.TerrainSpeedRatio(4, 4, MoveDomain.Foot, out num, out den);
        Assert.Equal(1, num);
        Assert.Equal(1, den);
    }

    [Fact]
    public void NearestPassableFindsOpenGroundBesideABlocker()
    {
        MapGrid map = new MapGrid(16, 16);
        for (int y = 6; y <= 8; y++)
            for (int x = 6; x <= 8; x++)
                map.SetFlags(x, y, TileFlag.BlockedStatic, TileFlag.None);

        int ox, oy;
        Assert.True(Pathfinder.NearestPassable(map, 7, 7, MoveDomain.Foot, 6, out ox, out oy));
        Assert.True(map.IsPassable(ox, oy, MoveDomain.Foot));
        Assert.True(SimMath.Max(SimMath.Abs(ox - 7), SimMath.Abs(oy - 7)) <= 2);

        // Already open: it returns the tile unchanged.
        Assert.True(Pathfinder.NearestPassable(map, 1, 1, MoveDomain.Foot, 6, out ox, out oy));
        Assert.Equal(1, ox);
        Assert.Equal(1, oy);
    }

    // ------------------------------------------------------------ flow fields ---

    [Fact]
    public void FlowFieldKeysQuantizeNearbyGoalsTogetherAndSeparateDomains()
    {
        const int w = 64;
        long a = FlowField.MakeKey(10 * w + 10, w, MoveDomain.Foot);
        long b = FlowField.MakeKey(10 * w + 11, w, MoveDomain.Foot);   // one tile away: same field
        long c = FlowField.MakeKey(30 * w + 30, w, MoveDomain.Foot);   // far away: different field
        long d = FlowField.MakeKey(10 * w + 10, w, MoveDomain.Tracked); // same goal, other domain

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
        Assert.NotEqual(a, d);
    }

    // ---------------------------------------------------------------- economy ---

    [Fact]
    public void RefundsRoundDownSoCancelLoopsCannotMintResources()
    {
        Player p = new Player();
        p.Mods = new PlayerModifiers(1, 1);

        int[] cost = { 25, 0, 15, 0 };   // odd numbers on purpose
        p.Pay(cost);
        Assert.Equal(-25, p.Stock[SimConstants.RES_FOOD]);

        p.Refund(cost, SimConstants.REFUND_AFTER_START_PCT);
        Assert.Equal(-25 + 12, p.Stock[SimConstants.RES_FOOD]);   // 25 * 50 / 100 == 12, not 12.5
        Assert.Equal(-15 + 7, p.Stock[SimConstants.RES_STEEL]);

        // A full refund is exact.
        Player q = new Player();
        q.Mods = new PlayerModifiers(1, 1);
        q.Pay(cost);
        q.Refund(cost, SimConstants.REFUND_BEFORE_START_PCT);
        for (int i = 0; i < SimConstants.RES_COUNT; i++) Assert.Equal(0, q.Stock[i]);
    }

    [Fact]
    public void CanAffordChecksEveryResource()
    {
        Player p = new Player();
        p.Mods = new PlayerModifiers(1, 1);
        p.Stock[SimConstants.RES_FOOD] = 100;
        p.Stock[SimConstants.RES_STEEL] = 10;

        Assert.True(p.CanAfford(CostExactlyAffordable));
        Assert.False(p.CanAfford(CostOneFoodTooMany));
        Assert.False(p.CanAfford(CostOneSteelTooMany));
        Assert.False(p.CanAfford(CostOneUnheldWood));
    }

    [Fact]
    public void TrickleCreditsWholeUnitsOnlyAndKeepsTheRemainder()
    {
        Fix64 accumulator = Fix64.Zero;
        int stock = 0;

        // 0.35/s at 20 ticks per second: exactly the Rail Junction rate.
        Fix64 perTick = Fix64.PerSecondToPerTick(SimConstants.JUNCTION_TRICKLE_PER_SECOND, SimConstants.SIM_TPS);

        for (int i = 0; i < SimConstants.SIM_TPS; i++) Trickle.Accrue(ref accumulator, perTick, ref stock);
        Assert.Equal(0, stock);                       // 0.35 after one second: nothing banked yet
        Assert.True(accumulator > Fix64.Zero);

        for (int i = 0; i < SimConstants.SIM_TPS * 2; i++) Trickle.Accrue(ref accumulator, perTick, ref stock);
        Assert.Equal(1, stock);                       // 1.05 after three seconds
    }

    // ----------------------------------------------------------------- market ---

    [Fact]
    public void MarketFeeArithmeticIsExact()
    {
        GameData data = GateScenario.BuildData();
        Sim sim = new Sim(data, GateScenario.BuildConfig(1));

        int price = sim.State.Market.Price[SimConstants.RES_WOOD];
        Assert.Equal(SimConstants.MARKET_PRICE_START, price);

        int sell = MarketMath.SellPrice(sim.State, 0, SimConstants.RES_WOOD);
        int buy = MarketMath.BuyPrice(sim.State, 0, SimConstants.RES_WOOD);

        Assert.Equal(price * (100 - SimConstants.MARKET_FEE_PCT) / 100, sell);
        Assert.Equal(price * (100 + SimConstants.MARKET_FEE_PCT) / 100, buy);
        Assert.True(buy > sell, "the spread is what makes the market a cost, not a loophole");
    }

    [Fact]
    public void MarketPriceIsClamped()
    {
        GameData data = GateScenario.BuildData();
        Sim sim = new Sim(data, GateScenario.BuildConfig(1));

        sim.State.Players[0].Stock[SimConstants.RES_WOOD] = 1000000;
        for (int i = 0; i < 500; i++) MarketMath.Trade(sim.State, 0, SimConstants.RES_WOOD, false);

        Assert.True(sim.State.Market.Price[SimConstants.RES_WOOD] >= SimConstants.MARKET_PRICE_MIN);
    }

    // ------------------------------------------------------------- suppression ---

    [Fact]
    public void SuppressionMultipliersCompoundExactly()
    {
        TestWorld w = TestWorld.Blank(32, 32).WithPlayers(1);
        EntityId id = w.Spawn("blob", 1, (10, 10));
        w.RunTicks(1);

        Entity e = w.Unit(id);
        FixVec2 from = FixVec2.TileCenter(20, 10);

        // Bare: the full pulse lands.
        e.Combat!.Suppression = 0;
        Suppression.Add(w.State, w.Data, e, 12, from);
        Assert.Equal(12, e.Combat.Suppression);

        // Dug in halves it.
        e.Combat.Suppression = 0;
        e.Combat.DigState = DigState.DugIn;
        Suppression.Add(w.State, w.Data, e, 12, from);
        Assert.Equal(6, e.Combat.Suppression);

        // Dug in AND in cover: 12 * 3 / (2 * 4) == 4.
        w.State.Map.SetFlags(e.Pos.TileX, e.Pos.TileY, TileFlag.CoverLight, TileFlag.None);
        e.Combat.Suppression = 0;
        Suppression.Add(w.State, w.Data, e, 12, from);
        Assert.Equal(4, e.Combat.Suppression);

        // Any source always does SOMETHING: the floor is +1, never zero.
        e.Combat.Suppression = 0;
        Suppression.Add(w.State, w.Data, e, 1, from);
        Assert.Equal(1, e.Combat.Suppression);
    }

    [Fact]
    public void SuppressionRecordsAPlaceNotAReference()
    {
        // The suppressor may die; where the fire came from is still somewhere to crawl away from.
        TestWorld w = TestWorld.Blank(32, 32).WithPlayers(1);
        EntityId id = w.Spawn("blob", 1, (10, 10));
        w.RunTicks(1);

        Entity e = w.Unit(id);
        FixVec2 from = FixVec2.TileCenter(25, 25);
        Suppression.Add(w.State, w.Data, e, 20, from);

        Assert.Equal(from, e.Combat!.LastSuppressorPos);
        Assert.Equal(w.Tick, e.Combat.LastSuppressedTick);
    }

    [Fact]
    public void SuppressedAndPinnedApplyTheDesignedPenalties()
    {
        TestWorld w = TestWorld.Blank(32, 32).WithPlayers(1);
        EntityId id = w.Spawn("blob", 1, (10, 10));
        w.RunTicks(1);

        Entity e = w.Unit(id);
        Fix64 baseSpeed = EffStats.SpeedPerTick(w.State, w.Data, e);
        int baseCooldown = EffStats.CooldownTicks(w.State, w.Data, e);

        e.Combat!.Suppression = SimConstants.SUPP_ENTER_SUPPRESSED;
        Suppression.UpdateState(w.State, e, e.Combat);
        Assert.Equal(Fix64.MulDiv(baseSpeed, 1, 2).Raw, EffStats.SpeedPerTick(w.State, w.Data, e).Raw);
        Assert.Equal(baseCooldown * 3 / 2, EffStats.CooldownTicks(w.State, w.Data, e));

        e.Combat.Suppression = SimConstants.SUPP_ENTER_PINNED;
        Suppression.UpdateState(w.State, e, e.Combat);
        Assert.Equal(SuppressionState.Pinned, e.Combat.SuppState);
        Assert.Equal(Fix64.MulDiv(baseSpeed, 1, 4).Raw, EffStats.SpeedPerTick(w.State, w.Data, e).Raw);
        Assert.Equal(baseCooldown * 4, EffStats.CooldownTicks(w.State, w.Data, e));
    }

    // -------------------------------------------------------------- intercept ---

    [Fact]
    public void InterceptLeadsAMovingTargetAndFallsBackSafely()
    {
        FixVec2 shooter = FixVec2.TileCenter(0, 0);
        FixVec2 target = FixVec2.TileCenter(10, 0);
        FixVec2 movingAway = new FixVec2(Fix64.One, Fix64.Zero);
        Fix64 speed = Fix64.FromInt(4);

        FixVec2 aim = CombatSystem.Intercept(shooter, target, movingAway, speed);
        Assert.True(aim.X > target.X, "leading a receding target must aim AHEAD of it");

        // A stationary target is its own intercept point.
        Assert.Equal(target, CombatSystem.Intercept(shooter, target, FixVec2.Zero, speed));

        // Guards: zero projectile speed, and a target faster than the round, both fall back.
        Assert.Equal(target, CombatSystem.Intercept(shooter, target, movingAway, Fix64.Zero));
        FixVec2 tooFast = CombatSystem.Intercept(shooter, target, movingAway * 100, Fix64.One);
        Assert.True(tooFast.X.Raw >= target.X.Raw - Fix64.One.Raw);
    }

    // ------------------------------------------------------------ tech engine ---

    [Fact]
    public void RateMultipliersCompoundRatherThanReplace()
    {
        PlayerModifiers mods = new PlayerModifiers(4, 2);
        Assert.Equal(Fix64.One.Raw, mods.GetRate(0, RateSlot.WorkRate).Raw);

        mods.MulRate(0, RateSlot.WorkRate, Fix64.Parse("1.5"));
        Assert.Equal(Fix64.Parse("1.5").Raw, mods.GetRate(0, RateSlot.WorkRate).Raw);

        mods.MulRate(0, RateSlot.WorkRate, Fix64.Two);
        Assert.Equal(Fix64.FromInt(3).Raw, mods.GetRate(0, RateSlot.WorkRate).Raw);

        // Other defs are untouched: the table is per-def, not global.
        Assert.Equal(Fix64.One.Raw, mods.GetRate(1, RateSlot.WorkRate).Raw);
    }

    [Fact]
    public void StatSlotsDoNotOverlap()
    {
        // Attack and armour occupy disjoint runs, and every named stat sits above both.
        for (int c = 0; c < ArmorClasses.Count; c++)
        {
            Assert.Equal(c, StatSlot.Attack(c));
            Assert.Equal(ArmorClasses.Count + c, StatSlot.Armor(c));
        }
        Assert.True(StatSlot.MaxHp > StatSlot.Armor(ArmorClasses.Count - 1));
        Assert.True(StatSlot.Count > StatSlot.PopCost);
    }
}
