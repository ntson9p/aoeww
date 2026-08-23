using System;

namespace Entrenched.Sim;

/// <summary>
/// A 2D vector in tile space, built from <see cref="Fix64"/>.
///
/// ANGLE-FREE RULE (ground rules 3.3): the sim has no trigonometry and no stored angles.
/// A facing is a normalized vector; "is the target inside this 120 degree cone" is
/// <c>facing.Dot(to) &gt; to.Length * cosHalfAngle</c> with the cosine precomputed as a constant.
/// "Turn toward" is a lerp of the facing vector followed by renormalization.
/// </summary>
public readonly struct FixVec2 : IEquatable<FixVec2>
{
    public readonly Fix64 X;
    public readonly Fix64 Y;

    public FixVec2(Fix64 x, Fix64 y) { X = x; Y = y; }

    public static readonly FixVec2 Zero = new(Fix64.Zero, Fix64.Zero);
    public static readonly FixVec2 UnitX = new(Fix64.One, Fix64.Zero);
    public static readonly FixVec2 UnitY = new(Fix64.Zero, Fix64.One);

    /// <summary>Integer tile corner (x, y).</summary>
    public static FixVec2 FromInts(int x, int y) => new(Fix64.FromInt(x), Fix64.FromInt(y));

    /// <summary>Center of tile (tx, ty) — the canonical position for anything placed on the grid.</summary>
    public static FixVec2 TileCenter(int tx, int ty)
        => new(Fix64.FromInt(tx) + Fix64.Half, Fix64.FromInt(ty) + Fix64.Half);

    /// <summary>The presentation input boundary: thousandths of a tile, quantized deliberately.</summary>
    public static FixVec2 FromMilliTiles(long mx, long my) => new(Fix64.FromMilli(mx), Fix64.FromMilli(my));

    public static FixVec2 operator +(FixVec2 a, FixVec2 b) => new(a.X + b.X, a.Y + b.Y);
    public static FixVec2 operator -(FixVec2 a, FixVec2 b) => new(a.X - b.X, a.Y - b.Y);
    public static FixVec2 operator -(FixVec2 a) => new(-a.X, -a.Y);
    public static FixVec2 operator *(FixVec2 a, Fix64 s) => new(a.X * s, a.Y * s);
    public static FixVec2 operator *(Fix64 s, FixVec2 a) => new(a.X * s, a.Y * s);
    public static FixVec2 operator *(FixVec2 a, int s) => new(a.X * s, a.Y * s);
    public static FixVec2 operator /(FixVec2 a, Fix64 s) => s.Raw == 0 ? Zero : new(a.X / s, a.Y / s);

    public static bool operator ==(FixVec2 a, FixVec2 b) => a.X.Raw == b.X.Raw && a.Y.Raw == b.Y.Raw;
    public static bool operator !=(FixVec2 a, FixVec2 b) => a.X.Raw != b.X.Raw || a.Y.Raw != b.Y.Raw;

    public bool Equals(FixVec2 other) => X.Raw == other.X.Raw && Y.Raw == other.Y.Raw;
    public override bool Equals(object? obj) => obj is FixVec2 v && Equals(v);
    public override int GetHashCode() => (X.Raw ^ (Y.Raw << 1)).GetHashCode(); // SIM-SAFE: value hash only; never persisted, never used for ordering

    public Fix64 Dot(FixVec2 o) => X * o.X + Y * o.Y;

    /// <summary>Sign tells which side of this vector the other one is on. No angles, ever.</summary>
    public Fix64 Cross(FixVec2 o) => X * o.Y - Y * o.X;

    public Fix64 LengthSquared => X * X + Y * Y;
    public Fix64 Length => Fix64.Sqrt(X * X + Y * Y);

    /// <summary>Cheap ordering metric where exactness beats shape (LoS culling, bucket ranges).</summary>
    public Fix64 ManhattanLength => Fix64.Abs(X) + Fix64.Abs(Y);

    public FixVec2 NormalizedOrZero()
    {
        Fix64 len = Length;
        return len.Raw == 0 ? Zero : new FixVec2(X / len, Y / len);
    }

    /// <summary>Normalize, falling back to a fixed axis so a facing is never zero after spawn.</summary>
    public FixVec2 NormalizedOr(FixVec2 fallback)
    {
        Fix64 len = Length;
        return len.Raw == 0 ? fallback : new FixVec2(X / len, Y / len);
    }

    /// <summary>Rotate 90 degrees counter-clockwise. Used for formation bases and trench facings.</summary>
    public FixVec2 PerpCcw() => new(-Y, X);

    public FixVec2 PerpCw() => new(Y, -X);

    public static Fix64 DistanceSquared(FixVec2 a, FixVec2 b) => (a - b).LengthSquared;
    public static Fix64 Distance(FixVec2 a, FixVec2 b) => (a - b).Length;

    public static FixVec2 Lerp(FixVec2 a, FixVec2 b, Fix64 t)
        => new(Fix64.Lerp(a.X, b.X, t), Fix64.Lerp(a.Y, b.Y, t));

    /// <summary>Clamp the vector's length to <paramref name="max"/> without changing its direction.</summary>
    public FixVec2 ClampLength(Fix64 max)
    {
        Fix64 lenSq = LengthSquared;
        if (lenSq <= max * max) return this;
        Fix64 len = Fix64.Sqrt(lenSq);
        if (len.Raw == 0) return Zero;
        return new FixVec2(X * max / len, Y * max / len);
    }

    public int TileX => X.FloorToInt();
    public int TileY => Y.FloorToInt();

    public override string ToString() => "(" + X.ToString() + ", " + Y.ToString() + ")";
}
