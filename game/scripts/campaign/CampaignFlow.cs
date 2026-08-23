using System.Collections.Generic;
using System.IO;
using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// The campaign state machine (M10-T1): campaign select → slides → briefing → mission → slides
/// → campaign select. Kept as one small static object because it is exactly the state that has
/// to survive a scene change, and nothing else does.
/// </summary>
public static class CampaignFlow
{
    public static CampaignDef? Campaign;
    public static int MissionIndex;
    public static AiDifficulty Difficulty = AiDifficulty.Captain;

    /// <summary>Slide keys the slide player still has to show.</summary>
    public static List<string> PendingSlides = new();

    /// <summary>Historical briefing shown after the slides, or "".</summary>
    public static string PendingBriefingKey = "";

    /// <summary>Scene the slide player moves to when it runs out of slides.</summary>
    public static string SlidesLeadTo = "res://scenes/MainMenu.tscn";

    public static bool LastMissionWon;

    public static bool InCampaign => Campaign != null;

    public static MissionDef? CurrentMission
    {
        get
        {
            if (Campaign == null) return null;
            if (MissionIndex < 0 || MissionIndex >= Campaign.Missions.Count) return null;
            return Campaign.Missions[MissionIndex];
        }
    }

    public static void Clear()
    {
        Campaign = null;
        MissionIndex = 0;
        PendingSlides = new List<string>();
        PendingBriefingKey = "";
        LastMissionWon = false;
    }

    // ------------------------------------------------------------------- start ---

    /// <summary>
    /// Begins a mission: pre-mission slides first, then the match. Returns an error string when
    /// the mission cannot be started — a campaign that silently does nothing on click is the
    /// worst possible failure here.
    /// </summary>
    public static string Begin(SceneTree tree, GameData data, CampaignDef campaign, int missionIndex,
                               AiDifficulty difficulty)
    {
        if (missionIndex < 0 || missionIndex >= campaign.Missions.Count) return "no such mission";

        Campaign = campaign;
        MissionIndex = missionIndex;
        Difficulty = difficulty;

        MissionDef mission = campaign.Missions[missionIndex];
        ScenarioDoc? doc = LoadMissionScenario(data, mission, out string error);
        if (doc == null) return error;

        ApplyDifficulty(doc, difficulty);

        MatchScene.PendingScenario = doc;
        MatchScene.ReturnToEditor = false;

        PendingSlides = new List<string>(mission.SlidesBefore);
        PendingBriefingKey = mission.BriefingKey;
        SlidesLeadTo = "res://scenes/Match.tscn";

        tree.ChangeSceneToFile(PendingSlides.Count > 0 || PendingBriefingKey.Length > 0
                               ? "res://scenes/Slides.tscn"
                               : "res://scenes/Match.tscn");
        return "";
    }

    public static ScenarioDoc? LoadMissionScenario(GameData data, MissionDef mission, out string error)
    {
        error = "";
        string? root = ContentLoader.FindDataDirectory();
        if (root == null) { error = "no data directory"; return null; }

        string path = Path.Combine(root, mission.ScenarioPath.Replace('/', Path.DirectorySeparatorChar));
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (IOException ex)
        {
            error = "cannot read " + path + ": " + ex.Message;
            return null;
        }

        ScenarioDoc doc = ScenarioLoader.Load(text, data);
        if (doc.Ok) return doc;

        error = mission.Id + ": " + (doc.Errors.Count > 0 ? doc.Errors[0] : "unknown scenario error");
        return null;
    }

    /// <summary>
    /// DIFFICULTY AS DATA (M10-T2). The chosen rank is written onto every AI player, and that is
    /// all the engine does: the campaign AI never receives an economy cheat. Missions get harder
    /// because their own triggers ask "Difficulty is General?" and spawn more, or better, or
    /// sooner — which means the author can see and tune every point of difficulty in the editor.
    /// </summary>
    public static void ApplyDifficulty(ScenarioDoc doc, AiDifficulty difficulty)
    {
        for (int i = 0; i < doc.Config.Players.Length; i++)
            if (doc.Config.Players[i].IsAi) doc.Config.Players[i].AiDifficulty = difficulty;
    }

    // -------------------------------------------------------------------- end ---

    /// <summary>Called by the match when a campaign mission resolves.</summary>
    public static void FinishMission(SceneTree tree, bool won)
    {
        MissionDef? mission = CurrentMission;
        LastMissionWon = won;

        if (mission == null)
        {
            tree.ChangeSceneToFile("res://scenes/MainMenu.tscn");
            return;
        }

        if (won) Profile.Current.MarkCompleted(mission.Id, Difficulty);

        MatchScene.PendingScenario = null;

        // A loss goes straight back to the mission list: after-slides are the reward for winning,
        // and replaying a failed mission should not mean sitting through prose first.
        PendingSlides = won ? new List<string>(mission.SlidesAfter) : new List<string>();
        PendingBriefingKey = won ? mission.HistoricalKey : "";
        SlidesLeadTo = "res://scenes/Campaign.tscn";

        tree.ChangeSceneToFile(PendingSlides.Count > 0 || PendingBriefingKey.Length > 0
                               ? "res://scenes/Slides.tscn"
                               : "res://scenes/Campaign.tscn");
    }
}
