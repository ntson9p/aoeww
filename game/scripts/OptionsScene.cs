using System.Collections.Generic;
using Godot;

namespace Entrenched.Game;

/// <summary>
/// Options and accessibility (M11-T4): language, volumes, subtitles, the DESIGN §8.5 content
/// toggle, UI scale, edge pan and scroll speed, colourblind palettes, and fully rebindable
/// hotkeys with the shipped layouts as a starting point.
///
/// Everything writes straight into the profile and applies immediately — an options screen that
/// needs a restart to show its effect is an options screen nobody trusts.
/// </summary>
public partial class OptionsScene : Control
{
    private Profile _profile = null!;
    private Label _status = null!;
    private VBoxContainer _bindingRows = null!;

    /// <summary>Action waiting for its next key press, or None.</summary>
    private GameAction _capturing = GameAction.None;
    private readonly Dictionary<GameAction, Button> _bindingButtons = new();

    private static readonly int[] UiScales = { 75, 100, 125, 150, 200 };

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        _profile = Profile.Current;
        GameSettings.ApplyOnce(GetTree());

        ScrollContainer scroll = new ScrollContainer();
        scroll.SetAnchorsPreset(LayoutPreset.FullRect);
        scroll.OffsetLeft = 60;
        scroll.OffsetTop = 40;
        scroll.OffsetRight = -60;
        scroll.OffsetBottom = -40;
        AddChild(scroll);

        VBoxContainer root = new VBoxContainer();
        root.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        scroll.AddChild(root);

        Label title = new Label { Text = "OPTIONS" };
        title.AddThemeFontSizeOverride("font_size", 32);
        root.AddChild(title);

        BuildGeneral(root);
        BuildAudio(root);
        BuildAccessibility(root);
        BuildHotkeys(root);

        root.AddChild(new HSeparator());
        _status = new Label { Text = "Changes apply immediately and are saved to user://profile.json." };
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        root.AddChild(_status);

        root.AddChild(NewButton("Back", () =>
        {
            _profile.Save();
            GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn");
        }));
    }

    // ----------------------------------------------------------------- sections ---

    private void BuildGeneral(VBoxContainer root)
    {
        root.AddChild(Heading("General"));

        OptionButton language = new OptionButton();
        List<string> languages = Locale.Available();
        if (languages.Count == 0) languages.Add(Locale.DefaultLanguage);
        int selected = 0;
        for (int i = 0; i < languages.Count; i++)
        {
            language.AddItem(languages[i]);
            if (languages[i] == _profile.Language) selected = i;
        }
        language.Selected = selected;
        language.ItemSelected += index =>
        {
            _profile.Language = languages[(int)index];
            Locale.Load(_profile.Language);
            Save("Language: " + _profile.Language + " (reopen a screen to retranslate it)");
        };
        root.AddChild(Row("Language", language, "Text language for menus, missions and subtitles."));

        CheckBox subtitles = new CheckBox { Text = "Subtitles", ButtonPressed = _profile.ShowSubtitles };
        subtitles.Toggled += pressed => { _profile.ShowSubtitles = pressed; Save("Subtitles " + OnOff(pressed)); };
        subtitles.TooltipText = "Show narration and voice lines as text. German and French barks stay in their own language by design.";
        root.AddChild(subtitles);

        CheckBox gas = new CheckBox { Text = "Abstract chemical weapons", ButtonPressed = _profile.AbstractGasMode };
        gas.Toggled += pressed => { _profile.AbstractGasMode = pressed; Save("Abstract gas mode " + OnOff(pressed)); };
        gas.TooltipText = "DESIGN 8.5 content toggle: renames and de-emphasises gas effects. Missions still function identically.";
        root.AddChild(gas);
    }

    private void BuildAudio(VBoxContainer root)
    {
        root.AddChild(Heading("Audio"));

        root.AddChild(Row("Master", NewSlider(_profile.MasterVolume, value =>
        {
            _profile.MasterVolume = value;
            GameSettings.ApplyAudio(_profile);
            Save("Master volume " + value);
        }), "Overall volume."));

        root.AddChild(Row("Music", NewSlider(_profile.MusicVolume, value =>
        {
            _profile.MusicVolume = value;
            GameSettings.ApplyAudio(_profile);
            Save("Music volume " + value);
        }), "Music bed volume."));

        root.AddChild(Row("Effects", NewSlider(_profile.EffectsVolume, value =>
        {
            _profile.EffectsVolume = value;
            GameSettings.ApplyAudio(_profile);
            Save("Effects volume " + value);
        }), "Weapons, voices and world sound."));
    }

    private void BuildAccessibility(VBoxContainer root)
    {
        root.AddChild(Heading("Accessibility and camera"));

        OptionButton palette = new OptionButton();
        for (int i = 0; i < FixConvert.PaletteNames.Length; i++) palette.AddItem(FixConvert.PaletteNames[i]);
        palette.Selected = Mathf.Clamp(_profile.ColorPalette, 0, FixConvert.PaletteNames.Length - 1);
        palette.ItemSelected += index =>
        {
            _profile.ColorPalette = (int)index;
            FixConvert.Palette = _profile.ColorPalette;
            Save("Player colours: " + FixConvert.PaletteNames[_profile.ColorPalette]);
        };
        root.AddChild(Row("Player colours", palette,
                          "Whose unit that is must never be ambiguous. Verified against the DESIGN 6.5 faction colours."));

        OptionButton scale = new OptionButton();
        int scaleIndex = 1;
        for (int i = 0; i < UiScales.Length; i++)
        {
            scale.AddItem(UiScales[i] + "%");
            if (UiScales[i] == _profile.UiScale) scaleIndex = i;
        }
        scale.Selected = scaleIndex;
        scale.ItemSelected += index =>
        {
            _profile.UiScale = UiScales[(int)index];
            GameSettings.ApplyUiScale(GetTree(), _profile);
            Save("UI scale " + _profile.UiScale + "%");
        };
        root.AddChild(Row("UI scale", scale, "Scales the whole interface."));

        CheckBox edgePan = new CheckBox { Text = "Edge panning", ButtonPressed = _profile.EdgePan };
        edgePan.Toggled += pressed => { _profile.EdgePan = pressed; Save("Edge panning " + OnOff(pressed)); };
        edgePan.TooltipText = "Move the camera when the pointer touches the edge of the screen.";
        root.AddChild(edgePan);

        root.AddChild(Row("Scroll speed", NewSlider(_profile.ScrollSpeed, value =>
        {
            _profile.ScrollSpeed = Mathf.Max(20, value);
            Save("Scroll speed " + _profile.ScrollSpeed);
        }), "Keyboard and edge panning speed, as a percentage of the default."));
    }

    private void BuildHotkeys(VBoxContainer root)
    {
        root.AddChild(Heading("Hotkeys"));

        OptionButton layout = new OptionButton();
        List<string> layouts = Hotkeys.AvailableLayouts();
        if (layouts.Count == 0) layouts.Add(Hotkeys.DefaultLayout);
        int selected = 0;
        for (int i = 0; i < layouts.Count; i++)
        {
            layout.AddItem(layouts[i]);
            if (layouts[i] == _profile.HotkeyLayout) selected = i;
        }
        layout.Selected = selected;
        layout.ItemSelected += index =>
        {
            _profile.HotkeyLayout = layouts[(int)index];
            _profile.HotkeyOverrides.Clear();
            Hotkeys.Load(_profile.HotkeyLayout, _profile.HotkeyOverrides);
            RefreshBindings();
            Save("Hotkey layout: " + _profile.HotkeyLayout + " (custom bindings cleared)");
        };
        root.AddChild(Row("Layout", layout, "Layouts are data files in data/hotkeys."));

        root.AddChild(NewButton("Reset bindings to layout", () =>
        {
            Hotkeys.ResetToLayout(_profile);
            RefreshBindings();
            Save("Bindings reset to " + _profile.HotkeyLayout);
        }));

        _bindingRows = new VBoxContainer();
        root.AddChild(_bindingRows);
        RefreshBindings();
    }

    private void RefreshBindings()
    {
        _bindingButtons.Clear();
        foreach (Node child in _bindingRows.GetChildren()) child.QueueFree();

        foreach (GameAction action in System.Enum.GetValues<GameAction>())
        {
            if (action == GameAction.None) continue;

            GameAction captured = action;
            Button button = new Button { Text = Hotkeys.KeyName(action) };
            button.CustomMinimumSize = new Vector2(150, 28);
            button.TooltipText = "Click, then press the key to bind to " + action + ".";
            button.Pressed += () =>
            {
                _capturing = captured;
                button.Text = "press a key...";
                _status.Text = "Press a key for " + captured + ", or Escape to cancel.";
            };

            _bindingButtons[action] = button;
            _bindingRows.AddChild(Row(Readable(action), button, ""));
        }
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (_capturing == GameAction.None) return;

        InputEventKey key = @event as InputEventKey;
        if (key == null || !key.Pressed || key.Echo) return;

        GameAction action = _capturing;
        _capturing = GameAction.None;

        if (key.Keycode == Key.Escape && action != GameAction.Cancel)
        {
            RefreshBindings();
            _status.Text = "Rebinding cancelled.";
            GetViewport().SetInputAsHandled();
            return;
        }

        Hotkeys.Rebind(_profile, action, key.Keycode);
        RefreshBindings();
        _status.Text = Readable(action) + " is now " + key.Keycode;
        GetViewport().SetInputAsHandled();
    }

    // ------------------------------------------------------------------ helpers ---

    private void Save(string message)
    {
        _profile.Save();
        if (_status != null) _status.Text = message;
    }

    private static string OnOff(bool value) => value ? "on" : "off";

    /// <summary>"StanceStandGround" reads as "Stance stand ground" in a settings list.</summary>
    private static string Readable(GameAction action)
    {
        string name = action.ToString();
        System.Text.StringBuilder sb = new System.Text.StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (i > 0 && char.IsUpper(c)) sb.Append(' ').Append(char.ToLowerInvariant(c));
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private static Label Heading(string text)
    {
        Label label = new Label { Text = text.ToUpperInvariant() };
        label.AddThemeFontSizeOverride("font_size", 20);
        return label;
    }

    private static HBoxContainer Row(string caption, Control control, string tooltip)
    {
        HBoxContainer row = new HBoxContainer();
        Label label = new Label { Text = caption };
        label.CustomMinimumSize = new Vector2(220, 0);
        if (tooltip.Length > 0)
        {
            // Doubles as the screen-reader description until the engine accessibility pass.
            label.TooltipText = tooltip;
            control.TooltipText = tooltip;
        }
        row.AddChild(label);
        row.AddChild(control);
        return row;
    }

    private static HSlider NewSlider(int value, System.Action<int> write)
    {
        HSlider slider = new HSlider { MinValue = 0, MaxValue = 100, Step = 1, Value = value };
        slider.CustomMinimumSize = new Vector2(260, 24);
        slider.ValueChanged += v => write((int)v);
        return slider;
    }

    private static Button NewButton(string text, System.Action pressed)
    {
        Button button = new Button { Text = text };
        button.CustomMinimumSize = new Vector2(220, 32);
        button.Pressed += () => pressed();
        return button;
    }
}
