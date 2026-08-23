using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// AI economy manager (M7-T2): opening book interpreter, worker allocation, and reactive
/// building. Every action is an ordinary Command, so an AI-built barracks is indistinguishable
/// from a player-built one.
/// </summary>
public static class AiEconomy
{
    public static void Think(SimState s, GameData d, AiPlayerState ai, Player p)
    {
        RunOpeningBook(s, d, ai, p);
        AllocateWorkers(s, d, ai, p);
        KeepPopulationHeadroom(s, d, ai, p);
        KeepLaborersComing(s, d, ai, p);
    }

    // -------------------------------------------------------- opening book ---

    private static void RunOpeningBook(SimState s, GameData d, AiPlayerState ai, Player p)
    {
        if (ai.OpeningExhausted) return;
        if (p.FactionId < 0 || p.FactionId >= d.Factions.Length) { ai.OpeningExhausted = true; return; }

        FactionDef faction = d.Factions[p.FactionId];
        if (ai.OpeningIndex >= faction.Opening.Count) { ai.OpeningExhausted = true; return; }

        AiOpeningGoal goal = faction.Opening[ai.OpeningIndex];
        if (!TriggerHolds(s, d, ai, p, goal)) return;

        bool issued = false;
        switch (goal.Kind)
        {
            case 0: issued = TrainAt(s, d, p, goal.DefOrTechId, goal.Count); break;
            case 1: issued = BuildStructure(s, d, ai, p, goal.DefOrTechId); break;
            case 2: issued = Research(s, d, p, goal.DefOrTechId); break;
            case 3: issued = AdvancePhase(s, d, p, goal.DefOrTechId); break;
        }

        if (issued) ai.OpeningIndex++;
    }

    private static bool TriggerHolds(SimState s, GameData d, AiPlayerState ai, Player p, AiOpeningGoal goal)
    {
        switch (goal.TriggerKind)
        {
            case 1: return CountRole(s, d, p.Index, UnitRole.Laborer) >= goal.TriggerValue;
            case 2: return p.Phase >= goal.TriggerValue;
            case 3: return s.Tick >= goal.TriggerValue;
            default: return true;
        }
    }

    // ------------------------------------------------------------- workers ---

    /// <summary>
    /// Per-phase target ratios come from the faction's personality data. Re-tasking uses a
    /// hysteresis band of two workers so the AI does not thrash a Laborer between two mines.
    /// </summary>
    private static void AllocateWorkers(SimState s, GameData d, AiPlayerState ai, Player p)
    {
        int phase = SimMath.Clamp(p.Phase, 1, 4);
        int[] ratio = new int[SimConstants.RES_COUNT];
        if (p.FactionId >= 0 && p.FactionId < d.Factions.Length)
        {
            FactionDef f = d.Factions[p.FactionId];
            int b = (phase - 1) * SimConstants.RES_COUNT;
            for (int r = 0; r < SimConstants.RES_COUNT; r++) ratio[r] = f.GatherRatio[b + r];
        }

        int sum = 0;
        for (int r = 0; r < SimConstants.RES_COUNT; r++) sum += ratio[r];
        if (sum <= 0) { ratio[SimConstants.RES_FOOD] = 50; ratio[SimConstants.RES_WOOD] = 30; ratio[SimConstants.RES_STEEL] = 20; sum = 100; }

        List<int> workers = s.Scratch.Slots2;
        workers.Clear();
        int[] current = new int[SimConstants.RES_COUNT];

        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.PlayerId != p.Index) continue;
            if ((d.Def(e.DefId).Flags & DefFlag.CanGather) == 0) continue;
            if (e.Econ != null && !e.Econ.WorkTarget.IsNone) continue;    // busy building
            workers.Add(slot);
            int res = e.Econ != null ? EconomySystem.GatherKindToResource(e.Econ.GatherKind) : -1;
            if (res >= 0) current[res]++;
        }
        if (workers.Count == 0) return;

        for (int r = 0; r < SimConstants.RES_COUNT; r++) ai.DesiredWorkers[r] = workers.Count * ratio[r] / sum;

        // Re-task at most one worker per think: no thrash, and it keeps the command stream tiny.
        int worst = -1;
        int worstDeficit = 2;   // the hysteresis band
        for (int r = 0; r < SimConstants.RES_COUNT; r++)
        {
            int deficit = ai.DesiredWorkers[r] - current[r];
            if (deficit > worstDeficit) { worstDeficit = deficit; worst = r; }
        }
        if (worst < 0) return;

        for (int i = 0; i < workers.Count; i++)
        {
            Entity w = s.Entities[workers[i]]!;
            int res = w.Econ != null ? EconomySystem.GatherKindToResource(w.Econ.GatherKind) : -1;
            if (res == worst) continue;
            if (res >= 0 && current[res] <= ai.DesiredWorkers[res]) continue;

            int node = FindNode(s, d, p.Index, worst, w.Pos);
            if (node < 0) return;

            GatherCommand cmd = new GatherCommand();
            cmd.Units = new EntityId[] { w.Id };
            cmd.Node = s.Entities[node]!.Id;
            AiSystem.Submit(s, cmd, p.Index);
            return;
        }
    }

    private static int FindNode(SimState s, GameData d, int playerIndex, int resource, FixVec2 from)
    {
        int best = -1;
        Fix64 bestDistSq = Fix64.MaxValue;
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.Node == null) continue;
            if (e.Node.Remaining <= 0) continue;
            if (e.Node.Resource != resource) continue;
            if (e.PlayerId != s.GaiaPlayerIndex && e.PlayerId != playerIndex) continue;

            Fix64 dsq = FixVec2.DistanceSquared(e.Pos, from);
            bool better = best < 0 || dsq < bestDistSq || (dsq == bestDistSq && slot < best);
            if (better) { best = slot; bestDistSq = dsq; }
        }
        return best;
    }

    // ------------------------------------------------------------ reactive ---

    private static void KeepPopulationHeadroom(SimState s, GameData d, AiPlayerState ai, Player p)
    {
        if (p.PopProvided >= s.Config.PopCap) return;
        if (p.PopCap - p.PopUsed > 4) return;

        int billets = d.DefForRole(UnitRole.Billets);
        if (billets < 0) return;
        BuildStructure(s, d, ai, p, billets);
    }

    private static void KeepLaborersComing(SimState s, GameData d, AiPlayerState ai, Player p)
    {
        int laborer = d.DefForRole(UnitRole.Laborer);
        if (laborer < 0) return;

        int have = CountRole(s, d, p.Index, UnitRole.Laborer);
        int want = p.Phase == 1 ? 25 : (p.Phase == 2 ? 60 : 100);
        if (have >= want) return;

        // Sergeant deliberately booms slower (difficulty as pacing, never as cheating).
        if (p.AiDifficulty == AiDifficulty.Sergeant && s.Tick % (SimConstants.AI_THINK_PERIOD * 3) != 0) return;

        TrainAt(s, d, p, laborer, 1);
    }

    // ------------------------------------------------------------- helpers ---

    public static int CountRole(SimState s, GameData d, int playerIndex, UnitRole role)
    {
        int n = 0;
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.PlayerId != playerIndex) continue;
            if (d.Def(e.DefId).Role == role) n++;
        }
        return n;
    }

    public static int CountDef(SimState s, int playerIndex, int defId, bool completeOnly)
    {
        int n = 0;
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.PlayerId != playerIndex) continue;
            if (e.DefId != defId) continue;
            if (completeOnly && e.Building != null && !e.Building.Complete) continue;
            n++;
        }
        return n;
    }

    /// <summary>Queues a unit at the least-busy legal producer.</summary>
    public static bool TrainAt(SimState s, GameData d, Player p, int defId, int count)
    {
        if (!d.IsValidDef(defId)) return false;
        EntityDef def = d.Def(defId);
        if (def.ProducerDefId < 0) return false;
        if (!TechEffects.IsUnlocked(s, d, p.Index, defId)) return false;

        int best = -1;
        int bestQueue = int.MaxValue;
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.PlayerId != p.Index) continue;
            if (e.DefId != def.ProducerDefId) continue;
            if (e.Building != null && !e.Building.Complete) continue;
            if (e.Production == null) continue;

            int q = e.Production.Queue.Count;
            bool better = best < 0 || q < bestQueue || (q == bestQueue && slot < best);
            if (better) { best = slot; bestQueue = q; }
        }
        if (best < 0) return false;

        TrainCommand cmd = new TrainCommand();
        cmd.Building = s.Entities[best]!.Id;
        cmd.DefId = defId;
        cmd.Count = SimMath.Max(1, count);
        AiSystem.Submit(s, cmd, p.Index);
        return true;
    }

    public static bool Research(SimState s, GameData d, Player p, int techId)
    {
        if (techId < 0 || techId >= d.TechCount) return false;
        if (!TechEffects.IsTechAvailable(s, d, p.Index, techId)) return false;

        TechDef tech = d.Techs[techId];
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.PlayerId != p.Index) continue;
            if (e.DefId != tech.BuildingDefId) continue;
            if (e.Building != null && !e.Building.Complete) continue;
            if (e.Production == null) continue;

            ResearchCommand cmd = new ResearchCommand();
            cmd.Building = e.Id;
            cmd.TechId = techId;
            AiSystem.Submit(s, cmd, p.Index);
            return true;
        }
        return false;
    }

    public static bool AdvancePhase(SimState s, GameData d, Player p, int toPhase)
    {
        for (int t = 0; t < d.TechCount; t++)
        {
            if (d.Techs[t].AdvancesToPhase != toPhase) continue;
            return Research(s, d, p, t);
        }
        return false;
    }

    /// <summary>
    /// Places a structure near home on a free, explored footprint, scanning a deterministic
    /// spiral so two clients pick the same tile.
    /// </summary>
    public static bool BuildStructure(SimState s, GameData d, AiPlayerState ai, Player p, int defId)
    {
        if (!d.IsValidDef(defId)) return false;
        EntityDef def = d.Def(defId);
        if (def.Build == null) return false;
        if (!TechEffects.IsUnlocked(s, d, p.Index, defId)) return false;

        int[] cost = s.Scratch.CostScratch2;
        EffStats.Cost(s, d, p.Index, defId, cost);
        if (!p.CanAfford(cost)) return false;

        // Do not stack foundations of the same thing.
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.PlayerId != p.Index) continue;
            if (e.DefId == defId && e.Building != null && !e.Building.Complete) return false;
        }

        FixVec2 home = AiSystem.HomePosition(s, d, p.Index);
        int hx = home.TileX, hy = home.TileY;
        int w = def.Build.FootprintW, h = def.Build.FootprintH;

        int builder = FindIdleBuilder(s, d, p.Index);
        if (builder < 0) return false;

        for (int ring = 3; ring <= 14; ring++)
        {
            for (int dy = -ring; dy <= ring; dy++)
            {
                for (int dx = -ring; dx <= ring; dx++)
                {
                    if (SimMath.Max(SimMath.Abs(dx), SimMath.Abs(dy)) != ring) continue;
                    int ox = hx + dx, oy = hy + dy;
                    if (!s.Map.FootprintFree(ox, oy, w, h, MoveDomain.Foot, true)) continue;

                    bool explored = true;
                    for (int y = oy; y < oy + h && explored; y++)
                        for (int x = ox; x < ox + w; x++)
                            if (!p.IsExplored(y * s.Map.W + x)) { explored = false; break; }
                    if (!explored) continue;

                    if (def.Build.RequiresTerrain >= 0)
                    {
                        bool terrainOk = true;
                        for (int y = oy; y < oy + h && terrainOk; y++)
                            for (int x = ox; x < ox + w; x++)
                                if (s.Map.Terrain[y * s.Map.W + x] != (byte)def.Build.RequiresTerrain) { terrainOk = false; break; }
                        if (!terrainOk) continue;
                    }

                    BuildCommand cmd = new BuildCommand();
                    cmd.Units = new EntityId[] { s.Entities[builder]!.Id };
                    cmd.DefId = defId;
                    cmd.TileX = ox;
                    cmd.TileY = oy;
                    AiSystem.Submit(s, cmd, p.Index);
                    return true;
                }
            }
        }
        return false;
    }

    private static int FindIdleBuilder(SimState s, GameData d, int playerIndex)
    {
        int fallback = -1;
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.PlayerId != playerIndex) continue;
            if ((d.Def(e.DefId).Flags & DefFlag.CanBuild) == 0) continue;
            if (e.Econ != null && !e.Econ.WorkTarget.IsNone) continue;
            if (e.Econ == null || e.Econ.GatherKind == GatherKind.None) return slot;
            if (fallback < 0) fallback = slot;
        }
        return fallback;
    }
}
