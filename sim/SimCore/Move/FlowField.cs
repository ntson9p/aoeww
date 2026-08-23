using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// A whole-map Dijkstra flood toward one goal region. Armies follow these instead of each
/// unit owning a path (M3-T7).
/// </summary>
public sealed class FlowField
{
    public int Id;

    /// <summary>Packs the quantized goal tile, the movement domain and the map version at build time.</summary>
    public long GoalKey;

    public int GoalTile;
    public MoveDomain Domain;

    /// <summary>Cost to the goal in tenths of a tile; <see cref="UNREACHABLE"/> means no route.</summary>
    public ushort[] Integration = System.Array.Empty<ushort>();

    /// <summary>Neighbour index 0..7 (E,SE,S,SW,W,NW,N,NE) to step toward, or 255 at the goal / nowhere.</summary>
    public byte[] Dir = System.Array.Empty<byte>();

    public int BuiltMapVersion;
    public int LastUsedTick;
    public bool Built;

    public const ushort UNREACHABLE = 0xFFFF;

    public void Allocate(int tileCount)
    {
        if (Integration.Length != tileCount)
        {
            Integration = new ushort[tileCount];
            Dir = new byte[tileCount];
        }
    }

    /// <summary>Goal tiles are quantized to a 4-tile grid so nearby orders share one field.</summary>
    public static long MakeKey(int goalTile, int mapW, MoveDomain domain)
    {
        int gx = (goalTile % mapW) >> 2;
        int gy = (goalTile / mapW) >> 2;
        return ((long)gx << 24) | ((long)gy << 8) | (long)(byte)domain;
    }
}

/// <summary>
/// At most <see cref="SimConstants.FLOW_CACHE_SIZE"/> fields, one build per tick.
///
/// Serialized in full (integration values included): a field is NOT recomputable after the
/// fact, because it was built against an older map version and lazy invalidation lets stale
/// fields keep being used. Rebuilding at load would therefore change behaviour. See DECISIONS.md.
/// </summary>
public sealed class FlowFieldCache
{
    public List<FlowField> Fields = new();
    public int NextId = 1;

    /// <summary>Pending build requests, in submission order. One is serviced per tick.</summary>
    public List<long> BuildQueue = new();
    public List<int> BuildQueueGoalTile = new();
    public List<byte> BuildQueueDomain = new();

    public FlowField? Find(long key)
    {
        for (int i = 0; i < Fields.Count; i++)
            if (Fields[i].GoalKey == key) return Fields[i];
        return null;
    }

    public FlowField? ById(int id)
    {
        for (int i = 0; i < Fields.Count; i++)
            if (Fields[i].Id == id) return Fields[i];
        return null;
    }

    /// <summary>Evicts the least recently used field, breaking ties on the lower id (total order).</summary>
    public void EvictIfNeeded()
    {
        while (Fields.Count > SimConstants.FLOW_CACHE_SIZE)
        {
            int worst = 0;
            for (int i = 1; i < Fields.Count; i++)
            {
                FlowField a = Fields[i];
                FlowField b = Fields[worst];
                if (a.LastUsedTick < b.LastUsedTick || (a.LastUsedTick == b.LastUsedTick && a.Id < b.Id))
                    worst = i;
            }
            Fields.RemoveAt(worst);
        }
    }

    public void Enqueue(long key, int goalTile, MoveDomain domain)
    {
        for (int i = 0; i < BuildQueue.Count; i++)
            if (BuildQueue[i] == key) return;
        BuildQueue.Add(key);
        BuildQueueGoalTile.Add(goalTile);
        BuildQueueDomain.Add((byte)domain);
    }

    public void DequeueFront()
    {
        if (BuildQueue.Count == 0) return;
        BuildQueue.RemoveAt(0);
        BuildQueueGoalTile.RemoveAt(0);
        BuildQueueDomain.RemoveAt(0);
    }
}
