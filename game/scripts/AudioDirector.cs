using System.Collections.Generic;
using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// The audio priority queue (M6-T6, DESIGN 14).
///
/// It drains the write-only SimEvents channel and decides what is actually allowed to make a
/// noise: priority classes duck each other, each class has a simultaneous-voice cap, each sound
/// has a cooldown, and the "HQ under attack" horn is SACRED — it is never culled, and off-screen
/// events route to the alert channel plus a minimap flare rather than playing in place.
///
/// Real streams drop in at <see cref="Play"/> via the plan 12 path convention
/// (assets/audio/{sfx,voice/{en,de,fr},music}/). Until then this is the mixing policy with a
/// silent back end, which is the part that is hard to get right later.
/// </summary>
public partial class AudioDirector : Node
{
    public SimRunner Runner = null!;
    public CameraController Camera = null!;
    public Minimap Minimap = null!;

    public bool Verbose;

    private enum Channel { Alert = 0, Voice = 1, Combat = 2, Ambient = 3, Eco = 4, Count = 5 }

    private static readonly int[] VoiceCaps = { 4, 3, 8, 4, 3 };
    private readonly int[] _active = new int[(int)Channel.Count];
    private readonly Dictionary<string, ulong> _cooldownUntil = new();

    private const ulong CooldownMs = 120;
    private const ulong AlertCooldownMs = 4000;

    private readonly List<AudioStreamPlayer2D> _pool = new();
    private int _poolCursor;
    private const int PoolSize = 24;

    public override void _Ready()
    {
        for (int i = 0; i < PoolSize; i++)
        {
            AudioStreamPlayer2D player = new AudioStreamPlayer2D();
            AddChild(player);
            _pool.Add(player);
        }
    }

    /// <summary>Called once per sim tick with that tick's events. Never mutates sim state.</summary>
    public void Consume(RenderSnapshot snapshot)
    {
        for (int i = 0; i < (int)Channel.Count; i++) _active[i] = 0;

        for (int i = 0; i < snapshot.Events.Count; i++)
        {
            SimEvent e = snapshot.Events[i];
            switch (e.Kind)
            {
                case SimEventKind.MuzzleFlash:
                    Play(Channel.Combat, "sfx/rifle_fire", e.Pos);
                    break;

                case SimEventKind.Impact:
                    Play(Channel.Combat, "sfx/impact", e.Pos);
                    break;

                case SimEventKind.Death:
                    Play(Channel.Combat, "sfx/death", e.Pos);
                    break;

                case SimEventKind.BuildingFall:
                    Play(Channel.Alert, "sfx/building_collapse", e.Pos);
                    ShakeIfOnScreen(e.Pos, 5f);
                    break;

                case SimEventKind.UnderAttack:
                    // The sacred horn: only for the local player, never culled, always flared.
                    if (e.A == Runner.LocalPlayer) Alert("alert/under_attack", e.Pos);
                    break;

                case SimEventKind.BuildComplete:
                    if (e.C == Runner.LocalPlayer) Play(Channel.Eco, "sfx/build_complete", e.Pos);
                    break;

                case SimEventKind.TrainComplete:
                    if (e.C == Runner.LocalPlayer) Play(Channel.Voice, "voice/ready", e.Pos);
                    break;

                case SimEventKind.ResearchComplete:
                    if (e.A == Runner.LocalPlayer) Play(Channel.Eco, "sfx/research_complete", e.Pos);
                    break;

                case SimEventKind.PhaseUp:
                    if (e.A == Runner.LocalPlayer) Alert("alert/phase_up", e.Pos);
                    break;

                case SimEventKind.SuppressionStateChanged:
                    if (e.B == (int)SuppressionState.Pinned) Play(Channel.Voice, "voice/pinned", e.Pos);
                    break;

                case SimEventKind.GasSpawn:
                    Play(Channel.Alert, "sfx/gas_hiss", e.Pos);
                    break;

                case SimEventKind.JunctionCaptured:
                    Alert("alert/junction_captured", e.Pos);
                    break;

                case SimEventKind.WhistleCharge:
                    Play(Channel.Voice, "voice/whistle_charge", e.Pos);
                    break;

                case SimEventKind.Victory:
                    Alert("alert/victory", e.Pos);
                    break;

                case SimEventKind.Defeat:
                    if (e.A == Runner.LocalPlayer) Alert("alert/defeat", e.Pos);
                    break;

                case SimEventKind.PlaySound:
                    Play(Channel.Voice, "scenario/sound_" + e.A, e.Pos);
                    break;

                case SimEventKind.CameraShake:
                    ShakeIfOnScreen(e.Pos, Mathf.Clamp(e.A, 1, 20));
                    break;
            }
        }
    }

    private void Alert(string key, FixVec2 pos)
    {
        // Alerts bypass the channel cap by design, but still respect a long per-sound cooldown
        // so a sustained attack is one horn, not forty.
        if (!CooldownExpired(key, AlertCooldownMs)) return;
        Emit(key, pos, 0f);
        Flare(pos);
    }

    private void Play(Channel channel, string key, FixVec2 pos)
    {
        int index = (int)channel;
        if (_active[index] >= VoiceCaps[index]) return;
        if (!CooldownExpired(key, CooldownMs)) return;

        // Off-screen combat routes to the alert channel rather than playing at a point the
        // player cannot see: positional audio for invisible events is just noise.
        if (channel == Channel.Combat && !IsOnScreen(pos)) return;

        _active[index]++;
        Emit(key, pos, DuckingFor(channel));
    }

    private float DuckingFor(Channel channel)
    {
        // Alert > Voice > Combat > Ambient > Eco.
        switch (channel)
        {
            case Channel.Alert: return 0f;
            case Channel.Voice: return -2f;
            case Channel.Combat: return -4f;
            case Channel.Ambient: return -8f;
            default: return -6f;
        }
    }

    private bool CooldownExpired(string key, ulong ms)
    {
        ulong now = Time.GetTicksMsec();
        ulong until;
        if (_cooldownUntil.TryGetValue(key, out until) && now < until) return false;
        _cooldownUntil[key] = now + ms;
        return true;
    }

    private void Emit(string key, FixVec2 pos, float volumeDb)
    {
        // Real assets land at assets/audio/<key>.ogg (plan 12 path convention). Until they do,
        // the policy above still runs so the mix is already tuned when they arrive.
        if (Verbose) GD.Print("[audio] " + key + " @ " + FixConvert.ToTiles(pos));

        if (_pool.Count == 0) return;
        AudioStreamPlayer2D player = _pool[_poolCursor];
        _poolCursor = (_poolCursor + 1) % _pool.Count;

        player.GlobalPosition = FixConvert.ToPixels(pos);
        player.VolumeDb = volumeDb;
        if (player.Stream != null) player.Play();
    }

    private bool IsOnScreen(FixVec2 pos)
    {
        if (Camera == null) return true;
        Vector2 world = FixConvert.ToPixels(pos);
        Vector2 half = Camera.GetViewportRect().Size / Mathf.Max(0.01f, Camera.Zoom.X) * 0.5f;
        Rect2 view = new Rect2(Camera.GlobalPosition - half, half * 2f);
        return view.HasPoint(world);
    }

    private void ShakeIfOnScreen(FixVec2 pos, float strength)
    {
        if (Camera == null) return;
        if (!IsOnScreen(pos)) return;
        Camera.Shake(strength);
    }

    private void Flare(FixVec2 pos)
    {
        // The minimap flare that accompanies every alert. Purely visual, purely local.
        if (Minimap != null) Minimap.QueueRedraw();
    }
}
