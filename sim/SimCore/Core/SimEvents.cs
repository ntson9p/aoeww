using System.Collections.Generic;

namespace Entrenched.Sim;

public enum SimEventKind : byte
{
    None = 0,
    Death = 1,
    Impact = 2,
    MuzzleFlash = 3,
    BuildingFall = 4,
    GasSpawn = 5,
    SmokeSpawn = 6,
    ProjectileSpawn = 7,
    SuppressionStateChanged = 8,
    ResourceDropped = 9,
    BuildComplete = 10,
    TrainComplete = 11,
    ResearchComplete = 12,
    PhaseUp = 13,
    JunctionCaptured = 14,
    TrenchCaptured = 15,
    UnderAttack = 16,
    DigStateChanged = 17,
    WhistleCharge = 18,
    // Scenario / trigger driven (M9) — presentation only, never sim inputs.
    DisplayText = 30,
    PlaySound = 31,
    PlayMusic = 32,
    CameraPan = 33,
    CameraShake = 34,
    ObjectiveAdd = 35,
    ObjectiveComplete = 36,
    ObjectiveFail = 37,
    CountdownStarted = 38,
    WeatherTint = 39,
    Victory = 40,
    Defeat = 41,
    /// <summary>A campaign mission ended and asked for slide A. Distinct from Victory on purpose.</summary>
    EndSlide = 42,
    /// <summary>Single-player campaign pacing: A is a speed percentage of normal.</summary>
    GameSpeed = 43,
}

/// <summary>
/// A plain-data notification for the presentation layer. Integer payload meanings are
/// documented per kind at the emission site; nothing here is ever read back by the sim.
/// </summary>
public struct SimEvent
{
    public SimEventKind Kind;
    public int A;
    public int B;
    public int C;
    public FixVec2 Pos;
}

/// <summary>
/// The write-only presentation channel (M4-T7).
///
/// Cleared at the start of every tick, NEVER serialized, NEVER hashed, NEVER read by sim
/// code. A sim system reading Events is a determinism review flag — replays and multiplayer
/// break in ways tests will not catch for weeks.
/// </summary>
public sealed class SimEvents
{
    private readonly List<SimEvent> _events = new(256);

    public int Count => _events.Count;
    public SimEvent this[int i] => _events[i];

    public void Clear() => _events.Clear();

    public void Emit(SimEventKind kind, FixVec2 pos, int a = 0, int b = 0, int c = 0)
    {
        // Hard cap: a runaway emitter must never grow without bound in a long headless run.
        if (_events.Count >= 4096) return;
        SimEvent e;
        e.Kind = kind;
        e.Pos = pos;
        e.A = a;
        e.B = b;
        e.C = c;
        _events.Add(e);
    }

    /// <summary>Presentation drains this once per tick into its own buffer (M6-T1).</summary>
    public void CopyTo(List<SimEvent> destination)
    {
        for (int i = 0; i < _events.Count; i++) destination.Add(_events[i]);
    }
}
