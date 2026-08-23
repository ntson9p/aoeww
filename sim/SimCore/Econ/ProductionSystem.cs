namespace Entrenched.Sim;

/// <summary>
/// Training and research queues (M5-T4/T5).
///
/// AoE2 rules kept verbatim: research shares the building's queue slots; population is checked
/// at SPAWN, not at queue time, so a unit that finishes while you are housed simply waits at
/// 100% until a Billet goes up; cancelling refunds in full.
/// </summary>
public static class ProductionSystem
{
    public static void Run(SimState s, GameData d)
    {
        // Population ceiling: min(provided, match cap).
        for (int p = 0; p < s.Config.PlayerCount; p++)
        {
            Player pl = s.Players[p];
            pl.PopCap = SimMath.Min(pl.PopProvided, s.Config.PopCap);
        }

        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity b = maybe;
            if (!b.IsAlive) continue;

            ProductionState? q = b.Production;
            if (q == null || q.Queue.Count == 0) continue;
            if (b.Building != null && !b.Building.Complete) continue;

            int entry = q.Queue[0];

            if (entry >= ProductionState.TECH_ID_BASE)
            {
                AdvanceResearch(s, d, b, q, entry - ProductionState.TECH_ID_BASE);
            }
            else
            {
                AdvanceTraining(s, d, b, q, entry);
            }
        }
    }

    private static void AdvanceResearch(SimState s, GameData d, Entity b, ProductionState q, int techId)
    {
        if (techId < 0 || techId >= d.TechCount) { q.Queue.RemoveAt(0); q.ProgressTicks = 0; return; }

        TechDef tech = d.Techs[techId];
        int total = EffStats.ResearchTicks(s, d, b.PlayerId, tech);

        q.ProgressTicks++;
        if (q.ProgressTicks < total) return;

        q.ProgressTicks = 0;
        q.Queue.RemoveAt(0);
        TechEffects.ApplyTech(s, d, b.PlayerId, tech);
    }

    private static void AdvanceTraining(SimState s, GameData d, Entity b, ProductionState q, int defId)
    {
        if (!d.IsValidDef(defId)) { q.Queue.RemoveAt(0); q.ProgressTicks = 0; return; }

        EntityDef def = d.Def(defId);
        int total = EffStats.TrainTicks(s, d, b.PlayerId, defId);

        if (q.ProgressTicks < total)
        {
            q.ProgressTicks++;
            if (q.ProgressTicks < total) return;
        }

        // Finished. Population is checked HERE, at spawn (AoE2's housed behaviour).
        Player p = s.Players[b.PlayerId];
        if (p.PopUsed + def.PopCost > p.PopCap)
        {
            q.HousedWaiting = true;
            return;
        }
        q.HousedWaiting = false;

        int sx, sy;
        if (!FindSpawnTile(s, d, b, def, out sx, out sy)) return;    // no room; try again next tick

        EntityId id = s.SpawnEntity(defId, b.PlayerId, FixVec2.TileCenter(sx, sy));
        if (id.IsNone) return;

        Entity u = s.Entities[id.Slot]!;
        EntitySetup.InitializeUnit(s, d, u, def);
        p.PopUsed += def.PopCost;

        // Face away from the producer so the unit walks out, never into, the building.
        FixVec2 away = (u.Pos - b.Pos).NormalizedOr(FixVec2.UnitX);
        u.Facing = away;

        ApplyRally(s, d, u, q);

        q.Queue.RemoveAt(0);
        q.ProgressTicks = 0;
        s.Events.Emit(SimEventKind.TrainComplete, u.Pos, id.Slot, defId, b.PlayerId);
    }

    /// <summary>Deterministic ring scan outward from the footprint.</summary>
    private static bool FindSpawnTile(SimState s, GameData d, Entity b, EntityDef unitDef, out int outX, out int outY)
    {
        MapGrid map = s.Map;
        int ox = b.Building != null ? b.Building.OriginX : b.Pos.TileX;
        int oy = b.Building != null ? b.Building.OriginY : b.Pos.TileY;
        int w = b.Building != null ? b.Building.FootprintW : 1;
        int h = b.Building != null ? b.Building.FootprintH : 1;

        for (int ring = 1; ring <= 8; ring++)
        {
            for (int y = oy - ring; y < oy + h + ring; y++)
            {
                for (int x = ox - ring; x < ox + w + ring; x++)
                {
                    bool onRing = x == ox - ring || x == ox + w + ring - 1 || y == oy - ring || y == oy + h + ring - 1;
                    if (!onRing) continue;
                    if (!map.IsPassable(x, y, unitDef.Domain)) continue;
                    outX = x; outY = y;
                    return true;
                }
            }
        }
        outX = 0; outY = 0;
        return false;
    }

    private static void ApplyRally(SimState s, GameData d, Entity u, ProductionState q)
    {
        Entity target;
        if (!q.RallyTarget.IsNone && s.TryGetAlive(q.RallyTarget, out target))
        {
            EntityDef tdef = d.Def(target.DefId);
            if (target.Node != null)
            {
                if (u.Econ == null) u.Econ = new EconState { CarryCap = d.Def(u.DefId).CarryCap };
                u.Econ.GatherKind = EconomySystem.ResourceToGatherKind(target.Node.Resource);
                u.Econ.TargetNode = target.Id;
                return;
            }
            if (tdef.Kind == EntityKind.Building && target.Garrison != null)
            {
                MoveOrders.OrderSingleMove(s, d, u, target.Pos, MoveKind.GarrisonInto);
                return;
            }
            MoveOrders.OrderSingleMove(s, d, u, target.Pos, MoveKind.Move);
            return;
        }

        if (q.HasRally) MoveOrders.OrderSingleMove(s, d, u, q.Rally, MoveKind.Move);
    }

    // -------------------------------------------------------------- queueing ---

    /// <summary>Validation happens HERE, at execution time, never at submission (M5 pitfall 2).</summary>
    public static bool TryEnqueueUnit(SimState s, GameData d, Entity building, int defId)
    {
        ProductionState? q = building.Production;
        if (q == null) return false;
        if (q.Queue.Count >= SimConstants.PRODUCTION_QUEUE_CAP) return false;
        if (!d.IsValidDef(defId)) return false;

        EntityDef def = d.Def(defId);
        EntityDef bdef = d.Def(building.DefId);
        if (bdef.Build == null) return false;

        bool trains = false;
        for (int i = 0; i < bdef.Build.TrainDefIds.Count; i++)
            if (bdef.Build.TrainDefIds[i] == defId) { trains = true; break; }
        if (!trains) return false;

        if (!TechEffects.IsUnlocked(s, d, building.PlayerId, defId)) return false;

        Player p = s.Players[building.PlayerId];
        int[] cost = s.Scratch.CostScratch;
        EffStats.Cost(s, d, building.PlayerId, defId, cost);
        if (!p.CanAfford(cost)) return false;

        p.Pay(cost);
        q.Queue.Add(defId);
        return true;
    }

    public static bool TryEnqueueTech(SimState s, GameData d, Entity building, int techId)
    {
        ProductionState? q = building.Production;
        if (q == null) return false;
        if (q.Queue.Count >= SimConstants.PRODUCTION_QUEUE_CAP) return false;
        if (techId < 0 || techId >= d.TechCount) return false;

        TechDef tech = d.Techs[techId];
        if (tech.BuildingDefId != building.DefId) return false;
        if (!TechEffects.IsTechAvailable(s, d, building.PlayerId, techId)) return false;

        // Already queued anywhere for this player? Researching a tech twice is not a thing.
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || e.Production == null || e.PlayerId != building.PlayerId) continue;
            for (int i = 0; i < e.Production.Queue.Count; i++)
                if (e.Production.Queue[i] == techId + ProductionState.TECH_ID_BASE) return false;
        }

        // Phase-up needs two completed buildings of the current phase (the AoE2 rule).
        if (tech.AdvancesToPhase > 0 && !HasTwoCurrentPhaseBuildings(s, d, building.PlayerId)) return false;

        Player p = s.Players[building.PlayerId];
        if (!p.CanAfford(tech.Cost)) return false;
        p.Pay(tech.Cost);

        q.Queue.Add(techId + ProductionState.TECH_ID_BASE);
        if (tech.AdvancesToPhase > 0) p.AdvancingPhase = true;
        return true;
    }

    private static bool HasTwoCurrentPhaseBuildings(SimState s, GameData d, int playerIndex)
    {
        int phase = s.Players[playerIndex].Phase;
        int distinct = 0;
        int firstDefId = -1;

        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive) continue;
            if (e.PlayerId != playerIndex) continue;
            if (e.Building == null || !e.Building.Complete) continue;

            EntityDef def = d.Def(e.DefId);
            if (def.Phase != phase) continue;
            if (def.Role == UnitRole.Hq) continue;

            if (firstDefId < 0) { firstDefId = e.DefId; distinct = 1; }
            else if (e.DefId != firstDefId) { distinct = 2; break; }
        }
        return distinct >= 2;
    }

    /// <summary>Cancels a queue entry and refunds it in full (AoE2 behaviour).</summary>
    public static void CancelQueueEntry(SimState s, GameData d, Entity building, int index)
    {
        ProductionState? q = building.Production;
        if (q == null || q.Queue.Count == 0) return;
        if (index < 0) index = q.Queue.Count - 1;
        if (index >= q.Queue.Count) return;

        int entry = q.Queue[index];
        Player p = s.Players[building.PlayerId];

        if (entry >= ProductionState.TECH_ID_BASE)
        {
            int techId = entry - ProductionState.TECH_ID_BASE;
            if (techId >= 0 && techId < d.TechCount)
            {
                p.Refund(d.Techs[techId].Cost, SimConstants.REFUND_BEFORE_START_PCT);
                if (d.Techs[techId].AdvancesToPhase > 0) p.AdvancingPhase = false;
            }
        }
        else if (d.IsValidDef(entry))
        {
            int[] cost = s.Scratch.CostScratch;
            EffStats.Cost(s, d, building.PlayerId, entry, cost);
            p.Refund(cost, SimConstants.REFUND_BEFORE_START_PCT);
        }

        q.Queue.RemoveAt(index);
        if (index == 0) q.ProgressTicks = 0;
    }
}
