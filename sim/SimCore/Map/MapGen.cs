using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// Deterministic, mirrored map generation (M3-T8).
///
/// FAIRNESS BY CONSTRUCTION (decision logged in DECISIONS.md): rather than rotating placements
/// around a circle — which needs a trig table and only lands exactly for 2 and 4 players — every
/// player's resources are generated ONCE in LOCAL coordinates and then transformed by that
/// player's own basis (forward = direction to map centre, right = its perpendicular). The basis
/// comes from normalizing an integer vector, so it is exact and angle-free, and every player
/// gets a bit-identical layout relative to their own facing regardless of player count.
///
/// All randomness comes from <c>new SimRng(seed, seq: 7)</c> — its own stream, so adding a call
/// here can never shift another subsystem's sequence.
/// </summary>
public static class MapGen
{
    public const ulong MAPGEN_STREAM = 7;
    public const int MAX_ATTEMPTS = 8;

    public sealed class Result
    {
        public FixVec2[] StartPositions = System.Array.Empty<FixVec2>();
        public bool Ok;
        public string Error = "";
        public int Attempts;
    }

    public static Result Generate(SimState s, GameData d, MatchConfig cfg)
    {
        Result result = new Result();

        for (int attempt = 0; attempt < MAX_ATTEMPTS; attempt++)
        {
            result.Attempts = attempt + 1;
            SimRng rng = new SimRng(cfg.Seed + (ulong)attempt, MAPGEN_STREAM);

            s.Map.Allocate(cfg.MapWidth, cfg.MapHeight);
            ClearEntities(s);

            MapScriptDef? script = cfg.MapScriptId >= 0 && cfg.MapScriptId < d.MapScripts.Length
                                 ? d.MapScripts[cfg.MapScriptId] : null;

            PaintBase(s, ref rng, script);
            FixVec2[] starts = PlaceStarts(s, ref rng, cfg, script);
            PlaceElevation(s, ref rng, script);
            PlacePerPlayer(s, d, ref rng, cfg, script, starts);
            PlaceGlobal(s, d, ref rng, cfg, script);

            if (Validate(s, starts))
            {
                result.StartPositions = starts;
                result.Ok = true;
                return result;
            }
        }

        result.Error = "map generation failed validation after " + MAX_ATTEMPTS +
                       " attempts — that is a generator bug, not a reason to widen the attempt count";
        return result;
    }

    private static void ClearEntities(SimState s)
    {
        s.Entities.Clear();
        s.FreeSlots.Clear();
    }

    // ----------------------------------------------------------------- base ---

    private static void PaintBase(SimState s, ref SimRng rng, MapScriptDef? script)
    {
        MapGrid map = s.Map;
        int n = map.W * map.H;
        for (int i = 0; i < n; i++)
        {
            // A light mud speckle so the ground reads as farmland rather than a billiard table.
            map.Terrain[i] = rng.NextInt(16) == 0 ? (byte)TerrainType.Mud : (byte)TerrainType.Grass;
        }
    }

    /// <summary>
    /// Start positions evenly spaced along the perimeter of a centred square ring. Exact integer
    /// arithmetic, and evenly spaced for any player count.
    /// </summary>
    private static FixVec2[] PlaceStarts(SimState s, ref SimRng rng, MatchConfig cfg, MapScriptDef? script)
    {
        MapGrid map = s.Map;
        int size = SimMath.Min(map.W, map.H);
        Fix64 frac = script != null ? script.PlayerRingRadiusFrac : Fix64.FromMilli(380);
        int radius = (Fix64.FromInt(size) * frac).RoundToInt();
        radius = SimMath.Clamp(radius, 8, size / 2 - 6);

        int jitter = script != null ? script.PlayerRingJitterTiles : 4;
        int count = SimMath.Max(1, cfg.PlayerCount);
        int perimeter = 8 * radius;

        int cx = map.W / 2;
        int cy = map.H / 2;

        FixVec2[] starts = new FixVec2[count];
        for (int i = 0; i < count; i++)
        {
            int p = (int)((long)i * perimeter / count);
            int lx, ly;
            if (p < 2 * radius) { lx = -radius + p; ly = -radius; }
            else if (p < 4 * radius) { lx = radius; ly = -radius + (p - 2 * radius); }
            else if (p < 6 * radius) { lx = radius - (p - 4 * radius); ly = radius; }
            else { lx = -radius; ly = radius - (p - 6 * radius); }

            int jx = jitter > 0 ? rng.NextRange(-jitter, jitter + 1) : 0;
            int jy = jitter > 0 ? rng.NextRange(-jitter, jitter + 1) : 0;

            int x = SimMath.Clamp(cx + lx + jx, 6, map.W - 7);
            int y = SimMath.Clamp(cy + ly + jy, 6, map.H - 7);
            starts[i] = FixVec2.TileCenter(x, y);
        }
        return starts;
    }

    // ------------------------------------------------------------ elevation ---

    /// <summary>
    /// Integer value noise on a coarse lattice, bilinearly interpolated in fixed point and banded
    /// to 0..7. Point-symmetric about the map centre so no player owns better ground than another.
    /// </summary>
    private static void PlaceElevation(SimState s, ref SimRng rng, MapScriptDef? script)
    {
        MapGrid map = s.Map;
        int amplitude = script != null ? script.ElevationAmplitude : 3;
        int feature = SimMath.Max(4, script != null ? script.ElevationFeatureSize : 24);
        if (amplitude <= 0) return;

        int lw = map.W / feature + 2;
        int lh = map.H / feature + 2;
        int[] lattice = new int[lw * lh];
        for (int i = 0; i < lattice.Length; i++) lattice[i] = rng.NextInt(amplitude + 1);

        for (int y = 0; y < map.H; y++)
        {
            for (int x = 0; x < map.W; x++)
            {
                // Only compute the first half; the mirror half copies, guaranteeing symmetry.
                int mx = map.W - 1 - x;
                int my = map.H - 1 - y;
                int here = y * map.W + x;
                int there = my * map.W + mx;
                if (there < here) continue;

                int gx = x / feature, gy = y / feature;
                Fix64 tx = Fix64.FromRatio(x - gx * feature, feature);
                Fix64 ty = Fix64.FromRatio(y - gy * feature, feature);

                int v00 = lattice[gy * lw + gx];
                int v10 = lattice[gy * lw + SimMath.Min(gx + 1, lw - 1)];
                int v01 = lattice[SimMath.Min(gy + 1, lh - 1) * lw + gx];
                int v11 = lattice[SimMath.Min(gy + 1, lh - 1) * lw + SimMath.Min(gx + 1, lw - 1)];

                Fix64 a = Fix64.Lerp(Fix64.FromInt(v00), Fix64.FromInt(v10), tx);
                Fix64 b = Fix64.Lerp(Fix64.FromInt(v01), Fix64.FromInt(v11), tx);
                int value = SimMath.Clamp(Fix64.Lerp(a, b, ty).RoundToInt(), 0, 7);

                map.Elevation[here] = (sbyte)value;
                map.Elevation[there] = (sbyte)value;
            }
        }
    }

    // ------------------------------------------------------------ per-player ---

    private struct LocalPlacement
    {
        public int Kind;
        public int DefId;
        public int Dx;
        public int Dy;
        public int Tiles;
    }

    /// <summary>
    /// Generates player 0's layout in LOCAL space once, then replays it for every player through
    /// that player's own basis. Identical relative layouts for everyone, by construction.
    /// </summary>
    private static void PlacePerPlayer(SimState s, GameData d, ref SimRng rng, MatchConfig cfg,
                                       MapScriptDef? script, FixVec2[] starts)
    {
        List<LocalPlacement> layout = new List<LocalPlacement>();
        List<MapFeature> features = script != null ? script.PerPlayer : DefaultPerPlayer(d);

        for (int f = 0; f < features.Count; f++)
        {
            MapFeature mf = features[f];
            for (int c = 0; c < mf.Count; c++)
            {
                int minR = SimMath.Max(2, mf.MinR);
                int maxR = SimMath.Max(minR + 1, mf.MaxR);

                // Rejection-sample a local offset inside the annulus.
                int dx = 0, dy = 0;
                for (int attempt = 0; attempt < 24; attempt++)
                {
                    dx = rng.NextRange(-maxR, maxR + 1);
                    dy = rng.NextRange(-maxR, maxR + 1);
                    int distSq = dx * dx + dy * dy;
                    if (distSq >= minR * minR && distSq <= maxR * maxR) break;
                }

                LocalPlacement lp;
                lp.Kind = mf.Kind;
                lp.DefId = mf.DefId;
                lp.Dx = dx;
                lp.Dy = dy;
                lp.Tiles = mf.Tiles;
                layout.Add(lp);
            }
        }

        MapGrid map = s.Map;
        FixVec2 center = FixVec2.TileCenter(map.W / 2, map.H / 2);

        for (int p = 0; p < starts.Length; p++)
        {
            FixVec2 forward = (center - starts[p]).NormalizedOr(FixVec2.UnitX);
            FixVec2 right = forward.PerpCw();

            for (int i = 0; i < layout.Count; i++)
            {
                LocalPlacement lp = layout[i];
                FixVec2 world = starts[p] + right * Fix64.FromInt(lp.Dx) + forward * Fix64.FromInt(lp.Dy);
                int tx = SimMath.Clamp(world.TileX, 1, map.W - 2);
                int ty = SimMath.Clamp(world.TileY, 1, map.H - 2);
                PlaceFeature(s, d, ref rng, lp.Kind, lp.DefId, tx, ty, lp.Tiles);
            }
        }
    }

    private static void PlaceGlobal(SimState s, GameData d, ref SimRng rng, MatchConfig cfg, MapScriptDef? script)
    {
        MapGrid map = s.Map;
        List<MapFeature> features = script != null ? script.Global : DefaultGlobal(d);
        int cx = map.W / 2, cy = map.H / 2;

        for (int f = 0; f < features.Count; f++)
        {
            MapFeature mf = features[f];
            int half = SimMath.Max(1, mf.Count / 2);

            for (int c = 0; c < half; c++)
            {
                int band = mf.Placement == 1 ? map.W / 8 : map.W / 4;
                int dx = rng.NextRange(-band, band + 1);
                int dy = rng.NextRange(-band, band + 1);

                int ax = SimMath.Clamp(cx + dx, 2, map.W - 3);
                int ay = SimMath.Clamp(cy + dy, 2, map.H - 3);
                PlaceFeature(s, d, ref rng, mf.Kind, mf.DefId, ax, ay, mf.Tiles);

                if (mf.Mirror)
                {
                    // Point reflection about the centre: exact, and symmetric for any team split.
                    int bx = SimMath.Clamp(map.W - 1 - ax, 2, map.W - 3);
                    int by = SimMath.Clamp(map.H - 1 - ay, 2, map.H - 3);
                    if (bx != ax || by != ay) PlaceFeature(s, d, ref rng, mf.Kind, mf.DefId, bx, by, mf.Tiles);
                }
            }

            // An odd count leaves exactly one feature dead centre, which is symmetric by definition.
            if ((mf.Count & 1) == 1) PlaceFeature(s, d, ref rng, mf.Kind, mf.DefId, cx, cy, mf.Tiles);
        }
    }

    private static void PlaceFeature(SimState s, GameData d, ref SimRng rng, int kind, int defId,
                                     int tx, int ty, int tiles)
    {
        MapGrid map = s.Map;
        switch (kind)
        {
            case 2:   // forest blob: seeded random walk
            {
                int treeDef = defId >= 0 ? defId : d.DefId("tree");
                if (treeDef < 0) return;
                int x = tx, y = ty;
                int budget = SimMath.Clamp(tiles, 4, 400);
                for (int i = 0; i < budget; i++)
                {
                    if (map.InBounds(x, y) && map.OccupantSlot[y * map.W + x] < 0
                        && !map.HasFlag(x, y, TileFlag.BlockedStatic))
                    {
                        map.Terrain[y * map.W + x] = (byte)TerrainType.Forest;
                        EntitySetup.SpawnNode(s, d, treeDef, x, y);
                    }
                    int step = rng.NextInt(8);
                    x = SimMath.Clamp(x + MapGrid.NeighborDx[step], 1, map.W - 2);
                    y = SimMath.Clamp(y + MapGrid.NeighborDy[step], 1, map.H - 2);
                }
                break;
            }
            case 4:   // oil seep: TERRAIN, so a Derrick can be built on it
            {
                for (int y = ty; y <= ty + 1; y++)
                    for (int x = tx; x <= tx + 1; x++)
                        if (map.InBounds(x, y)) map.Terrain[y * map.W + x] = (byte)TerrainType.OilSeep;
                break;
            }
            default:  // ore, berries, junction, cattle, deer — a single node entity
            {
                if (defId < 0) return;
                if (!map.InBounds(tx, ty)) return;
                if (map.OccupantSlot[ty * map.W + tx] >= 0) return;

                EntityDef def = d.Def(defId);
                if (def.Kind == EntityKind.Building)
                    EntitySetup.SpawnBuilding(s, d, defId, s.GaiaPlayerIndex, tx, ty, false, 0);
                else
                    EntitySetup.SpawnNode(s, d, defId, tx, ty);
                break;
            }
        }
    }

    private static List<MapFeature> DefaultPerPlayer(GameData d)
    {
        List<MapFeature> list = new List<MapFeature>();
        AddFeature(list, 0, d.DefId("ore_field"), 2, 8, 14, 0);
        AddFeature(list, 1, d.DefId("berry_bush"), 4, 5, 9, 0);
        AddFeature(list, 2, d.DefId("tree"), 3, 6, 16, 40);
        AddFeature(list, 5, d.DefId("cattle"), 4, 4, 10, 0);
        AddFeature(list, 6, d.DefId("deer"), 3, 10, 18, 0);
        AddFeature(list, 4, -1, 1, 12, 18, 0);
        return list;
    }

    private static List<MapFeature> DefaultGlobal(GameData d)
    {
        List<MapFeature> list = new List<MapFeature>();
        AddFeature(list, 3, d.DefId("rail_junction"), 3, 0, 0, 0);
        AddFeature(list, 2, d.DefId("tree"), 6, 0, 0, 30);
        return list;
    }

    private static void AddFeature(List<MapFeature> list, int kind, int defId, int count, int minR, int maxR, int tiles)
    {
        MapFeature f = default;
        f.Kind = (byte)kind;
        f.DefId = defId;
        f.Count = count;
        f.MinR = minR;
        f.MaxR = maxR;
        f.Tiles = tiles;
        f.Mirror = true;
        list.Add(f);
    }

    // ----------------------------------------------------------- validation ---

    /// <summary>
    /// Flood fill on foot from start 0. Every other start must be reachable; if not, the map is
    /// regenerated with seed+1. Failing all attempts is a generator bug and reports as one.
    /// </summary>
    private static bool Validate(SimState s, FixVec2[] starts)
    {
        if (starts.Length == 0) return true;
        MapGrid map = s.Map;
        int n = map.W * map.H;

        // Clear any blockers sitting exactly on a start tile before testing reachability.
        for (int i = 0; i < starts.Length; i++)
        {
            int sx = starts[i].TileX, sy = starts[i].TileY;
            for (int y = sy - 3; y <= sy + 3; y++)
                for (int x = sx - 3; x <= sx + 3; x++)
                    if (map.InBounds(x, y) && map.HasFlag(x, y, TileFlag.BlockedStatic))
                        ClearBlocker(s, x, y);
        }

        bool[] seen = new bool[n];
        int[] queue = new int[n];
        int head = 0, tail = 0;

        int startIndex = starts[0].TileY * map.W + starts[0].TileX;
        if (!map.IsPassable(startIndex % map.W, startIndex / map.W, MoveDomain.Foot)) return false;
        seen[startIndex] = true;
        queue[tail++] = startIndex;

        while (head < tail)
        {
            int cur = queue[head++];
            int cxx = cur % map.W, cyy = cur / map.W;
            for (int k = 0; k < 8; k++)
            {
                int nx = cxx + MapGrid.NeighborDx[k];
                int ny = cyy + MapGrid.NeighborDy[k];
                if (!map.InBounds(nx, ny)) continue;
                int idx = ny * map.W + nx;
                if (seen[idx]) continue;
                if (!map.IsPassable(nx, ny, MoveDomain.Foot)) continue;
                seen[idx] = true;
                queue[tail++] = idx;
            }
        }

        for (int i = 1; i < starts.Length; i++)
        {
            int idx = starts[i].TileY * map.W + starts[i].TileX;
            if (!seen[idx]) return false;
        }
        return true;
    }

    private static void ClearBlocker(SimState s, int x, int y)
    {
        MapGrid map = s.Map;
        int index = y * map.W + x;
        int slot = map.OccupantSlot[index];
        if (slot >= 0 && slot < s.Entities.Count && s.Entities[slot] != null)
        {
            s.Entities[slot] = null;
            s.FreeSlots.Add(slot);
        }
        map.OccupantSlot[index] = -1;
        map.SetFlags(x, y, TileFlag.None, (byte)(TileFlag.BlockedStatic | TileFlag.Forest));
        if (map.Terrain[index] == (byte)TerrainType.Forest) map.Terrain[index] = (byte)TerrainType.Grass;
    }
}
