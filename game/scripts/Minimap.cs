using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// Minimap (M6-T4). Redrawn at 4 Hz, not per frame: an unthrottled minimap is one of the two
/// classic ways to make a 220-square map stutter (the other is per-unit Control nodes).
/// Click and drag to move the camera.
/// </summary>
public partial class Minimap : Control
{
    public SimRunner Runner = null!;
    public CameraController Camera = null!;

    private double _accumulator;
    private bool _dragging;

    private const float RedrawPeriod = 0.25f;

    public override void _Ready()
    {
        CustomMinimumSize = new Vector2(220, 220);
        Size = new Vector2(220, 220);
        MouseFilter = MouseFilterEnum.Stop;
    }

    public override void _Process(double delta)
    {
        _accumulator += delta;
        if (_accumulator < RedrawPeriod) return;
        _accumulator = 0;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (Runner == null || Runner.Sim == null) return;
        RenderSnapshot snap = Runner.Snapshot;
        if (snap.MapW <= 0 || snap.MapH <= 0) return;

        Vector2 size = Size;
        float sx = size.X / snap.MapW;
        float sy = size.Y / snap.MapH;

        DrawRect(new Rect2(Vector2.Zero, size), new Color(0.05f, 0.05f, 0.06f));

        // Terrain: explored tiles only, coarse-sampled so a big map stays cheap.
        MapGrid map = Runner.Sim.State.Map;
        int step = Mathf.Max(1, snap.MapW / 128);
        for (int y = 0; y < snap.MapH; y += step)
        {
            for (int x = 0; x < snap.MapW; x += step)
            {
                if (!snap.IsTileExplored(x, y)) continue;
                int i = y * snap.MapW + x;

                Color color = (TerrainType)map.Terrain[i] switch
                {
                    TerrainType.Forest => new Color(0.15f, 0.24f, 0.14f),
                    TerrainType.Water => new Color(0.14f, 0.22f, 0.34f),
                    TerrainType.Mud => new Color(0.30f, 0.26f, 0.20f),
                    _ => new Color(0.32f, 0.38f, 0.24f),
                };
                if (!snap.IsTileVisible(x, y)) color = new Color(color.R * 0.6f, color.G * 0.6f, color.B * 0.6f);

                DrawRect(new Rect2(x * sx, y * sy, sx * step, sy * step), color);
            }
        }

        // Unit dots. Enemies appear only where the sim says they are visible.
        for (int i = 0; i < snap.Count; i++)
        {
            ref RenderEntity e = ref snap.Entities[i];
            if (!e.VisibleToLocal || e.Garrisoned) continue;
            if (e.Kind == (byte)EntityKind.Projectile || e.Kind == (byte)EntityKind.GasCloud) continue;

            float px = e.PosCurr.X / FixConvert.TILE_PX * sx;
            float py = e.PosCurr.Y / FixConvert.TILE_PX * sy;
            float dot = e.Kind == (byte)EntityKind.Building ? 3f : 2f;

            Color color = e.Kind == (byte)EntityKind.ResourceNode
                ? new Color(0.7f, 0.65f, 0.35f)
                : FixConvert.ColorFor(e.PlayerId);
            DrawRect(new Rect2(px - dot * 0.5f, py - dot * 0.5f, dot, dot), color);
        }

        // Camera frustum.
        if (Camera != null)
        {
            Vector2 half = GetViewportRect().Size * 0.5f / Mathf.Max(0.01f, Camera.Zoom.X);
            Vector2 topLeft = (Camera.GlobalPosition - half) / FixConvert.TILE_PX;
            Vector2 extent = half * 2f / FixConvert.TILE_PX;
            DrawRect(new Rect2(topLeft.X * sx, topLeft.Y * sy, extent.X * sx, extent.Y * sy),
                     new Color(1f, 1f, 1f, 0.85f), false, 1f);
        }

        DrawRect(new Rect2(Vector2.Zero, size), new Color(0.6f, 0.6f, 0.6f, 0.8f), false, 1f);
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (Runner == null || Runner.Sim == null || Camera == null) return;

        InputEventMouseButton mb = @event as InputEventMouseButton;
        if (mb != null && mb.ButtonIndex == MouseButton.Left)
        {
            _dragging = mb.Pressed;
            if (mb.Pressed) JumpTo(mb.Position);
            return;
        }

        InputEventMouseMotion mm = @event as InputEventMouseMotion;
        if (mm != null && _dragging) JumpTo(mm.Position);
    }

    private void JumpTo(Vector2 local)
    {
        RenderSnapshot snap = Runner.Snapshot;
        if (snap.MapW <= 0) return;

        float tx = local.X / Size.X * snap.MapW;
        float ty = local.Y / Size.Y * snap.MapH;
        Camera.CenterOn(new Vector2(tx * FixConvert.TILE_PX, ty * FixConvert.TILE_PX));
    }
}
