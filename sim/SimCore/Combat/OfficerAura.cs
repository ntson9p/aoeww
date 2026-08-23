namespace Entrenched.Sim;

/// <summary>
/// Officer aura lookup (DESIGN 8.3 / open question 3, resolved: NEAREST officer only, auras
/// never stack). Walks the spatial buckets directly so it allocates nothing and cannot collide
/// with a caller's scratch buffer.
/// </summary>
public static class OfficerAura
{
    /// <summary>Returns the slot of the nearest friendly Officer in range, or -1.</summary>
    public static int NearestOfficerSlot(SimState s, GameData d, Entity e)
    {
        if (e.PlayerId < 0 || e.PlayerId >= s.Players.Length) return -1;

        Fix64 radius = SimConstants.OFFICER_AURA_RADIUS;
        Fix64 radiusSq = radius * radius;
        int r = radius.CeilToInt();
        int cx = e.Pos.TileX;
        int cy = e.Pos.TileY;

        int bestSlot = -1;
        Fix64 bestDistSq = Fix64.MaxValue;

        for (int y = cy - r; y <= cy + r; y++)
        {
            for (int x = cx - r; x <= cx + r; x++)
            {
                for (int slot = s.Spatial.Head(x, y); slot >= 0; slot = s.Spatial.NextInBucket[slot])
                {
                    Entity? o = s.Entities[slot];
                    if (o == null || !o.IsAlive) continue;
                    if (o.PlayerId != e.PlayerId) continue;
                    if (d.Def(o.DefId).Role != UnitRole.Officer) continue;

                    Fix64 dsq = FixVec2.DistanceSquared(o.Pos, e.Pos);
                    if (dsq > radiusSq) continue;

                    // Total order: nearer wins, ties break on the lower slot.
                    bool better = bestSlot < 0 || dsq < bestDistSq || (dsq == bestDistSq && slot < bestSlot);
                    if (better)
                    {
                        bestSlot = slot;
                        bestDistSq = dsq;
                    }
                }
            }
        }
        return bestSlot;
    }

    public static bool IsUnderAura(SimState s, GameData d, Entity e) => NearestOfficerSlot(s, d, e) >= 0;
}
