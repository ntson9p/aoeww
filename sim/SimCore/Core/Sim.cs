using System.Collections.Generic;
using System.IO;

namespace Entrenched.Sim;

/// <summary>Result of loading a save. Typed, not exception-driven — the sim never throws in release.</summary>
public sealed class SimLoadResult
{
    public Sim? Sim;
    public string Error = "";
    public bool Ok => Sim != null && Error.Length == 0;
}

/// <summary>
/// The simulation façade. This is the whole public surface: construct, submit commands,
/// tick, hash, save, load, read state. Nothing else.
///
/// THE PIPELINE ORDER IN <see cref="Tick"/> IS FROZEN (ground rules 3.8). Inserting or
/// reordering a phase requires a DECISIONS.md entry and a StateVersion bump, because it
/// changes every golden hash and invalidates every replay in existence.
/// </summary>
public sealed class Sim
{
    public SimState State { get; private set; }
    public GameData Data { get; private set; }

    /// <summary>tick to commands. Lookup only — NEVER iterated, because dictionary order is not defined.</summary>
    private readonly Dictionary<int, List<Command>> _pending = new();

    /// <summary>Optional recorder; every submitted command is mirrored into it (M2-T9).</summary>
    public ReplayWriter? Recorder;

    public Sim(GameData data, MatchConfig cfg)
    {
        Data = data;
        State = MatchInitializer.Build(data, cfg);
    }

    private Sim(GameData data, SimState state)
    {
        Data = data;
        State = state;
    }

    /// <summary>
    /// Caller contract: all commands for tick T arrive before T is ticked, already in
    /// authoritative order. In single player that is UI submission order; in multiplayer the
    /// host fixed the order when it built the bundle.
    /// </summary>
    public void SubmitCommands(int tick, IReadOnlyList<Command> cmds)
    {
        if (cmds == null || cmds.Count == 0) return;
        if (tick < State.Tick) return;   // too late to matter; dropping is the deterministic choice

        List<Command>? list;
        if (!_pending.TryGetValue(tick, out list))
        {
            list = new List<Command>();
            _pending[tick] = list;
        }
        for (int i = 0; i < cmds.Count; i++) list.Add(cmds[i]);

        if (Recorder != null) Recorder.Record(tick, cmds);
    }

    public void SubmitCommand(int tick, Command cmd)
    {
        _one[0] = cmd;
        SubmitCommands(tick, _one);
    }

    private readonly Command[] _one = new Command[1];

    /// <summary>Advances the simulation by exactly one tick.</summary>
    public void Tick()
    {
        SimState s = State;

        // Presentation channel: cleared before anything can emit into it.
        s.Events.Clear();

        // Derived index, rebuilt in slot order. Everything downstream may rely on it.
        s.Spatial.Rebuild(s);

        // Gather this tick's authoritative command list.
        s.TickCommands.Clear();
        List<Command>? queued;
        if (_pending.TryGetValue(s.Tick, out queued))
        {
            for (int i = 0; i < queued.Count; i++) s.TickCommands.Add(queued[i]);
            _pending.Remove(s.Tick);
        }

        // ------------------------------------------------- THE FROZEN PIPELINE ---
        AiSystem.Run(s, Data);              // M7 — appends AI commands to THIS tick's list
        CommandExecutor.ApplyCommands(s, Data);
        ProductionSystem.Run(s, Data);      // M5
        EconomySystem.Run(s, Data);         // M5
        DecisionSystem.Run(s, Data);        // M4 — target acquisition, stances, deploy channels
        MovementSystem.Run(s, Data);        // M3 — paths, following, soft collision
        CombatSystem.Run(s, Data);          // M4 — projectiles, then units, then buildings
        StatusSystem.Run(s, Data);          // M4 — suppression decay, gas, heal, repair
        DeathSystem.Run(s, Data);           // M4
        VisionSystem.Run(s, Data);          // M3
        TriggerSystem.Run(s, Data);         // M9
        VictorySystem.Run(s, Data);         // M5
        // -------------------------------------------------------------------------

        s.Tick++;
    }

    /// <summary>
    /// Hash of the complete state. Hashing IS serialization: the same writer a save uses runs
    /// into an FNV-1a stream, so the two can never drift apart.
    /// </summary>
    public ulong StateHash()
    {
        Fnv1a64Stream hash = new Fnv1a64Stream();
        StateSerializer.Write(State, Data, hash);
        return hash.Hash;
    }

    public void Save(Stream stream)
    {
        StateSerializer.Write(State, Data, stream);
    }

    public static SimLoadResult Load(GameData data, Stream stream)
    {
        SimLoadResult result = new SimLoadResult();
        SimState? state = StateSerializer.Read(stream, data, out string error);
        if (state == null)
        {
            result.Error = error;
            return result;
        }
        result.Sim = new Sim(data, state);
        return result;
    }

    /// <summary>Number of ticks that already have commands queued but have not run yet (M8 diagnostics).</summary>
    public int PendingTickCount => _pending.Count;

    /// <summary>Drops every queued command. Used when a match ends mid-stream.</summary>
    public void ClearPending() => _pending.Clear();
}
