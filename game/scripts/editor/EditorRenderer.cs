using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// Draws the scenario DOCUMENT (M9-T2), not a simulation. Same tile size, same player colours
/// and the same immediate-mode approach as <see cref="WorldRenderer"/>, so what the author
/// paints sits at the coordinates the match will use — but with no fog, no interpolation and
/// no sim to keep alive while someone edits terrain.
/// </summary>
public partial class EditorRenderer : Node2D
{
    public EditorDoc Document = null!;
    public Camera2D Camera = null!;

    /// <summary>Tile the mouse is over, for the brush preview.</summary>
    public Vector2I Cursor;
    public int BrushSize = 1;

    /// <summary>Index into the document's entity list, or -1.</summary>
    public int SelectedEntity = -1;

    /// <summary>Index into the document's area list, or -1.</summary>
    public int SelectedArea = -1;

    /// <summary>Area being dragged out in tile coordinates, or null.</summary>
    public Rect2I? PendingArea;

    public bool ShowGrid = true;
    public bool ShowPassability;

    private static readonly Color GrassColor = new Color(0.36f, 0.42f, 0.26f);
    private static readonly Color MudColor = new Color(0.34f, 0.29f, 0.22f);
    private static readonly Color ForestColor = new Color(0.19f, 0.28f, 0.17f);
    private static readonly Color WaterColor = new Color(0.16f, 0.26f, 0.38f);
    private static readonly Color RoadColor = new Color(0.44f, 0.40f, 0.33f);
    private static readonly Color OilColor = new Color(0.14f, 0.13f, 0.16f);
    private static readonly Color OreColor = new Color(0.33f, 0.30f, 0.34f);
    private static readonly Color ChalkColor = new Color(0.56f, 0.55f, 0.48f);
    private static readonly Color CraterColor = new Color(0.28f, 0.24f, 0.19f);
    private static readonly Color WireColor = new Color(0.55f, 0.52f, 0.45f);
    private static readonly Color TrenchColor = new Color(0.24f, 0.21f, 0.16f);
    private static readonly Color BlockedTint = new Color(0.9f, 0.2f, 0.2f, 0.25f);
    private static readonly Color NoBuildTint = new Color(0.9f, 0.7f, 0.2f, 0.18f);
    private static readonly Color GridColor = new Color(0f, 0f, 0f, 0.12f);
    private static readonly Color AreaFill = new Color(0.3f, 0.6f, 0.95f, 0.12f);
    private static readonly Color AreaEdge = new Color(0.4f, 0.7f, 1.0f, 0.8f);
    private static readonly Color AreaEdgeSelected = new Color(1.0f, 0.85f, 0.3f, 0.95f);
    private static readonly Color BrushColor = new Color(1f, 1f, 1f, 0.55f);
    private static readonly Color SelectColor = new Color(0.4f, 0.95f, 0.5f);

    public override void _Process(double delta)
    {
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (Document == null) return;

        int w = Document.Doc.Config.MapWidth;
        int h = Document.Doc.Config.MapHeight;
        float t = FixConvert.TILE_PX;

        Rect2 view = VisibleWorldRect();
        int minX = Mathf.Max(0, Mathf.FloorToInt(view.Position.X / t) - 1);
        int minY = Mathf.Max(0, Mathf.FloorToInt(view.Position.Y / t) - 1);
        int maxX = Mathf.Min(w - 1, Mathf.CeilToInt(view.End.X / t) + 1);
        int maxY = Mathf.Min(h - 1, Mathf.CeilToInt(view.End.Y / t) + 1);

        DrawTiles(minX, minY, maxX, maxY);
        if (ShowGrid) DrawGrid(minX, minY, maxX, maxY);
        DrawAreas();
        DrawEntities();
        DrawBrush();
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

    private void DrawTiles(int minX, int minY, int maxX, int maxY)
    {
        float t = FixConvert.TILE_PX;

        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                Color color = ColorOf((TerrainType)Document.TerrainAt(x, y));

                // Elevation reads as brightness, exactly as in the match view.
                float lift = 1.0f + Document.ElevationAt(x, y) * 0.045f;
                color = new Color(color.R * lift, color.G * lift, color.B * lift);
                DrawRect(new Rect2(x * t, y * t, t, t), color);

                byte f = Document.FlagsAt(x, y);
                if ((f & TileFlag.CoverLight) != 0)
                    DrawCircle(new Vector2(x * t + t * 0.5f, y * t + t * 0.5f), t * 0.32f, CraterColor);
                if ((f & TileFlag.TrenchLine) != 0)
                    DrawRect(new Rect2(x * t + 2, y * t + 2, t - 4, t - 4), TrenchColor);
                if ((f & TileFlag.Wire) != 0)
                {
                    DrawLine(new Vector2(x * t + 2, y * t + 2), new Vector2(x * t + t - 2, y * t + t - 2), WireColor, 1.5f);
                    DrawLine(new Vector2(x * t + t - 2, y * t + 2), new Vector2(x * t + 2, y * t + t - 2), WireColor, 1.5f);
                }

                if (!ShowPassability) continue;
                if ((f & TileFlag.BlockedStatic) != 0 || (TerrainType)Document.TerrainAt(x, y) == TerrainType.Water)
                    DrawRect(new Rect2(x * t, y * t, t, t), BlockedTint);
                else if ((f & TileFlag.NoBuild) != 0)
                    DrawRect(new Rect2(x * t, y * t, t, t), NoBuildTint);
            }
        }
    }

    private static Color ColorOf(TerrainType terrain)
    {
        switch (terrain)
        {
            case TerrainType.Mud: return MudColor;
            case TerrainType.Forest: return ForestColor;
            case TerrainType.Water: return WaterColor;
            case TerrainType.Road: return RoadColor;
            case TerrainType.OilSeep: return OilColor;
            case TerrainType.OreField: return OreColor;
            case TerrainType.Chalk: return ChalkColor;
            default: return GrassColor;
        }
    }

    private void DrawGrid(int minX, int minY, int maxX, int maxY)
    {
        float t = FixConvert.TILE_PX;

        // Below about a third of full zoom the grid is denser than the pixels it draws into.
        if (Camera != null && Camera.Zoom.X < 0.45f) return;

        for (int x = minX; x <= maxX + 1; x++)
            DrawLine(new Vector2(x * t, minY * t), new Vector2(x * t, (maxY + 1) * t), GridColor, 1f);
        for (int y = minY; y <= maxY + 1; y++)
            DrawLine(new Vector2(minX * t, y * t), new Vector2((maxX + 1) * t, y * t), GridColor, 1f);
    }

    private void DrawAreas()
    {
        float t = FixConvert.TILE_PX;

        for (int i = 0; i < Document.Doc.Scenario.Areas.Count; i++)
        {
            ScenarioArea a = Document.Doc.Scenario.Areas[i];
            Rect2 rect = new Rect2(a.MinX * t, a.MinY * t, (a.MaxX - a.MinX + 1) * t, (a.MaxY - a.MinY + 1) * t);
            DrawRect(rect, AreaFill);
            DrawRect(rect, i == SelectedArea ? AreaEdgeSelected : AreaEdge, false, i == SelectedArea ? 2.5f : 1.5f);

            // Corner ticks make a one-tile area findable at low zoom, where a hairline outline
            // disappears entirely.
            DrawRect(new Rect2(rect.Position, new Vector2(t * 0.35f, t * 0.35f)), AreaEdge);
        }

        if (PendingArea.HasValue)
        {
            Rect2I p = PendingArea.Value;
            Rect2 rect = new Rect2(p.Position.X * t, p.Position.Y * t, (p.Size.X + 1) * t, (p.Size.Y + 1) * t);
            DrawRect(rect, AreaFill);
            DrawRect(rect, AreaEdgeSelected, false, 2f);
        }
    }

    private void DrawEntities()
    {
        float t = FixConvert.TILE_PX;
        GameData data = Document.Data;

        for (int i = 0; i < Document.Doc.Entities.Count; i++)
        {
            PlacedEntity e = Document.Doc.Entities[i];
            if (!data.IsValidDef(e.DefId)) continue;

            EntityDef def = data.Def(e.DefId);
            Color color = def.Kind == EntityKind.ResourceNode
                        ? new Color(0.75f, 0.72f, 0.45f)
                        : FixConvert.ColorFor(e.Player);

            Vector2 centre = new Vector2(e.TileX * t + t * 0.5f, e.TileY * t + t * 0.5f);

            if (def.Kind == EntityKind.Building)
            {
                float w = Mathf.Max(1, def.FootprintW) * t;
                float h = Mathf.Max(1, def.FootprintH) * t;
                Rect2 rect = new Rect2(e.TileX * t, e.TileY * t, w, h);
                DrawRect(rect, color);
                DrawRect(rect, new Color(0.05f, 0.05f, 0.05f, 0.8f), false, 1.5f);
                if (i == SelectedEntity) DrawRect(rect.Grow(3f), SelectColor, false, 2f);
            }
            else if (def.Kind == EntityKind.ResourceNode)
            {
                Vector2[] diamond =
                {
                    centre + new Vector2(0, -t * 0.45f),
                    centre + new Vector2(t * 0.45f, 0),
                    centre + new Vector2(0, t * 0.45f),
                    centre + new Vector2(-t * 0.45f, 0),
                };
                DrawColoredPolygon(diamond, color);
                if (i == SelectedEntity) DrawArc(centre, t * 0.6f, 0f, Mathf.Tau, 16, SelectColor, 2f);
            }
            else
            {
                DrawCircle(centre, t * 0.34f, color);
                DrawArc(centre, t * 0.34f, 0f, Mathf.Tau, 12, new Color(0.05f, 0.05f, 0.05f, 0.7f), 1f);

                // Facing tick, so a scripted ambush can be pointed the right way.
                Vector2 facing = FacingVector(e.Facing4);
                DrawLine(centre, centre + facing * t * 0.55f, new Color(0.95f, 0.95f, 0.9f, 0.8f), 1.5f);

                if (i == SelectedEntity) DrawArc(centre, t * 0.55f, 0f, Mathf.Tau, 16, SelectColor, 2f);
            }

            // A tag is what triggers address, so it has to be visible at a glance.
            if (e.Tag != 0)
                DrawRect(new Rect2(centre.X - t * 0.12f, e.TileY * t - t * 0.18f, t * 0.24f, t * 0.16f),
                         new Color(1f, 0.9f, 0.35f));
        }
    }

    private static Vector2 FacingVector(byte facing4)
    {
        switch (facing4 & 3)
        {
            case 0: return new Vector2(1, 0);
            case 1: return new Vector2(0, 1);
            case 2: return new Vector2(-1, 0);
            default: return new Vector2(0, -1);
        }
    }

    private void DrawBrush()
    {
        float t = FixConvert.TILE_PX;
        int brush = Mathf.Clamp(BrushSize, 1, 8);
        int half = brush / 2;
        Rect2 rect = new Rect2((Cursor.X - half) * t, (Cursor.Y - half) * t, brush * t, brush * t);
        DrawRect(rect, BrushColor, false, 1.5f);
    }
}
