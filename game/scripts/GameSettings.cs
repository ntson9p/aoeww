using Godot;

namespace Entrenched.Game;

/// <summary>
/// Applies the profile's settings to the running game (M11-T4).
///
/// One place does it, and every scene that could be entered first calls it, because settings
/// that only take effect after a trip through the options screen are the classic way a
/// colourblind palette or a UI scale silently fails to apply on launch.
/// </summary>
public static class GameSettings
{
    private static bool _applied;

    /// <summary>Called from Boot and from every scene that can be entered directly.</summary>
    public static void ApplyOnce(SceneTree tree)
    {
        if (_applied) return;
        Apply(tree, Profile.Current);
    }

    public static void Apply(SceneTree tree, Profile profile)
    {
        _applied = true;

        Locale.EnsureLoaded(profile.Language);
        Hotkeys.EnsureLoaded(profile);
        FixConvert.Palette = profile.ColorPalette;

        ApplyAudio(profile);
        ApplyUiScale(tree, profile);
    }

    public static void ApplyAudio(Profile profile)
    {
        SetBus("Master", profile.MasterVolume);
        SetBus("Music", profile.MusicVolume);
        SetBus("Effects", profile.EffectsVolume);
    }

    /// <summary>
    /// The Music and Effects buses arrive with the audio assets (plan 12); until then only
    /// Master exists and the other two are silently skipped rather than logged every frame.
    /// </summary>
    private static void SetBus(string name, int percent)
    {
        int index = AudioServer.GetBusIndex(name);
        if (index < 0) return;
        AudioServer.SetBusVolumeDb(index, PercentToDb(percent));
        AudioServer.SetBusMute(index, percent <= 0);
    }

    private static float PercentToDb(int percent)
    {
        if (percent <= 0) return -80f;
        return Mathf.LinearToDb(Mathf.Clamp(percent, 0, 100) / 100f);
    }

    public static void ApplyUiScale(SceneTree tree, Profile profile)
    {
        if (tree == null) return;
        Window root = tree.Root;
        if (root == null) return;
        root.ContentScaleFactor = Mathf.Clamp(profile.UiScale, 50, 250) / 100f;
    }
}
