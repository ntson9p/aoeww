using System.Collections.Generic;
using Godot;
using Entrenched.Sim;
using Entrenched.Net;

namespace Entrenched.Game;

/// <summary>
/// Direct-IP multiplayer: host or join, the lobby, and the handover into a lockstep match
/// (M8-T6).
///
/// The screen is thin on purpose. Everything that matters — the handshake gate, slot
/// renumbering, the start broadcast — lives in <see cref="NetLobby"/>, where it is testable
/// against <see cref="LoopbackTransport"/> without a socket. This is the part that cannot be
/// tested that way, so it is the part that does as little as possible.
///
/// The three rejection reasons the handshake produces (protocol version, game version, data
/// checksum) are shown verbatim. "Could not join" tells a player nothing; "game data mismatch,
/// host checksum ... yours ..." tells them they have a mod enabled.
/// </summary>
public partial class MultiplayerScene : Control
{
    public const int DefaultPort = 27015;

    private GameData? _data;
    private TcpTransport? _transport;
    private NetLobby? _lobby;

    private LineEdit _name = null!;
    private LineEdit _address = null!;
    private SpinBox _port = null!;
    private OptionButton _faction = null!;
    private OptionButton _map = null!;
    private OptionButton _size = null!;
    private SpinBox _seed = null!;
    private OptionButton _scenario = null!;
    private ItemList _slots = null!;
    private Label _status = null!;
    private Button _start = null!;
    private VBoxContainer _setup = null!;

    private static readonly int[] Sizes = { 112, 144, 188, 220 };

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        GameSettings.ApplyOnce(GetTree());

        string error;
        _data = ContentLoader.Load(out error);

        VBoxContainer root = new VBoxContainer();
        root.Position = new Vector2(60, 40);
        AddChild(root);

        Label title = new Label { Text = "MULTIPLAYER" };
        title.AddThemeFontSizeOverride("font_size", 32);
        root.AddChild(title);

        if (_data == null)
        {
            root.AddChild(new Label { Text = "CONTENT ERROR\n" + error, AutowrapMode = TextServer.AutowrapMode.WordSmart });
            root.AddChild(NewButton("Back", GoBack));
            return;
        }

        root.AddChild(new Label
        {
            Text = "Direct IP over TCP. Both machines need the same game version and the same data "
                 + "checksum: " + _data.DataChecksum.ToString("X16") + ". A different set of enabled "
                 + "mods is a different checksum, and the host will say so.",
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(860, 60),
        });

        _setup = new VBoxContainer();
        root.AddChild(_setup);

        _name = new LineEdit { Text = "player" };
        _name.CustomMinimumSize = new Vector2(220, 0);
        _setup.AddChild(Row("Name", _name));

        _address = new LineEdit { Text = "127.0.0.1" };
        _address.CustomMinimumSize = new Vector2(220, 0);
        _setup.AddChild(Row("Host address", _address));

        _port = new SpinBox { MinValue = 1024, MaxValue = 65535, Step = 1, Value = DefaultPort };
        _setup.AddChild(Row("Port", _port));

        _faction = new OptionButton();
        for (int i = 0; i < _data.Factions.Length; i++) _faction.AddItem(_data.Factions[i].Id);
        if (_faction.ItemCount > 0) _faction.Selected = 0;
        _faction.ItemSelected += choice =>
        {
            // Only the host writes slots; a client picking a faction is a request the host has
            // to grant, and the lobby protocol does not have that message yet.
            if (_lobby == null || _transport == null || !_transport.IsHost) return;
            _lobby.SetSlot(_lobby.LocalPlayerId, (int)choice, _lobby.LocalPlayerId);
        };
        _setup.AddChild(Row("Faction", _faction));

        _map = new OptionButton();
        for (int i = 0; i < _data.MapScripts.Length; i++) _map.AddItem(_data.MapScripts[i].Id);
        if (_map.ItemCount > 0) _map.Selected = 0;
        _setup.AddChild(Row("Map (host)", _map));

        _size = new OptionButton();
        for (int i = 0; i < Sizes.Length; i++) _size.AddItem(Sizes[i] + " squares");
        _size.Selected = 1;
        _setup.AddChild(Row("Size (host)", _size));

        _seed = new SpinBox { MinValue = 0, MaxValue = 999999999, Step = 1, Value = 20260824 };
        _setup.AddChild(Row("Seed (host)", _seed));

        // A scenario transfers as a FILE (M9-T5): the host sends the bytes and the client parses
        // the same bytes, so both sides compute the same scenario checksum.
        _scenario = new OptionButton();
        _scenario.AddItem("(generated map)");
        List<string> scenarios = ScenarioFiles.ListScenarios();
        for (int i = 0; i < scenarios.Count; i++) _scenario.AddItem(scenarios[i]);
        _scenario.Selected = 0;
        _setup.AddChild(Row("Scenario (host)", _scenario));

        HBoxContainer buttons = new HBoxContainer();
        buttons.AddChild(NewButton("Host", OnHost));
        buttons.AddChild(NewButton("Join", OnJoin));
        buttons.AddChild(NewButton("Back", GoBack));
        root.AddChild(buttons);

        root.AddChild(new HSeparator());
        root.AddChild(new Label { Text = "Lobby" });

        _slots = new ItemList();
        _slots.CustomMinimumSize = new Vector2(700, 200);
        root.AddChild(_slots);

        _start = NewButton("Start match", OnStartMatch);
        _start.Disabled = true;
        root.AddChild(_start);

        _status = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _status.CustomMinimumSize = new Vector2(860, 90);
        root.AddChild(_status);
    }

    public override void _Process(double delta)
    {
        if (_lobby == null) return;
        _lobby.Poll();

        if (_transport != null && _transport.LastError.Length > 0 && !_lobby.Started)
            _status.Text = _transport.LastError;
    }

    // ------------------------------------------------------------------ connect ---

    private void OnHost()
    {
        if (_data == null || _lobby != null) return;

        string error;
        TcpTransport? transport = TcpTransport.Host((int)_port.Value, out error);
        if (transport == null) { _status.Text = error; return; }

        _transport = transport;
        StartLobby(true);

        string scenarioNote = LoadHostScenario();
        _status.Text = "Listening on port " + (int)_port.Value + ". Waiting for players." + scenarioNote;
        _start.Disabled = false;
    }

    private void OnJoin()
    {
        if (_data == null || _lobby != null) return;

        string error;
        TcpTransport? transport = TcpTransport.Connect(_address.Text, (int)_port.Value, out error);
        if (transport == null) { _status.Text = error; return; }

        _transport = transport;
        StartLobby(false);

        // The handshake goes out when the socket finishes connecting, not before.
        _transport.OnPeerJoin += peer =>
        {
            if (peer != 0) return;
            _lobby!.LocalName = _name.Text;
            _lobby.SendHello();
            _status.Text = "Connected. Waiting for the host to accept the handshake.";
        };

        _status.Text = "Connecting to " + _address.Text + ":" + (int)_port.Value + "...";
    }

    /// <summary>
    /// Reads the chosen scenario into the lobby. It is validated HERE, before anyone joins: a
    /// scenario that fails to load is a lobby that would collapse at the start message, and the
    /// host is the only person who can do anything about it.
    /// </summary>
    private string LoadHostScenario()
    {
        if (_lobby == null || _data == null) return "";
        if (_scenario.Selected <= 0) return "";

        string name = _scenario.GetItemText(_scenario.Selected);
        string path = System.IO.Path.Combine(ScenarioFiles.ScenarioDirectory(), name);
        if (!name.EndsWith(ScenarioFiles.PackageExtension, System.StringComparison.Ordinal))
            path += ScenarioFiles.Extension;

        string json;
        if (name.EndsWith(ScenarioFiles.PackageExtension, System.StringComparison.Ordinal))
        {
            // A package is a zip. Unpack it and re-serialise, so what goes on the wire is always
            // plain scenario JSON and the client needs no unpacking code at all.
            string importError;
            ScenarioDoc? imported = ScenarioFiles.Import(path, _data, out importError);
            if (imported == null) return "  Scenario not loaded: " + importError;
            json = ScenarioWriter.Write(imported, _data);
        }
        else
        {
            try
            {
                json = System.IO.File.ReadAllText(path);
            }
            catch (System.IO.IOException ex)
            {
                return "  Scenario not loaded: " + ex.Message;
            }
        }

        ScenarioDoc doc = ScenarioLoader.Load(json, _data);
        if (!doc.Ok)
            return "  Scenario not loaded: " + (doc.Errors.Count > 0 ? doc.Errors[0] : "unknown error");

        _lobby.ScenarioJson = json;
        return "  Scenario: " + doc.Id + " (" + doc.Entities.Count + " placed units).";
    }

    private void StartLobby(bool isHost)
    {
        _lobby = new NetLobby(_transport!, isHost, _data!.DataChecksum);
        _lobby.LocalName = _name.Text;
        _lobby.Config.MapScriptId = _map.ItemCount > 0 ? _map.Selected : -1;
        _lobby.OnLobbyChanged += RefreshSlots;
        _lobby.OnStart += BeginMatch;
        _lobby.OnLog += line => GD.Print("[lobby] " + line);

        _setup.Modulate = new Color(1f, 1f, 1f, 0.5f);
        RefreshSlots();
    }

    private void RefreshSlots()
    {
        _slots.Clear();
        if (_lobby == null) return;

        for (int i = 0; i < _lobby.Slots.Count; i++)
        {
            LobbySlot slot = _lobby.Slots[i];
            string label = slot.PlayerId < 0
                         ? "observer   " + (slot.Name ?? "")
                         : "player " + slot.PlayerId + "   " + (slot.Name ?? "");

            if (slot.PlayerId >= 0 && _data != null && slot.FactionId >= 0 && slot.FactionId < _data.Factions.Length)
                label += "   " + _data.Factions[slot.FactionId].Id + "   team " + slot.Team;
            if (slot.IsAi) label += "   (AI " + slot.Difficulty + ")";

            _slots.AddItem(label);
        }

        if (_lobby.RejectionReason.Length > 0) _status.Text = "Rejected: " + _lobby.RejectionReason;
    }

    private void OnStartMatch()
    {
        if (_lobby == null || _data == null) return;
        if (_lobby.Slots.Count < 2)
        {
            _status.Text = "A match needs at least two seats. Wait for a player, or add an AI.";
            return;
        }

        int mapScriptId = _map.ItemCount > 0 ? _map.Selected : -1;
        int size = Sizes[Mathf.Clamp(_size.Selected, 0, Sizes.Length - 1)];
        _lobby.StartMatch((ulong)_seed.Value, mapScriptId, size, LockstepScheduler.INPUT_DELAY_START);
    }

    // -------------------------------------------------------------------- start ---

    /// <summary>
    /// Fires on EVERY peer, host and client alike, from the lobby's start message. Both sides
    /// build the same Sim from the same config; nothing about the match is negotiated after this.
    /// </summary>
    private void BeginMatch(MatchConfig config)
    {
        if (_data == null || _transport == null || _lobby == null) return;

        LockstepScheduler scheduler = new LockstepScheduler(_transport, _transport.IsHost);
        scheduler.OnLog += line => GD.Print("[net] " + line);

        // Which peer speaks for which player. Without this the scheduler falls back to identity,
        // which is right only for the loopback tests.
        for (int i = 0; i < _lobby.Slots.Count; i++)
        {
            LobbySlot slot = _lobby.Slots[i];
            if (slot.PlayerId >= 0) scheduler.MapPeerToPlayer(slot.PeerId, slot.PlayerId);
        }

        // A scenario supplies the WORLD (map, forces, triggers); the lobby supplies the SEATS.
        // Keeping the scenario's own player setups preserves what the mission was designed
        // around - factions, teams, who starts where - and the lobby only decides which of
        // those seats a human is sitting in.
        ScenarioDoc? doc = null;
        if (_lobby.ScenarioJson.Length > 0)
        {
            doc = ScenarioLoader.Load(_lobby.ScenarioJson, _data);
            if (!doc.Ok)
            {
                _status.Text = "Scenario failed to load: " +
                               (doc.Errors.Count > 0 ? doc.Errors[0] : "unknown error");
                return;
            }

            int humans = 0;
            for (int i = 0; i < _lobby.Slots.Count; i++)
                if (_lobby.Slots[i].PlayerId >= 0) humans++;

            config = doc.Config;
            for (int i = 0; i < config.Players.Length; i++)
                config.Players[i].IsAi = i >= humans;
        }

        Sim sim = new Sim(_data, config);
        if (doc != null) ScenarioLoader.ApplyTo(sim, _data, doc);
        scheduler.AttachSim(sim, _data, _lobby.LocalPlayerId);
        scheduler.RecordReplay(config, _data.DataChecksum);   // every multiplayer game auto-records

        MatchScene.PendingScenario = null;
        MatchScene.ReturnToEditor = false;
        MatchScene.PendingSavePath = null;
        MatchScene.PendingNetwork = new NetworkedMatch
        {
            Scheduler = scheduler,
            Sim = sim,
            Config = config,
            LocalPlayer = _lobby.LocalPlayerId,
        };
        CampaignFlow.Clear();

        GetTree().ChangeSceneToFile("res://scenes/Match.tscn");
    }

    private void GoBack()
    {
        if (_transport != null) _transport.Shutdown();
        _transport = null;
        _lobby = null;
        GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn");
    }

    // ------------------------------------------------------------------ helpers ---

    private static HBoxContainer Row(string caption, Control control)
    {
        HBoxContainer row = new HBoxContainer();
        Label label = new Label { Text = caption };
        label.CustomMinimumSize = new Vector2(160, 0);
        row.AddChild(label);
        row.AddChild(control);
        return row;
    }

    private static Button NewButton(string text, System.Action pressed)
    {
        Button button = new Button { Text = text };
        button.CustomMinimumSize = new Vector2(180, 34);
        button.Pressed += () => pressed();
        return button;
    }
}

/// <summary>
/// What the lobby hands the match scene. The Sim is built HERE rather than in the match scene
/// because the scheduler has to be attached to it before the first frame runs — a networked
/// match that ticked once locally before the scheduler took over would already be a desync.
/// </summary>
public sealed class NetworkedMatch
{
    public LockstepScheduler Scheduler = null!;
    public Sim Sim = null!;
    public MatchConfig Config = null!;
    public int LocalPlayer;
}
