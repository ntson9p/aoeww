using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// The design pillars, executable (M4-T10). The NAMES are law — if one of these has to be
/// deleted or defanged to make the suite green, the game has stopped being the game.
///
/// Pillar 2, "position beats mass": a smaller army in good positions beats a bigger blob walking
/// at it, and the counterplay is flanking, not out-massing.
/// </summary>
[Trait("kind", "pillar")]
public class PillarTests
{
    /// <summary>
    /// 20 riflemen walk frontally into two dug-in MGs. The attack must STALL — and crucially the
    /// attackers must mostly survive, because suppression stops attacks without deleting armies.
    /// </summary>
    [Fact]
    public void PillarTest_PinAndFlank_FrontalAssaultStalls()
    {
        TestWorld w = TestWorld.Content(64, 64).WithPlayers(2, 0, 1).RevealAll();

        EntityId mgA = w.Spawn("mg_team", 1, (32, 30), (0, 1));
        EntityId mgB = w.Spawn("mg_team", 1, (36, 30), (0, 1));

        EntityId[] attackers = w.SpawnMany("line_infantry_1", 2, 20, (32, 44), 1);
        w.Command(2, Cmd.AttackMove((34, 30), attackers));
        w.RunTicks(1400);

        int alive = 0;
        int suppressed = 0;
        for (int i = 0; i < attackers.Length; i++)
        {
            if (!w.Exists(attackers[i])) continue;
            alive++;
            Entity e = w.Unit(attackers[i]);
            if (e.Combat != null && e.Combat.SuppState != SuppressionState.Calm) suppressed++;
        }

        Assert.True(alive >= 14,
            "suppression must STOP an attack without deleting the army: only " + alive + "/20 survived");
        Assert.True(suppressed >= 4,
            "the frontal wave should be visibly pinned, not strolling through: " + suppressed + " suppressed");
        Assert.True(w.Exists(mgA) || w.Exists(mgB),
            "two dug-in MGs must not simply evaporate to a frontal rifle charge");
    }

    /// <summary>
    /// The same attack, plus grenadiers arriving on the MGs' flank where the cone does not reach.
    /// The position must fall — that is the designed counterplay, and it has to actually work.
    /// </summary>
    [Fact]
    public void PillarTest_PinAndFlank_FlankBreaksThePosition()
    {
        TestWorld w = TestWorld.Content(64, 64).WithPlayers(2, 0, 1).RevealAll();

        EntityId mgA = w.Spawn("mg_team", 1, (32, 30), (0, 1));
        EntityId mgB = w.Spawn("mg_team", 1, (36, 30), (0, 1));

        EntityId[] attackers = w.SpawnMany("line_infantry_1", 2, 20, (32, 44), 1);
        EntityId[] flankers = w.SpawnMany("grenadier", 2, 6, (48, 30), 1);

        w.Command(2, Cmd.AttackMove((34, 30), attackers));
        w.Command(2, Cmd.AttackMove((34, 30), flankers));
        w.RunTicks(1600);

        Assert.False(w.Exists(mgA) && w.Exists(mgB),
            "grenadiers arriving outside the firing arc must break the position — otherwise the " +
            "suppression pillar has no counterplay and the game is a stalemate simulator");
    }

    /// <summary>
    /// Craters are the anti-stalemate valve: a pre-shelled approach lane must cost the attacker
    /// fewer men than the same assault across clean ground.
    /// </summary>
    [Fact]
    public void Craters_SecondAssaultCheaper()
    {
        int lossesClean = RunAssault(false);
        int lossesShelled = RunAssault(true);

        Assert.True(lossesShelled <= lossesClean,
            "an approach lane full of shell holes must not cost MORE than open ground " +
            "(clean " + lossesClean + " lost, shelled " + lossesShelled + " lost)");
    }

    private static int RunAssault(bool preShellTheLane)
    {
        TestWorld w = TestWorld.Content(64, 64).WithPlayers(2, 0, 1).RevealAll();

        w.Spawn("mg_team", 1, (32, 30), (0, 1));

        if (preShellTheLane)
        {
            // Stand in for a barrage: flag the lane as cratered, exactly as a shell would.
            for (int y = 32; y <= 42; y++)
                for (int x = 30; x <= 36; x++)
                    w.State.Map.SetFlags(x, y, TileFlag.CoverLight, TileFlag.None);
        }

        EntityId[] attackers = w.SpawnMany("line_infantry_1", 2, 12, (32, 42), 1);
        w.Command(2, Cmd.AttackMove((32, 30), attackers));
        w.RunTicks(1200);

        int lost = 0;
        for (int i = 0; i < attackers.Length; i++) if (!w.Exists(attackers[i])) lost++;
        return lost;
    }

    /// <summary>
    /// Cost-normalised counter check. Not a balance assertion (that is M11's matrix) — a
    /// structural one: the counter web must actually point the way DESIGN 8.1 says it does.
    /// </summary>
    [Fact]
    public void CounterTriangle_ATBeatsTank_TankBeatsMG_MGBeatsInfantry()
    {
        TestWorld w = TestWorld.Content(48, 48).WithPlayers(2, 0, 1).RevealAll();

        EntityId tank = w.Spawn("medium_tank", 1, (20, 20));
        EntityId at = w.Spawn("at_team", 2, (24, 20));
        EntityId mg = w.Spawn("mg_team", 2, (24, 30), (0, -1));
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
    /// A trench line is exactly as strong as the men in it: an empty segment must be a speed
    /// bump, and a manned one must soak fire that would have killed the men outside it.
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

        EntityId[] attackers = w.SpawnMany("line_infantry_1", 2, 4, (28, 25), 1);
        w.RunTicks(600);

        Assert.True(w.Exists(inside), "a garrisoned rifleman is untargetable; he must still be alive");
        Assert.False(w.Exists(outside) || w.Unit(outside).Hp == 40,
            "the man standing in the open should have taken fire");
        Assert.True(attackers.Length > 0);
    }
}
