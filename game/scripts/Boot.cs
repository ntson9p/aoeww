using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// M1-T2 smoke scene: proves the Godot project references SimCore and that the headless
/// smoke test (<c>godot --headless --path game --quit</c>) prints the version line.
/// From M6 this scene forwards straight into the main menu.
/// </summary>
public partial class Boot : Node2D
{
    public override void _Ready()
    {
        GD.Print($"SimCore {SimInfo.Version} (state v{SimInfo.StateVersion})");

        // Language, hotkeys, palette, volumes and UI scale, before the first screen is drawn.
        GameSettings.ApplyOnce(GetTree());

        string next = "res://scenes/MainMenu.tscn";
        if (ResourceLoader.Exists(next))
        {
            // M6 onwards: hand off to the real front end.
            GetTree().ChangeSceneToFile(next);
        }
        else
        {
            GD.Print("Boot: no main menu yet (pre-M6). Idling.");
        }
    }
}
