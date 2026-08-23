using System.Collections.Generic;
using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// The seam plan M6-T3 asks for. The vertical slice draws flat shapes in immediate mode; when
/// the stress scene says per-node rendering has run out (research 01 puts that around a
/// thousand animated nodes), a MultiMesh implementation drops in behind this interface and
/// nothing else changes.
/// </summary>
public interface IUnitLayerRenderer
{
    void DrawUnits(CanvasItem canvas, RenderSnapshot snapshot, GameData data, float alpha,
                   HashSet<int> selectedSlots, int localPlayer);
}

/// <summary>
/// Draws the world: terrain, tile overlays, entities, health and status bars, and the fog mask.
///
/// Placeholder art is deliberate, not laziness (M6-T3): if unit roles read at a glance as flat
/// shapes, real sprites can only improve it — and if they do not, no amount of art will save the
/// readability pillar.
/// </summary>
public partial class WorldRenderer : Node2D
{
    public SimRunner Runner = null!;
    public Camera2D Camera = null!;
    public IUnitLayerRenderer UnitLayer = new ShapeUnitLayer();

    public readonly HashSet<int> Selected = new();

    /// <summary>Box-select rectangle in world space while dragging, or null.</summary>
    public Rect2? DragBox;

    // Terrain is cached and refreshed only when MapVersion changes: a full rescan per frame is
    // the classic way to make a 220-square map unplayable.
    private byte[] _terrain = System.Array.Empty<byte>();
    private byte[] _flags = System.Array.Empty<byte>();
    private sbyte[] _elevation = System.Array.Empty<sbyte>();
    private int _cachedVersion = -1;
    private int _mapW, _mapH;

    private static readonly Color GrassColor = new Color(0.36f, 0.42f, 0.26f);
    private static readonly Color MudColor = new Color(0.34f, 0.29f, 0.22f);
    private static readonly Color ForestColor = new Color(0.19f, 0.28f, 0.17f);
    private static readonly Color WaterColor = new Color(0.16f, 0.26f, 0.38f);
    private static readonly Color OilColor = new Color(0.14f, 0.13f, 0.16f);
    private static readonly Color CraterColor = new Color(0.28f, 0.24f, 0.19f);
    private static readonly Color WireColor = new Color(0.55f, 0.52f, 0.45f);
    private static readonly Color TrenchColor = new Color(0.24f, 0.21f, 0.16f);
    private static readonly Color FogUnexplored = new Color(0f, 0f, 0f, 1f);
    private static readonly Color FogExplored = new Color(0f, 0f, 0f, 0.45f);

    public override void _Process(double delta)
    {
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (Runner == null || Runner.Sim == null) return;
        RenderSnapshot snap = Runner.Snapshot;
        RefreshTerrainCache();

        Rect2 view = VisibleWorldRect();
        int minX = Mathf.Max(0, Mathf.FloorToInt(view.Position.X / FixConvert.TILE_PX) - 1);
        int minY = Mathf.Max(0, Mathf.FloorToInt(view.Position.Y / FixConvert.TILE_PX) - 1);
        int maxX = Mathf.Min(_mapW - 1, Mathf.CeilToInt(view.End.X / FixConvert.TILE_PX) + 1);
        int maxY = Mathf.Min(_mapH - 1, Mathf.CeilToInt(view.End.Y / FixConvert.TILE_PX) + 1);

        DrawTerrain(snap, minX, minY, maxX, maxY);
        UnitLayer.DrawUnits(this, snap, Runner.Data, Runner.RenderAlpha, Selected, Runner.LocalPlayer);
        DrawStatusBars(snap);
        DrawFog(snap, minX, minY, maxX, maxY);
        DrawDragBox();
    }

    private Rect2 VisibleWorldRect()
    {
        Vector2 size = GetViewportRect().Size;
        if (Camera != null)
        {
            Vector2 zoom = Camera.Zoom;
            Vector2 half = new Vector2(size.X / Mathf.Max(0.01f, zoom.X), size.Y / Mathf.Max(0.01f, zoom.Y)) * 0.5f;
            return new Rect2(Camera.GlobalPosition - half, half * 2.0f);
        }
        return new Rect2(Vector2.Zero, size);
    }

    private void RefreshTerrainCache()
    {
        MapGrid map = Runner.Sim.State.Map;
        if (_cachedVersion == map.MapVersion && _mapW == map.W && _mapH == map.H) return;

        _mapW = map.W;
        _mapH = map.H;
        int n = _mapW * _mapH;
        if (_terrain.Length != n)
        {
            _terrain = new byte[n];
            _flags = new byte[n];
            _elevation = new sbyte[n];
        }
        System.Array.Copy(map.Terrain, _terrain, n);
        System.Array.Copy(map.Flags, _flags, n);
        System.Array.Copy(map.Elevation, _elevation, n);
        _cachedVersion = map.MapVersion;
    }

    private void DrawTerrain(RenderSnapshot snap, int minX, int minY, int maxX, int maxY)
    {
        float t = FixConvert.TILE_PX;

        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                if (!snap.IsTileExplored(x, y)) continue;

                int i = y * _mapW + x;
                Color color;
                switch ((TerrainType)_terrain[i])
                {
                    case TerrainType.Mud: color = MudColor; break;
                    case TerrainType.Forest: color = ForestColor; break;
                    case TerrainType.Water: color = WaterColor; break;
                    case TerrainType.OilSeep: color = OilColor; break;
                    default: color = GrassColor; break;
                }

                // Elevation reads as brightness: high ground is worth +25% damage, so it must be visible.
                float lift = 1.0f + _elevation[i] * 0.045f;
                color = new Color(color.R * lift, color.G * lift, color.B * lift);

                DrawRect(new Rect2(x * t, y * t, t, t), color);

                byte f = _flags[i];
                if ((f & TileFlag.CoverLight) != 0)
                    DrawCircle(new Vector2(x * t + t * 0.5f, y * t + t * 0.5f), t * 0.32f, CraterColor);
                if ((f & TileFlag.TrenchLine) != 0)
                    DrawRect(new Rect2(x * t + 2, y * t + 2, t - 4, t - 4), TrenchColor);
                if ((f & TileFlag.Wire) != 0)
                {
                    DrawLine(new Vector2(x * t + 2, y * t + 2), new Vector2(x * t + t - 2, y * t + t - 2), WireColor, 1.5f);
                    DrawLine(new Vector2(x * t + t - 2, y * t + 2), new Vector2(x * t + 2, y * t + t - 2), WireColor, 1.5f);
                }
            }
        }
    }

    /// <summary>
    /// One draw pass for every bar and icon on screen. Per-unit Control nodes are the classic
    /// Godot HUD performance trap (M6 pitfall 3) and are banned here.
    /// </summary>
    private void DrawStatusBars(RenderSnapshot snap)
    {
        float alpha = Runner.RenderAlpha;

        for (int i = 0; i < snap.Count; i++)
        {
            ref RenderEntity e = ref snap.Entities[i];
            if (!e.VisibleToLocal || e.Garrisoned) continue;
            if (e.Kind == (byte)EntityKind.Projectile || e.Kind == (byte)EntityKind.GasCloud) continue;

            bool selected = Selected.Contains(e.Slot);
            bool damaged = e.HpFrac < 0.999f;
            bool suppressed = e.SuppState != 0;
            if (!selected && !damaged && !suppressed) continue;

            Vector2 pos = SimRunner.Interpolated(e, alpha);
            float width = Mathf.Max(14f, e.Radius * 2.2f);
            float top = pos.Y - e.Radius - 9f;

            // Health bar.
            DrawRect(new Rect2(pos.X - width * 0.5f, top, width, 3f), new Color(0.1f, 0.1f, 0.1f, 0.8f));
            Color hpColor = e.HpFrac > 0.5f ? new Color(0.3f, 0.8f, 0.3f)
                          : (e.HpFrac > 0.25f ? new Color(0.9f, 0.8f, 0.2f) : new Color(0.9f, 0.25f, 0.2f));
            DrawRect(new Rect2(pos.X - width * 0.5f, top, width * e.HpFrac, 3f), hpColor);

            // Construction progress replaces the health bar on a foundation.
            if (!e.Complete)
                DrawRect(new Rect2(pos.X - width * 0.5f, top - 5f, width * e.BuildFrac, 3f), new Color(0.6f, 0.7f, 0.9f));

            // Suppression chevron: yellow at Suppressed, red at Pinned (DESIGN 14).
            if (suppressed)
            {
                Color chevron = e.SuppState == 2 ? new Color(0.95f, 0.25f, 0.2f) : new Color(0.95f, 0.85f, 0.25f);
                Vector2 c = new Vector2(pos.X, top - 4f);
                Vector2[] tri = { new Vector2(c.X - 4f, c.Y - 3f), new Vector2(c.X + 4f, c.Y - 3f), new Vector2(c.X, c.Y + 3f) };
                DrawColoredPolygon(tri, chevron);
            }

            // Dug in reads as a small bracket under the unit.
            if (e.DigState == (byte)DigState.DugIn)
                DrawLine(new Vector2(pos.X - 5f, pos.Y + e.Radius + 2f),
                         new Vector2(pos.X + 5f, pos.Y + e.Radius + 2f), new Color(0.7f, 0.6f, 0.4f), 2f);
        }
    }

    private void DrawFog(RenderSnapshot snap, int minX, int minY, int maxX, int maxY)
    {
        float t = FixConvert.TILE_PX;
        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                if (snap.IsTileVisible(x, y)) continue;
                Color shade = snap.IsTileExplored(x, y) ? FogExplored : FogUnexplored;
                DrawRect(new Rect2(x * t, y * t, t, t), shade);
            }
        }
    }

    private void DrawDragBox()
    {
        if (!DragBox.HasValue) return;
        Rect2 box = DragBox.Value.Abs();
        DrawRect(box, new Color(0.4f, 0.9f, 0.5f, 0.12f));
        DrawRect(box, new Color(0.4f, 0.9f, 0.5f, 0.9f), false, 1.5f);
    }
}

/// <summary>
/// The placeholder unit layer: flat shapes tinted by player colour, one silhouette per role.
/// The readability rehearsal from M6-T3 — infantry dot, MG wedge, gun cross, tank block.
/// </summary>
public sealed class ShapeUnitLayer : IUnitLayerRenderer
{
    public void DrawUnits(CanvasItem canvas, RenderSnapshot snapshot, GameData data, float alpha,
                          HashSet<int> selectedSlots, int localPlayer)
    {
        // Buildings first so units read on top of them.
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < snapshot.Count; i++)
            {
                ref RenderEntity e = ref snapshot.Entities[i];
                if (e.Garrisoned) continue;
                if (!e.VisibleToLocal) continue;

                bool isBuilding = e.Kind == (byte)EntityKind.Building || e.Kind == (byte)EntityKind.ResourceNode;
                if (pass == 0 != isBuilding) continue;

                Vector2 pos = SimRunner.Interpolated(e, alpha);
                Color color = FixConvert.ColorFor(e.PlayerId);

                switch ((EntityKind)e.Kind)
                {
                    case EntityKind.Projectile:
                        canvas.DrawCircle(pos, 2.0f, new Color(0.95f, 0.9f, 0.6f));
                        break;

                    case EntityKind.GasCloud:
                        canvas.DrawCircle(pos, FixConvert.TILE_PX * 2.5f, new Color(0.6f, 0.75f, 0.35f, 0.25f));
                        break;

                    case EntityKind.ResourceNode:
                        DrawNode(canvas, e, pos);
                        break;

                    case EntityKind.Building:
                        DrawBuilding(canvas, e, pos, color, selectedSlots);
                        break;

                    default:
                        DrawUnit(canvas, e, pos, color, selectedSlots);
                        break;
                }
            }
        }
    }

    private static void DrawNode(CanvasItem canvas, in RenderEntity e, Vector2 pos)
    {
        Color color = (UnitRole)e.Role == UnitRole.None ? new Color(0.45f, 0.4f, 0.3f) : new Color(0.5f, 0.45f, 0.3f);
        canvas.DrawCircle(pos, Mathf.Max(4f, e.Radius), color);
    }

    private static void DrawBuilding(CanvasItem canvas, in RenderEntity e, Vector2 pos, Color color,
                                     HashSet<int> selectedSlots)
    {
        float w = Mathf.Max(1, e.FootW) * FixConvert.TILE_PX;
        float h = Mathf.Max(1, e.FootH) * FixConvert.TILE_PX;
        Rect2 rect = new Rect2(pos.X - w * 0.5f, pos.Y - h * 0.5f, w, h);

        Color body = e.Complete ? color : new Color(color.R * 0.5f, color.G * 0.5f, color.B * 0.5f, 0.7f);
        canvas.DrawRect(rect, body);
        canvas.DrawRect(rect, new Color(0.05f, 0.05f, 0.05f, 0.8f), false, 1.5f);

        if (selectedSlots.Contains(e.Slot))
            canvas.DrawRect(rect.Grow(3f), new Color(0.4f, 0.95f, 0.5f), false, 2f);

        // Garrison pips: a manned trench is a completely different thing from an empty one.
        for (int g = 0; g < e.GarrisonCount && g < 8; g++)
            canvas.DrawCircle(new Vector2(rect.Position.X + 4f + g * 5f, rect.End.Y - 4f), 2f, new Color(0.95f, 0.95f, 0.9f));
    }

    private static void DrawUnit(CanvasItem canvas, in RenderEntity e, Vector2 pos, Color color,
                                 HashSet<int> selectedSlots)
    {
        float r = Mathf.Max(4f, e.Radius);
        Vector2 facing = e.Facing.LengthSquared() > 0.0001f ? e.Facing.Normalized() : Vector2.Right;
        Vector2 side = new Vector2(-facing.Y, facing.X);

        switch ((UnitRole)e.Role)
        {
            case UnitRole.MachineGun:
            {
                // A wedge that points where the arc points: the single most important read on screen.
                Vector2[] wedge =
                {
                    pos + facing * r * 1.8f,
                    pos - facing * r * 0.6f + side * r,
                    pos - facing * r * 0.6f - side * r,
                };
                canvas.DrawColoredPolygon(wedge, color);
                if (e.DeployState == (byte)DeployState.Deployed)
                    canvas.DrawArcCone(pos, facing, r * 8f, color);
                break;
            }

            case UnitRole.Artillery:
            case UnitRole.Mortar:
            case UnitRole.RailwayGun:
                canvas.DrawRect(new Rect2(pos.X - r, pos.Y - r * 0.5f, r * 2f, r), color);
                canvas.DrawLine(pos, pos + facing * r * 2.2f, color, 2.5f);
                break;

            case UnitRole.Tank:
            case UnitRole.ArmoredCar:
                canvas.DrawRect(new Rect2(pos.X - r, pos.Y - r * 0.8f, r * 2f, r * 1.6f), color);
                canvas.DrawLine(pos, pos + facing * r * 1.9f, new Color(0.15f, 0.15f, 0.15f), 2f);
                break;

            case UnitRole.Cavalry:
                canvas.DrawRect(new Rect2(pos.X - r * 1.1f, pos.Y - r * 0.6f, r * 2.2f, r * 1.2f), color);
                break;

            case UnitRole.Laborer:
            case UnitRole.Engineer:
                canvas.DrawCircle(pos, r * 0.8f, new Color(color.R * 0.8f + 0.2f, color.G * 0.8f + 0.2f, color.B * 0.8f + 0.2f));
                break;

            case UnitRole.Officer:
                canvas.DrawCircle(pos, r, color);
                canvas.DrawCircle(pos, r * 0.45f, new Color(1f, 1f, 1f, 0.9f));
                break;

            case UnitRole.Medic:
                canvas.DrawCircle(pos, r, color);
                // White armband and a GREEN cross. The Red Cross emblem is protected under the
                // Geneva Conventions and appears NOWHERE in this game (DESIGN 15, hard rule).
                canvas.DrawLine(pos + new Vector2(-3, 0), pos + new Vector2(3, 0), new Color(0.3f, 0.85f, 0.4f), 2f);
                canvas.DrawLine(pos + new Vector2(0, -3), pos + new Vector2(0, 3), new Color(0.3f, 0.85f, 0.4f), 2f);
                break;

            default:
                canvas.DrawCircle(pos, r, color);
                canvas.DrawLine(pos, pos + facing * r * 1.4f, new Color(0.1f, 0.1f, 0.1f, 0.8f), 1.5f);
                break;
        }

        if (selectedSlots.Contains(e.Slot))
            canvas.DrawArc(pos, r + 3f, 0f, Mathf.Tau, 16, new Color(0.4f, 0.95f, 0.5f), 1.5f);
    }
}

/// <summary>Small drawing helpers kept out of the main renderer for readability.</summary>
public static class CanvasExtensions
{
    /// <summary>Draws a 120 degree firing cone so the player can read an MG's arc at a glance.</summary>
    public static void DrawArcCone(this CanvasItem canvas, Vector2 origin, Vector2 facing, float length, Color color)
    {
        float baseAngle = Mathf.Atan2(facing.Y, facing.X);
        float half = Mathf.Pi / 3.0f;                    // 60 degrees either side == a 120 degree cone
        Color fill = new Color(color.R, color.G, color.B, 0.12f);

        const int segments = 10;
        Vector2[] fan = new Vector2[segments + 2];
        fan[0] = origin;
        for (int i = 0; i <= segments; i++)
        {
            float a = baseAngle - half + (half * 2f) * i / segments;
            fan[i + 1] = origin + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * length;
        }
        canvas.DrawColoredPolygon(fan, fill);
    }
}
