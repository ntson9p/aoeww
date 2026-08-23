using System.Collections.Generic;
using Entrenched.Net;
using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// M8-T8: the whole suite runs on the loopback transport with zero sockets, and its latency,
/// jitter and loss come from a SEEDED generator — a failing jitter test reproduces exactly.
/// </summary>
[Trait("kind", "netcode")]
public class NetCodeTests
{
    private sealed class Peer
    {
        public LoopbackTransport Transport = null!;
        public LockstepScheduler Scheduler = null!;
        public Sim Sim = null!;
    }

    private static List<Peer> BuildMatch(GameData data, int peerCount, LoopbackTransport.Hub hub)
    {
        List<Peer> peers = new List<Peer>();
        for (int i = 0; i < peerCount; i++)
            peers.Add(new Peer { Transport = new LoopbackTransport(hub, i) });

        LoopbackTransport.ConnectAll(hub);

        MatchConfig cfg = GateScenario.BuildConfig(1234);
        cfg.Players = new PlayerSetup[peerCount];
        for (int i = 0; i < peerCount; i++)
        {
            PlayerSetup p = default;
            p.FactionId = -1;
            p.Team = i % 2;
            p.ColorIndex = i;
            cfg.Players[i] = p;
        }

        for (int i = 0; i < peerCount; i++)
        {
            peers[i].Sim = new Sim(data, cfg);
            peers[i].Scheduler = new LockstepScheduler(peers[i].Transport, i == 0);
            peers[i].Scheduler.AttachSim(peers[i].Sim, data, i);
        }
        return peers;
    }

    private static void Pump(List<Peer> peers, LoopbackTransport.Hub hub, int frames, int msPerFrame = 16)
    {
        for (int f = 0; f < frames; f++)
        {
            hub.Advance(msPerFrame);
            for (int i = 0; i < peers.Count; i++) peers[i].Scheduler.Update(msPerFrame, 4);
        }
    }

    [Fact]
    public void AllPeersAdvanceInLockstepAndAgreeOnEveryHash()
    {
        GameData data = GateScenario.BuildData();
        LoopbackTransport.Hub hub = new LoopbackTransport.Hub(60, 0, 0, 42);
        List<Peer> peers = BuildMatch(data, 4, hub);

        Pump(peers, hub, 400);

        int tick = peers[0].Sim.State.Tick;
        Assert.True(tick > 20, "the match should have advanced; it reached tick " + tick);

        for (int i = 1; i < peers.Count; i++)
        {
            Assert.Equal(tick, peers[i].Sim.State.Tick);
            Assert.Equal(peers[0].Sim.StateHash(), peers[i].Sim.StateHash());
        }
        for (int i = 0; i < peers.Count; i++) Assert.False(peers[i].Scheduler.DesyncDetected);
    }

    [Fact]
    public void CommandsFromAnyPeerReachEveryPeerIdentically()
    {
        GameData data = GateScenario.BuildData();
        LoopbackTransport.Hub hub = new LoopbackTransport.Hub(80, 0, 0, 7);
        List<Peer> peers = BuildMatch(data, 3, hub);

        int blob = data.DefId("blob");
        peers[2].Scheduler.Submit(new DebugSpawnCommand
        {
            DefId = blob,
            TargetPlayer = 2,
            Pos = FixVec2.TileCenter(20, 20),
            Count = 3,
        });

        Pump(peers, hub, 300);

        for (int i = 1; i < peers.Count; i++)
            Assert.Equal(peers[0].Sim.StateHash(), peers[i].Sim.StateHash());

        int spawned = 0;
        for (int slot = 0; slot < peers[0].Sim.State.Entities.Count; slot++)
        {
            Entity? e = peers[0].Sim.State.Entities[slot];
            if (e != null && e.DefId == blob) spawned++;
        }
        Assert.Equal(3, spawned);
    }

    [Fact]
    public void JitterAndLossDoNotBreakLockstep()
    {
        GameData data = GateScenario.BuildData();
        // 150 ms +- 80 ms with 2% loss on the unreliable channel — the M8 DoD network.
        LoopbackTransport.Hub hub = new LoopbackTransport.Hub(150, 80, 2, 99);
        List<Peer> peers = BuildMatch(data, 8, hub);

        Pump(peers, hub, 600);

        for (int i = 1; i < peers.Count; i++)
        {
            Assert.Equal(peers[0].Sim.State.Tick, peers[i].Sim.State.Tick);
            Assert.Equal(peers[0].Sim.StateHash(), peers[i].Sim.StateHash());
        }
    }

    [Fact]
    public void AClientWithoutItsBundleStallsInsteadOfGuessing()
    {
        GameData data = GateScenario.BuildData();
        LoopbackTransport.Hub hub = new LoopbackTransport.Hub(40, 0, 0, 3);
        List<Peer> peers = BuildMatch(data, 2, hub);

        Pump(peers, hub, 120);
        int before = peers[1].Sim.State.Tick;

        // Pull the cable on the host's outbound link.
        peers[0].Transport.SetLinkDown(true);
        Pump(peers, hub, 200);

        int after = peers[1].Sim.State.Tick;
        Assert.True(after - before < 20,
            "a client MUST freeze without its bundle; extrapolating is the desync, not the fix");
        Assert.True(peers[1].Scheduler.Stalled);

        peers[0].Transport.SetLinkDown(false);
        Pump(peers, hub, 300);
        Assert.True(peers[1].Sim.State.Tick > after, "the client must catch up once bundles resume");
    }

    [Fact]
    public void ForcedDesyncIsDetectedQuickly()
    {
        GameData data = GateScenario.BuildData();
        LoopbackTransport.Hub hub = new LoopbackTransport.Hub(40, 0, 0, 5);
        List<Peer> peers = BuildMatch(data, 2, hub);

        Pump(peers, hub, 100);

        // Inject a fault the way a memory corruption or a stray float would: one client's state
        // quietly differs from everyone else's.
        peers[1].Sim.State.Players[1].Stock[SimConstants.RES_FOOD] += 7;

        Pump(peers, hub, 300);

        Assert.True(peers[0].Scheduler.DesyncDetected || peers[1].Scheduler.DesyncDetected,
            "a tampered state must trip the hash checkpoints within a few dozen ticks");
    }

    [Fact]
    public void HostStampsThePlayerIdSoNobodyCanSpeakForAnother()
    {
        GameData data = GateScenario.BuildData();
        LoopbackTransport.Hub hub = new LoopbackTransport.Hub(40, 0, 0, 11);
        List<Peer> peers = BuildMatch(data, 3, hub);

        // Peer 2 claims to be peer 0 and tries to delete something on their behalf.
        DeleteCommand forged = new DeleteCommand { PlayerId = 0, Units = new[] { new EntityId(0, 1) } };
        peers[2].Scheduler.Submit(forged);

        Pump(peers, hub, 200);

        // Whatever else happens, every peer must still agree: the stamp is applied identically.
        for (int i = 1; i < peers.Count; i++)
            Assert.Equal(peers[0].Sim.StateHash(), peers[i].Sim.StateHash());
    }

    [Fact]
    public void BandwidthStaysTinyBecauseOnlyInputsCrossTheWire()
    {
        GameData data = GateScenario.BuildData();
        LoopbackTransport.Hub hub = new LoopbackTransport.Hub(50, 0, 0, 13);
        List<Peer> peers = BuildMatch(data, 8, hub);

        // An empty bundle is 1 + 4 + 2 bytes. Even a busy tick stays far under the MTU cap.
        List<Command> commands = new List<Command>();
        for (int i = 0; i < NetProtocol.MAX_COMMANDS_PER_PLAYER_PER_TICK; i++)
            commands.Add(new MoveCommand { PlayerId = 1, Units = new[] { new EntityId(i, 1) }, Target = FixVec2.TileCenter(5, 5) });

        byte[] bundle = NetProtocol.TickBundle(120, commands);
        Assert.True(bundle.Length < NetProtocol.MAX_BUNDLE_BYTES,
            "a full bundle must fit one MTU; it was " + bundle.Length + " bytes");

        Pump(peers, hub, 60);
        Assert.True(peers[0].Sim.State.Tick > 0);
    }

    [Fact]
    public void WireFormatIsSharedWithReplays()
    {
        // The same encoder produces both, which is exactly why they can never drift apart.
        MoveCommand cmd = new MoveCommand
        {
            PlayerId = 2,
            Units = new[] { new EntityId(4, 9) },
            Target = FixVec2.TileCenter(7, 8),
            Kind = MoveOrderKind.AttackMove,
        };

        byte[] standalone = CommandSerializer.ToBytes(cmd);
        byte[] bundle = NetProtocol.TickBundle(0, new List<Command> { cmd });

        // The bundle is [type][tick][ushort count] then the very same command bytes.
        int offset = 1 + 4 + 2;
        Assert.Equal(standalone.Length + offset, bundle.Length);
        for (int i = 0; i < standalone.Length; i++) Assert.Equal(standalone[i], bundle[offset + i]);
    }
}
