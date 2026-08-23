using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// The skirmish AI (M7). It is a SIM SYSTEM: it runs in the first pipeline slot on every client
/// identically, reads only <see cref="SimState"/> and <see cref="SimRng"/>, and emits ordinary
/// <see cref="Command"/> objects into this tick's list. AI commands never cross the network,
/// which is why co-op versus AI works with zero net code.
///
/// Cadence: one strategic think per second per player (staggered by index), plus a cheap
/// reactive pass every 4 ticks for squad micro. Difficulty is better DECISIONS, not faster
/// hands — the per-second action budget is what stops the AI from out-clicking a human.
/// </summary>
public static class AiSystem
{
    public static void Run(SimState s, GameData d)
    {
        if (s.AiStates.Length == 0) return;

        for (int i = 0; i < s.AiStates.Length; i++)
        {
            AiPlayerState ai = s.AiStates[i];
            if (ai == null || !ai.Active) continue;
            Player p = s.Players[ai.PlayerId];
            if (!p.Alive) continue;
            if (p.AiMode == AiMode.Passive) continue;

            bool think = (s.Tick % SimConstants.AI_THINK_PERIOD) == (ai.PlayerId % SimConstants.AI_THINK_PERIOD);
            bool react = (s.Tick % SimConstants.AI_REACT_PERIOD) == (ai.PlayerId % SimConstants.AI_REACT_PERIOD);

            if (think)
            {
                ai.MicroActionsThisSecond = 0;
                ai.LastThinkTick = s.Tick;
                Perception.UpdateMemory(s, d, ai);
                MarshalIncomeBonus(s, p);
                AiEconomy.Think(s, d, ai, p);
                AiStrategy.Think(s, d, ai, p);
                AiMilitary.Think(s, d, ai, p);
                AiScouting.Think(s, d, ai, p);
            }
            else if (react)
            {
                AiMilitary.React(s, d, ai, p);
            }
        }
    }

    /// <summary>
    /// The ONE cheat, and only at Marshal: a x1.5 resource trickle. It is labeled honestly in the
    /// UI as "receives supplies bonus" (DESIGN 11). Nothing at any level touches vision.
    /// </summary>
    private static void MarshalIncomeBonus(SimState s, Player p)
    {
        if (p.AiDifficulty != AiDifficulty.Marshal) return;
        for (int r = 0; r < SimConstants.RES_COUNT; r++)
        {
            // Half of one second's worth of a nominal 0.4/s gather per 10 workers, granted per think.
            Fix64 bonus = Fix64.FromMilli(200);
            Trickle.AccrueToPlayer(p, r, bonus);
        }
    }

    /// <summary>Difficulty-scaled cap on micro actions per second (M7-T6).</summary>
    public static int MicroBudget(AiDifficulty difficulty)
    {
        switch (difficulty)
        {
            case AiDifficulty.Sergeant: return 1;
            case AiDifficulty.Lieutenant: return 2;
            case AiDifficulty.Captain: return 4;
            default: return 6;
        }
    }

    /// <summary>Attack-timing power ratio threshold, sharper at higher difficulties.</summary>
    public static int AttackThresholdPermille(AiDifficulty difficulty)
    {
        switch (difficulty)
        {
            case AiDifficulty.Sergeant: return 2500;
            case AiDifficulty.Lieutenant: return 1600;
            case AiDifficulty.Captain: return 1350;
            default: return 1200;
        }
    }

    /// <summary>Submits a command into THIS tick's list. The AI speaks only Command, like everyone else.</summary>
    public static void Submit(SimState s, Command cmd, int playerIndex)
    {
        cmd.PlayerId = playerIndex;
        s.TickCommands.Add(cmd);
    }

    public static bool SpendMicro(AiPlayerState ai, Player p)
    {
        if (ai.MicroActionsThisSecond >= MicroBudget(p.AiDifficulty)) return false;
        ai.MicroActionsThisSecond++;
        return true;
    }

    /// <summary>Shared helper: the player's HQ position, or the map centre if they have none left.</summary>
    public static FixVec2 HomePosition(SimState s, GameData d, int playerIndex)
    {
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.PlayerId != playerIndex) continue;
            if (d.Def(e.DefId).Role == UnitRole.Hq) return e.Pos;
        }
        return FixVec2.TileCenter(s.Map.W / 2, s.Map.H / 2);
    }

    /// <summary>Nearest remembered enemy building, or the far side of the map if nothing is known.</summary>
    public static FixVec2 EnemyDirection(SimState s, GameData d, AiPlayerState ai)
    {
        if (ai.KnownEnemyBuildings.Count > 0)
        {
            AiMemoryEntry best = ai.KnownEnemyBuildings[0];
            for (int i = 1; i < ai.KnownEnemyBuildings.Count; i++)
                if (ai.KnownEnemyBuildings[i].LastSeenTick > best.LastSeenTick) best = ai.KnownEnemyBuildings[i];
            return FixVec2.TileCenter(best.Tile % s.Map.W, best.Tile / s.Map.W);
        }

        FixVec2 home = HomePosition(s, d, ai.PlayerId);
        FixVec2 center = FixVec2.TileCenter(s.Map.W / 2, s.Map.H / 2);
        return center + (center - home);
    }
}
