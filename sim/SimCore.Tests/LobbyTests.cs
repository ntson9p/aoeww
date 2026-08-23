using System.Collections.Generic;
using Entrenched.Net;
using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// Lobby, handshake gate and observers (M8-T6/T7).
///
/// The handshake is the load-bearing part: a client with different content MUST be refused at
/// join time with a message naming the problem, because the alternative is a match that starts
/// happily and desyncs ten minutes later somewhere unrelated.
/// </summary>
[Trait("kind", "netcode")]
public class LobbyTests
{
    private static void Pump(LoopbackTransport.Hub hub, int rounds, params NetLobby[] lobbies)
    {
        for (int r = 0; r < rounds; r++)
        {
            hub.Advance(20);
            for (int i = 0; i < lobbies.Length; i++) lobbies[i].Poll();
        }
    }

    [Fact]
    public void ClientsJoinAndReceiveThePlayerSlots()
    {
        ulong checksum = GateScenario.BuildData().DataChecksum;
        LoopbackTransport.Hub hub = new LoopbackTransport.Hub(30, 0, 0, 1);

        LoopbackTransport hostT = new LoopbackTransport(hub, 0);
        LoopbackTransport clientA = new LoopbackTransport(hub, 1);
        LoopbackTransport clientB = new LoopbackTransport(hub, 2);
        LoopbackTransport.ConnectAll(hub);

        NetLobby host = new NetLobby(hostT, true, checksum);
        NetLobby a = new NetLobby(clientA, false, checksum);
        NetLobby b = new NetLobby(clientB, false, checksum);

        a.SendHello();
        b.SendHello();
        Pump(hub, 20, host, a, b);

        Assert.Equal(3, host.Slots.Count);
        Assert.True(a.LocalPlayerId >= 0, "client A should have a seat, got " + a.LocalPlayerId);
        Assert.True(b.LocalPlayerId >= 0, "client B should have a seat, got " + b.LocalPlayerId);
        Assert.NotEqual(a.LocalPlayerId, b.LocalPlayerId);
        Assert.Equal("", a.RejectionReason);
    }

    [Fact]
    public void TheHostSendsItsScenarioToEveryClientThatJoins()
    {
        // M9-T5. The client must have the file BEFORE the start message, or it would be asked
        // to build a match from a scenario it has never seen.
        ulong checksum = GateScenario.BuildData().DataChecksum;
        LoopbackTransport.Hub hub = new LoopbackTransport.Hub(30, 0, 0, 7);

        LoopbackTransport hostT = new LoopbackTransport(hub, 0);
        LoopbackTransport clientT = new LoopbackTransport(hub, 1);
        LoopbackTransport.ConnectAll(hub);

        NetLobby host = new NetLobby(hostT, true, checksum);
        NetLobby client = new NetLobby(clientT, false, checksum);

        const string scenario = "{ \"id\": \"transferred\", \"map\": { \"width\": 64, \"height\": 64 } }";
        host.ScenarioJson = scenario;

        client.SendHello();
        Pump(hub, 20, host, client);

        Assert.Equal(scenario, client.ScenarioJson);
        Assert.True(client.LocalPlayerId >= 0);
    }

    [Fact]
    public void AClientJoiningAGeneratedMapReceivesNoScenario()
    {
        // The absence of a scenario has to be a real state, not an empty file: a client that
        // received an empty string and treated it as "a scenario" would build a blank map.
        ulong checksum = GateScenario.BuildData().DataChecksum;
        LoopbackTransport.Hub hub = new LoopbackTransport.Hub(30, 0, 0, 8);

        LoopbackTransport hostT = new LoopbackTransport(hub, 0);
        LoopbackTransport clientT = new LoopbackTransport(hub, 1);
        LoopbackTransport.ConnectAll(hub);

        NetLobby host = new NetLobby(hostT, true, checksum);
        NetLobby client = new NetLobby(clientT, false, checksum);

        client.SendHello();
        Pump(hub, 20, host, client);

        Assert.Equal("", client.ScenarioJson);
    }

    [Fact]
    public void MismatchedDataIsRefusedAtJoinTimeWithAReason()
    {
        ulong hostChecksum = 0xAAAAAAAAAAAAAAAAUL;
        ulong clientChecksum = 0xBBBBBBBBBBBBBBBBUL;

        LoopbackTransport.Hub hub = new LoopbackTransport.Hub(30, 0, 0, 2);
        LoopbackTransport hostT = new LoopbackTransport(hub, 0);
        LoopbackTransport clientT = new LoopbackTransport(hub, 1);
        LoopbackTransport.ConnectAll(hub);

        NetLobby host = new NetLobby(hostT, true, hostChecksum);
        NetLobby client = new NetLobby(clientT, false, clientChecksum);

        client.SendHello();
        Pump(hub, 20, host, client);

        Assert.Equal(-2, client.LocalPlayerId);
        Assert.NotEqual("", client.RejectionReason);
        Assert.Contains("data mismatch", client.RejectionReason);
        Assert.Equal(1, host.Slots.Count);   // only the host itself
    }

    [Fact]
    public void ExtraJoinersBecomeObservers()
    {
        ulong checksum = GateScenario.BuildData().DataChecksum;
        LoopbackTransport.Hub hub = new LoopbackTransport.Hub(20, 0, 0, 3);

        LoopbackTransport hostT = new LoopbackTransport(hub, 0);
        LoopbackTransport clientA = new LoopbackTransport(hub, 1);
        LoopbackTransport clientB = new LoopbackTransport(hub, 2);
        LoopbackTransport.ConnectAll(hub);

        NetLobby host = new NetLobby(hostT, true, checksum) { MaxPlayers = 2 };
        NetLobby a = new NetLobby(clientA, false, checksum);
        NetLobby b = new NetLobby(clientB, false, checksum);

        a.SendHello();
        Pump(hub, 10, host, a, b);
        b.SendHello();
        Pump(hub, 20, host, a, b);

        Assert.Equal(1, a.LocalPlayerId);
        Assert.Equal(-1, b.LocalPlayerId);
    }

    [Fact]
    public void StartMatchRenumbersAroundGapsAndEveryoneAgrees()
    {
        ulong checksum = GateScenario.BuildData().DataChecksum;
        LoopbackTransport.Hub hub = new LoopbackTransport.Hub(20, 0, 0, 4);

        LoopbackTransport hostT = new LoopbackTransport(hub, 0);
        LoopbackTransport clientA = new LoopbackTransport(hub, 1);
        LoopbackTransport clientB = new LoopbackTransport(hub, 2);
        LoopbackTransport.ConnectAll(hub);

        NetLobby host = new NetLobby(hostT, true, checksum);
        NetLobby a = new NetLobby(clientA, false, checksum);
        NetLobby b = new NetLobby(clientB, false, checksum);

        a.SendHello();
        b.SendHello();
        Pump(hub, 20, host, a, b);
        Assert.Equal(3, host.Slots.Count);

        // Player 1 leaves, which would leave the ids as 0 and 2 — a gap that must not survive
        // into the match, or config index 1 would mean player 2 forever.
        hostT.Disconnect(1);
        Pump(hub, 10, host, a, b);
        Assert.Equal(2, host.Slots.Count);

        MatchConfig config = host.StartMatch(4242, -1, 64, 20);
        Pump(hub, 20, host, a, b);

        Assert.Equal(2, config.PlayerCount);
        Assert.True(b.Started);
        Assert.Equal(1, b.LocalPlayerId);   // renumbered from 2
        Assert.Equal(config.Seed, b.Config.Seed);
        Assert.Equal(config.MapWidth, b.Config.MapWidth);
        Assert.False(b.Config.DevCheats, "dev cheats must never be on in a real match");
    }

    [Fact]
    public void AnObserverRunsTheMatchButNeverSpeaks()
    {
        GameData data = GateScenario.BuildData();
        LoopbackTransport.Hub hub = new LoopbackTransport.Hub(30, 0, 0, 5);

        LoopbackTransport hostT = new LoopbackTransport(hub, 0);
        LoopbackTransport playerT = new LoopbackTransport(hub, 1);
        LoopbackTransport watcherT = new LoopbackTransport(hub, 2);
        LoopbackTransport.ConnectAll(hub);

        MatchConfig cfg = GateScenario.BuildConfig(77);
        cfg.Players = new PlayerSetup[2];
        for (int i = 0; i < 2; i++)
        {
            PlayerSetup p = default;
            p.FactionId = -1;
            p.Team = i;
            p.ColorIndex = i;
            cfg.Players[i] = p;
        }

        LockstepScheduler hostS = new LockstepScheduler(hostT, true);
        LockstepScheduler playerS = new LockstepScheduler(playerT, false);
        LockstepScheduler watcherS = new LockstepScheduler(watcherT, false);

        Sim hostSim = new Sim(data, cfg);
        Sim playerSim = new Sim(data, cfg);
        Sim watcherSim = new Sim(data, cfg);

        hostS.AttachSim(hostSim, data, 0);
        playerS.AttachSim(playerSim, data, 1);
        watcherS.AttachSim(watcherSim, data, -1);   // observer

        // The host must not treat the observer's peer id as a player seat.
        hostS.MapPeerToPlayer(2, -1);

        Assert.True(watcherS.IsObserver);

        // The observer tries to give an order; lockstep must simply ignore it.
        watcherS.Submit(new DebugSpawnCommand { DefId = data.DefId("blob"), TargetPlayer = 0, Count = 1 });

        for (int f = 0; f < 300; f++)
        {
            hub.Advance(16);
            hostS.Update(16, 4);
            playerS.Update(16, 4);
            watcherS.Update(16, 4);
        }

        Assert.True(hostSim.State.Tick > 20);
        Assert.Equal(hostSim.State.Tick, watcherSim.State.Tick);
        Assert.Equal(hostSim.StateHash(), watcherSim.StateHash());
        Assert.Equal(hostSim.StateHash(), playerSim.StateHash());

        int spawned = 0;
        for (int slot = 0; slot < hostSim.State.Entities.Count; slot++)
            if (hostSim.State.Entities[slot] != null) spawned++;
        Assert.Equal(0, spawned);
    }

    [Fact]
    public void EveryMultiplayerMatchAutoRecordsAReplay()
    {
        GameData data = GateScenario.BuildData();
        LoopbackTransport.Hub hub = new LoopbackTransport.Hub(20, 0, 0, 6);

        LoopbackTransport hostT = new LoopbackTransport(hub, 0);
        LoopbackTransport clientT = new LoopbackTransport(hub, 1);
        LoopbackTransport.ConnectAll(hub);

        MatchConfig cfg = GateScenario.BuildConfig(9);
        cfg.Players = new PlayerSetup[2];
        for (int i = 0; i < 2; i++)
        {
            PlayerSetup p = default;
            p.FactionId = -1;
            p.Team = i;
            p.ColorIndex = i;
            cfg.Players[i] = p;
        }

        LockstepScheduler hostS = new LockstepScheduler(hostT, true);
        LockstepScheduler clientS = new LockstepScheduler(clientT, false);

        Sim hostSim = new Sim(data, cfg);
        Sim clientSim = new Sim(data, cfg);
        hostS.AttachSim(hostSim, data, 0);
        clientS.AttachSim(clientSim, data, 1);
        hostS.RecordReplay(cfg, data.DataChecksum);

        hostS.Submit(new DebugSpawnCommand
        {
            DefId = data.DefId("blob"),
            TargetPlayer = 0,
            Pos = FixVec2.TileCenter(10, 10),
            Count = 2,
        });

        for (int f = 0; f < 250; f++)
        {
            hub.Advance(16);
            hostS.Update(16, 4);
            clientS.Update(16, 4);
        }

        Assert.NotNull(hostS.Recorder);
        Assert.True(hostS.Recorder!.RecordCount > 0, "the bundles ARE the replay body; it should not be empty");

        // The recording must replay to the same state the live match reached.
        byte[] bytes = hostS.Recorder.ToBytes(hostSim.StateHash(), hostSim.State.Tick);
        ReplayFile file = ReplayFile.FromBytes(bytes);
        Assert.True(file.Ok, file.Error);

        ReplayVerifyResult verdict = ReplayPlayer.Play(data, file, true);
        Assert.True(verdict.Ok,
            "the auto-replay diverged at tick " + verdict.FirstDivergentTick + " " + verdict.Error);
    }
}
