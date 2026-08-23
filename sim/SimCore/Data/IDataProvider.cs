using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>
/// How <see cref="DataLoader"/> reaches content. The simulation never touches the file system
/// itself: tests inject strings, the game injects files, mods inject stacked overlays.
/// Directory listings MUST come back in ordinal-sorted order (determinism of def-id assignment).
/// </summary>
public interface IDataProvider
{
    bool TryRead(string relativePath, out string content);

    /// <summary>Ordinal-sorted relative paths of the *.json files directly inside a directory.</summary>
    IReadOnlyList<string> ListJson(string relativeDirectory);
}

/// <summary>In-memory provider: the test and mod-overlay workhorse.</summary>
public sealed class StringDataProvider : IDataProvider
{
    private readonly List<string> _paths = new();
    private readonly List<string> _contents = new();

    public StringDataProvider Add(string relativePath, string content)
    {
        string norm = Normalize(relativePath);
        int i = IndexOf(norm);
        if (i >= 0) { _contents[i] = content; return this; }
        int insert = 0;
        while (insert < _paths.Count && string.CompareOrdinal(_paths[insert], norm) < 0) insert++;
        _paths.Insert(insert, norm);
        _contents.Insert(insert, content);
        return this;
    }

    public bool TryRead(string relativePath, out string content)
    {
        int i = IndexOf(Normalize(relativePath));
        if (i < 0) { content = ""; return false; }
        content = _contents[i];
        return true;
    }

    public IReadOnlyList<string> ListJson(string relativeDirectory)
    {
        string dir = Normalize(relativeDirectory);
        if (dir.Length > 0 && !dir.EndsWith("/", System.StringComparison.Ordinal)) dir += "/";
        List<string> result = new();
        for (int i = 0; i < _paths.Count; i++)
        {
            string p = _paths[i];
            if (!p.StartsWith(dir, System.StringComparison.Ordinal)) continue;
            if (p.IndexOf('/', dir.Length) >= 0) continue;
            if (!p.EndsWith(".json", System.StringComparison.Ordinal)) continue;
            result.Add(p);
        }
        return result;
    }

    private int IndexOf(string norm)
    {
        for (int i = 0; i < _paths.Count; i++)
            if (string.Equals(_paths[i], norm, System.StringComparison.Ordinal)) return i;
        return -1;
    }

    private static string Normalize(string p) => p.Replace('\\', '/').TrimStart('/');
}

/// <summary>
/// Reads content from disk. Lives here (rather than in the host projects) so that SimCli,
/// the Godot game and the tests all share one implementation, but note that no code inside a
/// tick ever calls it: <see cref="GameData"/> is immutable once loaded.
/// </summary>
public sealed class FileDataProvider : IDataProvider
{
    private readonly string _root;

    public FileDataProvider(string rootDirectory)
    {
        _root = rootDirectory.Replace('\\', '/').TrimEnd('/');
    }

    public bool TryRead(string relativePath, out string content)
    {
        string full = _root + "/" + relativePath.Replace('\\', '/').TrimStart('/');
        if (!System.IO.File.Exists(full)) { content = ""; return false; }
        content = System.IO.File.ReadAllText(full);
        return true;
    }

    public IReadOnlyList<string> ListJson(string relativeDirectory)
    {
        string dir = _root + "/" + relativeDirectory.Replace('\\', '/').Trim('/');
        List<string> result = new();
        if (!System.IO.Directory.Exists(dir)) return result;

        string[] files = System.IO.Directory.GetFiles(dir, "*.json");
        for (int i = 0; i < files.Length; i++)
        {
            string f = files[i].Replace('\\', '/');
            int cut = f.IndexOf(_root, System.StringComparison.Ordinal);
            string rel = cut == 0 ? f.Substring(_root.Length + 1) : f;
            result.Add(rel);
        }
        // The OS does not promise an order; def-id assignment depends on one, so impose it.
        result.Sort(System.StringComparer.Ordinal);
        return result;
    }
}
