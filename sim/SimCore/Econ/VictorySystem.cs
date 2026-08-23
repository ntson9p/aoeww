namespace Entrenched.Sim;

/// <summary>
/// The three victory conditions (M5-T7, DESIGN 10).
///
/// Conquest: no HQ, no military production and no military units left.
/// Monument: build it, survive a 300 s countdown; losing the Monument cancels it.
/// Supply Control: a team holding more than half the Rail Junctions runs a 450 s countdown;
/// losing the majority RESETS it (decided and logged — reset reads more clearly than pause).
/// </summary>
public static class VictorySystem
{
    public static void Run(SimState s, GameData d)
    {
        if (s.Victory.Decided) return;

        UpdateMonuments(s, d);
        UpdateSupplyControl(s, d);

        if (s.Tick % SimConstants.VICTORY_CHECK_PERIOD_TICKS != 0) return;
        UpdateConquest(s, d);
    }

    // ------------------------------------------------------------- conquest ---

    private static void UpdateConquest(SimState s, GameData d)
    {
        int playerCount = s.Config.PlayerCount;
        if (playerCount <= 0) return;

        for (int p = 0; p < playerCount; p++)
        {
            Player pl = s.Players[p];
            pl.HqCount = 0;
            pl.MilitaryProductionCount = 0;
            pl.MilitaryUnitCount = 0;
        }

        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive) continue;
            if (e.PlayerId < 0 || e.PlayerId >= playerCount) continue;

            EntityDef def = d.Def(e.DefId);
            Player pl = s.Players[e.PlayerId];

            if (def.Kind == EntityKind.Building)
            {
                if (e.Building != null && !e.Building.Complete) continue;
                if (def.Role == UnitRole.Hq) pl.HqCount++;
                else if (def.Build != null && def.Build.TrainDefIds.Count > 0 && ProducesMilitary(d, def))
                    pl.MilitaryProductionCount++;
            }
            else if (def.Kind == EntityKind.Unit && def.IsMilitary)
            {
                pl.MilitaryUnitCount++;
            }
        }

        for (int p = 0; p < playerCount; p++)
        {
            Player pl = s.Players[p];
            if (!pl.Alive) continue;
            if (pl.Resigned || pl.Dropped
                || (s.Config.VictoryConquest && pl.HqCount == 0 && pl.MilitaryProductionCount == 0 && pl.MilitaryUnitCount == 0))
            {
                pl.Alive = false;
                s.Victory.DefeatedPlayers.Add(p);
                s.Events.Emit(SimEventKind.Defeat, FixVec2.Zero, p, 0, 0);
            }
        }

        // Last team standing wins.
        int survivingTeam = -1;
        bool multipleTeams = false;
        for (int p = 0; p < playerCount; p++)
        {
            if (!s.Players[p].Alive) continue;
            int team = s.Players[p].Team;
            if (survivingTeam < 0) survivingTeam = team;
            else if (team != survivingTeam) { multipleTeams = true; break; }
        }

        if (!multipleTeams && survivingTeam >= 0) Decide(s, survivingTeam, VictoryKind.Conquest);
    }

    private static bool ProducesMilitary(GameData d, EntityDef building)
    {
        if (building.Build == null) return false;
        for (int i = 0; i < building.Build.TrainDefIds.Count; i++)
        {
            int id = building.Build.TrainDefIds[i];
            if (d.IsValidDef(id) && d.Def(id).IsMilitary) return true;
        }
        return false;
    }

    // ------------------------------------------------------------- monument ---

    private static void UpdateMonuments(SimState s, GameData d)
    {
        if (!s.Config.VictoryMonument) return;

        int playerCount = s.Config.PlayerCount;
        for (int p = 0; p < playerCount; p++)
        {
            if (p >= s.Victory.MonumentCountdown.Length) break;
            if (s.Victory.MonumentCountdown[p] <= 0) continue;

            if (!HasCompleteMonument(s, d, p))
            {
                s.Victory.MonumentCountdown[p] = 0;    // destroyed: the countdown is cancelled
                continue;
            }

            s.Victory.MonumentCountdown[p]--;
            if (s.Victory.MonumentCountdown[p] <= 0) Decide(s, s.Players[p].Team, VictoryKind.Monument);
        }
    }

    private static bool HasCompleteMonument(SimState s, GameData d, int playerIndex)
    {
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive) continue;
            if (e.PlayerId != playerIndex) continue;
            if (d.Def(e.DefId).Role != UnitRole.Monument) continue;
            if (e.Building != null && !e.Building.Complete) continue;
            return true;
        }
        return false;
    }

    // ------------------------------------------------------- supply control ---

    private static void UpdateSupplyControl(SimState s, GameData d)
    {
        if (!s.Config.VictorySupplyControl) return;
        if (s.Victory.SupplyCountdown.Length == 0) return;

        int totalJunctions = 0;
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.Capture == null) continue;
            totalJunctions++;
        }
        if (totalJunctions == 0) return;

        for (int team = 0; team < s.Victory.SupplyCountdown.Length; team++)
        {
            int held = 0;
            for (int p = 0; p < s.Config.PlayerCount; p++)
                if (s.Players[p].Team == team) held += s.Players[p].JunctionsHeld;

            bool majority = held * 2 > totalJunctions;
            if (!majority)
            {
                // Decision (logged): losing the majority RESETS the countdown rather than pausing it.
                s.Victory.SupplyCountdown[team] = -1;
                continue;
            }

            if (s.Victory.SupplyCountdown[team] < 0)
                s.Victory.SupplyCountdown[team] = SimConstants.SUPPLY_CONTROL_COUNTDOWN_TICKS;

            s.Victory.SupplyCountdown[team]--;
            if (s.Victory.SupplyCountdown[team] <= 0) Decide(s, team, VictoryKind.SupplyControl);
        }
    }

    // --------------------------------------------------------------- decide ---

    public static void Decide(SimState s, int team, VictoryKind kind)
    {
        if (s.Victory.Decided) return;
        s.Victory.Decided = true;
        s.Victory.WinningTeam = team;
        s.Victory.Kind = kind;
        s.Events.Emit(SimEventKind.Victory, FixVec2.Zero, team, (int)kind, 0);
    }
}
