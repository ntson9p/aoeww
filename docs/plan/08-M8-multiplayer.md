# M8 — Lockstep Multiplayer (MAXIMUM DETAIL)

**Goal:** 1v1–4v4 internet play per DESIGN: deterministic lockstep with input delay, host-authoritative ordering over LiteNetLib (research 01's verdict), desync detection with forensics tooling, lobby, observers, auto-replays. **Nothing in SimCore changes** — M8 is a scheduler + transport around the M2 seams. If M8 work wants to edit `sim/SimCore`, stop: something upstream is wrong.

**Definition of Done:**
- [ ] 8 in-process simulated clients play a scripted 20-min match over the loopback transport with 150ms±80ms jitter and 2% loss: completes, hash-verified every 20 ticks, zero stalls >250ms after warmup.
- [ ] Two real machines on a LAN + one over internet (manual checklist) complete matches; observer joins and watches live.
- [ ] Forced-desync test: a deliberate fault injection triggers detection within 20 ticks, both sides dump forensics, `simcli diff` names the first divergent field.
- [ ] Drop/rejoin policy implemented as specced (drop ⇒ defeat + units hold position; no reconnect in v1 — logged).

## T1 — Topology & trust model (decisions, locked)

- **Host-authoritative relay ("Factorio model"):** one player is Host. Clients send their *own* commands to Host; Host assigns them to a future tick, orders them, and broadcasts one authoritative `TickBundle` per sim tick to everyone (including itself via loopback). Peers never talk to each other. Rationale (research 01): kills P2P NAT-mesh pain, gives one ordering authority, and the relay logic is ~200 lines.
- Host migration: **none in v1** (host quit ⇒ match ends, replay saved). Dedicated relay = post-1.0 (`simcli relay` stub exists so the protocol stays host-agnostic: the relay role owns *ordering only*, it never needs game state).
- Trust: Host stamps `PlayerId` on every command it relays (a client cannot speak for another player). Everything else is open-state lockstep — see T9 honesty section.

## T2 — Transport abstraction

`net/` (new project `sim/NetCode` — references SimCore only):
```csharp
public interface ITransport {                       // implementations: LiteNetLibTransport, LoopbackTransport
    void Send(int peerId, ReadOnlySpan<byte> data, NetChannel channel);  // Ordered | Unreliable
    event Action<int, byte[]> OnReceive; event Action<int> OnPeerJoin, OnPeerLeave;
    void Poll();                                    // pumped from _Process, never from sim
}
```
- LiteNetLib config: `ReliableOrdered` for lobby+bundles+commands, `Unreliable` for ping probes; MTU-safe bundle cap 1,100 bytes (split oversize bundles — rare; command cap per player per tick: 8, queue the rest locally next tick).
- `LoopbackTransport` (tests): in-memory queues + deterministic-seeded latency/jitter/loss injection, pumped manually — the entire T8 suite runs on it with zero sockets.

## T3 — Wire protocol

All messages little-endian, `[byte msgType][payload]`, versioned by `NetVersion` in Hello:
```
Hello            { u16 netVersion, u64 dataChecksum, u32 simVersion, string name }
LobbyState       { players[], slots, factions, map, settings }        // host → all, full-state resend on change
StartMatch       { MatchConfig blob, u64 mapSeed, i32 startDelayTicks }
ClientCommands   { i32 clientTick, u16 n, n × Command }               // client → host (their own only)
TickBundle       { i32 tick, u8 playerCount, per player: u16 n, n × Command }   // host → all; empty n=0 is normal
HashReport       { i32 tick, u64 stateHash }                          // all → host, every 20 ticks
DesyncNotice     { i32 tick, u64 expected, u64 got, u8 playerId }     // host → all; triggers forensics dump
Ping/Pong        { i64 hostEchoTicks }                                // unreliable; drives delay adaptation
Chat/Flare/Taunt { … }                                                // never enters the sim; not in replays’ sim stream (stored separately)
```
Command payloads reuse `CommandSerializer` (M2) verbatim — one wire format for net, replays and tests, forever.

## T4 — The lockstep scheduler (normative algorithm)

Constants: `INPUT_DELAY_START = 4` ticks (200ms), `MIN 2 / MAX 12`, adaptation window 5s.

**Client (every rendered frame):** poll transport → stash received `TickBundle`s by tick. Local player input → `ClientCommands{clientTick = currentTick}` → send to host immediately (host does the scheduling; the client-side tick number is diagnostic only).
**Host:** on `ClientCommands` receive: assign `execTick = max(hostCurrentTick + delay, lastAssignedTickForThatPlayer + 1)`; append into the pending bundle for `execTick`. Host emits `TickBundle(t)` for every tick t **exactly once**, when t becomes due (`t == hostCurrentTick`), including all commands assigned to t (possibly none).
**Everyone advances identically:**
```csharp
while (HaveBundle(simTick) && ticksThisFrame < cap) {
    sim.SubmitCommands(simTick, bundles[simTick]);   // authoritative order: as serialized in the bundle
    sim.Tick();                                       // == simTick advances
    if (simTick % 20 == 0) SendHashReport();
    simTick++;
}
if (!HaveBundle(simTick)) ShowStallUI(after: 30 rendered frames);   // waiting on network, sim frozen
```
- **Stalls are correct behavior** — the sim *must* freeze without the bundle (pitfall #1). The UI shows "Waiting for <player> (ping)" after ~500ms; 30s continuous ⇒ host drops the peer (defeat + StandGround, per DoD).
- Delay adaptation: host tracks worst 95th-percentile client RTT over the window; if needed delay ≠ current, host broadcasts `SetDelay{fromTick}` (a scheduled, deterministic change — applied by all at the same tick).
- Local responsiveness: UI acknowledges orders instantly (click marker + voice bark) while execution lands `delay` ticks later — AoE2 does exactly this; at 100–300ms it is imperceptible (pitfall #6: never "predict" sim state to fake responsiveness).
- Pause protocol: SP pause is trivial; MP pause = host broadcasts `Pause{atTick}` (both stop issuing bundles past it), limited per player, resumes with 3-2-1 countdown bundle.

## T5 — Desync detection & forensics (build this WITH T4, not after)

- Host compares `HashReport`s per checkpoint tick; any mismatch ⇒ `DesyncNotice` to all.
- On notice, every client writes `desyncs/<matchId>/`: full state binary at its last checkpoint (keep a rolling save from the previous checkpoint — cheap), the replay so far, hash history, build/data versions. The match ends gracefully (message + replay saved).
- **`simcli diff a.state b.state`**: loads both through `StateSerializer.ReadText`-mode — the serializer gains a labeled text-dump writer (`WriteText`), and diff = first N differing lines with entity slot context. No reflection; the dump reuses the exact serializer field order so it can never drift from the binary format.
- `simcli replay --verify` (M2) + checkpoint hashes localize the first divergent tick; diff names the field. This pair of tools is the difference between fixing desyncs in hours vs weeks — treat them as part of the feature, not tooling gold-plating.

## T6 — Lobby & match start

Godot scenes: Host (creates listen socket; direct IP/port for v1; Steam lobby post-1.0 via the ITransport seam — Facepunch transport implements it) / Join (IP entry, recent list). Handshake gate: `NetVersion`, `SimInfo.StateVersion`, `DataChecksum` must all match — mismatch = clear error message, no "best effort" joins (modded data plays only with identical mods; message names the offending side). Editor-made maps: host uploads scenario JSON in lobby (cap 512 KB, checksum into MatchConfig). Start: host sends `StartMatch`, everyone constructs `Sim(data, config)`, runs map gen from seed, reports `Ready`, host schedules tick 0 start.

## T7 — Observers & replays

- Observer slot = connection that receives `TickBundle`s and runs the sim but never submits commands (lockstep makes spectating free). Optional broadcast delay (default 0 casual / 120s tournament setting) implemented by host buffering the observer's bundle stream.
- Every MP match auto-saves a replay (M2 format; bundles are literally the replay body). Post-match screen offers "Save replay as…"; replays list scene with version-compat check (StateVersion match required — old replays are dead on version bump, accepted pre-1.0 policy).

## T8 — Test suite (all on LoopbackTransport)

`NetCode.Tests`: scheduler unit tests (delay assignment, exactly-once bundles, late-command reassignment, SetDelay determinism); 8-client scripted match under jitter/loss (DoD); stall behavior (drop a client's link 5s → stall UI state → resume); drop policy; forced desync (inject a bit-flip into one client's state between checkpoints) → detection + dumps + diff names the flipped field; observer parity (observer final hash == players'); bandwidth assertion (8p mid-game ≤ 8 KB/s per client — lockstep's gift, verify we didn't break it).

## T9 — Anti-cheat: the honest section (decisions, locked)

Lockstep means every client holds full state: **map-hacks cannot be prevented client-side; ignore snake-oil**. v1 ships: (a) host command stamping (no impersonation), (b) in-sim legality validation (M2 doctrine — no resource/spawn cheats possible via protocol), (c) desync checks (state tampering ⇒ instant desync ⇒ match void + forensics), (d) auto-replays (community reporting evidence). Post-1.0 ranked path (documented, not built): headless **referee** — `simcli referee` runs the sim server-side, checks per-player command legality against that player's own vision bitset (catches the "act on unseeable info" automation class), signs results for the ladder. Feasible precisely because SimCore is headless — but it is real server cost and ships only with ranked.

## Pitfalls
1. **Advancing without the bundle** ("just extrapolate one tick") — the #1 lockstep sin; it *is* a desync, not a mitigation.
2. **Two sources of tick truth** — the sim's `State.Tick` is the only counter; scheduler mirrors it, never the reverse.
3. **Host preferential latency**: host's own commands must go through the same `delay` assignment as clients' (no host-instant orders).
4. **Non-bundle mutations**: chat/flares/pause UI must never touch sim state (flares draw on minimap only).
5. **Hash cadence during stalls**: checkpoints are per-tick-number, not per-wall-time — a stalled game sends nothing (no false positives).
6. **Fake responsiveness**: no client-side prediction of sim effects; acknowledgment is cosmetic only (marker/sound).
7. **LiteNetLib polling from a thread**: poll on the main thread in `_Process`; cross-thread receive into the scheduler is a determinism-adjacent race farm.
8. Reused sockets/ports across quick rematches on Windows — cooldown/randomize ports in dev tooling to dodge WAIT states during testing.
