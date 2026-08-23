namespace Entrenched.Sim;

/// <summary>
/// Builds the tick-0 state from <see cref="MatchConfig"/> + <see cref="GameData"/>.
///
/// Everything it does is a pure function of (data, config), which is what lets two machines
/// construct byte-identical starting states from a 40-byte lobby message.
/// </summary>
public static class MatchInitializer
{
    public static SimState Build(GameData data, MatchConfig cfg)
    {
        SimState s = new SimState();
        s.Config = cfg.Clone();
        s.Tick = 0;
        s.Rng = new SimRng(cfg.Seed, 1);
        s.NextSpawnId = 1;

        int playerCount = SimMath.Max(1, cfg.PlayerCount);

        // Players plus one Gaia slot at index playerCount (neutral nodes and junctions live there).
        s.Players = new Player[playerCount + 1];
        for (int i = 0; i <= playerCount; i++)
        {
            Player p = new Player();
            p.Index = i;
            p.Mods = new PlayerModifiers(data.DefCount, data.TechCount);
            p.AllocateVision(cfg.MapWidth * cfg.MapHeight);

            if (i < playerCount)
            {
                PlayerSetup setup = cfg.Players[i];
                p.FactionId = setup.FactionId;
                p.Team = setup.Team;
                p.IsAi = setup.IsAi;
                p.AiDifficulty = setup.AiDifficulty;
                p.Phase = SimMath.Clamp(cfg.StartingPhase, 1, 4);
                for (int r = 0; r < SimConstants.RES_COUNT; r++)
                    p.Stock[r] = r < cfg.StartingStock.Length ? cfg.StartingStock[r] : 0;
                p.Alive = true;
            }
            else
            {
                p.Team = int.MinValue;   // Gaia is nobody's ally and nobody's enemy
                p.Alive = false;
                p.Phase = 4;
            }
            s.Players[i] = p;
        }

        // Victory bookkeeping arrays sized before anything can complete a Monument.
        s.Victory.MonumentCountdown = new int[playerCount];
        int maxTeam = 0;
        for (int i = 0; i < playerCount; i++) maxTeam = SimMath.Max(maxTeam, cfg.Players[i].Team);
        s.Victory.SupplyCountdown = new int[maxTeam + 1];
        for (int i = 0; i < s.Victory.SupplyCountdown.Length; i++) s.Victory.SupplyCountdown[i] = -1;

        // Map.
        FixVec2[] starts;
        if (cfg.MapScriptId >= 0)
        {
            MapGen.Result gen = MapGen.Generate(s, data, s.Config);
            starts = gen.StartPositions;
            if (!gen.Ok) SimDebug.Log("map generation: " + gen.Error);
        }
        else
        {
            s.Map.Allocate(cfg.MapWidth, cfg.MapHeight);
            starts = new FixVec2[playerCount];
            for (int i = 0; i < playerCount; i++)
            {
                // Blank test map: spread starts along the same square ring the generator uses.
                int radius = SimMath.Max(4, SimMath.Min(cfg.MapWidth, cfg.MapHeight) / 3);
                int perimeter = 8 * radius;
                int pp = (int)((long)i * perimeter / playerCount);
                int lx, ly;
                if (pp < 2 * radius) { lx = -radius + pp; ly = -radius; }
                else if (pp < 4 * radius) { lx = radius; ly = -radius + (pp - 2 * radius); }
                else if (pp < 6 * radius) { lx = radius - (pp - 4 * radius); ly = radius; }
                else { lx = -radius; ly = radius - (pp - 6 * radius); }
                int x = SimMath.Clamp(cfg.MapWidth / 2 + lx, 2, cfg.MapWidth - 3);
                int y = SimMath.Clamp(cfg.MapHeight / 2 + ly, 2, cfg.MapHeight - 3);
                starts[i] = FixVec2.TileCenter(x, y);
            }
        }

        // Faction bonuses and tech-tree prunes, before anything is spawned.
        for (int i = 0; i < playerCount; i++)
        {
            int factionId = s.Players[i].FactionId;
            if (factionId >= 0 && factionId < data.Factions.Length)
                TechEffects.ApplyFaction(s, data, i, data.Factions[factionId]);
        }

        // Starting forces.
        for (int i = 0; i < playerCount && i < starts.Length; i++)
            SpawnStartingForce(s, data, i, starts[i]);

        // AI brains.
        s.AiStates = new AiPlayerState[playerCount];
        for (int i = 0; i < playerCount; i++)
        {
            AiPlayerState ai = new AiPlayerState();
            ai.PlayerId = i;
            ai.Active = s.Players[i].IsAi;
            ai.AllocateThreatMap(s.Map.W, s.Map.H);
            s.AiStates[i] = ai;
        }

        // Recompute population headroom and stamp initial vision so nobody starts blind.
        for (int i = 0; i < playerCount; i++)
        {
            s.Players[i].PopCap = SimMath.Min(s.Players[i].PopProvided, cfg.PopCap);
            VisionSystem.StampPlayer(s, data, i);
        }

        s.Spatial.Rebuild(s);
        return s;
    }

    /// <summary>
    /// AoE2's opening: a Town Centre, three villagers and a scout. Here: an HQ, three Laborers
    /// and a Cavalry Scout. Missing defs are skipped silently so a minimal test roster still works.
    /// </summary>
    private static void SpawnStartingForce(SimState s, GameData d, int playerIndex, FixVec2 start)
    {
        if (s.Config.IsScenario) return;   // a scenario places its own forces

        int hqDef = d.DefForRole(UnitRole.Hq);
        if (hqDef >= 0)
        {
            EntityDef def = d.Def(hqDef);
            int w = def.Build != null ? def.Build.FootprintW : 1;
            int h = def.Build != null ? def.Build.FootprintH : 1;
            int ox = SimMath.Clamp(start.TileX - w / 2, 1, s.Map.W - w - 1);
            int oy = SimMath.Clamp(start.TileY - h / 2, 1, s.Map.H - h - 1);
            EntitySetup.SpawnBuilding(s, d, hqDef, playerIndex, ox, oy, false, 0);
        }

        int laborerDef = d.DefForRole(UnitRole.Laborer);
        if (laborerDef >= 0)
        {
            EntityDef def = d.Def(laborerDef);
            for (int i = 0; i < 3; i++)
            {
                int dx = MapGrid.NeighborDx[i * 2] * 3;
                int dy = MapGrid.NeighborDy[i * 2] * 3;
                int x = SimMath.Clamp(start.TileX + dx, 1, s.Map.W - 2);
                int y = SimMath.Clamp(start.TileY + dy, 1, s.Map.H - 2);
                EntityId id = s.SpawnEntity(laborerDef, playerIndex, FixVec2.TileCenter(x, y));
                if (id.IsNone) break;
                EntitySetup.InitializeUnit(s, d, s.Entities[id.Slot]!, def);
                s.Players[playerIndex].PopUsed += def.PopCost;
            }
        }

        int scoutDef = d.DefForRole(UnitRole.Cavalry);
        if (scoutDef >= 0)
        {
            EntityDef def = d.Def(scoutDef);
            int x = SimMath.Clamp(start.TileX + 4, 1, s.Map.W - 2);
            int y = SimMath.Clamp(start.TileY + 4, 1, s.Map.H - 2);
            EntityId id = s.SpawnEntity(scoutDef, playerIndex, FixVec2.TileCenter(x, y));
            if (!id.IsNone)
            {
                EntitySetup.InitializeUnit(s, d, s.Entities[id.Slot]!, def);
                s.Players[playerIndex].PopUsed += def.PopCost;
            }
        }
    }
}
