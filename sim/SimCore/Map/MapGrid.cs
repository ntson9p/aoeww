using System.Collections.Generic;

namespace Entrenched.Sim;

public enum TerrainType : byte
{
    Grass = 0,
    Mud = 1,
    Forest = 2,
    /// <summary>v1: impassable to every domain. Boats are post-1.0.</summary>
    Water = 3,
    Road = 4,
    OilSeep = 5,
    OreField = 6,
    Chalk = 7,
}

/// <summary>Tile flag bits. Every mutation goes through <see cref="MapGrid.SetFlags"/> so MapVersion cannot be forgotten.</summary>
public static class TileFlag
{
    public const byte None = 0;
    /// <summary>A building, tree or cliff occupies this tile.</summary>
    public const byte BlockedStatic = 1 << 0;
    public const byte Forest = 1 << 1;
    /// <summary>Craters and foxholes: +1 ballistic armor for personnel, rough terrain for wheels.</summary>
    public const byte CoverLight = 1 << 2;
    public const byte Wire = 1 << 3;
    public const byte TrenchLine = 1 << 4;
    public const byte NoBuild = 1 << 5;
    /// <summary>A trench Crossing: removes the trench movement penalty and admits wheeled traffic.</summary>
    public const byte Crossing = 1 << 6;
}

/// <summary>
/// The terrain grid: struct-of-arrays, flat, indexed <c>y * W + x</c>.
///
/// <see cref="MapVersion"/> increments on ANY passability change (build, destroy, tree felled,
/// trench dug). Pathfinding caches key off it and path followers revalidate against it — a
/// forgotten bump is the classic "units walk through walls on one client only" desync.
/// </summary>
public sealed class MapGrid
{
    public int W;
    public int H;

    public byte[] Terrain = System.Array.Empty<byte>();
    public byte[] Flags = System.Array.Empty<byte>();
    public sbyte[] Elevation = System.Array.Empty<sbyte>();

    /// <summary>Slot of the building/tree entity occupying the tile, or -1. Mobile units never occupy tiles.</summary>
    public int[] OccupantSlot = System.Array.Empty<int>();

    /// <summary>Number of smoke clouds covering the tile. Non-zero blocks direct-fire line of sight.</summary>
    public byte[] SmokeCount = System.Array.Empty<byte>();

    public int MapVersion = 1;

    public int TileCount => W * H;

    public MapGrid() { }

    public MapGrid(int w, int h)
    {
        Allocate(w, h);
    }

    public void Allocate(int w, int h)
    {
        W = w; H = h;
        int n = w * h;
        Terrain = new byte[n];
        Flags = new byte[n];
        Elevation = new sbyte[n];
        OccupantSlot = new int[n];
        SmokeCount = new byte[n];
        for (int i = 0; i < n; i++) OccupantSlot[i] = -1;
        MapVersion = 1;
    }

    public int Index(int x, int y) => y * W + x;
    public int TileXOf(int index) => index % W;
    public int TileYOf(int index) => index / W;

    public bool InBounds(int x, int y) => x >= 0 && y >= 0 && x < W && y < H;
    public bool InBounds(int index) => index >= 0 && index < W * H;

    // ------------------------------------------------------------ passability ---

    /// <summary>
    /// Domain rules (M3-T1):
    /// Foot is blocked by static blockers and water.
    /// Wheeled is additionally blocked by trench lines (unless a Crossing) and by rough ground (craters).
    /// Tracked is like Foot but crosses wire and trenches, crushing them.
    /// </summary>
    public bool IsPassable(int x, int y, MoveDomain domain)
    {
        if (!InBounds(x, y)) return false;
        int i = y * W + x;
        byte f = Flags[i];
        if ((f & TileFlag.BlockedStatic) != 0) return false;
        if (Terrain[i] == (byte)TerrainType.Water) return false;

        if (domain == MoveDomain.Wheeled)
        {
            if ((f & TileFlag.TrenchLine) != 0 && (f & TileFlag.Crossing) == 0) return false;
            if ((f & TileFlag.CoverLight) != 0) return false;
        }
        return true;
    }

    public bool IsPassable(int index, MoveDomain domain)
    {
        if (!InBounds(index)) return false;
        return IsPassable(index % W, index / W, domain);
    }

    /// <summary>Movement cost multiplier applied by terrain and flags, as an integer ratio.</summary>
    public void TerrainSpeedRatio(int x, int y, MoveDomain domain, out int num, out int den)
    {
        num = 1; den = 1;
        if (!InBounds(x, y)) return;
        int i = y * W + x;
        byte f = Flags[i];

        if ((f & TileFlag.Wire) != 0 && domain == MoveDomain.Foot)
        {
            num *= SimConstants.WIRE_CROSS_SPEED_NUM;
            den *= SimConstants.WIRE_CROSS_SPEED_DEN;
        }
        if ((f & TileFlag.TrenchLine) != 0 && (f & TileFlag.Crossing) == 0
            && (domain == MoveDomain.Foot || domain == MoveDomain.Tracked))
        {
            num *= SimConstants.TRENCH_CROSS_SPEED_NUM;
            den *= SimConstants.TRENCH_CROSS_SPEED_DEN;
        }
        if ((f & TileFlag.CoverLight) != 0 && domain == MoveDomain.Wheeled)
        {
            num *= SimConstants.ROUGH_TERRAIN_WHEELED_NUM;
            den *= SimConstants.ROUGH_TERRAIN_WHEELED_DEN;
        }
        if (Terrain[i] == (byte)TerrainType.Mud)
        {
            num *= 4; den *= 5;
        }
    }

    // ---------------------------------------------------------------- mutation ---

    /// <summary>The ONE place tile flags change. Always bumps MapVersion when something actually changed.</summary>
    public void SetFlags(int x, int y, byte add, byte remove)
    {
        if (!InBounds(x, y)) return;
        int i = y * W + x;
        byte before = Flags[i];
        byte after = (byte)((before & (byte)~remove) | add);
        if (after == before) return;
        Flags[i] = after;
        MapVersion++;
    }

    public bool HasFlag(int x, int y, byte flag)
    {
        if (!InBounds(x, y)) return false;
        return (Flags[y * W + x] & flag) != 0;
    }

    public bool HasFlag(int index, byte flag)
    {
        if (!InBounds(index)) return false;
        return (Flags[index] & flag) != 0;
    }

    public sbyte ElevationAt(int x, int y)
    {
        if (!InBounds(x, y)) return 0;
        return Elevation[y * W + x];
    }

    public void StampFootprint(int originX, int originY, int w, int h, int slot, bool blocking)
    {
        bool changed = false;
        for (int y = originY; y < originY + h; y++)
        {
            for (int x = originX; x < originX + w; x++)
            {
                if (!InBounds(x, y)) continue;
                int i = y * W + x;
                OccupantSlot[i] = slot;
                if (blocking && (Flags[i] & TileFlag.BlockedStatic) == 0)
                {
                    Flags[i] |= TileFlag.BlockedStatic;
                    changed = true;
                }
            }
        }
        if (changed || !blocking) MapVersion++;
    }

    public void UnstampFootprint(int originX, int originY, int w, int h, bool wasBlocking)
    {
        for (int y = originY; y < originY + h; y++)
        {
            for (int x = originX; x < originX + w; x++)
            {
                if (!InBounds(x, y)) continue;
                int i = y * W + x;
                OccupantSlot[i] = -1;
                if (wasBlocking) Flags[i] &= unchecked((byte)~TileFlag.BlockedStatic);
            }
        }
        MapVersion++;
    }

    public bool FootprintFree(int originX, int originY, int w, int h, MoveDomain domain, bool requireNoBuild)
    {
        for (int y = originY; y < originY + h; y++)
        {
            for (int x = originX; x < originX + w; x++)
            {
                if (!InBounds(x, y)) return false;
                int i = y * W + x;
                if (OccupantSlot[i] >= 0) return false;
                if ((Flags[i] & TileFlag.BlockedStatic) != 0) return false;
                if (requireNoBuild && (Flags[i] & TileFlag.NoBuild) != 0) return false;
                if (Terrain[i] == (byte)TerrainType.Water) return false;
            }
        }
        return true;
    }

    // ------------------------------------------------------------- supercover ---

    /// <summary>
    /// The 8 neighbor offsets in the fixed scan order E, SE, S, SW, W, NW, N, NE.
    /// This order is a determinism contract: flow fields and ring searches break ties with it.
    /// </summary>
    public static readonly int[] NeighborDx = { 1, 1, 0, -1, -1, -1, 0, 1 };
    public static readonly int[] NeighborDy = { 0, 1, 1, 1, 0, -1, -1, -1 };

    /// <summary>Diagonal neighbor indices (1,3,5,7) need both adjacent orthogonals free: no corner cutting.</summary>
    public static bool IsDiagonal(int n) => (n & 1) == 1;

    /// <summary>
    /// Integer supercover walk: enumerates EVERY cell the segment crosses, including both cells
    /// at an exact corner crossing. Used for line of sight and path smoothing so the two agree.
    /// </summary>
    public void Supercover(int x0, int y0, int x1, int y1, List<int> outTiles)
    {
        outTiles.Clear();
        int dx = x1 - x0;
        int dy = y1 - y0;
        int nx = SimMath.Abs(dx);
        int ny = SimMath.Abs(dy);
        int signX = dx > 0 ? 1 : -1;
        int signY = dy > 0 ? 1 : -1;

        int px = x0, py = y0;
        if (InBounds(px, py)) outTiles.Add(py * W + px);

        int ix = 0, iy = 0;
        while (ix < nx || iy < ny)
        {
            // Compare (0.5 + ix) / nx against (0.5 + iy) / ny using exact integer cross-multiplication.
            long a = (long)(1 + 2 * ix) * ny;
            long b = (long)(1 + 2 * iy) * nx;
            if (a == b)
            {
                // Exact corner: emit both orthogonal neighbours so the walk is symmetric.
                if (InBounds(px + signX, py)) outTiles.Add(py * W + px + signX);
                if (InBounds(px, py + signY)) outTiles.Add((py + signY) * W + px);
                px += signX; ix++;
                py += signY; iy++;
            }
            else if (a < b)
            {
                px += signX; ix++;
            }
            else
            {
                py += signY; iy++;
            }
            if (InBounds(px, py)) outTiles.Add(py * W + px);
        }
    }

    /// <summary>True when every tile the segment crosses is passable for the domain.</summary>
    public bool LineIsPassable(int x0, int y0, int x1, int y1, MoveDomain domain, List<int> scratch)
    {
        Supercover(x0, y0, x1, y1, scratch);
        for (int i = 0; i < scratch.Count; i++)
        {
            int t = scratch[i];
            if (!IsPassable(t % W, t / W, domain)) return false;
        }
        return true;
    }

    /// <summary>Direct-fire line of sight: blocked by static blockers and by smoke, never by units.</summary>
    public bool LineOfSightClear(int x0, int y0, int x1, int y1, List<int> scratch)
    {
        Supercover(x0, y0, x1, y1, scratch);
        for (int i = 0; i < scratch.Count; i++)
        {
            int t = scratch[i];
            if (t == y0 * W + x0 || t == y1 * W + x1) continue;
            if ((Flags[t] & TileFlag.BlockedStatic) != 0) return false;
            if (SmokeCount[t] != 0) return false;
        }
        return true;
    }

    public MapGrid CloneShallowShape()
    {
        MapGrid g = new MapGrid();
        g.Allocate(W, H);
        return g;
    }
}
