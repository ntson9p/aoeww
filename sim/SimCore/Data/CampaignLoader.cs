using System.Collections.Generic;
using System.Text.Json;

namespace Entrenched.Sim;

/// <summary>One mission in a campaign: the scenario to play and the material around it.</summary>
public sealed class MissionDef
{
    public string Id = "";
    /// <summary>Path relative to the data root, e.g. <c>scenarios/tutorial_01_mons.json</c>.</summary>
    public string ScenarioPath = "";
    public string BriefingKey = "";
    public string HistoricalKey = "";
    public List<string> SlidesBefore = new();
    public List<string> SlidesAfter = new();
}

/// <summary>
/// A campaign: an ordered mission list plus the strings around it (DESIGN §12, plan M10-T1).
/// Missions unlock in order — the previous one completed at any difficulty opens the next.
/// </summary>
public sealed class CampaignDef
{
    public string Id = "";
    public string NameKey = "";
    public string DescriptionKey = "";
    public List<MissionDef> Missions = new();

    public int MissionIndex(string missionId)
    {
        for (int i = 0; i < Missions.Count; i++)
            if (string.Equals(Missions[i].Id, missionId, System.StringComparison.Ordinal)) return i;
        return -1;
    }
}

/// <summary>
/// Loads <c>data/campaigns/*.json</c> (M10-T1).
///
/// Campaigns live outside <see cref="GameData"/> deliberately: nothing in a campaign reaches
/// the simulation. A mission is a scenario plus front-end material, and the sim only ever sees
/// the scenario. That keeps the data checksum — which the multiplayer handshake compares — from
/// churning every time somebody rewrites a briefing.
/// </summary>
public static class CampaignLoader
{
    public static List<CampaignDef> LoadAll(IDataProvider provider, List<string> errors)
    {
        List<CampaignDef> campaigns = new List<CampaignDef>();

        IReadOnlyList<string> files = provider.ListJson("campaigns");
        for (int i = 0; i < files.Count; i++)
        {
            string text;
            if (!provider.TryRead(files[i], out text)) continue;

            CampaignDef? campaign = Parse(text, files[i], errors);
            if (campaign != null) campaigns.Add(campaign);
        }

        // Ordinal by id, like every other id-ordered table here, so the campaign list is the
        // same on every machine and a saved profile keys off a stable order.
        campaigns.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return campaigns;
    }

    public static CampaignDef? Parse(string json, string what, List<string> errors)
    {
        JsonDocument parsed;
        try
        {
            parsed = JsonDocument.Parse(json, JsonHelp.Options);
        }
        catch (JsonException ex)
        {
            errors.Add(what + ": JSON parse failure: " + ex.Message);
            return null;
        }

        using (parsed)
        {
            JsonElement root = parsed.RootElement;

            CampaignDef campaign = new CampaignDef();
            campaign.Id = JsonHelp.GetString(root, "id");
            if (campaign.Id.Length == 0) { errors.Add(what + ": campaign has no id"); return null; }

            campaign.NameKey = JsonHelp.GetString(root, "nameKey", campaign.Id);
            campaign.DescriptionKey = JsonHelp.GetString(root, "descriptionKey");

            JsonElement missions;
            if (!JsonHelp.TryProp(root, "missions", out missions) || missions.ValueKind != JsonValueKind.Array)
            {
                errors.Add(what + ": campaign has no missions array");
                return campaign;
            }

            foreach (JsonElement m in missions.EnumerateArray())
            {
                MissionDef mission = new MissionDef();
                mission.Id = JsonHelp.GetString(m, "id");
                mission.ScenarioPath = JsonHelp.GetString(m, "scenario");
                mission.BriefingKey = JsonHelp.GetString(m, "briefingKey");
                mission.HistoricalKey = JsonHelp.GetString(m, "historicalKey");
                mission.SlidesBefore = JsonHelp.GetStringList(m, "slidesBefore");
                mission.SlidesAfter = JsonHelp.GetStringList(m, "slidesAfter");

                if (mission.Id.Length == 0) { errors.Add(what + ": a mission has no id"); continue; }
                if (mission.ScenarioPath.Length == 0)
                    errors.Add(what + ": mission '" + mission.Id + "' names no scenario");

                campaign.Missions.Add(mission);
            }
            return campaign;
        }
    }

    /// <summary>
    /// Checks that every mission's scenario file exists and loads. Called by the campaign screen
    /// and by <c>simcli validate</c>: a campaign that lists a mission nobody can start is the
    /// single most annoying way to ship a broken build.
    /// </summary>
    public static void Validate(IDataProvider provider, GameData data, CampaignDef campaign, List<string> errors)
    {
        for (int i = 0; i < campaign.Missions.Count; i++)
        {
            MissionDef mission = campaign.Missions[i];
            string text;
            if (!provider.TryRead(mission.ScenarioPath, out text))
            {
                errors.Add(campaign.Id + "/" + mission.Id + ": cannot read '" + mission.ScenarioPath + "'");
                continue;
            }

            ScenarioDoc doc = ScenarioLoader.Load(text, data);
            for (int e = 0; e < doc.Errors.Count; e++)
                errors.Add(campaign.Id + "/" + mission.Id + ": " + doc.Errors[e]);
        }
    }
}
