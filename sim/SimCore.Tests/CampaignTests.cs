using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Entrenched.Sim;
using Xunit;

namespace Entrenched.Sim.Tests;

/// <summary>
/// Campaign content validation (M10). These are the tests that stop a shipped campaign from
/// listing a mission nobody can start, or a mission from displaying a bracketed locale key at
/// the player — the two failures that are invisible in code review and obvious in a playtest.
/// </summary>
[Trait("kind", "content")]
public class CampaignTests
{
    private static List<CampaignDef> LoadCampaigns(out GameData data, out FileDataProvider provider)
    {
        string? dir = TestWorld.FindDataDirectory();
        Assert.NotNull(dir);

        provider = new FileDataProvider(dir!);
        GameData? loaded = TestWorld.TryLoadRealData();
        Assert.NotNull(loaded);
        data = loaded!;

        List<string> errors = new List<string>();
        List<CampaignDef> campaigns = CampaignLoader.LoadAll(provider, errors);
        Assert.True(errors.Count == 0, Join("campaign load errors", errors));
        return campaigns;
    }

    private static string Join(string what, List<string> lines)
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine(what + " (" + lines.Count + "):");
        for (int i = 0; i < lines.Count && i < 25; i++) sb.AppendLine("  " + lines[i]);
        return sb.ToString();
    }

    [Fact]
    public void EveryCampaignMissionLoadsCleanly()
    {
        GameData data;
        FileDataProvider provider;
        List<CampaignDef> campaigns = LoadCampaigns(out data, out provider);
        Assert.NotEmpty(campaigns);

        List<string> errors = new List<string>();
        for (int i = 0; i < campaigns.Count; i++)
        {
            Assert.NotEmpty(campaigns[i].Missions);
            CampaignLoader.Validate(provider, data, campaigns[i], errors);
        }
        Assert.True(errors.Count == 0, Join("mission problems", errors));
    }

    [Fact]
    public void EveryMissionCanActuallyEnd()
    {
        GameData data;
        FileDataProvider provider;
        List<CampaignDef> campaigns = LoadCampaigns(out data, out provider);

        List<string> problems = new List<string>();
        ForEachMission(campaigns, provider, data, (mission, doc) =>
        {
            bool canWin = doc.Config.VictoryConquest || doc.Config.VictoryMonument || doc.Config.VictorySupplyControl;
            bool canLose = canWin;

            for (int t = 0; t < doc.Scenario.Triggers.Count; t++)
                for (int e = 0; e < doc.Scenario.Triggers[t].Effects.Count; e++)
                {
                    EffectKind kind = doc.Scenario.Triggers[t].Effects[e].Kind;
                    if (kind == EffectKind.Victory || kind == EffectKind.EndMatchToSlide) canWin = true;
                    if (kind == EffectKind.Defeat) canLose = true;
                }

            if (!canWin) problems.Add(mission.Id + " has no way to be won");
            if (!canLose) problems.Add(mission.Id + " has no way to be lost");
        });

        Assert.True(problems.Count == 0, Join("unfinishable missions", problems));
    }

    [Fact]
    public void EveryTagATriggerNamesIsPlacedOrSpawned()
    {
        // M10 pitfall 1 in its most basic form: a trigger that waits on a tag nothing carries
        // waits forever, and the mission simply stops. The editor's validator checks the same
        // thing; this is the version that runs in CI.
        GameData data;
        FileDataProvider provider;
        List<CampaignDef> campaigns = LoadCampaigns(out data, out provider);

        List<string> problems = new List<string>();
        ForEachMission(campaigns, provider, data, (mission, doc) =>
        {
            HashSet<int> known = new HashSet<int>();
            for (int i = 0; i < doc.Entities.Count; i++)
                if (doc.Entities[i].Tag != 0) known.Add(doc.Entities[i].Tag);

            for (int t = 0; t < doc.Scenario.Triggers.Count; t++)
                for (int e = 0; e < doc.Scenario.Triggers[t].Effects.Count; e++)
                {
                    EffectDef fx = doc.Scenario.Triggers[t].Effects[e];
                    if (fx.Kind == EffectKind.SpawnUnits && fx.P.D != 0) known.Add(fx.P.D);
                }

            ForEachParam(doc, (what, spec, value) =>
            {
                if (spec.Type != ParamType.Tag) return;
                if (value == 0 || known.Contains(value)) return;
                problems.Add(mission.Id + ": " + what + " waits on tag " + value + ", which nothing carries");
            });
        });

        Assert.True(problems.Count == 0, Join("dangling tags", problems));
    }

    [Fact]
    public void EveryAreaAndTriggerReferenceResolves()
    {
        GameData data;
        FileDataProvider provider;
        List<CampaignDef> campaigns = LoadCampaigns(out data, out provider);

        List<string> problems = new List<string>();
        ForEachMission(campaigns, provider, data, (mission, doc) =>
        {
            ForEachParam(doc, (what, spec, value) =>
            {
                if (spec.Type == ParamType.AreaId && doc.Scenario.AreaIndex(value) < 0)
                    problems.Add(mission.Id + ": " + what + " names missing area " + value);
                if (spec.Type == ParamType.TriggerId && doc.Scenario.TriggerIndex(value) < 0)
                    problems.Add(mission.Id + ": " + what + " names missing trigger " + value);
                if (spec.Type == ParamType.PlayerId && value >= doc.Config.Players.Length)
                    problems.Add(mission.Id + ": " + what + " names player " + value + ", which does not exist");
            });
        });

        Assert.True(problems.Count == 0, Join("dangling references", problems));
    }

    [Fact]
    public void EveryLocaleKeyAMissionShowsExists()
    {
        GameData data;
        FileDataProvider provider;
        List<CampaignDef> campaigns = LoadCampaigns(out data, out provider);

        HashSet<string> strings = LoadLocale("en");
        Assert.True(strings.Count > 0, "data/locale/en.json has no strings");

        List<string> missing = new List<string>();

        for (int c = 0; c < campaigns.Count; c++)
        {
            CampaignDef campaign = campaigns[c];
            Require(missing, strings, campaign.NameKey, campaign.Id + ".nameKey");
            Require(missing, strings, campaign.DescriptionKey, campaign.Id + ".descriptionKey");

            for (int m = 0; m < campaign.Missions.Count; m++)
            {
                MissionDef mission = campaign.Missions[m];
                Require(missing, strings, mission.BriefingKey, mission.Id + ".briefingKey");
                Require(missing, strings, mission.HistoricalKey, mission.Id + ".historicalKey");
                Require(missing, strings, "mission." + mission.Id + ".name", mission.Id + " display name");

                for (int s = 0; s < mission.SlidesBefore.Count; s++)
                    Require(missing, strings, mission.SlidesBefore[s], mission.Id + " slide");
                for (int s = 0; s < mission.SlidesAfter.Count; s++)
                    Require(missing, strings, mission.SlidesAfter[s], mission.Id + " slide");
            }
        }

        // Numeric keys carried by triggers: the schema is what says which parameter is text.
        ForEachMission(campaigns, provider, data, (mission, doc) =>
        {
            ForEachParam(doc, (what, spec, value) =>
            {
                if (spec.Type != ParamType.LocaleKey || value == 0) return;
                string key = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (!strings.Contains(key)) missing.Add(mission.Id + ": " + what + " shows missing key " + key);
            });
        });

        Assert.True(missing.Count == 0, Join("missing locale strings", missing));
    }

    [Fact]
    public void EveryMissionSurvivesTheEditorRoundTrip()
    {
        // Every shipped mission must be openable, savable and identical afterwards, or the
        // editor is not really the tool the campaign was built in (the M10 dogfooding rule).
        GameData data;
        FileDataProvider provider;
        List<CampaignDef> campaigns = LoadCampaigns(out data, out provider);

        List<string> problems = new List<string>();
        ForEachMission(campaigns, provider, data, (mission, doc) =>
        {
            string written = ScenarioWriter.Write(doc, data);
            ScenarioDoc reloaded = ScenarioLoader.Load(written, data);

            if (!reloaded.Ok)
            {
                problems.Add(mission.Id + ": editor-written file does not load: " +
                             (reloaded.Errors.Count > 0 ? reloaded.Errors[0] : "?"));
                return;
            }

            if (reloaded.Entities.Count != doc.Entities.Count)
                problems.Add(mission.Id + ": entity count changed on save");
            if (reloaded.Scenario.Triggers.Count != doc.Scenario.Triggers.Count)
                problems.Add(mission.Id + ": trigger count changed on save");

            string again = ScenarioWriter.Write(reloaded, data);
            if (!string.Equals(written, again, System.StringComparison.Ordinal))
                problems.Add(mission.Id + ": saving twice does not produce the same file");
        });

        Assert.True(problems.Count == 0, Join("editor round-trip failures", problems));
    }

    [Fact]
    public void MissionsUseDifficultyAsDataRatherThanAnEconomyCheat()
    {
        // DESIGN and plan M10-T2: harder means more or better SCRIPTED force, never resources
        // the player cannot see. A mission that hands its AI a stockpile is the thing this test
        // exists to catch.
        GameData data;
        FileDataProvider provider;
        List<CampaignDef> campaigns = LoadCampaigns(out data, out provider);

        List<string> problems = new List<string>();
        ForEachMission(campaigns, provider, data, (mission, doc) =>
        {
            for (int t = 0; t < doc.Scenario.Triggers.Count; t++)
            {
                TriggerDef trigger = doc.Scenario.Triggers[t];

                bool gatedOnDifficulty = false;
                for (int c = 0; c < trigger.Conditions.Count; c++)
                    if (trigger.Conditions[c].Kind == ConditionKind.Difficulty) gatedOnDifficulty = true;
                if (!gatedOnDifficulty) continue;

                for (int e = 0; e < trigger.Effects.Count; e++)
                {
                    EffectKind kind = trigger.Effects[e].Kind;
                    if (kind != EffectKind.GiveResources && kind != EffectKind.SetResource) continue;

                    int player = trigger.Effects[e].P.A;
                    if (player >= 0 && player < doc.Config.Players.Length && doc.Config.Players[player].IsAi)
                        problems.Add(mission.Id + ": trigger " + trigger.Id +
                                     " gives an AI player resources based on difficulty");
                }
            }
        });

        Assert.True(problems.Count == 0, Join("difficulty cheats", problems));
    }

    [Fact]
    public void AWinConditionMustSurviveLosingHalfTheForce()
    {
        // The trap this catches: "get four of the eight survivors to the rally point" is
        // unreachable once five have died, and nothing else in the mission can end it either —
        // the player is left walking around a map that will never resolve. It is invisible in
        // review and obvious the first time it happens to somebody.
        GameData data;
        FileDataProvider provider;
        List<CampaignDef> campaigns = LoadCampaigns(out data, out provider);

        List<string> problems = new List<string>();
        ForEachMission(campaigns, provider, data, (mission, doc) =>
        {
            for (int t = 0; t < doc.Scenario.Triggers.Count; t++)
            {
                TriggerDef trigger = doc.Scenario.Triggers[t];

                bool wins = false;
                for (int e = 0; e < trigger.Effects.Count; e++)
                    if (trigger.Effects[e].Kind == EffectKind.Victory ||
                        trigger.Effects[e].Kind == EffectKind.EndMatchToSlide) wins = true;
                if (!wins) continue;

                for (int c = 0; c < trigger.Conditions.Count; c++)
                {
                    ConditionDef cond = trigger.Conditions[c];
                    if (cond.Kind != ConditionKind.EscortArrived) continue;

                    int placed = 0;
                    for (int i = 0; i < doc.Entities.Count; i++)
                        if (doc.Entities[i].Tag == cond.P.A) placed++;

                    int required = cond.P.C < 1 ? 1 : cond.P.C;
                    if (placed > 0 && required * 2 > placed)
                        problems.Add(mission.Id + ": trigger " + trigger.Id + " needs " + required +
                                     " of " + placed + " tagged units to arrive, so the mission" +
                                     " becomes unwinnable after " + (placed - required + 1) + " losses");
                }
            }
        });

        Assert.True(problems.Count == 0, Join("unreachable win conditions", problems));
    }

    // ------------------------------------------------------------------ helpers ---

    private static void Require(List<string> missing, HashSet<string> strings, string key, string what)
    {
        if (key.Length == 0) return;
        if (!strings.Contains(key)) missing.Add(what + ": missing locale key '" + key + "'");
    }

    private static HashSet<string> LoadLocale(string language)
    {
        HashSet<string> keys = new HashSet<string>();
        string? dir = TestWorld.FindDataDirectory();
        if (dir == null) return keys;

        string path = Path.Combine(dir, "locale", language + ".json");
        if (!File.Exists(path)) return keys;

        using (JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        }))
        {
            JsonElement strings;
            if (!doc.RootElement.TryGetProperty("strings", out strings)) return keys;
            foreach (JsonProperty entry in strings.EnumerateObject()) keys.Add(entry.Name);
        }
        return keys;
    }

    private static void ForEachMission(List<CampaignDef> campaigns, FileDataProvider provider, GameData data,
                                       System.Action<MissionDef, ScenarioDoc> visit)
    {
        for (int c = 0; c < campaigns.Count; c++)
            for (int m = 0; m < campaigns[c].Missions.Count; m++)
            {
                MissionDef mission = campaigns[c].Missions[m];
                string text;
                if (!provider.TryRead(mission.ScenarioPath, out text)) continue;

                ScenarioDoc doc = ScenarioLoader.Load(text, data);
                if (!doc.Ok) continue;      // EveryCampaignMissionLoadsCleanly reports these
                visit(mission, doc);
            }
    }

    private static void ForEachParam(ScenarioDoc doc, System.Action<string, ParamSpec, int> visit)
    {
        for (int t = 0; t < doc.Scenario.Triggers.Count; t++)
        {
            TriggerDef trigger = doc.Scenario.Triggers[t];

            for (int c = 0; c < trigger.Conditions.Count; c++)
            {
                ConditionDef cond = trigger.Conditions[c];
                TriggerSpec spec = TriggerSchema.Condition(cond.Kind);
                string what = "trigger " + trigger.Id + " condition " + spec.Name;
                visit(what, spec.A, cond.P.A);
                visit(what, spec.B, cond.P.B);
                visit(what, spec.C, cond.P.C);
                visit(what, spec.D, cond.P.D);
            }

            for (int e = 0; e < trigger.Effects.Count; e++)
            {
                EffectDef fx = trigger.Effects[e];
                TriggerSpec spec = TriggerSchema.Effect(fx.Kind);
                string what = "trigger " + trigger.Id + " effect " + spec.Name;
                visit(what, spec.A, fx.P.A);
                visit(what, spec.B, fx.P.B);
                visit(what, spec.C, fx.P.C);
                visit(what, spec.D, fx.P.D);
            }
        }
    }
}
