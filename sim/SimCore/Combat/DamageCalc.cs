namespace Entrenched.Sim;

/// <summary>
/// AoE2's damage formula, unchanged (DESIGN 8.2): damage counts an armor class only if it
/// appears in BOTH the attacker's attack table and the defender's armor table; per-class
/// contributions are <c>max(0, attack - armor)</c>; the total is floored at 1.
///
/// Everything here is integer arithmetic. Percentage modifiers are num/den integer ops with an
/// explicit floor — HP and damage are never multiplied by a fixed-point value.
/// </summary>
public static class DamageCalc
{
    /// <summary>Snapshots an attacker's effective attack table (used when a projectile is spawned).</summary>
    public static void SnapshotAttacks(SimState s, GameData d, Entity attacker, int[] into)
    {
        for (int c = 0; c < ArmorClasses.Count; c++) into[c] = EffStats.Attack(s, d, attacker, c);
    }

    /// <summary>
    /// Applies the formula for an already-snapshotted attack table.
    /// <paramref name="elevationDelta"/> is attackerElevation - defenderElevation.
    /// </summary>
    public static int Damage(SimState s, GameData d, int[] attacks, Entity defender, int elevationDelta)
    {
        EntityDef def = d.Def(defender.DefId);
        int total = 0;

        for (int c = 0; c < ArmorClasses.Count; c++)
        {
            int atk = attacks[c];
            if (atk <= 0) continue;
            if (!def.HasArmorClass[c]) continue;
            int arm = EffStats.Armor(s, d, defender, c);
            int contribution = atk - arm;
            if (contribution > 0) total += contribution;
        }

        if (elevationDelta > 0)
            total = total * SimConstants.ELEVATION_UP_NUM / SimConstants.ELEVATION_UP_DEN;
        else if (elevationDelta < 0)
            total = total * SimConstants.ELEVATION_DOWN_NUM / SimConstants.ELEVATION_DOWN_DEN;

        return total < SimConstants.MIN_DAMAGE ? SimConstants.MIN_DAMAGE : total;
    }

    /// <summary>True when the attack table carries a Fortification bonus (grenades, satchels).</summary>
    public static bool HasFortificationBonus(int[] attacks)
        => attacks[(int)ArmorClass.Fortification] > 0;

    /// <summary>
    /// The single place HP is reduced. Returns the damage actually applied. Kill bookkeeping is
    /// DeathSystem's job — this only writes HP and emits the presentation event.
    /// </summary>
    public static int ApplyDamage(SimState s, GameData d, Entity defender, int amount, int attackerPlayer)
    {
        if (amount <= 0) return 0;
        if (!defender.IsAlive) return 0;

        int before = defender.Hp;
        defender.Hp -= amount;
        int applied = before - (defender.Hp < 0 ? 0 : defender.Hp);

        s.Events.Emit(SimEventKind.Impact, defender.Pos, defender.Id.Slot, amount, attackerPlayer);

        if (defender.Hp <= 0)
        {
            defender.Hp = 0;
            defender.PendingDestroy = true;
            if (attackerPlayer >= 0 && attackerPlayer < s.Players.Length) s.Players[attackerPlayer].UnitsKilled++;
        }
        else if (d.Def(defender.DefId).Kind == EntityKind.Building || !d.Def(defender.DefId).IsMilitary)
        {
            // Alert material: buildings and workers only. Every rifle round would drown the channel.
            s.Events.Emit(SimEventKind.UnderAttack, defender.Pos, defender.PlayerId, defender.DefId, 0);
        }
        return applied;
    }

    public static int ElevationDelta(MapGrid map, FixVec2 from, FixVec2 to)
    {
        int a = map.ElevationAt(from.TileX, from.TileY);
        int b = map.ElevationAt(to.TileX, to.TileY);
        return a - b;
    }
}
