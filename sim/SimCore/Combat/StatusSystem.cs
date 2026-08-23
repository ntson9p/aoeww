namespace Entrenched.Sim;

/// <summary>
/// Per-tick status upkeep (M4-T4/T6/T8): suppression decay, gas and smoke clouds, medics,
/// engineer repair, garrison healing, trench and junction capture timers.
/// Everything here runs in ascending slot order.
/// </summary>
public static class StatusSystem
{
    public static void Run(SimState s, GameData d)
    {
        CloudSystem.Update(s, d);

        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity e = maybe;
            if (!e.IsAlive) continue;
            if (e.Projectile != null || e.Gas != null) continue;

            EntityDef def = d.Def(e.DefId);
            CombatState? c = e.Combat;

            if (c != null && def.IsPersonnel) Suppression.Decay(s, d, e, c);

            if (def.Kind == EntityKind.Building)
            {
                if (def.Role == UnitRole.Trench || def.Role == UnitRole.Crossing)
                    TrenchSystem.UpdateCapture(s, d, e);

                if (e.Garrison != null && e.Garrison.Enclosed) HealGarrison(s, d, e);
                continue;
            }

            switch (def.Role)
            {
                case UnitRole.Medic:
                    RunMedic(s, d, e);
                    break;
                case UnitRole.Engineer:
                    RunWireCut(s, d, e);
                    RunRepair(s, d, e, def);
                    break;
                case UnitRole.Laborer:
                    RunRepair(s, d, e, def);
                    break;
            }
        }

        JunctionSystem.Run(s, d);
    }

    // --------------------------------------------------------------- medics ---

    /// <summary>
    /// Medic autocast: nearest wounded allied personnel within 6 tiles, ordered by lowest HP
    /// fraction then slot. One patient at a time; vehicles are Engineer work, never a medic's.
    /// </summary>
    private static void RunMedic(SimState s, GameData d, Entity medic)
    {
        if (medic.Move != null && medic.Move.Kind != MoveKind.None && medic.Move.Kind != MoveKind.Heal) return;

        int bestSlot = -1;
        int bestPermille = int.MaxValue;

        Fix64 searchR = SimConstants.MEDIC_SEARCH_RADIUS;
        Fix64 searchRSq = searchR * searchR;
        int r = searchR.CeilToInt();
        int cx = medic.Pos.TileX, cy = medic.Pos.TileY;

        for (int y = cy - r; y <= cy + r; y++)
        {
            for (int x = cx - r; x <= cx + r; x++)
            {
                for (int slot = s.Spatial.Head(x, y); slot >= 0; slot = s.Spatial.NextInBucket[slot])
                {
                    Entity? t = s.Entities[slot];
                    if (t == null || !t.IsAlive) continue;
                    if (t.Id == medic.Id) continue;
                    if (!s.IsAllyOrSelf(medic.PlayerId, t.PlayerId)) continue;

                    EntityDef tdef = d.Def(t.DefId);
                    if (!tdef.IsPersonnel) continue;

                    int maxHp = EffStats.MaxHp(s, d, t);
                    if (t.Hp >= maxHp) continue;
                    if (FixVec2.DistanceSquared(t.Pos, medic.Pos) > searchRSq) continue;

                    int permille = t.Hp * 1000 / SimMath.Max(1, maxHp);
                    bool better = bestSlot < 0 || permille < bestPermille
                                  || (permille == bestPermille && slot < bestSlot);
                    if (better) { bestSlot = slot; bestPermille = permille; }
                }
            }
        }

        if (bestSlot < 0) return;
        Entity patient = s.Entities[bestSlot]!;

        Fix64 healRange = SimConstants.MEDIC_HEAL_RANGE;
        if (FixVec2.DistanceSquared(patient.Pos, medic.Pos) > healRange * healRange)
        {
            MoveOrders.OrderSingleMove(s, d, medic, patient.Pos, MoveKind.Heal);
            return;
        }

        if (medic.Move != null) medic.Move.Clear();
        if (s.Tick % SimConstants.MEDIC_HEAL_PERIOD_TICKS != 0) return;

        int max = EffStats.MaxHp(s, d, patient);
        patient.Hp = SimMath.Min(max, patient.Hp + SimConstants.MEDIC_HEAL_AMOUNT);
    }

    // -------------------------------------------------------------- repair ---

    private static void RunRepair(SimState s, GameData d, Entity worker, EntityDef def)
    {
        EconState? ec = worker.Econ;
        if (ec == null || !ec.Repairing) return;

        Entity target;
        if (!s.TryGetAlive(ec.WorkTarget, out target)) { ec.Repairing = false; ec.WorkTarget = EntityId.None; return; }

        EntityDef tdef = d.Def(target.DefId);
        int maxHp = EffStats.MaxHp(s, d, target);
        if (target.Hp >= maxHp) { ec.Repairing = false; ec.WorkTarget = EntityId.None; return; }

        Fix64 range = Fix64.FromInt(2) + tdef.Radius;
        if (FixVec2.DistanceSquared(worker.Pos, target.Pos) > range * range)
        {
            if (worker.Move == null || worker.Move.Kind == MoveKind.None)
                MoveOrders.OrderSingleMove(s, d, worker, target.Pos, MoveKind.Repair);
            return;
        }
        if (worker.Move != null) worker.Move.Clear();

        // Engineers repair twice as fast as Laborers (M5 hooks the resource cost here).
        Fix64 rate = EffStats.BuildRatePerTick(s, d, worker);
        if (def.Role == UnitRole.Engineer) rate = rate * SimConstants.ENGINEER_REPAIR_MULTIPLIER;

        ec.Carried += rate;
        while (ec.Carried >= Fix64.One && target.Hp < maxHp)
        {
            ec.Carried -= Fix64.One;
            target.Hp++;
        }
        if (target.Hp >= maxHp) { ec.Repairing = false; ec.WorkTarget = EntityId.None; ec.Carried = Fix64.Zero; }
    }

    // ------------------------------------------------------------ wire cutting ---

    /// <summary>
    /// Engineers clear a wire tile with a 60-tick channel (M4-T6). Wire is cheap, spammable and
    /// counterable — this is the cheap counter; artillery is the expensive one.
    /// </summary>
    private static void RunWireCut(SimState s, GameData d, Entity engineer)
    {
        EconState? ec = engineer.Econ;
        if (ec == null || ec.WireCutTile < 0) return;

        MapGrid map = s.Map;
        if (ec.WireCutTile >= map.W * map.H) { ec.WireCutTile = -1; return; }

        int tx = ec.WireCutTile % map.W;
        int ty = ec.WireCutTile / map.W;

        // Somebody else (or a shell) already cleared it.
        if (!map.HasFlag(tx, ty, TileFlag.Wire)) { ec.WireCutTile = -1; ec.WireCutProgress = 0; return; }

        if (engineer.Pos.TileX != tx || engineer.Pos.TileY != ty)
        {
            ec.WireCutProgress = 0;
            if (engineer.Move == null || engineer.Move.Kind == MoveKind.None)
                MoveOrders.OrderSingleMove(s, d, engineer, FixVec2.TileCenter(tx, ty), MoveKind.Move);
            return;
        }

        if (engineer.Move != null) engineer.Move.Clear();

        ec.WireCutProgress++;
        if (ec.WireCutProgress < SimConstants.WIRE_CUT_TICKS) return;

        map.SetFlags(tx, ty, TileFlag.None, TileFlag.Wire);
        ec.WireCutTile = -1;
        ec.WireCutProgress = 0;
        s.Events.Emit(SimEventKind.Impact, engineer.Pos, engineer.Id.Slot, 0, 2);
    }

    private static void HealGarrison(SimState s, GameData d, Entity building)
    {
        if (s.Tick % SimConstants.GARRISON_HEAL_PERIOD_TICKS != 0) return;
        GarrisonState g = building.Garrison!;
        for (int i = 0; i < g.Occupants.Count; i++)
        {
            Entity occ;
            if (!s.TryGetAlive(g.Occupants[i], out occ)) continue;
            int max = EffStats.MaxHp(s, d, occ);
            occ.Hp = SimMath.Min(max, occ.Hp + SimConstants.GARRISON_HEAL_AMOUNT);
        }
    }
}
