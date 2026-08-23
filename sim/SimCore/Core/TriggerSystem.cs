using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// The trigger runtime (M9-T3), which is also the campaign engine (M10).
///
/// Runs in the reserved pipeline slot immediately before VictorySystem, evaluates triggers in
/// FILE ORDER (deterministic), and makes at most one pass per tick. Conditions read live state
/// only — no latching — except the explicitly edge-triggered ones, whose armed flag lives in the
/// serialized <see cref="TriggerRuntime"/> so a mid-mission save resumes exactly.
///
/// Presentation-affecting effects (text, camera, sound) emit SimEvents and touch no sim state.
/// </summary>
public static class TriggerSystem
{
    public static void Run(SimState s, GameData d)
    {
        TickCountdowns(s);

        Scenario? scenario = s.Scenario;
        if (scenario == null || scenario.Triggers.Count == 0) return;

        EnsureRuntime(s, scenario);

        for (int i = 0; i < scenario.Triggers.Count && i < s.Triggers.Count; i++)
        {
            TriggerDef def = scenario.Triggers[i];
            TriggerRuntime rt = s.Triggers[i];
            if (!rt.Enabled) continue;
            if (rt.Fired && !def.Loop) continue;

            bool all = true;
            for (int c = 0; c < def.Conditions.Count; c++)
            {
                if (!Evaluate(s, d, scenario, def.Conditions[c], ref rt)) { all = false; break; }
            }

            if (all)
            {
                for (int e = 0; e < def.Effects.Count; e++) Apply(s, d, scenario, def.Effects[e]);
                rt.Fired = true;
                rt.LastFiredTick = s.Tick;
                if (!def.Loop) rt.Enabled = false;
            }

            s.Triggers[i] = rt;
        }
    }

    private static void TickCountdowns(SimState s)
    {
        for (int i = 0; i < s.Countdowns.Count; i++)
        {
            ScenarioCountdown c = s.Countdowns[i];
            if (c.Expired) continue;
            if (c.TicksLeft > 0)
            {
                c.TicksLeft--;
                if (c.TicksLeft == 0) c.Expired = true;
                s.Countdowns[i] = c;
            }
        }
    }

    private static void EnsureRuntime(SimState s, Scenario scenario)
    {
        if (s.Triggers.Count == scenario.Triggers.Count) return;
        s.Triggers.Clear();
        for (int i = 0; i < scenario.Triggers.Count; i++)
        {
            TriggerRuntime rt = default;
            rt.TriggerId = scenario.Triggers[i].Id;
            rt.Enabled = scenario.Triggers[i].StartEnabled;
            rt.Armed = true;
            s.Triggers.Add(rt);
        }
    }

    // ------------------------------------------------------------ conditions ---

    private static bool Evaluate(SimState s, GameData d, Scenario sc, ConditionDef cond, ref TriggerRuntime rt)
    {
        TriggerParam p = cond.P;

        switch (cond.Kind)
        {
            case ConditionKind.Always:
                return true;

            case ConditionKind.Timer:
                return s.Tick >= p.A;

            case ConditionKind.TickInterval:
                return p.A > 0 && s.Tick % p.A == 0;

            case ConditionKind.AreaContainsUnits:
                return CountInArea(s, d, sc, p.A, p.B, p.C) >= SimMath.Max(1, p.D);

            case ConditionKind.UnitAlive:
                return TagAliveCount(s, p.A) > 0;

            case ConditionKind.UnitsDead:
                return TagAliveCount(s, p.A) == 0;

            case ConditionKind.EntityHpBelow:
            {
                List<EntityId>? tagged = s.Tags.Get(p.A);
                if (tagged == null) return false;
                for (int i = 0; i < tagged.Count; i++)
                {
                    Entity e;
                    if (!s.TryGetAlive(tagged[i], out e)) continue;
                    int max = EffStats.MaxHp(s, d, e);
                    if (e.Hp * 100 / SimMath.Max(1, max) < p.B) return true;
                }
                return false;
            }

            case ConditionKind.ResourceAmount:
                if (!ValidPlayer(s, p.A)) return false;
                return p.C == 0 ? s.Players[p.A].Stock[p.B] >= p.D : s.Players[p.A].Stock[p.B] <= p.D;

            case ConditionKind.PopulationAmount:
                return ValidPlayer(s, p.A) && s.Players[p.A].PopUsed >= p.B;

            case ConditionKind.PhaseReached:
                return ValidPlayer(s, p.A) && s.Players[p.A].Phase >= p.B;

            case ConditionKind.TechResearched:
                return ValidPlayer(s, p.A) && p.B >= 0 && p.B < s.Players[p.A].Mods.TechDone.Length
                       && s.Players[p.A].Mods.TechDone[p.B];

            case ConditionKind.BuildingCount:
                return CountDefs(s, d, p.A, p.B, EntityKind.Building) >= p.C;

            case ConditionKind.UnitCount:
                return CountDefs(s, d, p.A, p.B, EntityKind.Unit) >= p.C;

            case ConditionKind.JunctionsHeld:
                return ValidPlayer(s, p.A) && s.Players[p.A].JunctionsHeld >= p.B;

            case ConditionKind.PlayerDefeated:
                return ValidPlayer(s, p.A) && !s.Players[p.A].Alive;

            case ConditionKind.ObjectiveState:
                return false;   // objectives are presentation state; the sim never reads them back

            case ConditionKind.TriggerFired:
            {
                int idx = sc.TriggerIndex(p.A);
                return idx >= 0 && idx < s.Triggers.Count && s.Triggers[idx].Fired;
            }

            case ConditionKind.VisibleToPlayer:
            {
                List<EntityId>? tagged = s.Tags.Get(p.A);
                if (tagged == null || !ValidPlayer(s, p.B)) return false;
                for (int i = 0; i < tagged.Count; i++)
                {
                    Entity e;
                    if (!s.TryGetAlive(tagged[i], out e)) continue;
                    if (VisionSystem.IsEntityVisibleTo(s, e, p.B)) return true;
                }
                return false;
            }

            case ConditionKind.Difficulty:
                return ValidPlayer(s, p.A) && (int)s.Players[p.A].AiDifficulty == p.B;

            case ConditionKind.Random:
                // Uses the SIM rng, never a UI one: campaign fairness and replay integrity.
                return s.Rng.NextChance(p.A);

            case ConditionKind.AiModeIs:
                return ValidPlayer(s, p.A) && (int)s.Players[p.A].AiMode == p.B;

            case ConditionKind.UnitEnteredArea:
            {
                bool inside = CountInAreaTagged(s, sc, p.A, p.B) > 0;
                if (!inside) { rt.Armed = true; return false; }
                if (!rt.Armed) return false;      // edge-triggered: fires on entry, not while inside
                rt.Armed = false;
                return true;
            }

            case ConditionKind.EscortArrived:
                return CountInAreaTagged(s, sc, p.A, p.B) >= SimMath.Max(1, p.C);

            case ConditionKind.CountdownExpired:
            {
                for (int i = 0; i < s.Countdowns.Count; i++)
                    if (s.Countdowns[i].Id == p.A) return s.Countdowns[i].Expired;
                return false;
            }
        }
        return false;
    }

    private static bool ValidPlayer(SimState s, int p) => p >= 0 && p < s.Config.PlayerCount;

    /// <summary>First still-living entity carrying a tag, in tag insertion order (deterministic).</summary>
    private static bool FirstAliveTagged(SimState s, int tag, out Entity found)
    {
        found = null!;
        List<EntityId>? list = s.Tags.Get(tag);
        if (list == null) return false;
        for (int i = 0; i < list.Count; i++)
        {
            Entity e;
            if (!s.TryGetAlive(list[i], out e)) continue;
            found = e;
            return true;
        }
        return false;
    }

    private static int TagAliveCount(SimState s, int tag)
    {
        List<EntityId>? list = s.Tags.Get(tag);
        if (list == null) return 0;
        int n = 0;
        for (int i = 0; i < list.Count; i++)
        {
            Entity e;
            if (s.TryGetAlive(list[i], out e)) n++;
        }
        return n;
    }

    private static int CountInArea(SimState s, GameData d, Scenario sc, int areaId, int playerIndex, int defId)
    {
        int ai = sc.AreaIndex(areaId);
        if (ai < 0) return 0;
        ScenarioArea area = sc.Areas[ai];

        int n = 0;
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive) continue;
            if (playerIndex >= 0 && e.PlayerId != playerIndex) continue;
            if (defId >= 0 && e.DefId != defId) continue;
            if (!area.Contains(e.Pos)) continue;
            n++;
        }
        return n;
    }

    private static int CountInAreaTagged(SimState s, Scenario sc, int tag, int areaId)
    {
        int ai = sc.AreaIndex(areaId);
        if (ai < 0) return 0;
        ScenarioArea area = sc.Areas[ai];

        List<EntityId>? list = s.Tags.Get(tag);
        if (list == null) return 0;

        int n = 0;
        for (int i = 0; i < list.Count; i++)
        {
            Entity e;
            if (!s.TryGetAlive(list[i], out e)) continue;
            if (area.Contains(e.Pos)) n++;
        }
        return n;
    }

    private static int CountDefs(SimState s, GameData d, int playerIndex, int defId, EntityKind kind)
    {
        int n = 0;
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive) continue;
            if (playerIndex >= 0 && e.PlayerId != playerIndex) continue;
            if (d.Def(e.DefId).Kind != kind) continue;
            if (defId >= 0 && e.DefId != defId) continue;
            n++;
        }
        return n;
    }

    // --------------------------------------------------------------- effects ---

    private static void Apply(SimState s, GameData d, Scenario sc, EffectDef fx)
    {
        TriggerParam p = fx.P;

        switch (fx.Kind)
        {
            case EffectKind.SpawnUnits:
            {
                if (!d.IsValidDef(p.A) || !ValidPlayer(s, p.B)) return;
                EntityDef def = d.Def(p.A);
                int count = SimMath.Clamp(p.C, 1, 64);
                for (int i = 0; i < count; i++)
                {
                    int ring = i == 0 ? 0 : 1 + (i - 1) / 8;
                    int step = i == 0 ? 0 : (i - 1) % 8;
                    FixVec2 pos = p.Point;
                    if (ring > 0)
                        pos = pos + new FixVec2(Fix64.FromInt(MapGrid.NeighborDx[step] * ring),
                                                Fix64.FromInt(MapGrid.NeighborDy[step] * ring));

                    if (def.Kind == EntityKind.Building)
                    {
                        EntitySetup.SpawnBuilding(s, d, p.A, p.B, pos.TileX, pos.TileY, false, 0);
                        continue;
                    }
                    EntityId id = s.SpawnEntity(p.A, p.B, pos);
                    if (id.IsNone) return;
                    EntitySetup.InitializeUnit(s, d, s.Entities[id.Slot]!, def);
                    s.Players[p.B].PopUsed += def.PopCost;
                    if (p.D > 0) s.Tags.Add(p.D, id);
                }
                break;
            }

            case EffectKind.KillUnits:
            {
                List<EntityId>? list = s.Tags.Get(p.A);
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    Entity e;
                    if (!s.TryGetAlive(list[i], out e)) continue;
                    e.Hp = 0;
                    e.PendingDestroy = true;      // marked, then removed by DeathSystem
                }
                break;
            }

            case EffectKind.ChangeOwner:
            {
                List<EntityId>? list = s.Tags.Get(p.A);
                if (list == null || !ValidPlayer(s, p.B)) return;
                for (int i = 0; i < list.Count; i++)
                {
                    Entity e;
                    if (!s.TryGetAlive(list[i], out e)) continue;
                    e.PlayerId = p.B;
                }
                break;
            }

            case EffectKind.IssueMove:
            case EffectKind.IssueAttackMove:
            {
                List<EntityId>? list = s.Tags.Get(p.A);
                if (list == null) return;
                List<int> slots = s.Scratch.Slots2;
                slots.Clear();
                for (int i = 0; i < list.Count; i++)
                {
                    Entity e;
                    if (!s.TryGetAlive(list[i], out e)) continue;
                    slots.Add(e.Id.Slot);
                }
                slots.Sort();
                MoveOrderKind kind = fx.Kind == EffectKind.IssueAttackMove ? MoveOrderKind.AttackMove : MoveOrderKind.Move;
                MoveOrders.OrderGroupMove(s, d, slots, p.Point, kind, Formation.Line);
                break;
            }

            case EffectKind.IssueGarrison:
            {
                List<EntityId>? list = s.Tags.Get(p.A);
                if (list == null) return;

                // The holder is addressed by TAG, never by slot/generation: a scenario author
                // cannot know a runtime EntityId, and one that guessed would break on any edit
                // that changed spawn order.
                Entity holder;
                if (!FirstAliveTagged(s, p.B, out holder)) return;

                for (int i = 0; i < list.Count; i++)
                {
                    Entity e;
                    if (!s.TryGetAlive(list[i], out e)) continue;
                    TrenchSystem.TryGarrison(s, d, e, holder);
                }
                break;
            }

            case EffectKind.SetUnitHp:
            {
                List<EntityId>? list = s.Tags.Get(p.A);
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    Entity e;
                    if (!s.TryGetAlive(list[i], out e)) continue;
                    int max = EffStats.MaxHp(s, d, e);
                    e.Hp = SimMath.Clamp(max * p.B / 100, 1, max);
                }
                break;
            }

            case EffectKind.GiveResources:
                if (ValidPlayer(s, p.A) && p.B >= 0 && p.B < SimConstants.RES_COUNT)
                    s.Players[p.A].Stock[p.B] += p.C;
                break;

            case EffectKind.SetResource:
                if (ValidPlayer(s, p.A) && p.B >= 0 && p.B < SimConstants.RES_COUNT)
                    s.Players[p.A].Stock[p.B] = SimMath.Max(0, p.C);
                break;

            case EffectKind.RevealArea:
                VisionSystem.Reveal(s, p.A, p.Point.TileX, p.Point.TileY, p.B, true);
                break;

            case EffectKind.ExploreArea:
                VisionSystem.Reveal(s, p.A, p.Point.TileX, p.Point.TileY, p.B, false);
                break;

            case EffectKind.SetPhase:
                if (ValidPlayer(s, p.A)) s.Players[p.A].Phase = SimMath.Clamp(p.B, 1, 4);
                break;

            case EffectKind.GrantTech:
                if (ValidPlayer(s, p.A) && p.B >= 0 && p.B < d.TechCount)
                    TechEffects.ApplyTech(s, d, p.A, d.Techs[p.B]);
                break;

            case EffectKind.LockTech:
                if (ValidPlayer(s, p.A) && p.B >= 0 && p.B < s.Players[p.A].Mods.TechLocked.Length)
                    s.Players[p.A].Mods.TechLocked[p.B] = true;
                break;

            case EffectKind.SetAiMode:
                if (ValidPlayer(s, p.A)) s.Players[p.A].AiMode = (AiMode)SimMath.Clamp(p.B, 0, 5);
                break;

            case EffectKind.StartCountdown:
            {
                for (int i = 0; i < s.Countdowns.Count; i++)
                {
                    if (s.Countdowns[i].Id != p.A) continue;
                    ScenarioCountdown existing = s.Countdowns[i];
                    existing.TicksLeft = p.B;
                    existing.Expired = false;
                    existing.LabelKey = p.C;
                    s.Countdowns[i] = existing;
                    s.Events.Emit(SimEventKind.CountdownStarted, FixVec2.Zero, p.A, p.B, p.C);
                    return;
                }
                ScenarioCountdown fresh = default;
                fresh.Id = p.A;
                fresh.TicksLeft = p.B;
                fresh.LabelKey = p.C;
                s.Countdowns.Add(fresh);
                s.Events.Emit(SimEventKind.CountdownStarted, FixVec2.Zero, p.A, p.B, p.C);
                break;
            }

            case EffectKind.Victory:
                if (ValidPlayer(s, p.A)) VictorySystem.Decide(s, s.Players[p.A].Team, VictoryKind.None);
                break;

            case EffectKind.Defeat:
                if (ValidPlayer(s, p.A))
                {
                    s.Players[p.A].Alive = false;
                    s.Events.Emit(SimEventKind.Defeat, FixVec2.Zero, p.A, 0, 0);
                }
                break;

            case EffectKind.EnableTrigger:
            case EffectKind.DisableTrigger:
            {
                int idx = sc.TriggerIndex(p.A);
                if (idx < 0 || idx >= s.Triggers.Count) return;
                TriggerRuntime rt = s.Triggers[idx];
                rt.Enabled = fx.Kind == EffectKind.EnableTrigger;
                // Enabling must not retro-fire on state that was true while disabled.
                if (rt.Enabled) rt.Armed = true;
                s.Triggers[idx] = rt;
                break;
            }

            case EffectKind.RunEffectGroup:
            {
                if (p.A < 0 || p.A >= sc.EffectGroups.Count) return;
                List<EffectDef> group = sc.EffectGroups[p.A];
                for (int i = 0; i < group.Count; i++) Apply(s, d, sc, group[i]);
                break;
            }

            // Presentation-only effects: they emit an event and touch no sim state whatsoever.
            case EffectKind.DisplayText: s.Events.Emit(SimEventKind.DisplayText, p.Point, p.A, p.B, p.C); break;
            case EffectKind.PlaySound: s.Events.Emit(SimEventKind.PlaySound, p.Point, p.A, p.B, p.C); break;
            case EffectKind.PlayMusic: s.Events.Emit(SimEventKind.PlayMusic, p.Point, p.A, p.B, p.C); break;
            case EffectKind.ObjectiveAdd: s.Events.Emit(SimEventKind.ObjectiveAdd, p.Point, p.A, p.B, p.C); break;
            case EffectKind.ObjectiveComplete: s.Events.Emit(SimEventKind.ObjectiveComplete, p.Point, p.A, p.B, p.C); break;
            case EffectKind.ObjectiveFail: s.Events.Emit(SimEventKind.ObjectiveFail, p.Point, p.A, p.B, p.C); break;
            case EffectKind.CameraPanTo: s.Events.Emit(SimEventKind.CameraPan, p.Point, p.A, p.B, p.C); break;
            case EffectKind.CameraShake: s.Events.Emit(SimEventKind.CameraShake, p.Point, p.A, p.B, p.C); break;
            case EffectKind.SetWeatherTint: s.Events.Emit(SimEventKind.WeatherTint, p.Point, p.A, p.B, p.C); break;
            case EffectKind.EndMatchToSlide: s.Events.Emit(SimEventKind.EndSlide, p.Point, p.A, p.B, p.C); break;
            case EffectKind.SetGameSpeed: s.Events.Emit(SimEventKind.GameSpeed, p.Point, p.A, p.B, p.C); break;
        }
    }
}
