using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace Entrenched.Net;

/// <summary>
/// Direct-IP transport over TCP (M8-T2, M8-T6), built entirely on the BCL — no package
/// reference, nothing to restore, nothing to go stale.
///
/// WHY TCP FOR A LOCKSTEP RTS
/// --------------------------
/// The usual objection is head-of-line blocking, and it is a real cost for a shooter. It is the
/// wrong worry here. Lockstep needs EVERY command byte, in order: a dropped command is not a
/// dropped position update that the next packet corrects, it is a desync. Both of this
/// transport's channels are declared reliable-ordered in <see cref="NetChannel"/> for exactly
/// that reason, so the unreliable channel a UDP library exists to provide would carry nothing
/// but ping probes.
///
/// What is left is a 20 Hz stream of small bundles with an input delay already budgeted in ticks
/// — precisely the traffic TCP handles well, once Nagle is off. TCP_NODELAY is not optional
/// here: with it on, the kernel would sit on a 40-byte bundle waiting for a friend, and the
/// input delay the scheduler carefully budgeted would be spent in a send buffer.
///
/// A UDP transport with its own reliability layer remains the right answer for internet play at
/// scale and is a drop-in behind <see cref="ITransport"/>. This is what ships for LAN and
/// direct-IP, and it is the thing that can be tested without a subscription to anything.
///
/// FRAMING
/// -------
/// TCP is a byte stream and the netcode speaks in messages, so every payload is prefixed with a
/// 4-byte little-endian length. Anything larger than <see cref="MaxMessageBytes"/> is refused
/// rather than allocated: a length prefix is the first thing a hostile peer would lie about.
///
/// THREADING
/// ---------
/// Sockets are polled, never threaded into the scheduler. <see cref="Poll"/> is called from the
/// presentation frame loop and every event is raised inside it, on the caller's thread. A
/// receive callback firing on a socket thread while a tick is running is a determinism-adjacent
/// race farm (M8 pitfall 7), and no amount of locking makes it a good idea.
/// </summary>
public sealed class TcpTransport : ITransport
{
    /// <summary>Bigger than any bundle and bigger than a scenario file; smaller than a memory attack.</summary>
    public const int MaxMessageBytes = 8 * 1024 * 1024;

    private const int HeaderBytes = 4;

    private sealed class Peer
    {
        public int Id;
        public Socket Socket = null!;

        /// <summary>Bytes received but not yet forming a whole message.</summary>
        public byte[] Buffer = new byte[16 * 1024];
        public int Length;

        public bool Dead;
    }

    private readonly List<Peer> _peers = new();
    private readonly List<int> _peerIds = new();
    private readonly byte[] _scratch = new byte[64 * 1024];

    private Socket? _listener;
    private int _nextPeerId = 1;

    /// <summary>Client only: the connect is still in flight and Poll has to finish it.</summary>
    private bool _connecting;

    public event Action<int, byte[]>? OnReceive;
    public event Action<int>? OnPeerJoin;
    public event Action<int>? OnPeerLeave;

    public IReadOnlyList<int> Peers => _peerIds;
    public int LocalPeerId { get; private set; }

    /// <summary>True on the endpoint that accepted the connections.</summary>
    public bool IsHost { get; private set; }

    /// <summary>Set when the transport gave up; the lobby shows it rather than hanging.</summary>
    public string LastError { get; private set; } = "";

    // ------------------------------------------------------------------ set-up ---

    /// <summary>Starts listening. The host is always peer 0 (M8: the host is the authority).</summary>
    public static TcpTransport? Host(int port, out string error)
    {
        error = "";
        TcpTransport transport = new TcpTransport { IsHost = true, LocalPeerId = 0 };

        try
        {
            Socket listener = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp);
            // Dual-mode so one listener serves IPv4 and IPv6 callers; a LAN game should not care.
            listener.DualMode = true;
            listener.Bind(new IPEndPoint(IPAddress.IPv6Any, port));
            listener.Listen(16);
            listener.Blocking = false;
            transport._listener = listener;
        }
        catch (SocketException ex)
        {
            error = "could not listen on port " + port + ": " + ex.Message;
            return null;
        }

        return transport;
    }

    /// <summary>
    /// Connects to a host. The returned transport is USABLE IMMEDIATELY but not yet connected;
    /// <see cref="Poll"/> raises OnPeerJoin(0) when the handshake completes. A connect that
    /// blocks the frame loop for a thirty-second TCP timeout is worse than one that reports.
    /// </summary>
    public static TcpTransport? Connect(string host, int port, out string error)
    {
        error = "";
        TcpTransport transport = new TcpTransport { IsHost = false, LocalPeerId = -1 };

        IPAddress[] addresses;
        try
        {
            addresses = Dns.GetHostAddresses(host);
        }
        catch (SocketException ex)
        {
            error = "cannot resolve '" + host + "': " + ex.Message;
            return null;
        }

        if (addresses.Length == 0)
        {
            error = "cannot resolve '" + host + "'";
            return null;
        }

        try
        {
            Socket socket = new Socket(addresses[0].AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            socket.NoDelay = true;
            socket.Blocking = false;

            try
            {
                socket.Connect(new IPEndPoint(addresses[0], port));
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.WouldBlock ||
                                             ex.SocketErrorCode == SocketError.InProgress)
            {
                // Expected on a non-blocking socket: Poll finishes the handshake.
            }

            Peer peer = new Peer { Id = 0, Socket = socket };
            transport._peers.Add(peer);
            transport._connecting = true;
            transport.RebuildPeerIds();
        }
        catch (SocketException ex)
        {
            error = "could not connect to " + host + ":" + port + ": " + ex.Message;
            return null;
        }

        return transport;
    }

    /// <summary>
    /// The host assigns the client its peer id, so the client learns its own id from the lobby
    /// rather than guessing. Called by the lobby once the handshake has been accepted.
    /// </summary>
    public void SetLocalPeerId(int peerId) => LocalPeerId = peerId;

    // -------------------------------------------------------------------- send ---

    public void Send(int peerId, ReadOnlySpan<byte> data, NetChannel channel)
    {
        Peer? peer = Find(peerId);
        if (peer == null || peer.Dead) return;
        SendTo(peer, data);
    }

    public void Broadcast(ReadOnlySpan<byte> data, NetChannel channel)
    {
        for (int i = 0; i < _peers.Count; i++)
        {
            if (_peers[i].Dead) continue;
            SendTo(_peers[i], data);
        }
    }

    private void SendTo(Peer peer, ReadOnlySpan<byte> data)
    {
        if (data.Length > MaxMessageBytes) { Kill(peer, "outgoing message too large"); return; }

        byte[] framed = new byte[HeaderBytes + data.Length];
        framed[0] = (byte)(data.Length & 0xFF);
        framed[1] = (byte)((data.Length >> 8) & 0xFF);
        framed[2] = (byte)((data.Length >> 16) & 0xFF);
        framed[3] = (byte)((data.Length >> 24) & 0xFF);
        data.CopyTo(new Span<byte>(framed, HeaderBytes, data.Length));

        int sent = 0;
        while (sent < framed.Length)
        {
            try
            {
                int n = peer.Socket.Send(framed, sent, framed.Length - sent, SocketFlags.None);
                if (n <= 0) { Kill(peer, "send returned " + n); return; }
                sent += n;
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.WouldBlock)
            {
                // The kernel buffer is full. Waiting here would stall the frame loop, so wait
                // for writability instead — bounded, because a peer that cannot absorb a
                // 20 Hz bundle stream is a peer that has already left.
                if (!peer.Socket.Poll(2000, SelectMode.SelectWrite))
                {
                    Kill(peer, "send buffer full for 2 ms; peer is not draining");
                    return;
                }
            }
            catch (SocketException ex)
            {
                Kill(peer, "send failed: " + ex.Message);
                return;
            }
            catch (ObjectDisposedException)
            {
                Kill(peer, "socket disposed");
                return;
            }
        }
    }

    // -------------------------------------------------------------------- poll ---

    public void Poll()
    {
        FinishConnect();
        AcceptNew();

        for (int i = 0; i < _peers.Count; i++)
        {
            Peer peer = _peers[i];
            if (peer.Dead) continue;
            Receive(peer);
        }

        Reap();
    }

    /// <summary>
    /// A non-blocking connect completes asynchronously: the socket becomes writable on success
    /// and errored on refusal. Polling for that here is what keeps a thirty-second TCP timeout
    /// out of the frame loop.
    /// </summary>
    private void FinishConnect()
    {
        if (!_connecting || _peers.Count == 0) return;

        Peer peer = _peers[0];
        try
        {
            if (peer.Socket.Poll(0, SelectMode.SelectError))
            {
                _connecting = false;
                Kill(peer, "connection refused");
                Reap();
                return;
            }

            if (!peer.Socket.Poll(0, SelectMode.SelectWrite)) return;
        }
        catch (SocketException ex)
        {
            _connecting = false;
            Kill(peer, "connect failed: " + ex.Message);
            Reap();
            return;
        }
        catch (ObjectDisposedException)
        {
            _connecting = false;
            return;
        }

        _connecting = false;
        if (OnPeerJoin != null) OnPeerJoin(peer.Id);
    }

    /// <summary>True while a client connect is still in flight; the lobby shows "connecting".</summary>
    public bool IsConnecting => _connecting;

    private void AcceptNew()
    {
        if (_listener == null) return;

        while (true)
        {
            Socket accepted;
            try
            {
                if (!_listener.Poll(0, SelectMode.SelectRead)) return;
                accepted = _listener.Accept();
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.WouldBlock)
            {
                return;
            }
            catch (SocketException ex)
            {
                LastError = "accept failed: " + ex.Message;
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            accepted.NoDelay = true;
            accepted.Blocking = false;

            Peer peer = new Peer { Id = _nextPeerId++, Socket = accepted };
            _peers.Add(peer);
            RebuildPeerIds();

            if (OnPeerJoin != null) OnPeerJoin(peer.Id);
        }
    }

    private void Receive(Peer peer)
    {
        while (true)
        {
            int read;
            try
            {
                if (!peer.Socket.Poll(0, SelectMode.SelectRead)) break;
                read = peer.Socket.Receive(_scratch, 0, _scratch.Length, SocketFlags.None);
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.WouldBlock)
            {
                break;
            }
            catch (SocketException ex)
            {
                Kill(peer, "receive failed: " + ex.Message);
                return;
            }
            catch (ObjectDisposedException)
            {
                Kill(peer, "socket disposed");
                return;
            }

            if (read <= 0) { Kill(peer, "peer closed the connection"); return; }

            Append(peer, _scratch, read);
            if (peer.Dead) return;
            if (!DrainMessages(peer)) return;
        }
    }

    private void Append(Peer peer, byte[] data, int count)
    {
        if (peer.Length + count > peer.Buffer.Length)
        {
            int size = peer.Buffer.Length;
            while (size < peer.Length + count) size *= 2;
            if (size > MaxMessageBytes + HeaderBytes)
            {
                Kill(peer, "peer sent more than one message can hold");
                return;
            }
            byte[] grown = new byte[size];
            Array.Copy(peer.Buffer, grown, peer.Length);
            peer.Buffer = grown;
        }

        Array.Copy(data, 0, peer.Buffer, peer.Length, count);
        peer.Length += count;
    }

    /// <summary>Pulls every whole message out of the buffer. False when the peer was killed.</summary>
    private bool DrainMessages(Peer peer)
    {
        while (peer.Length >= HeaderBytes)
        {
            int length = peer.Buffer[0]
                       | (peer.Buffer[1] << 8)
                       | (peer.Buffer[2] << 16)
                       | (peer.Buffer[3] << 24);

            // The length prefix is the first thing a hostile peer would lie about.
            if (length < 0 || length > MaxMessageBytes)
            {
                Kill(peer, "declared a message length of " + length);
                return false;
            }

            if (peer.Length < HeaderBytes + length) return true;

            byte[] message = new byte[length];
            Array.Copy(peer.Buffer, HeaderBytes, message, 0, length);

            int remaining = peer.Length - HeaderBytes - length;
            if (remaining > 0) Array.Copy(peer.Buffer, HeaderBytes + length, peer.Buffer, 0, remaining);
            peer.Length = remaining;

            if (OnReceive != null) OnReceive(peer.Id, message);
        }
        return true;
    }

    // ------------------------------------------------------------------- teardown ---

    public void Disconnect(int peerId)
    {
        Peer? peer = Find(peerId);
        if (peer == null) return;
        Kill(peer, "disconnected locally");
        Reap();
    }

    public void Shutdown()
    {
        for (int i = 0; i < _peers.Count; i++) Close(_peers[i].Socket);
        _peers.Clear();
        _peerIds.Clear();

        if (_listener != null) Close(_listener);
        _listener = null;
    }

    private void Kill(Peer peer, string reason)
    {
        if (peer.Dead) return;
        peer.Dead = true;
        LastError = "peer " + peer.Id + ": " + reason;
        Close(peer.Socket);
    }

    private static void Close(Socket socket)
    {
        try
        {
            socket.Close();
        }
        catch (SocketException)
        {
            // Closing a socket that is already gone is not an error worth propagating.
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// Removes dead peers AFTER the receive pass, so a peer that dies while its own messages are
    /// being delivered does not mutate the list mid-iteration.
    /// </summary>
    private void Reap()
    {
        bool changed = false;
        for (int i = _peers.Count - 1; i >= 0; i--)
        {
            if (!_peers[i].Dead) continue;
            int id = _peers[i].Id;
            _peers.RemoveAt(i);
            changed = true;
            if (OnPeerLeave != null) OnPeerLeave(id);
        }
        if (changed) RebuildPeerIds();
    }

    private Peer? Find(int peerId)
    {
        for (int i = 0; i < _peers.Count; i++)
            if (_peers[i].Id == peerId) return _peers[i];
        return null;
    }

    /// <summary>Ascending, always: peer order is iteration order and iteration order is spec.</summary>
    private void RebuildPeerIds()
    {
        _peerIds.Clear();
        for (int i = 0; i < _peers.Count; i++)
            if (!_peers[i].Dead) _peerIds.Add(_peers[i].Id);
        _peerIds.Sort();
    }
}
