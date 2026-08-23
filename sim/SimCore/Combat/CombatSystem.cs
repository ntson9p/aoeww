namespace Entrenched.Sim;

/// <summary>
/// Combat resolution (M4-T1/T3/T5/T9).
///
/// SUB-ORDER IS LAW (M4 pitfall 1):
///   1. advance and resolve projectiles already in flight, in projectile slot order
///   2. unit attack cycles spawn NEW projectiles, which fly starting next tick
///   3. building and trench volleys
/// Reordering these changes every golden hash: justify it in DECISIONS.md or revert it.
/// </summary>
public static class CombatSystem
{
    public static void Run(SimState s, GameData d)
    {
        AdvanceProjectiles(s, d);
        RunUnitAttacks(s, d);
        RunBuildingAttacks(s, d);
    }

    // ========================================================== projectiles ===

    private static void AdvanceProjectiles(SimState s, GameData d)
    {
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity p = maybe;
            ProjectileState? ps = p.Projectile;
            if (ps == null) continue;
            if (p.PendingDestroy) continue;

            ps.LifetimeTicks++;
            EntityDef pdef = d.Def(p.DefId);
            Fix64 speed = pdef.Projectile != null ? pdef.Projectile.SpeedPerTick : Fix64.FromMilli(500);

            FixVec2 toAim = ps.AimPoint - p.Pos;
            Fix64 remaining = toAim.Length;

            if (remaining <= speed || remaining.Raw == 0)
            {
                p.Pos = ps.AimPoint;
                Detonate(s, d, p, ps, pdef);
                p.PendingDestroy = true;
                continue;
            }

            p.Pos = p.Pos + ps.Vel;

            int maxLife = pdef.Projectile != null ? pdef.Projectile.MaxLifetimeTicks : 400;
            if (ps.LifetimeTicks > maxLife) p.PendingDestroy = true;
        }
    }

    private static void Detonate(SimState s, GameData d, Entity p, ProjectileState ps, EntityDef pdef)
    {
        ProjectileKind kind = pdef.Projectile != null ? pdef.Projectile.Kind : ProjectileKind.Bullet;
        s.Events.Emit(SimEventKind.Impact, p.Pos, (int)kind, p.PlayerId, 0);

        switch (kind)
        {
            case ProjectileKind.Bullet:
                ResolveDirectHit(s, d, p, ps);
                break;

            case ProjectileKind.MgBurst:
                ResolveDirectHit(s, d, p, ps);
                // The mechanical heart of DESIGN 8.3: the damage roll may miss, the suppression never does.
                Suppression.ApplyPulse(s, d, p.Pos,
                    pdef.Projectile != null ? pdef.Projectile.SuppressionRadius : SimConstants.SUPP_MG_BURST_RADIUS,
                    pdef.Projectile != null && pdef.Projectile.SuppressionPulse > 0
                        ? pdef.Projectile.SuppressionPulse : SimConstants.SUPP_GAIN_MG_BURST,
                    ShooterPos(s, ps, p.Pos));
                break;

            case ProjectileKind.Shell:
                ResolveBlast(s, d, p, ps, pdef);
                break;

            case ProjectileKind.Smoke:
                CloudSystem.SpawnSmoke(s, d, p.Pos, p.PlayerId);
                break;

            case ProjectileKind.GasShell:
                CloudSystem.SpawnGas(s, d, p.Pos, p.PlayerId);
                break;
        }
    }

    private static FixVec2 ShooterPos(SimState s, ProjectileState ps, FixVec2 fallback)
    {
        Entity shooter;
        if (s.TryGet(ps.Shooter, out shooter)) return shooter.Pos;
        return fallback;
    }

    private static void ResolveDirectHit(SimState s, GameData d, Entity p, ProjectileState ps)
    {
        Fix64 hitR = SimConstants.PROJECTILE_HIT_RADIUS;
        Fix64 hitRSq = hitR * hitR;

        Entity intended;
        if (!ps.WillMiss && s.TryGetAlive(ps.IntendedTarget, out intended)
            && FixVec2.DistanceSquared(intended.Pos, p.Pos) <= hitRSq)
        {
            Strike(s, d, p, ps, intended);
            return;
        }

        // Accidental hits: the lowest-slot hostile body actually standing where the round landed.
        int r = hitR.CeilToInt() + 1;
        int cx = p.Pos.TileX, cy = p.Pos.TileY;
        int bestSlot = -1;
        for (int y = cy - r; y <= cy + r; y++)
        {
            for (int x = cx - r; x <= cx + r; x++)
            {
                for (int slot = s.Spatial.Head(x, y); slot >= 0; slot = s.Spatial.NextInBucket[slot])
                {
                    Entity? t = s.Entities[slot];
                    if (t == null || !t.IsAlive) continue;
                    if (!s.IsEnemy(p.PlayerId, t.PlayerId)) continue;
                    if (FixVec2.DistanceSquared(t.Pos, p.Pos) > hitRSq) continue;
                    if (bestSlot < 0 || slot < bestSlot) bestSlot = slot;
                }
            }
        }
        if (bestSlot >= 0) Strike(s, d, p, ps, s.Entities[bestSlot]!);
    }

    private static void Strike(SimState s, GameData d, Entity p, ProjectileState ps, Entity target)
    {
        int elevationDelta = ps.ElevationAtFire - s.Map.ElevationAt(target.Pos.TileX, target.Pos.TileY);
        int dmg = DamageCalc.Damage(s, d, ps.Attack, target, elevationDelta);
        dmg = TrenchSystem.ApplyRearArc(d, target, ShooterPos(s, ps, p.Pos), dmg);

        bool wasAlive = target.IsAlive;
        FixVec2 where = target.Pos;
        DamageCalc.ApplyDamage(s, d, target, dmg, p.PlayerId);

        // A sniper kill is a one-time morale ping on the victim's comrades, not on everyone.
        if (wasAlive && !target.IsAlive)
        {
            Entity shooter;
            if (s.TryGet(ps.Shooter, out shooter) && d.Def(shooter.DefId).Role == UnitRole.Sniper)
            {
                Suppression.ApplyPulse(s, d, where, SimConstants.SUPP_SNIPER_PING_RADIUS,
                                       SimConstants.SUPP_GAIN_SNIPER_KILL, where, p.PlayerId);
            }
        }

        if (target.Garrison != null && target.Garrison.Occupants.Count > 0
            && DamageCalc.HasFortificationBonus(ps.Attack))
        {
            SpillToGarrison(s, d, target, ps, dmg, p.PlayerId);
        }
    }

    /// <summary>
    /// Shell detonation. Friendly fire is a RULE, not a bug (DESIGN 3): every entity in the
    /// circle takes damage regardless of owner. Craters left behind become light cover, which is
    /// the anti-stalemate valve — the battlefield gets easier to assault the more it is shelled.
    /// </summary>
    private static void ResolveBlast(SimState s, GameData d, Entity p, ProjectileState ps, EntityDef pdef)
    {
        BlastDef? blast = pdef.Projectile != null ? pdef.Projectile.Blast : null;
        Fix64 radius = blast != null ? blast.Radius : Fix64.One;
        Fix64 radiusSq = radius * radius;
        Fix64 innerSq = Fix64.MulDiv(radius, 1, 2) * Fix64.MulDiv(radius, 1, 2);

        int r = radius.CeilToInt();
        int cx = p.Pos.TileX, cy = p.Pos.TileY;

        for (int y = cy - r; y <= cy + r; y++)
        {
            for (int x = cx - r; x <= cx + r; x++)
            {
                for (int slot = s.Spatial.Head(x, y); slot >= 0; slot = s.Spatial.NextInBucket[slot])
                {
                    Entity? t = s.Entities[slot];
                    if (t == null || !t.IsAlive) continue;
                    Fix64 dsq = FixVec2.DistanceSquared(t.Pos, p.Pos);
                    if (dsq > radiusSq) continue;

                    int elevationDelta = ps.ElevationAtFire - s.Map.ElevationAt(t.Pos.TileX, t.Pos.TileY);
                    int dmg = DamageCalc.Damage(s, d, ps.Attack, t, elevationDelta);
                    if (dsq > innerSq) dmg = SimMath.Max(SimConstants.MIN_DAMAGE, dmg / 2);
                    dmg = TrenchSystem.ApplyRearArc(d, t, p.Pos, dmg);
                    DamageCalc.ApplyDamage(s, d, t, dmg, p.PlayerId);

                    // Blast spills into a garrison rather than being absorbed entirely.
                    if (t.Garrison != null && t.Garrison.Occupants.Count > 0)
                        SpillToGarrison(s, d, t, ps, dmg, p.PlayerId);
                }
            }
        }

        // Suppression reaches further than damage: the near-miss is what pins men down.
        Suppression.ApplyPulse(s, d, p.Pos, Fix64.MulDiv(radius, 3, 2), SimConstants.SUPP_GAIN_SHELL, p.Pos);

        // Terrain effects: wire is torn up, craters are left behind.
        MapGrid map = s.Map;
        for (int y = cy - r; y <= cy + r; y++)
        {
            for (int x = cx - r; x <= cx + r; x++)
            {
                if (!map.InBounds(x, y)) continue;
                Fix64 dsq = FixVec2.DistanceSquared(FixVec2.TileCenter(x, y), p.Pos);
                if (dsq > radiusSq) continue;
                if (map.HasFlag(x, y, TileFlag.Wire)) map.SetFlags(x, y, TileFlag.None, TileFlag.Wire);
            }
        }

        if (blast != null && blast.Craters)
        {
            CraterTile(map, cx, cy);
            CraterTile(map, cx + 1, cy);
            CraterTile(map, cx - 1, cy);
            CraterTile(map, cx, cy + 1);
            CraterTile(map, cx, cy - 1);
        }
    }

    private static void CraterTile(MapGrid map, int x, int y)
    {
        if (!map.InBounds(x, y)) return;
        if (map.HasFlag(x, y, TileFlag.CoverLight)) return;
        if (map.HasFlag(x, y, TileFlag.BlockedStatic)) return;
        map.SetFlags(x, y, TileFlag.CoverLight, TileFlag.None);
    }

    /// <summary>
    /// Garrison spill (DESIGN 8.4): blast spills 25%, Fortification-bonus damage spills 50%.
    /// Mortars and grenadiers clear trenches; rifles do not.
    /// </summary>
    private static void SpillToGarrison(SimState s, GameData d, Entity holder, ProjectileState ps, int dmg, int attackerPlayer)
    {
        GarrisonState g = holder.Garrison!;
        int pct = DamageCalc.HasFortificationBonus(ps.Attack)
                ? SimConstants.GARRISON_FORTIFICATION_SPILL_PCT
                : SimConstants.GARRISON_BLAST_SPILL_PCT;
        int spill = dmg * pct / 100;
        if (spill <= 0) return;

        for (int i = 0; i < g.Occupants.Count; i++)
        {
            Entity occ;
            if (!s.TryGetAlive(g.Occupants[i], out occ)) continue;
            DamageCalc.ApplyDamage(s, d, occ, spill, attackerPlayer);
        }
    }

    // ========================================================= attack cycle ===

    private static void RunUnitAttacks(SimState s, GameData d)
    {
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity e = maybe;
            if (!e.IsAlive) continue;
            if (d.Def(e.DefId).Kind != EntityKind.Unit) continue;
            if (!e.GarrisonedIn.IsNone) continue;
            RunAttackCycle(s, d, e, 1);
        }
    }

    private static void RunBuildingAttacks(SimState s, GameData d)
    {
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity e = maybe;
            if (!e.IsAlive) continue;
            EntityDef def = d.Def(e.DefId);
            if (def.Kind != EntityKind.Building) continue;
            if (e.Building != null && !e.Building.Complete) continue;

            if (def.Role == UnitRole.Trench || def.Role == UnitRole.Crossing)
            {
                TrenchSystem.RunVolley(s, d, e);
                continue;
            }

            int volleys = 1;
            if (def.Build != null && def.Build.GarrisonFireCap > 0 && e.Garrison != null)
                volleys += SimMath.Min(e.Garrison.Occupants.Count, def.Build.GarrisonFireCap);

            RunAttackCycle(s, d, e, volleys);
        }
    }

    private static void RunAttackCycle(SimState s, GameData d, Entity e, int volleys)
    {
        CombatState? c = e.Combat;
        if (c == null) return;
        EntityDef def = d.Def(e.DefId);
        if (def.Weapon == null) return;
        if (e.Stance == Stance.NoAttack) return;

        // Windup: moving cancels it, cooldown is untouched (AoE2 rule).
        if (c.WindupLeft > 0)
        {
            if (e.Move != null && e.Move.MovedThisTick) { c.WindupLeft = 0; return; }
            c.WindupLeft--;
            if (c.WindupLeft > 0) return;
            Fire(s, d, e, c, def, volleys);
            return;
        }

        if (c.CooldownLeft > 0) return;
        if (def.Deploy != null && c.DeployState != DeployState.Deployed) return;

        bool haveTarget = false;
        Entity target;
        if (s.TryGetAlive(c.Target, out target) && Targeting.CanEngage(s, d, e, target)) haveTarget = true;
        else if (c.HasGroundTarget && CanFireAtGround(s, d, e, c.GroundTarget)) haveTarget = true;

        if (!haveTarget) return;

        int windup = def.Weapon.WindupTicks;
        if (windup > 0) { c.WindupLeft = windup; return; }
        Fire(s, d, e, c, def, volleys);
    }

    private static bool CanFireAtGround(SimState s, GameData d, Entity e, FixVec2 point)
    {
        EntityDef def = d.Def(e.DefId);
        if (def.Weapon == null) return false;

        Fix64 dist = FixVec2.Distance(e.Pos, point);
        if (dist > EffStats.Range(s, d, e)) return false;
        Fix64 minRange = EffStats.MinRange(s, d, e);
        if (minRange.Raw > 0 && dist < minRange) return false;

        // Ground targets require the tile to be explored by the owner (never blind-firing the fog).
        MapGrid map = s.Map;
        int tx = point.TileX, ty = point.TileY;
        if (!map.InBounds(tx, ty)) return false;
        if (!s.Players[e.PlayerId].IsExplored(ty * map.W + tx)) return false;

        if (def.Weapon.HasArc && !Targeting.InArc(e.Facing, point - e.Pos, def.Weapon.ArcCos)) return false;
        return true;
    }

    private static void Fire(SimState s, GameData d, Entity e, CombatState c, EntityDef def, int volleys)
    {
        WeaponDef weapon = def.Weapon!;
        c.CooldownLeft = EffStats.CooldownTicks(s, d, e);

        FixVec2 targetPos;
        FixVec2 targetVel = FixVec2.Zero;
        EntityId targetId = EntityId.None;

        Entity target;
        if (s.TryGetAlive(c.Target, out target))
        {
            targetPos = target.Pos;
            targetId = target.Id;
            if (target.Move != null && target.Move.MovedThisTick)
            {
                Fix64 sp = EffStats.SpeedPerTick(s, d, target);
                targetVel = target.Facing * sp;
            }
        }
        else if (c.HasGroundTarget)
        {
            targetPos = c.GroundTarget;
        }
        else
        {
            return;
        }

        FixVec2 to = (targetPos - e.Pos).NormalizedOrZero();
        if (to != FixVec2.Zero && def.Deploy == null) e.Facing = to;

        s.Events.Emit(SimEventKind.MuzzleFlash, e.Pos, e.Id.Slot, e.DefId, e.PlayerId);

        int projectileDefId = ResolveProjectileDef(s, d, e, c, weapon);
        if (projectileDefId < 0) return;

        for (int v = 0; v < volleys; v++) SpawnProjectile(s, d, e, c, def, projectileDefId, targetPos, targetVel, targetId);
    }

    /// <summary>Ammunition selection (M5 techs gate Gas and Smoke); falls back to the standard round.</summary>
    private static int ResolveProjectileDef(SimState s, GameData d, Entity e, CombatState c, WeaponDef weapon)
    {
        if (c.AmmoMode == AmmoMode.Gas)
        {
            int id = d.DefId("shell_gas");
            if (id >= 0 && s.Players[e.PlayerId].Mods.HasFlag(PlayerFlag.GasShells)) return id;
        }
        else if (c.AmmoMode == AmmoMode.Smoke)
        {
            int id = d.DefId("shell_smoke");
            if (id >= 0 && s.Players[e.PlayerId].Mods.HasFlag(PlayerFlag.SmokeShells)) return id;
        }
        return weapon.ProjectileDefId;
    }

    private static void SpawnProjectile(SimState s, GameData d, Entity shooter, CombatState c, EntityDef shooterDef,
                                        int projectileDefId, FixVec2 targetPos, FixVec2 targetVel, EntityId targetId)
    {
        EntityDef pdef = d.Def(projectileDefId);
        Fix64 speed = pdef.Projectile != null ? pdef.Projectile.SpeedPerTick : Fix64.FromMilli(1000);

        FixVec2 aim = targetPos;

        // Fire Direction (AoE2 Ballistics): lead the target by solving |T + V t - P| = s t.
        if (s.Players[shooter.PlayerId].Mods.HasFlag(PlayerFlag.FireDirection) && targetVel != FixVec2.Zero)
            aim = Intercept(shooter.Pos, targetPos, targetVel, speed);

        bool willMiss = false;
        int accuracy = EffStats.Accuracy(s, d, shooter);
        if (accuracy < 100)
        {
            willMiss = !s.Rng.NextChance(accuracy);
            if (willMiss)
            {
                Fix64 dist = FixVec2.Distance(shooter.Pos, targetPos);
                Fix64 scatter = SimConstants.SCATTER_BASE + dist * SimConstants.SCATTER_PER_TILE;
                aim = aim + s.Rng.NextInUnitDisc() * scatter;
            }
        }

        EntityId pid = s.SpawnEntity(projectileDefId, shooter.PlayerId, shooter.Pos);
        if (pid.IsNone) return;
        Entity p = s.Entities[pid.Slot]!;
        p.Hp = 1;

        ProjectileState ps = new ProjectileState();
        ps.AimPoint = aim;
        ps.IntendedTarget = targetId;
        ps.Shooter = shooter.Id;
        ps.Kind = pdef.Projectile != null ? pdef.Projectile.Kind : ProjectileKind.Bullet;
        ps.WillMiss = willMiss;
        ps.ElevationAtFire = s.Map.ElevationAt(shooter.Pos.TileX, shooter.Pos.TileY);

        FixVec2 dir = (aim - shooter.Pos).NormalizedOrZero();
        if (dir == FixVec2.Zero) dir = shooter.Facing;
        ps.Vel = dir * speed;
        p.Facing = dir;

        DamageCalc.SnapshotAttacks(s, d, shooter, ps.Attack);
        p.Projectile = ps;

        s.Events.Emit(SimEventKind.ProjectileSpawn, shooter.Pos, pid.Slot, projectileDefId, shooter.PlayerId);
    }

    /// <summary>
    /// Linear intercept, entirely in fixed point. Guards: negative discriminant, non-positive
    /// time, and zero relative speed all fall back to aiming at the current position (M4 pitfall 3).
    /// </summary>
    public static FixVec2 Intercept(FixVec2 shooterPos, FixVec2 targetPos, FixVec2 targetVel, Fix64 projectileSpeed)
    {
        if (projectileSpeed.Raw <= 0) return targetPos;

        FixVec2 rel = targetPos - shooterPos;
        Fix64 a = targetVel.Dot(targetVel) - projectileSpeed * projectileSpeed;
        Fix64 b = rel.Dot(targetVel) * 2;
        Fix64 cc = rel.Dot(rel);

        if (Fix64.Abs(a) < Fix64.FromRaw(1024))
        {
            // Degenerate (target speed equals projectile speed): linear solution.
            if (b.Raw == 0) return targetPos;
            Fix64 tLin = -cc / b;
            if (tLin.Raw <= 0) return targetPos;
            return targetPos + targetVel * tLin;
        }

        Fix64 disc = b * b - (a * cc) * 4;
        if (disc.Raw < 0) return targetPos;

        Fix64 root = Fix64.Sqrt(disc);
        Fix64 t1 = (-b + root) / (a * 2);
        Fix64 t2 = (-b - root) / (a * 2);

        Fix64 t;
        if (t1.Raw > 0 && t2.Raw > 0) t = Fix64.Min(t1, t2);
        else if (t1.Raw > 0) t = t1;
        else if (t2.Raw > 0) t = t2;
        else return targetPos;

        return targetPos + targetVel * t;
    }
}
