using System.Collections.Generic;
using System.IO;
using Godot;
using Entrenched.Sim;
using Entrenched.Net;

namespace Entrenched.Game;

/// <summary>
/// The match scene. Builds its own node tree in code so the whole layout is reviewable in one
/// file and cannot silently drift when the editor rewrites a .tscn.
/// </summary>
public partial class MatchScene : Node2D
{
    /// <summary>Set by the skirmish setup screen before the scene is entered.</summary>
    public static MatchSetup PendingSetup = MatchSetup.Default();

    /// <summary>Set instead of PendingSetup when a scenario or a campaign mission is being played.</summary>
    public static ScenarioDoc? PendingScenario;

    /// <summary>Playtest came from the editor: Esc and F1 go back to the document, not the menu.</summary>
    public static bool ReturnToEditor;

    /// <summary>Set to resume a saved match instead of starting a new one; cleared once used.</summary>
    public static string? PendingSavePath;

    /// <summary>Set by the multiplayer lobby: a Sim with a lockstep scheduler already attached.</summary>
    public static NetworkedMatch? PendingNetwork;

    private bool _wasStalled;
    private bool _reportedDesync;

    private SimRunner _runner = null!;
    private CameraController _camera = null!;
    private WorldRenderer _world = null!;
    private InputController _input = null!;
    private Hud _hud = null!;
    private Minimap _minimap = null!;
    private AudioDirector _audio = null!;
    private MissionOverlay? _mission;
    private Label _errorLabel = null!;

    /// <summary>Tick the campaign mission hands over to the outro, or -1 while it is still live.</summary>
    private int _resolveAtTick = -1;
    private bool _missionWon;

    public override void _Ready()
    {
        GameData? data = ContentLoader.Load(out string error);
        if (data == null)
        {
            ShowFatal("Content failed to load:\n" + error);
            return;
        }

        NetworkedMatch? net = PendingNetwork;
        PendingNetwork = null;

        ScenarioDoc? scenario = net != null ? null : PendingScenario;
        MatchConfig config = net != null ? net.Config
                           : (scenario != null ? scenario.Config : PendingSetup.BuildConfig(data));
        // A save carries its own config; the one above is only the fallback for a new match.

        int localPlayer = net != null ? net.LocalPlayer : (scenario != null ? 0 : PendingSetup.LocalPlayer);

        _runner = new SimRunner { Name = "SimRunner" };
        AddChild(_runner);

        string? savePath = PendingSavePath;
        PendingSavePath = null;

        if (net != null)
        {
            _runner.AttachNetworked(data, net.Sim, localPlayer, net.Scheduler);
        }
        else if (savePath != null)
        {
            string loadError;
            if (!_runner.LoadFrom(data, savePath, localPlayer, out loadError))
            {
                ShowFatal("Could not load " + savePath + ":\n" + loadError);
                return;
            }
            config = _runner.Sim.State.Config;
        }
        else
        {
            _runner.Initialize(data, config, localPlayer, scenario);
        }

        GameSettings.ApplyOnce(GetTree());

        _camera = new CameraController { Name = "Camera" };
        _camera.EdgePanEnabled = Profile.Current.EdgePan;
        _camera.PanSpeed = 900f * Mathf.Clamp(Profile.Current.ScrollSpeed, 20, 300) / 100f;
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

        if (scenario != null)
        {
            Locale.EnsureLoaded(Profile.Current.Language);
            Locale.MergeScenario(scenario.Id);
        }

        if (CampaignFlow.InCampaign)
        {
            _mission = new MissionOverlay { Name = "Mission" };
            AddChild(_mission);
        }

        if (scenario == null && PendingSetup.AttractMode)
        {
            AttractDirector attract = new AttractDirector { Name = "Attract", Runner = _runner, Camera = _camera };
            AddChild(attract);
            _hud.Flash("Attract mode: any key returns to the menu");
        }

        _runner.Ticked += OnTicked;

        if (scenario == null && PendingSetup.StressUnitsPerPlayer > 0) SpawnStressArmies(data, config);

        // Open on the local player's home so the first frame is not an empty corner of the map.
        _camera.CenterOn(FindHome(data, _runner.Sim.State, localPlayer));

        GD.Print("Match started: " + config.MapWidth + "x" + config.MapHeight +
                 ", " + config.PlayerCount + " players, seed " + config.Seed +
                 ", data checksum " + data.DataChecksum.ToString("X16"));
    }

    public override void _Process(double delta)
    {
        // Netcode status is a FRAME concern, not a tick concern: the whole point of a stall is
        // that no tick is happening to report it.
        LockstepScheduler? scheduler = _runner != null ? _runner.Scheduler : null;
        if (scheduler == null) return;

        if (scheduler.ShouldShowStallUi != _wasStalled)
        {
            _wasStalled = scheduler.ShouldShowStallUi;
            _hud.Flash(_wasStalled ? "Waiting for players..." : "Resumed");
        }

        if (scheduler.DesyncDetected && !_reportedDesync)
        {
            _reportedDesync = true;
            // A desync is not recoverable in lockstep; say so plainly and keep the evidence.
            _hud.Flash("DESYNC at tick " + scheduler.DesyncTick + " — see " + scheduler.ForensicsDirectory);
            scheduler.SaveReplay("user://replays/desync.ewrp");
        }
    }

    private void OnTicked(RenderSnapshot snapshot)
    {
        _audio.Consume(snapshot);
        if (_mission != null) _mission.Consume(snapshot);
        if (CampaignFlow.InCampaign) CheckMissionEnd(snapshot);
    }

    /// <summary>
    /// A campaign mission ends either because the victory system decided it or because a trigger
    /// fired EndMatchToSlide. Both hand over a few seconds later, so the player sees the moment
    /// the mission turned rather than being yanked straight into a slide.
    /// </summary>
    private void CheckMissionEnd(RenderSnapshot snapshot)
    {
        if (_resolveAtTick >= 0)
        {
            if (snapshot.Tick >= _resolveAtTick)
            {
                _resolveAtTick = -1;
                CampaignFlow.FinishMission(GetTree(), _missionWon);
            }
            return;
        }

        bool endSlide = false;
        for (int i = 0; i < snapshot.Events.Count; i++)
            if (snapshot.Events[i].Kind == SimEventKind.EndSlide) endSlide = true;

        if (!snapshot.VictoryDecided && !endSlide) return;

        int localTeam = _runner.Sim.State.Players[_runner.LocalPlayer].Team;
        _missionWon = snapshot.VictoryDecided
                    ? snapshot.WinningTeam == localTeam
                    : _runner.Sim.State.Players[_runner.LocalPlayer].Alive;

        _resolveAtTick = snapshot.Tick + SimConstants.SIM_TPS * 3;
        _hud.Flash(_missionWon ? "Mission complete" : "Mission failed");
    }

    /// <summary>
    /// Dumps N units per player through the ordinary DebugSpawn command path — no backdoors,
    /// so the stress scene measures the real pipeline and not a special case of it.
    /// </summary>
    private void SpawnStressArmies(GameData data, MatchConfig config)
    {
        int infantry = data.DefId("line_infantry_1");
        int mg = data.DefId("mg_team");
        int tank = data.DefId("medium_tank");
        if (infantry < 0) return;

        // The scenario's own random stream: presentation-side scripting must never touch sim RNG.
        SimRng script = new SimRng(config.Seed, 4242);

        for (int p = 0; p < config.PlayerCount; p++)
        {
            for (int i = 0; i < PendingSetup.StressUnitsPerPlayer; i++)
            {
                int def = infantry;
                if (mg >= 0 && i % 8 == 0) def = mg;
                else if (tank >= 0 && i % 17 == 0) def = tank;

                _runner.Sim.SubmitCommand(_runner.Sim.State.Tick, new DebugSpawnCommand
                {
                    PlayerId = p,
                    TargetPlayer = p,
                    DefId = def,
                    Pos = FixVec2.TileCenter(2 + script.NextInt(config.MapWidth - 4),
                                             2 + script.NextInt(config.MapHeight - 4)),
                    Count = 1,
                });
            }
        }
        _hud.Flash("Stress scene: " + (PendingSetup.StressUnitsPerPlayer * config.PlayerCount) + " units");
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

        // Attract mode is a demo, not a match: any key drops out of it.
        if (PendingScenario == null && PendingSetup.AttractMode)
        {
            PendingSetup.AttractMode = false;
            GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn");
            return;
        }

        GameAction action = Hotkeys.ActionFor(key.Keycode);

        if (action == GameAction.Pause)
        {
            _runner.TogglePause();
        }
        else if (action == GameAction.QuickSave)
        {
            string path = "user://quicksave.ews";
            _runner.SaveTo(path);
            _hud.Flash("Saved to " + path);
        }
        else if (key.Keycode == Key.Escape && CampaignFlow.InCampaign)
        {
            // Abandoning a mission is not failing it: nothing is recorded.
            PendingScenario = null;
            CampaignFlow.PendingSlides.Clear();
            CampaignFlow.PendingBriefingKey = "";
            GetTree().ChangeSceneToFile("res://scenes/Campaign.tscn");
        }
        else if (action == GameAction.Menu || (key.Keycode == Key.Escape && ReturnToEditor))
        {
            // A playtest is a throwaway sim; the document it came from is what survives.
            bool toEditor = ReturnToEditor;
            PendingScenario = null;
            ReturnToEditor = false;
            GetTree().ChangeSceneToFile(toEditor ? "res://scenes/Editor.tscn" : "res://scenes/MainMenu.tscn");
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

    /// <summary>
    /// M11-T3: every player is AI, the map is revealed and a director tours the camera. Used as
    /// the presentation soak and as the menu-idle demo.
    /// </summary>
    public bool AttractMode;

    /// <summary>
    /// M6-T8: units per player to dump on the map at start, for the stress scene. Zero for a
    /// normal match. This scene is what DECIDES whether the M6-T3 MultiMesh migration is needed,
    /// so its numbers come straight from the ground-rules budget: 1,600 units, 8 players, 220^2.
    /// </summary>
    public int StressUnitsPerPlayer;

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
            // The stress scene spawns through DebugSpawn, so it needs the dev gate open.
            DevCheats = OS.IsDebugBuild() || StressUnitsPerPlayer > 0,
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

        // Mod overlays stack in the profile's order, last wins per id (M9-T4). They change the
        // data checksum, which is exactly what the multiplayer handshake compares — a modded
        // client and a vanilla one cannot silently play together.
        List<IDataProvider> overlays = new List<IDataProvider>();
        List<string> enabled = Profile.Current.EnabledMods;
        for (int i = 0; i < enabled.Count; i++)
        {
            string modDir = ModDirectory(enabled[i]);
            if (modDir == null || !Directory.Exists(modDir))
            {
                GD.PushWarning("enabled mod '" + enabled[i] + "' is missing; skipping it");
                continue;
            }
            overlays.Add(new FileDataProvider(modDir));
        }

        DataLoadResult result = DataLoader.Load(new FileDataProvider(dir), overlays);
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

    /// <summary>Drops the cache so the next Load re-stacks the overlays. Menu-only, never mid-match.</summary>
    public static void Invalidate() => _cached = null;

    /// <summary>Available mod folders, ordinal-sorted. A mod is a folder that mirrors data/.</summary>
    public static List<string> AvailableMods()
    {
        List<string> mods = new List<string>();
        string? root = ModsRoot();
        if (root == null) return mods;

        try
        {
            string[] dirs = Directory.GetDirectories(root);
            for (int i = 0; i < dirs.Length; i++) mods.Add(Path.GetFileName(dirs[i]));
        }
        catch (IOException)
        {
            // No mods folder is the normal case, not an error.
        }
        mods.Sort(System.StringComparer.Ordinal);
        return mods;
    }

    public static string? ModDirectory(string modId)
    {
        string? root = ModsRoot();
        return root == null ? null : Path.Combine(root, modId);
    }

    private static string? ModsRoot()
    {
        string? data = FindDataDirectory();
        if (data == null) return null;

        DirectoryInfo? parent = Directory.GetParent(data);
        if (parent == null) return null;

        string mods = Path.Combine(parent.FullName, "mods");
        return Directory.Exists(mods) ? mods : null;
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
