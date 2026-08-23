using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// M3-T8: generation must be reproducible from the seed and FAIR by construction.
/// A map that is 5% richer on one side is a balance bug nobody will ever find by playing.
/// </summary>
[Trait("kind", "scenario")]
public class MapGenTests
{
    private static MatchConfig Config(GameData data, int players, ulong seed, int size)
    {
        MatchConfig cfg = new MatchConfig
        {
            MapWidth = size,
            MapHeight = size,
            Seed = seed,
            MapScriptId = data.MapScriptIdOf("picardy"),
            DevCheats = true,
            VictoryConquest = false,
            VictoryMonument = false,
            VictorySupplyControl = false,
        };
        cfg.Players = new PlayerSetup[players];
        for (int i = 0; i < players; i++)
        {
            PlayerSetup p = default;
            p.FactionId = -1;
            p.Team = i;
            p.ColorIndex = i;
            cfg.Players[i] = p;
        }
        return cfg;
    }

    [Fact]
    public void SameSeedProducesAnIdenticalMap()
    {
        GameData? data = TestWorld.TryLoadRealData();
        Assert.NotNull(data);

        Sim a = new Sim(data!, Config(data!, 2, 4242, 96));
        Sim b = new Sim(data!, Config(data!, 2, 4242, 96));

        Assert.Equal(a.StateHash(), b.StateHash());
    }

    [Fact]
    public void DifferentSeedsProduceDifferentMaps()
    {
        GameData? data = TestWorld.TryLoadRealData();
        Assert.NotNull(data);

        Sim a = new Sim(data!, Config(data!, 2, 1, 96));
        Sim b = new Sim(data!, Config(data!, 2, 2, 96));

        Assert.NotEqual(a.StateHash(), b.StateHash());
    }

    [Fact]
    public void EveryStartIsReachableFromEveryOther()
    {
        GameData? data = TestWorld.TryLoadRealData();
        Assert.NotNull(data);

        Sim sim = new Sim(data!, Config(data!, 4, 777, 128));
        MapGrid map = sim.State.Map;

        // Collect each player's HQ as a proxy for their start position.
        System.Collections.Generic.List<int> starts = new System.Collections.Generic.List<int>();
        for (int slot = 0; slot < sim.State.Entities.Count; slot++)
        {
            Entity? e = sim.State.Entities[slot];
            if (e == null || !e.IsAlive) continue;
            if (data!.Def(e.DefId).Role != UnitRole.Hq) continue;
            // The HQ occupies (and blocks) its own footprint, so flood from open ground beside it.
            int ox, oy;
            Assert.True(Pathfinder.NearestPassable(map, e.Pos.TileX, e.Pos.TileY, MoveDomain.Foot, 10, out ox, out oy),
                        "there is no open ground next to a start position");
            starts.Add(oy * map.W + ox);
        }
        Assert.Equal(4, starts.Count);

        bool[] seen = Flood(map, starts[0]);
        for (int i = 1; i < starts.Count; i++)
            Assert.True(seen[starts[i]], "start " + i + " is not reachable on foot from start 0");
    }

    [Fact]
    public void EveryPlayerGetsTheSameResourceQuota()
    {
        GameData? data = TestWorld.TryLoadRealData();
        Assert.NotNull(data);

        Sim sim = new Sim(data!, Config(data!, 4, 31337, 128));

        // Attribute each neutral node to its nearest HQ, then compare the totals.
        System.Collections.Generic.List<FixVec2> homes = new System.Collections.Generic.List<FixVec2>();
        for (int slot = 0; slot < sim.State.Entities.Count; slot++)
        {
            Entity? e = sim.State.Entities[slot];
            if (e == null || !e.IsAlive) continue;
            if (data!.Def(e.DefId).Role == UnitRole.Hq) homes.Add(e.Pos);
        }
        Assert.Equal(4, homes.Count);

        int[] ore = new int[homes.Count];
        for (int slot = 0; slot < sim.State.Entities.Count; slot++)
        {
            Entity? e = sim.State.Entities[slot];
            if (e == null || !e.IsAlive || e.Node == null) continue;
            if (e.Node.Kind != ResourceNodeKind.OreField) continue;

            int nearest = 0;
            Fix64 best = FixVec2.DistanceSquared(e.Pos, homes[0]);
            for (int h = 1; h < homes.Count; h++)
            {
                Fix64 dsq = FixVec2.DistanceSquared(e.Pos, homes[h]);
                if (dsq < best) { best = dsq; nearest = h; }
            }
            ore[nearest]++;
        }

        for (int i = 1; i < ore.Length; i++)
            Assert.True(SimMath.Abs(ore[i] - ore[0]) <= 1,
                "ore is not mirrored fairly: player 0 has " + ore[0] + ", player " + i + " has " + ore[i]);
    }

    [Fact]
    public void ElevationIsPointSymmetric()
    {
        GameData? data = TestWorld.TryLoadRealData();
        Assert.NotNull(data);

        Sim sim = new Sim(data!, Config(data!, 2, 999, 96));
        MapGrid map = sim.State.Map;

        for (int y = 0; y < map.H; y++)
        {
            for (int x = 0; x < map.W; x++)
            {
                int here = y * map.W + x;
                int there = (map.H - 1 - y) * map.W + (map.W - 1 - x);
                Assert.Equal(map.Elevation[here], map.Elevation[there]);
            }
        }
    }

    [Fact]
    public void GeneratedMatchStartsWithTheAoE2Opening()
    {
        GameData? data = TestWorld.TryLoadRealData();
        Assert.NotNull(data);

        Sim sim = new Sim(data!, Config(data!, 2, 5150, 96));

        int hq = 0, laborers = 0;
        for (int slot = 0; slot < sim.State.Entities.Count; slot++)
        {
            Entity? e = sim.State.Entities[slot];
            if (e == null || !e.IsAlive || e.PlayerId != 0) continue;
            UnitRole role = data!.Def(e.DefId).Role;
            if (role == UnitRole.Hq) hq++;
            if (role == UnitRole.Laborer) laborers++;
        }

        Assert.Equal(1, hq);
        Assert.Equal(3, laborers);
        Assert.Equal(200, sim.State.Players[0].Stock[SimConstants.RES_FOOD]);
    }

    private static bool[] Flood(MapGrid map, int start)
    {
        int n = map.W * map.H;
        bool[] seen = new bool[n];
        int[] queue = new int[n];
        int head = 0, tail = 0;

        seen[start] = true;
        queue[tail++] = start;

        while (head < tail)
        {
            int cur = queue[head++];
            int cx = cur % map.W, cy = cur / map.W;
            for (int k = 0; k < 8; k++)
            {
                int nx = cx + MapGrid.NeighborDx[k];
                int ny = cy + MapGrid.NeighborDy[k];
                if (!map.InBounds(nx, ny)) continue;
                int idx = ny * map.W + nx;
                if (seen[idx] || !map.IsPassable(nx, ny, MoveDomain.Foot)) continue;
                seen[idx] = true;
                queue[tail++] = idx;
            }
        }
        return seen;
    }
}
