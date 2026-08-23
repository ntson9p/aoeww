using System.Collections.Generic;
using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// The HUD (M6-T5). Built in code rather than in a .tscn so the whole layout is reviewable in
/// one file and cannot drift when the editor rewrites the scene.
///
/// Resource bar, population, phase, a selection panel, a command card whose entries grey out
/// with the REASON they are locked, and the idle-worker counter.
/// </summary>
public partial class Hud : CanvasLayer
{
    public SimRunner Runner = null!;
    public InputController Input = null!;

    private Label _resourceLabel = null!;
    private Label _statusLabel = null!;
    private Label _selectionLabel = null!;
    private Label _flashLabel = null!;
    private Label _perfLabel = null!;
    private Label _queueLabel = null!;
    private VBoxContainer _commandCard = null!;
    private Panel _bottomPanel = null!;

    private float _flashTimer;
    private readonly List<EntityId> _selection = new();

    private static readonly string[] PhaseNames =
    {
        "", "I Mobilization", "II Entrenchment", "III Total War", "IV Breakthrough",
    };

    public override void _Ready()
    {
        Layer = 10;

        Panel topPanel = new Panel();
        topPanel.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        topPanel.CustomMinimumSize = new Vector2(0, 34);
        topPanel.Size = new Vector2(1600, 34);
        AddChild(topPanel);

        _resourceLabel = new Label();
        _resourceLabel.Position = new Vector2(12, 7);
        _resourceLabel.Size = new Vector2(900, 24);
        topPanel.AddChild(_resourceLabel);

        _statusLabel = new Label();
        _statusLabel.Position = new Vector2(920, 7);
        _statusLabel.Size = new Vector2(600, 24);
        topPanel.AddChild(_statusLabel);

        _bottomPanel = new Panel();
        _bottomPanel.SetAnchorsPreset(Control.LayoutPreset.BottomWide);
        _bottomPanel.CustomMinimumSize = new Vector2(0, 132);
        _bottomPanel.Position = new Vector2(0, 768);
        _bottomPanel.Size = new Vector2(1600, 132);
        AddChild(_bottomPanel);

        _selectionLabel = new Label();
        _selectionLabel.Position = new Vector2(12, 8);
        _selectionLabel.Size = new Vector2(420, 116);
        _selectionLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _bottomPanel.AddChild(_selectionLabel);

        _queueLabel = new Label();
        _queueLabel.Position = new Vector2(440, 8);
        _queueLabel.Size = new Vector2(300, 116);
        _bottomPanel.AddChild(_queueLabel);

        _commandCard = new VBoxContainer();
        _commandCard.Position = new Vector2(760, 6);
        _commandCard.Size = new Vector2(420, 120);
        _bottomPanel.AddChild(_commandCard);

        _perfLabel = new Label();
        _perfLabel.Position = new Vector2(12, 70);
        _perfLabel.Size = new Vector2(700, 24);
        _perfLabel.Modulate = new Color(0.7f, 0.85f, 1f);
        AddChild(_perfLabel);

        _flashLabel = new Label();
        _flashLabel.Position = new Vector2(12, 44);
        _flashLabel.Size = new Vector2(600, 24);
        _flashLabel.Modulate = new Color(1f, 0.95f, 0.7f);
        AddChild(_flashLabel);
    }

    public void Flash(string message)
    {
        _flashLabel.Text = message;
        _flashTimer = 2.5f;
    }

    public override void _Process(double delta)
    {
        if (Runner == null || Runner.Sim == null) return;

        RenderSnapshot snap = Runner.Snapshot;

        _resourceLabel.Text =
            "Food " + snap.Stock[SimConstants.RES_FOOD] +
            "    Wood " + snap.Stock[SimConstants.RES_WOOD] +
            "    Steel " + snap.Stock[SimConstants.RES_STEEL] +
            "    Fuel " + snap.Stock[SimConstants.RES_FUEL] +
            "    Pop " + snap.PopUsed + "/" + snap.PopCap +
            "    Idle " + snap.IdleWorkers;

        int phase = Mathf.Clamp(snap.Phase, 1, 4);
        int seconds = snap.Tick / SimConstants.SIM_TPS;
        _statusLabel.Text = "Phase " + PhaseNames[phase] +
                            "    " + (seconds / 60).ToString("00") + ":" + (seconds % 60).ToString("00") +
                            (Runner.Paused ? "    [PAUSED]" : "") +
                            (snap.VictoryDecided ? "    VICTORY: team " + snap.WinningTeam : "");

        if (_flashTimer > 0f)
        {
            _flashTimer -= (float)delta;
            if (_flashTimer <= 0f) _flashLabel.Text = "";
        }

        UpdateSelectionPanel();
        UpdatePerfOverlay(delta, snap);
    }

    private double _perfAccumulator;
    private int _perfFrames;
    private double _perfWorstFrameMs;

    /// <summary>
    /// The numbers that decide the M6-T3 MultiMesh migration: frame rate, worst frame, and how
    /// many entities are actually on the board. Budget (ground rules 9): 60 fps with 400 units
    /// on screen via the pooled path, 1,600 via MultiMesh before Beta.
    /// </summary>
    private void UpdatePerfOverlay(double delta, RenderSnapshot snap)
    {
        _perfFrames++;
        _perfAccumulator += delta;
        if (delta * 1000.0 > _perfWorstFrameMs) _perfWorstFrameMs = delta * 1000.0;
        if (_perfAccumulator < 0.5) return;

        double fps = _perfFrames / _perfAccumulator;
        _perfLabel.Text = "fps " + Mathf.RoundToInt((float)fps) +
                          "   worst frame " + Mathf.RoundToInt((float)_perfWorstFrameMs) + " ms" +
                          "   entities " + snap.Count +
                          "   tick " + snap.Tick;

        _perfFrames = 0;
        _perfAccumulator = 0;
        _perfWorstFrameMs = 0;
    }

    public void OnSelectionChanged(IReadOnlyList<EntityId> selection)
    {
        _selection.Clear();
        for (int i = 0; i < selection.Count; i++) _selection.Add(selection[i]);
        RebuildCommandCard();
    }

    private void UpdateSelectionPanel()
    {
        if (_selection.Count == 0)
        {
            _selectionLabel.Text = "(nothing selected)";
            _queueLabel.Text = "";
            return;
        }

        SimState s = Runner.Sim.State;
        Entity first;
        if (!s.TryGetAlive(_selection[0], out first)) { _selectionLabel.Text = ""; return; }

        EntityDef def = Runner.Data.Def(first.DefId);
        int maxHp = EffStats.MaxHp(s, Runner.Data, first);

        string text = def.Id + "  (" + _selection.Count + " selected)\n" +
                      "HP " + first.Hp + "/" + maxHp + "\n" +
                      "Stance " + first.Stance;

        if (first.Combat != null)
        {
            text += "\nSuppression " + first.Combat.Suppression + "  (" + first.Combat.SuppState + ")";
            if (first.Combat.DigState != DigState.None) text += "\nDig: " + first.Combat.DigState;
            if (def.Deploy != null) text += "\nDeploy: " + first.Combat.DeployState;
        }
        if (first.Garrison != null)
            text += "\nGarrison " + first.Garrison.Occupants.Count + "/" + first.Garrison.Capacity;

        _selectionLabel.Text = text;

        if (first.Production != null && first.Production.Queue.Count > 0)
        {
            string q = "Queue (" + first.Production.Queue.Count + "):\n";
            for (int i = 0; i < first.Production.Queue.Count && i < 8; i++)
            {
                int entry = first.Production.Queue[i];
                if (entry >= ProductionState.TECH_ID_BASE)
                {
                    int techId = entry - ProductionState.TECH_ID_BASE;
                    q += "  * " + (techId < Runner.Data.TechCount ? Runner.Data.Techs[techId].Id : "?") + "\n";
                }
                else
                {
                    q += "  - " + (Runner.Data.IsValidDef(entry) ? Runner.Data.Def(entry).Id : "?") + "\n";
                }
            }
            if (first.Production.HousedWaiting) q += "  (housed: build Billets)";
            _queueLabel.Text = q;
        }
        else
        {
            _queueLabel.Text = "";
        }
    }

    /// <summary>
    /// The command card. Entries the player cannot use are shown DISABLED WITH THE REASON, never
    /// hidden — AoE2's tech tree is legible precisely because it tells you what you are missing.
    /// </summary>
    private void RebuildCommandCard()
    {
        foreach (Node child in _commandCard.GetChildren()) child.QueueFree();
        if (_selection.Count == 0) return;

        SimState s = Runner.Sim.State;
        Entity first;
        if (!s.TryGetAlive(_selection[0], out first)) return;

        EntityDef def = Runner.Data.Def(first.DefId);
        Player player = s.Players[Runner.LocalPlayer];

        if (def.Build != null && def.Build.TrainDefIds.Count > 0)
        {
            HBoxContainer row = new HBoxContainer();
            _commandCard.AddChild(row);

            for (int i = 0; i < def.Build.TrainDefIds.Count && i < 8; i++)
            {
                int trainDefId = def.Build.TrainDefIds[i];
                EntityDef unit = Runner.Data.Def(trainDefId);

                Button button = new Button();
                button.Text = unit.Id;
                button.CustomMinimumSize = new Vector2(96, 28);

                string reason = LockReason(s, player, trainDefId);
                if (reason != null) { button.Disabled = true; button.TooltipText = reason; }
                else button.TooltipText = CostText(unit);

                int captured = trainDefId;
                EntityId building = first.Id;
                button.Pressed += () => Runner.Queue(new TrainCommand { Building = building, DefId = captured, Count = 1 });
                row.AddChild(button);
            }
        }

        if (def.Build != null && def.Build.TechDefIds.Count > 0)
        {
            HBoxContainer row = new HBoxContainer();
            _commandCard.AddChild(row);

            for (int i = 0; i < def.Build.TechDefIds.Count && i < 8; i++)
            {
                int techId = def.Build.TechDefIds[i];
                TechDef tech = Runner.Data.Techs[techId];

                Button button = new Button();
                button.Text = tech.Id;
                button.CustomMinimumSize = new Vector2(96, 28);

                if (!TechEffects.IsTechAvailable(s, Runner.Data, Runner.LocalPlayer, techId))
                {
                    button.Disabled = true;
                    button.TooltipText = player.Mods.TechDone[techId] ? "already researched"
                                       : (player.Mods.TechLocked[techId] ? "not available to this faction"
                                       : "requires Phase " + tech.Phase + " or a prerequisite");
                }

                int captured = techId;
                EntityId building = first.Id;
                button.Pressed += () => Runner.Queue(new ResearchCommand { Building = building, TechId = captured });
                row.AddChild(button);
            }
        }

        // A worker's card is the build menu.
        if ((def.Flags & DefFlag.CanBuild) != 0)
        {
            HBoxContainer row = new HBoxContainer();
            _commandCard.AddChild(row);

            int shown = 0;
            for (int i = 0; i < Runner.Data.BuildingDefIds.Length && shown < 10; i++)
            {
                int buildingDefId = Runner.Data.BuildingDefIds[i];
                EntityDef b = Runner.Data.Def(buildingDefId);
                if (b.Role == UnitRole.RailJunction) continue;
                if (b.Phase > player.Phase) continue;
                if (!player.Mods.DefAllowed[buildingDefId]) continue;

                Button button = new Button();
                button.Text = b.Id;
                button.CustomMinimumSize = new Vector2(90, 26);
                button.TooltipText = CostText(b);

                int captured = buildingDefId;
                button.Pressed += () => Input.BeginPlacement(captured);
                row.AddChild(button);
                shown++;
            }
        }
    }

    private string? LockReason(SimState s, Player player, int defId)
    {
        EntityDef def = Runner.Data.Def(defId);
        if (!player.Mods.DefAllowed[defId]) return "not available to this faction";
        if (player.Phase < def.Phase) return "requires Phase " + def.Phase;

        int[] cost = new int[SimConstants.RES_COUNT];
        EffStats.Cost(s, Runner.Data, Runner.LocalPlayer, defId, cost);
        if (!player.CanAfford(cost)) return "cannot afford: " + CostText(def);
        return null;
    }

    private static string CostText(EntityDef def)
    {
        string text = "";
        if (def.Cost[SimConstants.RES_FOOD] > 0) text += def.Cost[SimConstants.RES_FOOD] + "F ";
        if (def.Cost[SimConstants.RES_WOOD] > 0) text += def.Cost[SimConstants.RES_WOOD] + "W ";
        if (def.Cost[SimConstants.RES_STEEL] > 0) text += def.Cost[SimConstants.RES_STEEL] + "S ";
        if (def.Cost[SimConstants.RES_FUEL] > 0) text += def.Cost[SimConstants.RES_FUEL] + "Fu ";
        return text.Length == 0 ? "free" : text.Trim();
    }
}
