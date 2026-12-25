using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// Debug-only logging for dropped commands and guard trips.
///
/// The sim never throws in release; it drops invalid input and records why here. The sink is
/// injected by the host (SimCli prints, tests collect, the game writes a file) so SimCore does
/// no IO of its own. Logging must never influence state — it is written to, never read back.
/// </summary>
public static class SimDebug
{
    /// <summary>Set by the host. Null means "discard".</summary>
    public static System.Action<string>? Sink { get; set; }

    /// <summary>Off by default: enabling costs string formatting on the drop path only.</summary>
    public static bool Enabled { get; set; }

    private static readonly List<string> _recent = new();
    public static int MaxRecent { get; set; } = 256;

    public static void Log(string message)
    {
        if (!Enabled) return;
        if (_recent.Count >= MaxRecent) _recent.RemoveAt(0);
        _recent.Add(message);
        System.Action<string>? sink = Sink;
        if (sink != null) sink(message);
    }

    public static IReadOnlyList<string> Recent => _recent;

    public static void Clear() => _recent.Clear();
}
