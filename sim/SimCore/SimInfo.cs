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

    /// <summary>
    /// Wire/protocol version for multiplayer (M8). Independent of StateVersion.
    ///
    /// v2 added NetMessage.ScenarioBlob (M9-T5 scenario transfer). The handshake compares this
    /// before anything else, so an old client is turned away with a version message rather than
    /// meeting a message type it has never heard of halfway through a lobby.
    /// </summary>
    public const ushort NetVersion = 2;
}
