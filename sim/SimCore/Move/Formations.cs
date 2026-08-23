using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// Formation offset tables and slot assignment (M3-T6).
///
/// Offsets are generated deterministically from the unit count; the orientation basis is the
/// normalized (goal - centroid) vector, falling back to +X when that is zero. Slot assignment
/// is greedy nearest-free by (distance squared, slot index) over units pre-sorted by entity
/// slot — no dictionaries, no unstable sorts.
/// </summary>
public static class Formations
{
    public static Fix64 Spacing(Formation f)
    {
        switch (f)
        {
            case Formation.Box: return SimConstants.FORMATION_SPACING_BOX;
            case Formation.Staggered: return SimConstants.FORMATION_SPACING_STAGGERED;
            case Formation.Column: return SimConstants.FORMATION_SPACING_COLUMN;
            default: return SimConstants.FORMATION_SPACING_LINE;
        }
    }

    /// <summary>Row width for a formation of <paramref name="count"/> units.</summary>
    public static int RowWidth(Formation f, int count)
    {
        switch (f)
        {
            case Formation.Column: return 2;
            case Formation.Box:
            {
                int side = 1;
                while (side * side < count) side++;
                return side;
            }
            case Formation.Staggered: return SimMath.Max(1, SimConstants.FORMATION_ROW_WIDTH / 2);
            default: return SimConstants.FORMATION_ROW_WIDTH;
        }
    }

    /// <summary>
    /// Fills <paramref name="outOffsets"/> with <paramref name="count"/> offsets in formation
    /// space, already rotated into the world basis built from <paramref name="forward"/>.
    /// </summary>
    public static void ComputeOffsets(Formation f, int count, FixVec2 forward, List<FixVec2> outOffsets)
    {
        outOffsets.Clear();
        if (count <= 0) return;

        FixVec2 fwd = forward.NormalizedOr(FixVec2.UnitX);
        FixVec2 right = fwd.PerpCw();

        Fix64 spacing = Spacing(f);
        int width = RowWidth(f, count);
        if (width < 1) width = 1;

        for (int i = 0; i < count; i++)
        {
            int row = i / width;
            int col = i % width;

            // Center the row: columns run from -(width-1)/2 to +(width-1)/2 in half-steps.
            Fix64 lateral = Fix64.MulDiv(spacing, 2 * col - (width - 1), 2);
            Fix64 depth = -(spacing * row);

            if (f == Formation.Staggered && (row & 1) == 1)
            {
                // Offset every other rank by half a spacing: fewer bodies per blast circle.
                lateral = lateral + Fix64.MulDiv(spacing, 1, 2);
            }

            outOffsets.Add(right * lateral + fwd * depth);
        }
    }

    /// <summary>
    /// Assigns each unit (already in ascending entity-slot order) to one offset, greedily by
    /// (distance squared, slot index). <paramref name="assignment"/>[i] is the offset index
    /// chosen for units[i].
    /// </summary>
    public static void AssignSlots(SimState s, List<int> unitSlots, FixVec2 anchor,
                                   List<FixVec2> offsets, List<int> assignment)
    {
        assignment.Clear();
        int n = unitSlots.Count;
        if (n == 0) return;

        bool[] taken = new bool[offsets.Count];
        for (int i = 0; i < n; i++) assignment.Add(-1);

        for (int i = 0; i < n; i++)
        {
            Entity? e = s.EntityAt(unitSlots[i]);
            if (e == null) continue;

            int best = -1;
            Fix64 bestDist = Fix64.MaxValue;
            for (int k = 0; k < offsets.Count; k++)
            {
                if (taken[k]) continue;
                Fix64 dsq = FixVec2.DistanceSquared(e.Pos, anchor + offsets[k]);
                bool better = best < 0 || dsq < bestDist || (dsq == bestDist && k < best);
                if (better) { best = k; bestDist = dsq; }
            }
            if (best >= 0)
            {
                taken[best] = true;
                assignment[i] = best;
            }
        }
    }
}
