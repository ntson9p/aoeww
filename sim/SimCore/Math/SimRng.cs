namespace Entrenched.Sim;

/// <summary>
/// PCG32 — the ONLY source of randomness in the simulation.
///
/// A mutable struct on purpose: instances live inside <see cref="SimState"/> and are
/// serialized by value, so a save restores the exact stream position. Systems take
/// <c>ref state.Rng</c>. Presentation-side visual jitter uses its own generator in
/// <c>game/</c> and must never touch this one.
///
/// The algorithm is pinned forever by a test: changing it invalidates every replay.
/// </summary>
public struct SimRng
{
    public ulong State;
    public ulong Inc;

    private const ulong MULT = 6364136223846793005UL;

    /// <param name="seed">Match seed (or a derived per-subsystem seed).</param>
    /// <param name="seq">Stream selector. Different subsystems use different streams so that
    /// adding a call in one place cannot shift another system's sequence.</param>
    public SimRng(ulong seed, ulong seq = 1)
    {
        State = 0;
        Inc = (seq << 1) | 1UL;
        NextUInt();
        State += seed;
        NextUInt();
    }

    public uint NextUInt()
    {
        ulong old = State;
        State = old * MULT + Inc;
        uint xs = (uint)(((old >> 18) ^ old) >> 27);
        int rot = (int)(old >> 59);
        return (xs >> rot) | (xs << ((-rot) & 31));
    }

    /// <summary>Uniform in [0, maxExclusive). Lemire-style multiply-shift: no modulo bias loop, no division.</summary>
    public int NextInt(int maxExclusive)
    {
        if (maxExclusive <= 1) return 0;
        return (int)(((ulong)NextUInt() * (uint)maxExclusive) >> 32);
    }

    /// <summary>Uniform in [minInclusive, maxExclusive).</summary>
    public int NextRange(int minInclusive, int maxExclusive)
    {
        if (maxExclusive <= minInclusive) return minInclusive;
        return minInclusive + NextInt(maxExclusive - minInclusive);
    }

    /// <summary>True with probability percent/100.</summary>
    public bool NextChance(int percent)
    {
        if (percent <= 0) return false;
        if (percent >= 100) return true;
        return NextInt(100) < percent;
    }

    /// <summary>[0,1) with 32 fraction bits.</summary>
    public Fix64 NextFix01() => Fix64.FromRaw(NextUInt());

    /// <summary>Uniform-ish point in the unit disc via bounded rejection (deterministic call count cap).</summary>
    public FixVec2 NextInUnitDisc()
    {
        for (int i = 0; i < 8; i++)
        {
            FixVec2 v = new FixVec2(NextFix01() * 2 - Fix64.One, NextFix01() * 2 - Fix64.One);
            if (v.LengthSquared <= Fix64.One) return v;
        }
        return FixVec2.Zero;
    }

    /// <summary>
    /// Fisher-Yates over an int array. Ordering-sensitive callers must still apply a
    /// total-order comparer afterwards; this exists for scenario scripting and map generation.
    /// </summary>
    public void Shuffle(int[] items, int count)
    {
        for (int i = count - 1; i > 0; i--)
        {
            int j = NextInt(i + 1);
            int t = items[i]; items[i] = items[j]; items[j] = t;
        }
    }
}
