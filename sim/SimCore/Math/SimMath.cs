namespace Entrenched.Sim;

/// <summary>
/// Integer-only helpers. Exists so that no sim file ever needs <c>System.Math</c>
/// (whose non-integer overloads are the determinism hazard the gate scans for).
/// Every method here is exact integer arithmetic.
/// </summary>
public static class SimMath
{
    public static int Min(int a, int b) => a < b ? a : b;
    public static int Max(int a, int b) => a > b ? a : b;
    public static int Abs(int a) => a < 0 ? -a : a;
    public static int Clamp(int v, int lo, int hi) => v < lo ? lo : (v > hi ? hi : v);
    public static int Sign(int a) => a < 0 ? -1 : (a > 0 ? 1 : 0);

    public static long Min(long a, long b) => a < b ? a : b;
    public static long Max(long a, long b) => a > b ? a : b;
    public static long Abs(long a) => a < 0 ? -a : a;
    public static long Clamp(long v, long lo, long hi) => v < lo ? lo : (v > hi ? hi : v);

    /// <summary>Integer square root of a non-negative value (floor). Used for tile distances.</summary>
    public static int Isqrt(int v)
    {
        if (v <= 0) return 0;
        int x = v;
        int y = (x + 1) / 2;
        while (y < x) { x = y; y = (x + v / x) / 2; }
        return x;
    }

    /// <summary>
    /// Chebyshev-ish octile distance in tenths of a tile: the exact cost metric the
    /// pathfinder uses (straight 10, diagonal 14).
    /// </summary>
    public static int Octile10(int dx, int dy)
    {
        dx = Abs(dx); dy = Abs(dy);
        int lo = Min(dx, dy);
        int hi = Max(dx, dy);
        return 14 * lo + 10 * (hi - lo);
    }
}
