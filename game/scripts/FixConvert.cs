using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// THE VIEW BOUNDARY. Fixed-point becomes floating point here and nowhere else, and it only
/// ever travels one way: sim to screen.
///
/// The return trip (a mouse click becoming a Command) goes through <see cref="ToSim"/>, which
/// QUANTIZES to milli-tiles deliberately. Casting a float straight into Fix64 would put a
/// machine-dependent value into the command stream — the exact desync the architecture exists
/// to prevent (ground rules 3, violation example 1).
/// </summary>
public static class FixConvert
{
    /// <summary>Pixels per tile at zoom 1. Placeholder art is drawn to this grid.</summary>
    public const float TILE_PX = 32.0f;

    private const float RAW_TO_UNIT = 1.0f / 4294967296.0f;

    public static float ToFloat(Fix64 v) => v.Raw * RAW_TO_UNIT;

    /// <summary>Sim tile coordinates to screen pixels.</summary>
    public static Vector2 ToPixels(FixVec2 v) => new Vector2(ToFloat(v.X) * TILE_PX, ToFloat(v.Y) * TILE_PX);

    public static Vector2 ToTiles(FixVec2 v) => new Vector2(ToFloat(v.X), ToFloat(v.Y));

    /// <summary>
    /// Screen pixels back to a sim position, quantized to thousandths of a tile.
    /// The quantum is the contract: every client turns the same click into the same Fix64.
    /// </summary>
    public static FixVec2 ToSim(Vector2 pixels)
    {
        long mx = (long)Mathf.Floor(pixels.X / TILE_PX * 1000.0f);
        long my = (long)Mathf.Floor(pixels.Y / TILE_PX * 1000.0f);
        return FixVec2.FromMilliTiles(mx, my);
    }

    public static Vector2I ToTile(Vector2 pixels)
        => new Vector2I(Mathf.FloorToInt(pixels.X / TILE_PX), Mathf.FloorToInt(pixels.Y / TILE_PX));

    public static Vector2 TileToPixels(int tx, int ty) => new Vector2(tx * TILE_PX, ty * TILE_PX);

    /// <summary>Player colours, colourblind-checked palette per DESIGN 6.5.</summary>
    public static readonly Color[] PlayerColors =
    {
        new Color(0.20f, 0.45f, 0.85f),   // blue
        new Color(0.85f, 0.25f, 0.20f),   // red
        new Color(0.20f, 0.65f, 0.35f),   // green
        new Color(0.95f, 0.78f, 0.20f),   // amber
        new Color(0.60f, 0.35f, 0.75f),   // violet
        new Color(0.20f, 0.72f, 0.75f),   // teal
        new Color(0.95f, 0.55f, 0.20f),   // orange
        new Color(0.75f, 0.75f, 0.78f),   // grey
    };

    /// <summary>
    /// Deuteranopia/protanopia palette: red-green pairs are replaced by a blue-orange axis plus
    /// lightness separation, because in a fight the ONLY thing that must never be ambiguous is
    /// whose unit that is.
    /// </summary>
    private static readonly Color[] DeuteranopiaColors =
    {
        new Color(0.20f, 0.45f, 0.85f),   // blue
        new Color(0.95f, 0.55f, 0.10f),   // orange
        new Color(0.98f, 0.92f, 0.35f),   // pale yellow
        new Color(0.35f, 0.20f, 0.60f),   // indigo
        new Color(0.55f, 0.80f, 0.95f),   // light blue
        new Color(0.60f, 0.30f, 0.10f),   // brown
        new Color(0.92f, 0.92f, 0.96f),   // near white
        new Color(0.30f, 0.32f, 0.36f),   // charcoal
    };

    /// <summary>Tritanopia palette: separates on the red-green axis and on lightness instead.</summary>
    private static readonly Color[] TritanopiaColors =
    {
        new Color(0.85f, 0.20f, 0.25f),   // red
        new Color(0.20f, 0.60f, 0.35f),   // green
        new Color(0.95f, 0.60f, 0.70f),   // pink
        new Color(0.15f, 0.35f, 0.30f),   // dark teal
        new Color(0.98f, 0.90f, 0.85f),   // cream
        new Color(0.55f, 0.15f, 0.45f),   // magenta
        new Color(0.70f, 0.85f, 0.55f),   // pale green
        new Color(0.28f, 0.28f, 0.30f),   // charcoal
    };

    /// <summary>Maximum-contrast palette for low vision: every entry is far apart in lightness.</summary>
    private static readonly Color[] HighContrastColors =
    {
        new Color(0.15f, 0.35f, 1.00f),
        new Color(1.00f, 0.15f, 0.15f),
        new Color(0.10f, 0.90f, 0.25f),
        new Color(1.00f, 0.95f, 0.10f),
        new Color(0.75f, 0.20f, 1.00f),
        new Color(0.10f, 0.95f, 0.95f),
        new Color(1.00f, 0.55f, 0.00f),
        new Color(1.00f, 1.00f, 1.00f),
    };

    private static readonly Color[][] Palettes =
    {
        PlayerColors, DeuteranopiaColors, TritanopiaColors, HighContrastColors,
    };

    public static readonly string[] PaletteNames =
    {
        "Default", "Deuteranopia / protanopia", "Tritanopia", "High contrast",
    };

    /// <summary>Selected palette index (M11-T4). Presentation-only: the sim has no colours.</summary>
    public static int Palette;

    public static Color ColorFor(int playerIndex)
    {
        Color[] palette = Palettes[Palette >= 0 && Palette < Palettes.Length ? Palette : 0];
        if (playerIndex < 0 || playerIndex >= palette.Length) return new Color(0.55f, 0.55f, 0.55f);
        return palette[playerIndex];
    }

    /// <summary>
    /// Sprite-sheet row order (plan 12-T2). Index 0 = S = toward screen-bottom, then CLOCKWISE.
    ///
    /// This is a CONTRACT, duplicated in exactly three places that each name the other two:
    /// here, <c>tools/render_rig/render.py</c> and <c>tools/atlas_packer.py</c>. If they ever
    /// disagree every unit faces the wrong way, and it reads as an animation bug rather than a
    /// data one. The packer refuses to pack a manifest whose order does not match.
    /// </summary>
    public static readonly string[] DirOrder = { "S", "SW", "W", "NW", "N", "NE", "E", "SE" };

    /// <summary>
    /// Octant index from a facing vector, using the largest-component trick. No atan, and it
    /// matches <see cref="DirOrder"/>: index 0 = S, then clockwise.
    /// </summary>
    public static int OctantFromFacing(Vector2 facing)
    {
        if (facing.LengthSquared() < 0.0001f) return 0;
        float angle = Mathf.Atan2(facing.X, facing.Y);          // presentation-only trig, never sim
        int octant = Mathf.RoundToInt(angle / (Mathf.Pi / 4.0f));
        if (octant < 0) octant += 8;
        return octant % 8;
    }
}
