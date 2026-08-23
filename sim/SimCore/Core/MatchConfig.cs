namespace Entrenched.Sim;

/// <summary>One player's slot configuration, fixed before tick 0 and serialized into saves and replays.</summary>
public struct PlayerSetup
{
    public int FactionId;
    public int Team;
    /// <summary>Index into the map's generated start positions.</summary>
    public int StartPosIndex;
    public bool IsAi;
    public AiDifficulty AiDifficulty;
    /// <summary>Colour index — presentation only, but part of the match contract so replays look right.</summary>
    public int ColorIndex;
}

/// <summary>
/// Everything needed to construct an identical match on another machine.
/// Fully serialized into saves and replay headers; combined with the data checksum it is
/// the whole determinism contract for match setup.
/// </summary>
public sealed class MatchConfig
{
    public int MapWidth = 64;
    public int MapHeight = 64;

    /// <summary>Master seed. Every subsystem derives its own stream from this (different seq values).</summary>
    public ulong Seed = 1;

    /// <summary>Index into GameData.MapScripts, or -1 for a blank test map.</summary>
    public int MapScriptId = -1;

    public PlayerSetup[] Players = System.Array.Empty<PlayerSetup>();

    public int PopCap = SimConstants.DEFAULT_POP_CAP;

    /// <summary>Starting stockpile, applied to every player. Appendix A anchor: 200/200/100/0.</summary>
    public int[] StartingStock = { 200, 200, 100, 0 };

    public int StartingPhase = 1;

    public bool VictoryConquest = true;
    public bool VictoryMonument = true;
    public bool VictorySupplyControl = true;

    public bool RevealMap;

    /// <summary>Enables DebugSpawn and other test-only commands. Never true in a shipped match.</summary>
    public bool DevCheats;

    /// <summary>Set when the match is driven by a scenario document (M9) rather than the generator.</summary>
    public bool IsScenario;

    /// <summary>Checksum of the scenario blob, when one is in use; 0 otherwise.</summary>
    public ulong ScenarioChecksum;

    public int PlayerCount => Players.Length;

    public MatchConfig Clone()
    {
        MatchConfig c = new MatchConfig
        {
            MapWidth = MapWidth,
            MapHeight = MapHeight,
            Seed = Seed,
            MapScriptId = MapScriptId,
            PopCap = PopCap,
            StartingPhase = StartingPhase,
            VictoryConquest = VictoryConquest,
            VictoryMonument = VictoryMonument,
            VictorySupplyControl = VictorySupplyControl,
            RevealMap = RevealMap,
            DevCheats = DevCheats,
            IsScenario = IsScenario,
            ScenarioChecksum = ScenarioChecksum,
        };
        c.Players = new PlayerSetup[Players.Length];
        for (int i = 0; i < Players.Length; i++) c.Players[i] = Players[i];
        c.StartingStock = new int[SimConstants.RES_COUNT];
        for (int i = 0; i < SimConstants.RES_COUNT && i < StartingStock.Length; i++)
            c.StartingStock[i] = StartingStock[i];
        return c;
    }
}
