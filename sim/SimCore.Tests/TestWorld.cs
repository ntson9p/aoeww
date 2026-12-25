using System;
using System.Collections.Generic;
using System.IO;
using Entrenched.Sim;

namespace Entrenched.Sim.Tests;

/// <summary>
/// The test DSL (M2-T8). Every sim test uses it, and every run it drives is recorded as a
/// replay, so EVERY test doubles as a replay test.
///
/// Player numbers in the DSL are 1-BASED (matching the plan's examples); internally they are
/// 0-based like everything else.
/// </summary>
public sealed class TestWorld
{
    public Sim Sim { get; private set; } = null!;
    public GameData Data { get; private set; } = null!;
    public ReplayWriter Recorder { get; private set; } = new ReplayWriter();

    private readonly List<Entrenched.Sim.Command> _pending = new();
    private MatchConfig _config = new();

    public SimState State => Sim.State;
    public int Tick => Sim.State.Tick;

    // ------------------------------------------------------------ construction ---

    /// <summary>
    /// A blank map with the hermetic gate roster ("blob", "blob_gun"). Fast, and immune to
    /// content edits — use this for engine behaviour.
    /// </summary>
    public static TestWorld Blank(int width, int height)
    {
        TestWorld w = new TestWorld();
        w.Data = GateScenario.BuildData();
        w._config = new MatchConfig
        {
            MapWidth = width,
            MapHeight = height,
            Seed = 12345,
            MapScriptId = -1,
            DevCheats = true,
            PopCap = 250,
            VictoryConquest = false,
            VictoryMonument = false,
            VictorySupplyControl = false,
        };
        return w;
    }

    /// <summary>
    /// A blank map with the REAL <c>data/</c> content. Use this for design-pillar scenarios that
    /// need mg_team, grenadier, trench and friends.
    /// </summary>
    public static TestWorld Content(int width, int height)
    {
        TestWorld w = Blank(width, height);
        GameData? real = TryLoadRealData();
        if (real == null)
            throw new InvalidOperationException(
                "TestWorld.Content: data/ could not be loaded. Either the content files have " +
                "validation errors (printed above) or data/ was not copied next to the test " +
                "binaries. This is a real failure, not a test-harness quirk.");
        w.Data = real;
        return w;
    }

    private static GameData? _cachedRealData;
    private static bool _triedRealData;

    // xunit runs test CLASSES in parallel, so this cache is reached from several threads at once.
    // Without the lock, the first caller sets _triedRealData before the load finishes and a second
    // caller returns the still-null _cachedRealData -- which surfaces as a whole test class failing
    // "data/ could not be loaded", intermittently and only when another class happens to race it.
    private static readonly object _realDataLock = new object();

    /// <summary>Locates <c>data/</c> next to the test binaries, or by walking up to the repo root.</summary>
    public static GameData? TryLoadRealData()
    {
        lock (_realDataLock)
        {
            if (_triedRealData) return _cachedRealData;
            _triedRealData = true;

            string? dir = FindDataDirectory();
            if (dir == null) return null;

            DataLoadResult result = DataLoader.Load(new FileDataProvider(dir));
            if (!result.Ok)
            {
                Console.WriteLine("TestWorld: data/ failed to load with " + result.Errors.Count + " error(s):");
                for (int i = 0; i < result.Errors.Count && i < 20; i++) Console.WriteLine("  " + result.Errors[i]);
                _cachedRealData = null;
                return null;
            }
            _cachedRealData = result.Data;
            return _cachedRealData;
        }
    }

    /// <summary>Walks up for the solution file, so tests can reach repo-relative content.</summary>
    public static string? FindRepoRoot()
    {
        DirectoryInfo? cur = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 10 && cur != null; i++)
        {
            if (File.Exists(Path.Combine(cur.FullName, "Entrenched.sln"))) return cur.FullName;
            cur = cur.Parent;
        }
        return null;
    }

    public static string? FindDataDirectory()
    {
        string local = Path.Combine(AppContext.BaseDirectory, "data");
        if (Directory.Exists(local) && File.Exists(Path.Combine(local, "units.json"))) return local;

        DirectoryInfo? cur = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && cur != null; i++)
        {
            string candidate = Path.Combine(cur.FullName, "data");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "units.json"))) return candidate;
            cur = cur.Parent;
        }
        return null;
    }

    public TestWorld WithPlayers(int count, params int[] teams)
    {
        _config.Players = new PlayerSetup[count];
        for (int i = 0; i < count; i++)
        {
            PlayerSetup p = default;
            p.FactionId = -1;
            p.Team = teams != null && i < teams.Length ? teams[i] : i;
            p.ColorIndex = i;
            _config.Players[i] = p;
        }
        return Build();
    }

    public TestWorld WithFactions(params string[] factionIds)
    {
        _config.Players = new PlayerSetup[factionIds.Length];
        for (int i = 0; i < factionIds.Length; i++)
        {
            PlayerSetup p = default;
            p.FactionId = Data.FactionIdOf(factionIds[i]);
            p.Team = i;
            p.ColorIndex = i;
            _config.Players[i] = p;
        }
        return Build();
    }

    public TestWorld WithSeed(ulong seed) { _config.Seed = seed; return this; }
    public TestWorld WithMapScript(string id) { _config.MapScriptId = Data.MapScriptIdOf(id); return this; }
    public TestWorld WithVictory(bool conquest, bool monument, bool supply)
    {
        _config.VictoryConquest = conquest;
        _config.VictoryMonument = monument;
        _config.VictorySupplyControl = supply;
        return this;
    }

    private TestWorld Build()
    {
        Sim = new Sim(Data, _config);
        Recorder = new ReplayWriter { Config = _config.Clone(), DataChecksum = Data.DataChecksum };
        Sim.Recorder = Recorder;
        return this;
    }

    // ----------------------------------------------------------------- driving ---

    /// <summary>Queues a command for the NEXT tick. Player numbers are 1-based in the DSL.</summary>
    public TestWorld Command(int player, Entrenched.Sim.Command cmd)
    {
        cmd.PlayerId = player - 1;
        _pending.Add(cmd);
        return this;
    }

    public TestWorld RunTicks(int count)
    {
        for (int i = 0; i < count; i++)
        {
            if (_pending.Count > 0)
            {
                Sim.SubmitCommands(Sim.State.Tick, _pending);
                _pending.Clear();
            }
            if (Sim.State.Tick % ReplayFormat.CHECKPOINT_PERIOD == 0) Recorder.Checkpoint(Sim.State.Tick, Sim.StateHash());
            Sim.Tick();
        }
        return this;
    }

    /// <summary>Spawns through the ordinary DebugSpawn command path — tests never use backdoors.</summary>
    public EntityId Spawn(string defId, int player, (int x, int y) at, (int x, int y) facing = default)
    {
        int def = Data.DefId(defId);
        if (def < 0) throw new InvalidOperationException("TestWorld.Spawn: unknown def '" + defId + "'");

        DebugSpawnCommand cmd = new DebugSpawnCommand
        {
            DefId = def,
            TargetPlayer = player - 1,
            Pos = FixVec2.TileCenter(at.x, at.y),
            Count = 1,
            Facing = facing.x == 0 && facing.y == 0
                   ? FixVec2.UnitX
                   : new FixVec2(Fix64.FromInt(facing.x), Fix64.FromInt(facing.y)).NormalizedOr(FixVec2.UnitX),
        };

        int spawnBefore = Sim.State.NextSpawnId;
        Command(player, cmd);
        RunTicks(1);

        for (int slot = 0; slot < Sim.State.Entities.Count; slot++)
        {
            Entity? e = Sim.State.Entities[slot];
            if (e == null) continue;
            if (e.Id.Spawn < spawnBefore) continue;
            if (e.DefId != def || e.PlayerId != player - 1) continue;
            return e.Id;
        }
        throw new InvalidOperationException("TestWorld.Spawn: '" + defId + "' did not appear (DevCheats off?)");
    }

    /// <summary>Spawns several units in one go; returns their ids in spawn order.</summary>
    public EntityId[] SpawnMany(string defId, int player, int count, (int x, int y) at, int spacing = 1)
    {
        EntityId[] ids = new EntityId[count];
        for (int i = 0; i < count; i++)
        {
            int row = i / 5;
            int col = i % 5;
            ids[i] = Spawn(defId, player, (at.x + col * spacing, at.y + row * spacing));
        }
        return ids;
    }

    public EntityId PlaceBuilding(string defId, int player, (int x, int y) origin, bool complete = true)
    {
        int def = Data.DefId(defId);
        if (def < 0) throw new InvalidOperationException("TestWorld.PlaceBuilding: unknown def '" + defId + "'");
        EntityId id = EntitySetup.SpawnBuilding(Sim.State, Data, def, player - 1, origin.x, origin.y, !complete, 0);
        return id;
    }

    // ---------------------------------------------------------------- queries ---

    public bool Exists(EntityId id)
    {
        Entity e;
        return Sim.State.TryGetAlive(id, out e);
    }

    public Entity Unit(EntityId id)
    {
        Entity e;
        if (!Sim.State.TryGet(id, out e)) throw new InvalidOperationException("TestWorld.Unit: entity is gone");
        return e;
    }

    public Player PlayerOf(int player) => Sim.State.Players[player - 1];

    public int CountAlive(string defId, int player)
    {
        int def = Data.DefId(defId);
        int n = 0;
        for (int slot = 0; slot < Sim.State.Entities.Count; slot++)
        {
            Entity? e = Sim.State.Entities[slot];
            if (e == null || !e.IsAlive) continue;
            if (e.DefId != def) continue;
            if (player > 0 && e.PlayerId != player - 1) continue;
            n++;
        }
        return n;
    }

    public int CountAliveOwnedBy(int player)
    {
        int n = 0;
        for (int slot = 0; slot < Sim.State.Entities.Count; slot++)
        {
            Entity? e = Sim.State.Entities[slot];
            if (e == null || !e.IsAlive) continue;
            if (e.Projectile != null || e.Gas != null) continue;
            if (e.PlayerId != player - 1) continue;
            n++;
        }
        return n;
    }

    public ulong Hash() => Sim.StateHash();

    public byte[] RecordedReplay() => Recorder.ToBytes(Sim.StateHash(), Sim.State.Tick);

    /// <summary>Replays a recording produced by this world and returns the resulting verdict.</summary>
    public ReplayVerifyResult ReplayBack()
    {
        byte[] bytes = RecordedReplay();
        ReplayFile file = ReplayFile.FromBytes(bytes);
        return ReplayPlayer.Play(Data, file, true);
    }

    /// <summary>Grants resources directly. Only for arranging a test's preconditions.</summary>
    public TestWorld GiveResources(int player, int food, int wood, int steel, int fuel)
    {
        Player p = Sim.State.Players[player - 1];
        p.Stock[SimConstants.RES_FOOD] += food;
        p.Stock[SimConstants.RES_WOOD] += wood;
        p.Stock[SimConstants.RES_STEEL] += steel;
        p.Stock[SimConstants.RES_FUEL] += fuel;
        return this;
    }

    public TestWorld SetPhase(int player, int phase)
    {
        Sim.State.Players[player - 1].Phase = phase;
        return this;
    }

    public TestWorld GrantTech(int player, string techId)
    {
        int id = Data.TechIdOf(techId);
        if (id >= 0) TechEffects.ApplyTech(Sim.State, Data, player - 1, Data.Techs[id]);
        return this;
    }

    /// <summary>
    /// Reveals the whole map for every player AND sets Config.RevealMap, because VisionSystem
    /// rebuilds the Visible bitset every four ticks — without the flag the reveal would silently
    /// evaporate and half the combat tests would be measuring fog instead of mechanics.
    /// </summary>
    public TestWorld RevealAll()
    {
        Sim.State.Config.RevealMap = true;
        for (int i = 0; i < Sim.State.Config.PlayerCount; i++) Sim.State.Players[i].RevealAll();
        return this;
    }
}

/// <summary>Static factories for commands, so a test reads as one line per order.</summary>
public static class Cmd
{
    public static DeleteCommand Delete(params EntityId[] units) => new DeleteCommand { Units = units };

    public static MoveCommand Move((int x, int y) to, params EntityId[] units)
        => new MoveCommand { Units = units, Target = FixVec2.TileCenter(to.x, to.y), Kind = MoveOrderKind.Move };

    public static MoveCommand AttackMove((int x, int y) to, params EntityId[] units)
        => new MoveCommand { Units = units, Target = FixVec2.TileCenter(to.x, to.y), Kind = MoveOrderKind.AttackMove };

    public static MoveCommand MoveFormation(Formation formation, (int x, int y) to, params EntityId[] units)
        => new MoveCommand { Units = units, Target = FixVec2.TileCenter(to.x, to.y), Formation = formation };

    public static StopCommand Stop(params EntityId[] units) => new StopCommand { Units = units };

    public static AttackTargetCommand Attack(EntityId target, params EntityId[] units)
        => new AttackTargetCommand { Units = units, Target = target };

    public static AttackGroundCommand AttackGround((int x, int y) at, params EntityId[] units)
        => new AttackGroundCommand { Units = units, Target = FixVec2.TileCenter(at.x, at.y) };

    public static SetStanceCommand Stance(Stance stance, params EntityId[] units)
        => new SetStanceCommand { Units = units, Stance = stance };

    public static GarrisonCommand Garrison(EntityId target, params EntityId[] units)
        => new GarrisonCommand { Units = units, Target = target };

    public static UngarrisonCommand Ungarrison(params EntityId[] holders)
        => new UngarrisonCommand { Units = holders };

    public static DigInCommand DigIn(params EntityId[] units) => new DigInCommand { Units = units, DigIn = true };

    public static AbilityCommand Ability(AbilityId ability, (int x, int y) at, params EntityId[] units)
        => new AbilityCommand { Units = units, Ability = ability, Point = FixVec2.TileCenter(at.x, at.y) };

    public static TrainCommand Train(EntityId building, int defId, int count = 1)
        => new TrainCommand { Building = building, DefId = defId, Count = count };

    public static ResearchCommand Research(EntityId building, int techId)
        => new ResearchCommand { Building = building, TechId = techId };

    public static BuildCommand BuildAt(int defId, (int x, int y) origin, params EntityId[] builders)
        => new BuildCommand { Units = builders, DefId = defId, TileX = origin.x, TileY = origin.y };

    public static GatherCommand Gather(EntityId node, params EntityId[] units)
        => new GatherCommand { Units = units, Node = node };

    public static MarketCommand Market(EntityId exchange, int resource, bool buy, int lots = 1)
        => new MarketCommand { Exchange = exchange, Resource = resource, Buy = buy, Lots = lots };

    public static SetTrenchFacingCommand TrenchFacing(byte facing4, params EntityId[] segments)
        => new SetTrenchFacingCommand { Units = segments, Facing4 = facing4 };

    public static ResignCommand Resign() => new ResignCommand();
}
