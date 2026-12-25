using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Entrenched.Sim;

namespace Entrenched.Net;

/// <summary>One slot in the lobby, as every client sees it.</summary>
public struct LobbySlot
{
    public int PeerId;
    public int PlayerId;        // -1 for an observer
    /// <summary>Nullable because a default(LobbySlot) has no name yet; readers coalesce.</summary>
    public string? Name;
    public int FactionId;
    public int Team;
    public bool IsAi;
    public AiDifficulty Difficulty;
    public bool Ready;
}

/// <summary>
/// Lobby and match start (M8-T6).
///
/// THE HANDSHAKE IS A GATE, NOT A NEGOTIATION: net version, state version and data checksum must
/// all match exactly, and a mismatch is a clear rejection naming the offending side. There is no
/// "best effort" join — a client with different content would desync minutes later, somewhere
/// unrelated, and the player would blame the netcode.
/// </summary>
public sealed class NetLobby
{
    private readonly ITransport _transport;
    private readonly bool _isHost;
    private readonly ulong _dataChecksum;

    private readonly List<LobbySlot> _slots = new();

    public MatchConfig Config = new();
    public string LocalName = "player";

    /// <summary>
    /// The scenario the match will run, as the raw file (M9-T5). Set on the HOST; clients
    /// receive it and both sides parse the same bytes, so both compute the same scenario
    /// checksum and start from the same forces. Empty means a generated map.
    /// </summary>
    public string ScenarioJson = "";

    /// <summary>
    /// The peer id the host filed this endpoint under, learned from Welcome. The loopback
    /// transport knows its own id; a socket transport does not, and the client has to be told.
    /// </summary>
    private int _localPeerId = -1;

    private int LocalPeerId => _localPeerId >= 0 ? _localPeerId : _transport.LocalPeerId;

    /// <summary>Assigned by the host on Welcome. -1 means observer; -2 means not yet answered.</summary>
    public int LocalPlayerId { get; private set; } = -2;

    public string RejectionReason { get; private set; } = "";
    public bool Started { get; private set; }
    public int StartDelayTicks { get; private set; } = 20;

    public IReadOnlyList<LobbySlot> Slots => _slots;

    public event Action? OnLobbyChanged;
    public event Action<MatchConfig>? OnStart;
    public event Action<string>? OnLog;

    /// <summary>Player slots the lobby will fill before it starts handing out observer seats.</summary>
    public int MaxPlayers = 8;

    public NetLobby(ITransport transport, bool isHost, ulong dataChecksum)
    {
        _transport = transport;
        _isHost = isHost;
        _dataChecksum = dataChecksum;

        _transport.OnReceive += Handle;
        _transport.OnPeerJoin += OnPeerJoin;
        _transport.OnPeerLeave += OnPeerLeave;

        if (isHost)
        {
            // The host occupies slot 0 without a handshake: it IS the authority.
            LocalPlayerId = 0;
            _slots.Add(new LobbySlot
            {
                PeerId = 0, PlayerId = 0, Name = LocalName,
                FactionId = 0, Team = 0, Difficulty = AiDifficulty.Captain, Ready = true,
            });
        }
    }

    /// <summary>Client side: announce ourselves. The host answers with Welcome or a rejection.</summary>
    public void SendHello()
    {
        if (_isHost) return;
        _transport.Send(0, NetProtocol.Hello(_dataChecksum, LocalName), NetChannel.Ordered);
    }

    public void Poll() => _transport.Poll();

    // -------------------------------------------------------------------- host ---

    private void OnPeerJoin(int peer)
    {
        if (!_isHost) return;
        Log("peer " + peer + " connected; waiting for its handshake");
    }

    private void OnPeerLeave(int peer)
    {
        for (int i = _slots.Count - 1; i >= 0; i--)
            if (_slots[i].PeerId == peer) _slots.RemoveAt(i);

        if (_isHost) BroadcastLobbyState();
        Raise(OnLobbyChanged);
    }

    private void HandleHello(int peer, BinaryReader r)
    {
        ushort netVersion;
        ulong checksum;
        int stateVersion;
        string name;
        NetProtocol.ReadHello(r, out netVersion, out checksum, out stateVersion, out name);

        string reason = "";
        if (netVersion != SimInfo.NetVersion)
            reason = "protocol version mismatch: host is " + SimInfo.NetVersion + ", you are " + netVersion;
        else if (stateVersion != SimInfo.StateVersion)
            reason = "game version mismatch: host is state v" + SimInfo.StateVersion + ", you are v" + stateVersion;
        else if (checksum != _dataChecksum)
            reason = "game data mismatch: host checksum " + _dataChecksum.ToString("X16") +
                     ", yours " + checksum.ToString("X16") + " (different mods or a different build)";

        if (reason.Length > 0)
        {
            Log("rejecting peer " + peer + ": " + reason);
            _transport.Send(peer, NetProtocol.Welcome(-2, peer, reason), NetChannel.Ordered);
            _transport.Disconnect(peer);
            return;
        }

        int playerId = NextFreePlayerSlot();
        _slots.Add(new LobbySlot
        {
            PeerId = peer,
            PlayerId = playerId,
            Name = name,
            FactionId = 0,
            Team = playerId < 0 ? -1 : playerId,
            Difficulty = AiDifficulty.Captain,
        });

        _transport.Send(peer, NetProtocol.Welcome(playerId, peer, playerId < 0 ? "observer" : ""), NetChannel.Ordered);
        Log("peer " + peer + " joined as " + (playerId < 0 ? "an observer" : "player " + playerId));

        // The scenario goes out immediately after the welcome, so a client cannot reach the
        // start message without the file the start message assumes it has.
        if (ScenarioJson.Length > 0)
        {
            _transport.Send(peer, NetProtocol.ScenarioBlob(ScenarioJson), NetChannel.Ordered);
            Log("sent the scenario to peer " + peer + " (" + ScenarioJson.Length + " bytes)");
        }

        BroadcastLobbyState();
        Raise(OnLobbyChanged);
    }

    /// <summary>Lowest unused player index, or -1 once the player slots are full (observer).</summary>
    private int NextFreePlayerSlot()
    {
        for (int candidate = 0; candidate < MaxPlayers; candidate++)
        {
            bool taken = false;
            for (int i = 0; i < _slots.Count; i++) if (_slots[i].PlayerId == candidate) taken = true;
            if (!taken) return candidate;
        }
        return -1;
    }

    public void SetSlot(int playerId, int factionId, int team)
    {
        if (!_isHost) return;
        for (int i = 0; i < _slots.Count; i++)
        {
            if (_slots[i].PlayerId != playerId) continue;
            LobbySlot slot = _slots[i];
            slot.FactionId = factionId;
            slot.Team = team;
            _slots[i] = slot;
        }
        BroadcastLobbyState();
        Raise(OnLobbyChanged);
    }

    public void AddAiSlot(int factionId, int team, AiDifficulty difficulty)
    {
        if (!_isHost) return;
        int playerId = NextFreePlayerSlot();
        if (playerId < 0) return;

        _slots.Add(new LobbySlot
        {
            PeerId = -1, PlayerId = playerId, Name = "AI " + difficulty,
            FactionId = factionId, Team = team, IsAi = true, Difficulty = difficulty, Ready = true,
        });
        BroadcastLobbyState();
        Raise(OnLobbyChanged);
    }

    /// <summary>
    /// Host: freeze the lobby into a MatchConfig and tell everyone to build it. Every client
    /// constructs the same Sim from the same 40-odd bytes, which is the whole point of keeping
    /// map generation deterministic and seed-driven.
    /// </summary>
    public MatchConfig StartMatch(ulong seed, int mapScriptId, int mapSize, int startDelayTicks)
    {
        if (!_isHost) return Config;

        // Player slots in ascending player id: the config array index IS the player id.
        _slots.Sort((a, b) => a.PlayerId.CompareTo(b.PlayerId));

        // RENUMBER before freezing. Someone leaving the lobby leaves a gap (0, 2), and a gap
        // would make config index 1 mean player 2 for the rest of the match. The renumbered
        // lobby is broadcast first so every client learns its new id before the match starts.
        int next = 0;
        for (int i = 0; i < _slots.Count; i++)
        {
            if (_slots[i].PlayerId < 0) continue;
            LobbySlot renumbered = _slots[i];
            renumbered.PlayerId = next++;
            _slots[i] = renumbered;
        }
        BroadcastLobbyState();
        for (int i = 0; i < _slots.Count; i++)
            if (_slots[i].PeerId == LocalPeerId) LocalPlayerId = _slots[i].PlayerId;

        List<PlayerSetup> setups = new List<PlayerSetup>();
        for (int i = 0; i < _slots.Count; i++)
        {
            if (_slots[i].PlayerId < 0) continue;         // observers take no seat in the sim
            PlayerSetup p = default;
            p.FactionId = _slots[i].FactionId;
            p.Team = _slots[i].Team;
            p.ColorIndex = _slots[i].PlayerId;
            p.IsAi = _slots[i].IsAi;
            p.AiDifficulty = _slots[i].Difficulty;
            setups.Add(p);
        }

        Config.Players = setups.ToArray();
        Config.Seed = seed;
        Config.MapScriptId = mapScriptId;
        Config.MapWidth = mapSize;
        Config.MapHeight = mapSize;
        Config.DevCheats = false;                          // never in a real match

        StartDelayTicks = startDelayTicks;
        _transport.Broadcast(NetProtocol.StartMatch(Config, startDelayTicks), NetChannel.Ordered);
        Started = true;
        Raise(OnStart, Config);
        return Config;
    }

    private void BroadcastLobbyState()
    {
        if (!_isHost) return;

        using (MemoryStream ms = new MemoryStream())
        using (BinaryWriter w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write((byte)NetMessage.LobbyState);
            w.Write(_slots.Count);
            for (int i = 0; i < _slots.Count; i++)
            {
                LobbySlot s = _slots[i];
                w.Write(s.PeerId);
                w.Write(s.PlayerId);
                w.Write(s.Name ?? "");
                w.Write(s.FactionId);
                w.Write(s.Team);
                w.Write(s.IsAi);
                w.Write((byte)s.Difficulty);
                w.Write(s.Ready);
            }
            w.Flush();
            // Full-state resend on every change: a lobby is tiny and diffing it would be a
            // second source of truth for no benefit.
            _transport.Broadcast(ms.ToArray(), NetChannel.Ordered);
        }
    }

    // ------------------------------------------------------------------ shared ---

    private void Handle(int fromPeer, byte[] data)
    {
        if (data.Length == 0) return;

        using (MemoryStream ms = new MemoryStream(data))
        using (BinaryReader r = new BinaryReader(ms, Encoding.UTF8, true))
        {
            NetMessage type = (NetMessage)r.ReadByte();
            switch (type)
            {
                case NetMessage.Hello:
                    if (_isHost) HandleHello(fromPeer, r);
                    break;

                case NetMessage.ScenarioBlob:
                {
                    if (_isHost) break;              // the host already has it
                    ScenarioJson = NetProtocol.ReadScenarioBlob(r);
                    Log("received the host scenario (" + ScenarioJson.Length + " bytes)");
                    Raise(OnLobbyChanged);
                    break;
                }

                case NetMessage.Welcome:
                {
                    int assigned = r.ReadInt32();
                    int assignedPeer = r.ReadInt32();
                    string reason = r.ReadString();

                    // Remember the peer id the host filed us under: it is how we find our own
                    // row after a renumbering, and a socket transport cannot tell us itself.
                    _localPeerId = assignedPeer;
                    TcpTransport? tcp = _transport as TcpTransport;
                    if (tcp != null) tcp.SetLocalPeerId(assignedPeer);

                    if (assigned == -2)
                    {
                        RejectionReason = reason;
                        Log("join refused: " + reason);
                    }
                    else
                    {
                        LocalPlayerId = assigned;
                        Log(assigned < 0 ? "joined as an observer" : "joined as player " + assigned);
                    }
                    Raise(OnLobbyChanged);
                    break;
                }

                case NetMessage.LobbyState:
                {
                    if (_isHost) break;
                    _slots.Clear();
                    int n = r.ReadInt32();
                    for (int i = 0; i < n; i++)
                    {
                        LobbySlot s = default;
                        s.PeerId = r.ReadInt32();
                        s.PlayerId = r.ReadInt32();
                        s.Name = r.ReadString();
                        s.FactionId = r.ReadInt32();
                        s.Team = r.ReadInt32();
                        s.IsAi = r.ReadBoolean();
                        s.Difficulty = (AiDifficulty)r.ReadByte();
                        s.Ready = r.ReadBoolean();
                        _slots.Add(s);
                    }

                    // Our own id can be renumbered when the lobby changes, so re-read it here
                    // rather than trusting the one Welcome handed out.
                    for (int i = 0; i < _slots.Count; i++)
                        if (_slots[i].PeerId == LocalPeerId) LocalPlayerId = _slots[i].PlayerId;

                    Raise(OnLobbyChanged);
                    break;
                }

                case NetMessage.StartMatch:
                {
                    if (_isHost) break;
                    int delay;
                    Config = NetProtocol.ReadStartMatch(r, out delay);
                    StartDelayTicks = delay;
                    Started = true;
                    Raise(OnStart, Config);
                    break;
                }
            }
        }
    }

    private static void Raise(Action? handler)
    {
        if (handler != null) handler();
    }

    private static void Raise(Action<MatchConfig>? handler, MatchConfig config)
    {
        if (handler != null) handler(config);
    }

    private void Log(string message)
    {
        Action<string>? handler = OnLog;
        if (handler != null) handler(message);
    }
}
