using System;
using System.Collections.Generic;
using System.Threading;
using Entrenched.Net;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// The TCP transport over loopback (M8-T2).
///
/// These tests open real sockets on 127.0.0.1, which is the one thing the LoopbackTransport
/// suite cannot cover: framing, partial reads, connection lifecycle. Everything ABOVE the
/// transport is tested without sockets, and deliberately so.
///
/// A build agent that forbids listening is not a failing build. Every test here bails out with
/// a console note if it cannot bind, because a test that fails for reasons unrelated to the code
/// teaches people to ignore test failures.
/// </summary>
[Trait("kind", "net")]
public class TcpTransportTests
{
    /// <summary>Ports are picked high and varied per test so a leftover socket cannot collide.</summary>
    private const int BasePort = 47600;

    private static bool TryPair(int port, out TcpTransport host, out TcpTransport client)
    {
        host = null!;
        client = null!;

        string error;
        TcpTransport? h = TcpTransport.Host(port, out error);
        if (h == null)
        {
            Console.WriteLine("SKIPPED: cannot listen on " + port + " (" + error + ")");
            return false;
        }

        TcpTransport? c = TcpTransport.Connect("127.0.0.1", port, out error);
        if (c == null)
        {
            h.Shutdown();
            Console.WriteLine("SKIPPED: cannot connect (" + error + ")");
            return false;
        }

        host = h;
        client = c;
        return true;
    }

    /// <summary>
    /// Pumps both ends until a condition holds. Poll-and-sleep rather than a blocking wait,
    /// because that is exactly how the game drives it: from a frame loop, never from a thread.
    /// </summary>
    private static bool Pump(TcpTransport a, TcpTransport b, Func<bool> until, int millis = 3000)
    {
        for (int i = 0; i < millis / 5; i++)
        {
            a.Poll();
            b.Poll();
            if (until()) return true;
            Thread.Sleep(5);
        }
        return false;
    }

    [Fact]
    public void ClientConnectsAndBothSidesSeeThePeer()
    {
        TcpTransport host, client;
        if (!TryPair(BasePort, out host, out client)) return;

        try
        {
            bool hostSawJoin = false, clientSawJoin = false;
            host.OnPeerJoin += _ => hostSawJoin = true;
            client.OnPeerJoin += _ => clientSawJoin = true;

            Assert.True(Pump(host, client, () => hostSawJoin && clientSawJoin),
                        "neither side reported the connection within three seconds");

            Assert.Single(host.Peers);
            Assert.Single(client.Peers);
            Assert.Equal(0, host.LocalPeerId);
        }
        finally
        {
            client.Shutdown();
            host.Shutdown();
        }
    }

    [Fact]
    public void MessagesArriveWholeAndInOrder()
    {
        TcpTransport host, client;
        if (!TryPair(BasePort + 1, out host, out client)) return;

        try
        {
            List<byte[]> received = new List<byte[]>();
            client.OnReceive += (peer, data) => received.Add(data);

            Assert.True(Pump(host, client, () => host.Peers.Count == 1 && client.Peers.Count == 1));

            // Sizes chosen to straddle a single read: the last one is far larger than the
            // transport's receive scratch buffer, so it MUST arrive across several reads.
            int[] sizes = { 1, 7, 64, 1500, 200000 };
            for (int i = 0; i < sizes.Length; i++)
            {
                byte[] payload = new byte[sizes[i]];
                for (int k = 0; k < payload.Length; k++) payload[k] = (byte)((i * 31 + k) & 0xFF);
                host.Send(host.Peers[0], payload, NetChannel.Ordered);
            }

            Assert.True(Pump(host, client, () => received.Count == sizes.Length),
                        "expected " + sizes.Length + " messages, got " + received.Count);

            for (int i = 0; i < sizes.Length; i++)
            {
                Assert.Equal(sizes[i], received[i].Length);
                for (int k = 0; k < received[i].Length; k++)
                    Assert.Equal((byte)((i * 31 + k) & 0xFF), received[i][k]);
            }
        }
        finally
        {
            client.Shutdown();
            host.Shutdown();
        }
    }

    [Fact]
    public void ADisconnectRaisesPeerLeaveOnTheOtherSide()
    {
        TcpTransport host, client;
        if (!TryPair(BasePort + 2, out host, out client)) return;

        try
        {
            Assert.True(Pump(host, client, () => host.Peers.Count == 1 && client.Peers.Count == 1));

            bool hostSawLeave = false;
            host.OnPeerLeave += _ => hostSawLeave = true;

            client.Shutdown();

            for (int i = 0; i < 600 && !hostSawLeave; i++)
            {
                host.Poll();
                Thread.Sleep(5);
            }

            Assert.True(hostSawLeave, "the host never noticed the client leaving");
            Assert.Empty(host.Peers);
        }
        finally
        {
            host.Shutdown();
        }
    }

    [Fact]
    public void ACommandSurvivesTheWire()
    {
        // The transport moves bytes; this checks that what the netcode actually sends survives
        // the trip, which is the only property that matters to lockstep.
        TcpTransport host, client;
        if (!TryPair(BasePort + 3, out host, out client)) return;

        try
        {
            byte[]? got = null;
            client.OnReceive += (peer, data) => got = data;

            Assert.True(Pump(host, client, () => host.Peers.Count == 1 && client.Peers.Count == 1));

            MoveCommand sent = new MoveCommand
            {
                PlayerId = 3,
                Units = new[] { new EntityId(4, 1), new EntityId(9, 2) },
                Target = FixVec2.TileCenter(17, 23),
                Kind = MoveOrderKind.AttackMove,
                Formation = Formation.Line,
            };

            List<Command> one = new List<Command> { sent };
            host.Send(host.Peers[0], NetProtocol.TickBundle(140, one), NetChannel.Ordered);

            Assert.True(Pump(host, client, () => got != null), "the bundle never arrived");

            // Same shape the scheduler uses: a message-type byte, then the payload.
            List<Command> back = new List<Command>();
            int tick;
            using (System.IO.MemoryStream ms = new System.IO.MemoryStream(got!))
            using (System.IO.BinaryReader r = new System.IO.BinaryReader(ms, System.Text.Encoding.UTF8, true))
            {
                Assert.Equal((byte)NetMessage.TickBundle, r.ReadByte());
                Assert.True(NetProtocol.ReadTickBundle(r, back, out tick));
            }

            Assert.Equal(140, tick);
            Assert.Single(back);

            MoveCommand decoded = Assert.IsType<MoveCommand>(back[0]);
            Assert.Equal(sent.PlayerId, decoded.PlayerId);
            Assert.Equal(sent.Units.Length, decoded.Units.Length);
            Assert.Equal(sent.Target.X.Raw, decoded.Target.X.Raw);
            Assert.Equal(sent.Kind, decoded.Kind);
        }
        finally
        {
            client.Shutdown();
            host.Shutdown();
        }
    }
}
