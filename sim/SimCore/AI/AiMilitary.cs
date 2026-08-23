using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// Squads and tactical micro (M7-T4).
///
/// One primary squad and at most one raid squad at a time (v1 simplicity). Movement uses
/// ordinary Move/AttackMove commands, so flow fields come free from M3. Orders are issued only
/// when the objective actually CHANGES — re-sending an identical Move every think would flood
/// the command list and bloat every replay (M7 pitfall 4).
/// </summary>
public static class AiMilitary
{
    public static void Think(SimState s, GameData d, AiPlayerState ai, Player p)
    {
        MaintainSquads(s, d, ai, p);
        ChooseObjective(s, d, ai, p);
    }

    /// <summary>Cheap reactive pass, budgeted so the AI never out-clicks a human.</summary>
    public static void React(SimState s, GameData d, AiPlayerState ai, Player p)
    {
        for (int i = 0; i < ai.Squads.Count && i < 2; i++)
        {
            AiSquad squad = ai.Squads[i];
            if (squad.Members.Count == 0) continue;
            MicroSquad(s, d, ai, p, squad);
        }
    }

    // ---------------------------------------------------------------- squads ---

    private static void MaintainSquads(SimState s, GameData d, AiPlayerState ai, Player p)
    {
        // Drop dead members (DeathSystem already removes ids, this catches ownership changes).
        for (int i = ai.Squads.Count - 1; i >= 0; i--)
        {
            AiSquad squad = ai.Squads[i];
            for (int m = squad.Members.Count - 1; m >= 0; m--)
            {
                Entity e;
                if (!s.TryGetAlive(squad.Members[m], out e) || e.PlayerId != p.Index) squad.Members.RemoveAt(m);
            }
            if (squad.Members.Count == 0 && ai.Squads.Count > 1) ai.Squads.RemoveAt(i);
        }

        if (ai.Squads.Count == 0)
        {
            AiSquad main = new AiSquad { Id = ai.NextSquadId++, State = SquadState.Forming };
            ai.Squads.Add(main);
        }

        // Assign every unsquadded military unit to the primary squad, in slot order.
        AiSquad primary = ai.Squads[0];
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.PlayerId != p.Index) continue;
            EntityDef def = d.Def(e.DefId);
            if (def.Kind != EntityKind.Unit || !def.IsMilitary) continue;
            if (e.Id == ai.Scout) continue;
            if (InAnySquad(ai, e.Id)) continue;
            primary.Members.Add(e.Id);
        }
    }

    private static bool InAnySquad(AiPlayerState ai, EntityId id)
    {
        for (int i = 0; i < ai.Squads.Count; i++)
        {
            List<EntityId> members = ai.Squads[i].Members;
            for (int m = 0; m < members.Count; m++) if (members[m] == id) return true;
        }
        return false;
    }

    // ------------------------------------------------------------- objective ---

    private static void ChooseObjective(SimState s, GameData d, AiPlayerState ai, Player p)
    {
        if (ai.Squads.Count == 0) return;
        AiSquad squad = ai.Squads[0];
        if (squad.Members.Count == 0) return;

        FixVec2 home = AiSystem.HomePosition(s, d, p.Index);
        int ownValue = AiStrategy.OwnArmyValue(s, d, p.Index);
        int enemyValue = Perception.RememberedEnemyValue(s, d, ai);

        // Priority 1: defend the economy when there is a live threat at home.
        if (Perception.ThreatAt(ai, home) > 0 || ai.Strategy == AiPosture.Defend)
        {
            SetObjective(s, d, ai, p, squad, home, SquadState.Staging, false);
            return;
        }

        // Priority 2: contest Rail Junctions from Phase II onward — the relic fight of this game.
        if (p.Phase >= 2)
        {
            int junction = FindContestableJunction(s, d, p.Index, home);
            if (junction >= 0)
            {
                SetObjective(s, d, ai, p, squad, s.Entities[junction]!.Pos, SquadState.Advancing, true);
                return;
            }
        }

        // Priority 3: assault, once the power ratio clears the difficulty-scaled threshold.
        // The defender bonus (x1.2) is the reason a fair AI does not suicide into a prepared line.
        int threshold = AiSystem.AttackThresholdPermille(p.AiDifficulty);
        int defended = enemyValue * 12 / 10;
        int ratio = defended <= 0 ? 9999 : ownValue * 1000 / defended;

        if (ratio >= threshold && squad.Members.Count >= 4)
        {
            ai.LastAttackTick = s.Tick;
            SetObjective(s, d, ai, p, squad, AiSystem.EnemyDirection(s, d, ai), SquadState.Advancing, true);
            return;
        }

        // Otherwise gather at the staging point between home and the enemy.
        FixVec2 staging = FixVec2.Lerp(home, AiSystem.EnemyDirection(s, d, ai), Fix64.FromMilli(300));
        SetObjective(s, d, ai, p, squad, staging, SquadState.Staging, false);
    }

    private static void SetObjective(SimState s, GameData d, AiPlayerState ai, Player p, AiSquad squad,
                                     FixVec2 objective, SquadState state, bool attackMove)
    {
        squad.State = state;
        squad.Objective = objective;

        // Idempotence guard: only re-issue when the objective actually moved (M7 pitfall 4).
        if (squad.HasIssuedOrder && FixVec2.DistanceSquared(squad.LastIssuedObjective, objective) < Fix64.FromInt(9))
            return;
        if (s.Tick - squad.LastOrderTick < SimConstants.AI_THINK_PERIOD * 2 && squad.HasIssuedOrder) return;

        squad.LastIssuedObjective = objective;
        squad.HasIssuedOrder = true;
        squad.LastOrderTick = s.Tick;

        MoveCommand cmd = new MoveCommand();
        cmd.Units = ToArray(squad.Members);
        cmd.Target = objective;
        cmd.Kind = attackMove ? MoveOrderKind.AttackMove : MoveOrderKind.Move;
        cmd.Formation = Formation.Line;
        AiSystem.Submit(s, cmd, p.Index);
    }

    private static EntityId[] ToArray(List<EntityId> members)
    {
        int n = SimMath.Min(members.Count, SimConstants.MAX_SELECTION);
        EntityId[] array = new EntityId[n];
        for (int i = 0; i < n; i++) array[i] = members[i];
        return array;
    }

    private static int FindContestableJunction(SimState s, GameData d, int playerIndex, FixVec2 home)
    {
        int best = -1;
        Fix64 bestDistSq = Fix64.MaxValue;
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.Capture == null) continue;
            if (e.PlayerId == playerIndex) continue;
            Fix64 dsq = FixVec2.DistanceSquared(e.Pos, home);
            bool better = best < 0 || dsq < bestDistSq || (dsq == bestDistSq && slot < best);
            if (better) { best = slot; bestDistSq = dsq; }
        }
        return best;
    }

    // ----------------------------------------------------------------- micro ---

    /// <summary>
    /// Per-role micro, capped by the difficulty budget. Deliberately coarse: difficulty is
    /// better DECISIONS, never faster hands (DESIGN 11). No per-projectile dodging, ever.
    /// </summary>
    private static void MicroSquad(SimState s, GameData d, AiPlayerState ai, Player p, AiSquad squad)
    {
        for (int i = 0; i < squad.Members.Count; i++)
        {
            Entity e;
            if (!s.TryGetAlive(squad.Members[i], out e)) continue;
            EntityDef def = d.Def(e.DefId);

            switch (def.Role)
            {
                case UnitRole.MachineGun:
                    MicroMachineGun(s, d, ai, p, e, squad);
                    break;
                case UnitRole.Artillery:
                case UnitRole.Mortar:
                    MicroArtillery(s, d, ai, p, e);
                    break;
                case UnitRole.Officer:
                    MicroOfficer(s, d, ai, p, e);
                    break;
            }
        }
    }

    /// <summary>An MG only matters if it is set up facing the threat: deploy toward the objective.</summary>
    private static void MicroMachineGun(SimState s, GameData d, AiPlayerState ai, Player p, Entity mg, AiSquad squad)
    {
        CombatState? c = mg.Combat;
        if (c == null || c.DeployState != DeployState.Packed) return;
        if (mg.Move != null && mg.Move.Kind != MoveKind.None) return;
        if (!AiSystem.SpendMicro(ai, p)) return;

        AbilityCommand cmd = new AbilityCommand();
        cmd.Units = new EntityId[] { mg.Id };
        cmd.Ability = AbilityId.Deploy;
        cmd.Point = squad.Objective;
        AiSystem.Submit(s, cmd, p.Index);
    }

    /// <summary>
    /// Artillery targets the largest static cluster — but NEVER one containing friendly troops.
    /// A fair AI respects friendly fire; that restraint is a big part of why it feels human.
    /// </summary>
    private static void MicroArtillery(SimState s, GameData d, AiPlayerState ai, Player p, Entity gun)
    {
        CombatState? c = gun.Combat;
        if (c == null) return;
        if (c.HasGroundTarget || !c.Target.IsNone) return;

        List<int> enemies = s.Scratch.Slots;
        Perception.VisibleEnemies(s, d, p.Index, enemies);
        if (enemies.Count == 0) return;

        Fix64 range = EffStats.Range(s, d, gun);
        Fix64 blast = Fix64.FromInt(2);

        int bestSlot = -1;
        int bestScore = 0;
        for (int i = 0; i < enemies.Count; i++)
        {
            Entity t = s.Entities[enemies[i]]!;
            if (FixVec2.DistanceSquared(t.Pos, gun.Pos) > range * range) continue;
            if (FriendlyCountNear(s, p.Index, t.Pos, blast) > 0) continue;

            int score = EnemyCountNear(s, p.Index, t.Pos, blast);
            bool better = bestSlot < 0 || score > bestScore || (score == bestScore && enemies[i] < bestSlot);
            if (better) { bestSlot = enemies[i]; bestScore = score; }
        }
        if (bestSlot < 0) return;
        if (!AiSystem.SpendMicro(ai, p)) return;

        AttackGroundCommand cmd = new AttackGroundCommand();
        cmd.Units = new EntityId[] { gun.Id };
        cmd.Target = s.Entities[bestSlot]!.Pos;
        AiSystem.Submit(s, cmd, p.Index);
    }

    /// <summary>Whistle Charge when six or more friendly personnel nearby are pinned.</summary>
    private static void MicroOfficer(SimState s, GameData d, AiPlayerState ai, Player p, Entity officer)
    {
        CombatState? c = officer.Combat;
        if (c == null || c.ChargeCooldown > 0) return;

        Fix64 radius = SimConstants.OFFICER_AURA_RADIUS;
        Fix64 radiusSq = radius * radius;
        int r = radius.CeilToInt();
        int pinned = 0;

        for (int y = officer.Pos.TileY - r; y <= officer.Pos.TileY + r; y++)
        {
            for (int x = officer.Pos.TileX - r; x <= officer.Pos.TileX + r; x++)
            {
                for (int slot = s.Spatial.Head(x, y); slot >= 0; slot = s.Spatial.NextInBucket[slot])
                {
                    Entity? u = s.Entities[slot];
                    if (u == null || !u.IsAlive || u.PlayerId != p.Index || u.Combat == null) continue;
                    if (u.Combat.SuppState == SuppressionState.Calm) continue;
                    if (FixVec2.DistanceSquared(u.Pos, officer.Pos) > radiusSq) continue;
                    pinned++;
                }
            }
        }

        if (pinned < 6) return;
        if (!AiSystem.SpendMicro(ai, p)) return;

        AbilityCommand cmd = new AbilityCommand();
        cmd.Units = new EntityId[] { officer.Id };
        cmd.Ability = AbilityId.WhistleCharge;
        AiSystem.Submit(s, cmd, p.Index);
    }

    private static int FriendlyCountNear(SimState s, int playerIndex, FixVec2 pos, Fix64 radius)
    {
        int n = 0;
        Fix64 radiusSq = radius * radius;
        int r = radius.CeilToInt();
        for (int y = pos.TileY - r; y <= pos.TileY + r; y++)
            for (int x = pos.TileX - r; x <= pos.TileX + r; x++)
                for (int slot = s.Spatial.Head(x, y); slot >= 0; slot = s.Spatial.NextInBucket[slot])
                {
                    Entity? e = s.Entities[slot];
                    if (e == null || !e.IsAlive) continue;
                    if (!s.IsAllyOrSelf(playerIndex, e.PlayerId)) continue;
                    if (FixVec2.DistanceSquared(e.Pos, pos) <= radiusSq) n++;
                }
        return n;
    }

    private static int EnemyCountNear(SimState s, int playerIndex, FixVec2 pos, Fix64 radius)
    {
        int n = 0;
        Fix64 radiusSq = radius * radius;
        int r = radius.CeilToInt();
        for (int y = pos.TileY - r; y <= pos.TileY + r; y++)
            for (int x = pos.TileX - r; x <= pos.TileX + r; x++)
                for (int slot = s.Spatial.Head(x, y); slot >= 0; slot = s.Spatial.NextInBucket[slot])
                {
                    Entity? e = s.Entities[slot];
                    if (e == null || !e.IsAlive) continue;
                    if (!s.IsEnemy(playerIndex, e.PlayerId)) continue;
                    if (FixVec2.DistanceSquared(e.Pos, pos) <= radiusSq) n++;
                }
        return n;
    }
}
