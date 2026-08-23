using System.IO;
using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// The match scene. Builds its own node tree in code so the whole layout is reviewable in one
/// file and cannot silently drift when the editor rewrites a .tscn.
/// </summary>
public partial class MatchScene : Node2D
{
    /// <summary>Set by the skirmish setup screen before the scene is entered.</summary>
    public static MatchSetup PendingSetup = MatchSetup.Default();

    private SimRunner _runner = null!;
    private CameraController _camera = null!;
    private WorldRenderer _world = null!;
    private InputController _input = null!;
    private Hud _hud = null!;
    private Minimap _minimap = null!;
    private AudioDirector _audio = null!;
    private Label _errorLabel = null!;

    public override void _Ready()
    {
        GameData? data = ContentLoader.Load(out string error);
        if (data == null)
        {
            ShowFatal("Content failed to load:\n" + error);
            return;
        }

        MatchConfig config = PendingSetup.BuildConfig(data);

        _runner = new SimRunner { Name = "SimRunner" };
        AddChild(_runner);
        _runner.Initialize(data, config, PendingSetup.LocalPlayer);

        _camera = new CameraController { Name = "Camera" };
        AddChild(_camera);
        _camera.SetMapSize(config.MapWidth, config.MapHeight);

        _world = new WorldRenderer { Name = "World", Runner = _runner, Camera = _camera };
        AddChild(_world);

        _hud = new Hud { Name = "Hud", Runner = _runner };
        AddChild(_hud);

        _input = new InputController { Name = "Input", Runner = _runner, World = _world, Hud = _hud };
        AddChild(_input);
        _hud.Input = _input;

        _minimap = new Minimap { Name = "Minimap", Runner = _runner, Camera = _camera };
        CanvasLayer minimapLayer = new CanvasLayer { Layer = 11 };
        AddChild(minimapLayer);
        Control minimapAnchor = new Control();
        minimapAnchor.SetAnchorsPreset(Control.LayoutPreset.BottomRight);
        minimapAnchor.Position = new Vector2(1370, 660);
        minimapLayer.AddChild(minimapAnchor);
        minimapAnchor.AddChild(_minimap);

        _audio = new AudioDirector { Name = "Audio", Runner = _runner, Camera = _camera, Minimap = _minimap };
        AddChild(_audio);

        _runner.Ticked += OnTicked;

        // Open on the local player's home so the first frame is not an empty corner of the map.
        _camera.CenterOn(FindHome(data, _runner.Sim.State, PendingSetup.LocalPlayer));

        GD.Print("Match started: " + config.MapWidth + "x" + config.MapHeight +
                 ", " + config.PlayerCount + " players, seed " + config.Seed +
                 ", data checksum " + data.DataChecksum.ToString("X16"));
    }

    private void OnTicked(RenderSnapshot snapshot)
    {
        _audio.Consume(snapshot);
    }

    private static Vector2 FindHome(GameData data, SimState state, int player)
    {
        for (int slot = 0; slot < state.Entities.Count; slot++)
        {
            Entity? e = state.Entities[slot];
            if (e == null || !e.IsAlive || e.PlayerId != player) continue;
            if (data.Def(e.DefId).Role != UnitRole.Hq) continue;
            return FixConvert.ToPixels(e.Pos);
        }
        return new Vector2(state.Map.W * FixConvert.TILE_PX * 0.5f, state.Map.H * FixConvert.TILE_PX * 0.5f);
    }

    private void ShowFatal(string message)
    {
        CanvasLayer layer = new CanvasLayer();
        AddChild(layer);
        _errorLabel = new Label
        {
            Text = message,
            Position = new Vector2(40, 40),
            Size = new Vector2(1200, 600),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        layer.AddChild(_errorLabel);
        GD.PushError(message);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        InputEventKey key = @event as InputEventKey;
        if (key == null || !key.Pressed || key.Echo) return;

        if (key.Keycode == Key.F10)
        {
            _runner.TogglePause();
        }
        else if (key.Keycode == Key.F5)
        {
            string path = "user://quicksave.ews";
            _runner.SaveTo(path);
            _hud.Flash("Saved to " + path);
        }
        else if (key.Keycode == Key.F1)
        {
            GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn");
        }
    }
}

/// <summary>What the setup screen chose. Kept tiny: it is the whole match contract.</summary>
public sealed class MatchSetup
{
    public int MapSize = 144;
    public string MapId = "picardy";
    public ulong Seed = 20260824;
    public int LocalPlayer;
    public string[] Factions = { "germany", "france" };
    public bool[] IsAi = { false, true };
    public AiDifficulty[] Difficulty = { AiDifficulty.Captain, AiDifficulty.Captain };
    public int PopCap = 200;
    public bool VictoryConquest = true;
    public bool VictoryMonument = true;
    public bool VictorySupplyControl = true;
    public bool RevealMap;

    public static MatchSetup Default() => new MatchSetup();

    public MatchConfig BuildConfig(GameData data)
    {
        MatchConfig cfg = new MatchConfig
        {
            MapWidth = MapSize,
            MapHeight = MapSize,
            Seed = Seed,
            MapScriptId = data.MapScriptIdOf(MapId),
            PopCap = PopCap,
            VictoryConquest = VictoryConquest,
            VictoryMonument = VictoryMonument,
            VictorySupplyControl = VictorySupplyControl,
            RevealMap = RevealMap,
            DevCheats = OS.IsDebugBuild(),
        };

        cfg.Players = new PlayerSetup[Factions.Length];
        for (int i = 0; i < Factions.Length; i++)
        {
            PlayerSetup p = default;
            p.FactionId = data.FactionIdOf(Factions[i]);
            p.Team = i;
            p.ColorIndex = i;
            p.IsAi = i < IsAi.Length && IsAi[i];
            p.AiDifficulty = i < Difficulty.Length ? Difficulty[i] : AiDifficulty.Captain;
            cfg.Players[i] = p;
        }
        return cfg;
    }
}

/// <summary>
/// Loads <c>data/</c> from beside the executable, from the Godot project, or from the repo.
/// The sim itself never touches the file system: it only ever sees an IDataProvider.
/// </summary>
public static class ContentLoader
{
    private static GameData? _cached;

    public static GameData? Load(out string error)
    {
        error = "";
        if (_cached != null) return _cached;

        string? dir = FindDataDirectory();
        if (dir == null)
        {
            error = "could not find a data/ directory next to the executable or in the project tree";
            return null;
        }

        DataLoadResult result = DataLoader.Load(new FileDataProvider(dir));
        if (!result.Ok)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine(dir + " has " + result.Errors.Count + " validation error(s):");
            for (int i = 0; i < result.Errors.Count && i < 25; i++) sb.AppendLine("  " + result.Errors[i]);
            error = sb.ToString();
            return null;
        }

        _cached = result.Data;
        return _cached;
    }

    public static string? FindDataDirectory()
    {
        string projectData = ProjectSettings.GlobalizePath("res://data");
        if (Directory.Exists(projectData) && File.Exists(Path.Combine(projectData, "units.json"))) return projectData;

        DirectoryInfo? cur = new DirectoryInfo(ProjectSettings.GlobalizePath("res://"));
        for (int i = 0; i < 8 && cur != null; i++)
        {
            string candidate = Path.Combine(cur.FullName, "data");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "units.json"))) return candidate;
            cur = cur.Parent;
        }
        return null;
    }
}
