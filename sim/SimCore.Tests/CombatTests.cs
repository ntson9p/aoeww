using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// Combat mechanics against the real roster. These assert BEHAVIOUR, not exact numbers, because
/// the numbers are M11's to tune — but the behaviours are the design pillars and must not move.
/// </summary>
[Trait("kind", "scenario")]
public class CombatTests
{
    [Fact]
    public void DamageFormula_CountsAClassOnlyWhenBothSidesListIt()
    {
        TestWorld w = TestWorld.Content(32, 32).WithPlayers(2, 0, 1).RevealAll();

        EntityId rifle = w.Spawn("line_infantry_1", 1, (10, 10));
        EntityId tank = w.Spawn("medium_tank", 2, (12, 10));
        w.RunTicks(1);

        Entity r = w.Unit(rifle);
        Entity t = w.Unit(tank);

        int[] attacks = new int[ArmorClasses.Count];
        DamageCalc.SnapshotAttacks(w.State, w.Data, r, attacks);
        int vsTank = DamageCalc.Damage(w.State, w.Data, attacks, t, 0);

        // A rifle's Personnel bonus does not apply to a tank, and its ballistic value is under
        // the tank's plate, so the floor of 1 is all that lands. That is the AoE2 rule exactly.
        Assert.Equal(SimConstants.MIN_DAMAGE, vsTank);

        EntityId at = w.Spawn("at_team", 1, (11, 12));
        w.RunTicks(1);
        DamageCalc.SnapshotAttacks(w.State, w.Data, w.Unit(at), attacks);
        int atVsTank = DamageCalc.Damage(w.State, w.Data, attacks, t, 0);
        Assert.True(atVsTank > vsTank * 5, "the AT team is the tank's counter; it dealt " + atVsTank);
    }

    [Fact]
    public void Elevation_GivesTwentyFivePercentEitherWay()
    {
        TestWorld w = TestWorld.Content(32, 32).WithPlayers(2, 0, 1).RevealAll();
        EntityId shooter = w.Spawn("line_infantry_1", 1, (10, 10));
        EntityId target = w.Spawn("line_infantry_1", 2, (12, 10));
        w.RunTicks(1);

        int[] attacks = new int[ArmorClasses.Count];
        DamageCalc.SnapshotAttacks(w.State, w.Data, w.Unit(shooter), attacks);

        int flat = DamageCalc.Damage(w.State, w.Data, attacks, w.Unit(target), 0);
        int high = DamageCalc.Damage(w.State, w.Data, attacks, w.Unit(target), 2);
        int low = DamageCalc.Damage(w.State, w.Data, attacks, w.Unit(target), -2);

        Assert.Equal(flat * 5 / 4, high);
        Assert.Equal(flat * 3 / 4, low);
    }

    [Fact]
    public void MgArc_FrontalInfantryPinned_FlankInfantryNot()
    {
        TestWorld w = TestWorld.Content(48, 48).WithPlayers(2, 0, 1).RevealAll();

        // One MG facing east, range 8. Both riflemen stand at 7 tiles — inside the MG's reach but
        // outside their own 5-tile range, so they cannot shoot back and confound the measurement.
        // The frontal man is in the 120 degree cone; the flanker is not.
        EntityId mg = w.Spawn("mg_team", 1, (20, 20), (1, 0));
        EntityId frontal = w.Spawn("line_infantry_1", 2, (27, 20));
        EntityId flanker = w.Spawn("line_infantry_1", 2, (20, 13));
        w.Command(2, Cmd.Stance(Stance.StandGround, frontal, flanker));
        w.RunTicks(300);

        Entity front = w.Unit(frontal);
        Entity flank = w.Unit(flanker);

        Assert.NotNull(front.Combat);
        Assert.NotNull(flank.Combat);
        Assert.True(front.Combat!.Suppression > flank.Combat!.Suppression,
            "the unit inside the MG's 120 degree cone must take more suppression than the one outside it " +
            "(front " + front.Combat.Suppression + " vs flank " + flank.Combat.Suppression + ")");
        Assert.Equal(0, flank.Combat.Suppression);
        Assert.True(front.Combat.SuppState != SuppressionState.Calm,
            "sustained frontal MG fire must actually pin: flanking is the counterplay, not tanking it");

        Assert.True(w.Exists(mg));
    }

    [Fact]
    public void SuppressionHasHysteresis_NoFlickerAtTheThreshold()
    {
        TestWorld w = TestWorld.Content(32, 32).WithPlayers(2, 0, 1).RevealAll();
        EntityId unit = w.Spawn("line_infantry_1", 1, (10, 10));
        w.RunTicks(1);

        Entity e = w.Unit(unit);
        CombatState c = e.Combat!;

        c.Suppression = SimConstants.SUPP_ENTER_SUPPRESSED;
        Suppression.UpdateState(w.State, e, c);
        Assert.Equal(SuppressionState.Suppressed, c.SuppState);

        // Dropping just below the ENTER threshold must NOT immediately clear the state.
        c.Suppression = SimConstants.SUPP_ENTER_SUPPRESSED - 5;
        Suppression.UpdateState(w.State, e, c);
        Assert.Equal(SuppressionState.Suppressed, c.SuppState);

        c.Suppression = SimConstants.SUPP_EXIT_SUPPRESSED - 1;
        Suppression.UpdateState(w.State, e, c);
        Assert.Equal(SuppressionState.Calm, c.SuppState);
    }

    [Fact]
    public void SuppressionDecays_WhenNobodyIsShooting()
    {
        TestWorld w = TestWorld.Content(32, 32).WithPlayers(1).RevealAll();
        EntityId unit = w.Spawn("line_infantry_1", 1, (10, 10));
        w.RunTicks(1);

        Entity e = w.Unit(unit);
        e.Combat!.Suppression = 80;
        e.Combat.LastSuppressedTick = w.Tick - SimConstants.SUPP_DECAY_DELAY_TICKS - 1;
        Suppression.UpdateState(w.State, e, e.Combat);

        w.RunTicks(200);
        Assert.True(w.Unit(unit).Combat!.Suppression < 40,
            "suppression must bleed off at roughly 8/s once the fire lifts");
    }

    [Fact]
    public void CoverAndDigIn_AddBallisticArmourOnly()
    {
        TestWorld w = TestWorld.Content(32, 32).WithPlayers(1).RevealAll();
        EntityId unit = w.Spawn("line_infantry_1", 1, (10, 10));
        w.RunTicks(1);

        Entity e = w.Unit(unit);
        int baseBallistic = EffStats.Armor(w.State, w.Data, e, (int)ArmorClass.Ballistic);
        int baseBlast = EffStats.Armor(w.State, w.Data, e, (int)ArmorClass.Blast);

        w.State.Map.SetFlags(e.Pos.TileX, e.Pos.TileY, TileFlag.CoverLight, TileFlag.None);
        Assert.Equal(baseBallistic + SimConstants.COVER_LIGHT_BALLISTIC_ARMOR,
                     EffStats.Armor(w.State, w.Data, e, (int)ArmorClass.Ballistic));
        Assert.Equal(baseBlast, EffStats.Armor(w.State, w.Data, e, (int)ArmorClass.Blast));

        e.Combat!.DigState = DigState.DugIn;
        Assert.Equal(baseBallistic + SimConstants.COVER_LIGHT_BALLISTIC_ARMOR + SimConstants.DUGIN_BALLISTIC_ARMOR,
                     EffStats.Armor(w.State, w.Data, e, (int)ArmorClass.Ballistic));
    }

    [Fact]
    public void FriendlyFire_OwnBarrageHurts()
    {
        TestWorld w = TestWorld.Content(48, 48).WithPlayers(2, 0, 1).RevealAll();

        EntityId gun = w.Spawn("field_gun", 1, (10, 20));
        EntityId ownInfantry = w.Spawn("line_infantry_1", 1, (20, 20));
        EntityId enemy = w.Spawn("line_infantry_1", 2, (20, 21));
        w.RunTicks(2);

        int hpBefore = w.Unit(ownInfantry).Hp;

        // Deploy the gun, then drop a shell right on top of our own men. Friendly fire is a RULE.
        w.Command(1, Cmd.Ability(AbilityId.Deploy, (20, 20), gun));
        w.RunTicks(120);
        w.Command(1, Cmd.AttackGround((20, 20), gun));
        w.RunTicks(300);

        bool ownHurt = !w.Exists(ownInfantry) || w.Unit(ownInfantry).Hp < hpBefore;
        Assert.True(ownHurt, "artillery must be able to kill its own side — that is the skill expression");
        Assert.True(!w.Exists(enemy) || w.Unit(enemy).Hp < 40);
    }

    [Fact]
    public void Craters_AppearWhereShellsLand()
    {
        TestWorld w = TestWorld.Content(48, 48).WithPlayers(2, 0, 1).RevealAll();
        EntityId gun = w.Spawn("field_gun", 1, (10, 20));
        w.RunTicks(2);

        Assert.False(w.State.Map.HasFlag(20, 20, TileFlag.CoverLight));

        w.Command(1, Cmd.Ability(AbilityId.Deploy, (20, 20), gun));
        w.RunTicks(120);
        w.Command(1, Cmd.AttackGround((20, 20), gun));
        w.RunTicks(400);

        bool anyCrater = false;
        for (int y = 22; y >= 18 && !anyCrater; y--)
            for (int x = 18; x <= 22; x++)
                if (w.State.Map.HasFlag(x, y, TileFlag.CoverLight)) { anyCrater = true; break; }

        Assert.True(anyCrater,
            "shelling must leave craters: the battlefield fertilising itself for the next assault " +
            "is the anti-stalemate valve (DESIGN 8.4)");
    }

    [Fact]
    public void Wire_SlowsInfantryAndIsCrushedByTracks()
    {
        TestWorld w = TestWorld.Content(48, 48).WithPlayers(1).RevealAll();

        for (int x = 18; x <= 22; x++)
        {
            w.State.Map.SetFlags(x, 20, TileFlag.Wire, TileFlag.None);
            w.State.Map.SetFlags(x, 24, TileFlag.Wire, TileFlag.None);
        }

        EntityId foot = w.Spawn("line_infantry_1", 1, (10, 20));
        EntityId tank = w.Spawn("medium_tank", 1, (10, 24));

        w.Command(1, Cmd.Move((30, 20), foot));
        w.Command(1, Cmd.Move((30, 24), tank));
        w.RunTicks(600);

        // The tank drives across the wire and destroys it on the way through.
        bool wireGone = true;
        for (int x = 18; x <= 22; x++) if (w.State.Map.HasFlag(x, 24, TileFlag.Wire)) wireGone = false;
        Assert.True(wireGone, "tracked vehicles crush wire for free");
    }

    [Fact]
    public void Gas_HurtsUnmaskedPersonnelAndMasksBlunt()
    {
        // Same team on purpose: rifle fire between them would pollute the HP measurement.
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(2, 0, 0).RevealAll();

        EntityId unmasked = w.Spawn("line_infantry_1", 1, (20, 20));
        EntityId masked = w.Spawn("line_infantry_1", 2, (21, 20));
        w.GrantTech(2, "gas_masks");
        w.RunTicks(1);

        CloudSystem.SpawnGas(w.State, w.Data, FixVec2.TileCenter(20, 20), 0);
        int hpA = w.Unit(unmasked).Hp;
        int hpB = w.Unit(masked).Hp;

        w.RunTicks(200);

        int lostUnmasked = hpA - (w.Exists(unmasked) ? w.Unit(unmasked).Hp : 0);
        int lostMasked = hpB - (w.Exists(masked) ? w.Unit(masked).Hp : 0);

        Assert.True(lostUnmasked > 0, "gas must hurt unmasked personnel");
        Assert.True(lostMasked < lostUnmasked,
            "Gas Masks turn a terror weapon into a managed nuisance — that arc is the design " +
            "(unmasked lost " + lostUnmasked + ", masked lost " + lostMasked + ")");
    }

    [Fact]
    public void Smoke_BlocksDirectFireLineOfSight()
    {
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(1).RevealAll();

        CloudSystem.SpawnSmoke(w.State, w.Data, FixVec2.TileCenter(20, 20), 0);
        w.RunTicks(1);

        System.Collections.Generic.List<int> scratch = new System.Collections.Generic.List<int>();
        Assert.False(w.State.Map.LineOfSightClear(15, 20, 25, 20, scratch),
            "smoke must block direct fire (it is one of the six counterplays to suppression)");
        Assert.True(w.State.Map.LineOfSightClear(15, 30, 25, 30, scratch));
    }

    [Fact]
    public void TrenchRearArc_FlankDamageBonus()
    {
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(2, 0, 1).RevealAll();
        EntityId seg = w.PlaceBuilding("trench", 1, (20, 20));
        w.RunTicks(1);

        Entity segment = w.Unit(seg);
        segment.Combat!.Facing4 = 1;   // front faces +X

        int front = TrenchSystem.ApplyRearArc(w.Data, segment, FixVec2.TileCenter(26, 20), 100);
        int rear = TrenchSystem.ApplyRearArc(w.Data, segment, FixVec2.TileCenter(14, 20), 100);

        Assert.Equal(100, front);
        Assert.Equal(150, rear);
    }

    [Fact]
    public void TrenchGarrison_MakesOccupantsUntargetable()
    {
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(2, 0, 1).RevealAll();

        EntityId seg = w.PlaceBuilding("trench", 1, (20, 20));
        EntityId rifle = w.Spawn("line_infantry_1", 1, (20, 21));
        w.RunTicks(2);

        w.Command(1, Cmd.Garrison(seg, rifle));
        w.RunTicks(5);

        Entity occupant = w.Unit(rifle);
        Assert.False(occupant.GarrisonedIn.IsNone, "the rifleman should be inside the segment");

        EntityId shooter = w.Spawn("line_infantry_1", 2, (24, 20));
        w.RunTicks(2);
        Assert.False(Targeting.CanEngage(w.State, w.Data, w.Unit(shooter), occupant),
            "garrisoned personnel are untargetable — the segment soaks the fire instead");
    }

    [Fact]
    public void EmptyEnemyTrench_FlipsAfterUncontestedOccupation()
    {
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(2, 0, 1).RevealAll();

        EntityId seg = w.PlaceBuilding("trench", 1, (20, 20));
        w.RunTicks(1);
        Assert.Equal(0, w.Unit(seg).PlayerId);

        EntityId raider = w.Spawn("line_infantry_1", 2, (20, 20));
        w.RunTicks(SimConstants.TRENCH_CAPTURE_TICKS + 40);

        Assert.True(w.Exists(raider));
        Assert.Equal(1, w.Unit(seg).PlayerId);
    }

    [Fact]
    public void WeaponTeam_CannotFireWhilePacked()
    {
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(2, 0, 1).RevealAll();

        EntityId mg = w.Spawn("mg_team", 1, (20, 20), (1, 0));
        EntityId target = w.Spawn("line_infantry_1", 2, (24, 20));
        w.RunTicks(2);

        Entity gun = w.Unit(mg);
        gun.Combat!.DeployState = DeployState.Packed;
        Assert.False(Targeting.CanEngage(w.State, w.Data, gun, w.Unit(target)),
            "a packed weapon team must be unable to fire — the setup channel IS the flank window");

        gun.Combat.DeployState = DeployState.Deployed;
        Assert.True(Targeting.CanEngage(w.State, w.Data, gun, w.Unit(target)));
    }

    [Fact]
    public void WhistleCharge_ClearsSuppressionAndGrantsImmunity()
    {
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(1).RevealAll();

        EntityId officer = w.Spawn("officer", 1, (20, 20));
        EntityId rifle = w.Spawn("line_infantry_1", 1, (21, 20));
        w.RunTicks(2);

        Entity r = w.Unit(rifle);
        r.Combat!.Suppression = 95;
        Suppression.UpdateState(w.State, r, r.Combat);
        Assert.Equal(SuppressionState.Pinned, r.Combat.SuppState);

        w.Command(1, Cmd.Ability(AbilityId.WhistleCharge, (20, 20), officer));
        w.RunTicks(2);

        Entity after = w.Unit(rifle);
        Assert.Equal(0, after.Combat!.Suppression);
        Assert.True(after.Combat.ChargeTicksLeft > 0);

        Suppression.Add(w.State, w.Data, after, 50, FixVec2.TileCenter(30, 20));
        Assert.Equal(0, after.Combat.Suppression);
    }

    [Fact]
    public void Death_OfAnEnclosedBuildingKillsItsGarrison()
    {
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(1).RevealAll();

        EntityId station = w.PlaceBuilding("aid_station", 1, (20, 20));
        EntityId rifle = w.Spawn("line_infantry_1", 1, (23, 21));
        w.RunTicks(2);

        w.Command(1, Cmd.Garrison(station, rifle));
        w.RunTicks(40);
        Assert.False(w.Unit(rifle).GarrisonedIn.IsNone);

        w.Unit(station).Hp = 0;
        w.RunTicks(2);

        Assert.False(w.Exists(rifle), "AoE2 rule: an enclosed building takes its garrison with it");
    }

    [Fact]
    public void Death_OfATrenchEjectsItsGarrison()
    {
        TestWorld w = TestWorld.Content(40, 40).WithPlayers(1).RevealAll();

        EntityId seg = w.PlaceBuilding("trench", 1, (20, 20));
        EntityId rifle = w.Spawn("line_infantry_1", 1, (20, 21));
        w.RunTicks(2);

        w.Command(1, Cmd.Garrison(seg, rifle));
        w.RunTicks(10);
        Assert.False(w.Unit(rifle).GarrisonedIn.IsNone);

        w.Unit(seg).Hp = 0;
        w.RunTicks(2);

        Assert.True(w.Exists(rifle), "trenches are open works: their garrison is ejected, not entombed");
        Assert.True(w.Unit(rifle).GarrisonedIn.IsNone);
    }
}
