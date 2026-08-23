namespace Entrenched.Sim;

/// <summary>
/// Working memory for the Dijkstra flood. Lives on SimState (never shared between Sim
/// instances) and is never serialized: a flood is a pure function of (map, goal).
/// </summary>
public sealed class FlowWork
{
    public int[] HeapNode = System.Array.Empty<int>();
    public int[] HeapCost = System.Array.Empty<int>();
    public int Count;

    public void Ensure(int tiles)
    {
        if (HeapNode.Length < tiles + 8)
        {
            HeapNode = new int[tiles + 8];
            HeapCost = new int[tiles + 8];
        }
    }
}

/// <summary>
/// Builds one flow field: a multi-source Dijkstra flood from the goal region over the whole map.
/// One build per tick, maximum — a 220-square flood is 1-2 ms and armies do not need it sooner.
/// </summary>
public static class FlowFieldBuilder
{
    public static void Build(SimState s, FlowField field, MapGrid map, int goalTile, MoveDomain domain)
    {
        int w = map.W, h = map.H;
        int tiles = w * h;
        field.Allocate(tiles);
        field.GoalTile = goalTile;
        field.Domain = domain;
        field.BuiltMapVersion = map.MapVersion;
        field.Built = true;

        for (int i = 0; i < tiles; i++) { field.Integration[i] = FlowField.UNREACHABLE; field.Dir[i] = 255; }

        FlowWork wk = s.FlowScratch;
        wk.Ensure(tiles);
        wk.Count = 0;

        int gx = goalTile % w;
        int gy = goalTile / w;

        // The goal may itself be blocked (attacking a building): seed the passable ring around it.
        if (map.IsPassable(gx, gy, domain))
        {
            field.Integration[goalTile] = 0;
            Push(wk, goalTile, 0);
        }
        else
        {
            for (int n = 0; n < 8; n++)
            {
                int nx = gx + MapGrid.NeighborDx[n];
                int ny = gy + MapGrid.NeighborDy[n];
                if (!map.IsPassable(nx, ny, domain)) continue;
                int idx = ny * w + nx;
                field.Integration[idx] = 0;
                Push(wk, idx, 0);
            }
        }

        while (wk.Count > 0)
        {
            int node;
            int cost;
            Pop(wk, out node, out cost);
            if (cost > field.Integration[node]) continue;   // stale entry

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
                    if (!map.IsPassable(nx, ny0, domain)) continue;
                    if (!map.IsPassable(nx0, ny, domain)) continue;
                }

                int step = MapGrid.IsDiagonal(n) ? SimConstants.STEP_COST_DIAGONAL : SimConstants.STEP_COST_STRAIGHT;
                int next = cost + step;
                if (next >= FlowField.UNREACHABLE) continue;

                int nb = ny * w + nx;
                if (next >= field.Integration[nb]) continue;
                field.Integration[nb] = (ushort)next;
                Push(wk, nb, next);
            }
        }

        // Direction pass: for each tile pick the neighbour with the lowest integration value,
        // scanning in the fixed order E,SE,S,SW,W,NW,N,NE so ties resolve identically everywhere.
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (field.Integration[i] == FlowField.UNREACHABLE) continue;
                if (field.Integration[i] == 0) { field.Dir[i] = 255; continue; }

                int best = -1;
                int bestCost = field.Integration[i];
                for (int n = 0; n < 8; n++)
                {
                    int nx = x + MapGrid.NeighborDx[n];
                    int ny = y + MapGrid.NeighborDy[n];
                    if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                    if (!map.IsPassable(nx, ny, domain)) continue;
                    if (MapGrid.IsDiagonal(n))
                    {
                        if (!map.IsPassable(nx, y, domain)) continue;
                        if (!map.IsPassable(x, ny, domain)) continue;
                    }
                    int c = field.Integration[ny * w + nx];
                    if (c < bestCost) { bestCost = c; best = n; }
                }
                field.Dir[i] = best < 0 ? (byte)255 : (byte)best;
            }
        }
    }

    // Binary min-heap keyed (cost, node) — a total order, so the flood is reproducible.
    private static void Push(FlowWork wk, int node, int cost)
    {
        int i = wk.Count;
        if (i >= wk.HeapNode.Length) return;
        wk.Count++;
        wk.HeapNode[i] = node; wk.HeapCost[i] = cost;
        while (i > 0)
        {
            int p = (i - 1) >> 1;
            if (Less(wk, i, p)) { Swap(wk, i, p); i = p; } else break;
        }
    }

    private static void Pop(FlowWork wk, out int node, out int cost)
    {
        node = wk.HeapNode[0];
        cost = wk.HeapCost[0];
        wk.Count--;
        if (wk.Count > 0)
        {
            wk.HeapNode[0] = wk.HeapNode[wk.Count];
            wk.HeapCost[0] = wk.HeapCost[wk.Count];
            int i = 0;
            while (true)
            {
                int l = 2 * i + 1, r = l + 1, smallest = i;
                if (l < wk.Count && Less(wk, l, smallest)) smallest = l;
                if (r < wk.Count && Less(wk, r, smallest)) smallest = r;
                if (smallest == i) break;
                Swap(wk, i, smallest);
                i = smallest;
            }
        }
    }

    private static bool Less(FlowWork wk, int a, int b)
    {
        if (wk.HeapCost[a] != wk.HeapCost[b]) return wk.HeapCost[a] < wk.HeapCost[b];
        return wk.HeapNode[a] < wk.HeapNode[b];
    }

    private static void Swap(FlowWork wk, int a, int b)
    {
        int n = wk.HeapNode[a]; wk.HeapNode[a] = wk.HeapNode[b]; wk.HeapNode[b] = n;
        int c = wk.HeapCost[a]; wk.HeapCost[a] = wk.HeapCost[b]; wk.HeapCost[b] = c;
    }

    /// <summary>Services at most one queued build per tick (M3-T7 budget).</summary>
    public static void ServiceQueue(SimState s)
    {
        FlowFieldCache cache = s.FlowCache;
        int builds = 0;
        while (cache.BuildQueue.Count > 0 && builds < SimConstants.FLOW_BUILDS_PER_TICK)
        {
            long key = cache.BuildQueue[0];
            int goalTile = cache.BuildQueueGoalTile[0];
            MoveDomain domain = (MoveDomain)cache.BuildQueueDomain[0];
            cache.DequeueFront();

            FlowField? existing = cache.Find(key);
            if (existing == null)
            {
                existing = new FlowField { Id = cache.NextId++, GoalKey = key };
                cache.Fields.Add(existing);
            }
            Build(s, existing, s.Map, goalTile, domain);
            existing.LastUsedTick = s.Tick;
            cache.EvictIfNeeded();
            builds++;
        }
    }
}
