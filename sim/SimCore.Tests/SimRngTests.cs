using System;
using System.Text;
using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// The RNG algorithm is pinned FOREVER: changing it invalidates every replay ever recorded.
/// The pinned sequence file is the tripwire.
/// </summary>
[Trait("kind", "unit")]
public class SimRngTests
{
    public const string PinFile = "rng_pcg32.txt";

    [Fact]
    public void PinnedSequence_NeverChanges()
    {
        SimRng rng = new SimRng(42);
        uint[] observed = new uint[8];
        for (int i = 0; i < observed.Length; i++) observed[i] = rng.NextUInt();

        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < observed.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(observed[i].ToString("X8", System.Globalization.CultureInfo.InvariantCulture));
        }
        string actual = sb.ToString();

        string? pinned = Pins.Read(PinFile);
        if (pinned == null)
        {
            Pins.WarnPending(PinFile, actual);
            return;
        }
        Assert.Equal(pinned, actual);
    }

    [Fact]
    public void SameSeed_SameSequence_DifferentStreams_Differ()
    {
        SimRng a = new SimRng(7, 1);
        SimRng b = new SimRng(7, 1);
        SimRng c = new SimRng(7, 2);

        bool anyDifference = false;
        for (int i = 0; i < 32; i++)
        {
            uint va = a.NextUInt();
            uint vb = b.NextUInt();
            uint vc = c.NextUInt();
            Assert.Equal(va, vb);
            if (va != vc) anyDifference = true;
        }
        Assert.True(anyDifference, "different stream selectors must produce different sequences");
    }

    [Fact]
    public void NextInt_StaysInRange()
    {
        SimRng rng = new SimRng(99);
        for (int i = 0; i < 2000; i++)
        {
            int v = rng.NextInt(7);
            Assert.InRange(v, 0, 6);
        }
        Assert.Equal(0, new SimRng(1).NextInt(1));
        Assert.Equal(0, new SimRng(1).NextInt(0));
        Assert.Equal(0, new SimRng(1).NextInt(-5));
    }

    [Fact]
    public void NextFix01_IsInUnitInterval()
    {
        SimRng rng = new SimRng(3);
        for (int i = 0; i < 1000; i++)
        {
            Fix64 v = rng.NextFix01();
            Assert.True(v >= Fix64.Zero);
            Assert.True(v < Fix64.One);
        }
    }

    [Fact]
    public void NextInUnitDisc_IsBoundedAndTerminates()
    {
        SimRng rng = new SimRng(5);
        for (int i = 0; i < 500; i++)
        {
            FixVec2 v = rng.NextInUnitDisc();
            Assert.True(v.LengthSquared <= Fix64.One);
        }
    }

    [Fact]
    public void SerializationRoundTrip_PreservesStreamPosition()
    {
        SimRng rng = new SimRng(1234, 5);
        for (int i = 0; i < 17; i++) rng.NextUInt();

        ulong state = rng.State;
        ulong inc = rng.Inc;

        SimRng restored = default;
        restored.State = state;
        restored.Inc = inc;

        for (int i = 0; i < 16; i++) Assert.Equal(rng.NextUInt(), restored.NextUInt());
    }

    [Fact]
    public void Chance_IsMonotonicAtTheEdges()
    {
        SimRng rng = new SimRng(11);
        Assert.False(rng.NextChance(0));
        Assert.True(rng.NextChance(100));
        Assert.True(rng.NextChance(500));
    }
}
