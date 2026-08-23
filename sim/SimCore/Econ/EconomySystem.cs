namespace Entrenched.Sim;

/// <summary>
/// Gathering, construction, herdables and trade (M5-T2/T3/T6).
///
/// The economy IS AoE2's: Laborers walk to a node, fill a 10-unit sack, walk it to the nearest
/// drop-off, and come back. Farms deplete and auto-reseed; mines and derricks run out and force
/// expansion. If a change makes this feel less like AoE2, revert it (DESIGN 4.3).
/// </summary>
public static class EconomySystem
{
    public static void Run(SimState s, GameData d)
    {
        CountBuilders(s, d);
        AdvanceConstruction(s, d);
        RunWorkers(s, d);
        RunHerdables(s, d);
        RunTrade(s, d);
        SampleStats(s, d);
    }

    // --------------------------------------------------------- construction ---

    private static void CountBuilders(SimState s, GameData d)
    {
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null) continue;
            if (e.Building != null) e.Building.BuildersThisTick = 0;
        }

        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity w = maybe;
            if (!w.IsAlive) continue;
            EconState? ec = w.Econ;
            if (ec == null || ec.Repairing) continue;
            if (ec.WorkTarget.IsNone) continue;

            Entity site;
            if (!s.TryGetAlive(ec.WorkTarget, out site) || site.Building == null || site.Building.Complete)
            {
                ec.WorkTarget = EntityId.None;
                continue;
            }

            EntityDef sdef = d.Def(site.DefId);
            Fix64 range = Fix64.One + Fix64.MulDiv(Fix64.FromInt(SimMath.Max(sdef.Build!.FootprintW, sdef.Build.FootprintH)), 1, 2);
            if (FixVec2.DistanceSquared(w.Pos, site.Pos) > range * range)
            {
                if (w.Move == null || w.Move.Kind == MoveKind.None)
                    MoveOrders.OrderSingleMove(s, d, w, site.Pos, MoveKind.BuildAt);
                continue;
            }

            if (w.Move != null) w.Move.Clear();
            site.Building.BuildersThisTick++;
        }
    }

    private static void AdvanceConstruction(SimState s, GameData d)
    {
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity b = maybe;
            if (!b.IsAlive) continue;
            BuildingState? bs = b.Building;
            if (bs == null || bs.Complete) continue;

            int n = bs.BuildersThisTick;
            if (n <= 0) continue;

            // AoE2's diminishing returns: n builders progress at 3n/(n+2) times one builder's rate.
            Fix64 perTick = Fix64.MulDiv(Fix64.FromInt(n), SimConstants.BUILD_RATE_NUM, n + SimConstants.BUILD_RATE_DEN_OFFSET);
            perTick = perTick * s.Players[b.PlayerId].Mods.GetRate(b.DefId, RateSlot.BuildSpeed);

            int progress = bs.BuildProgressTicks;
            Fix64 acc = bs.BuildAccumulator;
            Trickle.Accrue(ref acc, perTick, ref progress);
            bs.BuildAccumulator = acc;
            bs.BuildProgressTicks = progress;

            // HP ramps from 1 to full across construction (AoE2 foundations are fragile).
            int maxHp = EffStats.MaxHp(s, d, b);
            int target = SimMath.Max(1, maxHp * bs.BuildProgressTicks / SimMath.Max(1, bs.BuildTotalTicks));
            if (target > b.Hp) b.Hp = SimMath.Min(maxHp, target);

            if (bs.BuildProgressTicks >= bs.BuildTotalTicks) Complete(s, d, b, bs);
        }
    }

    public static void Complete(SimState s, GameData d, Entity b, BuildingState bs)
    {
        bs.Complete = true;
        bs.BuildProgressTicks = bs.BuildTotalTicks;
        b.Hp = EffStats.MaxHp(s, d, b);

        EntityDef def = d.Def(b.DefId);
        if (def.Build != null && def.Build.PopProvided > 0 && b.PlayerId < s.Players.Length)
            s.Players[b.PlayerId].PopProvided += def.Build.PopProvided;

        if (def.Build != null && def.Build.GarrisonCap > 0 && b.Garrison == null)
        {
            b.Garrison = new GarrisonState
            {
                Capacity = def.Build.GarrisonCap,
                Enclosed = def.Build.Enclosed,
            };
        }

        if (def.Role == UnitRole.Trench)
            s.Map.SetFlags(b.Pos.TileX, b.Pos.TileY, TileFlag.TrenchLine, TileFlag.None);
        else if (def.Role == UnitRole.Crossing)
            s.Map.SetFlags(b.Pos.TileX, b.Pos.TileY, (byte)(TileFlag.TrenchLine | TileFlag.Crossing), TileFlag.None);
        else if (def.Role == UnitRole.Wire)
            s.Map.SetFlags(b.Pos.TileX, b.Pos.TileY, TileFlag.Wire, TileFlag.None);

        if (def.Role == UnitRole.Monument && s.Config.VictoryMonument
            && b.PlayerId >= 0 && b.PlayerId < s.Victory.MonumentCountdown.Length)
        {
            s.Victory.MonumentCountdown[b.PlayerId] = SimConstants.MONUMENT_COUNTDOWN_TICKS;
        }

        s.Events.Emit(SimEventKind.BuildComplete, b.Pos, b.Id.Slot, b.DefId, b.PlayerId);
    }

    // -------------------------------------------------------------- workers ---

    private static void RunWorkers(SimState s, GameData d)
    {
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity w = maybe;
            if (!w.IsAlive) continue;
            if (!w.GarrisonedIn.IsNone) continue;

            EconState? ec = w.Econ;
            if (ec == null) continue;
            if (ec.Repairing) continue;
            if (!ec.WorkTarget.IsNone) continue;
            if (ec.GatherKind == GatherKind.None)
            {
                ec.IdleTicks++;
                continue;
            }
            ec.IdleTicks = 0;

            // Full sack: walk it home.
            if (ec.Carried >= Fix64.FromInt(ec.CarryCap))
            {
                DeliverOrWalk(s, d, w, ec);
                continue;
            }

            Entity node;
            if (!s.TryGetAlive(ec.TargetNode, out node) || node.Node == null || node.Node.Remaining <= 0)
            {
                if (!Retarget(s, d, w, ec)) { ec.GatherKind = GatherKind.None; ec.IdleTicks++; }
                continue;
            }

            EntityDef ndef = d.Def(node.DefId);
            Fix64 range = Fix64.One + ndef.Radius;
            if (FixVec2.DistanceSquared(w.Pos, node.Pos) > range * range)
            {
                if (w.Move == null || w.Move.Kind == MoveKind.None)
                    MoveOrders.OrderSingleMove(s, d, w, node.Pos, MoveKind.GatherAt);
                continue;
            }
            if (w.Move != null) w.Move.Clear();

            Gather(s, d, w, ec, node);
        }
    }

    private static void Gather(SimState s, GameData d, Entity w, EconState ec, Entity node)
    {
        NodeState ns = node.Node!;
        if (ec.CarriedResource >= 0 && ec.CarriedResource != ns.Resource)
        {
            // Switching resource: whatever is in the sack is dropped rather than transmuted.
            ec.Carried = Fix64.Zero;
        }
        ec.CarriedResource = ns.Resource;

        Fix64 rate = EffStats.GatherRatePerTick(s, d, w);
        if (rate.Raw <= 0) return;

        int wholeBefore = ec.Carried.FloorToInt();
        ec.Carried += rate;
        int wholeAfter = ec.Carried.FloorToInt();
        int gained = wholeAfter - wholeBefore;

        if (gained > 0)
        {
            int taken = SimMath.Min(gained, ns.Remaining);
            ns.Remaining -= taken;
            if (taken < gained) ec.Carried -= Fix64.FromInt(gained - taken);
            if (ns.Remaining <= 0) Deplete(s, d, node, ns);
        }

        Fix64 cap = Fix64.FromInt(ec.CarryCap);
        if (ec.Carried > cap) ec.Carried = cap;
    }

    private static void Deplete(SimState s, GameData d, Entity node, NodeState ns)
    {
        if (ns.Kind == ResourceNodeKind.Farm && ns.AutoReseed)
        {
            Player owner = s.Players[node.PlayerId];
            if (owner.Stock[SimConstants.RES_WOOD] >= SimConstants.FARM_RESEED_WOOD)
            {
                owner.Stock[SimConstants.RES_WOOD] -= SimConstants.FARM_RESEED_WOOD;
                ns.Remaining = SimConstants.FARM_FOOD;
                return;
            }
        }
        node.Hp = 0;
        node.PendingDestroy = true;
    }

    /// <summary>Nearest same-kind node within 8 tiles, ordered by (distance squared, slot).</summary>
    private static bool Retarget(SimState s, GameData d, Entity w, EconState ec)
    {
        int want = GatherKindToResource(ec.GatherKind);
        Fix64 radius = SimConstants.RETARGET_RADIUS;
        Fix64 radiusSq = radius * radius;
        int r = radius.CeilToInt();
        int cx = w.Pos.TileX, cy = w.Pos.TileY;

        int best = -1;
        Fix64 bestDistSq = Fix64.MaxValue;

        for (int y = cy - r; y <= cy + r; y++)
        {
            for (int x = cx - r; x <= cx + r; x++)
            {
                for (int slot = s.Spatial.Head(x, y); slot >= 0; slot = s.Spatial.NextInBucket[slot])
                {
                    Entity? t = s.Entities[slot];
                    if (t == null || !t.IsAlive || t.Node == null) continue;
                    if (t.Node.Remaining <= 0) continue;
                    if (t.Node.Resource != want) continue;
                    Fix64 dsq = FixVec2.DistanceSquared(t.Pos, w.Pos);
                    if (dsq > radiusSq) continue;
                    bool better = best < 0 || dsq < bestDistSq || (dsq == bestDistSq && slot < best);
                    if (better) { best = slot; bestDistSq = dsq; }
                }
            }
        }

        if (best < 0) return false;
        ec.TargetNode = s.Entities[best]!.Id;
        return true;
    }

    private static void DeliverOrWalk(SimState s, GameData d, Entity w, EconState ec)
    {
        Entity drop;
        if (!s.TryGetAlive(ec.DropOff, out drop) || drop.Building == null || !drop.Building.Complete
            || !AcceptsResource(d, drop, ec.CarriedResource))
        {
            int found = FindDropOff(s, d, w, ec.CarriedResource);
            if (found < 0) return;
            ec.DropOff = s.Entities[found]!.Id;
            drop = s.Entities[found]!;
        }

        EntityDef ddef = d.Def(drop.DefId);
        Fix64 range = Fix64.One + Fix64.MulDiv(Fix64.FromInt(SimMath.Max(ddef.Build!.FootprintW, ddef.Build.FootprintH)), 1, 2);
        if (FixVec2.DistanceSquared(w.Pos, drop.Pos) > range * range)
        {
            if (w.Move == null || w.Move.Kind == MoveKind.None)
                MoveOrders.OrderSingleMove(s, d, w, drop.Pos, MoveKind.ReturnResource);
            return;
        }

        if (w.Move != null) w.Move.Clear();

        int amount = ec.Carried.FloorToInt();
        if (amount > 0 && ec.CarriedResource >= 0 && w.PlayerId < s.Players.Length)
        {
            Player p = s.Players[w.PlayerId];
            p.Stock[ec.CarriedResource] += amount;
            p.TotalGathered[ec.CarriedResource] += amount;
            s.Events.Emit(SimEventKind.ResourceDropped, w.Pos, w.PlayerId, ec.CarriedResource, amount);
        }
        ec.Carried -= Fix64.FromInt(amount);   // keep the fractional remainder, never round it away
    }

    private static bool AcceptsResource(GameData d, Entity building, int resource)
    {
        if (resource < 0) return false;
        EntityDef def = d.Def(building.DefId);
        return def.Build != null && def.Build.DropOff[resource];
    }

    private static int FindDropOff(SimState s, GameData d, Entity w, int resource)
    {
        if (resource < 0) return -1;
        int best = -1;
        Fix64 bestDistSq = Fix64.MaxValue;

        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? t = s.Entities[slot];
            if (t == null || !t.IsAlive) continue;
            if (t.PlayerId != w.PlayerId) continue;
            if (t.Building == null || !t.Building.Complete) continue;
            if (!AcceptsResource(d, t, resource)) continue;

            Fix64 dsq = FixVec2.DistanceSquared(t.Pos, w.Pos);
            bool better = best < 0 || dsq < bestDistSq || (dsq == bestDistSq && slot < best);
            if (better) { best = slot; bestDistSq = dsq; }
        }
        return best;
    }

    public static int GatherKindToResource(GatherKind k)
    {
        switch (k)
        {
            case GatherKind.Food: return SimConstants.RES_FOOD;
            case GatherKind.Wood: return SimConstants.RES_WOOD;
            case GatherKind.Steel: return SimConstants.RES_STEEL;
            case GatherKind.Fuel: return SimConstants.RES_FUEL;
            default: return -1;
        }
    }

    public static GatherKind ResourceToGatherKind(int resource)
    {
        switch (resource)
        {
            case SimConstants.RES_FOOD: return GatherKind.Food;
            case SimConstants.RES_WOOD: return GatherKind.Wood;
            case SimConstants.RES_STEEL: return GatherKind.Steel;
            case SimConstants.RES_FUEL: return GatherKind.Fuel;
            default: return GatherKind.None;
        }
    }

    // ------------------------------------------------------------ herdables ---

    /// <summary>Cattle convert to whoever stands closest, exactly like AoE2 sheep.</summary>
    private static void RunHerdables(SimState s, GameData d)
    {
        if (s.Tick % 10 != 0) return;

        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity n = maybe;
            if (!n.IsAlive || n.Node == null || !n.Node.Herdable) continue;

            int best = -1;
            Fix64 bestDistSq = Fix64.FromInt(9);   // 3 tiles

            for (int y = n.Pos.TileY - 3; y <= n.Pos.TileY + 3; y++)
            {
                for (int x = n.Pos.TileX - 3; x <= n.Pos.TileX + 3; x++)
                {
                    for (int t = s.Spatial.Head(x, y); t >= 0; t = s.Spatial.NextInBucket[t])
                    {
                        Entity? u = s.Entities[t];
                        if (u == null || !u.IsAlive) continue;
                        if (d.Def(u.DefId).Kind != EntityKind.Unit) continue;
                        if (u.PlayerId == s.GaiaPlayerIndex) continue;
                        Fix64 dsq = FixVec2.DistanceSquared(u.Pos, n.Pos);
                        if (dsq > bestDistSq) continue;
                        bool better = best < 0 || dsq < bestDistSq || (dsq == bestDistSq && t < best);
                        if (better) { best = t; bestDistSq = dsq; }
                    }
                }
            }

            if (best >= 0) n.PlayerId = s.Entities[best]!.PlayerId;
        }
    }

    // ---------------------------------------------------------------- trade ---

    /// <summary>Supply trucks shuttle between exchanges; Steel per round trip scales with distance.</summary>
    private static void RunTrade(SimState s, GameData d)
    {
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity t = maybe;
            if (!t.IsAlive) continue;
            TradeState? tr = t.Trade;
            if (tr == null) continue;

            Entity home, remote;
            if (!s.TryGetAlive(tr.HomeExchange, out home) || !s.TryGetAlive(tr.RemoteExchange, out remote))
            {
                t.Trade = null;
                continue;
            }

            Entity destination = tr.Outbound ? remote : home;
            Fix64 arriveSq = Fix64.FromInt(4);
            if (FixVec2.DistanceSquared(t.Pos, destination.Pos) > arriveSq)
            {
                if (t.Move == null || t.Move.Kind == MoveKind.None)
                    MoveOrders.OrderSingleMove(s, d, t, destination.Pos, MoveKind.Trade);
                continue;
            }

            if (!tr.Outbound)
            {
                Fix64 profit = tr.RouteDistanceTiles * SimConstants.TRADE_RATE_PER_TILE;
                int whole = profit.FloorToInt();
                if (whole > 0 && t.PlayerId < s.Players.Length)
                {
                    s.Players[t.PlayerId].Stock[SimConstants.RES_STEEL] += whole;
                    s.Players[t.PlayerId].TotalGathered[SimConstants.RES_STEEL] += whole;
                }
            }
            else
            {
                tr.RouteDistanceTiles = FixVec2.Distance(home.Pos, remote.Pos);
            }

            tr.Outbound = !tr.Outbound;
            if (t.Move != null) t.Move.Clear();
        }
    }

    // ----------------------------------------------------------- statistics ---

    private static void SampleStats(SimState s, GameData d)
    {
        if (s.Tick % SimConstants.TICKS_PER_MINUTE != 0) return;

        for (int p = 0; p < s.Config.PlayerCount; p++)
        {
            Player pl = s.Players[p];
            StatSample sample = default;
            sample.Tick = s.Tick;
            sample.PlayerId = p;
            sample.PopUsed = pl.PopUsed;
            for (int i = 0; i < SimConstants.RES_COUNT; i++) sample.TotalResources += pl.Stock[i];

            for (int slot = 0; slot < s.Entities.Count; slot++)
            {
                Entity? e = s.Entities[slot];
                if (e == null || !e.IsAlive || e.PlayerId != p) continue;
                EntityDef def = d.Def(e.DefId);
                if (def.Kind != EntityKind.Unit) continue;
                if (def.IsMilitary) sample.ArmyValue += def.VsValue;
                else if ((def.Flags & DefFlag.CanGather) != 0) sample.EcoWorkers++;
            }

            s.Stats.Add(sample);
        }
    }
}
