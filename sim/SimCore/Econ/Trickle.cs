namespace Entrenched.Sim;

/// <summary>
/// Fractional income accrual (M5 pitfall 1). ALL per-tick fractional income goes through here:
/// a fixed-point accumulator that is credited by FLOOR, never rounded, so no amount of
/// bookkeeping can conjure a resource out of rounding.
/// </summary>
public static class Trickle
{
    public static void Accrue(ref Fix64 accumulator, Fix64 perTick, ref int stock)
    {
        accumulator += perTick;
        int whole = accumulator.FloorToInt();
        if (whole <= 0) return;
        accumulator -= Fix64.FromInt(whole);
        stock += whole;
    }

    /// <summary>Credits a player's stockpile and the cumulative gathered tally in one place.</summary>
    public static void AccrueToPlayer(Player p, int resource, Fix64 perTick)
    {
        Fix64 acc = p.Trickle[resource];
        int stock = p.Stock[resource];
        int before = stock;
        Accrue(ref acc, perTick, ref stock);
        p.Trickle[resource] = acc;
        p.Stock[resource] = stock;
        p.TotalGathered[resource] += stock - before;
    }
}
