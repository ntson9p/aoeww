using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// Scenario tag to entity mapping (M9). Kept as parallel sorted lists rather than a
/// dictionary so that iteration order is defined by data, not by hashing.
/// </summary>
public sealed class TagMap
{
    /// <summary>Tag ids, ascending. Resolved from strings at scenario load time.</summary>
    public List<int> TagIds = new();

    /// <summary>Entities per tag, index-aligned with <see cref="TagIds"/>.</summary>
    public List<List<EntityId>> Entities = new();

    public int IndexOf(int tagId)
    {
        int lo = 0, hi = TagIds.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            int v = TagIds[mid];
            if (v == tagId) return mid;
            if (v < tagId) lo = mid + 1; else hi = mid - 1;
        }
        return -1;
    }

    public List<EntityId>? Get(int tagId)
    {
        int i = IndexOf(tagId);
        return i < 0 ? null : Entities[i];
    }

    public void Add(int tagId, EntityId id)
    {
        int i = IndexOf(tagId);
        if (i < 0)
        {
            int insert = 0;
            while (insert < TagIds.Count && TagIds[insert] < tagId) insert++;
            TagIds.Insert(insert, tagId);
            Entities.Insert(insert, new List<EntityId>());
            i = insert;
        }
        Entities[i].Add(id);
    }
}

/// <summary>Per-trigger runtime state (M9-T3). Serialized so a mid-mission save resumes exactly.</summary>
public struct TriggerRuntime
{
    public int TriggerId;
    public bool Enabled;
    public bool Fired;
    /// <summary>Armed state for edge-triggered conditions (UnitEnteredArea and friends).</summary>
    public bool Armed;
    public int LastFiredTick;
}

/// <summary>A named countdown started by a trigger effect (M9 StartCountdown / CountdownExpired).</summary>
public struct ScenarioCountdown
{
    public int Id;
    public int TicksLeft;
    public bool Expired;
    public int LabelKey;
}
