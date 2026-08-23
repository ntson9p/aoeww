using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// Issues movement orders. Called by <see cref="CommandExecutor"/> and by the AI — both go
/// through exactly this code, so an AI move and a player move behave identically.
///
/// Group handling (M3-T6): a selection is split by movement domain into at most three
/// subgroups. A subgroup smaller than <see cref="SimConstants.FLOW_THRESHOLD"/> paths per unit
/// to its own formation slot; anything larger, and every attack-move, follows a flow field.
/// </summary>
public static class MoveOrders
{
    /// <summary>Ensures the entity has a MoveState and returns it.</summary>
    public static MoveState EnsureMove(Entity e)
    {
        if (e.Move == null) e.Move = new MoveState();
        return e.Move;
    }

    /// <summary>
    /// Group move. <paramref name="unitSlots"/> must be in ascending slot order (the caller
    /// builds it that way; ordering is part of the spec, not an optimization).
    /// </summary>
    public static void OrderGroupMove(SimState s, GameData d, List<int> unitSlots, FixVec2 target,
                                      MoveOrderKind kind, Formation formation)
    {
        for (int domainIdx = 0; domainIdx < 3; domainIdx++)
        {
            MoveDomain domain = (MoveDomain)domainIdx;
            List<int> subgroup = s.Scratch.MoveSubgroup;
            subgroup.Clear();
            for (int i = 0; i < unitSlots.Count; i++)
            {
                Entity? e = s.EntityAt(unitSlots[i]);
                if (e == null || !e.IsAlive) continue;
                EntityDef def = d.Def(e.DefId);
                if (def.Kind != EntityKind.Unit) continue;
                if (def.Domain != domain) continue;
                if (def.SpeedPerTick.Raw <= 0) continue;
                subgroup.Add(unitSlots[i]);
            }
            if (subgroup.Count == 0) continue;

            OrderSubgroup(s, d, subgroup, target, kind, formation, domain);
        }
    }

    private static void OrderSubgroup(SimState s, GameData d, List<int> slots, FixVec2 target,
                                      MoveOrderKind kind, Formation formation, MoveDomain domain)
    {
        // Centroid, computed as an exact mean of the members' positions.
        Fix64 sx = Fix64.Zero, sy = Fix64.Zero;
        Fix64 slowest = Fix64.MaxValue;
        for (int i = 0; i < slots.Count; i++)
        {
            Entity e = s.Entities[slots[i]]!;
            sx += e.Pos.X;
            sy += e.Pos.Y;
            Fix64 sp = d.Def(e.DefId).SpeedPerTick;
            if (sp < slowest) slowest = sp;
        }
        FixVec2 centroid = new FixVec2(sx / slots.Count, sy / slots.Count);

        FixVec2 forward = (target - centroid).NormalizedOr(FixVec2.UnitX);
        List<FixVec2> offsets = s.Scratch.MoveOffsets;
        List<int> assign = s.Scratch.MoveAssign;
        Formations.ComputeOffsets(formation, slots.Count, forward, offsets);
        Formations.AssignSlots(s, slots, target, offsets, assign);

        bool useFlow = slots.Count >= SimConstants.FLOW_THRESHOLD || kind == MoveOrderKind.AttackMove;

        MoveKind mk = kind == MoveOrderKind.AttackMove ? MoveKind.AttackMove
                    : (kind == MoveOrderKind.Patrol ? MoveKind.Patrol : MoveKind.Move);

        for (int i = 0; i < slots.Count; i++)
        {
            Entity e = s.Entities[slots[i]]!;
            MoveState m = EnsureMove(e);
            m.Clear();
            m.Kind = mk;
            m.FinalGoal = target;
            m.FormationOffset = assign[i] >= 0 ? offsets[assign[i]] : FixVec2.Zero;
            m.LeashAnchor = target;
            m.GroupSpeedCap = slots.Count > 1 ? slowest : Fix64.Zero;

            if (kind == MoveOrderKind.Patrol)
            {
                m.PatrolAnchor = e.Pos;
                m.PatrolReturning = false;
            }

            if (useFlow)
            {
                m.UseFlow = true;
                m.FlowFieldId = -1;
                RequestFlowField(s, target, domain);
            }
            else
            {
                m.UseFlow = false;
                RequestPath(s, d, e, target + m.FormationOffset, mk);
            }

            // A new move order cancels a windup but never a cooldown (AoE2 rule).
            if (e.Combat != null)
            {
                e.Combat.WindupLeft = 0;
                if (kind != MoveOrderKind.AttackMove)
                {
                    e.Combat.Target = EntityId.None;
                    e.Combat.HasGroundTarget = false;
                    e.Combat.TargetIsManual = false;
                }
            }
        }
    }

    /// <summary>Single-unit move (rally points, AI micro, gather approach, build approach).</summary>
    public static void OrderSingleMove(SimState s, GameData d, Entity e, FixVec2 target, MoveKind kind)
    {
        EntityDef def = d.Def(e.DefId);
        if (def.Kind != EntityKind.Unit || def.SpeedPerTick.Raw <= 0) return;

        MoveState m = EnsureMove(e);
        m.Clear();
        m.Kind = kind;
        m.FinalGoal = target;
        m.LeashAnchor = target;
        RequestPath(s, d, e, target, kind);
    }

    /// <summary>Queues an A* request. FIFO order plus an integer budget is what makes this deterministic.</summary>
    public static void RequestPath(SimState s, GameData d, Entity e, FixVec2 goal, MoveKind kind)
    {
        MapGrid map = s.Map;
        MoveDomain domain = d.Def(e.DefId).Domain;

        int gx = SimMath.Clamp(goal.TileX, 0, map.W - 1);
        int gy = SimMath.Clamp(goal.TileY, 0, map.H - 1);
        if (!map.IsPassable(gx, gy, domain))
        {
            int nx, ny;
            if (Pathfinder.NearestPassable(map, gx, gy, domain, 12, out nx, out ny)) { gx = nx; gy = ny; }
        }

        PathRequest req;
        req.Requester = e.Id;
        req.StartX = SimMath.Clamp(e.Pos.TileX, 0, map.W - 1);
        req.StartY = SimMath.Clamp(e.Pos.TileY, 0, map.H - 1);
        req.GoalX = gx;
        req.GoalY = gy;
        req.Domain = domain;
        req.Kind = kind;
        req.FinalGoal = goal;
        req.IssuedTick = s.Tick;

        MoveState m = EnsureMove(e);
        m.WaitingForPath = true;
        m.Waypoints.Clear();
        m.WaypointIdx = 0;

        // One outstanding request per unit: replace any older one rather than stacking them.
        for (int i = 0; i < s.PathQueue.Count; i++)
        {
            if (s.PathQueue[i].Requester == e.Id) { s.PathQueue.RemoveAt(i); break; }
        }
        s.PathQueue.Add(req);
    }

    public static void RequestFlowField(SimState s, FixVec2 goal, MoveDomain domain)
    {
        MapGrid map = s.Map;
        int gx = SimMath.Clamp(goal.TileX, 0, map.W - 1);
        int gy = SimMath.Clamp(goal.TileY, 0, map.H - 1);
        int goalTile = gy * map.W + gx;
        long key = FlowField.MakeKey(goalTile, map.W, domain);

        FlowField? f = s.FlowCache.Find(key);
        if (f != null && f.Built) { f.LastUsedTick = s.Tick; return; }
        s.FlowCache.Enqueue(key, goalTile, domain);
    }

    public static void Stop(SimState s, Entity e)
    {
        if (e.Move != null) e.Move.Clear();
        for (int i = 0; i < s.PathQueue.Count; i++)
        {
            if (s.PathQueue[i].Requester == e.Id) { s.PathQueue.RemoveAt(i); break; }
        }
        if (e.Combat != null)
        {
            e.Combat.Target = EntityId.None;
            e.Combat.HasGroundTarget = false;
            e.Combat.TargetIsManual = false;
            e.Combat.WindupLeft = 0;
        }
        if (e.Econ != null)
        {
            e.Econ.TargetNode = EntityId.None;
            e.Econ.WorkTarget = EntityId.None;
            e.Econ.GatherKind = GatherKind.None;
        }
    }
}
