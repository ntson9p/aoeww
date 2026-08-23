namespace Entrenched.Sim;

/// <summary>
/// Fog of war (M3-T2). Per-player <c>Visible</c> and <c>Explored</c> bitsets, refreshed on a
/// staggered 4-tick cadence.
///
/// The 0-4 tick staleness is deliberate and AoE2-like; combat targeting tolerates it by design.
/// The renderer NEVER computes its own visibility — it masks using these bitsets, full stop.
/// </summary>
public static class VisionSystem
{
    /// <summary>Offsets within each integer radius, generated in a fixed scan order (y then x).</summary>
    private static readonly int[][] _offsetsX;
    private static readonly int[][] _offsetsY;

    static VisionSystem()
    {
        int max = SimConstants.MAX_LOS_RADIUS;
        _offsetsX = new int[max + 1][];
        _offsetsY = new int[max + 1][];
        for (int r = 0; r <= max; r++)
        {
            int rr = r * r;
            int count = 0;
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                    if (dx * dx + dy * dy <= rr) count++;

            int[] xs = new int[count];
            int[] ys = new int[count];
            int i = 0;
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (dx * dx + dy * dy > rr) continue;
                    xs[i] = dx; ys[i] = dy; i++;
                }
            }
            _offsetsX[r] = xs;
            _offsetsY[r] = ys;
        }
    }

    public static void Run(SimState s, GameData d)
    {
        int playerCount = s.Config.PlayerCount;
        if (playerCount <= 0) return;

        for (int p = 0; p < playerCount; p++)
        {
            if (s.Tick % SimConstants.VISION_PERIOD != p % SimConstants.VISION_PERIOD) continue;
            StampPlayer(s, d, p);
        }
    }

    /// <summary>Full recompute for one player. Also used at match start so nobody starts blind for 4 ticks.</summary>
    public static void StampPlayer(SimState s, GameData d, int playerIndex)
    {
        Player player = s.Players[playerIndex];

        if (s.Config.RevealMap)
        {
            player.RevealAll();
            return;
        }

        for (int i = 0; i < player.Visible.Length; i++) player.Visible[i] = 0;

        MapGrid map = s.Map;
        for (int slot = 0; slot < s.Entities.Count; slot++)
        {
            Entity? e = s.Entities[slot];
            if (e == null || !e.IsAlive) continue;
            if (e.PlayerId != playerIndex) continue;
            if (e.Projectile != null || e.Gas != null) continue;

            int cx = e.Pos.TileX;
            int cy = e.Pos.TileY;
            if (cx < 0 || cy < 0 || cx >= map.W || cy >= map.H) continue;

            int r = EffStats.Los(s, d, e);

            // Cheap elevation bonus, evaluated from the observer's own tile only (M3-T2).
            sbyte myElev = map.Elevation[cy * map.W + cx];
            if (myElev >= SimConstants.ELEVATION_LOS_BONUS_DELTA) r += 1;
            if (r > SimConstants.MAX_LOS_RADIUS) r = SimConstants.MAX_LOS_RADIUS;
            if (r < 0) r = 0;

            int[] xs = _offsetsX[r];
            int[] ys = _offsetsY[r];
            for (int i = 0; i < xs.Length; i++)
            {
                int tx = cx + xs[i];
                int ty = cy + ys[i];
                if (tx < 0 || ty < 0 || tx >= map.W || ty >= map.H) continue;
                player.SetVisible(ty * map.W + tx);
            }
        }
    }

    /// <summary>Reveals a circle for a scenario trigger or a Recon Flight. Explored only, unless forced visible.</summary>
    public static void Reveal(SimState s, int playerIndex, int tileX, int tileY, int radius, bool alsoVisible)
    {
        if (playerIndex < 0 || playerIndex >= s.Players.Length) return;
        if (radius < 0) radius = 0;
        if (radius > SimConstants.MAX_LOS_RADIUS) radius = SimConstants.MAX_LOS_RADIUS;
        Player p = s.Players[playerIndex];
        MapGrid map = s.Map;
        int[] xs = _offsetsX[radius];
        int[] ys = _offsetsY[radius];
        for (int i = 0; i < xs.Length; i++)
        {
            int tx = tileX + xs[i];
            int ty = tileY + ys[i];
            if (tx < 0 || ty < 0 || tx >= map.W || ty >= map.H) continue;
            int index = ty * map.W + tx;
            if (alsoVisible) p.SetVisible(index);
            else
            {
                int wi = index >> 6;
                if (wi >= 0 && wi < p.Explored.Length) p.Explored[wi] |= 1UL << (index & 63);
            }
        }
    }

    /// <summary>Is the tile under this entity visible to the given player right now?</summary>
    public static bool IsEntityVisibleTo(SimState s, Entity e, int playerIndex)
    {
        if (playerIndex < 0 || playerIndex >= s.Players.Length) return false;
        if (e.PlayerId == playerIndex) return true;
        MapGrid map = s.Map;
        int tx = e.Pos.TileX;
        int ty = e.Pos.TileY;
        if (tx < 0 || ty < 0 || tx >= map.W || ty >= map.H) return false;
        return s.Players[playerIndex].IsVisible(ty * map.W + tx);
    }
}
