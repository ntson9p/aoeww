using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// Exact-raw assertions on the fixed-point type. These are the foundation every other
/// determinism guarantee stands on, so they assert BITS, never approximations.
/// </summary>
[Trait("kind", "unit")]
public class Fix64Tests
{
    [Fact]
    public void ThreeHalves_HasExactRaw()
    {
        Fix64 v = Fix64.FromInt(3) / Fix64.FromInt(2);
        Assert.Equal(0x180000000L, v.Raw);
    }

    [Fact]
    public void One_IsTwoToThe32()
    {
        Assert.Equal(1L << 32, Fix64.One.Raw);
        Assert.Equal(1L << 31, Fix64.Half.Raw);
    }

    [Fact]
    public void Sqrt_OfTwo_MatchesKnownRaw()
    {
        // sqrt(2) * 2^32 == 6074000999.87..., and the algorithm floors.
        Fix64 v = Fix64.Sqrt(Fix64.FromInt(2));
        Assert.InRange(v.Raw, 0x16A09E667L - 1, 0x16A09E667L + 1);
    }

    [Fact]
    public void Sqrt_OfPerfectSquares_IsExact()
    {
        Assert.Equal(Fix64.FromInt(2).Raw, Fix64.Sqrt(Fix64.FromInt(4)).Raw);
        Assert.Equal(Fix64.FromInt(8).Raw, Fix64.Sqrt(Fix64.FromInt(64)).Raw);
        Assert.Equal(Fix64.Zero.Raw, Fix64.Sqrt(Fix64.FromInt(-9)).Raw);
    }

    [Fact]
    public void Parse_MatchesExactRatio()
    {
        Assert.Equal(Fix64.FromRatio(32, 100).Raw, Fix64.Parse("0.32").Raw);
        Assert.Equal(Fix64.FromInt(12).Raw, Fix64.Parse("12").Raw);
        Assert.Equal((-Fix64.Half).Raw, Fix64.Parse("-0.5").Raw);
        Assert.Equal(Fix64.FromRatio(-3, 1).Raw, Fix64.Parse("-3").Raw);
        Assert.Equal(Fix64.FromRatio(125, 100).Raw, Fix64.Parse("1.25").Raw);
    }

    [Fact]
    public void Parse_RejectsGarbage()
    {
        Fix64 v;
        Assert.False(Fix64.TryParse("", out v));
        Assert.False(Fix64.TryParse("abc", out v));
        Assert.False(Fix64.TryParse("1.2.3", out v));
        Assert.False(Fix64.TryParse(null, out v));
    }

    [Fact]
    public void MultiplyHasMapSizedHeadroom()
    {
        // 1024 tiles squared must stay exact: the whole world fits inside Q32.32 with room over.
        Fix64 v = Fix64.FromInt(1024) * Fix64.FromInt(1024);
        Assert.Equal(Fix64.FromInt(1024 * 1024).Raw, v.Raw);
    }

    [Fact]
    public void DivSafe_UsesFallbackOnZero()
    {
        Fix64 fallback = Fix64.FromInt(7);
        Assert.Equal(fallback.Raw, Fix64.DivSafe(Fix64.One, Fix64.Zero, fallback).Raw);
        Assert.Equal(Fix64.Half.Raw, Fix64.DivSafe(Fix64.One, Fix64.Two, fallback).Raw);
    }

    [Fact]
    public void FloorTowardsNegativeInfinity()
    {
        Assert.Equal(-2, Fix64.FromRatio(-3, 2).FloorToInt());
        Assert.Equal(1, Fix64.FromRatio(3, 2).FloorToInt());
        Assert.Equal(-2, Fix64.FromInt(-2).FloorToInt());
        Assert.Equal(2, Fix64.FromRatio(3, 2).CeilToInt());
        Assert.Equal(2, Fix64.FromRatio(3, 2).RoundToInt());
    }

    [Fact]
    public void MulDiv_IsExactAndDoesNotTruncateEarly()
    {
        // 1/3 of one tile, expressed without an intermediate rounding step.
        Fix64 v = Fix64.MulDiv(Fix64.One, 1, 3);
        Assert.Equal(Fix64.FromRatio(1, 3).Raw, v.Raw);
        Assert.Equal(Fix64.Zero.Raw, Fix64.MulDiv(Fix64.One, 1, 0).Raw);
    }

    [Fact]
    public void PerSecondToPerTick_DividesTheRawValue()
    {
        Fix64 perSecond = Fix64.Parse("1.0");
        Fix64 perTick = Fix64.PerSecondToPerTick(perSecond, SimConstants.SIM_TPS);
        Assert.Equal(Fix64.FromRatio(1, SimConstants.SIM_TPS).Raw, perTick.Raw);
    }

    [Fact]
    public void VectorLength_IsExactForPythagoreanTriples()
    {
        FixVec2 v = new FixVec2(Fix64.FromInt(3), Fix64.FromInt(4));
        Assert.Equal(Fix64.FromInt(5).Raw, v.Length.Raw);
        Assert.Equal(Fix64.FromInt(25).Raw, v.LengthSquared.Raw);
    }

    [Fact]
    public void ArcTest_IsAngleFree()
    {
        // "Inside a 120 degree cone" == facing.Dot(to) > |to| * cos(60).
        FixVec2 facing = FixVec2.UnitX;
        FixVec2 straightAhead = new FixVec2(Fix64.FromInt(5), Fix64.Zero);
        FixVec2 offToTheSide = new FixVec2(Fix64.Zero, Fix64.FromInt(5));
        FixVec2 behind = new FixVec2(Fix64.FromInt(-5), Fix64.Zero);

        Assert.True(Targeting.InArc(facing, straightAhead, SimConstants.COS_60));
        Assert.False(Targeting.InArc(facing, offToTheSide, SimConstants.COS_60));
        Assert.False(Targeting.InArc(facing, behind, SimConstants.COS_60));

        // A 240 degree pillbox arc admits the flank but still not the back.
        Assert.True(Targeting.InArc(facing, offToTheSide, SimConstants.COS_120));
        Assert.False(Targeting.InArc(facing, behind, SimConstants.COS_120));
    }

    [Fact]
    public void Normalize_OfZeroIsZeroNotNaN()
    {
        Assert.Equal(FixVec2.Zero, FixVec2.Zero.NormalizedOrZero());
        Assert.Equal(FixVec2.UnitX, FixVec2.Zero.NormalizedOr(FixVec2.UnitX));
    }

    [Fact]
    public void TileCenter_IsHalfATileIn()
    {
        FixVec2 c = FixVec2.TileCenter(10, 20);
        Assert.Equal(Fix64.FromRatio(21, 2).Raw, c.X.Raw);
        Assert.Equal(Fix64.FromRatio(41, 2).Raw, c.Y.Raw);
        Assert.Equal(10, c.TileX);
        Assert.Equal(20, c.TileY);
    }
}
