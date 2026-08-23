namespace Entrenched.Sim;

/// <summary>
/// A uniform-grid spatial index over mobile entities, one bucket per tile.
///
/// Rebuilt from scratch every tick by inserting in ascending slot order, so the intrusive
/// chains are identical on every machine. Pure derived data: never serialized, never hashed.
/// Reused by soft collision (M3-T5), target acquisition (M4-T2) and the AI's queries (M7).
/// </summary>
public sealed class SpatialIndex
{
    private int _w;
    private int _h;

    /// <summary>First slot in each tile bucket, or -1.</summary>
    public int[] BucketHead = System.Array.Empty<int>();

    /// <summary>Next slot in the same bucket, or -1. Indexed by entity slot.</summary>
    public int[] NextInBucket = System.Array.Empty<int>();

    public int Width => _w;
    public int Height => _h;

    public void EnsureCapacity(int w, int h, int slotCount)
    {
        if (_w != w || _h != h || BucketHead.Length != w * h)
        {
            _w = w; _h = h;
            BucketHead = new int[w * h];
        }
        if (NextInBucket.Length < slotCount)
        {
            int n = NextInBucket.Length == 0 ? 256 : NextInBucket.Length;
            while (n < slotCount) n *= 2;
            NextInBucket = new int[n];
        }
    }

    /// <summary>
    /// Rebuild. Insertion is in ascending slot order and each bucket is a push-front chain,
    /// so chains read back in DESCENDING slot order — callers that care sort with a total order.
    /// </summary>
    public void Rebuild(SimState state)
    {
        MapGrid map = state.Map;
        EnsureCapacity(map.W, map.H, state.Entities.Count);

        for (int i = 0; i < BucketHead.Length; i++) BucketHead[i] = -1;
        for (int i = 0; i < state.Entities.Count; i++) NextInBucket[i] = -1;

        for (int slot = 0; slot < state.Entities.Count; slot++)
        {
            Entity? e = state.Entities[slot];
            if (e == null) continue;
            if (!e.IsAlive) continue;
            if (e.Projectile != null || e.Gas != null) continue;
            if (!e.GarrisonedIn.IsNone) continue;

            int tx = e.Pos.TileX;
            int ty = e.Pos.TileY;
            if (tx < 0 || ty < 0 || tx >= map.W || ty >= map.H) continue;

            int b = ty * map.W + tx;
            NextInBucket[slot] = BucketHead[b];
            BucketHead[b] = slot;
        }
    }

    public int Head(int tileX, int tileY)
    {
        if (tileX < 0 || tileY < 0 || tileX >= _w || tileY >= _h) return -1;
        return BucketHead[tileY * _w + tileX];
    }

    /// <summary>
    /// Collects entity slots whose tile lies inside the axis-aligned tile box, in ASCENDING
    /// slot order (the caller receives a sorted list, which removes a whole class of tie bugs).
    /// </summary>
    public void QueryBox(int minX, int minY, int maxX, int maxY, System.Collections.Generic.List<int> outSlots)
    {
        outSlots.Clear();
        if (minX < 0) minX = 0;
        if (minY < 0) minY = 0;
        if (maxX >= _w) maxX = _w - 1;
        if (maxY >= _h) maxY = _h - 1;

        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                for (int s = BucketHead[y * _w + x]; s >= 0; s = NextInBucket[s]) outSlots.Add(s);
            }
        }
        outSlots.Sort();
    }

    /// <summary>Convenience: everything within <paramref name="radiusTiles"/> of a world position (box pre-filter).</summary>
    public void QueryRadius(FixVec2 center, Fix64 radiusTiles, System.Collections.Generic.List<int> outSlots)
    {
        int r = radiusTiles.CeilToInt();
        int cx = center.TileX;
        int cy = center.TileY;
        QueryBox(cx - r, cy - r, cx + r, cy + r, outSlots);
    }
}
