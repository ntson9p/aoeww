using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// Executes the tick's authoritative command list, in list order.
///
/// VALIDATION DOCTRINE (permanent): every command re-checks legality against the CURRENT state
/// at execution time — ownership, alive, phase, tech, resources, placement. Commands are always
/// at least one tick stale by design, and multiplayer makes them staler. An illegal command is
/// silently dropped (debug-logged). The sim never trusts and never throws.
/// </summary>
public static class CommandExecutor
{
    public static void ApplyCommands(SimState s, GameData d)
    {
        List<Command> list = s.TickCommands;
        for (int i = 0; i < list.Count; i++) Execute(s, d, list[i]);
    }

    public static void Execute(SimState s, GameData d, Command cmd)
    {
        int player = cmd.PlayerId;
        if (player < 0 || player >= s.Config.PlayerCount) { Drop("bad player index"); return; }
        if (!s.Players[player].Alive && cmd.Type != CommandType.Resign) { Drop("player is defeated"); return; }

        switch (cmd.Type)
        {
            case CommandType.DebugSpawn: DoDebugSpawn(s, d, (DebugSpawnCommand)cmd); break;
            case CommandType.Delete: DoDelete(s, d, (DeleteCommand)cmd); break;
            case CommandType.Move: DoMove(s, d, (MoveCommand)cmd); break;
            case CommandType.AttackTarget: DoAttackTarget(s, d, (AttackTargetCommand)cmd); break;
            case CommandType.AttackGround: DoAttackGround(s, d, (AttackGroundCommand)cmd); break;
            case CommandType.Stop: DoStop(s, d, (StopCommand)cmd); break;
            case CommandType.Train: DoTrain(s, d, (TrainCommand)cmd); break;
            case CommandType.CancelQueue: DoCancelQueue(s, d, (CancelQueueCommand)cmd); break;
            case CommandType.Build: DoBuild(s, d, (BuildCommand)cmd); break;
            case CommandType.Gather: DoGather(s, d, (GatherCommand)cmd); break;
            case CommandType.Research: DoResearch(s, d, (ResearchCommand)cmd); break;
            case CommandType.SetRally: DoSetRally(s, d, (SetRallyCommand)cmd); break;
            case CommandType.SetStance: DoSetStance(s, d, (SetStanceCommand)cmd); break;
            case CommandType.SetFormation: DoSetFormation(s, d, (SetFormationCommand)cmd); break;
            case CommandType.Garrison: DoGarrison(s, d, (GarrisonCommand)cmd); break;
            case CommandType.Ungarrison: DoUngarrison(s, d, (UngarrisonCommand)cmd); break;
            case CommandType.Ability: DoAbility(s, d, (AbilityCommand)cmd); break;
            case CommandType.Tribute: DoTribute(s, d, (TributeCommand)cmd); break;
            case CommandType.Market: DoMarket(s, d, (MarketCommand)cmd); break;
            case CommandType.DigIn: DoDigIn(s, d, (DigInCommand)cmd); break;
            case CommandType.SetTrenchFacing: DoSetTrenchFacing(s, d, (SetTrenchFacingCommand)cmd); break;
            case CommandType.Resign: DoResign(s, d, cmd); break;
        }
    }

    private static void Drop(string reason) => SimDebug.Log("command dropped: " + reason);

    /// <summary>Resolves a selection to owned, living entity slots in ASCENDING slot order.</summary>
    private static List<int> Own(SimState s, UnitsCommand cmd)
    {
        List<int> outSlots = s.Scratch.OrderUnits;
        outSlots.Clear();
        EntityId[] units = cmd.Units;
        int n = units.Length;
        if (n > SimConstants.MAX_SELECTION) n = SimConstants.MAX_SELECTION;

        for (int i = 0; i < n; i++)
        {
            Entity e;
            if (!s.TryGetAlive(units[i], out e)) continue;
            if (e.PlayerId != cmd.PlayerId) continue;
            outSlots.Add(units[i].Slot);
        }
        outSlots.Sort();

        // De-duplicate: a selection may legitimately name the same unit twice.
        int w = 0;
        for (int i = 0; i < outSlots.Count; i++)
        {
            if (i > 0 && outSlots[i] == outSlots[i - 1]) continue;
            outSlots[w++] = outSlots[i];
        }
        outSlots.RemoveRange(w, outSlots.Count - w);
        return outSlots;
    }

    // ================================================================ M2 ===

    private static void DoDebugSpawn(SimState s, GameData d, DebugSpawnCommand cmd)
    {
        if (!s.Config.DevCheats) { Drop("DebugSpawn without DevCheats"); return; }
        if (!d.IsValidDef(cmd.DefId)) { Drop("DebugSpawn unknown def"); return; }

        int owner = cmd.TargetPlayer;
        if (owner < 0 || owner >= s.Players.Length) owner = cmd.PlayerId;

        EntityDef def = d.Def(cmd.DefId);
        int count = SimMath.Clamp(cmd.Count, 1, 64);

        // Dev-gated, but still clamped: an entity outside the map would index the tile arrays
        // out of range, and the sim never throws.
        FixVec2 origin = FixVec2.TileCenter(SimMath.Clamp(cmd.Pos.TileX, 0, s.Map.W - 1),
                                            SimMath.Clamp(cmd.Pos.TileY, 0, s.Map.H - 1));

        for (int i = 0; i < count; i++)
        {
            if (def.Kind == EntityKind.Building)
            {
                EntitySetup.SpawnBuilding(s, d, cmd.DefId, owner, origin.TileX, origin.TileY, false, 0);
                continue;
            }
            if (def.Kind == EntityKind.ResourceNode)
            {
                EntitySetup.SpawnNode(s, d, cmd.DefId, origin.TileX, origin.TileY);
                continue;
            }

            // Units spread over a deterministic ring so a stack of 20 does not start coincident.
            int ring = i == 0 ? 0 : 1 + (i - 1) / 8;
            int step = i == 0 ? 0 : (i - 1) % 8;
            FixVec2 pos = origin;
            if (ring > 0)
                pos = pos + new FixVec2(Fix64.FromInt(MapGrid.NeighborDx[step] * ring),
                                        Fix64.FromInt(MapGrid.NeighborDy[step] * ring));
            pos = new FixVec2(Fix64.Clamp(pos.X, Fix64.Zero, Fix64.FromInt(s.Map.W) - Fix64.Epsilon),
                              Fix64.Clamp(pos.Y, Fix64.Zero, Fix64.FromInt(s.Map.H) - Fix64.Epsilon));

            EntityId id = s.SpawnEntity(cmd.DefId, owner, pos);
            if (id.IsNone) return;
            Entity e = s.Entities[id.Slot]!;
            EntitySetup.InitializeUnit(s, d, e, def);
            if (cmd.Facing != FixVec2.Zero) e.Facing = cmd.Facing.NormalizedOr(FixVec2.UnitX);
            s.Players[owner].PopUsed += def.PopCost;
        }
    }

    private static void DoDelete(SimState s, GameData d, DeleteCommand cmd)
    {
        List<int> slots = Own(s, cmd);
        Player p = s.Players[cmd.PlayerId];

        for (int i = 0; i < slots.Count; i++)
        {
            Entity e = s.Entities[slots[i]]!;

            // Cancelling a foundation refunds: in full before any work went in, half afterwards.
            // Integer halves round DOWN, so a cancel loop can never mint resources.
            if (e.Building != null && !e.Building.Complete)
            {
                int percent = e.Building.BuildProgressTicks > 0
                            ? SimConstants.REFUND_AFTER_START_PCT
                            : SimConstants.REFUND_BEFORE_START_PCT;
                p.Refund(e.Building.PaidCost, percent);
            }

            e.Hp = 0;
            e.PendingDestroy = true;
        }
    }

    // ================================================================ M3 ===

    private static void DoMove(SimState s, GameData d, MoveCommand cmd)
    {
        List<int> slots = Own(s, cmd);
        if (slots.Count == 0) return;
        MoveOrders.OrderGroupMove(s, d, slots, cmd.Target, cmd.Kind, cmd.Formation);
    }

    private static void DoStop(SimState s, GameData d, StopCommand cmd)
    {
        List<int> slots = Own(s, cmd);
        for (int i = 0; i < slots.Count; i++) MoveOrders.Stop(s, s.Entities[slots[i]]!);
    }

    private static void DoSetStance(SimState s, GameData d, SetStanceCommand cmd)
    {
        List<int> slots = Own(s, cmd);
        for (int i = 0; i < slots.Count; i++)
        {
            Entity e = s.Entities[slots[i]]!;
            e.Stance = cmd.Stance;
            if (e.Move != null) e.Move.LeashAnchor = e.Pos;
        }
    }

    private static void DoSetFormation(SimState s, GameData d, SetFormationCommand cmd)
    {
        // Formation is applied on the next move order; storing it per unit would be hidden state.
        List<int> slots = Own(s, cmd);
        if (slots.Count == 0) return;
        FixVec2 centroid = Centroid(s, slots);
        MoveOrders.OrderGroupMove(s, d, slots, centroid, MoveOrderKind.Move, cmd.Formation);
    }

    private static FixVec2 Centroid(SimState s, List<int> slots)
    {
        Fix64 sx = Fix64.Zero, sy = Fix64.Zero;
        for (int i = 0; i < slots.Count; i++)
        {
            Entity e = s.Entities[slots[i]]!;
            sx += e.Pos.X; sy += e.Pos.Y;
        }
        return new FixVec2(sx / slots.Count, sy / slots.Count);
    }

    // ================================================================ M4 ===

    private static void DoAttackTarget(SimState s, GameData d, AttackTargetCommand cmd)
    {
        Entity target;
        if (!s.TryGetAlive(cmd.Target, out target)) { Drop("attack target gone"); return; }

        List<int> slots = Own(s, cmd);
        for (int i = 0; i < slots.Count; i++)
        {
            Entity e = s.Entities[slots[i]]!;
            if (e.Combat == null) continue;
            e.Combat.Target = target.Id;
            e.Combat.TargetIsManual = true;
            e.Combat.HasGroundTarget = false;
        }
    }

    private static void DoAttackGround(SimState s, GameData d, AttackGroundCommand cmd)
    {
        List<int> slots = Own(s, cmd);
        for (int i = 0; i < slots.Count; i++)
        {
            Entity e = s.Entities[slots[i]]!;
            if (e.Combat == null) continue;
            EntityDef def = d.Def(e.DefId);
            if (def.Weapon == null || !def.Weapon.Indirect) continue;   // only indirect fire may shell ground
            e.Combat.GroundTarget = cmd.Target;
            e.Combat.HasGroundTarget = true;
            e.Combat.TargetIsManual = true;
            e.Combat.Target = EntityId.None;
        }
    }

    private static void DoGarrison(SimState s, GameData d, GarrisonCommand cmd)
    {
        Entity holder;
        if (!s.TryGetAlive(cmd.Target, out holder)) { Drop("garrison target gone"); return; }
        if (holder.Garrison == null) { Drop("target cannot garrison"); return; }
        if (!s.IsAllyOrSelf(cmd.PlayerId, holder.PlayerId)) { Drop("garrison into a hostile building"); return; }

        List<int> slots = Own(s, cmd);
        for (int i = 0; i < slots.Count; i++)
        {
            Entity e = s.Entities[slots[i]]!;
            if (d.Def(e.DefId).Kind != EntityKind.Unit) continue;

            Fix64 range = Fix64.Two + d.Def(holder.DefId).Radius;
            if (FixVec2.DistanceSquared(e.Pos, holder.Pos) > range * range)
            {
                MoveOrders.OrderSingleMove(s, d, e, holder.Pos, MoveKind.GarrisonInto);
                continue;
            }
            TrenchSystem.TryGarrison(s, d, e, holder);
        }
    }

    private static void DoUngarrison(SimState s, GameData d, UngarrisonCommand cmd)
    {
        List<int> slots = Own(s, cmd);
        for (int i = 0; i < slots.Count; i++)
        {
            Entity holder = s.Entities[slots[i]]!;
            if (holder.Garrison == null) continue;
            TrenchSystem.EjectAll(s, d, holder);
        }
    }

    private static void DoDigIn(SimState s, GameData d, DigInCommand cmd)
    {
        if (!s.Players[cmd.PlayerId].Mods.HasFlag(PlayerFlag.EntrenchingTools)) { Drop("Dig In not researched"); return; }

        List<int> slots = Own(s, cmd);
        for (int i = 0; i < slots.Count; i++)
        {
            Entity e = s.Entities[slots[i]]!;
            EntityDef def = d.Def(e.DefId);
            if ((def.Flags & DefFlag.CanDigIn) == 0) continue;
            CombatState? c = e.Combat;
            if (c == null) continue;

            if (cmd.DigIn)
            {
                if (c.DigState != DigState.None) continue;
                if (e.Move != null) e.Move.Clear();
                c.DigState = DigState.Digging;
                c.DigProgress = 0;
            }
            else
            {
                if (c.DigState != DigState.DugIn) continue;
                c.DigState = DigState.Undigging;
                c.DigProgress = 0;
            }
        }
    }

    private static void DoSetTrenchFacing(SimState s, GameData d, SetTrenchFacingCommand cmd)
    {
        List<int> slots = Own(s, cmd);
        for (int i = 0; i < slots.Count; i++)
        {
            Entity e = s.Entities[slots[i]]!;
            EntityDef def = d.Def(e.DefId);
            if (def.Role != UnitRole.Trench && def.Role != UnitRole.Crossing) continue;
            if (e.Combat == null) continue;
            e.Combat.Facing4 = (byte)(cmd.Facing4 & 3);
            e.Combat.FacingChangeProgress = SimConstants.TRENCH_FACING_CHANGE_TICKS;
            e.Facing = TrenchSystem.Facing4ToVec(e.Combat.Facing4);
        }
    }

    private static void DoAbility(SimState s, GameData d, AbilityCommand cmd)
    {
        List<int> slots = Own(s, cmd);
        for (int i = 0; i < slots.Count; i++)
        {
            Entity e = s.Entities[slots[i]]!;
            CombatState? c = e.Combat;
            EntityDef def = d.Def(e.DefId);

            switch (cmd.Ability)
            {
                case AbilityId.WhistleCharge:
                {
                    if (c == null || def.Role != UnitRole.Officer) continue;
                    if (c.ChargeCooldown > 0) continue;
                    c.ChargeCooldown = SimConstants.WHISTLE_CHARGE_COOLDOWN;

                    // Every friendly personnel unit in the aura gets the immunity window.
                    Fix64 radius = SimConstants.OFFICER_AURA_RADIUS;
                    Fix64 radiusSq = radius * radius;
                    int r = radius.CeilToInt();
                    for (int y = e.Pos.TileY - r; y <= e.Pos.TileY + r; y++)
                    {
                        for (int x = e.Pos.TileX - r; x <= e.Pos.TileX + r; x++)
                        {
                            for (int t = s.Spatial.Head(x, y); t >= 0; t = s.Spatial.NextInBucket[t])
                            {
                                Entity? u = s.Entities[t];
                                if (u == null || !u.IsAlive || u.Combat == null) continue;
                                if (u.PlayerId != e.PlayerId) continue;
                                if (!d.Def(u.DefId).IsPersonnel) continue;
                                if (FixVec2.DistanceSquared(u.Pos, e.Pos) > radiusSq) continue;
                                u.Combat.ChargeTicksLeft = SimConstants.WHISTLE_CHARGE_TICKS;
                                u.Combat.Suppression = 0;
                                Suppression.UpdateState(s, u, u.Combat);
                            }
                        }
                    }
                    s.Events.Emit(SimEventKind.WhistleCharge, e.Pos, e.Id.Slot, e.PlayerId, 0);
                    break;
                }

                case AbilityId.Deploy:
                    if (c != null) DecisionSystem.BeginDeploy(s, d, e, c, cmd.Point);
                    break;

                case AbilityId.Pack:
                    if (c != null) DecisionSystem.BeginPack(s, e, c);
                    break;

                case AbilityId.SetAmmoStandard: if (c != null) c.AmmoMode = AmmoMode.Standard; break;
                case AbilityId.SetAmmoGas:
                    if (c != null && s.Players[e.PlayerId].Mods.HasFlag(PlayerFlag.GasShells)) c.AmmoMode = AmmoMode.Gas;
                    break;
                case AbilityId.SetAmmoSmoke:
                    if (c != null && s.Players[e.PlayerId].Mods.HasFlag(PlayerFlag.SmokeShells)) c.AmmoMode = AmmoMode.Smoke;
                    break;

                case AbilityId.CutWire:
                {
                    if ((def.Flags & DefFlag.CanCutWire) == 0) continue;
                    int tx = cmd.Point.TileX, ty = cmd.Point.TileY;
                    if (!s.Map.HasFlag(tx, ty, TileFlag.Wire)) continue;
                    if (e.Econ == null) e.Econ = new EconState { CarryCap = def.CarryCap };
                    e.Econ.WireCutTile = ty * s.Map.W + tx;
                    e.Econ.WireCutProgress = 0;
                    e.Econ.Repairing = false;
                    e.Econ.WorkTarget = EntityId.None;
                    MoveOrders.OrderSingleMove(s, d, e, FixVec2.TileCenter(tx, ty), MoveKind.Move);
                    break;
                }

                case AbilityId.Repair:
                {
                    if ((def.Flags & DefFlag.CanRepair) == 0) continue;
                    Entity target;
                    if (!s.TryGetAlive(cmd.Target, out target)) continue;
                    if (!s.IsAllyOrSelf(e.PlayerId, target.PlayerId)) continue;
                    if (e.Econ == null) e.Econ = new EconState { CarryCap = def.CarryCap };
                    e.Econ.Repairing = true;
                    e.Econ.WorkTarget = target.Id;
                    e.Econ.Carried = Fix64.Zero;
                    break;
                }
            }
        }
    }

    // ================================================================ M5 ===

    private static void DoTrain(SimState s, GameData d, TrainCommand cmd)
    {
        Entity b;
        if (!s.TryGetAlive(cmd.Building, out b)) { Drop("train: building gone"); return; }
        if (b.PlayerId != cmd.PlayerId) { Drop("train: not your building"); return; }

        int count = SimMath.Clamp(cmd.Count, 1, SimConstants.PRODUCTION_QUEUE_CAP);
        for (int i = 0; i < count; i++)
            if (!ProductionSystem.TryEnqueueUnit(s, d, b, cmd.DefId)) break;
    }

    private static void DoCancelQueue(SimState s, GameData d, CancelQueueCommand cmd)
    {
        Entity b;
        if (!s.TryGetAlive(cmd.Building, out b)) return;
        if (b.PlayerId != cmd.PlayerId) return;
        ProductionSystem.CancelQueueEntry(s, d, b, cmd.Index);
    }

    private static void DoResearch(SimState s, GameData d, ResearchCommand cmd)
    {
        Entity b;
        if (!s.TryGetAlive(cmd.Building, out b)) { Drop("research: building gone"); return; }
        if (b.PlayerId != cmd.PlayerId) { Drop("research: not your building"); return; }
        ProductionSystem.TryEnqueueTech(s, d, b, cmd.TechId);
    }

    private static void DoSetRally(SimState s, GameData d, SetRallyCommand cmd)
    {
        List<int> slots = Own(s, cmd);
        for (int i = 0; i < slots.Count; i++)
        {
            Entity b = s.Entities[slots[i]]!;
            if (b.Production == null) continue;
            b.Production.Rally = cmd.Point;
            b.Production.HasRally = true;
            b.Production.RallyTarget = cmd.Target;
        }
    }

    private static void DoGather(SimState s, GameData d, GatherCommand cmd)
    {
        Entity node;
        if (!s.TryGetAlive(cmd.Node, out node) || node.Node == null) { Drop("gather: node gone"); return; }

        List<int> slots = Own(s, cmd);
        for (int i = 0; i < slots.Count; i++)
        {
            Entity w = s.Entities[slots[i]]!;
            EntityDef def = d.Def(w.DefId);
            if ((def.Flags & DefFlag.CanGather) == 0) continue;
            if (w.Econ == null) w.Econ = new EconState { CarryCap = def.CarryCap };

            w.Econ.GatherKind = EconomySystem.ResourceToGatherKind(node.Node.Resource);
            w.Econ.TargetNode = node.Id;
            w.Econ.WorkTarget = EntityId.None;
            w.Econ.Repairing = false;
            MoveOrders.OrderSingleMove(s, d, w, node.Pos, MoveKind.GatherAt);
        }
    }

    private static void DoBuild(SimState s, GameData d, BuildCommand cmd)
    {
        if (!d.IsValidDef(cmd.DefId)) { Drop("build: unknown def"); return; }
        EntityDef def = d.Def(cmd.DefId);
        if (def.Build == null) { Drop("build: def is not a building"); return; }
        if (!TechEffects.IsUnlocked(s, d, cmd.PlayerId, cmd.DefId)) { Drop("build: locked by phase or faction"); return; }

        MapGrid map = s.Map;
        int w = def.Build.FootprintW;
        int h = def.Build.FootprintH;
        int ox = cmd.TileX;
        int oy = cmd.TileY;

        if (!map.FootprintFree(ox, oy, w, h, MoveDomain.Foot, true)) { Drop("build: footprint blocked"); return; }

        // Trench drag-build sends one command per segment, so the server-side cap is expressed as
        // a limit on OUTSTANDING foundations rather than on the size of one command.
        if (def.Role == UnitRole.Trench || def.Role == UnitRole.Crossing)
        {
            int pending = 0;
            for (int slot = 0; slot < s.Entities.Count; slot++)
            {
                Entity? existing = s.Entities[slot];
                if (existing == null || !existing.IsAlive) continue;
                if (existing.PlayerId != cmd.PlayerId) continue;
                if (existing.Building == null || existing.Building.Complete) continue;
                UnitRole role = d.Def(existing.DefId).Role;
                if (role == UnitRole.Trench || role == UnitRole.Crossing) pending++;
            }
            if (pending >= SimConstants.TRENCH_DRAG_CAP) { Drop("build: too many trench foundations pending"); return; }
        }

        // AoE2 rule: you may only build where you have explored.
        Player p = s.Players[cmd.PlayerId];
        for (int y = oy; y < oy + h; y++)
        {
            for (int x = ox; x < ox + w; x++)
            {
                if (!p.IsExplored(y * map.W + x)) { Drop("build: tile unexplored"); return; }
            }
        }

        if (def.Build.RequiresTerrain >= 0)
        {
            for (int y = oy; y < oy + h; y++)
                for (int x = ox; x < ox + w; x++)
                    if (map.Terrain[y * map.W + x] != (byte)def.Build.RequiresTerrain)
                    { Drop("build: wrong terrain"); return; }
        }

        int[] cost = s.Scratch.CostScratch;
        EffStats.Cost(s, d, cmd.PlayerId, cmd.DefId, cost);
        if (!p.CanAfford(cost)) { Drop("build: cannot afford"); return; }
        p.Pay(cost);

        EntityId id = EntitySetup.SpawnBuilding(s, d, cmd.DefId, cmd.PlayerId, ox, oy, true, cmd.Facing4);
        if (id.IsNone) { p.Refund(cost, SimConstants.REFUND_BEFORE_START_PCT); return; }

        Entity site = s.Entities[id.Slot]!;
        for (int i = 0; i < SimConstants.RES_COUNT; i++) site.Building!.PaidCost[i] = cost[i];

        List<int> slots = Own(s, cmd);
        for (int i = 0; i < slots.Count; i++)
        {
            Entity worker = s.Entities[slots[i]]!;
            if ((d.Def(worker.DefId).Flags & DefFlag.CanBuild) == 0) continue;
            if (worker.Econ == null) worker.Econ = new EconState { CarryCap = d.Def(worker.DefId).CarryCap };
            worker.Econ.WorkTarget = id;
            worker.Econ.Repairing = false;
            worker.Econ.GatherKind = GatherKind.None;
            MoveOrders.OrderSingleMove(s, d, worker, site.Pos, MoveKind.BuildAt);
        }
    }

    private static void DoTribute(SimState s, GameData d, TributeCommand cmd)
    {
        if (cmd.ToPlayer < 0 || cmd.ToPlayer >= s.Config.PlayerCount) return;
        if (cmd.Resource < 0 || cmd.Resource >= SimConstants.RES_COUNT) return;
        if (cmd.Amount <= 0) return;

        Player from = s.Players[cmd.PlayerId];
        Player to = s.Players[cmd.ToPlayer];
        if (from.Stock[cmd.Resource] < cmd.Amount) return;

        // Tribute pays the market fee, exactly like AoE2's tribute tax.
        int fee = cmd.Amount * SimConstants.MARKET_FEE_PCT / 100;
        from.Stock[cmd.Resource] -= cmd.Amount;
        to.Stock[cmd.Resource] += cmd.Amount - fee;
    }

    private static void DoMarket(SimState s, GameData d, MarketCommand cmd)
    {
        Entity ex;
        if (!s.TryGetAlive(cmd.Exchange, out ex)) { Drop("market: no exchange"); return; }
        if (ex.PlayerId != cmd.PlayerId) return;
        if (d.Def(ex.DefId).Role != UnitRole.SupplyExchange) return;
        if (ex.Building != null && !ex.Building.Complete) return;

        int lots = SimMath.Clamp(cmd.Lots, 1, 100);
        for (int i = 0; i < lots; i++)
            if (!MarketMath.Trade(s, cmd.PlayerId, cmd.Resource, cmd.Buy)) break;
    }

    private static void DoResign(SimState s, GameData d, Command cmd)
    {
        Player p = s.Players[cmd.PlayerId];
        p.Resigned = true;
        p.Alive = false;
        s.Events.Emit(SimEventKind.Defeat, FixVec2.Zero, cmd.PlayerId, 0, 0);
    }
}
