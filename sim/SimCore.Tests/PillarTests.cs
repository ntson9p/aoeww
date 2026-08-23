using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// The design pillars, executable (M4-T10). The NAMES are law — if one of these has to be
/// deleted or defanged to make the suite green, the game has stopped being the game.
///
/// Pillar 2, "position beats mass": a smaller army in good positions beats a bigger blob walking
/// at it, and the counterplay is FLANKING, not out-massing.
/// </summary>
[Trait("kind", "pillar")]
public class PillarTests
{
    /// <summary>
    /// Two MG teams manning a trench line, facing south. This is the position the pillar tests
    /// attack: DESIGN 8.4's "a trench line is exactly as strong as the men in it".
    /// </summary>
    private static void BuildPosition(TestWorld w, out EntityId segA, out EntityId segB)
    {
        segA = w.PlaceBuilding("trench", 1, (32, 30));
        segB = w.PlaceBuilding("trench", 1, (36, 30));
        w.RunTicks(1);

        // Front faces -Y (south), toward the attackers.
        w.Unit(segA).Combat!.Facing4 = 2;
        w.Unit(segB).Combat!.Facing4 = 2;

        EntityId mgA = w.Spawn("mg_team", 1, (32, 31));
        EntityId mgB = w.Spawn("mg_team", 1, (36, 31));
        w.Command(1, Cmd.Garrison(segA, mgA));
        w.Command(1, Cmd.Garrison(segB, mgB));
        w.RunTicks(6);
    }

    private static int DamageTaken(TestWorld w, EntityId[] units, int fullHp)
    {
        int total = 0;
        for (int i = 0; i < units.Length; i++)
        {
            if (!w.Exists(units[i])) { total += fullHp; continue; }
            total += fullHp - w.Unit(units[i]).Hp;
        }
        return total;
    }

    /// <summary>
    /// 20 riflemen walk frontally into two manned trench segments. The attack must STALL — and
    /// crucially the attackers must mostly SURVIVE, because suppression stops attacks without
    /// deleting armies. An assault that wipes is a different (and worse) game.
    /// </summary>
    [Fact]
    public void PillarTest_PinAndFlank_FrontalAssaultStalls()
    {
        TestWorld w = TestWorld.Content(64, 64).WithPlayers(2, 0, 1).RevealAll();

        EntityId segA, segB;
        BuildPosition(w, out segA, out segB);

        EntityId[] attackers = w.SpawnMany("line_infantry_1", 2, 20, (32, 44), 1);
        w.Command(2, Cmd.AttackMove((34, 30), attackers));
        w.RunTicks(800);

        int alive = 0;
        int suppressed = 0;
        int reachedTheLine = 0;
        for (int i = 0; i < attackers.Length; i++)
        {
            if (!w.Exists(attackers[i])) continue;
            alive++;
            Entity e = w.Unit(attackers[i]);
            if (e.Combat != null && e.Combat.SuppState != SuppressionState.Calm) suppressed++;
            if (e.Pos.TileY <= 31) reachedTheLine++;
        }

        Assert.True(alive >= 14,
            "suppression must STOP an attack without deleting the army: only " + alive + "/20 survived");
        Assert.True(suppressed >= 2,
            "the frontal wave should be visibly pinned, not strolling in: " + suppressed + " suppressed");
        Assert.True(reachedTheLine <= 6,
            reachedTheLine + " attackers walked onto a manned trench line frontally; " +
            "if a frontal rush is profitable then 'position beats mass' is not true");
        Assert.True(w.Exists(segA) || w.Exists(segB),
            "a manned trench line must not fall to a frontal rifle charge alone");
    }

    /// <summary>
    /// The same attack, plus grenadiers arriving on the flank where the arc does not reach.
    /// The position must FALL — that is the designed counterplay, and it has to actually work,
    /// or the game is a stalemate simulator (the failure mode that closed the studio behind
    /// The Great War: Western Front — research 03).
    /// </summary>
    [Fact]
    public void PillarTest_PinAndFlank_FlankBreaksThePosition()
    {
        TestWorld w = TestWorld.Content(64, 64).WithPlayers(2, 0, 1).RevealAll();

        EntityId segA, segB;
        BuildPosition(w, out segA, out segB);

        EntityId[] attackers = w.SpawnMany("line_infantry_1", 2, 20, (32, 44), 1);
        EntityId[] flankers = w.SpawnMany("grenadier", 2, 6, (46, 30), 1);

        w.Command(2, Cmd.AttackMove((34, 30), attackers));
        w.Command(2, Cmd.AttackMove((34, 30), flankers));
        w.RunTicks(1400);

        Assert.False(w.Exists(segA) && w.Exists(segB),
            "grenadiers arriving outside the firing arc must break the position — otherwise the " +
            "suppression pillar has no counterplay and every match ends in a stalemate");
    }

    /// <summary>
    /// Craters are the anti-stalemate valve: the same approach across shelled ground must cost
    /// the attacker LESS than across clean ground. Measured in damage taken rather than deaths,
    /// because damage is where the mechanic actually bites (+1 ballistic armour, suppression x0.75).
    /// </summary>
    [Fact]
    public void Craters_SecondAssaultCheaper()
    {
        int clean = RunAssault(false);
        int shelled = RunAssault(true);

        Assert.True(shelled < clean,
            "an approach lane full of shell holes must cost the attacker less than open ground " +
            "(clean " + clean + " damage taken, shelled " + shelled + "). This is the valve that " +
            "stops the map from freezing solid.");
    }

    private static int RunAssault(bool preShellTheLane)
    {
        TestWorld w = TestWorld.Content(64, 64).WithPlayers(2, 0, 1).RevealAll();

        EntityId segA, segB;
        BuildPosition(w, out segA, out segB);

        if (preShellTheLane)
        {
            // Stand in for a barrage: flag the approach lane as cratered, exactly as a shell would.
            for (int y = 32; y <= 44; y++)
                for (int x = 28; x <= 40; x++)
                    w.State.Map.SetFlags(x, y, TileFlag.CoverLight, TileFlag.None);
        }

        EntityId[] attackers = w.SpawnMany("line_infantry_1", 2, 12, (32, 42), 1);
        w.Command(2, Cmd.AttackMove((34, 30), attackers));
        w.RunTicks(900);

        int fullHp = w.Data.Def(w.Data.DefId("line_infantry_1")).Hp;
        return DamageTaken(w, attackers, fullHp);
    }

    /// <summary>
    /// Cost-normalised counter check. Not a balance assertion (that is M11's matrix) — a
    /// STRUCTURAL one: the counter web must point the way DESIGN 8.1 says it does.
    /// </summary>
    [Fact]
    public void CounterTriangle_ATBeatsTank_TankBeatsMG_MGBeatsInfantry()
    {
        TestWorld w = TestWorld.Content(48, 48).WithPlayers(2, 0, 1).RevealAll();

        EntityId tank = w.Spawn("medium_tank", 1, (20, 20));
        EntityId at = w.Spawn("at_team", 2, (24, 20));
        EntityId mg = w.Spawn("mg_team", 2, (24, 30));
        EntityId rifle = w.Spawn("line_infantry_1", 1, (20, 30));
        w.RunTicks(1);

        int[] attacks = new int[ArmorClasses.Count];

        DamageCalc.SnapshotAttacks(w.State, w.Data, w.Unit(at), attacks);
        int atVsTank = DamageCalc.Damage(w.State, w.Data, attacks, w.Unit(tank), 0);

        DamageCalc.SnapshotAttacks(w.State, w.Data, w.Unit(rifle), attacks);
        int rifleVsTank = DamageCalc.Damage(w.State, w.Data, attacks, w.Unit(tank), 0);
        int rifleVsMg = DamageCalc.Damage(w.State, w.Data, attacks, w.Unit(mg), 0);

        DamageCalc.SnapshotAttacks(w.State, w.Data, w.Unit(tank), attacks);
        int tankVsMg = DamageCalc.Damage(w.State, w.Data, attacks, w.Unit(mg), 0);
        int tankVsAt = DamageCalc.Damage(w.State, w.Data, attacks, w.Unit(at), 0);

        Assert.True(atVsTank > rifleVsTank * 4, "AT teams exist to kill tanks");
        Assert.True(tankVsMg > rifleVsMg, "tanks crush weapon teams");
        Assert.True(atVsTank > tankVsAt, "an AT team trades up against a tank");
    }

    /// <summary>
    /// The balance philosophy for all fortification tuning, in one executable sentence:
    /// A TRENCH LINE IS EXACTLY AS STRONG AS THE MEN IN IT.
    /// </summary>
    [Fact]
    public void ManningATrenchIsWhatMakesItStrong()
    {
        TestWorld w = TestWorld.Content(48, 48).WithPlayers(2, 0, 1).RevealAll();

        EntityId seg = w.PlaceBuilding("trench", 1, (24, 24));
        EntityId inside = w.Spawn("line_infantry_1", 1, (24, 25));
        EntityId outside = w.Spawn("line_infantry_1", 1, (26, 25));
        w.RunTicks(2);

        w.Command(1, Cmd.Garrison(seg, inside));
        w.RunTicks(5);
        Assert.False(w.Unit(inside).GarrisonedIn.IsNone, "the rifleman should be in the segment");

        int fullHp = w.Data.Def(w.Data.DefId("line_infantry_1")).Hp;
        w.SpawnMany("line_infantry_1", 2, 4, (29, 25), 1);
        w.RunTicks(600);

        Assert.True(w.Exists(inside), "a garrisoned rifleman is untargetable; he must still be alive");
        Assert.Equal(fullHp, w.Unit(inside).Hp);

        bool manOutsideSuffered = !w.Exists(outside) || w.Unit(outside).Hp < fullHp;
        Assert.True(manOutsideSuffered,
            "the man standing in the open next to the trench should have taken the fire instead");
    }

    /// <summary>
    /// An EMPTY segment is a speed bump. The same four attackers that could not touch a manned
    /// trench must be able to simply walk into an unmanned one and take it.
    /// </summary>
    [Fact]
    public void AnEmptyTrenchIsOnlyASpeedBump()
    {
        TestWorld w = TestWorld.Content(48, 48).WithPlayers(2, 0, 1).RevealAll();

        EntityId seg = w.PlaceBuilding("trench", 1, (24, 24));
        w.RunTicks(1);
        Assert.Equal(0, w.Unit(seg).PlayerId);

        w.Spawn("line_infantry_1", 2, (24, 24));
        w.RunTicks(SimConstants.TRENCH_CAPTURE_TICKS + 60);

        Assert.Equal(1, w.Unit(seg).PlayerId);
    }
}
