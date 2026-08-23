namespace Entrenched.Sim;

/// <summary>
/// Suppression (M4-T4, DESIGN 8.3) — new mechanic #1.
///
/// The design function: frontal infantry mass walking into an MG arc STALLS, but pinned units
/// are hard to finish (prone armor). Suppression stops attacks without deleting armies, which
/// forces the attacker into one of six readable counterplays: flank the arc, mortar/artillery,
/// tanks, Officer charge, smoke, or craters.
///
/// Gains are multiplicative with a floor of +1 if any source applied at all.
/// </summary>
public static class Suppression
{
    /// <summary>
    /// Applies a suppression pulse to every personnel unit within <paramref name="radius"/>.
    /// <paramref name="sourcePos"/> is recorded as a POSITION, never an entity reference:
    /// the suppressor may die, but where the fire came from is still a place to crawl away from.
    /// </summary>
    public static void ApplyPulse(SimState s, GameData d, FixVec2 center, Fix64 radius, int amount, FixVec2 sourcePos)
        => ApplyPulse(s, d, center, radius, amount, sourcePos, -1);

    /// <summary>
    /// <paramref name="hostileToPlayer"/> restricts the pulse to that player's ENEMIES. Used by
    /// the sniper morale ping, which rattles the dead man's comrades and nobody else.
    /// </summary>
    public static void ApplyPulse(SimState s, GameData d, FixVec2 center, Fix64 radius, int amount,
                                  FixVec2 sourcePos, int hostileToPlayer)
    {
        if (amount <= 0) return;
        Fix64 radiusSq = radius * radius;
        int r = radius.CeilToInt();
        int cx = center.TileX;
        int cy = center.TileY;

        for (int y = cy - r; y <= cy + r; y++)
        {
            for (int x = cx - r; x <= cx + r; x++)
            {
                for (int slot = s.Spatial.Head(x, y); slot >= 0; slot = s.Spatial.NextInBucket[slot])
                {
                    Entity? e = s.Entities[slot];
                    if (e == null || !e.IsAlive) continue;
                    if (FixVec2.DistanceSquared(e.Pos, center) > radiusSq) continue;
                    if (hostileToPlayer >= 0 && !s.IsEnemy(hostileToPlayer, e.PlayerId)) continue;
                    Add(s, d, e, amount, sourcePos);
                }
            }
        }
    }

    /// <summary>Applies a pulse to a single unit, after every multiplier.</summary>
    public static void Add(SimState s, GameData d, Entity e, int amount, FixVec2 sourcePos)
    {
        if (amount <= 0) return;
        EntityDef def = d.Def(e.DefId);
        if (!def.IsPersonnel) return;
        if ((def.Flags & DefFlag.SuppressionImmune) != 0) return;

        CombatState? c = e.Combat;
        if (c == null) return;

        // Whistle Charge: a hard immunity window, the trench-assault button.
        if (c.ChargeTicksLeft > 0) return;

        int num = 1, den = 1;

        // In a trench or dug in: half.
        if (c.DigState == DigState.DugIn || !e.GarrisonedIn.IsNone) den *= 2;
        // Light cover (craters, foxholes): three quarters.
        if (EffStats.OnCoverTile(s, e)) { num *= 3; den *= 4; }
        // Veteran tier and above: three quarters.
        if (def.Tier >= 2) { num *= 3; den *= 4; }
        // Doctrine flag (Stormtrooper): half.
        if ((def.Flags & DefFlag.SuppressionResistant) != 0) den *= 2;
        // Officer aura: half. Nearest officer only — auras never stack.
        if (OfficerAura.IsUnderAura(s, d, e)) den *= 2;

        int applied = amount * num / den;
        if (applied < 1) applied = 1;   // any source always does something

        int before = c.Suppression;
        c.Suppression = SimMath.Min(SimConstants.SUPP_MAX, c.Suppression + applied);
        c.LastSuppressedTick = s.Tick;
        c.LastSuppressorPos = sourcePos;

        if (before != c.Suppression) UpdateState(s, e, c);
    }

    /// <summary>
    /// Hysteresis bands. Without them units flicker at the threshold and the micro feels random
    /// (M4 pitfall 6): enter Suppressed at 50 / leave below 40; enter Pinned at 90 / leave below 75.
    /// </summary>
    public static void UpdateState(SimState s, Entity e, CombatState c)
    {
        SuppressionState before = c.SuppState;

        switch (c.SuppState)
        {
            case SuppressionState.Calm:
                if (c.Suppression >= SimConstants.SUPP_ENTER_PINNED) c.SuppState = SuppressionState.Pinned;
                else if (c.Suppression >= SimConstants.SUPP_ENTER_SUPPRESSED) c.SuppState = SuppressionState.Suppressed;
                break;
            case SuppressionState.Suppressed:
                if (c.Suppression >= SimConstants.SUPP_ENTER_PINNED) c.SuppState = SuppressionState.Pinned;
                else if (c.Suppression < SimConstants.SUPP_EXIT_SUPPRESSED) c.SuppState = SuppressionState.Calm;
                break;
            case SuppressionState.Pinned:
                if (c.Suppression < SimConstants.SUPP_EXIT_PINNED)
                {
                    c.SuppState = c.Suppression >= SimConstants.SUPP_EXIT_SUPPRESSED
                                ? SuppressionState.Suppressed
                                : SuppressionState.Calm;
                }
                break;
        }

        if (before != c.SuppState)
            s.Events.Emit(SimEventKind.SuppressionStateChanged, e.Pos, e.Id.Slot, (int)c.SuppState, c.Suppression);
    }

    /// <summary>Decay pass, run by StatusSystem: -8/s normally, doubled in cover or an officer's aura.</summary>
    public static void Decay(SimState s, GameData d, Entity e, CombatState c)
    {
        if (c.Suppression <= 0) return;
        if (s.Tick - c.LastSuppressedTick <= SimConstants.SUPP_DECAY_DELAY_TICKS) return;
        if (s.Tick % SimConstants.SUPP_DECAY_PERIOD_TICKS != 0) return;

        int amount = SimConstants.SUPP_DECAY_AMOUNT;
        bool sheltered = c.DigState == DigState.DugIn || !e.GarrisonedIn.IsNone
                         || EffStats.OnCoverTile(s, e) || OfficerAura.IsUnderAura(s, d, e);
        if (sheltered) amount *= 2;

        c.Suppression -= amount;
        if (c.Suppression < 0) c.Suppression = 0;
        UpdateState(s, e, c);
    }
}
