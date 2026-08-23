using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// Front end (M6-T7). Boot goes here; here goes to a skirmish. Everything is built in code for
/// the same reason the HUD is: one reviewable file, no editor drift.
/// </summary>
public partial class MainMenu : Control
{
    private OptionButton _mapOption = null!;
    private OptionButton _sizeOption = null!;
    private OptionButton _factionA = null!;
    private OptionButton _factionB = null!;
    private OptionButton _difficulty = null!;
    private SpinBox _seed = null!;
    private CheckBox _revealMap = null!;
    private CheckBox _monument = null!;
    private CheckBox _supply = null!;
    private Label _status = null!;

    private GameData? _data;

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);

        GameSettings.ApplyOnce(GetTree());

        string error;
        _data = ContentLoader.Load(out error);

        VBoxContainer root = new VBoxContainer();
        root.Position = new Vector2(80, 60);
        root.CustomMinimumSize = new Vector2(560, 600);
        AddChild(root);

        Label title = new Label { Text = "ENTRENCHED" };
        title.AddThemeFontSizeOverride("font_size", 42);
        root.AddChild(title);

        Label subtitle = new Label
        {
            Text = "Age of Empires II's economy, ages and counter system, transplanted into 1914-1918.\n" +
                   "SimCore " + SimInfo.Version + "  (state v" + SimInfo.StateVersion + ")",
        };
        root.AddChild(subtitle);

        root.AddChild(new HSeparator());

        if (_data == null)
        {
            _status = new Label { Text = "CONTENT ERROR\n" + error, AutowrapMode = TextServer.AutowrapMode.WordSmart };
            _status.CustomMinimumSize = new Vector2(900, 300);
            root.AddChild(_status);
            return;
        }

        _mapOption = AddOption(root, "Map");
        for (int i = 0; i < _data.MapScripts.Length; i++) _mapOption.AddItem(_data.MapScripts[i].Id);
        if (_mapOption.ItemCount > 0) _mapOption.Selected = 0;

        _sizeOption = AddOption(root, "Size");
        _sizeOption.AddItem("Small (112)");
        _sizeOption.AddItem("Medium (144)");
        _sizeOption.AddItem("Large (188)");
        _sizeOption.AddItem("Huge (220)");
        _sizeOption.Selected = 1;

        _factionA = AddOption(root, "You");
        _factionB = AddOption(root, "Opponent");
        for (int i = 0; i < _data.Factions.Length; i++)
        {
            _factionA.AddItem(_data.Factions[i].Id);
            _factionB.AddItem(_data.Factions[i].Id);
        }
        if (_factionA.ItemCount > 0) _factionA.Selected = 0;
        if (_factionB.ItemCount > 1) _factionB.Selected = 1;

        _difficulty = AddOption(root, "AI difficulty");
        _difficulty.AddItem("Sergeant");
        _difficulty.AddItem("Lieutenant");
        _difficulty.AddItem("Captain");
        _difficulty.AddItem("General");
        // The one difficulty that touches economy says so, in the player language (DESIGN 11).
        _difficulty.AddItem(Locale.Text("ai.marshal.honestLabel"));
        _difficulty.Selected = 2;

        HBoxContainer seedRow = new HBoxContainer();
        seedRow.AddChild(new Label { Text = "Seed  " });
        _seed = new SpinBox { MinValue = 0, MaxValue = 999999999, Value = 20260824, Step = 1 };
        seedRow.AddChild(_seed);
        root.AddChild(seedRow);

        _monument = new CheckBox { Text = "Armistice Monument victory", ButtonPressed = true };
        _supply = new CheckBox { Text = "Supply Control victory", ButtonPressed = true };
        _revealMap = new CheckBox { Text = "Reveal map", ButtonPressed = false };
        root.AddChild(_monument);
        root.AddChild(_supply);
        root.AddChild(_revealMap);

        root.AddChild(new HSeparator());

        Button start = new Button { Text = "Start skirmish" };
        start.CustomMinimumSize = new Vector2(220, 40);
        start.Pressed += OnStart;
        root.AddChild(start);

        Button stress = new Button { Text = "Stress scene (8 x 200 on 220 squares)" };
        stress.CustomMinimumSize = new Vector2(320, 32);
        stress.TooltipText = "M6-T8: the scene that decides whether the unit layer needs MultiMesh.";
        stress.Pressed += OnStress;
        root.AddChild(stress);

        Button multiplayer = new Button { Text = "Multiplayer (direct IP)" };
        multiplayer.CustomMinimumSize = new Vector2(280, 36);
        multiplayer.TooltipText = "M8: host or join over TCP. Both machines need the same data checksum.";
        multiplayer.Pressed += () =>
        {
            CampaignFlow.Clear();
            MatchScene.PendingScenario = null;
            MatchScene.ReturnToEditor = false;
            GetTree().ChangeSceneToFile("res://scenes/Multiplayer.tscn");
        };
        root.AddChild(multiplayer);

        Button campaign = new Button { Text = "Campaigns" };
        campaign.CustomMinimumSize = new Vector2(220, 36);
        campaign.Pressed += () =>
        {
            CampaignFlow.Clear();
            MatchScene.PendingScenario = null;
            MatchScene.ReturnToEditor = false;
            GetTree().ChangeSceneToFile("res://scenes/Campaign.tscn");
        };
        root.AddChild(campaign);

        Button editor = new Button { Text = "Scenario editor" };
        editor.CustomMinimumSize = new Vector2(220, 32);
        editor.TooltipText = "M9-T2: paint terrain, place forces, write triggers, playtest without leaving the editor.";
        editor.Pressed += () =>
        {
            MatchScene.PendingScenario = null;
            MatchScene.ReturnToEditor = false;
            GetTree().ChangeSceneToFile("res://scenes/Editor.tscn");
        };
        root.AddChild(editor);

        if (Godot.FileAccess.FileExists("user://quicksave.ews"))
        {
            Button resume = new Button { Text = "Resume quicksave" };
            resume.CustomMinimumSize = new Vector2(220, 32);
            resume.TooltipText = "Continues user://quicksave.ews. The save carries its own match setup.";
            resume.Pressed += () =>
            {
                MatchScene.PendingScenario = null;
                MatchScene.ReturnToEditor = false;
                MatchScene.PendingSavePath = "user://quicksave.ews";
                CampaignFlow.Clear();
                GetTree().ChangeSceneToFile("res://scenes/Match.tscn");
            };
            root.AddChild(resume);
        }

        Button attract = new Button { Text = "Attract mode (AI vs AI)" };
        attract.CustomMinimumSize = new Vector2(320, 32);
        attract.TooltipText = "M11-T3: the presentation soak. Four AI players, camera on the fighting, any key exits.";
        attract.Pressed += OnAttract;
        root.AddChild(attract);

        Button mods = new Button { Text = "Data mods" };
        mods.CustomMinimumSize = new Vector2(220, 32);
        mods.TooltipText = "M9-T4: stack data overlays from mods/. Enabling one changes the data checksum.";
        mods.Pressed += () => GetTree().ChangeSceneToFile("res://scenes/Mods.tscn");
        root.AddChild(mods);

        Button options = new Button { Text = "Options" };
        options.CustomMinimumSize = new Vector2(220, 32);
        options.Pressed += () => GetTree().ChangeSceneToFile("res://scenes/Options.tscn");
        root.AddChild(options);

        Button quit = new Button { Text = "Quit" };
        quit.CustomMinimumSize = new Vector2(220, 32);
        quit.Pressed += () => GetTree().Quit();
        root.AddChild(quit);

        _status = new Label
        {
            Text = "Content loaded: " + _data.DefCount + " defs, " + _data.TechCount + " techs, " +
                   _data.Factions.Length + " factions.  Checksum " + _data.DataChecksum.ToString("X16") + "\n" +
                   "Controls: WASD/edge pan, wheel zoom, left-drag select, right-click orders, " +
                   // Read from the live binding table, or the hint lies the moment anyone rebinds.
                   Hotkeys.KeyName(GameAction.AttackMove) + " attack-move, " +
                   Hotkeys.KeyName(GameAction.Patrol) + " patrol, " +
                   Hotkeys.KeyName(GameAction.Stop) + " stop, " +
                   Hotkeys.KeyName(GameAction.StanceStandGround) + " hold, " +
                   Hotkeys.KeyName(GameAction.DigIn) + " dig in, " +
                   Hotkeys.KeyName(GameAction.WhistleCharge) + " whistle charge, " +
                   "Ctrl+0-9 control groups, " +
                   Hotkeys.KeyName(GameAction.IdleWorker) + " idle worker, " +
                   Hotkeys.KeyName(GameAction.Pause) + " pause, " +
                   Hotkeys.KeyName(GameAction.QuickSave) + " save, " +
                   Hotkeys.KeyName(GameAction.Menu) + " menu.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        _status.CustomMinimumSize = new Vector2(900, 90);
        root.AddChild(_status);
    }

    private static OptionButton AddOption(VBoxContainer parent, string label)
    {
        HBoxContainer row = new HBoxContainer();
        Label caption = new Label { Text = label };
        caption.CustomMinimumSize = new Vector2(140, 0);
        row.AddChild(caption);

        OptionButton option = new OptionButton();
        option.CustomMinimumSize = new Vector2(260, 0);
        row.AddChild(option);

        parent.AddChild(row);
        return option;
    }

    private void OnStart()
    {
        if (_data == null) return;

        int[] sizes = { 112, 144, 188, 220 };

        MatchSetup setup = new MatchSetup
        {
            MapId = _mapOption.ItemCount > 0 ? _mapOption.GetItemText(_mapOption.Selected) : "picardy",
            MapSize = sizes[Mathf.Clamp(_sizeOption.Selected, 0, sizes.Length - 1)],
            Seed = (ulong)_seed.Value,
            LocalPlayer = 0,
            Factions = new[]
            {
                _factionA.GetItemText(_factionA.Selected),
                _factionB.GetItemText(_factionB.Selected),
            },
            IsAi = new[] { false, true },
            Difficulty = new[] { AiDifficulty.Captain, (AiDifficulty)Mathf.Clamp(_difficulty.Selected, 0, 4) },
            VictoryConquest = true,
            VictoryMonument = _monument.ButtonPressed,
            VictorySupplyControl = _supply.ButtonPressed,
            RevealMap = _revealMap.ButtonPressed,
        };

        MatchScene.PendingSetup = setup;
        MatchScene.PendingScenario = null;
        MatchScene.ReturnToEditor = false;
        CampaignFlow.Clear();
        GetTree().ChangeSceneToFile("res://scenes/Match.tscn");
    }

    /// <summary>M11-T3. Four AI players and a touring camera: the presentation soak.</summary>
    private void OnAttract()
    {
        if (_data == null) return;

        string[] factions = new string[4];
        bool[] ai = new bool[4];
        AiDifficulty[] difficulty = new AiDifficulty[4];
        for (int i = 0; i < 4; i++)
        {
            factions[i] = _data.Factions[i % _data.Factions.Length].Id;
            ai[i] = true;
            difficulty[i] = AiDifficulty.Captain;
        }

        MatchScene.PendingSetup = new MatchSetup
        {
            MapId = _mapOption.ItemCount > 0 ? _mapOption.GetItemText(_mapOption.Selected) : "picardy",
            MapSize = 144,
            Seed = (ulong)_seed.Value,
            LocalPlayer = 0,
            Factions = factions,
            IsAi = ai,
            Difficulty = difficulty,
            VictoryConquest = true,
            VictoryMonument = false,
            VictorySupplyControl = false,
            RevealMap = true,
            AttractMode = true,
        };
        MatchScene.PendingScenario = null;
        MatchScene.ReturnToEditor = false;
        CampaignFlow.Clear();
        GetTree().ChangeSceneToFile("res://scenes/Match.tscn");
    }

    /// <summary>M6-T8. Eight players, 200 units each, on the largest supported map.</summary>
    private void OnStress()
    {
        if (_data == null) return;

        string[] factions = new string[8];
        bool[] ai = new bool[8];
        AiDifficulty[] difficulty = new AiDifficulty[8];
        for (int i = 0; i < 8; i++)
        {
            factions[i] = _data.Factions[i % _data.Factions.Length].Id;
            ai[i] = i != 0;
            difficulty[i] = AiDifficulty.Captain;
        }

        MatchScene.PendingSetup = new MatchSetup
        {
            MapId = _mapOption.ItemCount > 0 ? _mapOption.GetItemText(_mapOption.Selected) : "picardy",
            MapSize = 220,
            Seed = (ulong)_seed.Value,
            LocalPlayer = 0,
            Factions = factions,
            IsAi = ai,
            Difficulty = difficulty,
            PopCap = 2000,
            VictoryConquest = false,
            VictoryMonument = false,
            VictorySupplyControl = false,
            RevealMap = true,
            StressUnitsPerPlayer = 200,
        };
        MatchScene.PendingScenario = null;
        MatchScene.ReturnToEditor = false;
        GetTree().ChangeSceneToFile("res://scenes/Match.tscn");
    }
}
