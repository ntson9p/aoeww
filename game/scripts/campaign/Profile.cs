using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// The player profile (M10-T1): campaign progress and settings, in <c>user://profile.json</c>.
///
/// Completion is stored as a BITMASK per mission, one bit per difficulty, so "finished on
/// Sergeant" and "finished on Marshal" are both remembered and the campaign screen can show a
/// veteran their highest rank instead of a checkmark. A mission unlocks when the previous one
/// has been completed at ANY difficulty — locking Marshal behind Marshal would be a wall, not a
/// campaign.
/// </summary>
public sealed class Profile
{
    public const string Path = "user://profile.json";
    public const int Version = 1;

    public string Language = Locale.DefaultLanguage;

    // Settings live here too, so one file is the whole player state (plan M10-T1).
    public int MasterVolume = 80;
    public int MusicVolume = 60;
    public int EffectsVolume = 90;
    public bool AbstractGasMode;
    public bool ShowSubtitles = true;
    public int ScrollSpeed = 100;

    // ---- accessibility and controls (M11-T4) ---------------------------------
    /// <summary>UI scale in percent, 75..200.</summary>
    public int UiScale = 100;
    public bool EdgePan = true;
    /// <summary>Index into the palette table in FixConvert; 0 is the default palette.</summary>
    public int ColorPalette;
    public string HotkeyLayout = Hotkeys.DefaultLayout;

    /// <summary>Per-action rebinds on top of the layout: action name to Godot key name.</summary>
    public readonly Dictionary<string, string> HotkeyOverrides = new();

    /// <summary>
    /// Enabled data mods, IN LOAD ORDER (M9-T4). Order is content, not preference: overlays
    /// stack last-wins per id, so two mods touching the same unit give different results
    /// depending on which is on top.
    /// </summary>
    public readonly List<string> EnabledMods = new();

    /// <summary>missionId to a bitmask of completed difficulties (bit index = AiDifficulty).</summary>
    private readonly Dictionary<string, int> _completed = new();

    private static Profile? _current;

    public static Profile Current
    {
        get
        {
            if (_current == null) _current = Load();
            return _current;
        }
    }

    // --------------------------------------------------------------- progress ---

    public bool IsCompleted(string missionId) => CompletedMask(missionId) != 0;

    public bool IsCompleted(string missionId, AiDifficulty difficulty)
        => (CompletedMask(missionId) & (1 << (int)difficulty)) != 0;

    public int CompletedMask(string missionId)
    {
        int mask;
        return _completed.TryGetValue(missionId, out mask) ? mask : 0;
    }

    /// <summary>Highest difficulty this mission has been finished at, or -1.</summary>
    public int HighestCompleted(string missionId)
    {
        int mask = CompletedMask(missionId);
        int highest = -1;
        for (int i = 0; i < 8; i++) if ((mask & (1 << i)) != 0) highest = i;
        return highest;
    }

    public void MarkCompleted(string missionId, AiDifficulty difficulty)
    {
        int mask = CompletedMask(missionId);
        _completed[missionId] = mask | (1 << (int)difficulty);
        Save();
    }

    /// <summary>The first mission is always open; after that, finish the previous one.</summary>
    public bool IsUnlocked(CampaignDef campaign, int missionIndex)
    {
        if (missionIndex <= 0) return true;
        if (missionIndex >= campaign.Missions.Count) return false;
        return IsCompleted(campaign.Missions[missionIndex - 1].Id);
    }

    public int FirstUnfinished(CampaignDef campaign)
    {
        for (int i = 0; i < campaign.Missions.Count; i++)
            if (!IsCompleted(campaign.Missions[i].Id)) return i;
        return campaign.Missions.Count - 1;
    }

    // ------------------------------------------------------------ persistence ---

    public static Profile Load()
    {
        Profile profile = new Profile();

        if (!Godot.FileAccess.FileExists(Path)) return profile;

        string text;
        using (Godot.FileAccess file = Godot.FileAccess.Open(Path, Godot.FileAccess.ModeFlags.Read))
        {
            if (file == null) return profile;
            text = file.GetAsText();
        }

        try
        {
            using (JsonDocument doc = JsonDocument.Parse(text))
            {
                JsonElement root = doc.RootElement;

                profile.Language = GetString(root, "language", Locale.DefaultLanguage);
                profile.MasterVolume = GetInt(root, "masterVolume", 80);
                profile.MusicVolume = GetInt(root, "musicVolume", 60);
                profile.EffectsVolume = GetInt(root, "effectsVolume", 90);
                profile.ScrollSpeed = GetInt(root, "scrollSpeed", 100);
                profile.AbstractGasMode = GetBool(root, "abstractGasMode", false);
                profile.ShowSubtitles = GetBool(root, "showSubtitles", true);
                profile.UiScale = GetInt(root, "uiScale", 100);
                profile.EdgePan = GetBool(root, "edgePan", true);
                profile.ColorPalette = GetInt(root, "colorPalette", 0);
                profile.HotkeyLayout = GetString(root, "hotkeyLayout", Hotkeys.DefaultLayout);

                JsonElement hotkeys;
                if (root.TryGetProperty("hotkeys", out hotkeys) && hotkeys.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty entry in hotkeys.EnumerateObject())
                        if (entry.Value.ValueKind == JsonValueKind.String)
                            profile.HotkeyOverrides[entry.Name] = entry.Value.GetString() ?? "";
                }

                JsonElement mods;
                if (root.TryGetProperty("mods", out mods) && mods.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement entry in mods.EnumerateArray())
                        if (entry.ValueKind == JsonValueKind.String)
                            profile.EnabledMods.Add(entry.GetString() ?? "");
                }

                JsonElement completed;
                if (root.TryGetProperty("completed", out completed) && completed.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty entry in completed.EnumerateObject())
                    {
                        int mask;
                        if (entry.Value.ValueKind == JsonValueKind.Number && entry.Value.TryGetInt32(out mask))
                            profile._completed[entry.Name] = mask;
                    }
                }
            }
        }
        catch (JsonException ex)
        {
            // A corrupt profile costs progress, which is bad; refusing to start costs the game,
            // which is worse. Keep the broken file for support and carry on with a fresh one.
            GD.PushWarning("profile.json is unreadable (" + ex.Message + "); starting a fresh profile");
        }

        return profile;
    }

    public void Save()
    {
        StringBuilder sb = new StringBuilder(512);
        sb.Append("{\n");
        sb.Append("  \"version\": ").Append(Version).Append(",\n");
        sb.Append("  \"language\": \"").Append(Language).Append("\",\n");
        sb.Append("  \"masterVolume\": ").Append(MasterVolume).Append(",\n");
        sb.Append("  \"musicVolume\": ").Append(MusicVolume).Append(",\n");
        sb.Append("  \"effectsVolume\": ").Append(EffectsVolume).Append(",\n");
        sb.Append("  \"scrollSpeed\": ").Append(ScrollSpeed).Append(",\n");
        sb.Append("  \"abstractGasMode\": ").Append(AbstractGasMode ? "true" : "false").Append(",\n");
        sb.Append("  \"showSubtitles\": ").Append(ShowSubtitles ? "true" : "false").Append(",\n");
        sb.Append("  \"uiScale\": ").Append(UiScale).Append(",\n");
        sb.Append("  \"edgePan\": ").Append(EdgePan ? "true" : "false").Append(",\n");
        sb.Append("  \"colorPalette\": ").Append(ColorPalette).Append(",\n");
        sb.Append("  \"hotkeyLayout\": \"").Append(HotkeyLayout).Append("\",\n");

        // Only the rebinds are stored, never the whole table: a layout the player never
        // touched must keep following its file when that file changes.
        sb.Append("  \"hotkeys\": {");
        List<string> bound = new List<string>(HotkeyOverrides.Keys);
        bound.Sort(System.StringComparer.Ordinal);
        for (int i = 0; i < bound.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append("\n    \"").Append(bound[i]).Append("\": \"")
              .Append(HotkeyOverrides[bound[i]]).Append('\"');
        }
        sb.Append(bound.Count > 0 ? "\n  },\n" : "},\n");

        // Order is preserved exactly: it is the overlay stacking order, not a display choice.
        sb.Append("  \"mods\": [");
        for (int i = 0; i < EnabledMods.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append('\"').Append(EnabledMods[i]).Append('\"');
        }
        sb.Append("],\n");

        sb.Append("  \"completed\": {");

        bool first = true;
        List<string> keys = new List<string>(_completed.Keys);
        keys.Sort(System.StringComparer.Ordinal);      // stable file: a diffable save is a debuggable save
        for (int i = 0; i < keys.Count; i++)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append("\n    \"").Append(keys[i]).Append("\": ").Append(_completed[keys[i]]);
        }
        sb.Append(keys.Count > 0 ? "\n  }\n}\n" : "}\n}\n");

        using (Godot.FileAccess file = Godot.FileAccess.Open(Path, Godot.FileAccess.ModeFlags.Write))
        {
            if (file == null) { GD.PushError("could not write " + Path); return; }
            file.StoreString(sb.ToString());
        }
    }

    private static string GetString(JsonElement e, string name, string fallback)
    {
        JsonElement value;
        if (!e.TryGetProperty(name, out value) || value.ValueKind != JsonValueKind.String) return fallback;
        return value.GetString() ?? fallback;
    }

    private static int GetInt(JsonElement e, string name, int fallback)
    {
        JsonElement value;
        int result;
        if (!e.TryGetProperty(name, out value) || value.ValueKind != JsonValueKind.Number) return fallback;
        return value.TryGetInt32(out result) ? result : fallback;
    }

    private static bool GetBool(JsonElement e, string name, bool fallback)
    {
        JsonElement value;
        if (!e.TryGetProperty(name, out value)) return fallback;
        if (value.ValueKind == JsonValueKind.True) return true;
        if (value.ValueKind == JsonValueKind.False) return false;
        return fallback;
    }
}
