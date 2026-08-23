namespace Entrenched.Sim;

/// <summary>
/// Trenches (M4-T5, DESIGN 8.4) — new mechanic #2, the wall analog that is occupiable rather
/// than merely blocking.
///
/// The balance philosophy in one sentence: A TRENCH LINE IS EXACTLY AS STRONG AS THE MEN IN IT.
/// An empty segment is a speed bump that can be walked into and taken; a manned one soaks fire,
/// fires the garrison's combined volley from a 180 degree front arc, and halves suppression —
/// but it can be flanked, because attacks landing in the rear arc hit 50% harder.
/// </summary>
public static class TrenchSystem
{
    /// <summary>Facing byte to unit vector: 0=+Y, 1=+X, 2=-Y, 3=-X.</summary>
    public static FixVec2 Facing4ToVec(byte facing4)
    {
        switch (facing4 & 3)
        {
            case 0: return new FixVec2(Fix64.Zero, Fix64.One);
            case 1: return new FixVec2(Fix64.One, Fix64.Zero);
            case 2: return new FixVec2(Fix64.Zero, -Fix64.One);
            default: return new FixVec2(-Fix64.One, Fix64.Zero);
        }
    }

    /// <summary>Picks the facing byte whose vector best matches a drag direction.</summary>
    public static byte VecToFacing4(FixVec2 v)
    {
        Fix64 ax = Fix64.Abs(v.X);
        Fix64 ay = Fix64.Abs(v.Y);
        if (ay >= ax) return v.Y.Raw >= 0 ? (byte)0 : (byte)2;
        return v.X.Raw >= 0 ? (byte)1 : (byte)3;
    }

    /// <summary>Rear-arc bonus: flank trenches, do not face-tank them.</summary>
    public static int ApplyRearArc(GameData d, Entity target, FixVec2 attackerPos, int damage)
    {
        EntityDef def = d.Def(target.DefId);
        if (def.Role != UnitRole.Trench && def.Role != UnitRole.Crossing) return damage;
        CombatState? c = target.Combat;
        if (c == null) return damage;

        FixVec2 facing = Facing4ToVec(c.Facing4);
        FixVec2 toAttacker = attackerPos - target.Pos;
        if (toAttacker.Dot(facing) < Fix64.Zero)
            return damage * SimConstants.TRENCH_REAR_ARC_NUM / SimConstants.TRENCH_REAR_ARC_DEN;
        return damage;
    }

    /// <summary>
    /// The segment fires the combined ranged attack of its garrison at 80% strength, from the
    /// segment centre, restricted to the 180 degree front arc.
    /// </summary>
    public static void RunVolley(SimState s, GameData d, Entity segment)
    {
        GarrisonState? g = segment.Garrison;
        CombatState? c = segment.Combat;
        if (g == null || c == null) return;
        if (g.Occupants.Count == 0) return;
        if (c.FacingChangeProgress > 0) return;

        if (c.CooldownLeft > 0) return;   // DecisionSystem already ticked it down this tick

        int[] attacks = s.Scratch.AttackScratch;
        for (int i = 0; i < attacks.Length; i++) attacks[i] = 0;

        Fix64 bestRange = Fix64.Zero;
        int cooldown = 40;
        int projectileDefId = -1;
        int contributors = 0;

        for (int i = 0; i < g.Occupants.Count; i++)
        {
            Entity occ;
            if (!s.TryGetAlive(g.Occupants[i], out occ)) continue;
            EntityDef odef = d.Def(occ.DefId);
            if (odef.Weapon == null) continue;

            contributors++;
            for (int cl = 0; cl < ArmorClasses.Count; cl++) attacks[cl] += EffStats.Attack(s, d, occ, cl);

            Fix64 r = EffStats.Range(s, d, occ);
            if (r > bestRange) bestRange = r;
            if (odef.Weapon.CooldownTicks < cooldown) cooldown = odef.Weapon.CooldownTicks;
            if (projectileDefId < 0) projectileDefId = odef.Weapon.ProjectileDefId;
        }

        if (contributors == 0 || projectileDefId < 0) return;

        for (int i = 0; i < attacks.Length; i++)
            attacks[i] = attacks[i] * SimConstants.TRENCH_VOLLEY_NUM / SimConstants.TRENCH_VOLLEY_DEN;

        FixVec2 facing = Facing4ToVec(c.Facing4);
        int target = FindArcTarget(s, d, segment, facing, bestRange);
        if (target < 0) return;

        Entity t = s.Entities[target]!;
        c.CooldownLeft = cooldown;

        EntityDef pdef = d.Def(projectileDefId);
        Fix64 speed = pdef.Projectile != null ? pdef.Projectile.SpeedPerTick : Fix64.FromMilli(1000);

        EntityId pid = s.SpawnEntity(projectileDefId, segment.PlayerId, segment.Pos);
        if (pid.IsNone) return;
        Entity p = s.Entities[pid.Slot]!;
        p.Hp = 1;

        ProjectileState ps = new ProjectileState();
        ps.AimPoint = t.Pos;
        ps.IntendedTarget = t.Id;
        ps.Shooter = segment.Id;
        ps.Kind = pdef.Projectile != null ? pdef.Projectile.Kind : ProjectileKind.Bullet;
        ps.ElevationAtFire = s.Map.ElevationAt(segment.Pos.TileX, segment.Pos.TileY);
        FixVec2 dir = (t.Pos - segment.Pos).NormalizedOr(facing);
        ps.Vel = dir * speed;
        for (int i = 0; i < attacks.Length; i++) ps.Attack[i] = attacks[i];
        p.Facing = dir;
        p.Projectile = ps;

        s.Events.Emit(SimEventKind.MuzzleFlash, segment.Pos, segment.Id.Slot, segment.DefId, segment.PlayerId);
    }

    private static int FindArcTarget(SimState s, GameData d, Entity segment, FixVec2 facing, Fix64 range)
    {
        int r = range.CeilToInt() + 1;
        int cx = segment.Pos.TileX, cy = segment.Pos.TileY;
        int best = -1;
        Fix64 bestDistSq = Fix64.MaxValue;

        for (int y = cy - r; y <= cy + r; y++)
        {
            for (int x = cx - r; x <= cx + r; x++)
            {
                for (int slot = s.Spatial.Head(x, y); slot >= 0; slot = s.Spatial.NextInBucket[slot])
                {
                    Entity? t = s.Entities[slot];
                    if (t == null || !t.IsAlive) continue;
                    if (!s.IsEnemy(segment.PlayerId, t.PlayerId)) continue;
                    if (!t.GarrisonedIn.IsNone) continue;
                    if (!VisionSystem.IsEntityVisibleTo(s, t, segment.PlayerId)) continue;

                    FixVec2 to = t.Pos - segment.Pos;
                    if (to.Dot(facing) <= Fix64.Zero) continue;      // 180 degree front arc

                    Fix64 dsq = to.LengthSquared;
                    if (dsq > range * range) continue;

                    bool better = best < 0 || dsq < bestDistSq || (dsq == bestDistSq && slot < best);
                    if (better) { best = slot; bestDistSq = dsq; }
                }
            }
        }
        return best;
    }

    /// <summary>
    /// Empty enemy segments flip after 100 uncontested ticks with hostile personnel standing on
    /// them; the timer freezes while both sides are present. Called by StatusSystem.
    /// </summary>
    public static void UpdateCapture(SimState s, GameData d, Entity segment)
    {
        CombatState? c = segment.Combat;
        if (c == null) return;
        GarrisonState? g = segment.Garrison;
        if (g != null && g.Occupants.Count > 0)
        {
            c.CaptureCandidate = -1;
            c.CaptureProgress = 0;
            return;
        }

        int tx = segment.Pos.TileX, ty = segment.Pos.TileY;
        int occupant = -1;
        bool contested = false;

        for (int y = ty - 1; y <= ty + 1; y++)
        {
            for (int x = tx - 1; x <= tx + 1; x++)
            {
                for (int slot = s.Spatial.Head(x, y); slot >= 0; slot = s.Spatial.NextInBucket[slot])
                {
                    Entity? t = s.Entities[slot];
                    if (t == null || !t.IsAlive) continue;
                    if (!d.Def(t.DefId).IsPersonnel) continue;
                    if (t.Pos.TileX != tx || t.Pos.TileY != ty) continue;

                    if (occupant < 0) occupant = t.PlayerId;
                    else if (occupant != t.PlayerId && !s.IsAllyOrSelf(occupant, t.PlayerId)) contested = true;
                }
            }
        }

        if (occupant < 0 || contested || occupant == segment.PlayerId)
        {
            if (occupant < 0) { c.CaptureCandidate = -1; c.CaptureProgress = 0; }
            return;
        }

        if (c.CaptureCandidate != occupant)
        {
            c.CaptureCandidate = occupant;
            c.CaptureProgress = 0;
        }

        c.CaptureProgress++;
        if (c.CaptureProgress >= SimConstants.TRENCH_CAPTURE_TICKS)
        {
            segment.PlayerId = occupant;
            c.CaptureCandidate = -1;
            c.CaptureProgress = 0;
            s.Events.Emit(SimEventKind.TrenchCaptured, segment.Pos, segment.Id.Slot, occupant, 0);
        }
    }

    /// <summary>Puts a unit inside a segment or building. Returns false when there is no room.</summary>
    public static bool TryGarrison(SimState s, GameData d, Entity unit, Entity holder)
    {
        GarrisonState? g = holder.Garrison;
        if (g == null) return false;
        if (g.Occupants.Count >= g.Capacity) return false;
        if (!s.IsAllyOrSelf(unit.PlayerId, holder.PlayerId)) return false;
        if (!d.Def(unit.DefId).IsPersonnel && d.Def(holder.DefId).Role == UnitRole.Trench) return false;

        g.Occupants.Add(unit.Id);
        unit.GarrisonedIn = holder.Id;
        if (unit.Move != null) unit.Move.Clear();
        return true;
    }

    /// <summary>
    /// Ejects the garrison to the nearest passable tiles, in slot order. Trenches are open
    /// works: their occupants survive the segment's destruction (enclosed buildings do not).
    /// </summary>
    public static void EjectAll(SimState s, GameData d, Entity holder)
    {
        GarrisonState? g = holder.Garrison;
        if (g == null) return;

        for (int i = 0; i < g.Occupants.Count; i++)
        {
            Entity occ;
            if (!s.TryGet(g.Occupants[i], out occ)) continue;
            occ.GarrisonedIn = EntityId.None;

            FixVec2 target = g.HasEjectPoint ? g.EjectPoint : holder.Pos;
            MoveDomain domain = d.Def(occ.DefId).Domain;
            int ox, oy;
            if (Pathfinder.NearestPassable(s.Map, target.TileX, target.TileY, domain, 8, out ox, out oy))
                occ.Pos = FixVec2.TileCenter(ox, oy);
            else
                occ.Pos = holder.Pos;
        }
        g.Occupants.Clear();
    }

    /// <summary>Enclosed buildings kill their garrison when they fall — the AoE2 rule.</summary>
    public static void KillGarrison(SimState s, GameData d, Entity holder)
    {
        GarrisonState? g = holder.Garrison;
        if (g == null) return;
        for (int i = 0; i < g.Occupants.Count; i++)
        {
            Entity occ;
            if (!s.TryGet(g.Occupants[i], out occ)) continue;
            occ.GarrisonedIn = EntityId.None;
            occ.Hp = 0;
            occ.PendingDestroy = true;
        }
        g.Occupants.Clear();
    }
}
