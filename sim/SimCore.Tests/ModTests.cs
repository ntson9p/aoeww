using System.Collections.Generic;
using System.IO;
using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// Data modding (M9-T4). A mod mirrors the shape of <c>data/</c> and stacks on top of it: an
/// entry whose id already exists REPLACES that def, a new id ADDS one.
///
/// The property that matters for multiplayer is at the bottom: loading a mod MUST change the
/// data checksum, because that is the handshake gate that stops a modded client from joining a
/// vanilla match and desyncing ten minutes later.
/// </summary>
[Trait("kind", "unit")]
public class ModTests
{
    private static StringDataProvider BaseContent()
    {
        return new StringDataProvider()
            .Add("units.json",
                 "{ \"units\": [ " +
                 "{ \"id\": \"alpha\", \"hp\": 10, \"speed\": \"1.0\" }, " +
                 "{ \"id\": \"beta\",  \"hp\": 20, \"speed\": \"2.0\" } ] }");
    }

    [Fact]
    public void OverlayReplacesByIdAndAddsNewIds()
    {
        StringDataProvider mod = new StringDataProvider()
            .Add("units.json",
                 "{ \"units\": [ " +
                 "{ \"id\": \"alpha\", \"hp\": 99, \"speed\": \"1.0\" }, " +
                 "{ \"id\": \"gamma\", \"hp\": 30, \"speed\": \"3.0\" } ] }");

        DataLoadResult result = DataLoader.Load(BaseContent(), new List<IDataProvider> { mod });
        Assert.True(result.Ok, string.Join("; ", result.Errors));

        GameData data = result.Data!;
        Assert.Equal(3, data.DefCount);                       // alpha, beta, gamma

        Assert.Equal(99, data.Def(data.DefId("alpha")).Hp);   // replaced
        Assert.Equal(20, data.Def(data.DefId("beta")).Hp);    // untouched
        Assert.Equal(30, data.Def(data.DefId("gamma")).Hp);   // added
    }

    [Fact]
    public void LaterOverlaysWin()
    {
        StringDataProvider first = new StringDataProvider()
            .Add("units.json", "{ \"units\": [ { \"id\": \"alpha\", \"hp\": 50 } ] }");
        StringDataProvider second = new StringDataProvider()
            .Add("units.json", "{ \"units\": [ { \"id\": \"alpha\", \"hp\": 77 } ] }");

        DataLoadResult result = DataLoader.Load(BaseContent(),
            new List<IDataProvider> { first, second });

        Assert.True(result.Ok, string.Join("; ", result.Errors));
        Assert.Equal(77, result.Data!.Def(result.Data.DefId("alpha")).Hp);
    }

    [Fact]
    public void DuplicateIdsInsideOneLayerAreStillAnError()
    {
        // Overriding across layers is the feature; two entries with the same id in ONE layer is
        // a content mistake, and staying silent about it would hide typos forever.
        StringDataProvider broken = new StringDataProvider()
            .Add("units.json",
                 "{ \"units\": [ { \"id\": \"alpha\", \"hp\": 1 }, { \"id\": \"alpha\", \"hp\": 2 } ] }");

        DataLoadResult result = DataLoader.Load(broken);
        Assert.NotEmpty(result.Errors);
        Assert.Contains("duplicate", result.Errors[0]);
    }

    [Fact]
    public void ModdingChangesTheChecksumSoTheHandshakeCatchesIt()
    {
        ulong vanilla = DataLoader.Load(BaseContent()).Data!.DataChecksum;

        StringDataProvider mod = new StringDataProvider()
            .Add("units.json", "{ \"units\": [ { \"id\": \"alpha\", \"hp\": 11 } ] }");
        ulong modded = DataLoader.Load(BaseContent(), new List<IDataProvider> { mod }).Data!.DataChecksum;

        Assert.NotEqual(vanilla, modded);
    }

    [Fact]
    public void EmptyOverlayListChangesNothing()
    {
        ulong a = DataLoader.Load(BaseContent()).Data!.DataChecksum;
        ulong b = DataLoader.Load(BaseContent(), new List<IDataProvider>()).Data!.DataChecksum;
        Assert.Equal(a, b);
    }

    [Fact]
    public void ShippedExampleModLoadsOnTopOfRealContent()
    {
        string? dataDir = TestWorld.FindDataDirectory();
        Assert.NotNull(dataDir);

        // The mod lives in the repository, not beside the test binaries, so look it up from the
        // solution root rather than relative to whichever data/ copy was found.
        string? repo = TestWorld.FindRepoRoot();
        Assert.NotNull(repo);

        string modDir = Path.Combine(repo!, "mods", "example_balance");
        Assert.True(Directory.Exists(modDir), "the worked example mod is missing: " + modDir);

        DataLoadResult vanilla = DataLoader.Load(new FileDataProvider(dataDir!));
        Assert.True(vanilla.Ok, string.Join("; ", vanilla.Errors));

        DataLoadResult modded = DataLoader.Load(new FileDataProvider(dataDir!),
            new List<IDataProvider> { new FileDataProvider(modDir) });
        Assert.True(modded.Ok, string.Join("; ", modded.Errors));

        Assert.Equal(vanilla.Data!.DefCount, modded.Data!.DefCount);   // it only overrides
        Assert.NotEqual(vanilla.Data.DataChecksum, modded.Data.DataChecksum);

        int mg = modded.Data.DefId("mg_team");
        Assert.True(mg >= 0);
        Assert.True(modded.Data.Def(mg).Weapon!.CooldownTicks
                    < vanilla.Data.Def(vanilla.Data.DefId("mg_team")).Weapon!.CooldownTicks,
                    "the example mod is supposed to make the MG fire faster");
    }
}
