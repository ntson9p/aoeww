namespace Entrenched.Sim;

/// <summary>
/// Supply Exchange (M5-T6). AoE2's market math verbatim (verified in research/03): 100-unit
/// lots, a 30% fee that halves with Logistics Guilds, and a global price that drifts by 2 Steel
/// per lot traded and is clamped to [20, 9999]. Integer arithmetic only.
/// </summary>
public static class MarketMath
{
    /// <summary>Steel received for selling one 100-lot of <paramref name="resource"/>.</summary>
    public static int SellPrice(SimState s, int playerIndex, int resource)
    {
        int fee = FeePercent(s, playerIndex);
        int price = s.Market.Price[resource];
        return price * (100 - fee) / 100;
    }

    /// <summary>Steel required to buy one 100-lot of <paramref name="resource"/>.</summary>
    public static int BuyPrice(SimState s, int playerIndex, int resource)
    {
        int fee = FeePercent(s, playerIndex);
        int price = s.Market.Price[resource];
        return price * (100 + fee) / 100;
    }

    private static int FeePercent(SimState s, int playerIndex)
        => s.Players[playerIndex].Mods.HasFlag(PlayerFlag.LogisticsGuilds)
            ? SimConstants.MARKET_FEE_PCT_WITH_GUILDS
            : SimConstants.MARKET_FEE_PCT;

    /// <summary>Executes one lot. Returns false (changing nothing) when the trade is not legal.</summary>
    public static bool Trade(SimState s, int playerIndex, int resource, bool buy)
    {
        if (resource < 0 || resource >= SimConstants.RES_COUNT) return false;
        if (resource == SimConstants.RES_STEEL) return false;      // Steel is the currency

        Player p = s.Players[playerIndex];

        if (buy)
        {
            int cost = BuyPrice(s, playerIndex, resource);
            if (p.Stock[SimConstants.RES_STEEL] < cost) return false;
            p.Stock[SimConstants.RES_STEEL] -= cost;
            p.Stock[resource] += SimConstants.MARKET_LOT;
            Drift(s, resource, +SimConstants.MARKET_PRICE_DRIFT);
        }
        else
        {
            if (p.Stock[resource] < SimConstants.MARKET_LOT) return false;
            int gain = SellPrice(s, playerIndex, resource);
            p.Stock[resource] -= SimConstants.MARKET_LOT;
            p.Stock[SimConstants.RES_STEEL] += gain;
            Drift(s, resource, -SimConstants.MARKET_PRICE_DRIFT);
        }
        return true;
    }

    private static void Drift(SimState s, int resource, int delta)
    {
        int price = s.Market.Price[resource] + delta;
        s.Market.Price[resource] = SimMath.Clamp(price, SimConstants.MARKET_PRICE_MIN, SimConstants.MARKET_PRICE_MAX);
    }
}
