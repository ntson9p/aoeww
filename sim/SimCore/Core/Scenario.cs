using System.Collections.Generic;

namespace Entrenched.Sim;

/// <summary>Trigger conditions (M9-T3). The list is CLOSED: adding one is a schema row plus a case.</summary>
public enum ConditionKind : byte
{
    Timer = 0,
    TickInterval = 1,
    AreaContainsUnits = 2,
    UnitAlive = 3,
    UnitsDead = 4,
    EntityHpBelow = 5,
    ResourceAmount = 6,
    PopulationAmount = 7,
    PhaseReached = 8,
    TechResearched = 9,
    BuildingCount = 10,
    UnitCount = 11,
    JunctionsHeld = 12,
    PlayerDefeated = 13,
    ObjectiveState = 14,
    TriggerFired = 15,
    VisibleToPlayer = 16,
    Difficulty = 17,
    Random = 18,
    AiModeIs = 19,
    UnitEnteredArea = 20,
    EscortArrived = 21,
    CountdownExpired = 22,
    Always = 23,
}

/// <summary>Trigger effects (M9-T3). Presentation-affecting effects emit SimEvents only.</summary>
public enum EffectKind : byte
{
    SpawnUnits = 0,
    KillUnits = 1,
    ChangeOwner = 2,
    IssueMove = 3,
    IssueAttackMove = 4,
    IssueGarrison = 5,
    SetUnitHp = 6,
    GiveResources = 7,
    SetResource = 8,
    RevealArea = 9,
    ExploreArea = 10,
    SetPhase = 11,
    GrantTech = 12,
    LockTech = 13,
    SetAiMode = 14,
    DisplayText = 15,
    PlaySound = 16,
    PlayMusic = 17,
    ObjectiveAdd = 18,
    ObjectiveComplete = 19,
    ObjectiveFail = 20,
    StartCountdown = 21,
    Victory = 22,
    Defeat = 23,
    EndMatchToSlide = 24,
    CameraPanTo = 25,
    CameraShake = 26,
    SetWeatherTint = 27,
    EnableTrigger = 28,
    DisableTrigger = 29,
    RunEffectGroup = 30,
    SetGameSpeed = 31,
}

/// <summary>A rectangular named area in tile coordinates.</summary>
public struct ScenarioArea
{
    public int Id;
    public int MinX, MinY, MaxX, MaxY;

    public bool Contains(FixVec2 p)
    {
        int x = p.TileX, y = p.TileY;
        return x >= MinX && x <= MaxX && y >= MinY && y <= MaxY;
    }
}

/// <summary>
/// One condition or effect. Parameters are integers and one optional position: keeping the
/// payload numeric means the editor UI can be generated from a schema table and the sim never
/// matches strings during a tick.
/// </summary>
public struct TriggerParam
{
    public int A, B, C, D;
    public FixVec2 Point;
}

public struct ConditionDef
{
    public ConditionKind Kind;
    public TriggerParam P;
}

public struct EffectDef
{
    public EffectKind Kind;
    public TriggerParam P;
}

public sealed class TriggerDef
{
    public int Id;
    public bool StartEnabled = true;
    public bool Loop;
    /// <summary>All conditions must hold (AND). Evaluation is in file order — deterministic.</summary>
    public List<ConditionDef> Conditions = new();
    public List<EffectDef> Effects = new();
}

/// <summary>
/// Immutable scenario definition (M9-T1). Like <see cref="GameData"/> it is an INPUT, never
/// mutated by the sim; only <see cref="TriggerRuntime"/> state lives in <see cref="SimState"/>.
/// </summary>
public sealed class Scenario
{
    public string Id = "";
    public List<TriggerDef> Triggers = new();
    public List<ScenarioArea> Areas = new();
    /// <summary>Reusable effect lists addressed by RunEffectGroup.</summary>
    public List<List<EffectDef>> EffectGroups = new();
    public ulong Checksum;

    public int AreaIndex(int id)
    {
        for (int i = 0; i < Areas.Count; i++) if (Areas[i].Id == id) return i;
        return -1;
    }

    public int TriggerIndex(int id)
    {
        for (int i = 0; i < Triggers.Count; i++) if (Triggers[i].Id == id) return i;
        return -1;
    }
}
