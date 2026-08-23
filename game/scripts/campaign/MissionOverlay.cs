using System.Collections.Generic;
using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// The mission layer over the HUD (M10-T1): objectives, narration and countdowns.
///
/// Every line here arrives as a SimEvent carrying a LOCALE KEY, never a sentence — the sim has
/// no text in it at all. That is also why this is safe in multiplayer: the events are emitted
/// deterministically and each client renders only what it should see.
/// </summary>
public partial class MissionOverlay : CanvasLayer
{
    private struct Objective
    {
        public int Id;
        public int LocaleKey;
        public int State;      // 0 open, 1 complete, 2 failed
    }

    private struct Countdown
    {
        public int Id;
        public int LabelKey;
        public int EndTick;
        public bool Expired;
    }

    private readonly List<Objective> _objectives = new();
    private readonly List<Countdown> _countdowns = new();

    private Label _objectiveLabel = null!;
    private Label _narration = null!;
    private Label _countdownLabel = null!;

    private int _narrationUntilTick = -1;
    private int _tick;

    public override void _Ready()
    {
        Layer = 12;

        _objectiveLabel = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _objectiveLabel.Position = new Vector2(24, 120);
        _objectiveLabel.CustomMinimumSize = new Vector2(360, 200);
        AddChild(_objectiveLabel);

        _countdownLabel = new Label();
        _countdownLabel.Position = new Vector2(24, 96);
        _countdownLabel.AddThemeFontSizeOverride("font_size", 20);
        AddChild(_countdownLabel);

        _narration = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _narration.Position = new Vector2(300, 560);
        _narration.CustomMinimumSize = new Vector2(760, 120);
        _narration.Size = new Vector2(760, 120);
        _narration.AddThemeFontSizeOverride("font_size", 19);
        AddChild(_narration);

        Refresh();
    }

    /// <summary>Called once per simulated tick with that tick's events.</summary>
    public void Consume(RenderSnapshot snapshot)
    {
        _tick = snapshot.Tick;

        for (int i = 0; i < snapshot.Events.Count; i++)
        {
            SimEvent e = snapshot.Events[i];
            switch (e.Kind)
            {
                case SimEventKind.DisplayText:
                    _narration.Text = Locale.Text(e.A);
                    // B is a duration in TICKS: the sim has no wall clock, so neither does this.
                    _narrationUntilTick = snapshot.Tick + (e.B > 0 ? e.B : 200);
                    break;

                case SimEventKind.ObjectiveAdd:
                    SetObjective(e.A, e.B, 0);
                    break;

                case SimEventKind.ObjectiveComplete:
                    SetObjectiveState(e.A, 1);
                    break;

                case SimEventKind.ObjectiveFail:
                    SetObjectiveState(e.A, 2);
                    break;

                case SimEventKind.CountdownStarted:
                    SetCountdown(e.A, e.C, snapshot.Tick + e.B);
                    break;
            }
        }

        if (_narrationUntilTick >= 0 && snapshot.Tick >= _narrationUntilTick)
        {
            _narration.Text = "";
            _narrationUntilTick = -1;
        }

        Refresh();
    }

    private void SetObjective(int id, int localeKey, int state)
    {
        for (int i = 0; i < _objectives.Count; i++)
        {
            if (_objectives[i].Id != id) continue;
            Objective existing = _objectives[i];
            existing.LocaleKey = localeKey;
            existing.State = state;
            _objectives[i] = existing;
            return;
        }

        Objective added = default;
        added.Id = id;
        added.LocaleKey = localeKey;
        added.State = state;
        _objectives.Add(added);
    }

    private void SetObjectiveState(int id, int state)
    {
        for (int i = 0; i < _objectives.Count; i++)
        {
            if (_objectives[i].Id != id) continue;
            Objective existing = _objectives[i];
            existing.State = state;
            _objectives[i] = existing;
            return;
        }
    }

    private void SetCountdown(int id, int labelKey, int endTick)
    {
        for (int i = 0; i < _countdowns.Count; i++)
        {
            if (_countdowns[i].Id != id) continue;
            Countdown existing = _countdowns[i];
            existing.LabelKey = labelKey;
            existing.EndTick = endTick;
            existing.Expired = false;
            _countdowns[i] = existing;
            return;
        }

        Countdown added = default;
        added.Id = id;
        added.LabelKey = labelKey;
        added.EndTick = endTick;
        _countdowns.Add(added);
    }

    private void Refresh()
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        if (_objectives.Count > 0) sb.AppendLine("OBJECTIVES");

        for (int i = 0; i < _objectives.Count; i++)
        {
            Objective o = _objectives[i];
            string mark = o.State == 1 ? "[x] " : (o.State == 2 ? "[!] " : "[ ] ");
            sb.AppendLine(mark + Locale.Text(o.LocaleKey));
        }
        _objectiveLabel.Text = sb.ToString();

        _countdownLabel.Text = "";
        for (int i = 0; i < _countdowns.Count; i++)
        {
            int remaining = _countdowns[i].EndTick - _tick;
            if (remaining <= 0) continue;

            int seconds = remaining / SimConstants.SIM_TPS;
            _countdownLabel.Text = Locale.Text(_countdowns[i].LabelKey) + "   " +
                                   (seconds / 60) + ":" + (seconds % 60).ToString("00");
            break;      // one countdown on screen; missions that need two need a redesign
        }
    }
}
