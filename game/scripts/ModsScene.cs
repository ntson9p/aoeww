using System.Collections.Generic;
using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// The mods panel (M9-T4): which data overlays are on, in what order, and what checksum the
/// result has.
///
/// ORDER is content, not preference. Overlays stack last-wins per id, so two mods that touch the
/// same unit produce different games depending on which sits on top — which is why this screen
/// makes the order explicit and movable rather than sorting alphabetically and hoping.
///
/// The checksum is displayed because it is the thing multiplayer compares: two players whose
/// checksums differ cannot join each other, and this is where they find out why.
/// </summary>
public partial class ModsScene : Control
{
    private ItemList _available = null!;
    private ItemList _enabled = null!;
    private Label _status = null!;

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        GameSettings.ApplyOnce(GetTree());

        VBoxContainer root = new VBoxContainer();
        root.Position = new Vector2(60, 40);
        AddChild(root);

        Label title = new Label { Text = "DATA MODS" };
        title.AddThemeFontSizeOverride("font_size", 32);
        root.AddChild(title);

        root.AddChild(new Label
        {
            Text = "A mod is a folder under mods/ that mirrors data/. Overlays stack top to bottom, "
                 + "last wins per id. Enabling a mod changes the data checksum, so a modded client "
                 + "and a vanilla one cannot join each other.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(880, 60),
        });

        HBoxContainer columns = new HBoxContainer();
        root.AddChild(columns);

        VBoxContainer left = new VBoxContainer();
        columns.AddChild(left);
        left.AddChild(new Label { Text = "Available" });
        _available = NewList();
        left.AddChild(_available);
        left.AddChild(NewButton("Enable ->", EnableSelected));

        VBoxContainer right = new VBoxContainer();
        columns.AddChild(right);
        right.AddChild(new Label { Text = "Enabled (load order)" });
        _enabled = NewList();
        right.AddChild(_enabled);

        HBoxContainer order = new HBoxContainer();
        order.AddChild(NewButton("Disable", DisableSelected));
        order.AddChild(NewButton("Move up", () => Move(-1)));
        order.AddChild(NewButton("Move down", () => Move(1)));
        right.AddChild(order);

        root.AddChild(new HSeparator());
        _status = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _status.CustomMinimumSize = new Vector2(880, 90);
        root.AddChild(_status);

        root.AddChild(NewButton("Back", () => GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn")));

        Refresh();
    }

    private void Refresh()
    {
        Profile profile = Profile.Current;

        _available.Clear();
        List<string> mods = ContentLoader.AvailableMods();
        for (int i = 0; i < mods.Count; i++)
            if (!profile.EnabledMods.Contains(mods[i])) _available.AddItem(mods[i]);

        _enabled.Clear();
        for (int i = 0; i < profile.EnabledMods.Count; i++)
            _enabled.AddItem((i + 1) + ".  " + profile.EnabledMods[i]);

        Reload();
    }

    /// <summary>
    /// Reloads content with the current stack and reports what came out. Validation errors are
    /// shown here rather than at match start, because a mod that breaks the roster should stop
    /// the player on this screen, not thirty seconds into a game.
    /// </summary>
    private void Reload()
    {
        ContentLoader.Invalidate();

        string error;
        GameData? data = ContentLoader.Load(out error);

        if (data == null)
        {
            _status.Text = "CONTENT ERROR with this mod stack:\n" + error +
                           "\n\nDisable the offending mod; the game cannot start like this.";
            return;
        }

        _status.Text = "Loaded " + data.DefCount + " defs, " + data.TechCount + " techs, " +
                       data.Factions.Length + " factions.\n" +
                       "Data checksum " + data.DataChecksum.ToString("X16") +
                       (Profile.Current.EnabledMods.Count == 0
                        ? "   (unmodified)"
                        : "   (" + Profile.Current.EnabledMods.Count + " overlay(s) applied)");
    }

    private void EnableSelected()
    {
        int[] selected = _available.GetSelectedItems();
        if (selected.Length == 0) return;

        Profile.Current.EnabledMods.Add(_available.GetItemText(selected[0]));
        Profile.Current.Save();
        Refresh();
    }

    private void DisableSelected()
    {
        int index = SelectedEnabledIndex();
        if (index < 0) return;

        Profile.Current.EnabledMods.RemoveAt(index);
        Profile.Current.Save();
        Refresh();
    }

    private void Move(int delta)
    {
        int index = SelectedEnabledIndex();
        if (index < 0) return;

        List<string> mods = Profile.Current.EnabledMods;
        int target = index + delta;
        if (target < 0 || target >= mods.Count) return;

        string moved = mods[index];
        mods[index] = mods[target];
        mods[target] = moved;
        Profile.Current.Save();

        Refresh();
        if (target < _enabled.ItemCount) _enabled.Select(target);
    }

    private int SelectedEnabledIndex()
    {
        int[] selected = _enabled.GetSelectedItems();
        return selected.Length == 0 ? -1 : selected[0];
    }

    private static ItemList NewList()
    {
        ItemList list = new ItemList();
        list.CustomMinimumSize = new Vector2(420, 260);
        list.AllowReselect = true;
        return list;
    }

    private static Button NewButton(string text, System.Action pressed)
    {
        Button button = new Button { Text = text };
        button.CustomMinimumSize = new Vector2(130, 30);
        button.Pressed += () => pressed();
        return button;
    }
}
