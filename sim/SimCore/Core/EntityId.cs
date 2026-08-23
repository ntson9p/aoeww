using System;

namespace Entrenched.Sim;

/// <summary>
/// A stable handle to an entity. <see cref="Slot"/> indexes <c>SimState.Entities</c>;
/// <see cref="Spawn"/> is a per-match monotonic counter that makes a reference to a
/// recycled slot detectably stale. Commands carry EntityIds, never Entity references.
/// </summary>
public readonly struct EntityId : IEquatable<EntityId>, IComparable<EntityId>
{
    public readonly int Slot;
    public readonly int Spawn;

    public EntityId(int slot, int spawn) { Slot = slot; Spawn = spawn; }

    public static readonly EntityId None = new(-1, 0);

    public bool IsNone => Slot < 0;

    public bool Equals(EntityId other) => Slot == other.Slot && Spawn == other.Spawn;
    public override bool Equals(object? obj) => obj is EntityId e && Equals(e);
    public override int GetHashCode() => (Slot * 397) ^ Spawn; // SIM-SAFE: value hash only; never persisted, never used for ordering

    public static bool operator ==(EntityId a, EntityId b) => a.Slot == b.Slot && a.Spawn == b.Spawn;
    public static bool operator !=(EntityId a, EntityId b) => a.Slot != b.Slot || a.Spawn != b.Spawn;

    /// <summary>Total order used as the final tiebreak in every sim comparer.</summary>
    public int CompareTo(EntityId other)
    {
        if (Slot != other.Slot) return Slot < other.Slot ? -1 : 1;
        if (Spawn != other.Spawn) return Spawn < other.Spawn ? -1 : 1;
        return 0;
    }
}
