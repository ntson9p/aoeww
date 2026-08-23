using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Entrenched.Game;

/// <summary>
/// Every rebindable action. The list is CLOSED and its names are what a layout file and a saved
/// profile store, so renaming a member breaks saved bindings — add, never rename.
/// </summary>
public enum GameAction
{
    None = 0,
    Cancel,
    AttackMove,
    Patrol,
    StanceStandGround,
    StanceAggressive,
    StanceDefensive,
    Stop,
    DigIn,
    Ungarrison,
    WhistleCharge,
    Delete,
    CenterOnSelection,
    IdleWorker,
    Pause,
    QuickSave,
    Menu,
}

/// <summary>
/// Rebindable hotkeys (M11-T4), loaded from <c>data/hotkeys/*.json</c> layouts with the
/// player's own overrides on top.
///
/// Layouts are DATA for the same reason everything else here is: shipping the AoE2:DE-style
/// grid layout should not need a code change, and a player who wants their own can write one.
/// Bindings live in the profile as action-name to key-name, never as raw key codes, so a
/// profile survives an engine upgrade that renumbers the enum.
/// </summary>
public static class Hotkeys
{
    public const string DefaultLayout = "default";

    private static readonly Dictionary<GameAction, Key> Bindings = new();
    private static string _layout = "";

    public static string Layout => _layout;

    public static IReadOnlyDictionary<GameAction, Key> Current => Bindings;

    /// <summary>Layout ids with a file in data/hotkeys, ordinal-sorted.</summary>
    public static List<string> AvailableLayouts()
    {
        List<string> layouts = new List<string>();
        string? dir = LayoutDirectory();
        if (dir == null) return layouts;

        try
        {
            string[] files = Directory.GetFiles(dir, "*.json");
            for (int i = 0; i < files.Length; i++) layouts.Add(Path.GetFileNameWithoutExtension(files[i]));
        }
        catch (IOException)
        {
            // A missing hotkeys folder falls back to the built-in defaults below.
        }
        layouts.Sort(System.StringComparer.Ordinal);
        return layouts;
    }

    /// <summary>Loads a layout and then applies the profile's per-action overrides.</summary>
    public static void Load(string layout, IReadOnlyDictionary<string, string>? overrides)
    {
        Bindings.Clear();
        _layout = layout;

        ApplyBuiltInDefaults();
        MergeLayoutFile(layout);

        if (overrides == null) return;
        foreach (KeyValuePair<string, string> entry in overrides)
        {
            GameAction action;
            Key key;
            if (!System.Enum.TryParse<GameAction>(entry.Key, true, out action)) continue;
            if (!System.Enum.TryParse<Key>(entry.Value, true, out key)) continue;
            Bindings[action] = key;
        }
    }

    public static void EnsureLoaded(Profile profile)
    {
        if (Bindings.Count > 0 && _layout == profile.HotkeyLayout) return;
        Load(profile.HotkeyLayout, profile.HotkeyOverrides);
    }

    /// <summary>The action a key press means, or None.</summary>
    public static GameAction ActionFor(Key key)
    {
        foreach (KeyValuePair<GameAction, Key> entry in Bindings)
            if (entry.Value == key) return entry.Key;
        return GameAction.None;
    }

    public static Key KeyFor(GameAction action)
    {
        Key key;
        return Bindings.TryGetValue(action, out key) ? key : Key.None;
    }

    public static string KeyName(GameAction action)
    {
        Key key = KeyFor(action);
        return key == Key.None ? "-" : key.ToString();
    }

    /// <summary>
    /// Rebinds one action, clearing any other action holding that key. A duplicate binding is
    /// not an error the player would understand — it is a key that does two things at once.
    /// </summary>
    public static void Rebind(Profile profile, GameAction action, Key key)
    {
        if (action == GameAction.None || key == Key.None) return;

        List<GameAction> clashes = new List<GameAction>();
        foreach (KeyValuePair<GameAction, Key> entry in Bindings)
            if (entry.Value == key && entry.Key != action) clashes.Add(entry.Key);

        for (int i = 0; i < clashes.Count; i++)
        {
            Bindings[clashes[i]] = Key.None;
            profile.HotkeyOverrides[clashes[i].ToString()] = Key.None.ToString();
        }

        Bindings[action] = key;
        profile.HotkeyOverrides[action.ToString()] = key.ToString();
        profile.Save();
    }

    public static void ResetToLayout(Profile profile)
    {
        profile.HotkeyOverrides.Clear();
        profile.Save();
        Load(profile.HotkeyLayout, profile.HotkeyOverrides);
    }

    // ------------------------------------------------------------------ loading ---

    /// <summary>
    /// The built-ins exist so the game is playable even with no data/hotkeys folder at all —
    /// a control scheme is not something to lose to a missing file.
    /// </summary>
    private static void ApplyBuiltInDefaults()
    {
        Bindings[GameAction.Cancel] = Key.Escape;
        Bindings[GameAction.AttackMove] = Key.Q;
        Bindings[GameAction.Patrol] = Key.P;
        Bindings[GameAction.StanceStandGround] = Key.H;
        Bindings[GameAction.StanceAggressive] = Key.J;
        Bindings[GameAction.StanceDefensive] = Key.K;
        Bindings[GameAction.Stop] = Key.N;
        Bindings[GameAction.DigIn] = Key.G;
        Bindings[GameAction.Ungarrison] = Key.U;
        Bindings[GameAction.WhistleCharge] = Key.C;
        Bindings[GameAction.Delete] = Key.Delete;
        Bindings[GameAction.CenterOnSelection] = Key.Space;
        Bindings[GameAction.IdleWorker] = Key.Period;
        Bindings[GameAction.Pause] = Key.F10;
        Bindings[GameAction.QuickSave] = Key.F5;
        Bindings[GameAction.Menu] = Key.F1;
    }

    private static void MergeLayoutFile(string layout)
    {
        string? dir = LayoutDirectory();
        if (dir == null) return;

        string path = Path.Combine(dir, layout + ".json");
        string text;
        try
        {
            if (!File.Exists(path)) return;
            text = File.ReadAllText(path);
        }
        catch (IOException ex)
        {
            GD.PushWarning("could not read hotkey layout " + path + ": " + ex.Message);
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
                JsonElement bindings;
                if (!doc.RootElement.TryGetProperty("bindings", out bindings)) return;
                if (bindings.ValueKind != JsonValueKind.Object) return;

                foreach (JsonProperty entry in bindings.EnumerateObject())
                {
                    GameAction action;
                    if (!System.Enum.TryParse<GameAction>(entry.Name, true, out action))
                    {
                        GD.PushWarning(path + " binds unknown action '" + entry.Name + "'");
                        continue;
                    }

                    string keyName = entry.Value.GetString() ?? "";
                    Key key;
                    if (!System.Enum.TryParse<Key>(keyName, true, out key))
                    {
                        GD.PushWarning(path + " names unknown key '" + keyName + "'");
                        continue;
                    }
                    Bindings[action] = key;
                }
            }
        }
        catch (JsonException ex)
        {
            GD.PushWarning("malformed hotkey layout " + path + ": " + ex.Message);
        }
    }

    private static string? LayoutDirectory()
    {
        string? root = ContentLoader.FindDataDirectory();
        if (root == null) return null;
        string dir = Path.Combine(root, "hotkeys");
        return Directory.Exists(dir) ? dir : null;
    }
}
