using System;
using System.Globalization;

namespace Entrenched.Sim;

/// <summary>
/// Q32.32 signed fixed-point. Range +-2.1e9, precision 2^-32.
/// World positions are in TILES (One == one tile). Maps are at most 1024 tiles, so headroom is enormous.
///
/// This type is the reason the simulation is portable: every arithmetic result is an exact
/// integer operation, identical on every CPU, OS and JIT. Nothing in the sim may use IEEE-754.
/// </summary>
public readonly struct Fix64 : IEquatable<Fix64>, IComparable<Fix64>
{
    /// <summary>The underlying Q32.32 value. Serialized verbatim; never reinterpret it.</summary>
    public readonly long Raw;

    private Fix64(long raw) { Raw = raw; }

    public const long ONE_RAW = 1L << 32;
    public const int FRACTIONAL_BITS = 32;

    public static readonly Fix64 Zero = new(0);
    public static readonly Fix64 One = new(ONE_RAW);
    public static readonly Fix64 Two = new(ONE_RAW * 2);
    public static readonly Fix64 Half = new(ONE_RAW >> 1);
    public static readonly Fix64 Epsilon = new(1);
    public static readonly Fix64 MaxValue = new(long.MaxValue);
    public static readonly Fix64 MinValue = new(long.MinValue);

    // ------------------------------------------------------------ construction ---

    public static Fix64 FromRaw(long raw) => new(raw);
    public static Fix64 FromInt(int v) => new((long)v << FRACTIONAL_BITS);
    public static Fix64 FromLong(long v) => new(v << FRACTIONAL_BITS);

    /// <summary>Exact rational construction. A zero denominator yields Zero (the sim never throws).</summary>
    public static Fix64 FromRatio(long num, long den)
    {
        if (den == 0) return Zero;
        return new((long)(((Int128)num << FRACTIONAL_BITS) / den));
    }

    /// <summary>Thousandths of a tile: the quantum the presentation layer must use at the input boundary.</summary>
    public static Fix64 FromMilli(long milli) => FromRatio(milli, 1000);

    /// <summary>Per-second rate from data, converted once at load into a per-tick amount.</summary>
    public static Fix64 PerSecondToPerTick(Fix64 perSecond, int ticksPerSecond)
        => ticksPerSecond <= 0 ? Zero : new Fix64(perSecond.Raw / ticksPerSecond);

    // ------------------------------------------------------------- conversion ---

    /// <summary>Arithmetic shift: floors negatives too (-1.5 becomes -2), which is what grid code wants.</summary>
    public int FloorToInt() => (int)(Raw >> FRACTIONAL_BITS);

    public int RoundToInt() => (int)((Raw + (ONE_RAW >> 1)) >> FRACTIONAL_BITS);

    public int CeilToInt() => (int)((Raw + ONE_RAW - 1) >> FRACTIONAL_BITS);

    /// <summary>Fractional part in [0,1).</summary>
    public Fix64 Frac() => new(Raw - ((Raw >> FRACTIONAL_BITS) << FRACTIONAL_BITS));

    /// <summary>Thousandths of a tile: the presentation quantum, and the text-dump unit.</summary>
    public long ToMilli() => (Raw * 1000) >> FRACTIONAL_BITS;

    // -------------------------------------------------------------- arithmetic ---

    public static Fix64 operator +(Fix64 a, Fix64 b) => new(a.Raw + b.Raw);
    public static Fix64 operator -(Fix64 a, Fix64 b) => new(a.Raw - b.Raw);
    public static Fix64 operator -(Fix64 a) => new(-a.Raw);
    public static Fix64 operator *(Fix64 a, Fix64 b) => new((long)(((Int128)a.Raw * b.Raw) >> FRACTIONAL_BITS));
    public static Fix64 operator /(Fix64 a, Fix64 b) => new((long)(((Int128)a.Raw << FRACTIONAL_BITS) / b.Raw));

    public static Fix64 operator *(Fix64 a, int b) => new(a.Raw * b);
    public static Fix64 operator *(int a, Fix64 b) => new(b.Raw * a);
    public static Fix64 operator /(Fix64 a, int b) => new(b == 0 ? 0 : a.Raw / b);

    /// <summary>Division that can never trap. The only division form allowed on data-driven values.</summary>
    public static Fix64 DivSafe(Fix64 a, Fix64 b, Fix64 fallback) => b.Raw == 0 ? fallback : a / b;

    /// <summary>Exact integer-ratio scaling: value * num / den, with no intermediate truncation.</summary>
    public static Fix64 MulDiv(Fix64 a, int num, int den)
    {
        if (den == 0) return Zero;
        return new((long)(((Int128)a.Raw * num) / den));
    }

    // -------------------------------------------------------------- comparison ---

    public static bool operator <(Fix64 a, Fix64 b) => a.Raw < b.Raw;
    public static bool operator >(Fix64 a, Fix64 b) => a.Raw > b.Raw;
    public static bool operator <=(Fix64 a, Fix64 b) => a.Raw <= b.Raw;
    public static bool operator >=(Fix64 a, Fix64 b) => a.Raw >= b.Raw;
    public static bool operator ==(Fix64 a, Fix64 b) => a.Raw == b.Raw;
    public static bool operator !=(Fix64 a, Fix64 b) => a.Raw != b.Raw;

    public bool Equals(Fix64 other) => Raw == other.Raw;
    public override bool Equals(object? obj) => obj is Fix64 f && f.Raw == Raw;
    public override int GetHashCode() => Raw.GetHashCode(); // SIM-SAFE: value hash only; never persisted, never used for ordering
    public int CompareTo(Fix64 other) => Raw.CompareTo(other.Raw);

    // ------------------------------------------------------------------- utils ---

    public static Fix64 Abs(Fix64 a) => new(a.Raw < 0 ? -a.Raw : a.Raw);
    public static Fix64 Min(Fix64 a, Fix64 b) => a.Raw < b.Raw ? a : b;
    public static Fix64 Max(Fix64 a, Fix64 b) => a.Raw > b.Raw ? a : b;
    public static Fix64 Clamp(Fix64 v, Fix64 lo, Fix64 hi) => v.Raw < lo.Raw ? lo : (v.Raw > hi.Raw ? hi : v);
    public static int Sign(Fix64 a) => a.Raw < 0 ? -1 : (a.Raw > 0 ? 1 : 0);

    /// <summary>Exact linear interpolation; t is clamped to [0,1].</summary>
    public static Fix64 Lerp(Fix64 a, Fix64 b, Fix64 t)
    {
        t = Clamp(t, Zero, One);
        return a + (b - a) * t;
    }

    /// <summary>
    /// Bit-by-bit integer square root on the raw value promoted to Q64.64, so the result is Q32.32.
    /// Policy: the root of a negative value is Zero (the sim never throws).
    /// </summary>
    public static Fix64 Sqrt(Fix64 x)
    {
        if (x.Raw <= 0) return Zero;
        UInt128 n = (UInt128)(ulong)x.Raw << FRACTIONAL_BITS;
        UInt128 result = 0;
        UInt128 bit = (UInt128)1 << 126;
        while (bit > n) bit >>= 2;
        while (bit != 0)
        {
            if (n >= result + bit) { n -= result + bit; result = (result >> 1) + bit; }
            else result >>= 1;
            bit >>= 2;
        }
        return new Fix64((long)(ulong)result);
    }

    // -------------------------------------------------------------- text (data) ---

    /// <summary>
    /// Parses decimal strings from data files without ever touching IEEE-754: "12", "-0.5", "0.32".
    /// Data files quote every fixed-point value precisely so that this is the only path that exists.
    /// </summary>
    public static Fix64 Parse(string s)
    {
        Fix64 v;
        if (!TryParse(s, out v)) return Zero;
        return v;
    }

    public static bool TryParse(string? s, out Fix64 value)
    {
        value = Zero;
        if (string.IsNullOrEmpty(s)) return false;

        bool neg = s[0] == '-';
        int start = (neg || s[0] == '+') ? 1 : 0;
        int dot = s.IndexOf('.');
        if (dot >= 0 && dot < start) return false;

        string ipPart = dot < 0 ? s.Substring(start) : s.Substring(start, dot - start);
        long ip = 0;
        if (ipPart.Length > 0 && !long.TryParse(ipPart, NumberStyles.None, CultureInfo.InvariantCulture, out ip))
            return false;

        long raw = ip << FRACTIONAL_BITS;

        if (dot >= 0)
        {
            string frac = s.Substring(dot + 1);
            // 9 decimal digits is already finer than Q32 can represent; anything beyond is noise.
            if (frac.Length > 9) frac = frac.Substring(0, 9);
            if (frac.Length > 0)
            {
                long num;
                if (!long.TryParse(frac, NumberStyles.None, CultureInfo.InvariantCulture, out num)) return false;
                long den = 1;
                for (int i = 0; i < frac.Length; i++) den *= 10;
                raw += (long)(((Int128)num << FRACTIONAL_BITS) / den);
            }
        }

        value = new Fix64(neg ? -raw : raw);
        return true;
    }

    /// <summary>Debug and text-dump rendering with 6 decimals. Never used for sim decisions.</summary>
    public override string ToString()
    {
        long r = Raw;
        bool neg = r < 0;
        if (neg) r = -r;
        long ip = r >> FRACTIONAL_BITS;
        ulong fracRaw = (ulong)(r & 0xFFFFFFFFL);
        ulong frac = (fracRaw * 1000000UL) >> FRACTIONAL_BITS;
        string sign = neg ? "-" : "";
        return sign + ip.ToString(CultureInfo.InvariantCulture) + "." + frac.ToString("D6", CultureInfo.InvariantCulture);
    }
}
