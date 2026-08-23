namespace Entrenched.Sim;

/// <summary>
/// What one trigger parameter MEANS. The editor picks its widget from this — a player picker,
/// a def picker, a tick spinner — instead of showing four anonymous integer boxes.
/// </summary>
public enum ParamType : byte
{
    Unused = 0,
    Number,
    Ticks,
    Percent,
    Count,
    PlayerId,
    /// <summary>Def id; -1 means "any def" wherever the runtime accepts it.</summary>
    DefId,
    TechId,
    AreaId,
    Tag,
    TriggerId,
    ObjectiveId,
    CountdownId,
    EffectGroupId,
    SlideId,
    LocaleKey,
    SoundKey,
    MusicKey,
    ResourceId,
    Phase,
    /// <summary>0 = at least, 1 = at most.</summary>
    Comparison,
    Difficulty,
    AiMode,
    Bool,
    Radius,
    /// <summary>Percentage of normal speed (single-player campaign only).</summary>
    SpeedPercent,
    ColorChannel,
}

/// <summary>One parameter slot: its meaning and the label the editor shows next to it.</summary>
public struct ParamSpec
{
    public ParamType Type;
    public string Label;

    public ParamSpec(ParamType type, string label) { Type = type; Label = label; }

    /// <summary>An unused slot, with a real empty label rather than the struct default's null.</summary>
    public static ParamSpec Unused() => new ParamSpec(ParamType.Unused, "");
}

/// <summary>The editable shape of one condition or effect kind.</summary>
public struct TriggerSpec
{
    public string Name;
    public string Summary;
    public ParamSpec A, B, C, D;
    public bool UsesPoint;
    public string PointLabel;

    /// <summary>
    /// Set for entries the runtime deliberately does not implement. The editor greys them out
    /// rather than hiding them, so a scenario that still contains one is explainable.
    /// </summary>
    public bool Unsupported;
}

/// <summary>
/// The schema table behind M9-T3's "schema-generated UI": one row per condition and effect,
/// naming what each of the four integer parameters means.
///
/// This is the ONLY description of trigger parameter meanings outside the runtime switch, and
/// the two are kept in step by a test that walks every enum value and demands a row. Adding a
/// trigger type is therefore exactly what the plan says it is: a schema row plus a case.
/// </summary>
public static class TriggerSchema
{
    public static TriggerSpec Condition(ConditionKind kind)
    {
        switch (kind)
        {
            case ConditionKind.Always:
                return Spec("Always", "Always true — pair with other conditions or a loop.");

            case ConditionKind.Timer:
                return Spec("Timer", "Match tick has reached A.",
                    P(ParamType.Ticks, "at tick"));

            case ConditionKind.TickInterval:
                return Spec("Tick interval", "Every A ticks. Use with 'loop'.",
                    P(ParamType.Ticks, "every"));

            case ConditionKind.AreaContainsUnits:
                return Spec("Area contains units", "At least D matching entities stand inside area A.",
                    P(ParamType.AreaId, "area"),
                    P(ParamType.PlayerId, "player (-1 any)"),
                    P(ParamType.DefId, "def (-1 any)"),
                    P(ParamType.Count, "at least"));

            case ConditionKind.UnitAlive:
                return Spec("Unit alive", "At least one entity with tag A is alive.",
                    P(ParamType.Tag, "tag"));

            case ConditionKind.UnitsDead:
                return Spec("Units dead", "Every entity with tag A is dead.",
                    P(ParamType.Tag, "tag"));

            case ConditionKind.EntityHpBelow:
                return Spec("Entity HP below", "A tagged entity has dropped below B percent health.",
                    P(ParamType.Tag, "tag"),
                    P(ParamType.Percent, "below %"));

            case ConditionKind.ResourceAmount:
                return Spec("Resource amount", "Player A's stock of resource B compares to D.",
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.ResourceId, "resource"),
                    P(ParamType.Comparison, "compare"),
                    P(ParamType.Count, "amount"));

            case ConditionKind.PopulationAmount:
                return Spec("Population amount", "Player A's used population is at least B.",
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.Count, "at least"));

            case ConditionKind.PhaseReached:
                return Spec("Phase reached", "Player A has reached phase B.",
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.Phase, "phase"));

            case ConditionKind.TechResearched:
                return Spec("Tech researched", "Player A has completed tech B.",
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.TechId, "tech"));

            case ConditionKind.BuildingCount:
                return Spec("Building count", "Player A owns at least C buildings of def B.",
                    P(ParamType.PlayerId, "player (-1 any)"),
                    P(ParamType.DefId, "def (-1 any)"),
                    P(ParamType.Count, "at least"));

            case ConditionKind.UnitCount:
                return Spec("Unit count", "Player A owns at least C units of def B.",
                    P(ParamType.PlayerId, "player (-1 any)"),
                    P(ParamType.DefId, "def (-1 any)"),
                    P(ParamType.Count, "at least"));

            case ConditionKind.JunctionsHeld:
                return Spec("Junctions held", "Player A holds at least B rail junctions.",
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.Count, "at least"));

            case ConditionKind.PlayerDefeated:
                return Spec("Player defeated", "Player A has been defeated or resigned.",
                    P(ParamType.PlayerId, "player"));

            case ConditionKind.ObjectiveState:
            {
                TriggerSpec spec = Spec("Objective state",
                    "NOT IMPLEMENTED: objectives are presentation state and the sim never reads them back. " +
                    "Use 'Trigger fired' on the trigger that completed the objective instead.",
                    P(ParamType.ObjectiveId, "objective"),
                    P(ParamType.Number, "state"));
                spec.Unsupported = true;
                return spec;
            }

            case ConditionKind.TriggerFired:
                return Spec("Trigger fired", "Trigger A has fired at least once.",
                    P(ParamType.TriggerId, "trigger"));

            case ConditionKind.VisibleToPlayer:
                return Spec("Visible to player", "Something with tag A is currently visible to player B.",
                    P(ParamType.Tag, "tag"),
                    P(ParamType.PlayerId, "player"));

            case ConditionKind.Difficulty:
                return Spec("Difficulty is", "Player A's AI difficulty equals B — the difficulty-as-data hook.",
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.Difficulty, "difficulty"));

            case ConditionKind.Random:
                return Spec("Random", "An A-percent roll on the SIM rng (never a UI rng).",
                    P(ParamType.Percent, "chance %"));

            case ConditionKind.AiModeIs:
                return Spec("AI mode is", "Player A's AI mode equals B.",
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.AiMode, "mode"));

            case ConditionKind.UnitEnteredArea:
                return Spec("Unit entered area", "Edge-triggered: fires when tag A first enters area B, and rearms on exit.",
                    P(ParamType.Tag, "tag"),
                    P(ParamType.AreaId, "area"));

            case ConditionKind.EscortArrived:
                return Spec("Escort arrived", "At least C entities with tag A stand inside area B.",
                    P(ParamType.Tag, "tag"),
                    P(ParamType.AreaId, "area"),
                    P(ParamType.Count, "at least"));

            case ConditionKind.CountdownExpired:
                return Spec("Countdown expired", "Countdown A has run out.",
                    P(ParamType.CountdownId, "countdown"));
        }
        return Spec(kind.ToString(), "Undocumented condition.");
    }

    public static TriggerSpec Effect(EffectKind kind)
    {
        switch (kind)
        {
            case EffectKind.SpawnUnits:
                return Point(Spec("Spawn units", "Spawns C of def A for player B at the point, ring-placed, tagged D.",
                    P(ParamType.DefId, "def"),
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.Count, "count"),
                    P(ParamType.Tag, "tag (0 none)")), "at");

            case EffectKind.KillUnits:
                return Spec("Kill units", "Marks every entity with tag A for death (DeathSystem removes them).",
                    P(ParamType.Tag, "tag"));

            case EffectKind.ChangeOwner:
                return Spec("Change owner", "Gives every entity with tag A to player B.",
                    P(ParamType.Tag, "tag"),
                    P(ParamType.PlayerId, "to player"));

            case EffectKind.IssueMove:
                return Point(Spec("Issue move", "Orders tag A to move to the point in line formation.",
                    P(ParamType.Tag, "tag")), "to");

            case EffectKind.IssueAttackMove:
                return Point(Spec("Issue attack-move", "Orders tag A to attack-move to the point.",
                    P(ParamType.Tag, "tag")), "to");

            case EffectKind.IssueGarrison:
                return Spec("Issue garrison", "Orders tag A into the first living entity carrying tag B.",
                    P(ParamType.Tag, "tag"),
                    P(ParamType.Tag, "into tag"));

            case EffectKind.SetUnitHp:
                return Spec("Set unit HP", "Sets every entity with tag A to B percent health.",
                    P(ParamType.Tag, "tag"),
                    P(ParamType.Percent, "hp %"));

            case EffectKind.GiveResources:
                return Spec("Give resources", "Adds C of resource B to player A (C may be negative).",
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.ResourceId, "resource"),
                    P(ParamType.Number, "amount"));

            case EffectKind.SetResource:
                return Spec("Set resource", "Sets player A's resource B to exactly C.",
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.ResourceId, "resource"),
                    P(ParamType.Count, "amount"));

            case EffectKind.RevealArea:
                return Point(Spec("Reveal area", "Reveals radius B around the point for player A.",
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.Radius, "radius")), "centre");

            case EffectKind.ExploreArea:
                return Point(Spec("Explore area", "Marks radius B around the point explored (not visible) for player A.",
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.Radius, "radius")), "centre");

            case EffectKind.SetPhase:
                return Spec("Set phase", "Sets player A to phase B directly.",
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.Phase, "phase"));

            case EffectKind.GrantTech:
                return Spec("Grant tech", "Applies tech B to player A as if researched.",
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.TechId, "tech"));

            case EffectKind.LockTech:
                return Spec("Lock tech", "Blocks tech B for player A.",
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.TechId, "tech"));

            case EffectKind.SetAiMode:
                return Spec("Set AI mode", "Switches player A's AI to mode B (the campaign scripting lever).",
                    P(ParamType.PlayerId, "player"),
                    P(ParamType.AiMode, "mode"));

            case EffectKind.DisplayText:
                return Point(Spec("Display text", "Shows locale key A for B ticks, optionally with portrait C.",
                    P(ParamType.LocaleKey, "locale key"),
                    P(ParamType.Ticks, "duration"),
                    P(ParamType.Number, "portrait")), "anchor");

            case EffectKind.PlaySound:
                return Point(Spec("Play sound", "Plays sound key A.",
                    P(ParamType.SoundKey, "sound")), "at");

            case EffectKind.PlayMusic:
                return Spec("Play music", "Switches the music bed to key A.",
                    P(ParamType.MusicKey, "music"));

            case EffectKind.ObjectiveAdd:
                return Spec("Objective add", "Adds objective A with locale key B to the tracker.",
                    P(ParamType.ObjectiveId, "objective"),
                    P(ParamType.LocaleKey, "locale key"));

            case EffectKind.ObjectiveComplete:
                return Spec("Objective complete", "Marks objective A complete.",
                    P(ParamType.ObjectiveId, "objective"));

            case EffectKind.ObjectiveFail:
                return Spec("Objective fail", "Marks objective A failed.",
                    P(ParamType.ObjectiveId, "objective"));

            case EffectKind.StartCountdown:
                return Spec("Start countdown", "Starts (or restarts) countdown A for B ticks, labelled C.",
                    P(ParamType.CountdownId, "countdown"),
                    P(ParamType.Ticks, "ticks"),
                    P(ParamType.LocaleKey, "label key"));

            case EffectKind.Victory:
                return Spec("Victory", "Player A's TEAM wins immediately.",
                    P(ParamType.PlayerId, "player"));

            case EffectKind.Defeat:
                return Spec("Defeat", "Player A is defeated immediately.",
                    P(ParamType.PlayerId, "player"));

            case EffectKind.EndMatchToSlide:
                return Spec("End match to slide", "Ends the mission and shows campaign slide A.",
                    P(ParamType.SlideId, "slide"));

            case EffectKind.CameraPanTo:
                return Point(Spec("Camera pan to", "Pans the local camera to the point; A=1 makes it cinematic.",
                    P(ParamType.Bool, "cinematic")), "to");

            case EffectKind.CameraShake:
                return Point(Spec("Camera shake", "Shakes the local camera at strength A for B ticks.",
                    P(ParamType.Number, "strength"),
                    P(ParamType.Ticks, "ticks")), "at");

            case EffectKind.SetWeatherTint:
                return Spec("Set weather tint", "Tints the local presentation (A,B,C = 0..255).",
                    P(ParamType.ColorChannel, "red"),
                    P(ParamType.ColorChannel, "green"),
                    P(ParamType.ColorChannel, "blue"));

            case EffectKind.EnableTrigger:
                return Spec("Enable trigger", "Enables trigger A and rearms its edge conditions.",
                    P(ParamType.TriggerId, "trigger"));

            case EffectKind.DisableTrigger:
                return Spec("Disable trigger", "Disables trigger A.",
                    P(ParamType.TriggerId, "trigger"));

            case EffectKind.RunEffectGroup:
                return Spec("Run effect group", "Runs shared effect group A.",
                    P(ParamType.EffectGroupId, "group"));

            case EffectKind.SetGameSpeed:
                return Spec("Set game speed", "Single-player campaign pacing only: A percent of normal speed.",
                    P(ParamType.SpeedPercent, "speed %"));
        }
        return Spec(kind.ToString(), "Undocumented effect.");
    }

    /// <summary>Editor label for a comparison parameter.</summary>
    public static string ComparisonLabel(int value) => value == 0 ? "at least" : "at most";

    // ------------------------------------------------------------------ helpers ---

    private static ParamSpec P(ParamType type, string label) => new ParamSpec(type, label);

    private static ParamSpec Normalize(ParamSpec p) => p.Type == ParamType.Unused ? ParamSpec.Unused() : p;

    private static TriggerSpec Spec(string name, string summary,
                                    ParamSpec a = default, ParamSpec b = default,
                                    ParamSpec c = default, ParamSpec d = default)
    {
        TriggerSpec spec = default;
        spec.Name = name;
        spec.Summary = summary;
        // Omitted arguments arrive as the struct default, whose Label is null; normalise here
        // so no caller ever has to null-check a label it is about to draw.
        spec.A = Normalize(a); spec.B = Normalize(b); spec.C = Normalize(c); spec.D = Normalize(d);
        spec.PointLabel = "";
        return spec;
    }

    private static TriggerSpec Point(TriggerSpec spec, string label)
    {
        spec.UsesPoint = true;
        spec.PointLabel = label;
        return spec;
    }
}
