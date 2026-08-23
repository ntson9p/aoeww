using Godot;

namespace Entrenched.Game;

/// <summary>
/// AoE2's camera, verbatim (M6-T2): WASD, edge pan, middle-drag, four zoom steps, clamped to
/// the map. Floats everywhere — this is presentation, and none of it reaches the sim.
/// </summary>
public partial class CameraController : Camera2D
{
    public float PanSpeed = 900f;
    public float EdgePanMargin = 12f;
    public bool EdgePanEnabled = true;

    private static readonly float[] ZoomSteps = { 0.5f, 0.75f, 1.0f, 1.5f };
    private int _zoomStep = 2;

    private Vector2 _mapPixelSize = new Vector2(2048, 2048);
    private bool _dragging;
    private Vector2 _dragAnchor;
    private Vector2 _shake;
    private float _shakeTime;

    public void SetMapSize(int tilesW, int tilesH)
    {
        _mapPixelSize = new Vector2(tilesW * FixConvert.TILE_PX, tilesH * FixConvert.TILE_PX);
    }

    public override void _Ready()
    {
        Zoom = new Vector2(ZoomSteps[_zoomStep], ZoomSteps[_zoomStep]);
        MakeCurrent();
    }

    public void CenterOn(Vector2 worldPosition)
    {
        GlobalPosition = worldPosition;
        ClampToMap();
    }

    /// <summary>Screen-shake hook, driven by SimEvents (a heavy shell landing on screen).</summary>
    public void Shake(float strength)
    {
        _shakeTime = Mathf.Max(_shakeTime, 0.25f);
        _shake = new Vector2(strength, strength);
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        Vector2 move = Vector2.Zero;

        if (Input.IsKeyPressed(Key.W) || Input.IsKeyPressed(Key.Up)) move.Y -= 1f;
        if (Input.IsKeyPressed(Key.S) || Input.IsKeyPressed(Key.Down)) move.Y += 1f;
        if (Input.IsKeyPressed(Key.A) || Input.IsKeyPressed(Key.Left)) move.X -= 1f;
        if (Input.IsKeyPressed(Key.D) || Input.IsKeyPressed(Key.Right)) move.X += 1f;

        if (EdgePanEnabled && move == Vector2.Zero)
        {
            Vector2 mouse = GetViewport().GetMousePosition();
            Vector2 size = GetViewportRect().Size;
            if (mouse.X >= 0 && mouse.Y >= 0 && mouse.X <= size.X && mouse.Y <= size.Y)
            {
                if (mouse.X < EdgePanMargin) move.X -= 1f;
                if (mouse.X > size.X - EdgePanMargin) move.X += 1f;
                if (mouse.Y < EdgePanMargin) move.Y -= 1f;
                if (mouse.Y > size.Y - EdgePanMargin) move.Y += 1f;
            }
        }

        if (move != Vector2.Zero)
            GlobalPosition += move.Normalized() * PanSpeed * dt / Mathf.Max(0.01f, Zoom.X);

        if (_shakeTime > 0f)
        {
            _shakeTime -= dt;
            Offset = new Vector2(
                (float)GD.RandRange(-_shake.X, _shake.X),
                (float)GD.RandRange(-_shake.Y, _shake.Y));
            if (_shakeTime <= 0f) Offset = Vector2.Zero;
        }

        ClampToMap();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        InputEventMouseButton mb = @event as InputEventMouseButton;
        if (mb != null)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed) { StepZoom(+1); GetViewport().SetInputAsHandled(); }
            else if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed) { StepZoom(-1); GetViewport().SetInputAsHandled(); }
            else if (mb.ButtonIndex == MouseButton.Middle)
            {
                _dragging = mb.Pressed;
                _dragAnchor = mb.Position;
                GetViewport().SetInputAsHandled();
            }
            return;
        }

        InputEventMouseMotion mm = @event as InputEventMouseMotion;
        if (mm != null && _dragging)
        {
            GlobalPosition -= (mm.Position - _dragAnchor) / Mathf.Max(0.01f, Zoom.X);
            _dragAnchor = mm.Position;
            ClampToMap();
        }
    }

    private void StepZoom(int direction)
    {
        _zoomStep = Mathf.Clamp(_zoomStep + direction, 0, ZoomSteps.Length - 1);
        Zoom = new Vector2(ZoomSteps[_zoomStep], ZoomSteps[_zoomStep]);
    }

    private void ClampToMap()
    {
        Vector2 half = GetViewportRect().Size * 0.5f / Mathf.Max(0.01f, Zoom.X);
        float minX = Mathf.Min(half.X, _mapPixelSize.X * 0.5f);
        float minY = Mathf.Min(half.Y, _mapPixelSize.Y * 0.5f);
        GlobalPosition = new Vector2(
            Mathf.Clamp(GlobalPosition.X, minX, Mathf.Max(minX, _mapPixelSize.X - half.X)),
            Mathf.Clamp(GlobalPosition.Y, minY, Mathf.Max(minY, _mapPixelSize.Y - half.Y)));
    }
}
