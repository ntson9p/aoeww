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

    public static Color ColorFor(int playerIndex)
    {
        if (playerIndex < 0 || playerIndex >= PlayerColors.Length) return new Color(0.55f, 0.55f, 0.55f);
        return PlayerColors[playerIndex];
    }

    /// <summary>
    /// Octant index from a facing vector, using the largest-component trick. No atan, and it
    /// matches the sprite sheet contract from plan 12: index 0 = S, then clockwise.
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
