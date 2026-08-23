using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// Path servicing and path following (M3-T4/T6/T7), then soft collision (M3-T5).
///
/// Everything here is budgeted by COUNTING, never by clock: the A* queue spends a fixed number
/// of node expansions per tick and the flow-field cache builds at most one field per tick. A
/// budget expressed in milliseconds would make paths frame-rate dependent, which is a desync.
/// </summary>
public static class MovementSystem
{
    public static void Run(SimState s, GameData d)
    {
        FlowFieldBuilder.ServiceQueue(s);
        ServicePathQueue(s, d);
        StepUnits(s, d);
        CollisionSystem.Resolve(s, d);
    }

    // ---------------------------------------------------------- path queue ---

    private static void ServicePathQueue(SimState s, GameData d)
    {
        int budget = SimConstants.PATH_TICK_BUDGET;

        while (s.PathQueue.Count > 0 && budget > 0)
        {
            PathRequest req = s.PathQueue[0];

            Entity e;
            if (!s.TryGetAlive(req.Requester, out e) || e.Move == null)
            {
                s.PathQueue.RemoveAt(0);
                continue;
            }

            int cap = SimMath.Min(SimConstants.PATH_MAX_EXPANSIONS, budget);
            PathOutcome outcome;
            MoveState m = e.Move;

            int used = Pathfinder.Search(s.Map, s.PathScratch, req.StartX, req.StartY, req.GoalX, req.GoalY,
                                         req.Domain, cap, m.Waypoints, out outcome);
            budget -= SimMath.Max(used, 1);
            s.PathQueue.RemoveAt(0);

            m.WaypointIdx = 0;
            m.WaitingForPath = false;
            m.PathMapVersion = s.Map.MapVersion;
            m.StuckTicks = 0;
            m.StuckReferenceDist = Fix64.MaxValue;

            if (outcome == PathOutcome.Failed && m.Waypoints.Count == 0)
            {
                // Nowhere to go at all: stand rather than jitter (never oscillate forever).
                m.Clear();
            }
        }
    }

    // ------------------------------------------------------------ following ---

    private static void StepUnits(SimState s, GameData d)
    {
        MapGrid map = s.Map;

        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity e = maybe;
            if (!e.IsAlive) continue;
            if (e.Move == null) continue;
            if (!e.GarrisonedIn.IsNone) continue;
            if (e.Projectile != null || e.Gas != null) continue;

            MoveState m = e.Move;
            m.MovedThisTick = false;

            if (m.Kind == MoveKind.None) continue;
            if (m.WaitingForPath) continue;

            EntityDef def = d.Def(e.DefId);

            // Follow orders re-target as the followed entity moves.
            if (m.Kind == MoveKind.Follow)
            {
                Entity target;
                if (s.TryGetAlive(m.FollowTarget, out target)) m.FinalGoal = target.Pos;
                else { m.Clear(); continue; }
            }

            FixVec2 goal = m.FinalGoal + m.FormationOffset;

            // Arrival.
            Fix64 arriveSq = SimConstants.ARRIVE_RADIUS * SimConstants.ARRIVE_RADIUS;
            if (FixVec2.DistanceSquared(e.Pos, goal) <= arriveSq)
            {
                if (m.Kind == MoveKind.Patrol)
                {
                    // Swap the two ends of the beat and walk back. Patrol never "arrives".
                    FixVec2 newGoal = m.PatrolAnchor;
                    m.PatrolAnchor = m.FinalGoal;
                    m.FinalGoal = newGoal;
                    m.FormationOffset = FixVec2.Zero;
                    m.PatrolReturning = !m.PatrolReturning;
                    MoveOrders.RequestPath(s, d, e, m.FinalGoal, MoveKind.Patrol);
                    continue;
                }
                m.Clear();
                continue;
            }

            // Attack-move HALTS to fight and resumes when the fight is over (the AoE2 contract).
            // No extra state is needed: the order and its waypoints stay intact while the unit
            // stands, so it walks on by itself once the target is gone. Without this, an
            // attack-moving wave strolls straight through an MG arc while trading shots, and the
            // whole "position beats mass" pillar quietly stops working.
            if (m.Kind == MoveKind.AttackMove && HasTargetInRange(s, d, e)) continue;

            Fix64 step = EffStats.SpeedPerTick(s, d, e);
            if (m.GroupSpeedCap.Raw > 0 && m.GroupSpeedCap < step) step = m.GroupSpeedCap;
            if (step.Raw <= 0) continue;

            // Terrain modifiers at the tile the unit currently stands on.
            int tx = e.Pos.TileX, ty = e.Pos.TileY;
            int tnum, tden;
            map.TerrainSpeedRatio(tx, ty, def.Domain, out tnum, out tden);
            if (tnum != tden) step = Fix64.MulDiv(step, tnum, tden);
            if (step.Raw <= 0) continue;

            FixVec2 desired = ComputeDesiredPoint(s, d, e, m, def, goal);
            FixVec2 delta = desired - e.Pos;
            Fix64 distSq = delta.LengthSquared;
            if (distSq.Raw == 0) continue;

            FixVec2 dir = delta.NormalizedOrZero();
            if (dir == FixVec2.Zero) continue;

            // Pinned units may only crawl AWAY from the last thing that suppressed them.
            CombatState? cs = e.Combat;
            if (cs != null && cs.SuppState == SuppressionState.Pinned && cs.ChargeTicksLeft <= 0)
            {
                FixVec2 away = e.Pos - cs.LastSuppressorPos;
                if (dir.Dot(away) <= Fix64.Zero) continue;
            }

            Fix64 dist = Fix64.Sqrt(distSq);
            Fix64 travel = step < dist ? step : dist;
            FixVec2 next = e.Pos + dir * travel;

            // Blocked-step guard: only pay for it when the map changed under us.
            if (m.PathMapVersion != map.MapVersion)
            {
                if (!map.IsPassable(next.TileX, next.TileY, def.Domain))
                {
                    RequestRepath(s, d, e, m);
                    continue;
                }
                m.PathMapVersion = map.MapVersion;
            }
            else if (!map.IsPassable(next.TileX, next.TileY, def.Domain))
            {
                RequestRepath(s, d, e, m);
                continue;
            }

            // Tracked vehicles crush what they drive over (M4-T5/T6 interplay).
            if ((def.Flags & DefFlag.CrushesWire) != 0)
            {
                int ntx = next.TileX, nty = next.TileY;
                bool enteredNewTile = ntx != tx || nty != ty;

                if (map.HasFlag(ntx, nty, TileFlag.Wire) && enteredNewTile)
                {
                    map.SetFlags(ntx, nty, TileFlag.None, TileFlag.Wire);
                    s.Events.Emit(SimEventKind.Impact, next, 0, 0, 1);
                }

                // Crossing a trench costs the SEGMENT, once per tile entered — that is a tank's
                // job (DESIGN 8.4), and it is why an unsupported trench line loses to armour.
                if (enteredNewTile && map.HasFlag(ntx, nty, TileFlag.TrenchLine)
                    && !map.HasFlag(ntx, nty, TileFlag.Crossing))
                {
                    int occupant = map.OccupantSlot[nty * map.W + ntx];
                    if (occupant >= 0 && occupant < s.Entities.Count)
                    {
                        Entity? segment = s.Entities[occupant];
                        if (segment != null && segment.IsAlive && s.IsEnemy(e.PlayerId, segment.PlayerId))
                            DamageCalc.ApplyDamage(s, d, segment, SimConstants.TANK_TRENCH_CRUSH_DAMAGE, e.PlayerId);
                    }
                }
            }

            e.Pos = next;
            e.Facing = dir;
            m.MovedThisTick = true;

            // Waypoint advance.
            if (!m.UseFlow && m.WaypointIdx < m.Waypoints.Count)
            {
                Fix64 stepSq = step * step;
                if (FixVec2.DistanceSquared(e.Pos, m.Waypoints[m.WaypointIdx]) < stepSq) m.WaypointIdx++;
            }

            UpdateStuckWatchdog(s, d, e, m, step);
        }
    }

    private static bool HasTargetInRange(SimState s, GameData d, Entity e)
    {
        CombatState? c = e.Combat;
        if (c == null) return false;
        if (e.Stance == Stance.NoAttack) return false;

        Entity target;
        if (!s.TryGetAlive(c.Target, out target)) return false;

        return Targeting.EdgeDistance(d, e, target) <= EffStats.Range(s, d, e);
    }

    private static FixVec2 ComputeDesiredPoint(SimState s, GameData d, Entity e, MoveState m,
                                               EntityDef def, FixVec2 goal)
    {
        if (m.UseFlow)
        {
            Fix64 directRange = SimConstants.FLOW_DIRECT_SEEK_RANGE;
            if (FixVec2.DistanceSquared(e.Pos, goal) <= directRange * directRange) return goal;

            MapGrid map = s.Map;
            int gx = SimMath.Clamp(m.FinalGoal.TileX, 0, map.W - 1);
            int gy = SimMath.Clamp(m.FinalGoal.TileY, 0, map.H - 1);
            long key = FlowField.MakeKey(gy * map.W + gx, map.W, def.Domain);
            FlowField? f = s.FlowCache.Find(key);
            if (f == null || !f.Built)
            {
                MoveOrders.RequestFlowField(s, m.FinalGoal, def.Domain);
                return e.Pos;   // stand this tick; brief and deterministic
            }
            f.LastUsedTick = s.Tick;
            m.FlowFieldId = f.Id;

            int tx = SimMath.Clamp(e.Pos.TileX, 0, map.W - 1);
            int ty = SimMath.Clamp(e.Pos.TileY, 0, map.H - 1);
            byte dir = f.Dir[ty * map.W + tx];
            if (dir == 255) return goal;
            return FixVec2.TileCenter(tx + MapGrid.NeighborDx[dir], ty + MapGrid.NeighborDy[dir]);
        }

        if (m.WaypointIdx < m.Waypoints.Count) return m.Waypoints[m.WaypointIdx];
        return goal;
    }

    private static void RequestRepath(SimState s, GameData d, Entity e, MoveState m)
    {
        if (m.RepathCooldown > 0) { m.RepathCooldown--; return; }
        if (m.RepathAttempts >= SimConstants.MAX_REPATH_ATTEMPTS)
        {
            // Give up rather than oscillate forever. The unit goes idle where it stands.
            m.Clear();
            return;
        }
        m.RepathAttempts++;
        m.RepathCooldown = SimConstants.REPATH_COOLDOWN_TICKS;
        MoveOrders.RequestPath(s, d, e, m.FinalGoal + m.FormationOffset, m.Kind);
    }

    /// <summary>
    /// Progress toward the current waypoint is sampled over a 40-tick window. Less than half the
    /// expected progress means something is in the way; repath, with a cooldown and an attempt cap.
    /// </summary>
    private static void UpdateStuckWatchdog(SimState s, GameData d, Entity e, MoveState m, Fix64 step)
    {
        if (m.RepathCooldown > 0) m.RepathCooldown--;

        FixVec2 target = (!m.UseFlow && m.WaypointIdx < m.Waypoints.Count)
                       ? m.Waypoints[m.WaypointIdx]
                       : m.FinalGoal + m.FormationOffset;

        Fix64 dist = FixVec2.Distance(e.Pos, target);

        if (m.StuckTicks == 0 || m.StuckReferenceDist == Fix64.MaxValue)
        {
            m.StuckReferenceDist = dist;
            m.StuckTicks = 1;
            return;
        }

        m.StuckTicks++;
        if (m.StuckTicks < SimConstants.STUCK_WINDOW_TICKS) return;

        Fix64 progressed = m.StuckReferenceDist - dist;
        Fix64 expected = Fix64.MulDiv(step * SimConstants.STUCK_WINDOW_TICKS, 1, 2);

        m.StuckTicks = 0;
        m.StuckReferenceDist = Fix64.MaxValue;

        if (progressed < expected) RequestRepath(s, d, e, m);
    }
}
