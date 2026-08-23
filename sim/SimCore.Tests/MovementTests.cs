using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// M3's Definition of Done, executable. This milestone is historically where RTS projects die,
/// so these tests assert the properties that actually matter: units arrive, paths are smoothed,
/// chokes do not deadlock, and NOTHING is ever pushed onto a blocked tile.
/// </summary>
[Trait("kind", "scenario")]
public class MovementTests
{
    private static void Wall(TestWorld w, int x0, int y0, int x1, int y1)
    {
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
                w.State.Map.SetFlags(x, y, TileFlag.BlockedStatic, TileFlag.None);
    }

    [Fact]
    public void UnitPathsAroundAnLShapedObstacle()
    {
        TestWorld w = TestWorld.Blank(48, 48).WithPlayers(1).RevealAll();

        // An L: a long vertical wall with a foot running east. The direct line is blocked.
        Wall(w, 20, 10, 20, 30);
        Wall(w, 20, 30, 34, 30);

        EntityId unit = w.Spawn("blob", 1, (10, 20));
        w.Command(1, Cmd.Move((30, 20), unit));
        w.RunTicks(700);

        Entity e = w.Unit(unit);
        Fix64 dist = FixVec2.Distance(e.Pos, FixVec2.TileCenter(30, 20));
        Assert.True(dist < Fix64.FromInt(3),
            "unit should have walked around the L; it ended " + dist.ToString() + " tiles from the goal");
    }

    [Fact]
    public void PathIsSmoothed_NotAStaircase()
    {
        TestWorld w = TestWorld.Blank(48, 48).WithPlayers(1).RevealAll();
        EntityId unit = w.Spawn("blob", 1, (4, 4));

        w.Command(1, Cmd.Move((40, 40), unit));
        w.RunTicks(3);   // let the queued request be serviced

        Entity e = w.Unit(unit);
        Assert.NotNull(e.Move);
        // A raw grid path would be ~36 waypoints. String-pulling an open field gives a handful.
        Assert.True(e.Move!.Waypoints.Count <= 4,
            "expected a smoothed path across open ground, got " + e.Move.Waypoints.Count + " waypoints");
    }

    [Fact]
    public void ChokePoint_NoUnitEndsOnABlockedTile()
    {
        TestWorld w = TestWorld.Blank(48, 48).WithPlayers(1).RevealAll();

        // A full-width wall with a 2-tile gap.
        Wall(w, 0, 24, 22, 24);
        Wall(w, 25, 24, 47, 24);

        EntityId[] units = w.SpawnMany("blob", 1, 40, (18, 12), 1);
        w.Command(1, Cmd.Move((24, 38), units));
        w.RunTicks(1500);

        int arrived = 0;
        for (int i = 0; i < units.Length; i++)
        {
            if (!w.Exists(units[i])) continue;
            Entity e = w.Unit(units[i]);

            Assert.True(w.State.Map.IsPassable(e.Pos.TileX, e.Pos.TileY, MoveDomain.Foot),
                "a unit was pushed onto a blocked tile at " + e.Pos.TileX + "," + e.Pos.TileY);

            if (e.Pos.TileY > 24) arrived++;
        }

        Assert.True(arrived >= units.Length * 3 / 4,
            "only " + arrived + " of " + units.Length + " units made it through the choke");
    }

    [Fact]
    public void GroupMoveArrivesInFormationSlots()
    {
        TestWorld w = TestWorld.Blank(64, 64).WithPlayers(1).RevealAll();
        EntityId[] units = w.SpawnMany("blob", 1, 20, (10, 10), 1);

        w.Command(1, Cmd.MoveFormation(Formation.Line, (40, 40), units));
        w.RunTicks(1400);

        int nearGoal = 0;
        for (int i = 0; i < units.Length; i++)
        {
            if (!w.Exists(units[i])) continue;
            Entity e = w.Unit(units[i]);
            if (FixVec2.Distance(e.Pos, FixVec2.TileCenter(40, 40)) < Fix64.FromInt(10)) nearGoal++;
        }
        Assert.True(nearGoal >= 16, "expected the group to arrive together, only " + nearGoal + " did");
    }

    [Fact]
    public void UnreachableGoal_UnitGivesUpInsteadOfOscillating()
    {
        TestWorld w = TestWorld.Blank(40, 40).WithPlayers(1).RevealAll();

        // Seal a 3x3 pocket completely.
        Wall(w, 30, 30, 34, 30);
        Wall(w, 30, 34, 34, 34);
        Wall(w, 30, 30, 30, 34);
        Wall(w, 34, 30, 34, 34);

        EntityId unit = w.Spawn("blob", 1, (10, 10));
        w.Command(1, Cmd.Move((32, 32), unit));
        w.RunTicks(1200);

        Entity e = w.Unit(unit);
        Assert.True(e.Move == null || e.Move.Kind == MoveKind.None || !e.Move.WaitingForPath,
            "a unit ordered somewhere unreachable must settle, never oscillate forever");
    }

    [Fact]
    public void MapVersionBumpsOnEveryPassabilityChange()
    {
        TestWorld w = TestWorld.Blank(32, 32).WithPlayers(1);
        int before = w.State.Map.MapVersion;

        w.State.Map.SetFlags(5, 5, TileFlag.BlockedStatic, TileFlag.None);
        Assert.True(w.State.Map.MapVersion > before, "SetFlags must bump MapVersion");

        int mid = w.State.Map.MapVersion;
        w.State.Map.SetFlags(5, 5, TileFlag.BlockedStatic, TileFlag.None);
        Assert.Equal(mid, w.State.Map.MapVersion);   // no actual change, no bump
    }

    [Fact]
    public void Supercover_EnumeratesEveryCrossedCell()
    {
        MapGrid map = new MapGrid(16, 16);
        System.Collections.Generic.List<int> tiles = new System.Collections.Generic.List<int>();

        map.Supercover(0, 0, 3, 3, tiles);
        Assert.Contains(0, tiles);
        Assert.Contains(3 * 16 + 3, tiles);
        // A pure diagonal crosses both orthogonal neighbours at every corner.
        Assert.True(tiles.Count >= 7, "a 3,3 diagonal should touch more than four cells, got " + tiles.Count);

        map.Supercover(2, 5, 9, 5, tiles);
        Assert.Equal(8, tiles.Count);
    }

    [Fact]
    public void CollisionPushesUnitsApartWithoutTeleporting()
    {
        TestWorld w = TestWorld.Blank(32, 32).WithPlayers(1);

        EntityId a = w.Spawn("blob", 1, (16, 16));
        EntityId b = w.Spawn("blob", 1, (16, 16));
        w.RunTicks(40);

        Entity ea = w.Unit(a);
        Entity eb = w.Unit(b);
        Fix64 dist = FixVec2.Distance(ea.Pos, eb.Pos);

        Assert.True(dist > Fix64.Zero, "coincident units must separate");
        Assert.True(dist < Fix64.FromInt(6), "soft push must not fling units across the map");
    }

    [Fact]
    public void FlowFieldPathingMovesLargeGroups()
    {
        TestWorld w = TestWorld.Blank(64, 64).WithPlayers(1).RevealAll();
        EntityId[] units = w.SpawnMany("blob", 1, 24, (8, 8), 1);

        w.Command(1, Cmd.Move((50, 50), units));
        w.RunTicks(1600);

        int arrived = 0;
        for (int i = 0; i < units.Length; i++)
        {
            if (!w.Exists(units[i])) continue;
            if (FixVec2.Distance(w.Unit(units[i]).Pos, FixVec2.TileCenter(50, 50)) < Fix64.FromInt(12)) arrived++;
        }
        Assert.True(arrived >= 18, "flow-field group move delivered only " + arrived + " of 24");
    }
}
