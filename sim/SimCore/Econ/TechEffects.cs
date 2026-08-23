namespace Entrenched.Sim;

/// <summary>
/// The tech modifier engine (M5-T1). Effects write into <see cref="PlayerModifiers"/>; every
/// gameplay read goes back out through <see cref="EffStats"/>. Selectors were already resolved
/// to def-id arrays at LOAD time, so applying a tech is a handful of array writes.
/// </summary>
public static class TechEffects
{
    public static void ApplyTech(SimState s, GameData d, int playerIndex, TechDef tech)
    {
        Player p = s.Players[playerIndex];
        if (tech.TechId >= 0 && tech.TechId < p.Mods.TechDone.Length) p.Mods.TechDone[tech.TechId] = true;

        for (int i = 0; i < tech.Effects.Count; i++) ApplyEffect(s, d, playerIndex, tech.Effects[i]);

        if (tech.AdvancesToPhase > 0)
        {
            p.Phase = tech.AdvancesToPhase;
            p.AdvancingPhase = false;
            s.Events.Emit(SimEventKind.PhaseUp, FixVec2.Zero, playerIndex, p.Phase, 0);
        }

        s.Events.Emit(SimEventKind.ResearchComplete, FixVec2.Zero, playerIndex, tech.TechId, 0);
    }

    public static void ApplyEffect(SimState s, GameData d, int playerIndex, TechEffect fx)
    {
        Player p = s.Players[playerIndex];

        switch (fx.Kind)
        {
            case TechEffectKind.StatDelta:
                if (fx.StatSlot < 0) return;
                for (int i = 0; i < fx.TargetDefIds.Length; i++)
                    p.Mods.AddStat(fx.TargetDefIds[i], fx.StatSlot, fx.Delta);
                break;

            case TechEffectKind.RateMul:
                if (fx.RateSlot < 0) return;
                for (int i = 0; i < fx.TargetDefIds.Length; i++)
                    p.Mods.MulRate(fx.TargetDefIds[i], fx.RateSlot, fx.Factor);
                break;

            case TechEffectKind.Flag:
                p.Mods.SetFlag(fx.Flag, fx.FlagValue);
                break;

            case TechEffectKind.Unlock:
                for (int i = 0; i < fx.TargetDefIds.Length; i++)
                    p.Mods.DefAllowed[fx.TargetDefIds[i]] = true;
                break;

            case TechEffectKind.GrantResource:
                if (fx.Resource >= 0 && fx.Resource < SimConstants.RES_COUNT) p.Stock[fx.Resource] += fx.Amount;
                break;

            case TechEffectKind.PopBonus:
                p.PopProvided += fx.Amount;
                break;

            case TechEffectKind.ReplaceDef:
                ReplaceDef(s, d, playerIndex, fx.ReplaceFromDefId, fx.ReplaceToDefId);
                break;

            case TechEffectKind.PhaseDelta:
                for (int i = 0; i < fx.TargetDefIds.Length; i++)
                    p.Mods.AddStat(fx.TargetDefIds[i], StatSlot.Phase, fx.Delta);
                for (int i = 0; i < fx.TargetTechIds.Length; i++)
                {
                    int techId = fx.TargetTechIds[i];
                    if (techId >= 0 && techId < p.Mods.TechPhaseDelta.Length)
                        p.Mods.TechPhaseDelta[techId] += fx.Delta;
                }
                break;
        }
    }

    /// <summary>
    /// Line upgrade (Reservist to Regular to Veteran to Elite). Live units swap DefId in place
    /// and KEEP THEIR HP PERCENTAGE — the AoE2 behavior. Nothing needs cache invalidation
    /// because no system caches def fields: everything reads through EffStats.
    /// </summary>
    public static void ReplaceDef(SimState s, GameData d, int playerIndex, int fromDefId, int toDefId)
    {
        if (fromDefId < 0 || toDefId < 0) return;

        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? maybe = s.Entities[slot];
            if (maybe == null) continue;
            Entity e = maybe;
            if (!e.IsAlive) continue;
            if (e.PlayerId != playerIndex) continue;
            if (e.DefId != fromDefId) continue;

            int oldMax = EffStats.MaxHp(s, d, e);
            int permille = e.Hp * 1000 / SimMath.Max(1, oldMax);

            e.DefId = toDefId;

            int newMax = EffStats.MaxHp(s, d, e);
            e.Hp = SimMath.Clamp(newMax * permille / 1000, 1, newMax);
        }

        // Future production of the old def becomes the new one.
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || e.Production == null) continue;
            if (e.PlayerId != playerIndex) continue;
            for (int i = 0; i < e.Production.Queue.Count; i++)
                if (e.Production.Queue[i] == fromDefId) e.Production.Queue[i] = toDefId;
        }
    }

    /// <summary>Applies a faction's starting bonuses and tech-tree prunes at match start.</summary>
    public static void ApplyFaction(SimState s, GameData d, int playerIndex, FactionDef faction)
    {
        Player p = s.Players[playerIndex];

        for (int i = 0; i < faction.Bonuses.Count; i++) ApplyEffect(s, d, playerIndex, faction.Bonuses[i]);

        for (int i = 0; i < faction.RemovedTechIndices.Count; i++)
        {
            int techId = faction.RemovedTechIndices[i];
            if (techId >= 0 && techId < p.Mods.TechLocked.Length) p.Mods.TechLocked[techId] = true;
        }
        for (int i = 0; i < faction.RemovedDefIndices.Count; i++)
        {
            int defId = faction.RemovedDefIndices[i];
            if (defId >= 0 && defId < p.Mods.DefAllowed.Length) p.Mods.DefAllowed[defId] = false;
        }

        // A faction's unique unit is only available to that faction.
        for (int f = 0; f < d.Factions.Length; f++)
        {
            int unique = d.Factions[f].UniqueUnitDefId;
            if (unique < 0) continue;
            if (f == faction.FactionId) continue;
            if (unique < p.Mods.DefAllowed.Length) p.Mods.DefAllowed[unique] = false;
        }
    }

    /// <summary>Is this def buildable/trainable by the player right now (phase, faction prune, tech)?</summary>
    public static bool IsUnlocked(SimState s, GameData d, int playerIndex, int defId)
    {
        if (defId < 0 || defId >= d.DefCount) return false;
        Player p = s.Players[playerIndex];
        if (!p.Mods.DefAllowed[defId]) return false;

        // A faction bonus can move something earlier (or a penalty later) — DESIGN 9 allows
        // bonuses to touch rates, costs and AVAILABILITY, but never mechanics.
        int requiredPhase = d.Def(defId).Phase + p.Mods.GetStat(defId, StatSlot.Phase);
        return p.Phase >= requiredPhase;
    }

    /// <summary>Is this tech researchable right now (phase, prune, prerequisites, not already done)?</summary>
    public static bool IsTechAvailable(SimState s, GameData d, int playerIndex, int techId)
    {
        if (techId < 0 || techId >= d.TechCount) return false;
        Player p = s.Players[playerIndex];
        if (p.Mods.TechDone[techId]) return false;
        if (p.Mods.TechLocked[techId]) return false;

        TechDef t = d.Techs[techId];
        if (t.AdvancesToPhase > 0)
        {
            if (t.AdvancesToPhase != p.Phase + 1) return false;
        }
        else if (p.Phase < t.Phase + p.Mods.TechPhaseDelta[techId]) return false;

        for (int i = 0; i < t.RequiresTechIds.Count; i++)
            if (!p.Mods.TechDone[t.RequiresTechIds[i]]) return false;

        return true;
    }
}
