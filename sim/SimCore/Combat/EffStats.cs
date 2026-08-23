namespace Entrenched.Sim;

/// <summary>
/// The single seam through which every gameplay stat is read.
///
/// Composition order (fixed): base def value, then player tech/faction modifiers, then status
/// modifiers (suppression, dig-in, cover, trench). NO system reads <c>def.X</c> directly for a
/// gameplay decision — that is what makes M5's tech engine a data change instead of a rewrite,
/// and what makes upgrade-in-place (replaceDef) work without cache invalidation.
/// </summary>
public static class EffStats
{
    private static PlayerModifiers Mods(SimState s, Entity e) => s.Players[e.PlayerId].Mods;

    // ------------------------------------------------------------------ hp ---

    public static int MaxHp(SimState s, GameData d, Entity e)
    {
        int v = d.Def(e.DefId).Hp + Mods(s, e).GetStat(e.DefId, StatSlot.MaxHp);
        return v < 1 ? 1 : v;
    }

    // -------------------------------------------------------------- weapons ---

    public static int Attack(SimState s, GameData d, Entity e, int armorClass)
    {
        EntityDef def = d.Def(e.DefId);
        int v = def.Weapon != null ? def.Weapon.Attacks[armorClass] : 0;
        if (v == 0) return 0;
        v += Mods(s, e).GetStat(e.DefId, StatSlot.Attack(armorClass));
        return v < 0 ? 0 : v;
    }

    /// <summary>
    /// Armor including cover. Cover only ever helps against Ballistic (bullets) — a shell
    /// landing in your crater does not care that you are prone.
    /// </summary>
    public static int Armor(SimState s, GameData d, Entity e, int armorClass)
    {
        EntityDef def = d.Def(e.DefId);
        int v = def.Armor[armorClass] + Mods(s, e).GetStat(e.DefId, StatSlot.Armor(armorClass));

        if (armorClass == (int)ArmorClass.Ballistic && def.IsPersonnel)
        {
            CombatState? c = e.Combat;
            if (c != null)
            {
                if (c.SuppState == SuppressionState.Pinned) v += SimConstants.PINNED_BALLISTIC_ARMOR;
                else if (c.SuppState == SuppressionState.Suppressed) v += SimConstants.SUPPRESSED_BALLISTIC_ARMOR;

                if (c.DigState == DigState.DugIn) v += SimConstants.DUGIN_BALLISTIC_ARMOR;
            }
            if (OnCoverTile(s, e)) v += SimConstants.COVER_LIGHT_BALLISTIC_ARMOR;
        }
        return v < 0 ? 0 : v;
    }

    public static bool OnCoverTile(SimState s, Entity e)
    {
        return s.Map.HasFlag(e.Pos.TileX, e.Pos.TileY, TileFlag.CoverLight);
    }

    public static Fix64 Range(SimState s, GameData d, Entity e)
    {
        EntityDef def = d.Def(e.DefId);
        if (def.Weapon == null) return Fix64.Zero;
        Fix64 v = def.Weapon.Range + Fix64.FromInt(Mods(s, e).GetStat(e.DefId, StatSlot.Range));
        return v < Fix64.Zero ? Fix64.Zero : v;
    }

    public static Fix64 MinRange(SimState s, GameData d, Entity e)
    {
        EntityDef def = d.Def(e.DefId);
        if (def.Weapon == null) return Fix64.Zero;
        Fix64 v = def.Weapon.MinRange + Fix64.FromInt(Mods(s, e).GetStat(e.DefId, StatSlot.MinRange));
        return v < Fix64.Zero ? Fix64.Zero : v;
    }

    public static int Los(SimState s, GameData d, Entity e)
    {
        int v = d.Def(e.DefId).Los + Mods(s, e).GetStat(e.DefId, StatSlot.Los);
        if (v < 1) v = 1;
        if (v > SimConstants.MAX_LOS_RADIUS) v = SimConstants.MAX_LOS_RADIUS;
        return v;
    }

    public static int Accuracy(SimState s, GameData d, Entity e)
    {
        EntityDef def = d.Def(e.DefId);
        int baseAcc = def.Weapon != null ? def.Weapon.Accuracy : 100;
        int v = baseAcc + Mods(s, e).GetStat(e.DefId, StatSlot.Accuracy);
        return SimMath.Clamp(v, 0, 100);
    }

    /// <summary>
    /// Attack cooldown in ticks, after tech modifiers and suppression. Suppression multiplies
    /// here (and only here) so every weapon path inherits it automatically.
    /// </summary>
    public static int CooldownTicks(SimState s, GameData d, Entity e)
    {
        EntityDef def = d.Def(e.DefId);
        if (def.Weapon == null) return 0;
        int v = def.Weapon.CooldownTicks + Mods(s, e).GetStat(e.DefId, StatSlot.CooldownTicks);
        if (v < 1) v = 1;

        CombatState? c = e.Combat;
        if (c != null && def.IsPersonnel)
        {
            if (c.SuppState == SuppressionState.Pinned)
                v = v * SimConstants.PINNED_COOLDOWN_NUM / SimConstants.PINNED_COOLDOWN_DEN;
            else if (c.SuppState == SuppressionState.Suppressed)
                v = v * SimConstants.SUPPRESSED_COOLDOWN_NUM / SimConstants.SUPPRESSED_COOLDOWN_DEN;
        }

        // Officer aura: +10% rate of fire (a 10/11 cooldown), nearest officer only.
        if (def.IsPersonnel && OfficerAura.IsUnderAura(s, d, e)) v = v * 10 / 11;

        if (v < 1) v = 1;
        return v;
    }

    // ------------------------------------------------------------- movement ---

    /// <summary>
    /// Tiles per tick, after tech multipliers and suppression state. Terrain (wire, trench,
    /// mud, craters) is applied by MovementSystem at the tile the unit is standing on.
    /// </summary>
    public static Fix64 SpeedPerTick(SimState s, GameData d, Entity e)
    {
        EntityDef def = d.Def(e.DefId);
        Fix64 v = def.SpeedPerTick * Mods(s, e).GetRate(e.DefId, RateSlot.Speed);

        CombatState? c = e.Combat;
        if (c != null && def.IsPersonnel)
        {
            if (c.ChargeTicksLeft > 0)
            {
                // Whistle Charge: suppression is ignored and the unit is faster.
                v = Fix64.MulDiv(v, SimConstants.WHISTLE_CHARGE_SPEED_NUM, SimConstants.WHISTLE_CHARGE_SPEED_DEN);
            }
            else if (c.SuppState == SuppressionState.Pinned)
            {
                v = Fix64.MulDiv(v, SimConstants.PINNED_SPEED_NUM, SimConstants.PINNED_SPEED_DEN);
            }
            else if (c.SuppState == SuppressionState.Suppressed)
            {
                v = Fix64.MulDiv(v, SimConstants.SUPPRESSED_SPEED_NUM, SimConstants.SUPPRESSED_SPEED_DEN);
            }

            if (c.DigState == DigState.DugIn || c.DigState == DigState.Digging || c.DigState == DigState.Undigging)
                v = Fix64.Zero;
        }

        if (c != null && (c.DeployState == DeployState.Deployed || c.DeployState == DeployState.Deploying
                          || c.DeployState == DeployState.Packing))
            v = Fix64.Zero;

        return v;
    }

    // --------------------------------------------------------------- economy ---

    public static Fix64 GatherRatePerTick(SimState s, GameData d, Entity e)
        => d.Def(e.DefId).GatherRatePerTick * Mods(s, e).GetRate(e.DefId, RateSlot.WorkRate);

    public static Fix64 BuildRatePerTick(SimState s, GameData d, Entity e)
        => d.Def(e.DefId).BuildRatePerTick * Mods(s, e).GetRate(e.DefId, RateSlot.BuildSpeed);

    public static int TrainTicks(SimState s, GameData d, int producerPlayer, int defId)
    {
        int baseTicks = d.Def(defId).TrainTicks;
        Fix64 mul = s.Players[producerPlayer].Mods.GetRate(defId, RateSlot.TrainSpeed);
        if (mul.Raw == 0) return baseTicks;
        // A higher multiplier means faster, so it divides the duration.
        Fix64 t = Fix64.DivSafe(Fix64.FromInt(baseTicks), mul, Fix64.FromInt(baseTicks));
        int r = t.RoundToInt();
        return r < 1 ? 1 : r;
    }

    public static int ResearchTicks(SimState s, GameData d, int player, TechDef tech)
    {
        Fix64 mul = Fix64.One;
        if (tech.BuildingDefId >= 0) mul = s.Players[player].Mods.GetRate(tech.BuildingDefId, RateSlot.ResearchSpeed);
        if (mul.Raw == 0) return tech.ResearchTicks;
        Fix64 t = Fix64.DivSafe(Fix64.FromInt(tech.ResearchTicks), mul, Fix64.FromInt(tech.ResearchTicks));
        int r = t.RoundToInt();
        return r < 1 ? 1 : r;
    }

    /// <summary>Cost after faction/tech cost multipliers, floored (never creates resources).</summary>
    public static void Cost(SimState s, GameData d, int player, int defId, int[] into)
    {
        int[] baseCost = d.Def(defId).Cost;
        Fix64 mul = s.Players[player].Mods.GetRate(defId, RateSlot.CostMultiplier);
        for (int i = 0; i < SimConstants.RES_COUNT; i++)
        {
            if (mul == Fix64.One) { into[i] = baseCost[i]; continue; }
            Fix64 v = Fix64.FromInt(baseCost[i]) * mul;
            int c = v.FloorToInt();
            into[i] = c < 0 ? 0 : c;
        }
    }
}
