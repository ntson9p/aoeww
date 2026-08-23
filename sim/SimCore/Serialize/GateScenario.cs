using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// The determinism gate scenario (M2-T9, extended by M3-T9/M4/M5 fuzz).
///
/// A 64x64 blank map, 4 players, 50 blobs each, driven for 3,000 ticks by a script whose
/// randomness comes from its OWN <see cref="SimRng"/> instance — script randomness must never
/// touch the sim's stream, or the scenario would be measuring itself instead of the sim.
///
/// The roster is embedded rather than loaded from <c>data/</c> on purpose: the gate must be able
/// to fail for exactly one reason (the sim diverged), never because content changed.
/// </summary>
public static class GateScenario
{
    public const int DEFAULT_TICKS = 3000;
    public const int MAP_SIZE = 64;
    public const int PLAYERS = 4;
    public const int BLOBS_PER_PLAYER = 50;

    /// <summary>
    /// Minimal, frozen content. Changing ANY number here changes the golden hash, so treat it
    /// as a versioned artifact: edit it only with a deliberate golden-hash update in the same commit.
    /// </summary>
    public const string RosterJson = @"{
      ""units"": [
        { ""id"": ""blob"", ""hp"": 100, ""speed"": ""1.0"", ""radius"": ""0.4"", ""los"": 8,
          ""personnel"": true, ""domain"": ""Foot"", ""role"": ""Infantry"", ""popCost"": 1,
          ""flags"": [""Personnel"", ""Military"", ""CanDigIn""],
          ""trainTicks"": 40, ""cost"": { ""food"": 50 },
          ""weapon"": { ""range"": ""4"", ""windupTicks"": 4, ""cooldownTicks"": 20,
                       ""projectile"": ""pellet"", ""accuracy"": 80,
                       ""attacks"": { ""Ballistic"": 5, ""Personnel"": 2 } },
          ""armor"": { ""Ballistic"": 0, ""Blast"": 0, ""Personnel"": 0 } },
        { ""id"": ""blob_gun"", ""hp"": 60, ""speed"": ""0.6"", ""radius"": ""0.45"", ""los"": 10,
          ""personnel"": true, ""domain"": ""Foot"", ""role"": ""MachineGun"", ""popCost"": 2,
          ""flags"": [""Personnel"", ""Military""],
          ""trainTicks"": 60, ""cost"": { ""food"": 60, ""steel"": 20 },
          ""deploy"": { ""setupTicks"": 60, ""packTicks"": 20 },
          ""weapon"": { ""range"": ""8"", ""windupTicks"": 6, ""cooldownTicks"": 30,
                       ""projectile"": ""burst"", ""accuracy"": 70, ""arcCos"": ""0.5"",
                       ""attacks"": { ""Ballistic"": 4, ""Personnel"": 3 } },
          ""armor"": { ""Ballistic"": 0, ""Blast"": 0, ""Personnel"": 0, ""WeaponTeam"": 0 } }
      ],
      ""projectiles"": [
        { ""id"": ""pellet"", ""projectileKind"": ""Bullet"", ""projectileSpeed"": ""20"" },
        { ""id"": ""burst"", ""projectileKind"": ""MgBurst"", ""projectileSpeed"": ""20"",
          ""suppressionPulse"": 12, ""suppressionRadius"": ""1.0"" }
      ]
    }";

    public static GameData BuildData()
    {
        StringDataProvider provider = new StringDataProvider();
        provider.Add("units.json", RosterJson);
        DataLoadResult result = DataLoader.Load(provider);
        if (result.Data == null) return new GameData();
        return result.Data;
    }

    public static MatchConfig BuildConfig(ulong seed)
    {
        MatchConfig cfg = new MatchConfig();
        cfg.MapWidth = MAP_SIZE;
        cfg.MapHeight = MAP_SIZE;
        cfg.Seed = seed;
        cfg.MapScriptId = -1;
        cfg.DevCheats = true;
        cfg.PopCap = 250;
        cfg.VictoryConquest = false;      // the gate is about determinism, not about winning
        cfg.VictoryMonument = false;
        cfg.VictorySupplyControl = false;
        cfg.Players = new PlayerSetup[PLAYERS];
        for (int i = 0; i < PLAYERS; i++)
        {
            PlayerSetup p = default;
            p.FactionId = -1;
            p.Team = i % 2;
            p.ColorIndex = i;
            cfg.Players[i] = p;
        }
        return cfg;
    }

    public sealed class RunResult
    {
        public ulong[] PerTickHash = System.Array.Empty<ulong>();
        public ulong FinalHash;
        public int Ticks;
        public ReplayWriter Replay = new ReplayWriter();
    }

    /// <summary>
    /// Runs the scenario. <paramref name="hashEveryTick"/> is what the two-runs-identical test
    /// needs; the CLI can turn it off to measure raw tick cost.
    /// </summary>
    public static RunResult Run(GameData data, ulong seed, int ticks = DEFAULT_TICKS, bool hashEveryTick = true)
    {
        MatchConfig cfg = BuildConfig(seed);
        Sim sim = new Sim(data, cfg);

        RunResult result = new RunResult();
        result.Ticks = ticks;
        result.PerTickHash = hashEveryTick ? new ulong[ticks + 1] : System.Array.Empty<ulong>();
        result.Replay.Config = cfg.Clone();
        result.Replay.DataChecksum = data.DataChecksum;
        sim.Recorder = result.Replay;

        int blobDef = data.DefId("blob");
        int gunDef = data.DefId("blob_gun");

        // The scenario's OWN random stream. It never touches sim.State.Rng.
        SimRng script = new SimRng(seed, 99);

        List<Command> batch = new List<Command>();
        List<EntityId> living = new List<EntityId>();

        // Tick 0: spawn the starting armies through the ordinary command path.
        batch.Clear();
        for (int p = 0; p < PLAYERS; p++)
        {
            for (int i = 0; i < BLOBS_PER_PLAYER; i++)
            {
                DebugSpawnCommand cmd = new DebugSpawnCommand();
                cmd.PlayerId = p;
                cmd.TargetPlayer = p;
                cmd.DefId = (i % 10 == 0 && gunDef >= 0) ? gunDef : blobDef;
                cmd.Pos = FixVec2.TileCenter(2 + script.NextInt(MAP_SIZE - 4), 2 + script.NextInt(MAP_SIZE - 4));
                cmd.Count = 1;
                batch.Add(cmd);
            }
        }
        sim.SubmitCommands(0, batch);

        for (int t = 0; t < ticks; t++)
        {
            if (hashEveryTick) result.PerTickHash[t] = sim.StateHash();
            if (t % ReplayFormat.CHECKPOINT_PERIOD == 0) result.Replay.Checkpoint(t, sim.StateHash());

            if (t > 0 && t % 10 == 0)
            {
                batch.Clear();
                CollectLiving(sim.State, living);

                if (living.Count > 0)
                {
                    // Churn: delete one, spawn one. Exercises slot recycling and stale ids.
                    EntityId victim = living[script.NextInt(living.Count)];
                    Entity victimEntity;
                    if (sim.State.TryGetAlive(victim, out victimEntity))
                    {
                        DeleteCommand del = new DeleteCommand();
                        del.PlayerId = victimEntity.PlayerId;
                        del.Units = new EntityId[] { victim };
                        batch.Add(del);
                    }

                    int spawnPlayer = script.NextInt(PLAYERS);
                    DebugSpawnCommand spawn = new DebugSpawnCommand();
                    spawn.PlayerId = spawnPlayer;
                    spawn.TargetPlayer = spawnPlayer;
                    spawn.DefId = blobDef;
                    spawn.Pos = FixVec2.TileCenter(2 + script.NextInt(MAP_SIZE - 4), 2 + script.NextInt(MAP_SIZE - 4));
                    batch.Add(spawn);

                    // Movement fuzz (M3-T9): shove a random 20-strong group at a random tile.
                    AddMoveFuzz(sim.State, ref script, living, batch);

                    // Combat fuzz (M4): a stance flip and an occasional dig-in order.
                    AddCombatFuzz(sim.State, ref script, living, batch);
                }
                if (batch.Count > 0) sim.SubmitCommands(t, batch);
            }

            sim.Tick();
        }

        result.FinalHash = sim.StateHash();
        if (hashEveryTick) result.PerTickHash[ticks] = result.FinalHash;
        result.Replay.Checkpoint(ticks, result.FinalHash);
        return result;
    }

    private static void CollectLiving(SimState s, List<EntityId> into)
    {
        into.Clear();
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive) continue;
            if (e.Projectile != null || e.Gas != null) continue;
            into.Add(e.Id);
        }
    }

    private static void AddMoveFuzz(SimState s, ref SimRng script, List<EntityId> living, List<Command> batch)
    {
        if (living.Count < 4) return;

        int owner = script.NextInt(PLAYERS);
        List<EntityId> group = new List<EntityId>();
        for (int i = 0; i < living.Count && group.Count < 20; i++)
        {
            Entity e;
            if (!s.TryGetAlive(living[i], out e)) continue;
            if (e.PlayerId != owner) continue;
            group.Add(e.Id);
        }
        if (group.Count == 0) return;

        MoveCommand move = new MoveCommand();
        move.PlayerId = owner;
        move.Units = group.ToArray();
        move.Target = FixVec2.TileCenter(2 + script.NextInt(MAP_SIZE - 4), 2 + script.NextInt(MAP_SIZE - 4));
        move.Kind = script.NextInt(3) == 0 ? MoveOrderKind.AttackMove : MoveOrderKind.Move;
        move.Formation = (Formation)script.NextInt(4);
        batch.Add(move);
    }

    private static void AddCombatFuzz(SimState s, ref SimRng script, List<EntityId> living, List<Command> batch)
    {
        if (living.Count == 0) return;
        if (script.NextInt(3) != 0) return;

        EntityId id = living[script.NextInt(living.Count)];
        Entity e;
        if (!s.TryGetAlive(id, out e)) return;

        SetStanceCommand stance = new SetStanceCommand();
        stance.PlayerId = e.PlayerId;
        stance.Units = new EntityId[] { id };
        stance.Stance = (Stance)script.NextInt(4);
        batch.Add(stance);
    }
}
