namespace Entrenched.Sim;

/// <summary>Identity of the simulation build. Participates in save/replay/network handshakes.</summary>
public static class SimInfo
{
    /// <summary>Human-facing version of the simulation library.</summary>
    public const string Version = "0.1.0";

    /// <summary>
    /// Bumped whenever the serialized state layout or the tick pipeline changes.
    /// Pre-1.0 there are no migrations: a mismatched version is a hard load rejection.
    /// </summary>
    public const int StateVersion = 1;

    /// <summary>Wire/protocol version for multiplayer (M8). Independent of StateVersion.</summary>
    public const ushort NetVersion = 1;
}
