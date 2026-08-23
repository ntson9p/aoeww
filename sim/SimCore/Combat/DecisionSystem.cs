namespace Entrenched.Sim;

/// <summary>
/// Pre-movement decisions (M4-T2): target acquisition and stance behaviour, plus the timed
/// channels — weapon-team deploy/pack, Dig In, and trench re-facing.
///
/// Scanning is staggered by <c>slot % SCAN_PERIOD</c>, never by anything time-derived, and
/// tolerates up to 4 ticks of stale visibility by design (M3-T2).
/// </summary>
public static class DecisionSystem
{
    public static void Run(SimState s, GameData d)
    {
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity e = maybe;
            if (!e.IsAlive) continue;
            if (e.Projectile != null || e.Gas != null) continue;

            CombatState? c = e.Combat;
            if (c == null) continue;

            AdvanceChannels(s, d, e, c);

            if (!e.GarrisonedIn.IsNone) continue;

            // Staggered by slot, never by anything time-derived. Re-pathing while chasing is
            // gated on the same beat so a moving target cannot make one unit flood the path queue.
            bool scanTick = (s.Tick % SimConstants.SCAN_PERIOD) == (slot % SimConstants.SCAN_PERIOD);

            // Manual targets survive until they become illegal.
            if (c.TargetIsManual)
            {
                Entity target;
                if (s.TryGetAlive(c.Target, out target))
                {
                    MaintainEngagement(s, d, e, c, target, scanTick);
                    continue;
                }
                if (c.HasGroundTarget) continue;
                c.TargetIsManual = false;
                c.Target = EntityId.None;
            }

            if (e.Stance == Stance.NoAttack) { c.Target = EntityId.None; continue; }

            // Drop an auto-target that has died or slipped out of the envelope.
            if (!c.Target.IsNone)
            {
                Entity current;
                if (!s.TryGetAlive(c.Target, out current) || !Targeting.CanEngage(s, d, e, current, false))
                {
                    if (!scanTick) continue;
                    c.Target = EntityId.None;
                }
                else
                {
                    MaintainEngagement(s, d, e, c, current, scanTick);
                    continue;
                }
            }

            if (!scanTick) continue;

            int found = Targeting.FindBestTarget(s, d, e);
            if (found < 0)
            {
                // Attack-move resumes its path once nothing is in reach.
                if (e.Move != null && e.Move.Kind == MoveKind.Engage) e.Move.Clear();
                continue;
            }

            Entity acquired = s.Entities[found]!;
            if (!Targeting.WithinLeash(e, acquired.Pos)) continue;

            c.Target = acquired.Id;
            c.TargetIsManual = false;
            c.HasGroundTarget = false;
            StartDeployIfNeeded(s, d, e, c, acquired.Pos);
        }
    }

    /// <summary>Chase (or refuse to chase) an acquired target according to stance.</summary>
    private static void MaintainEngagement(SimState s, GameData d, Entity e, CombatState c, Entity target, bool mayRepath)
    {
        EntityDef def = d.Def(e.DefId);
        if (def.Weapon == null) return;

        Fix64 dist = Targeting.EdgeDistance(d, e, target);
        Fix64 range = EffStats.Range(s, d, e);

        if (dist <= range)
        {
            // In range: stop closing and face the target so arcs and volleys read correctly.
            if (e.Move != null && (e.Move.Kind == MoveKind.Engage || e.Move.Kind == MoveKind.AttackMove))
            {
                if (e.Move.Kind == MoveKind.Engage) e.Move.Clear();
            }
            if (def.Deploy == null)
            {
                FixVec2 to = (target.Pos - e.Pos).NormalizedOrZero();
                if (to != FixVec2.Zero && (e.Move == null || !e.Move.MovedThisTick)) e.Facing = to;
            }
            StartDeployIfNeeded(s, d, e, c, target.Pos);
            return;
        }

        if (e.Stance == Stance.StandGround) { c.Target = EntityId.None; return; }
        if (!Targeting.WithinLeash(e, target.Pos)) { c.Target = EntityId.None; return; }
        if (def.SpeedPerTick.Raw <= 0) { c.Target = EntityId.None; return; }

        // Close the distance. A deployed weapon must pack up first (handled by the channel code).
        if (def.Deploy != null && c.DeployState == DeployState.Deployed) { BeginPack(s, e, c); return; }

        if (e.Move == null || e.Move.Kind == MoveKind.None || e.Move.Kind == MoveKind.Engage)
        {
            MoveState m = MoveOrders.EnsureMove(e);
            bool needsNewPath = m.Kind != MoveKind.Engage
                                || (mayRepath && FixVec2.DistanceSquared(m.FinalGoal, target.Pos) > Fix64.One);
            if (needsNewPath)
            {
                FixVec2 anchor = m.LeashAnchor;
                MoveOrders.OrderSingleMove(s, d, e, target.Pos, MoveKind.Engage);
                m.LeashAnchor = anchor;
            }
        }
    }

    // ------------------------------------------------------------- channels ---

    private static void AdvanceChannels(SimState s, GameData d, Entity e, CombatState c)
    {
        EntityDef def = d.Def(e.DefId);

        if (c.CooldownLeft > 0) c.CooldownLeft--;
        if (c.ChargeTicksLeft > 0) c.ChargeTicksLeft--;
        if (c.ChargeCooldown > 0) c.ChargeCooldown--;

        // Deploy / pack (the AoE2 trebuchet pattern; also MG and heavy mortar).
        if (def.Deploy != null)
        {
            switch (c.DeployState)
            {
                case DeployState.Deploying:
                    c.DeployProgress++;
                    if (c.DeployProgress >= def.Deploy.SetupTicks)
                    {
                        c.DeployState = DeployState.Deployed;
                        c.DeployProgress = 0;
                        s.Events.Emit(SimEventKind.DigStateChanged, e.Pos, e.Id.Slot, 1, 0);
                    }
                    break;
                case DeployState.Packing:
                    c.DeployProgress++;
                    if (c.DeployProgress >= def.Deploy.PackTicks)
                    {
                        c.DeployState = DeployState.Packed;
                        c.DeployProgress = 0;
                    }
                    break;
                case DeployState.Deployed:
                    // A move order forces a pack-up first. Re-facing means re-deploying:
                    // that is exactly the flank window the design wants (DESIGN 8.3).
                    if (e.Move != null && e.Move.Kind != MoveKind.None) BeginPack(s, e, c);
                    break;
            }
        }

        // Dig In channel.
        switch (c.DigState)
        {
            case DigState.Digging:
                c.DigProgress++;
                if (c.DigProgress >= SimConstants.DIG_IN_TICKS)
                {
                    c.DigState = DigState.DugIn;
                    c.DigProgress = 0;
                    // A completed foxhole is permanent light cover for whoever holds the tile.
                    s.Map.SetFlags(e.Pos.TileX, e.Pos.TileY, TileFlag.CoverLight, TileFlag.None);
                    s.Events.Emit(SimEventKind.DigStateChanged, e.Pos, e.Id.Slot, 2, 0);
                }
                break;
            case DigState.Undigging:
                c.DigProgress++;
                if (c.DigProgress >= SimConstants.UN_DIG_TICKS)
                {
                    c.DigState = DigState.None;
                    c.DigProgress = 0;
                    s.Events.Emit(SimEventKind.DigStateChanged, e.Pos, e.Id.Slot, 0, 0);
                }
                break;
        }

        // Trench re-facing channel.
        if (c.FacingChangeProgress > 0)
        {
            c.FacingChangeProgress--;
            if (c.FacingChangeProgress == 0) s.Events.Emit(SimEventKind.DigStateChanged, e.Pos, e.Id.Slot, 3, c.Facing4);
        }
    }

    public static void BeginDeploy(SimState s, GameData d, Entity e, CombatState c, FixVec2 faceToward)
    {
        EntityDef def = d.Def(e.DefId);
        if (def.Deploy == null) return;
        if (c.DeployState != DeployState.Packed) return;
        if (e.Move != null && e.Move.Kind != MoveKind.None) return;

        FixVec2 to = (faceToward - e.Pos).NormalizedOrZero();
        if (to != FixVec2.Zero) e.Facing = to;
        c.DeployState = DeployState.Deploying;
        c.DeployProgress = 0;
    }

    public static void BeginPack(SimState s, Entity e, CombatState c)
    {
        if (c.DeployState != DeployState.Deployed) return;
        c.DeployState = DeployState.Packing;
        c.DeployProgress = 0;
    }

    private static void StartDeployIfNeeded(SimState s, GameData d, Entity e, CombatState c, FixVec2 towards)
    {
        EntityDef def = d.Def(e.DefId);
        if (def.Deploy == null) return;
        if (c.DeployState != DeployState.Packed) return;
        if (e.Move != null && e.Move.Kind != MoveKind.None) return;
        BeginDeploy(s, d, e, c, towards);
    }
}
