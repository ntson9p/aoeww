namespace Entrenched.Sim;

/// <summary>
/// Shared target queries (M4-T2). Used by units, by garrisoned buildings and by the AI, so
/// "what can I shoot" means exactly one thing everywhere.
/// </summary>
public static class Targeting
{
    /// <summary>Angle-free cone test: <c>facing . to &gt; |to| * cos(halfAngle)</c>.</summary>
    public static bool InArc(FixVec2 facing, FixVec2 toTarget, Fix64 arcCos)
    {
        if (arcCos <= Fix64.FromInt(-1)) return true;              // 360 degrees
        Fix64 len = toTarget.Length;
        if (len.Raw == 0) return true;
        return facing.Dot(toTarget) > len * arcCos;
    }

    /// <summary>Edge-to-edge distance: centre distance minus the target's radius (AoE2 convention).</summary>
    public static Fix64 EdgeDistance(GameData d, Entity attacker, Entity target)
    {
        Fix64 centre = FixVec2.Distance(attacker.Pos, target.Pos);
        Fix64 r = d.Def(target.DefId).Radius;
        Fix64 v = centre - r;
        return v < Fix64.Zero ? Fix64.Zero : v;
    }

    public static bool CanSee(SimState s, Entity viewerOwner, Entity target)
        => VisionSystem.IsEntityVisibleTo(s, target, viewerOwner.PlayerId);

    /// <summary>
    /// Full legality check for firing at a specific entity: alive, hostile, visible, inside the
    /// weapon envelope and arc, and (for direct fire) with clear line of sight.
    /// </summary>
    public static bool CanEngage(SimState s, GameData d, Entity attacker, Entity target)
        => CanEngage(s, d, attacker, target, true);

    /// <summary>
    /// <paramref name="requireDeployed"/> is false for ACQUISITION: a packed weapon team must be
    /// able to notice a target, otherwise it would deadlock (no target so it never sets up, not
    /// set up so it never sees a target).
    /// </summary>
    public static bool CanEngage(SimState s, GameData d, Entity attacker, Entity target, bool requireDeployed)
    {
        if (!target.IsAlive) return false;
        if (!target.GarrisonedIn.IsNone) return false;          // garrisoned units are untargetable
        if (target.Projectile != null || target.Gas != null) return false;
        if (!s.IsEnemy(attacker.PlayerId, target.PlayerId)) return false;

        EntityDef adef = d.Def(attacker.DefId);
        if (adef.Weapon == null) return false;
        if (attacker.Stance == Stance.NoAttack) return false;

        // A deployable weapon can only FIRE while set up (acquisition is allowed while packed).
        if (requireDeployed && adef.Deploy != null && attacker.Combat != null
            && attacker.Combat.DeployState != DeployState.Deployed)
            return false;

        // A packed team's arc is not yet fixed, so the cone test is skipped until it deploys.
        bool arcApplies = adef.Deploy == null || (attacker.Combat != null
                          && attacker.Combat.DeployState == DeployState.Deployed);

        if (!VisionSystem.IsEntityVisibleTo(s, target, attacker.PlayerId)) return false;

        Fix64 dist = EdgeDistance(d, attacker, target);
        Fix64 range = EffStats.Range(s, d, attacker);
        Fix64 minRange = EffStats.MinRange(s, d, attacker);
        if (dist > range) return false;
        if (minRange.Raw > 0 && dist < minRange) return false;

        FixVec2 to = target.Pos - attacker.Pos;
        if (arcApplies && adef.Weapon.HasArc && !InArc(attacker.Facing, to, adef.Weapon.ArcCos)) return false;

        if (!adef.Weapon.Indirect)
        {
            if (!s.Map.LineOfSightClear(attacker.Pos.TileX, attacker.Pos.TileY,
                                        target.Pos.TileX, target.Pos.TileY, s.Scratch.Tiles))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Ring search over the spatial buckets. Score is (targetPriority, distance squared, slot),
    /// compared lexicographically — a total order, so every machine picks the same target.
    /// </summary>
    public static int FindBestTarget(SimState s, GameData d, Entity attacker)
    {
        EntityDef adef = d.Def(attacker.DefId);
        if (adef.Weapon == null) return -1;
        if (attacker.Stance == Stance.NoAttack) return -1;

        Fix64 range = EffStats.Range(s, d, attacker);
        int searchTiles = range.CeilToInt() + 2;

        int cx = attacker.Pos.TileX;
        int cy = attacker.Pos.TileY;

        int bestSlot = -1;
        int bestPriority = int.MaxValue;
        Fix64 bestDistSq = Fix64.MaxValue;

        for (int y = cy - searchTiles; y <= cy + searchTiles; y++)
        {
            for (int x = cx - searchTiles; x <= cx + searchTiles; x++)
            {
                for (int slot = s.Spatial.Head(x, y); slot >= 0; slot = s.Spatial.NextInBucket[slot])
                {
                    Entity? t = s.Entities[slot];
                    if (t == null) continue;
                    if (!CanEngage(s, d, attacker, t, false)) continue;

                    int priority = d.Def(t.DefId).TargetPriority;
                    Fix64 dsq = FixVec2.DistanceSquared(attacker.Pos, t.Pos);

                    bool better;
                    if (bestSlot < 0) better = true;
                    else if (priority != bestPriority) better = priority < bestPriority;
                    else if (dsq != bestDistSq) better = dsq < bestDistSq;
                    else better = slot < bestSlot;

                    if (better) { bestSlot = slot; bestPriority = priority; bestDistSq = dsq; }
                }
            }
        }
        return bestSlot;
    }

    /// <summary>Defensive stance leash: how far the unit may stray from where it was told to hold.</summary>
    public static bool WithinLeash(Entity e, FixVec2 point)
    {
        if (e.Stance != Stance.Defensive) return true;
        if (e.Move == null) return true;
        Fix64 leash = SimConstants.DEFENSIVE_LEASH;
        return FixVec2.DistanceSquared(e.Move.LeashAnchor, point) <= leash * leash;
    }
}
