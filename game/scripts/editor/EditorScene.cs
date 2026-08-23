using System.Collections.Generic;
using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>Which mouse tool is armed.</summary>
public enum EditorTool
{
    Terrain = 0,
    Flags = 1,
    Elevation = 2,
    Place = 3,
    Select = 4,
    Area = 5,
    Erase = 6,
}

/// <summary>
/// The scenario editor shell (M9-T2). A separate main scene that shares the game's tile size,
/// player colours and camera, but edits a DOCUMENT rather than driving a simulation.
///
/// Built in code like every other scene here, for the same reason: the whole layout stays
/// reviewable in one file and the editor cannot silently rewrite it.
/// </summary>
public partial class EditorScene : Node2D
{
    /// <summary>Survives a Playtest round-trip so Esc comes back to the work in progress.</summary>
    public static EditorDoc? Session;

    private EditorDoc _document = null!;
    private EditorRenderer _renderer = null!;
    private CameraController _camera = null!;
    private TriggerPanel _triggers = null!;

    private Label _status = null!;
    private Label _validation = null!;
    private LineEdit _fileName = null!;
    private ItemList _fileList = null!;
    private ItemList _areaList = null!;
    private VBoxContainer _inspector = null!;
    private OptionButton _terrainPicker = null!;
    private OptionButton _flagPicker = null!;
    private OptionButton _defPicker = null!;
    private SpinBox _playerPicker = null!;
    private SpinBox _brushPicker = null!;
    private SpinBox _tagBox = null!;
    private SpinBox _hpBox = null!;
    private SpinBox _inspectorFacing = null!;
    private SpinBox _facingBox = null!;

    private EditorTool _tool = EditorTool.Terrain;
    private bool _painting;
    private bool _paintingAdd;
    private Vector2I _areaStart;
    private bool _draggingArea;
    private string _message = "";

    private static readonly byte[] PaintableFlags =
    {
        TileFlag.BlockedStatic, TileFlag.Forest, TileFlag.CoverLight,
        TileFlag.Wire, TileFlag.TrenchLine, TileFlag.NoBuild, TileFlag.Crossing,
    };

    private static readonly string[] PaintableFlagNames =
    {
        "blocked", "forest", "cover (crater)", "wire", "trench line", "no build", "crossing",
    };

    public override void _Ready()
    {
        GameData? data = ContentLoader.Load(out string error);
        if (data == null)
        {
            ShowFatal("Content failed to load:\n" + error);
            return;
        }

        _document = Session ?? EditorDoc.NewBlank(data, 96, 2);
        Session = _document;

        _camera = new CameraController { Name = "Camera", EdgePanEnabled = false };
        AddChild(_camera);
        _camera.SetMapSize(_document.Doc.Config.MapWidth, _document.Doc.Config.MapHeight);
        _camera.CenterOn(new Vector2(_document.Doc.Config.MapWidth * FixConvert.TILE_PX * 0.5f,
                                     _document.Doc.Config.MapHeight * FixConvert.TILE_PX * 0.5f));

        _renderer = new EditorRenderer { Name = "View", Document = _document, Camera = _camera };
        AddChild(_renderer);

        BuildUi(data);
        RefreshAreas();
        RefreshFileList();
        RefreshStatus();
        RefreshValidation();
    }

    // ---------------------------------------------------------------------- ui ---

    private void BuildUi(GameData data)
    {
        CanvasLayer layer = new CanvasLayer { Layer = 10 };
        AddChild(layer);

        // Left: tools.
        PanelContainer leftPanel = new PanelContainer();
        leftPanel.SetAnchorsPreset(Control.LayoutPreset.LeftWide);
        // Anchors give the vertical stretch; the offsets give the width. Setting Position/Size
        // on an anchored Control fights the layout engine and lands somewhere unpredictable.
        leftPanel.OffsetLeft = 0;
        leftPanel.OffsetRight = 230;
        leftPanel.MouseFilter = Control.MouseFilterEnum.Stop;
        layer.AddChild(leftPanel);

        VBoxContainer left = new VBoxContainer();
        leftPanel.AddChild(left);

        left.AddChild(new Label { Text = "TOOLS" });
        AddToolButton(left, "1  Paint terrain", EditorTool.Terrain);
        AddToolButton(left, "2  Paint flags", EditorTool.Flags);
        AddToolButton(left, "3  Elevation", EditorTool.Elevation);
        AddToolButton(left, "4  Place object", EditorTool.Place);
        AddToolButton(left, "5  Select", EditorTool.Select);
        AddToolButton(left, "6  Area", EditorTool.Area);
        AddToolButton(left, "7  Erase", EditorTool.Erase);

        left.AddChild(new HSeparator());

        _terrainPicker = new OptionButton();
        foreach (TerrainType terrain in System.Enum.GetValues<TerrainType>())
            _terrainPicker.AddItem(terrain.ToString());
        _terrainPicker.Selected = 0;
        left.AddChild(Row("Terrain", _terrainPicker));

        _flagPicker = new OptionButton();
        for (int i = 0; i < PaintableFlagNames.Length; i++) _flagPicker.AddItem(PaintableFlagNames[i]);
        _flagPicker.Selected = 3;      // wire: the flag an author reaches for most
        left.AddChild(Row("Flag", _flagPicker));

        _brushPicker = new SpinBox { MinValue = 1, MaxValue = 8, Step = 1, Value = 1 };
        _brushPicker.ValueChanged += value => _renderer.BrushSize = (int)value;
        left.AddChild(Row("Brush", _brushPicker));

        _defPicker = new OptionButton();
        for (int i = 0; i < data.DefCount; i++) _defPicker.AddItem(data.Def(i).Id);
        if (_defPicker.ItemCount > 0) _defPicker.Selected = 0;
        left.AddChild(Row("Object", _defPicker));

        _playerPicker = new SpinBox { MinValue = 0, MaxValue = 7, Step = 1, Value = 0 };
        left.AddChild(Row("Player", _playerPicker));

        _facingBox = new SpinBox { MinValue = 0, MaxValue = 3, Step = 1, Value = 0 };
        left.AddChild(Row("Facing", _facingBox));

        left.AddChild(new HSeparator());

        CheckBox grid = new CheckBox { Text = "Grid", ButtonPressed = true };
        grid.Toggled += pressed => _renderer.ShowGrid = pressed;
        left.AddChild(grid);

        CheckBox passability = new CheckBox { Text = "Passability overlay" };
        passability.Toggled += pressed => _renderer.ShowPassability = pressed;
        left.AddChild(passability);

        left.AddChild(new HSeparator());
        left.AddChild(NewButton("Undo  (Ctrl+Z)", () => { _document.Undo(); AfterHistory(); }));
        left.AddChild(NewButton("Redo  (Ctrl+Y)", () => { _document.Redo(); AfterHistory(); }));
        left.AddChild(NewButton("Playtest  (F5)", Playtest));
        left.AddChild(NewButton("Main menu  (F1)", () => GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn")));

        // Right: tabs.
        PanelContainer rightPanel = new PanelContainer();
        rightPanel.SetAnchorsPreset(Control.LayoutPreset.RightWide);
        rightPanel.OffsetLeft = -370;
        rightPanel.OffsetRight = 0;
        rightPanel.MouseFilter = Control.MouseFilterEnum.Stop;
        layer.AddChild(rightPanel);

        TabContainer tabs = new TabContainer();
        rightPanel.AddChild(tabs);

        tabs.AddChild(BuildObjectTab());
        tabs.AddChild(BuildPlayersTab(data));
        tabs.AddChild(BuildAreasTab());

        _triggers = new TriggerPanel { Name = "Triggers", Document = _document };
        _triggers.Changed += () => { RefreshStatus(); RefreshValidation(); };
        ScrollContainer triggerScroll = new ScrollContainer { Name = "Triggers" };
        triggerScroll.AddChild(_triggers);
        tabs.AddChild(triggerScroll);

        tabs.AddChild(BuildFileTab());

        // Bottom: status.
        _status = new Label { Name = "Status" };
        _status.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
        _status.OffsetLeft = 240;
        _status.OffsetRight = -380;
        _status.OffsetTop = -48;
        _status.OffsetBottom = -4;
        _status.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _status.MouseFilter = Control.MouseFilterEnum.Ignore;
        layer.AddChild(_status);
    }

    private Control BuildObjectTab()
    {
        _inspector = new VBoxContainer { Name = "Object" };
        _inspector.AddChild(new Label { Text = "Selected entity" });

        _tagBox = new SpinBox { MinValue = 0, MaxValue = 100000, Step = 1 };
        _tagBox.ValueChanged += value => EditSelected(e => { e.Tag = (int)value; return e; }, "tag");
        _inspector.AddChild(Row("Tag", _tagBox));

        _hpBox = new SpinBox { MinValue = 1, MaxValue = 100, Step = 1, Value = 100 };
        _hpBox.ValueChanged += value => EditSelected(e => { e.HpPercent = (int)value; return e; }, "hp");
        _inspector.AddChild(Row("HP %", _hpBox));

        _inspectorFacing = new SpinBox { MinValue = 0, MaxValue = 3, Step = 1 };
        _inspectorFacing.ValueChanged += value => EditSelected(e => { e.Facing4 = (byte)value; return e; }, "facing");
        _inspector.AddChild(Row("Facing", _inspectorFacing));

        _inspector.AddChild(NewButton("Delete selected", () =>
        {
            if (_renderer.SelectedEntity < 0) return;
            _document.BeginEdit();
            _document.RemoveEntity(_renderer.SelectedEntity);
            _renderer.SelectedEntity = -1;
            RefreshStatus();
        }));

        _inspector.AddChild(new Label
        {
            Text = "Tags are how triggers address units. Give every scripted force a tag before "
                 + "writing the trigger that talks to it.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });
        return _inspector;
    }

    private Control BuildPlayersTab(GameData data)
    {
        VBoxContainer tab = new VBoxContainer { Name = "Players" };
        tab.AddChild(new Label { Text = "Player setup" });

        for (int i = 0; i < _document.Doc.Config.Players.Length; i++)
        {
            int index = i;
            PlayerSetup setup = _document.Doc.Config.Players[i];

            tab.AddChild(new HSeparator());
            tab.AddChild(new Label { Text = "Player " + i });

            OptionButton faction = new OptionButton();
            faction.AddItem("(any)");
            for (int f = 0; f < data.Factions.Length; f++) faction.AddItem(data.Factions[f].Id);
            faction.Selected = setup.FactionId + 1;
            faction.ItemSelected += choice =>
            {
                _document.BeginEdit("faction:" + index);
                _document.Doc.Config.Players[index].FactionId = (int)choice - 1;
                RefreshStatus();
            };
            tab.AddChild(Row("Faction", faction));

            SpinBox team = new SpinBox { MinValue = 0, MaxValue = 7, Step = 1, Value = setup.Team };
            team.ValueChanged += value =>
            {
                _document.BeginEdit("team:" + index);
                _document.Doc.Config.Players[index].Team = (int)value;
                RefreshStatus();
            };
            tab.AddChild(Row("Team", team));

            CheckBox ai = new CheckBox { Text = "AI", ButtonPressed = setup.IsAi };
            ai.Toggled += pressed =>
            {
                _document.BeginEdit("ai:" + index);
                _document.Doc.Config.Players[index].IsAi = pressed;
                RefreshStatus();
            };
            tab.AddChild(ai);

            OptionButton difficulty = new OptionButton();
            foreach (string name in System.Enum.GetNames<AiDifficulty>()) difficulty.AddItem(name);
            difficulty.Selected = (int)setup.AiDifficulty;
            difficulty.ItemSelected += choice =>
            {
                _document.BeginEdit("difficulty:" + index);
                _document.Doc.Config.Players[index].AiDifficulty = (AiDifficulty)(int)choice;
                RefreshStatus();
            };
            tab.AddChild(Row("Difficulty", difficulty));
        }

        tab.AddChild(new HSeparator());

        CheckBox conquest = new CheckBox { Text = "Conquest victory", ButtonPressed = _document.Doc.Config.VictoryConquest };
        conquest.Toggled += pressed => { _document.BeginEdit("victory"); _document.Doc.Config.VictoryConquest = pressed; RefreshStatus(); };
        tab.AddChild(conquest);

        CheckBox monument = new CheckBox { Text = "Monument victory", ButtonPressed = _document.Doc.Config.VictoryMonument };
        monument.Toggled += pressed => { _document.BeginEdit("victory"); _document.Doc.Config.VictoryMonument = pressed; RefreshStatus(); };
        tab.AddChild(monument);

        CheckBox supply = new CheckBox { Text = "Supply control victory", ButtonPressed = _document.Doc.Config.VictorySupplyControl };
        supply.Toggled += pressed => { _document.BeginEdit("victory"); _document.Doc.Config.VictorySupplyControl = pressed; RefreshStatus(); };
        tab.AddChild(supply);

        SpinBox phase = new SpinBox { MinValue = 1, MaxValue = 4, Step = 1, Value = _document.Doc.Config.StartingPhase };
        phase.ValueChanged += value => { _document.BeginEdit("phase"); _document.Doc.Config.StartingPhase = (int)value; RefreshStatus(); };
        tab.AddChild(Row("Starting phase", phase));

        return tab;
    }

    private Control BuildAreasTab()
    {
        VBoxContainer tab = new VBoxContainer { Name = "Areas" };
        tab.AddChild(new Label
        {
            Text = "Drag with the Area tool to add a rectangle. Triggers address areas by id.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });

        _areaList = new ItemList();
        _areaList.CustomMinimumSize = new Vector2(330, 260);
        _areaList.ItemSelected += index => _renderer.SelectedArea = (int)index;
        tab.AddChild(_areaList);

        tab.AddChild(NewButton("Remove selected area", () =>
        {
            if (_renderer.SelectedArea < 0) return;
            _document.BeginEdit();
            _document.RemoveArea(_renderer.SelectedArea);
            _renderer.SelectedArea = -1;
            RefreshAreas();
            RefreshStatus();
        }));
        return tab;
    }

    private Control BuildFileTab()
    {
        VBoxContainer tab = new VBoxContainer { Name = "File" };

        _fileName = new LineEdit { Text = _document.Doc.Id };
        _fileName.CustomMinimumSize = new Vector2(240, 0);
        _fileName.TextChanged += text =>
        {
            _document.BeginEdit("id");
            _document.Doc.Id = text;
            _document.Doc.Scenario.Id = text;
        };
        tab.AddChild(Row("Scenario id", _fileName));

        tab.AddChild(NewButton("Save", () =>
        {
            string path = ScenarioFiles.PathFor(_document.Doc.Id, ScenarioFiles.Extension);
            string error;
            if (ScenarioFiles.SaveJson(_document.Doc, _document.Data, path, out error))
            {
                _document.Dirty = false;
                Message("Saved " + path);
            }
            else Message("SAVE FAILED: " + error);
            RefreshFileList();
        }));

        tab.AddChild(NewButton("Export .ewscn", () =>
        {
            string path = ScenarioFiles.PathFor(_document.Doc.Id, ScenarioFiles.PackageExtension);
            string error;
            Message(ScenarioFiles.Export(_document.Doc, _document.Data, path, out error)
                    ? "Exported " + path
                    : "EXPORT FAILED: " + error);
            RefreshFileList();
        }));

        tab.AddChild(new Label { Text = "Scenarios in " + ScenarioFiles.ScenarioDirectory(),
                                 AutowrapMode = TextServer.AutowrapMode.WordSmart });

        _fileList = new ItemList();
        _fileList.CustomMinimumSize = new Vector2(330, 200);
        tab.AddChild(_fileList);

        tab.AddChild(NewButton("Load selected", LoadSelected));
        tab.AddChild(NewButton("New 96-square map", () =>
        {
            Session = EditorDoc.NewBlank(_document.Data, 96, 2);
            GetTree().ReloadCurrentScene();
        }));

        _validation = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _validation.CustomMinimumSize = new Vector2(330, 160);
        tab.AddChild(_validation);
        return tab;
    }

    private void LoadSelected()
    {
        int[] selected = _fileList.GetSelectedItems();
        if (selected.Length == 0) { Message("Pick a file first."); return; }

        string name = _fileList.GetItemText(selected[0]);
        string dir = ScenarioFiles.ScenarioDirectory();
        string error;
        ScenarioDoc? loaded;

        if (name.EndsWith(ScenarioFiles.PackageExtension, System.StringComparison.Ordinal))
            loaded = ScenarioFiles.Import(System.IO.Path.Combine(dir, name), _document.Data, out error);
        else
            loaded = ScenarioFiles.LoadJson(System.IO.Path.Combine(dir, name + ScenarioFiles.Extension),
                                            _document.Data, out error);

        if (loaded == null) { Message("LOAD FAILED: " + error); return; }

        Session = new EditorDoc(_document.Data, loaded);
        GetTree().ReloadCurrentScene();
    }

    // ------------------------------------------------------------------- input ---

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_document == null) return;

        InputEventKey key = @event as InputEventKey;
        if (key != null && key.Pressed && !key.Echo)
        {
            HandleKey(key);
            return;
        }

        InputEventMouseButton button = @event as InputEventMouseButton;
        if (button != null)
        {
            HandleButton(button);
            return;
        }

        InputEventMouseMotion motion = @event as InputEventMouseMotion;
        if (motion != null)
        {
            Vector2I tile = FixConvert.ToTile(_renderer.GetGlobalMousePosition());
            _renderer.Cursor = tile;

            if (_painting) ApplyStroke(tile, _paintingAdd);
            else if (_draggingArea) _renderer.PendingArea = RectFrom(_areaStart, tile);
            RefreshStatus();
        }
    }

    private void HandleKey(InputEventKey key)
    {
        if (key.CtrlPressed && key.Keycode == Key.Z) { _document.Undo(); AfterHistory(); return; }
        if (key.CtrlPressed && key.Keycode == Key.Y) { _document.Redo(); AfterHistory(); return; }
        if (key.CtrlPressed && key.Keycode == Key.S)
        {
            string error;
            string path = ScenarioFiles.PathFor(_document.Doc.Id, ScenarioFiles.Extension);
            Message(ScenarioFiles.SaveJson(_document.Doc, _document.Data, path, out error)
                    ? "Saved " + path : "SAVE FAILED: " + error);
            return;
        }

        switch (key.Keycode)
        {
            case Key.Key1: _tool = EditorTool.Terrain; break;
            case Key.Key2: _tool = EditorTool.Flags; break;
            case Key.Key3: _tool = EditorTool.Elevation; break;
            case Key.Key4: _tool = EditorTool.Place; break;
            case Key.Key5: _tool = EditorTool.Select; break;
            case Key.Key6: _tool = EditorTool.Area; break;
            case Key.Key7: _tool = EditorTool.Erase; break;
            case Key.F5: Playtest(); break;
            case Key.F1: GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn"); break;
        }
        RefreshStatus();
    }

    private void HandleButton(InputEventMouseButton button)
    {
        bool left = button.ButtonIndex == MouseButton.Left;
        bool right = button.ButtonIndex == MouseButton.Right;
        if (!left && !right) return;

        Vector2I tile = FixConvert.ToTile(_renderer.GetGlobalMousePosition());

        if (button.Pressed)
        {
            if (_tool == EditorTool.Area)
            {
                if (!left) return;      // no inverse for this tool, and no empty undo step either
                _areaStart = tile;
                _draggingArea = true;
                _renderer.PendingArea = RectFrom(tile, tile);
                return;
            }

            // ONE undo step per stroke, not per tile (M9-T2: 100 steps must mean 100 actions).
            _document.BeginEdit();
            _painting = true;
            _paintingAdd = left;
            ApplyStroke(tile, left);
            return;
        }

        if (_draggingArea && _tool == EditorTool.Area && left)
        {
            _draggingArea = false;
            _renderer.PendingArea = null;
            _document.BeginEdit();
            int id = _document.AddArea(_areaStart.X, _areaStart.Y, tile.X, tile.Y);
            RefreshAreas();
            RefreshValidation();
            Message("Area " + id + " added");
            return;
        }

        _painting = false;
        RefreshStatus();
        RefreshValidation();
    }

    private static Rect2I RectFrom(Vector2I a, Vector2I b)
    {
        int minX = Mathf.Min(a.X, b.X), minY = Mathf.Min(a.Y, b.Y);
        return new Rect2I(minX, minY, Mathf.Abs(a.X - b.X), Mathf.Abs(a.Y - b.Y));
    }

    /// <summary>Applies the armed tool at a tile. Right button is the tool's inverse.</summary>
    private void ApplyStroke(Vector2I tile, bool primary)
    {
        int brush = (int)_brushPicker.Value;

        switch (_tool)
        {
            case EditorTool.Terrain:
            {
                TerrainType[] terrains = System.Enum.GetValues<TerrainType>();
                TerrainType picked = terrains[Mathf.Clamp(_terrainPicker.Selected, 0, terrains.Length - 1)];
                _document.PaintTerrain(tile.X, tile.Y, brush, primary ? picked : TerrainType.Grass);
                break;
            }

            case EditorTool.Flags:
            {
                byte flag = PaintableFlags[Mathf.Clamp(_flagPicker.Selected, 0, PaintableFlags.Length - 1)];
                _document.PaintFlag(tile.X, tile.Y, brush, flag, primary);
                break;
            }

            case EditorTool.Elevation:
                _document.PaintElevation(tile.X, tile.Y, brush, primary ? 1 : -1);
                break;

            case EditorTool.Place:
                if (primary)
                {
                    _document.Place(_defPicker.Selected, (int)_playerPicker.Value, tile.X, tile.Y,
                                    (byte)_facingBox.Value);
                    _renderer.SelectedEntity = _document.Doc.Entities.Count - 1;
                    SyncInspector();
                }
                else
                {
                    int index = _document.EntityAt(tile.X, tile.Y);
                    _document.RemoveEntity(index);
                    _renderer.SelectedEntity = -1;
                }
                break;

            case EditorTool.Select:
                _renderer.SelectedEntity = _document.EntityAt(tile.X, tile.Y);
                SyncInspector();
                break;

            case EditorTool.Erase:
                _document.RemoveEntity(_document.EntityAt(tile.X, tile.Y));
                _renderer.SelectedEntity = -1;
                break;
        }

        RefreshStatus();
    }

    private void EditSelected(System.Func<PlacedEntity, PlacedEntity> edit, string key)
    {
        int index = _renderer.SelectedEntity;
        if (index < 0 || index >= _document.Doc.Entities.Count) return;

        _document.BeginEdit(key + ":" + index);
        _document.Doc.Entities[index] = edit(_document.Doc.Entities[index]);
        RefreshStatus();
    }

    private void SyncInspector()
    {
        int index = _renderer.SelectedEntity;
        if (index < 0 || index >= _document.Doc.Entities.Count) return;

        PlacedEntity e = _document.Doc.Entities[index];
        _tagBox.Value = e.Tag;
        _hpBox.Value = e.HpPercent;
        _inspectorFacing.Value = e.Facing4;
    }

    // --------------------------------------------------------------- playtest ---

    /// <summary>
    /// Always builds a FRESH sim from the document (M9 pitfall 3), and keeps the session so Esc
    /// comes straight back to the same edit.
    /// </summary>
    private void Playtest()
    {
        List<string> problems = _document.Validate();
        if (_document.Doc.Config.Players.Length < 2)
        {
            Message("Playtest needs at least two players.");
            return;
        }

        Session = _document;
        MatchScene.PendingScenario = _document.Doc;
        MatchScene.ReturnToEditor = true;
        MatchScene.PendingSetup = MatchSetup.Default();

        if (problems.Count > 0) GD.Print("Playtesting with " + problems.Count + " open issue(s).");
        GetTree().ChangeSceneToFile("res://scenes/Match.tscn");
    }

    // ---------------------------------------------------------------- refresh ---

    private void AfterHistory()
    {
        // Undo swaps the whole document, so every index into it is now meaningless.
        _renderer.Document = _document;
        _renderer.SelectedEntity = -1;
        _renderer.SelectedArea = -1;
        _triggers.Document = _document;
        _triggers.Refresh();
        RefreshAreas();
        RefreshStatus();
        RefreshValidation();
    }

    private void RefreshAreas()
    {
        _areaList.Clear();
        for (int i = 0; i < _document.Doc.Scenario.Areas.Count; i++)
        {
            ScenarioArea a = _document.Doc.Scenario.Areas[i];
            _areaList.AddItem("#" + a.Id + "   " + a.MinX + "," + a.MinY + " to " + a.MaxX + "," + a.MaxY);
        }
    }

    private void RefreshFileList()
    {
        _fileList.Clear();
        List<string> names = ScenarioFiles.ListScenarios();
        for (int i = 0; i < names.Count; i++) _fileList.AddItem(names[i]);
    }

    /// <summary>
    /// The cheap per-motion update. Validation deliberately does NOT run here: it walks every
    /// entity and every trigger, and mouse motion fires many times a frame.
    /// </summary>
    private void RefreshStatus()
    {
        if (_status == null) return;

        _renderer.BrushSize = (int)_brushPicker.Value;

        string tile = _renderer.Cursor.X + "," + _renderer.Cursor.Y;
        string dirty = _document.Dirty ? "  *unsaved*" : "";
        _status.Text = _tool + "   tile " + tile +
                       "   entities " + _document.Doc.Entities.Count +
                       "   areas " + _document.Doc.Scenario.Areas.Count +
                       "   triggers " + _document.Doc.Scenario.Triggers.Count +
                       "   undo " + _document.UndoDepth + "/" + EditorDoc.MaxUndoSteps + dirty +
                       (_message.Length > 0 ? "\n" + _message : "") +
                       (_document.LastError.Length > 0 ? "\n" + _document.LastError : "");
    }

    /// <summary>The expensive pass, run only after a completed action.</summary>
    private void RefreshValidation()
    {
        if (_validation == null) return;
        List<string> problems = _document.Validate();
        if (problems.Count == 0)
        {
            _validation.Text = "No problems found.";
            return;
        }

        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        sb.AppendLine(problems.Count + " problem(s):");
        for (int i = 0; i < problems.Count && i < 12; i++) sb.AppendLine("  " + problems[i]);
        _validation.Text = sb.ToString();
    }

    private void Message(string text)
    {
        _message = text;
        GD.Print(text);
        RefreshStatus();
    }

    // ----------------------------------------------------------------- helpers ---

    private void AddToolButton(VBoxContainer parent, string text, EditorTool tool)
    {
        Button button = new Button { Text = text };
        button.CustomMinimumSize = new Vector2(210, 26);
        button.Pressed += () => { _tool = tool; RefreshStatus(); };
        parent.AddChild(button);
    }

    private static Button NewButton(string text, System.Action pressed)
    {
        Button button = new Button { Text = text };
        button.CustomMinimumSize = new Vector2(210, 28);
        button.Pressed += () => pressed();
        return button;
    }

    private static HBoxContainer Row(string label, Control control)
    {
        HBoxContainer row = new HBoxContainer();
        Label caption = new Label { Text = label };
        caption.CustomMinimumSize = new Vector2(90, 0);
        row.AddChild(caption);
        row.AddChild(control);
        return row;
    }

    private void ShowFatal(string message)
    {
        CanvasLayer layer = new CanvasLayer();
        AddChild(layer);
        layer.AddChild(new Label
        {
            Text = message,
            Position = new Vector2(40, 40),
            Size = new Vector2(1200, 600),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        });
        GD.PushError(message);
    }
}
