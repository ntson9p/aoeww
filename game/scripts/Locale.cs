using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Entrenched.Game;

/// <summary>
/// Locale-key lookup for everything the player reads (M9 pitfall 4, M11-T6).
///
/// The sim carries NUMBERS — a DisplayText effect holds locale key 1001, never a sentence — so
/// this is the only place text appears, and a mission can be translated without touching a
/// single trigger. A missing key renders as its own name in brackets rather than as empty
/// space: silent blanks are how half-translated builds ship.
/// </summary>
public static class Locale
{
    public const string DefaultLanguage = "en";

    private static readonly Dictionary<string, string> Strings = new();
    private static string _language = "";

    public static string Language => _language;

    /// <summary>Languages with a file in data/locale, ordinal-sorted.</summary>
    public static List<string> Available()
    {
        List<string> languages = new List<string>();
        string? dir = LocaleDirectory();
        if (dir == null) return languages;

        try
        {
            string[] files = Directory.GetFiles(dir, "*.json");
            for (int i = 0; i < files.Length; i++) languages.Add(Path.GetFileNameWithoutExtension(files[i]));
        }
        catch (IOException)
        {
            // No locale folder is a shipping bug, but it must not stop the game from opening.
        }
        languages.Sort(System.StringComparer.Ordinal);
        return languages;
    }

    public static void Load(string language)
    {
        Strings.Clear();
        _language = language;

        string? dir = LocaleDirectory();
        if (dir == null) { GD.PushWarning("no data/locale directory found"); return; }

        // English underneath, then the chosen language on top: a partly translated file falls
        // back line by line instead of showing bracketed keys for everything it has not reached.
        if (language != DefaultLanguage) Merge(Path.Combine(dir, DefaultLanguage + ".json"));
        Merge(Path.Combine(dir, language + ".json"));
    }

    /// <summary>Loads only when the language actually changed. Scene changes call this a lot.</summary>
    public static void EnsureLoaded(string language)
    {
        if (_language == language && Strings.Count > 0) return;
        Load(language);
    }

    /// <summary>Adds a scenario's own strings (an imported .ewscn drops one beside the file).</summary>
    public static void MergeFile(string path) => Merge(path);

    /// <summary>
    /// Merges the strings that belong to one scenario, from beside the shipped mission and from
    /// the player's own scenario folder. A shared mission carries its own text, and it has to
    /// read as text rather than as bracketed key numbers.
    /// </summary>
    public static void MergeScenario(string scenarioId)
    {
        if (scenarioId.Length == 0) return;

        string? root = ContentLoader.FindDataDirectory();
        if (root != null) Merge(Path.Combine(root, "scenarios", scenarioId + ".locale.json"));

        Merge(Path.Combine(ScenarioFiles.ScenarioDirectory(), ScenarioFiles.Sanitize(scenarioId) + ".locale.json"));
    }

    public static string Text(string key)
    {
        if (key.Length == 0) return "";
        string value;
        if (Strings.TryGetValue(key, out value)) return value;
        return "[" + key + "]";
    }

    public static string Text(int key) => Text(key.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Text for a key that may legitimately be absent (an optional subtitle, say).</summary>
    public static bool TryText(string key, out string value)
    {
        return Strings.TryGetValue(key, out value);
    }

    // ------------------------------------------------------------------ loading ---

    private static void Merge(string path)
    {
        string text;
        try
        {
            if (!File.Exists(path)) return;
            text = File.ReadAllText(path);
        }
        catch (IOException ex)
        {
            GD.PushWarning("could not read " + path + ": " + ex.Message);
            return;
        }

        try
        {
            using (JsonDocument doc = JsonDocument.Parse(text, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            }))
            {
                JsonElement strings;
                if (!doc.RootElement.TryGetProperty("strings", out strings)) return;
                if (strings.ValueKind != JsonValueKind.Object) return;

                foreach (JsonProperty entry in strings.EnumerateObject())
                {
                    if (entry.Value.ValueKind != JsonValueKind.String) continue;
                    Strings[entry.Name] = entry.Value.GetString() ?? "";
                }
            }
        }
        catch (JsonException ex)
        {
            GD.PushWarning("malformed locale file " + path + ": " + ex.Message);
        }
    }

    private static string? LocaleDirectory()
    {
        string? root = ContentLoader.FindDataDirectory();
        if (root == null) return null;
        string dir = Path.Combine(root, "locale");
        return Directory.Exists(dir) ? dir : null;
    }
}
