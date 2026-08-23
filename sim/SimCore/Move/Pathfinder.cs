using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// Reusable A* working memory. Lives on <see cref="SimState"/> (so two Sim instances in one
/// process never share it) but is NOT serialized: its contents are cleared by a version stamp
/// at the start of every search and can therefore never influence a later tick.
/// </summary>
public sealed class PathScratch
{
    public int[] GCost = System.Array.Empty<int>();
    public int[] CameFrom = System.Array.Empty<int>();
    public int[] Stamp = System.Array.Empty<int>();
    public int CurrentStamp;

    // Binary min-heap over parallel arrays; key is (f, h, node) which is a total order.
    public int[] HeapNode = System.Array.Empty<int>();
    public int[] HeapF = System.Array.Empty<int>();
    public int[] HeapH = System.Array.Empty<int>();
    public int[] HeapG = System.Array.Empty<int>();
    public int HeapCount;

    public readonly List<int> Line = new();
    public readonly List<int> TilePath = new();

    public void Ensure(int tileCount)
    {
        if (GCost.Length < tileCount)
        {
            GCost = new int[tileCount];
            CameFrom = new int[tileCount];
            Stamp = new int[tileCount];
            CurrentStamp = 0;
        }
        int heapCap = tileCount + 8;
        if (HeapNode.Length < heapCap)
        {
            HeapNode = new int[heapCap];
            HeapF = new int[heapCap];
            HeapH = new int[heapCap];
            HeapG = new int[heapCap];
        }
    }
}

/// <summary>
/// Grid A*, 8-directional, integer costs 10/14, octile heuristic — admissible and consistent.
///
/// Determinism notes that are NOT optional:
///  - the open list's key is (f, h, tileIndex): without the third term two equal-f nodes can pop
///    in different orders on different machines, which produces different paths and a desync;
///  - budgets are counted in node expansions, never in milliseconds;
///  - an unreachable or blocked goal returns the best partial path (AoE2 "walk as close as you can").
/// </summary>
public static class Pathfinder
{
    /// <summary>
    /// Runs one search. Returns the number of node expansions consumed so the caller can
    /// account for the per-tick budget.
    /// </summary>
    public static int Search(MapGrid map, PathScratch sc, int startX, int startY, int goalX, int goalY,
                             MoveDomain domain, int maxExpansions,
                             List<FixVec2> outWaypoints, out PathOutcome outcome)
    {
        outWaypoints.Clear();
        outcome = PathOutcome.Failed;

        int w = map.W;
        int h = map.H;
        if (!map.InBounds(startX, startY) || !map.InBounds(goalX, goalY)) return 0;

        sc.Ensure(w * h);
        sc.CurrentStamp++;
        sc.HeapCount = 0;

        int start = startY * w + startX;
        int goal = goalY * w + goalX;

        if (start == goal)
        {
            outcome = PathOutcome.Success;
            return 0;
        }

        int hStart = Heuristic(startX, startY, goalX, goalY);
        sc.Stamp[start] = sc.CurrentStamp;
        sc.GCost[start] = 0;
        sc.CameFrom[start] = -1;
        HeapPush(sc, start, hStart, hStart, 0);

        int bestNode = start;
        int bestH = hStart;
        int expansions = 0;
        bool reached = false;

        while (sc.HeapCount > 0 && expansions < maxExpansions)
        {
            int node;
            int nodeG;
            HeapPop(sc, out node, out nodeG);

            // Stale heap entry (a better g was found after this one was pushed).
            if (sc.Stamp[node] != sc.CurrentStamp || nodeG > sc.GCost[node]) continue;

            if (node == goal) { reached = true; bestNode = node; break; }

            expansions++;

            int nx0 = node % w;
            int ny0 = node / w;

            for (int n = 0; n < 8; n++)
            {
                int nx = nx0 + MapGrid.NeighborDx[n];
                int ny = ny0 + MapGrid.NeighborDy[n];
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                if (!map.IsPassable(nx, ny, domain)) continue;

                if (MapGrid.IsDiagonal(n))
                {
                    // No corner cutting: both adjacent orthogonals must be open.
                    if (!map.IsPassable(nx, ny0, domain)) continue;
                    if (!map.IsPassable(nx0, ny, domain)) continue;
                }

                int step = MapGrid.IsDiagonal(n) ? SimConstants.STEP_COST_DIAGONAL : SimConstants.STEP_COST_STRAIGHT;
                int nb = ny * w + nx;
                int tentative = sc.GCost[node] + step;

                if (sc.Stamp[nb] == sc.CurrentStamp && tentative >= sc.GCost[nb]) continue;

                sc.Stamp[nb] = sc.CurrentStamp;
                sc.GCost[nb] = tentative;
                sc.CameFrom[nb] = node;

                int hh = Heuristic(nx, ny, goalX, goalY);
                HeapPush(sc, nb, tentative + hh, hh, tentative);

                // Best-so-far for the partial-path fallback: lowest h, ties on lower tile index.
                if (hh < bestH || (hh == bestH && nb < bestNode))
                {
                    bestH = hh;
                    bestNode = nb;
                }
            }
        }

        int endNode = reached ? goal : bestNode;
        if (sc.Stamp[endNode] != sc.CurrentStamp) return expansions;

        BuildTilePath(sc, endNode);
        if (sc.TilePath.Count == 0) return expansions;

        Smooth(map, sc, domain, outWaypoints);
        outcome = reached ? PathOutcome.Success : PathOutcome.Partial;
        return expansions;
    }

    private static int Heuristic(int x, int y, int gx, int gy) => SimMath.Octile10(gx - x, gy - y);

    private static void BuildTilePath(PathScratch sc, int endNode)
    {
        sc.TilePath.Clear();
        int node = endNode;
        int guard = 0;
        while (node >= 0 && guard++ < 1 << 20)
        {
            sc.TilePath.Add(node);
            node = sc.CameFrom[node];
        }
        // Reverse in place: the walk above went goal to start.
        int i = 0, j = sc.TilePath.Count - 1;
        while (i < j)
        {
            int t = sc.TilePath[i];
            sc.TilePath[i] = sc.TilePath[j];
            sc.TilePath[j] = t;
            i++; j--;
        }
    }

    /// <summary>
    /// Greedy string-pull. From waypoint i, advance j while the supercover line i to j is fully
    /// passable; emit j-1. Using the SAME supercover walk the line-of-sight test uses means
    /// smoothing can never produce a path that crosses a tile the sim considers blocked.
    /// </summary>
    private static void Smooth(MapGrid map, PathScratch sc, MoveDomain domain, List<FixVec2> outWaypoints)
    {
        List<int> tiles = sc.TilePath;
        int w = map.W;
        int i = 0;

        while (i < tiles.Count - 1)
        {
            int furthest = i + 1;
            for (int j = i + 2; j < tiles.Count; j++)
            {
                int ax = tiles[i] % w, ay = tiles[i] / w;
                int bx = tiles[j] % w, by = tiles[j] / w;
                if (!map.LineIsPassable(ax, ay, bx, by, domain, sc.Line)) break;
                furthest = j;
            }
            outWaypoints.Add(FixVec2.TileCenter(tiles[furthest] % w, tiles[furthest] / w));
            i = furthest;
        }
    }

    // ------------------------------------------------------------------ heap ---

    private static void HeapPush(PathScratch sc, int node, int f, int hh, int g)
    {
        int i = sc.HeapCount;
        if (i >= sc.HeapNode.Length) return;   // guard: never grow inside a tick
        sc.HeapCount++;
        sc.HeapNode[i] = node; sc.HeapF[i] = f; sc.HeapH[i] = hh; sc.HeapG[i] = g;

        while (i > 0)
        {
            int parent = (i - 1) >> 1;
            if (Less(sc, i, parent)) { Swap(sc, i, parent); i = parent; }
            else break;
        }
    }

    private static void HeapPop(PathScratch sc, out int node, out int g)
    {
        node = sc.HeapNode[0];
        g = sc.HeapG[0];
        sc.HeapCount--;
        if (sc.HeapCount > 0)
        {
            sc.HeapNode[0] = sc.HeapNode[sc.HeapCount];
            sc.HeapF[0] = sc.HeapF[sc.HeapCount];
            sc.HeapH[0] = sc.HeapH[sc.HeapCount];
            sc.HeapG[0] = sc.HeapG[sc.HeapCount];

            int i = 0;
            while (true)
            {
                int l = 2 * i + 1;
                int r = l + 1;
                int smallest = i;
                if (l < sc.HeapCount && Less(sc, l, smallest)) smallest = l;
                if (r < sc.HeapCount && Less(sc, r, smallest)) smallest = r;
                if (smallest == i) break;
                Swap(sc, i, smallest);
                i = smallest;
            }
        }
    }

    /// <summary>Total order: f, then h, then tile index. The third term is what makes A* deterministic.</summary>
    private static bool Less(PathScratch sc, int a, int b)
    {
        if (sc.HeapF[a] != sc.HeapF[b]) return sc.HeapF[a] < sc.HeapF[b];
        if (sc.HeapH[a] != sc.HeapH[b]) return sc.HeapH[a] < sc.HeapH[b];
        return sc.HeapNode[a] < sc.HeapNode[b];
    }

    private static void Swap(PathScratch sc, int a, int b)
    {
        int n = sc.HeapNode[a]; sc.HeapNode[a] = sc.HeapNode[b]; sc.HeapNode[b] = n;
        int f = sc.HeapF[a]; sc.HeapF[a] = sc.HeapF[b]; sc.HeapF[b] = f;
        int hh = sc.HeapH[a]; sc.HeapH[a] = sc.HeapH[b]; sc.HeapH[b] = hh;
        int g = sc.HeapG[a]; sc.HeapG[a] = sc.HeapG[b]; sc.HeapG[b] = g;
    }

    // -------------------------------------------------------------- utilities ---

    /// <summary>
    /// Nearest passable tile to a target, scanned in expanding rings with a fixed order.
    /// Used when an order lands on a blocked tile (attacking a building, rally on a wall).
    /// </summary>
    public static bool NearestPassable(MapGrid map, int x, int y, MoveDomain domain, int maxRadius,
                                       out int outX, out int outY)
    {
        if (map.IsPassable(x, y, domain)) { outX = x; outY = y; return true; }
        for (int r = 1; r <= maxRadius; r++)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (SimMath.Max(SimMath.Abs(dx), SimMath.Abs(dy)) != r) continue;
                    int nx = x + dx, ny = y + dy;
                    if (map.IsPassable(nx, ny, domain)) { outX = nx; outY = ny; return true; }
                }
            }
        }
        outX = x; outY = y;
        return false;
    }
}
