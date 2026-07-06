# M2 — Deterministic Sim Core (MAXIMUM DETAIL — read fully before any task)

**Goal:** the beating heart. After M2, `SimCore` can: represent match state, accept commands, advance ticks through a fixed pipeline, save/load, hash itself, record & replay command streams — all bit-deterministically. No gameplay yet (movement/combat land in M3/M4); correctness rails land here.

**Why maximum detail:** every desync, corrupted save and broken replay for the rest of the project is decided by the ~1,500 lines specified in this file. The code listings below are normative — deviate only with a DECISIONS.md entry.

**Definition of Done (milestone):**
- [ ] All tasks T1–T10 done, tests green, `tools/gate.ps1` passes.
- [ ] `simcli determinism` prints `PASS` and a final hash; that hash equals the committed `sim/SimCore.Tests/golden_hash.txt`.
- [ ] Save at tick N → load → run to M produces the identical hash as an uninterrupted run (test proves it).
- [ ] A recorded replay file replays to the identical final hash (test proves it).

---

## T1 — `Fix64` (Q32.32 fixed-point) + `FixVec2`

Files: `sim/SimCore/Math/Fix64.cs`, `FixVec2.cs`.
Option A (preferred): vendor the Q32.32 core of **FixPointCS** (per research 01) into `Math/`, keep its license header, then wrap with the exact public API below. Option B (fallback, fully sufficient): implement from the normative listing below. Either way the public API and tests are identical.

```csharp
// Fix64.cs — Q32.32 signed fixed-point. Range ±2.1e9, precision 2^-32.
// World positions are in TILES (1.0 = one tile). Map ≤ 1024 tiles ⇒ enormous headroom.
public readonly struct Fix64 : IEquatable<Fix64>, IComparable<Fix64>
{
    public readonly long Raw;
    Fix64(long raw) { Raw = raw; }

    public const long ONE_RAW = 1L << 32;
    public static readonly Fix64 Zero = new(0);
    public static readonly Fix64 One  = new(ONE_RAW);
    public static readonly Fix64 Half = new(ONE_RAW >> 1);
    public static readonly Fix64 MaxValue = new(long.MaxValue);

    public static Fix64 FromRaw(long raw) => new(raw);
    public static Fix64 FromInt(int v)    => new((long)v << 32);
    public static Fix64 FromRatio(long num, long den)          // den != 0, caller guarantees
        => new((long)(((Int128)num << 32) / den));

    public int FloorToInt() => (int)(Raw >> 32);               // arithmetic shift: floors negatives too
    public int RoundToInt() => (int)((Raw + (ONE_RAW >> 1)) >> 32);

    public static Fix64 operator +(Fix64 a, Fix64 b) => new(a.Raw + b.Raw);
    public static Fix64 operator -(Fix64 a, Fix64 b) => new(a.Raw - b.Raw);
    public static Fix64 operator -(Fix64 a)          => new(-a.Raw);
    public static Fix64 operator *(Fix64 a, Fix64 b) => new((long)(((Int128)a.Raw * b.Raw) >> 32));
    public static Fix64 operator /(Fix64 a, Fix64 b) => new((long)(((Int128)a.Raw << 32) / b.Raw)); // b != 0!
    public static Fix64 operator *(Fix64 a, int b)   => new(a.Raw * b);

    public static Fix64 DivSafe(Fix64 a, Fix64 b, Fix64 fallback)
        => b.Raw == 0 ? fallback : a / b;

    public static bool operator <(Fix64 a, Fix64 b)  => a.Raw < b.Raw;   // (>, <=, >=, ==, != likewise)
    public static Fix64 Abs(Fix64 a)   => new(a.Raw < 0 ? -a.Raw : a.Raw);
    public static Fix64 Min(Fix64 a, Fix64 b) => a.Raw < b.Raw ? a : b;  // (Max, Clamp likewise)

    // Bit-by-bit integer square root on the raw value promoted to Q64.64, so the result is Q32.32.
    public static Fix64 Sqrt(Fix64 x)
    {
        if (x.Raw <= 0) return Zero;                    // policy: sqrt(neg) = 0 (Debug.Assert in debug)
        UInt128 n = (UInt128)(ulong)x.Raw << 32;
        UInt128 result = 0;
        UInt128 bit = (UInt128)1 << 126;
        while (bit > n) bit >>= 2;
        while (bit != 0)
        {
            if (n >= result + bit) { n -= result + bit; result = (result >> 1) + bit; }
            else result >>= 1;
            bit >>= 2;
        }
        return new Fix64((long)(ulong)result);
    }

    // Parse decimal strings from data files WITHOUT floats: "12", "-0.5", "0.32".
    public static Fix64 Parse(string s)
    {
        int dot = s.IndexOf('.');
        if (dot < 0) return FromInt(int.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
        bool neg = s[0] == '-';
        long ip = long.Parse(s[..dot] is "-" or "" ? "0" : s[..dot], System.Globalization.CultureInfo.InvariantCulture);
        string frac = s[(dot + 1)..];
        if (frac.Length > 9) frac = frac[..9];          // 9 decimal digits ≈ full Q32 precision
        long num = long.Parse(frac, System.Globalization.CultureInfo.InvariantCulture);
        long den = 1; for (int i = 0; i < frac.Length; i++) den *= 10;
        long raw = (System.Math.Abs(ip) << 32) + (long)(((Int128)num << 32) / den); // SIM-SAFE: Math.Abs on integer
        return new Fix64(neg || ip < 0 ? -raw : raw);
    }
}
```

```csharp
// FixVec2.cs
public readonly struct FixVec2 : IEquatable<FixVec2>
{
    public readonly Fix64 X, Y;
    public FixVec2(Fix64 x, Fix64 y) { X = x; Y = y; }
    public static readonly FixVec2 Zero = new(Fix64.Zero, Fix64.Zero);

    public static FixVec2 operator +(FixVec2 a, FixVec2 b) => new(a.X + b.X, a.Y + b.Y);
    public static FixVec2 operator -(FixVec2 a, FixVec2 b) => new(a.X - b.X, a.Y - b.Y);
    public static FixVec2 operator *(FixVec2 a, Fix64 s)   => new(a.X * s, a.Y * s);

    public Fix64 Dot(FixVec2 o)   => X * o.X + Y * o.Y;
    public Fix64 Cross(FixVec2 o) => X * o.Y - Y * o.X;      // sign = which side; no angles ever
    public Fix64 LengthSquared    => X * X + Y * Y;
    public Fix64 Length           => Fix64.Sqrt(LengthSquared);

    public FixVec2 NormalizedOrZero()
    {
        Fix64 len = Length;
        return len.Raw == 0 ? Zero : new FixVec2(X / len, Y / len);
    }
    public static Fix64 DistanceSquared(FixVec2 a, FixVec2 b) => (a - b).LengthSquared;
}
```

**Angle-free rules (repeat of ground-rules §3.3, because agents forget):** facing is a normalized `FixVec2`. "Within a 120° cone of `facing`" ⇒ `facing.Dot(to) > to.Length * FixCos60` where `FixCos60 = Fix64.FromRatio(1,2)`. "Turn toward" (if ever needed) ⇒ lerp the facing vector and renormalize. Random point in disc ⇒ rejection sampling (T2).

**Tests (`Fix64Tests.cs`):** exact-raw assertions — `FromInt(3)/FromInt(2)` has raw `0x180000000`; `Sqrt(FromInt(2))` raw within ±1 of `0x16A09E667`; `Parse("0.32") == FromRatio(32,100)`; mul overflow headroom (`FromInt(1024)*FromInt(1024)` exact); DivSafe fallback; negative floor (`FromRatio(-3,2).FloorToInt() == -2`).

---

## T2 — `SimRng` (PCG32)

File: `Math/SimRng.cs`. Normative listing:

```csharp
public struct SimRng            // mutable struct ON PURPOSE: lives inside SimState, serialized by value
{
    public ulong State, Inc;
    public SimRng(ulong seed, ulong seq = 1)
    { State = 0; Inc = (seq << 1) | 1UL; NextUInt(); State += seed; NextUInt(); }

    public uint NextUInt()
    {
        ulong old = State;
        State = old * 6364136223846793005UL + Inc;
        uint xs = (uint)(((old >> 18) ^ old) >> 27);
        int rot = (int)(old >> 59);
        return (xs >> rot) | (xs << ((-rot) & 31));
    }
    public int NextInt(int maxExclusive)               // maxExclusive >= 1
        => (int)(((ulong)NextUInt() * (uint)maxExclusive) >> 32);
    public Fix64 NextFix01() => Fix64.FromRaw(NextUInt());   // [0,1) with 32 fraction bits
    public FixVec2 NextInUnitDisc()                          // deterministic bounded rejection
    {
        for (int i = 0; i < 8; i++)
        {
            var v = new FixVec2(NextFix01() * 2 - Fix64.One, NextFix01() * 2 - Fix64.One);
            if (v.LengthSquared <= Fix64.One) return v;
        }
        return FixVec2.Zero;
    }
}
```

Rules: the **only** RNG in SimCore; it is a field of `SimState`; systems take `ref state.Rng`. Presentation/visual jitter uses its own `System.Random` in `game/` — never this one, never shared. Test: first 8 outputs of `new SimRng(42)` equal committed constants (pin the algorithm forever); serialization roundtrip preserves sequence.

---

## T3 — Core state types

Files: `Core/EntityId.cs`, `Core/Entity.cs`, `Core/Player.cs`, `Core/SimState.cs`, `Core/MatchConfig.cs`, `Core/SimConstants.cs`, `Data/GameData.cs`, `Data/UnitDef.cs`, `Data/DataLoader.cs`.

```csharp
public readonly struct EntityId : IEquatable<EntityId>
{
    public readonly int Slot;      // index into SimState.Entities
    public readonly int Spawn;     // monotonic per-match; detects stale references to reused slots
    public static readonly EntityId None = new(-1, 0);
    public bool IsNone => Slot < 0;
}
```

```csharp
public sealed class Entity
{
    public EntityId Id; public int PlayerId; public int DefId;
    public FixVec2 Pos; public FixVec2 Facing;     // Facing always normalized or zero
    public int Hp;
    // Sub-state slots — allocated by the milestone that owns them, null until then:
    public MoveState? Move;        // M3
    public CombatState? Combat;    // M4
    public EconState? Econ;        // M5
    public BuildingState? Building;// M5
}
```

`SimState`: `int Tick; SimRng Rng; MatchConfig Config; Player[] Players; List<Entity?> Entities; List<int> FreeSlots; int NextSpawnId;` plus:
- `EntityId SpawnEntity(int defId, int playerId, FixVec2 pos)` — reuse `FreeSlots` **pop-from-end (LIFO)**, else append; assigns `new EntityId(slot, NextSpawnId++)`.
- `bool TryGet(EntityId id, out Entity e)` — slot bounds + spawn match.
- `void DestroyEntity(int slot)` — null the slot, push to FreeSlots. (Death *policy* is M4's; this is the primitive.)

`Player` (v-M2 fields): `int[] Stock = new int[4]; // Food,Wood,Steel,Fuel — indices are SimConstants.RES_*`, `int PopUsed, PopCap; bool Alive; int FactionId;`

`MatchConfig`: map size, seed, per-player (faction, team, start pos index), pop cap, starting stock level, victory toggles, `bool DevCheats`. Fully serialized into saves & replays.

`SimConstants`: `SIM_TPS = 20`, resource indices, and every cross-system constant with a doc comment. One file; no magic numbers elsewhere.

**Data loading (minimal now, extended M5):** `UnitDef { string Id; int Hp; Fix64 Speed; Fix64 Radius; }`. JSON convention (permanent): **fixed-point values are JSON *strings*** (`"speed": "1.25"`) parsed via `Fix64.Parse` — System.Text.Json turning numbers into `double` is exactly the float leak we ban. `DataLoader` (load-time code: LINQ/exceptions allowed) validates: unique ids, positive HP, and builds `defId` ints by **ordinal sort of string ids**. GameData exposes `UnitDef[] Units` and `int DefId(string id)` (load-time only helper). Compute `ulong DataChecksum` = FNV-1a over every def's serialized bytes in defId order (used by M8 handshake + replay header).

---

## T4 — Commands & wire format

Files: `Core/Command.cs`, `Core/Commands/*.cs`, `Serialize/CommandSerializer.cs`.

```csharp
public enum CommandType : byte
{ DebugSpawn = 1, Delete = 2, Move = 3, AttackTarget = 4, AttackGround = 5, Stop = 6,
  Train = 7, CancelQueue = 8, Build = 9, Gather = 10, Research = 11, SetRally = 12,
  SetStance = 13, SetFormation = 14, Garrison = 15, Ungarrison = 16, Ability = 17,
  Tribute = 18, Market = 19, DigIn = 20, SetTrenchFacing = 21 }
```

- `abstract class Command { public int PlayerId; }` — `PlayerId` is stamped by the *authority* (local session or M8 relay), never trusted from a remote payload.
- Unit selections: `EntityId[] Units` capped at `MAX_SELECTION = 256`; serializer writes `ushort count` then `(int slot, int spawn)` pairs.
- Targets: `FixVec2` positions (raw longs on the wire) or `EntityId`.
- `CommandSerializer`: little-endian `BinaryWriter/Reader`; layout `[byte type][payload]`; one `switch` for write, one for read; **round-trip test for every command type** (xunit `[MemberData]` over samples). Unknown type on read ⇒ deserialization error (connection-fatal in M8, file-fatal in replays).
- M2 implements handlers for `DebugSpawn` (gated by `Config.DevCheats`) and `Delete` only; all other handlers are explicit `// M3:`/`// M5:` stubs that drop the command. The *format* is complete now so replay files stay stable.

**Validation doctrine (permanent):** at execution time every command re-checks legality against current state (ownership, alive, tech, resources). Illegal ⇒ silently dropped (`SimDebug.Log` in debug builds). The sim never trusts, never throws.

---

## T5 — `Sim` + the tick pipeline

File: `Core/Sim.cs`.

```csharp
public sealed class Sim
{
    public SimState State { get; }
    public GameData Data { get; }
    readonly Dictionary<int, List<Command>> _pending = new();   // tick -> commands (lookup only; never iterated)

    public Sim(GameData data, MatchConfig cfg) { /* build initial state; seed Rng from cfg.Seed */ }

    // Caller contract: commands for tick T arrive before T is ticked, already in authoritative order.
    public void SubmitCommands(int tick, IReadOnlyList<Command> cmds) { /* append to _pending[tick]; ReplayWriter hook */ }

    public void Tick()
    {
        AISystem.Run(State, Data);             // M7 — AI players append their commands to THIS tick's
                                               //      list (runs on every client identically; AI commands
                                               //      never cross the network). Empty stub until M7.
        ApplyCommands();                       // this file
        ProductionSystem.Run(State, Data);     // M5
        EconomySystem.Run(State, Data);        // M5
        DecisionSystem.Run(State, Data);       // M4
        MovementSystem.Run(State, Data);       // M3
        CombatSystem.Run(State, Data);         // M4
        StatusSystem.Run(State, Data);         // M4 (suppression decay, gas, heal/repair)
        DeathSystem.Run(State, Data);          // M4
        VisionSystem.Run(State, Data);         // M3
        VictorySystem.Run(State, Data);        // M5; TriggerSystem inserts before it in M9
        State.Tick++;
    }
}
```

**Pipeline law:** the order above is frozen (ground rules §3.8). Later milestones fill bodies; nobody reorders. Systems are **static classes with zero fields** — all state lives in `SimState` (a system instance field is a hidden-state save/load bug, the #1 low-tier-agent mistake in this codebase's threat model).

`ApplyCommands`: take `_pending[State.Tick]` (if any), apply in list order, remove entry. Order across players was fixed by the authority when it built the list (M8); single-player = UI submission order.

---

## T6 — State serialization (one code path for saves AND hashing)

Files: `Serialize/StateSerializer.cs`, `Serialize/Fnv1a64Stream.cs`.

Design (normative): `StateSerializer.Write(SimState, Stream)` writes the *entire* state in a fixed, documented field order: header (`magic "EWS1"`, `SimInfo.StateVersion`, `DataChecksum`), `Tick`, `Rng.State`, `Rng.Inc`, `NextSpawnId`, `Config`, `Players[]`, then `Entities`: `int slotCount`, per slot `byte present` + entity fields in declaration order, then `FreeSlots`. Rules:

- Append-only evolution: new fields go at the end of their owner's block **and bump `StateVersion`**; pre-1.0 the loader rejects older versions (no migrations).
- No strings, no dictionaries in state. Sub-states (`Move` etc.) get a presence byte each.
- `StateSerializer.Read(Stream, GameData)` mirrors exactly; a `RoundTrip` test asserts `Write(Read(Write(s)))` produces identical bytes.

```csharp
// Fnv1a64Stream.cs — hashing IS serialization into this stream; they can never drift apart.
public sealed class Fnv1a64Stream : Stream
{
    public ulong Hash { get; private set; } = 14695981039346656037UL;
    public override void Write(byte[] buf, int off, int count)
    { for (int i = 0; i < count; i++) { Hash ^= buf[off + i]; Hash *= 1099511628211UL; } }
    // CanWrite=>true; other members: no-op/throw NotSupported (never called by BinaryWriter)
}
```

`Sim.StateHash()` ⇒ serialize into `Fnv1a64Stream`, return `Hash`. Debug builds hash **every tick** (cheap at our sizes); release hashes on demand (M8 exchanges every 20 ticks).

---

## T7 — Save / Load

`Sim.Save(Stream)` = `StateSerializer.Write`. `Sim.Load(GameData, Stream)` validates magic/version/`DataChecksum` (mismatch ⇒ typed error result, not exception-driven flow). Test: run gate scenario to tick 1500 → save → load → run both originals and loaded to tick 3000 → identical per-tick hashes.

---

## T8 — `TestWorld` DSL (the whole project's test ergonomics)

File: `sim/SimCore.Tests/TestWorld.cs`. Every later milestone extends it; every sim test uses it.

```csharp
var w = TestWorld.Blank(64, 64).WithPlayers(2);            // inline minimal GameData + DevCheats on
var a = w.Spawn("blob", 1, at: (10, 10));                  // (int,int) tuple → tile-center FixVec2
w.Command(1, Cmd.Delete(a));
w.RunTicks(10);
Assert.False(w.Exists(a));
Assert.Equal(w.Hash(), TestWorld.Replay(w.RecordedReplay).Hash());   // every TestWorld run is recorded
```

Implementation notes: embeds a tiny JSON roster (`"blob"`: 100 HP, speed "1.0", radius "0.4"); `Cmd` = static factory helpers; `Spawn` issues `DebugSpawnCommand` through the normal command path (tests exercise the real pipeline, not backdoors); auto-records a replay so *every test doubles as a replay test*.

---

## T9 — Replays + the determinism gate

Files: `Serialize/Replay.cs`, tests `DeterminismGateTests.cs`, plus `golden_hash.txt`.

Replay file: header (`magic "EWR1"`, StateVersion, DataChecksum, MatchConfig) + records `[int tick][ushort n][n commands]` in submission order + trailer `[int -1][ulong finalHash][int finalTick]`. Hash checkpoints: `[int tick][ulong hash]` block every 100 ticks (lets `simcli replay` report *where* divergence began, not just that it happened).

Gate scenario (`GateScenario.Run(seed)`): 64×64 blank map, 4 players, scripted via a **local** `SimRng(seed)` (script randomness must not touch sim RNG): spawn 50 blobs/player at random tiles, every 10 ticks delete one random living blob and spawn another, 3,000 ticks. Tests:
1. `TwoRunsIdentical` — full per-tick hash arrays equal.
2. `SaveLoadIdentical` — T7's test.
3. `ReplayIdentical` — record → replay → equal final hash.
4. `GoldenHash` — final hash equals `golden_hash.txt` (catches cross-machine/cross-OS divergence in CI; update only deliberately, same commit as the sim change, with justification).

---

## T10 — `simcli` verbs

`simcli determinism [--seed N]` (runs gate, prints per-phase timing + PASS/FAIL + hash) · `simcli replay <file> [--verify]` (replays, checks checkpoints, reports first divergent tick) · `simcli hash <save>` · `simcli perf` (stub until M3). Exit codes: 0 pass / 1 fail — `tools/gate.ps1` calls `simcli determinism` from M2 on.

---

## Pitfalls (the M2 suspect lineup — check these FIRST when a hash test fails)

1. **JSON numbers**: any `Fix64` read as a JSON number went through `double`. All fixed-point data values are quoted strings. The loader must throw at load time on a numeric token for a Fix64 field.
2. **A system holding state** (static field, instance field, cached list that survives ticks with content). Systems are stateless; scratch buffers must be cleared at entry (`_scratch.Clear()`), and scratch content must never affect behavior across ticks.
3. **Forgot to serialize a new field** — save/load test catches it *only if the gate scenario exercises it*; when you add a field, extend the gate scenario to exercise it in the same task.
4. **`Dictionary` iteration** anywhere in a tick path — including "harmless" debug logging that formats keys in iteration order and is later used to make a decision. Lookup yes, iterate no.
5. **`Entity` references cached across ticks** (e.g., in `_pending` commands) — commands store `EntityId`, resolve at execution, drop stale.
6. **`List.Sort` without a total order** — always end comparers with `.CompareTo` on `Id.Slot`/`Id.Spawn`.
7. **`checked` arithmetic or uncaught exceptions** in sim — asserts in debug, guards in release; the sim never throws (ground rules §3.6).
8. **Testing through backdoors** — mutating `SimState` directly in tests hides pipeline bugs; go through commands (TestWorld does).

## Interfaces M3+ builds on
`Sim`/`SimState`/`Entity` extension pattern (nullable sub-states + presence-byte serialization), `TestWorld`, command format (append new `CommandType`s only), the pipeline slots reserved per milestone, `SimConstants`, the golden-hash workflow.
