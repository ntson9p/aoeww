using System.Collections.Generic;
using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// Round-trip every command type. One wire format serves replays, the network and tests, so a
/// silent field drop here would corrupt all three at once.
/// </summary>
[Trait("kind", "unit")]
public class CommandSerializerTests
{
    private static readonly EntityId A = new EntityId(3, 11);
    private static readonly EntityId B = new EntityId(7, 22);

    public static IEnumerable<object[]> Samples()
    {
        yield return new object[] { new DebugSpawnCommand { PlayerId = 1, DefId = 4, TargetPlayer = 2, Pos = FixVec2.TileCenter(9, 13), Count = 3, Facing = FixVec2.UnitY } };
        yield return new object[] { new DeleteCommand { PlayerId = 0, Units = new[] { A, B } } };
        yield return new object[] { new MoveCommand { PlayerId = 2, Units = new[] { A }, Target = FixVec2.TileCenter(5, 6), Kind = MoveOrderKind.AttackMove, Formation = Formation.Staggered, Queued = true } };
        yield return new object[] { new AttackTargetCommand { PlayerId = 1, Units = new[] { A, B }, Target = B, Queued = true } };
        yield return new object[] { new AttackGroundCommand { PlayerId = 1, Units = new[] { A }, Target = FixVec2.TileCenter(2, 2) } };
        yield return new object[] { new StopCommand { PlayerId = 3, Units = new[] { A } } };
        yield return new object[] { new TrainCommand { PlayerId = 0, Building = A, DefId = 12, Count = 5 } };
        yield return new object[] { new CancelQueueCommand { PlayerId = 0, Building = A, Index = 2 } };
        yield return new object[] { new BuildCommand { PlayerId = 1, Units = new[] { A }, DefId = 8, TileX = 40, TileY = 41, Facing4 = 2, Queued = true } };
        yield return new object[] { new GatherCommand { PlayerId = 1, Units = new[] { A }, Node = B } };
        yield return new object[] { new ResearchCommand { PlayerId = 2, Building = B, TechId = 6 } };
        yield return new object[] { new SetRallyCommand { PlayerId = 0, Units = new[] { A }, Point = FixVec2.TileCenter(1, 1), Target = B } };
        yield return new object[] { new SetStanceCommand { PlayerId = 0, Units = new[] { A, B }, Stance = Stance.StandGround } };
        yield return new object[] { new SetFormationCommand { PlayerId = 0, Units = new[] { A }, Formation = Formation.Box } };
        yield return new object[] { new GarrisonCommand { PlayerId = 1, Units = new[] { A }, Target = B } };
        yield return new object[] { new UngarrisonCommand { PlayerId = 1, Units = new[] { B } } };
        yield return new object[] { new AbilityCommand { PlayerId = 1, Units = new[] { A }, Ability = AbilityId.WhistleCharge, Point = FixVec2.TileCenter(3, 4), Target = B } };
        yield return new object[] { new TributeCommand { PlayerId = 0, ToPlayer = 1, Resource = SimConstants.RES_STEEL, Amount = 250 } };
        yield return new object[] { new MarketCommand { PlayerId = 0, Exchange = A, Resource = SimConstants.RES_WOOD, Buy = true, Lots = 4 } };
        yield return new object[] { new DigInCommand { PlayerId = 2, Units = new[] { A }, DigIn = false } };
        yield return new object[] { new SetTrenchFacingCommand { PlayerId = 2, Units = new[] { A }, Facing4 = 3 } };
        yield return new object[] { new ResignCommand { PlayerId = 3 } };
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void RoundTripsExactly(Command original)
    {
        byte[] bytes = CommandSerializer.ToBytes(original);
        Command? decoded = CommandSerializer.FromBytes(bytes);

        Assert.NotNull(decoded);
        Assert.Equal(original.Type, decoded!.Type);
        Assert.Equal(original.PlayerId, decoded.PlayerId);

        // Re-encoding must be byte-identical: that is the real proof no field was dropped.
        byte[] again = CommandSerializer.ToBytes(decoded);
        Assert.Equal(bytes, again);
    }

    [Fact]
    public void UnknownTypeByte_IsFatalNotSkipped()
    {
        byte[] bogus = new byte[] { 200, 0, 0, 0, 0 };
        Assert.Null(CommandSerializer.FromBytes(bogus));
    }

    [Fact]
    public void SelectionIsCappedAtMaxSelection()
    {
        EntityId[] huge = new EntityId[SimConstants.MAX_SELECTION + 50];
        for (int i = 0; i < huge.Length; i++) huge[i] = new EntityId(i, 1);

        DeleteCommand cmd = new DeleteCommand { PlayerId = 0, Units = huge };
        Command? decoded = CommandSerializer.FromBytes(CommandSerializer.ToBytes(cmd));

        DeleteCommand? typed = decoded as DeleteCommand;
        Assert.NotNull(typed);
        Assert.Equal(SimConstants.MAX_SELECTION, typed!.Units.Length);
    }

    [Fact]
    public void ListRoundTripPreservesOrder()
    {
        List<Command> commands = new List<Command>
        {
            new StopCommand { PlayerId = 1, Units = new[] { A } },
            new MoveCommand { PlayerId = 2, Units = new[] { B }, Target = FixVec2.TileCenter(1, 2) },
            new ResignCommand { PlayerId = 3 },
        };

        using (System.IO.MemoryStream ms = new System.IO.MemoryStream())
        {
            using (System.IO.BinaryWriter w = new System.IO.BinaryWriter(ms, System.Text.Encoding.UTF8, true))
                CommandSerializer.WriteList(w, commands);

            ms.Position = 0;
            List<Command> read = new List<Command>();
            using (System.IO.BinaryReader r = new System.IO.BinaryReader(ms, System.Text.Encoding.UTF8, true))
                Assert.True(CommandSerializer.ReadList(r, read));

            Assert.Equal(commands.Count, read.Count);
            for (int i = 0; i < commands.Count; i++)
            {
                Assert.Equal(commands[i].Type, read[i].Type);
                Assert.Equal(commands[i].PlayerId, read[i].PlayerId);
            }
        }
    }
}
