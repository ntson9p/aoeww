using System.Collections.Generic;
using Godot;
using Entrenched.Sim;
using Entrenched.Net;

namespace Entrenched.Game;

/// <summary>
/// Drives the simulation from the presentation clock (M6-T0).
///
/// Wall-clock decides HOW MANY ticks run; nothing inside SimCore ever sees the clock. The
/// catch-up loop is hard-capped so a debugger pause or an alt-tab hitch cannot turn into a
/// death spiral where the sim tries to make up thirty seconds at once.
///
/// M8 replaces <see cref="FlushLocalCommands"/> with the lockstep scheduler. Same seam.
/// </summary>
public partial class SimRunner : Node
{
    public const int MAX_CATCHUP_TICKS = 5;

    public Sim Sim { get; private set; } = null!;
    public GameData Data { get; private set; } = null!;
    public int LocalPlayer { get; private set; }

    public bool Paused;
    public float Speed = 1.0f;

    /// <summary>
    /// Set for a networked match. When present the SCHEDULER decides how many ticks run and
    /// when - the local accumulator below is single-player only, and a networked client that
    /// ran its own clock would be a desync with extra steps (M8).
    /// </summary>
    public LockstepScheduler? Scheduler;

    private double _msSinceTick;

    private double _accumulator;
    private float _renderAlpha;

    private RenderSnapshot _front = new();
    private RenderSnapshot _back = new();

    private readonly List<Command> _localCommands = new();

    /// <summary>Interpolation factor between the previous and current tick, for smooth motion at 20 Hz.</summary>
    public float RenderAlpha => _renderAlpha;

    public RenderSnapshot Snapshot => _front;

    public event System.Action<RenderSnapshot>? Ticked;

    public void Initialize(GameData data, MatchConfig config, int localPlayer)
        => Initialize(data, config, localPlayer, null);

    /// <summary>
    /// A scenario is applied to the fresh Sim BEFORE the first snapshot, so tick 0 already has
    /// the placed forces, the painted terrain and the trigger definitions attached. Playtesting
    /// from the editor always comes through here, never through a Sim someone kept around.
    /// </summary>
    public void Initialize(GameData data, MatchConfig config, int localPlayer, ScenarioDoc? scenario)
    {
        Data = data;
        LocalPlayer = localPlayer;
        Sim = new Sim(data, config);
        if (scenario != null) ScenarioLoader.ApplyTo(Sim, data, scenario);
        _front.CaptureFrom(Sim, Data, LocalPlayer, null);
        _back.CaptureFrom(Sim, Data, LocalPlayer, null);
    }

    /// <summary>
    /// The ONLY way presentation reaches the sim. Every input handler ends here; nothing else in
    /// game/ may call a Sim mutator.
    /// </summary>
    public void Queue(Command cmd)
    {
        if (Sim == null) return;
        cmd.PlayerId = LocalPlayer;

        // In a networked match every command goes through the scheduler's input delay, INCLUDING
        // the host's own: a host-instant order is the classic lockstep cheat (M8 pitfall 3).
        if (Scheduler != null) { Scheduler.Submit(cmd); return; }

        _localCommands.Add(cmd);
    }

    public override void _Process(double delta)
    {
        if (Sim == null) return;

        if (Scheduler != null) { StepNetworked(delta); return; }

        if (Paused) { _renderAlpha = 0f; return; }

        double step = 1.0 / SimConstants.SIM_TPS;
        _accumulator += delta * Speed;

        int safety = 0;
        while (_accumulator >= step && safety < MAX_CATCHUP_TICKS)
        {
            safety++;
            FlushLocalCommands();
            Sim.Tick();
            PushSnapshot();
            _accumulator -= step;
        }

        // If we hit the cap we are behind; drop the backlog rather than spiral.
        if (safety >= MAX_CATCHUP_TICKS && _accumulator > step) _accumulator = 0;

        _renderAlpha = (float)(_accumulator / step);
    }

    /// <summary>
    /// Networked stepping. The scheduler runs the ticks it has complete bundles for, and this
    /// pushes ONE snapshot per frame in which anything advanced: a catch-up burst cannot be
    /// interpolated through, and pretending otherwise would only smear it.
    ///
    /// Pause is deliberately ignored here. A local pause key cannot stop a networked match, and
    /// a client that stopped ticking while its peers did not would stall everybody.
    /// </summary>
    private void StepNetworked(double delta)
    {
        long deltaMs = (long)(delta * 1000.0);
        int advanced = Scheduler!.Update(deltaMs, MAX_CATCHUP_TICKS);

        if (advanced > 0)
        {
            _msSinceTick = 0;
            PushSnapshot();
        }
        else
        {
            _msSinceTick += delta * 1000.0;
        }

        double step = 1000.0 / SimConstants.SIM_TPS;
        _renderAlpha = (float)System.Math.Clamp(_msSinceTick / step, 0.0, 1.0);
    }

    private void FlushLocalCommands()
    {
        if (_localCommands.Count == 0) return;
        Sim.SubmitCommands(Sim.State.Tick, _localCommands);
        _localCommands.Clear();
    }

    private void PushSnapshot()
    {
        RenderSnapshot next = _back;
        next.CaptureFrom(Sim, Data, LocalPlayer, _front);
        _back = _front;
        _front = next;
        if (Ticked != null) Ticked(next);
    }

    /// <summary>Interpolated screen position for one snapshot entity.</summary>
    public static Vector2 Interpolated(in RenderEntity e, float alpha)
        => e.PosPrev.Lerp(e.PosCurr, alpha);

    public void TogglePause() => Paused = !Paused;

    public void SetSpeed(float speed) => Speed = Mathf.Clamp(speed, 0.5f, 3.0f);

    /// <summary>
    /// Resumes from a save (M2-T8 presentation half, and the mid-mission saves M10-T2 needs).
    /// The save carries its own MatchConfig, so nothing about the match has to be reconstructed
    /// from the menu — which is exactly why loading a save cannot silently start a DIFFERENT
    /// match from the one that was saved.
    /// </summary>
    public bool LoadFrom(GameData data, string path, int localPlayer, out string error)
    {
        error = "";

        byte[] bytes;
        using (Godot.FileAccess file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read))
        {
            if (file == null) { error = "could not open " + path; return false; }
            bytes = file.GetBuffer((long)file.GetLength());
        }

        SimLoadResult loaded;
        using (System.IO.MemoryStream ms = new System.IO.MemoryStream(bytes)) loaded = Sim.Load(data, ms);
        if (!loaded.Ok) { error = loaded.Error; return false; }

        Data = data;
        LocalPlayer = localPlayer;
        Sim = loaded.Sim!;
        _accumulator = 0;
        _localCommands.Clear();
        _front.CaptureFrom(Sim, Data, LocalPlayer, null);
        _back.CaptureFrom(Sim, Data, LocalPlayer, null);
        return true;
    }

    /// <summary>
    /// Adopts a Sim the lobby already built and the scheduler is already attached to. The Sim is
    /// NOT constructed here: a networked match that ticked once locally before the scheduler took
    /// over would already be a desync, so the scene never gets the chance.
    /// </summary>
    public void AttachNetworked(GameData data, Sim sim, int localPlayer, LockstepScheduler scheduler)
    {
        Data = data;
        LocalPlayer = localPlayer;
        Sim = sim;
        Scheduler = scheduler;
        _accumulator = 0;
        _msSinceTick = 0;
        _localCommands.Clear();
        _front.CaptureFrom(Sim, Data, LocalPlayer, null);
        _back.CaptureFrom(Sim, Data, LocalPlayer, null);
    }

    public void SaveTo(string path)
    {
        using (Godot.FileAccess file = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Write))
        {
            if (file == null) { GD.PushError("could not open " + path + " for writing"); return; }
            using (System.IO.MemoryStream ms = new System.IO.MemoryStream())
            {
                Sim.Save(ms);
                file.StoreBuffer(ms.ToArray());
            }
        }
    }
}
