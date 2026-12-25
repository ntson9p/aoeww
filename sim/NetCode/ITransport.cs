using System;
using System.Collections.Generic;

namespace Entrenched.Net;

public enum NetChannel : byte
{
    /// <summary>Lobby, bundles and commands. Loss here is fatal to lockstep, so it must be reliable.</summary>
    Ordered = 0,
    /// <summary>Ping probes only. Losing one costs nothing.</summary>
    Unreliable = 1,
}

/// <summary>
/// Everything the netcode needs from a socket (M8-T2). Implementations: LoopbackTransport for
/// tests, a LiteNetLib adapter for real play, and a Facepunch/Steam adapter post-1.0.
///
/// <see cref="Poll"/> is pumped from the presentation frame loop and NEVER from inside a tick.
/// Cross-thread receive into the scheduler is a determinism-adjacent race farm (M8 pitfall 7).
/// </summary>
public interface ITransport
{
    void Send(int peerId, ReadOnlySpan<byte> data, NetChannel channel);
    void Broadcast(ReadOnlySpan<byte> data, NetChannel channel);

    event Action<int, byte[]>? OnReceive;
    event Action<int>? OnPeerJoin;
    event Action<int>? OnPeerLeave;

    void Poll();

    /// <summary>Peer ids currently connected, ascending.</summary>
    IReadOnlyList<int> Peers { get; }

    /// <summary>This endpoint's own peer id. The host is always 0.</summary>
    int LocalPeerId { get; }

    void Disconnect(int peerId);
    void Shutdown();
}

/// <summary>
/// An in-memory transport with DETERMINISTIC latency, jitter and loss (M8-T2).
///
/// Its randomness comes from a seeded generator, not the system clock, so a failing 8-client
/// jitter test reproduces exactly on the next run. That property is worth more than realism.
/// </summary>
public sealed class LoopbackTransport : ITransport
{
    internal struct Packet
    {
        public int From;
        public int To;
        public byte[] Data;
        public NetChannel Channel;
        public long DeliverAtMs;
        public long Sequence;
    }

    /// <summary>Every endpoint in the simulated network shares one hub.</summary>
    public sealed class Hub
    {
        public long NowMs;
        public int LatencyMs = 60;
        public int JitterMs;
        public int LossPercent;

        private ulong _rngState = 0x853C49E6748FEA9BUL;
        private long _sequence;
        internal readonly List<Packet> InFlight = new();
        internal readonly List<LoopbackTransport> Endpoints = new();

        public Hub() { }

        public Hub(int latencyMs, int jitterMs, int lossPercent, ulong seed)
        {
            LatencyMs = latencyMs;
            JitterMs = jitterMs;
            LossPercent = lossPercent;
            _rngState = seed | 1UL;
        }

        /// <summary>xorshift64*: deterministic, seeded, and nothing to do with the wall clock.</summary>
        internal int NextInt(int maxExclusive)
        {
            if (maxExclusive <= 1) return 0;
            _rngState ^= _rngState >> 12;
            _rngState ^= _rngState << 25;
            _rngState ^= _rngState >> 27;
            ulong value = _rngState * 2685821657736338717UL;
            return (int)((value >> 33) % (ulong)maxExclusive);
        }

        internal long NextSequence() => _sequence++;

        /// <summary>Advances the simulated clock and delivers everything now due, in send order.</summary>
        public void Advance(long deltaMs)
        {
            NowMs += deltaMs;

            // Deliver in (deliveryTime, sequence) order: a total order, so a replay of the test
            // sees the packets in exactly the same sequence every time.
            InFlight.Sort((a, b) =>
            {
                if (a.DeliverAtMs != b.DeliverAtMs) return a.DeliverAtMs < b.DeliverAtMs ? -1 : 1;
                return a.Sequence.CompareTo(b.Sequence);
            });

            int i = 0;
            while (i < InFlight.Count && InFlight[i].DeliverAtMs <= NowMs)
            {
                Packet p = InFlight[i];
                InFlight.RemoveAt(i);
                for (int e = 0; e < Endpoints.Count; e++)
                    if (Endpoints[e].LocalPeerId == p.To) Endpoints[e].Deliver(p.From, p.Data);
            }
        }
    }

    private readonly Hub _hub;
    private readonly List<int> _peers = new();
    private readonly List<byte[]> _pending = new();
    private readonly List<int> _pendingFrom = new();

    public int LocalPeerId { get; }
    public IReadOnlyList<int> Peers => _peers;

    public event Action<int, byte[]>? OnReceive;
    public event Action<int>? OnPeerJoin;
    public event Action<int>? OnPeerLeave;

    private bool _linkDown;

    public LoopbackTransport(Hub hub, int localPeerId)
    {
        _hub = hub;
        LocalPeerId = localPeerId;
        _hub.Endpoints.Add(this);
    }

    /// <summary>Connects every endpoint currently on the hub to every other one.</summary>
    public static void ConnectAll(Hub hub)
    {
        for (int a = 0; a < hub.Endpoints.Count; a++)
        {
            for (int b = 0; b < hub.Endpoints.Count; b++)
            {
                if (a == b) continue;
                LoopbackTransport endpoint = hub.Endpoints[a];
                int other = hub.Endpoints[b].LocalPeerId;
                if (!endpoint._peers.Contains(other))
                {
                    endpoint._peers.Add(other);
                    endpoint._peers.Sort();
                    Action<int>? join = endpoint.OnPeerJoin;
                    if (join != null) join(other);
                }
            }
        }
    }

    /// <summary>Simulates a cable being pulled: sends are dropped until the link comes back.</summary>
    public void SetLinkDown(bool down) => _linkDown = down;

    public void Send(int peerId, ReadOnlySpan<byte> data, NetChannel channel)
    {
        if (_linkDown) return;

        // The unreliable channel is the only one allowed to lose a packet: dropping a bundle
        // would stall lockstep forever rather than degrade it.
        if (channel == NetChannel.Unreliable && _hub.LossPercent > 0
            && _hub.NextInt(100) < _hub.LossPercent) return;

        int jitter = _hub.JitterMs > 0 ? _hub.NextInt(_hub.JitterMs * 2 + 1) - _hub.JitterMs : 0;

        Packet p;
        p.From = LocalPeerId;
        p.To = peerId;
        p.Data = data.ToArray();
        p.Channel = channel;
        p.DeliverAtMs = _hub.NowMs + Math.Max(1, _hub.LatencyMs + jitter);
        p.Sequence = _hub.NextSequence();
        _hub.InFlight.Add(p);
    }

    public void Broadcast(ReadOnlySpan<byte> data, NetChannel channel)
    {
        for (int i = 0; i < _peers.Count; i++) Send(_peers[i], data, channel);
    }

    internal void Deliver(int from, byte[] data)
    {
        _pending.Add(data);
        _pendingFrom.Add(from);
    }

    public void Poll()
    {
        if (_pending.Count == 0) return;
        Action<int, byte[]>? handler = OnReceive;
        for (int i = 0; i < _pending.Count; i++)
            if (handler != null) handler(_pendingFrom[i], _pending[i]);
        _pending.Clear();
        _pendingFrom.Clear();
    }

    public void Disconnect(int peerId)
    {
        if (_peers.Remove(peerId))
        {
            Action<int>? leave = OnPeerLeave;
            if (leave != null) leave(peerId);
        }
    }

    public void Shutdown()
    {
        _peers.Clear();
        _pending.Clear();
        _pendingFrom.Clear();
    }
}
