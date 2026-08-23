namespace Entrenched.Sim;

/// <summary>
/// Scouting (M7-T5). The AI knows what it has SEEN and nothing else, so a scout is not
/// decoration — it is the only sensor the strategy layer has.
/// </summary>
public static class AiScouting
{
    public static void Think(SimState s, GameData d, AiPlayerState ai, Player p)
    {
        if (ai.ScoutWaypoints.Count == 0) BuildWaypoints(s, d, ai, p);

        Entity scout;
        if (!s.TryGetAlive(ai.Scout, out scout))
        {
            int replacement = FindScout(s, d, p.Index);
            if (replacement < 0) return;
            ai.Scout = s.Entities[replacement]!.Id;
            ai.ScoutWaypointIndex = 0;
            scout = s.Entities[replacement]!;
        }

        if (scout.Move != null && scout.Move.Kind != MoveKind.None) return;
        if (ai.ScoutWaypoints.Count == 0) return;

        FixVec2 target = ai.ScoutWaypoints[ai.ScoutWaypointIndex % ai.ScoutWaypoints.Count];
        ai.ScoutWaypointIndex = (ai.ScoutWaypointIndex + 1) % ai.ScoutWaypoints.Count;

        MoveCommand cmd = new MoveCommand();
        cmd.Units = new EntityId[] { scout.Id };
        cmd.Target = target;
        cmd.Kind = MoveOrderKind.Move;
        AiSystem.Submit(s, cmd, p.Index);
    }

    private static int FindScout(SimState s, GameData d, int playerIndex)
    {
        int best = -1;
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.PlayerId != playerIndex) continue;
            EntityDef def = d.Def(e.DefId);
            if (def.Role != UnitRole.Cavalry && def.Role != UnitRole.ArmoredCar) continue;
            if (best < 0 || slot < best) best = slot;
        }
        return best;
    }

    /// <summary>
    /// A ring around home, then the Rail Junctions, then the map corners: enough to find the
    /// enemy and the contested middle without a bespoke map-analysis pass.
    /// </summary>
    private static void BuildWaypoints(SimState s, GameData d, AiPlayerState ai, Player p)
    {
        ai.ScoutWaypoints.Clear();
        FixVec2 home = AiSystem.HomePosition(s, d, p.Index);
        MapGrid map = s.Map;

        int radius = SimMath.Min(map.W, map.H) / 5;
        for (int i = 0; i < 8; i++)
        {
            int x = SimMath.Clamp(home.TileX + MapGrid.NeighborDx[i] * radius, 2, map.W - 3);
            int y = SimMath.Clamp(home.TileY + MapGrid.NeighborDy[i] * radius, 2, map.H - 3);
            ai.ScoutWaypoints.Add(FixVec2.TileCenter(x, y));
        }

        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive || e.Capture == null) continue;
            ai.ScoutWaypoints.Add(e.Pos);
        }

        ai.ScoutWaypoints.Add(FixVec2.TileCenter(map.W / 2, map.H / 2));
        ai.ScoutWaypoints.Add(FixVec2.TileCenter(map.W - 6, map.H - 6));
        ai.ScoutWaypoints.Add(FixVec2.TileCenter(5, map.H - 6));
        ai.ScoutWaypoints.Add(FixVec2.TileCenter(map.W - 6, 5));
        ai.ScoutWaypoints.Add(FixVec2.TileCenter(5, 5));

        // Staging points for the military manager: the midpoint toward each map edge.
        ai.StagingPoints.Clear();
        ai.StagingPoints.Add(FixVec2.Lerp(home, FixVec2.TileCenter(map.W / 2, map.H / 2), Fix64.Half));
    }
}
