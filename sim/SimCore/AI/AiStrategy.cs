using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// Strategic posture and army composition (M7-T3).
///
/// Utility scores 0-100 over Boom / Pressure / AllIn / Defend / Tech, re-evaluated each think
/// from SCOUTED information only. Hysteresis is mandatory: the AI switches only on a 15-point
/// lead sustained for three consecutive thinks, otherwise it yo-yos and reads as broken.
/// </summary>
public static class AiStrategy
{
    public static void Think(SimState s, GameData d, AiPlayerState ai, Player p)
    {
        ScoreStrategies(s, d, ai, p);
        SolveComposition(s, d, ai, p);
        FeedProduction(s, d, ai, p);
    }

    private static void ScoreStrategies(SimState s, GameData d, AiPlayerState ai, Player p)
    {
        int[] weights = { 20, 20, 20, 20, 20 };
        if (p.FactionId >= 0 && p.FactionId < d.Factions.Length)
            weights = d.Factions[p.FactionId].StrategyWeights;

        int ownArmy = OwnArmyValue(s, d, p.Index);
        int enemyArmy = Perception.RememberedEnemyValue(s, d, ai);
        int workers = AiEconomy.CountRole(s, d, p.Index, UnitRole.Laborer);
        int threatAtHome = Perception.ThreatAt(ai, AiSystem.HomePosition(s, d, p.Index));

        // Power ratio in permille, so no fixed-point division is needed for a coarse score.
        int ratio = enemyArmy <= 0 ? 3000 : ownArmy * 1000 / enemyArmy;

        ai.StrategyScore[(int)AiPosture.Boom] = weights[0] + SimMath.Clamp(40 - workers, 0, 40) + (threatAtHome > 0 ? -20 : 10);
        ai.StrategyScore[(int)AiPosture.Pressure] = weights[1] + SimMath.Clamp((ratio - 1000) / 40, -20, 30);
        ai.StrategyScore[(int)AiPosture.AllIn] = weights[2] + SimMath.Clamp((ratio - 1600) / 30, -30, 40);
        ai.StrategyScore[(int)AiPosture.Defend] = weights[3] + SimMath.Clamp(threatAtHome / 4, 0, 45)
                                                 + SimMath.Clamp((1000 - ratio) / 40, -20, 30);
        ai.StrategyScore[(int)AiPosture.Tech] = weights[4] + SimMath.Clamp(workers - 30, 0, 25) + (p.Phase < 3 ? 10 : 0);

        int best = 0;
        for (int i = 1; i < ai.StrategyScore.Length; i++)
            if (ai.StrategyScore[i] > ai.StrategyScore[best]) best = i;

        if (best == (int)ai.Strategy) { ai.StrategyHoldThinks = 0; return; }

        // A 15-point lead, held for three consecutive thinks, before switching.
        if (ai.StrategyScore[best] - ai.StrategyScore[(int)ai.Strategy] < 15) { ai.StrategyHoldThinks = 0; return; }

        ai.StrategyHoldThinks++;
        if (ai.StrategyHoldThinks < 3) return;

        ai.Strategy = (AiPosture)best;
        ai.StrategyHoldThinks = 0;
    }

    /// <summary>
    /// Counter-table lookup against the remembered enemy composition, blended with the faction's
    /// default mix. Production is then fed largest-deficit-first.
    /// </summary>
    private static void SolveComposition(SimState s, GameData d, AiPlayerState ai, Player p)
    {
        ai.DesiredDefIds.Clear();
        ai.DesiredCounts.Clear();

        if (p.FactionId < 0 || p.FactionId >= d.Factions.Length) return;
        FactionDef faction = d.Factions[p.FactionId];

        // Counters for what we have actually SEEN.
        for (int i = 0; i < ai.SeenEnemyDefIds.Count; i++)
        {
            int seen = ai.SeenEnemyDefIds[i];
            int seenCount = ai.SeenEnemyCounts[i];
            for (int c = 0; c < faction.CounterSeen.Count; c++)
            {
                if (faction.CounterSeen[c] != seen) continue;
                Want(ai, faction.CounterWant[c], SimMath.Max(1, seenCount * 2));
            }
        }

        // Default backbone: whatever military the faction can train at this phase, evenly.
        for (int i = 0; i < d.UnitDefIds.Length; i++)
        {
            int defId = d.UnitDefIds[i];
            EntityDef def = d.Def(defId);
            if (!def.IsMilitary) continue;
            if (!TechEffects.IsUnlocked(s, d, p.Index, defId)) continue;
            if (def.Role == UnitRole.Cavalry && p.Phase >= 3) continue;   // cavalry fades (DESIGN 5)
            Want(ai, defId, 4);
        }
    }

    private static void Want(AiPlayerState ai, int defId, int count)
    {
        if (defId < 0) return;
        for (int i = 0; i < ai.DesiredDefIds.Count; i++)
        {
            if (ai.DesiredDefIds[i] != defId) continue;
            if (count > ai.DesiredCounts[i]) ai.DesiredCounts[i] = count;
            return;
        }
        ai.DesiredDefIds.Add(defId);
        ai.DesiredCounts.Add(count);
    }

    private static void FeedProduction(SimState s, GameData d, AiPlayerState ai, Player p)
    {
        if (ai.Strategy == AiPosture.Boom && p.Phase < 2) return;
        if (p.AiDifficulty == AiDifficulty.Sergeant && s.Tick < 20 * SimConstants.TICKS_PER_MINUTE) return;

        int bestDef = -1;
        int bestDeficit = 0;
        for (int i = 0; i < ai.DesiredDefIds.Count; i++)
        {
            int defId = ai.DesiredDefIds[i];
            int have = AiEconomy.CountDef(s, p.Index, defId, false);
            int deficit = ai.DesiredCounts[i] - have;
            if (deficit > bestDeficit) { bestDeficit = deficit; bestDef = defId; }
        }
        if (bestDef < 0) return;

        // If the producer does not exist yet, build it instead of trying to queue into nothing.
        EntityDef def = d.Def(bestDef);
        if (def.ProducerDefId >= 0 && AiEconomy.CountDef(s, p.Index, def.ProducerDefId, true) == 0)
        {
            AiEconomy.BuildStructure(s, d, ai, p, def.ProducerDefId);
            return;
        }
        AiEconomy.TrainAt(s, d, p, bestDef, 1);
    }

    public static int OwnArmyValue(SimState s, GameData d, int playerIndex)
    {
        int total = 0;
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.PlayerId != playerIndex) continue;
            EntityDef def = d.Def(e.DefId);
            if (def.Kind != EntityKind.Unit || !def.IsMilitary) continue;
            total += def.VsValue;
        }
        return total;
    }
}
