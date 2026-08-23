using System.Text;
using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// Content validation. The single most valuable test in the file is the first one: shipped
/// content must load with ZERO errors, because an unresolved cross-reference is a runtime
/// surprise waiting to happen in someone's match.
/// </summary>
[Trait("kind", "unit")]
public class DataTests
{
    [Fact]
    public void ShippedContentLoadsWithoutErrors()
    {
        string? dir = TestWorld.FindDataDirectory();
        Assert.NotNull(dir);

        DataLoadResult result = DataLoader.Load(new FileDataProvider(dir!));

        if (result.Errors.Count > 0)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("data/ has " + result.Errors.Count + " validation error(s):");
            for (int i = 0; i < result.Errors.Count && i < 30; i++) sb.AppendLine("  " + result.Errors[i]);
            Assert.Fail(sb.ToString());
        }

        Assert.NotNull(result.Data);
        Assert.True(result.Data!.DefCount > 30, "expected a real roster, found " + result.Data.DefCount + " defs");
        Assert.True(result.Data.TechCount > 10);
        Assert.True(result.Data.Factions.Length >= 2, "the vertical slice needs Germany and France");
    }

    [Fact]
    public void FixedPointFieldsMustBeQuoted()
    {
        // A bare JSON number for a fixed-point field is the float leak the architecture exists
        // to prevent, so the loader must REJECT it rather than quietly converting.
        StringDataProvider provider = new StringDataProvider();
        provider.Add("units.json", "{ \"units\": [ { \"id\": \"x\", \"hp\": 10, \"speed\": 1.25 } ] }");

        DataLoadResult result = DataLoader.Load(provider);
        Assert.NotEmpty(result.Errors);

        bool mentionsQuoting = false;
        for (int i = 0; i < result.Errors.Count; i++)
            if (result.Errors[i].Contains("quoted")) mentionsQuoting = true;
        Assert.True(mentionsQuoting, "the error must name the actual problem");
    }

    [Fact]
    public void QuotedFixedPointParsesExactly()
    {
        StringDataProvider provider = new StringDataProvider();
        provider.Add("units.json", "{ \"units\": [ { \"id\": \"x\", \"hp\": 10, \"speed\": \"1.25\" } ] }");

        DataLoadResult result = DataLoader.Load(provider);
        Assert.Empty(result.Errors);
        Assert.Equal(Fix64.FromRatio(125, 100).Raw, result.Data!.Def(0).Speed.Raw);
    }

    [Fact]
    public void DefIdsAreOrdinalSortedAndStable()
    {
        StringDataProvider provider = new StringDataProvider();
        provider.Add("units.json",
            "{ \"units\": [ { \"id\": \"zulu\", \"hp\": 1 }, { \"id\": \"alpha\", \"hp\": 1 }, { \"id\": \"mike\", \"hp\": 1 } ] }");

        DataLoadResult result = DataLoader.Load(provider);
        Assert.Empty(result.Errors);

        GameData data = result.Data!;
        Assert.Equal(0, data.DefId("alpha"));
        Assert.Equal(1, data.DefId("mike"));
        Assert.Equal(2, data.DefId("zulu"));
        Assert.Equal(-1, data.DefId("nothing"));
    }

    [Fact]
    public void UnknownCrossReferenceIsALoadError()
    {
        StringDataProvider provider = new StringDataProvider();
        provider.Add("units.json",
            "{ \"units\": [ { \"id\": \"x\", \"hp\": 1, \"building\": \"does_not_exist\" } ] }");

        DataLoadResult result = DataLoader.Load(provider);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void ChecksumChangesWhenContentChanges()
    {
        StringDataProvider a = new StringDataProvider();
        a.Add("units.json", "{ \"units\": [ { \"id\": \"x\", \"hp\": 10 } ] }");

        StringDataProvider b = new StringDataProvider();
        b.Add("units.json", "{ \"units\": [ { \"id\": \"x\", \"hp\": 11 } ] }");

        ulong ca = DataLoader.Load(a).Data!.DataChecksum;
        ulong cb = DataLoader.Load(b).Data!.DataChecksum;
        Assert.NotEqual(ca, cb);
    }

    [Fact]
    public void EveryTrainableUnitIsListedByItsProducer()
    {
        GameData? data = TestWorld.TryLoadRealData();
        Assert.NotNull(data);

        for (int i = 0; i < data!.DefCount; i++)
        {
            EntityDef def = data.Def(i);
            if (def.Kind != EntityKind.Unit) continue;
            if (def.ProducerDefId < 0) continue;

            EntityDef producer = data.Def(def.ProducerDefId);
            Assert.NotNull(producer.Build);

            bool listed = false;
            for (int k = 0; k < producer.Build!.TrainDefIds.Count; k++)
                if (producer.Build.TrainDefIds[k] == i) listed = true;

            Assert.True(listed, "'" + def.Id + "' names '" + producer.Id +
                        "' as its producer, but that building does not list it in 'trains'");
        }
    }

    [Fact]
    public void EveryDefHasBothBaseArmorChannels()
    {
        GameData? data = TestWorld.TryLoadRealData();
        Assert.NotNull(data);

        for (int i = 0; i < data!.DefCount; i++)
        {
            EntityDef def = data.Def(i);
            Assert.True(def.HasArmorClass[(int)ArmorClass.Ballistic], def.Id + " must carry Ballistic armour");
            Assert.True(def.HasArmorClass[(int)ArmorClass.Blast], def.Id + " must carry Blast armour");
        }
    }

    [Fact]
    public void EveryWeaponResolvesItsProjectile()
    {
        GameData? data = TestWorld.TryLoadRealData();
        Assert.NotNull(data);

        for (int i = 0; i < data!.DefCount; i++)
        {
            EntityDef def = data.Def(i);
            if (def.Weapon == null) continue;
            if (def.Weapon.ProjectileId.Length == 0) continue;
            Assert.True(def.Weapon.ProjectileDefId >= 0,
                def.Id + " references projectile '" + def.Weapon.ProjectileId + "' which does not exist");
        }
    }

    [Fact]
    public void ArmorClassFileMatchesTheCompiledEnum()
    {
        string? dir = TestWorld.FindDataDirectory();
        Assert.NotNull(dir);

        DataLoadResult result = DataLoader.Load(new FileDataProvider(dir!));
        for (int i = 0; i < result.Errors.Count; i++)
            Assert.DoesNotContain("armor_classes.json", result.Errors[i]);
    }

    [Fact]
    public void FactionPrunesResolveToRealIds()
    {
        GameData? data = TestWorld.TryLoadRealData();
        Assert.NotNull(data);

        for (int f = 0; f < data!.Factions.Length; f++)
        {
            FactionDef faction = data.Factions[f];
            Assert.Equal(faction.RemovedTechIds.Count, faction.RemovedTechIndices.Count);
            Assert.Equal(faction.RemovedDefIds.Count, faction.RemovedDefIndices.Count);
            if (faction.UniqueUnitId.Length > 0)
                Assert.True(faction.UniqueUnitDefId >= 0, faction.Id + "'s unique unit does not resolve");
        }
    }

    [Fact]
    public void FactionUniqueUnitsAreExclusive()
    {
        TestWorld w = TestWorld.Content(32, 32).WithFactions("germany", "france");
        int storm = w.Data.DefId("stormtrooper");
        int fg75 = w.Data.DefId("field_gun_75");

        // Player 1 is whichever faction sorted first ordinally; check both directions generically.
        for (int p = 0; p < 2; p++)
        {
            Player player = w.State.Players[p];
            FactionDef faction = w.Data.Factions[player.FactionId];
            if (faction.UniqueUnitDefId == storm)
            {
                Assert.True(player.Mods.DefAllowed[storm]);
                Assert.False(player.Mods.DefAllowed[fg75]);
            }
            else
            {
                Assert.True(player.Mods.DefAllowed[fg75]);
                Assert.False(player.Mods.DefAllowed[storm]);
            }
        }
    }

    [Fact]
    public void GermanyGetsGasShellsOnePhaseEarly()
    {
        // DESIGN 9: a faction bonus may touch rates, costs and AVAILABILITY, never mechanics.
        TestWorld w = TestWorld.Content(32, 32).WithFactions("germany", "france");

        int germanyIndex = -1, franceIndex = -1;
        for (int p = 0; p < 2; p++)
        {
            string id = w.Data.Factions[w.State.Players[p].FactionId].Id;
            if (id == "germany") germanyIndex = p;
            if (id == "france") franceIndex = p;
        }
        Assert.True(germanyIndex >= 0 && franceIndex >= 0);

        int gasShells = w.Data.TechIdOf("gas_shells");
        Assert.True(gasShells >= 0);
        Assert.Equal(2, w.Data.Techs[gasShells].Phase);

        // At Phase 1 only Germany can start it; at Phase 2 both can.
        w.SetPhase(germanyIndex + 1, 1);
        w.SetPhase(franceIndex + 1, 1);
        Assert.True(TechEffects.IsTechAvailable(w.State, w.Data, germanyIndex, gasShells));
        Assert.False(TechEffects.IsTechAvailable(w.State, w.Data, franceIndex, gasShells));

        w.SetPhase(franceIndex + 1, 2);
        Assert.True(TechEffects.IsTechAvailable(w.State, w.Data, franceIndex, gasShells));
    }

    [Fact]
    public void GermanyLosesTheHeavyTankUpgrade()
    {
        TestWorld w = TestWorld.Content(32, 32).WithFactions("germany", "france");

        int germanyIndex = -1;
        for (int p = 0; p < 2; p++)
            if (w.Data.Factions[w.State.Players[p].FactionId].Id == "germany") germanyIndex = p;
        Assert.True(germanyIndex >= 0);

        int tech = w.Data.TechIdOf("heavy_tank_upgrade");
        Assert.True(tech >= 0);
        Assert.True(w.State.Players[germanyIndex].Mods.TechLocked[tech],
            "Germany's late armour gap is a missing tech, not a nerfed stat (DESIGN 9)");
    }
}
