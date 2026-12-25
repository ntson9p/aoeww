using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Entrenched.Sim;

namespace Entrenched.Net;

// From inside Entrenched.Net the bare name `Sim` binds to the NAMESPACE Entrenched.Sim:
// enclosing-namespace lookup beats the using-import above. The alias must live INSIDE the
// namespace declaration -- one placed with the usings above still loses to the namespace.
using Sim = Entrenched.Sim.Sim;

/// <summary>
/// Host-authoritative lockstep (M8-T1/T4), the Factorio model.
///
/// One player is Host. Clients send only their OWN commands; the Host assigns each to a future
/// tick, orders them, and broadcasts exactly one <see cref="NetMessage.TickBundle"/> per tick to
/// everyone including itself. Peers never talk to each other, so there is one ordering authority
/// and no NAT mesh.
///
/// THE ONE RULE: a client never advances a tick it has no bundle for. Extrapolating "just one
/// tick" is not a mitigation, it IS the desync (M8 pitfall 1). Stalling is correct behaviour.
/// </summary>
public sealed class LockstepScheduler
{
    public const int INPUT_DELAY_START = 4;   // 200 ms at 20 Hz
    public const int INPUT_DELAY_MIN = 2;
    public const int INPUT_DELAY_MAX = 12;
    public const int HASH_CHECKPOINT_PERIOD = 20;
    public const int ADAPT_WINDOW_MS = 5000;
    public const int STALL_UI_AFTER_MS = 500;
    public const int DROP_PEER_AFTER_MS = 30000;

    private readonly ITransport _transport;
    private readonly bool _isHost;

    private Sim? _sim;
    private GameData? _data;

    /// <summary>tick to bundle. Lookup only; never iterated (dictionary order is not defined).</summary>
    private readonly Dictionary<int, List<Command>> _bundles = new();

    /// <summary>Host only: commands assigned to a future tick, awaiting broadcast.</summary>
    private readonly Dictionary<int, List<Command>> _pendingBundles = new();

    private readonly Dictionary<int, int> _lastAssignedTickByPlayer = new();

    /// <summary>
    /// peer id to player id, as the lobby assigned it. Without this the scheduler would have to
    /// assume peer 3 is player 3, which stops being true the moment somebody leaves the lobby.
    /// Lookup only, never iterated.
    /// </summary>
    private readonly Dictionary<int, int> _peerToPlayer = new();
    private readonly List<Command> _localOutbox = new();

    private readonly Dictionary<int, ulong> _hostHashes = new();
    private readonly Dictionary<long, ulong> _reportedHashes = new();

    public int LocalPlayerId { get; private set; } = -1;
    public int SimTick => _sim != null ? _sim.State.Tick : 0;
    public int InputDelay { get; private set; } = INPUT_DELAY_START;

    public bool MatchStarted { get; private set; }
    public bool Stalled { get; private set; }
    public long StalledForMs { get; private set; }
    public bool DesyncDetected { get; private set; }
    public int DesyncTick { get; private set; } = -1;

    /// <summary>Where forensics dumps go when a desync fires. Set by the host application.</summary>
    public string ForensicsDirectory = "desyncs";

    /// <summary>
    /// Multiplayer auto-replay (M8-T7). Lockstep makes this free: the bundles ARE the replay
    /// body, so recording is a copy rather than a second capture path that could disagree.
    /// </summary>
    public ReplayWriter? Recorder;

    /// <summary>
    /// An observer runs the sim from the same bundles but never submits a command. Lockstep
    /// makes spectating free — an observer is just a client with nothing to say.
    /// </summary>
    public bool IsObserver => LocalPlayerId < 0;

    public event Action<string>? OnLog;
    public event Action<int, ulong, ulong>? OnDesync;

    public LockstepScheduler(ITransport transport, bool isHost)
    {
        _transport = transport;
        _isHost = isHost;
        _transport.OnReceive += HandleMessage;
        _transport.OnPeerLeave += HandlePeerLeave;
    }

    /// <summary>Tells the scheduler which player a peer speaks for. Set from the lobby before start.</summary>
    public void MapPeerToPlayer(int peerId, int playerId) => _peerToPlayer[peerId] = playerId;

    private int PlayerForPeer(int peerId)
    {
        int playerId;
        if (_peerToPlayer.TryGetValue(peerId, out playerId)) return playerId;
        return peerId;   // identity is the sensible default, and what the loopback tests use
    }

    public void AttachSim(Sim sim, GameData data, int localPlayerId)
    {
        _sim = sim;
        _data = data;
        LocalPlayerId = localPlayerId;
        MatchStarted = true;
    }

    /// <summary>Starts recording this match. Every multiplayer game auto-saves a replay (M8-T7).</summary>
    public void RecordReplay(MatchConfig config, ulong dataChecksum)
    {
        Recorder = new ReplayWriter { Config = config.Clone(), DataChecksum = dataChecksum };
    }

    /// <summary>Writes the recorded replay. Called at match end, and after a desync.</summary>
    public bool SaveReplay(string path)
    {
        if (Recorder == null || _sim == null) return false;
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (dir != null && dir.Length > 0) Directory.CreateDirectory(dir);
            using (FileStream fs = File.Create(path))
                Recorder.Write(fs, _sim.StateHash(), _sim.State.Tick);
            Log("replay saved to " + path);
            return true;
        }
        catch (IOException ex)
        {
            Log("could not save the replay: " + ex.Message);
            return false;
        }
    }

    /// <summary>Local input. It is sent to the Host and executed only when a bundle brings it back.</summary>
    public void Submit(Command cmd)
    {
        if (IsObserver) return;
        cmd.PlayerId = LocalPlayerId;
        _localOutbox.Add(cmd);
    }

    /// <summary>
    /// Pumped once per rendered frame. Returns the number of sim ticks actually advanced.
    /// </summary>
    public int Update(long deltaMs, int maxTicksThisFrame)
    {
        _transport.Poll();
        if (_sim == null || !MatchStarted) return 0;

        SendLocalCommands();
        if (_isHost) HostEmitDueBundles();

        int advanced = 0;
        while (advanced < maxTicksThisFrame)
        {
            int tick = _sim.State.Tick;
            List<Command>? bundle;
            if (!_bundles.TryGetValue(tick, out bundle)) break;

            if (Recorder != null && bundle.Count > 0) Recorder.Record(tick, bundle);

            _sim.SubmitCommands(tick, bundle);
            _sim.Tick();
            _bundles.Remove(tick);
            advanced++;

            if (_sim.State.Tick % HASH_CHECKPOINT_PERIOD == 0)
            {
                ReportHash(_sim.State.Tick);
                if (Recorder != null && _sim.State.Tick % ReplayFormat.CHECKPOINT_PERIOD == 0)
                    Recorder.Checkpoint(_sim.State.Tick, _sim.StateHash());
            }
        }

        if (advanced == 0 && !_bundles.ContainsKey(_sim.State.Tick))
        {
            Stalled = true;
            StalledForMs += deltaMs;
        }
        else
        {
            Stalled = false;
            StalledForMs = 0;
        }

        return advanced;
    }

    /// <summary>True once the stall has lasted long enough to be worth telling the player about.</summary>
    public bool ShouldShowStallUi => Stalled && StalledForMs >= STALL_UI_AFTER_MS;

    // ------------------------------------------------------------------ host ---

    /// <summary>
    /// Emits every bundle up to the current tick, exactly once each. The host's OWN commands go
    /// through the same delay assignment as everyone else's — no host-instant orders (pitfall 3).
    /// </summary>
    private void HostEmitDueBundles()
    {
        if (_sim == null) return;
        int due = _sim.State.Tick + InputDelay;

        for (int tick = _nextBundleToEmit; tick <= due; tick++)
        {
            List<Command>? commands;
            if (!_pendingBundles.TryGetValue(tick, out commands)) commands = _empty;

            byte[] bytes = NetProtocol.TickBundle(tick, commands);
            _transport.Broadcast(bytes, NetChannel.Ordered);
            ApplyBundle(tick, commands);       // the host receives its own bundle via loopback

            _pendingBundles.Remove(tick);
        }
        _nextBundleToEmit = due + 1;
    }

    private int _nextBundleToEmit;
    private static readonly List<Command> _empty = new();

    private void HostAssign(int playerId, IReadOnlyList<Command> commands)
    {
        if (_sim == null) return;

        int earliest = _sim.State.Tick + InputDelay;
        int last;
        if (_lastAssignedTickByPlayer.TryGetValue(playerId, out last) && last >= earliest) earliest = last + 1;
        if (earliest < _nextBundleToEmit) earliest = _nextBundleToEmit;   // never rewrite an emitted bundle

        _lastAssignedTickByPlayer[playerId] = earliest;

        List<Command>? bundle;
        if (!_pendingBundles.TryGetValue(earliest, out bundle))
        {
            bundle = new List<Command>();
            _pendingBundles[earliest] = bundle;
        }

        int accepted = 0;
        for (int i = 0; i < commands.Count; i++)
        {
            if (accepted >= NetProtocol.MAX_COMMANDS_PER_PLAYER_PER_TICK) break;
            Command c = commands[i];
            // THE TRUST BOUNDARY: the host stamps the player id, so a client cannot speak for
            // another player no matter what its payload claimed.
            c.PlayerId = playerId;
            bundle.Add(c);
            accepted++;
        }
    }

    // ---------------------------------------------------------------- client ---

    private void SendLocalCommands()
    {
        if (IsObserver) { _localOutbox.Clear(); return; }
        if (_localOutbox.Count == 0) return;

        if (_isHost)
        {
            HostAssign(LocalPlayerId, _localOutbox);
        }
        else
        {
            byte[] bytes = NetProtocol.ClientCommands(SimTick, _localOutbox);
            _transport.Send(0, bytes, NetChannel.Ordered);
        }
        _localOutbox.Clear();
    }

    private void ApplyBundle(int tick, List<Command> commands)
    {
        if (_bundles.ContainsKey(tick)) return;    // exactly-once
        List<Command> copy = new List<Command>(commands.Count);
        for (int i = 0; i < commands.Count; i++) copy.Add(commands[i]);
        _bundles[tick] = copy;
    }

    private void ReportHash(int tick)
    {
        if (_sim == null) return;
        ulong hash = _sim.StateHash();

        if (_isHost)
        {
            _hostHashes[tick] = hash;
            CompareHashes(tick, LocalPlayerId, hash);
        }
        else
        {
            _transport.Send(0, NetProtocol.HashReport(tick, hash), NetChannel.Ordered);
        }
    }

    private void CompareHashes(int tick, int playerId, ulong hash)
    {
        ulong expected;
        if (!_hostHashes.TryGetValue(tick, out expected)) { _hostHashes[tick] = hash; return; }

        long key = ((long)tick << 8) | (uint)(playerId & 0xFF);
        _reportedHashes[key] = hash;

        if (hash == expected) return;

        DesyncDetected = true;
        DesyncTick = tick;
        _transport.Broadcast(NetProtocol.DesyncNotice(tick, expected, hash, playerId), NetChannel.Ordered);
        Log("DESYNC at tick " + tick + ": player " + playerId + " reported " + hash.ToString("X16") +
            ", host has " + expected.ToString("X16"));
        DumpForensics(tick, expected, hash, playerId);
        Action<int, ulong, ulong>? handler = OnDesync;
        if (handler != null) handler(tick, expected, hash);
    }

    // -------------------------------------------------------------- messages ---

    private void HandleMessage(int fromPeer, byte[] data)
    {
        if (data.Length == 0) return;

        using (MemoryStream ms = new MemoryStream(data))
        using (BinaryReader r = new BinaryReader(ms, Encoding.UTF8, true))
        {
            NetMessage type = (NetMessage)r.ReadByte();
            switch (type)
            {
                case NetMessage.ClientCommands:
                {
                    if (!_isHost) return;
                    List<Command> commands = new List<Command>();
                    int clientTick;
                    if (!NetProtocol.ReadClientCommands(r, commands, out clientTick))
                    {
                        Log("peer " + fromPeer + " sent an undecodable command list; disconnecting");
                        _transport.Disconnect(fromPeer);
                        return;
                    }
                    int speakingFor = PlayerForPeer(fromPeer);
                    if (speakingFor < 0) return;    // observers have nothing to say
                    HostAssign(speakingFor, commands);
                    break;
                }

                case NetMessage.TickBundle:
                {
                    List<Command> commands = new List<Command>();
                    int tick;
                    if (!NetProtocol.ReadTickBundle(r, commands, out tick))
                    {
                        Log("undecodable bundle from peer " + fromPeer + "; the match cannot continue");
                        return;
                    }
                    ApplyBundle(tick, commands);
                    break;
                }

                case NetMessage.HashReport:
                {
                    if (!_isHost) return;
                    int tick = r.ReadInt32();
                    ulong hash = r.ReadUInt64();
                    CompareHashes(tick, PlayerForPeer(fromPeer), hash);
                    break;
                }

                case NetMessage.DesyncNotice:
                {
                    int tick = r.ReadInt32();
                    ulong expected = r.ReadUInt64();
                    ulong got = r.ReadUInt64();
                    int playerId = r.ReadInt32();
                    DesyncDetected = true;
                    DesyncTick = tick;
                    DumpForensics(tick, expected, got, playerId);
                    Action<int, ulong, ulong>? handler = OnDesync;
                    if (handler != null) handler(tick, expected, got);
                    break;
                }

                case NetMessage.SetDelay:
                {
                    int fromTick = r.ReadInt32();
                    int delay = r.ReadInt32();
                    // A SCHEDULED change: everyone applies it at the same tick, so it is deterministic.
                    if (SimTick >= fromTick) InputDelay = delay;
                    else _pendingDelayFromTick = fromTick;
                    _pendingDelay = delay;
                    break;
                }

                case NetMessage.Pause:
                    MatchStarted = false;
                    break;

                case NetMessage.Resume:
                    MatchStarted = true;
                    break;
            }
        }

        if (_pendingDelayFromTick >= 0 && SimTick >= _pendingDelayFromTick)
        {
            InputDelay = _pendingDelay;
            _pendingDelayFromTick = -1;
        }
    }

    private int _pendingDelay = INPUT_DELAY_START;
    private int _pendingDelayFromTick = -1;

    private void HandlePeerLeave(int peer)
    {
        // Drop policy (locked in DECISIONS.md): a dropped peer is defeated and its units hold
        // position. There is no reconnect in v1, and no host migration.
        int playerId = PlayerForPeer(peer);
        Log("peer " + peer + " (player " + playerId + ") left; applying the drop policy " +
            "(defeat, units hold position). No reconnect and no host migration in v1.");

        if (_isHost && _sim != null && playerId >= 0 && playerId < _sim.State.Config.PlayerCount)
        {
            ResignCommand resign = new ResignCommand { PlayerId = playerId };
            HostAssign(playerId, new List<Command> { resign });
        }
    }

    /// <summary>
    /// Adapts input delay from the worst 95th-percentile RTT. Broadcast as a SCHEDULED change so
    /// every client applies it at the same tick — an immediate change would itself desync.
    /// </summary>
    public void HostAdaptDelay(int worstRttMs)
    {
        if (!_isHost || _sim == null) return;

        int wanted = Math.Clamp(worstRttMs / 50 + 2, INPUT_DELAY_MIN, INPUT_DELAY_MAX);
        if (wanted == InputDelay) return;

        int fromTick = _sim.State.Tick + InputDelay + 2;
        _transport.Broadcast(NetProtocol.SetDelay(fromTick, wanted), NetChannel.Ordered);
        _pendingDelay = wanted;
        _pendingDelayFromTick = fromTick;
        Log("input delay " + InputDelay + " -> " + wanted + " from tick " + fromTick);
    }

    // ------------------------------------------------------------- forensics ---

    /// <summary>
    /// M8-T5. On a desync every client writes its state, its hash history and its build versions.
    /// <c>simcli diff</c> then names the first differing field. This pair of tools is the
    /// difference between fixing a desync in hours and fixing it in weeks.
    /// </summary>
    private void DumpForensics(int tick, ulong expected, ulong got, int playerId)
    {
        if (_sim == null || _data == null) return;
        try
        {
            string dir = Path.Combine(ForensicsDirectory, "tick" + tick + "_p" + LocalPlayerId);
            Directory.CreateDirectory(dir);

            using (FileStream fs = File.Create(Path.Combine(dir, "state.bin"))) _sim.Save(fs);
            if (Recorder != null) SaveReplay(Path.Combine(dir, "match.replay"));

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("desync at tick " + tick);
            sb.AppendLine("local player   " + LocalPlayerId);
            sb.AppendLine("blamed player  " + playerId);
            sb.AppendLine("host hash      " + expected.ToString("X16"));
            sb.AppendLine("reported hash  " + got.ToString("X16"));
            sb.AppendLine("local hash     " + _sim.StateHash().ToString("X16"));
            sb.AppendLine("sim version    " + SimInfo.Version + " state v" + SimInfo.StateVersion);
            sb.AppendLine("net version    " + SimInfo.NetVersion);
            sb.AppendLine("data checksum  " + _data.DataChecksum.ToString("X16"));
            sb.AppendLine("input delay    " + InputDelay);
            File.WriteAllText(Path.Combine(dir, "report.txt"), sb.ToString());

            Log("forensics written to " + dir + " — run: simcli diff <a>/state.bin <b>/state.bin");
        }
        catch (IOException ex)
        {
            Log("could not write forensics: " + ex.Message);
        }
    }

    private void Log(string message)
    {
        Action<string>? handler = OnLog;
        if (handler != null) handler(message);
    }
}
