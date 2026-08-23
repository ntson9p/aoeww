namespace Entrenched.Sim;

/// <summary>
/// AoE2-style soft push, NOT RVO/ORCA (rejected in DECISIONS.md: float-native, high complexity,
/// fidelity we do not need).
///
/// One iteration per tick over a uniform 1-tile bucket grid. Each pair is visited exactly once
/// by only scanning the E/S/SE/NE half-neighbourhood, and pairs are processed in ascending slot
/// order, so the result is identical everywhere. Residual overlap resolves over the next few
/// ticks — that squishiness is the intended AoE2 feel.
/// </summary>
public static class CollisionSystem
{
    // Half-neighbourhood: self, E, SE, S, SW(as NE from the other side is covered) — see below.
    private static readonly int[] NeighborX = { 0, 1, 1, 0, -1 };
    private static readonly int[] NeighborY = { 0, 0, 1, 1, 1 };

    public static void Resolve(SimState s, GameData d)
    {
        // The index was built at the top of the tick; units have moved since, so rebuild it.
        s.Spatial.Rebuild(s);

        MapGrid map = s.Map;
        SpatialIndex idx = s.Spatial;

        for (int by = 0; by < map.H; by++)
        {
            for (int bx = 0; bx < map.W; bx++)
            {
                int headA = idx.Head(bx, by);
                if (headA < 0) continue;

                for (int n = 0; n < NeighborX.Length; n++)
                {
                    int nx = bx + NeighborX[n];
                    int ny = by + NeighborY[n];
                    if (nx < 0 || ny < 0 || nx >= map.W || ny >= map.H) continue;

                    int headB = idx.Head(nx, ny);
                    if (headB < 0) continue;

                    for (int a = headA; a >= 0; a = idx.NextInBucket[a])
                    {
                        for (int b = (n == 0 ? idx.NextInBucket[a] : headB); b >= 0; b = idx.NextInBucket[b])
                        {
                            // n == 0 walks the rest of the same bucket, so a pair is seen once.
                            int lo = a < b ? a : b;
                            int hi = a < b ? b : a;
                            TryPush(s, d, lo, hi);
                        }
                    }
                }
            }
        }
    }

    private static void TryPush(SimState s, GameData d, int slotA, int slotB)
    {
        Entity? ea = s.Entities[slotA];
        Entity? eb = s.Entities[slotB];
        if (ea == null || eb == null) return;
        if (!ea.IsAlive || !eb.IsAlive) return;

        EntityDef da = d.Def(ea.DefId);
        EntityDef db = d.Def(eb.DefId);
        if (da.Kind != EntityKind.Unit || db.Kind != EntityKind.Unit) return;

        Fix64 ra = da.Radius;
        Fix64 rb = db.Radius;
        Fix64 sum = ra + rb;

        FixVec2 delta = eb.Pos - ea.Pos;
        Fix64 distSq = delta.LengthSquared;
        if (distSq >= sum * sum) return;

        FixVec2 dir;
        Fix64 dist;
        if (distSq.Raw == 0)
        {
            // Exactly coincident: a fixed fallback axis keeps the outcome reproducible.
            dir = FixVec2.UnitX;
            dist = Fix64.Zero;
        }
        else
        {
            dist = Fix64.Sqrt(distSq);
            dir = delta / dist;
        }

        Fix64 overlap = sum - dist;
        Fix64 half = Fix64.MulDiv(overlap, 1, 2);
        if (half > SimConstants.MAX_PUSH) half = SimConstants.MAX_PUSH;

        Fix64 pushA = Resistance(ea, da, half);
        Fix64 pushB = Resistance(eb, db, half);

        ApplyPush(s, ea, da, -dir * pushA);
        ApplyPush(s, eb, db, dir * pushB);
    }

    /// <summary>
    /// Movers wade through idlers (a moving unit resists most of the push) and StandGround
    /// resists almost completely — the AoE2 feel where an attack wave parts a crowd.
    /// </summary>
    private static Fix64 Resistance(Entity e, EntityDef def, Fix64 amount)
    {
        if (e.Stance == Stance.StandGround)
            return Fix64.MulDiv(amount, SimConstants.PUSH_STANDGROUND_NUM, SimConstants.PUSH_STANDGROUND_DEN);
        if (e.Move != null && e.Move.MovedThisTick)
            return Fix64.MulDiv(amount, SimConstants.PUSH_MOVING_NUM, SimConstants.PUSH_MOVING_DEN);
        if (e.Combat != null && e.Combat.DigState == DigState.DugIn) return Fix64.Zero;
        if (e.Combat != null && e.Combat.DeployState == DeployState.Deployed) return Fix64.Zero;
        return amount;
    }

    /// <summary>
    /// Per-axis clamp: a push component that would land the unit on a tile it cannot occupy is
    /// zeroed. This is NOT optional — the 2-tile choke test exists to catch its absence.
    /// </summary>
    private static void ApplyPush(SimState s, Entity e, EntityDef def, FixVec2 push)
    {
        if (push.X.Raw == 0 && push.Y.Raw == 0) return;
        MapGrid map = s.Map;

        FixVec2 candidate = new FixVec2(e.Pos.X + push.X, e.Pos.Y);
        if (!map.IsPassable(candidate.TileX, candidate.TileY, def.Domain))
            candidate = new FixVec2(e.Pos.X, e.Pos.Y);

        FixVec2 candidate2 = new FixVec2(candidate.X, candidate.Y + push.Y);
        if (!map.IsPassable(candidate2.TileX, candidate2.TileY, def.Domain))
            candidate2 = new FixVec2(candidate.X, candidate.Y);

        // Final clamp to the map interior so nothing can be shoved off the world.
        Fix64 minB = Fix64.Zero;
        Fix64 maxX = Fix64.FromInt(map.W) - Fix64.Epsilon;
        Fix64 maxY = Fix64.FromInt(map.H) - Fix64.Epsilon;
        e.Pos = new FixVec2(Fix64.Clamp(candidate2.X, minB, maxX), Fix64.Clamp(candidate2.Y, minB, maxY));
    }
}
