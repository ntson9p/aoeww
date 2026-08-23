using System.Collections.Generic;
using Godot;
using Entrenched.Sim;

namespace Entrenched.Game;

/// <summary>
/// Campaign select (M10-T1): campaigns on the left, their missions on the right with locked,
/// unlocked and completed states, a difficulty picker, and the historical briefing preview.
/// </summary>
public partial class CampaignScene : Control
{
    private readonly List<CampaignDef> _campaigns = new();
    private GameData? _data;

    private ItemList _campaignList = null!;
    private ItemList _missionList = null!;
    private OptionButton _difficulty = null!;
    private Label _description = null!;
    private Label _status = null!;
    private Button _start = null!;

    private int _campaign = -1;

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);

        _data = ContentLoader.Load(out string error);
        Locale.EnsureLoaded(Profile.Current.Language);

        VBoxContainer root = new VBoxContainer();
        root.Position = new Vector2(60, 40);
        AddChild(root);

        Label title = new Label { Text = "CAMPAIGNS" };
        title.AddThemeFontSizeOverride("font_size", 34);
        root.AddChild(title);

        if (_data == null)
        {
            root.AddChild(new Label { Text = "CONTENT ERROR\n" + error, AutowrapMode = TextServer.AutowrapMode.WordSmart });
            root.AddChild(NewButton("Back", () => GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn")));
            return;
        }

        List<string> errors = new List<string>();
        string? dir = ContentLoader.FindDataDirectory();
        if (dir != null) _campaigns.AddRange(CampaignLoader.LoadAll(new FileDataProvider(dir), errors));

        HBoxContainer columns = new HBoxContainer();
        root.AddChild(columns);

        VBoxContainer leftColumn = new VBoxContainer();
        columns.AddChild(leftColumn);
        leftColumn.AddChild(new Label { Text = "Campaign" });

        _campaignList = new ItemList();
        _campaignList.CustomMinimumSize = new Vector2(300, 220);
        _campaignList.ItemSelected += index => { _campaign = (int)index; RefreshMissions(); };
        leftColumn.AddChild(_campaignList);

        for (int i = 0; i < _campaigns.Count; i++)
            _campaignList.AddItem(Locale.Text(_campaigns[i].NameKey));

        VBoxContainer rightColumn = new VBoxContainer();
        columns.AddChild(rightColumn);
        rightColumn.AddChild(new Label { Text = "Mission" });

        _missionList = new ItemList();
        _missionList.CustomMinimumSize = new Vector2(520, 220);
        _missionList.ItemSelected += index => RefreshBriefing((int)index);
        rightColumn.AddChild(_missionList);

        _difficulty = new OptionButton();
        foreach (string name in System.Enum.GetNames<AiDifficulty>()) _difficulty.AddItem(name);
        _difficulty.Selected = (int)AiDifficulty.Captain;
        rightColumn.AddChild(_difficulty);

        _description = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _description.CustomMinimumSize = new Vector2(830, 150);
        root.AddChild(_description);

        HBoxContainer buttons = new HBoxContainer();
        _start = NewButton("Start mission", StartSelected);
        buttons.AddChild(_start);
        buttons.AddChild(NewButton("Back", () =>
        {
            CampaignFlow.Clear();
            GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn");
        }));
        root.AddChild(buttons);

        _status = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _status.CustomMinimumSize = new Vector2(830, 60);
        root.AddChild(_status);

        if (errors.Count > 0)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine(errors.Count + " campaign problem(s):");
            for (int i = 0; i < errors.Count && i < 6; i++) sb.AppendLine("  " + errors[i]);
            _status.Text = sb.ToString();
        }
        else if (CampaignFlow.LastMissionWon)
        {
            _status.Text = "Mission complete.";
        }

        if (_campaigns.Count > 0)
        {
            _campaign = 0;
            _campaignList.Select(0);
            RefreshMissions();
        }
        else
        {
            _description.Text = "No campaigns found in data/campaigns.";
        }
    }

    private void RefreshMissions()
    {
        _missionList.Clear();
        if (_campaign < 0 || _campaign >= _campaigns.Count) return;

        CampaignDef campaign = _campaigns[_campaign];
        Profile profile = Profile.Current;

        for (int i = 0; i < campaign.Missions.Count; i++)
        {
            MissionDef mission = campaign.Missions[i];
            bool unlocked = profile.IsUnlocked(campaign, i);
            int highest = profile.HighestCompleted(mission.Id);

            string label = (i + 1) + ".  " + Locale.Text("mission." + mission.Id + ".name");
            if (!unlocked) label += "   (locked)";
            else if (highest >= 0) label += "   completed: " + ((AiDifficulty)highest);

            _missionList.AddItem(label);
            _missionList.SetItemDisabled(i, !unlocked);
        }

        int pick = profile.FirstUnfinished(campaign);
        if (pick >= 0 && pick < _missionList.ItemCount && !_missionList.IsItemDisabled(pick))
        {
            _missionList.Select(pick);
            RefreshBriefing(pick);
        }
        else
        {
            _description.Text = Locale.Text(campaign.DescriptionKey);
        }
    }

    private void RefreshBriefing(int missionIndex)
    {
        if (_campaign < 0) return;
        CampaignDef campaign = _campaigns[_campaign];
        if (missionIndex < 0 || missionIndex >= campaign.Missions.Count) return;

        MissionDef mission = campaign.Missions[missionIndex];
        _description.Text = Locale.Text(campaign.DescriptionKey) + "\n\n" + Locale.Text(mission.BriefingKey);
    }

    private void StartSelected()
    {
        if (_data == null || _campaign < 0) return;

        int[] selected = _missionList.GetSelectedItems();
        if (selected.Length == 0) { _status.Text = "Pick a mission."; return; }

        CampaignDef campaign = _campaigns[_campaign];
        int index = selected[0];
        if (!Profile.Current.IsUnlocked(campaign, index))
        {
            _status.Text = "Finish the previous mission first.";
            return;
        }

        AiDifficulty difficulty = (AiDifficulty)Mathf.Clamp(_difficulty.Selected, 0, 4);
        string error = CampaignFlow.Begin(GetTree(), _data, campaign, index, difficulty);
        if (error.Length > 0) _status.Text = "Could not start: " + error;
    }

    private static Button NewButton(string text, System.Action pressed)
    {
        Button button = new Button { Text = text };
        button.CustomMinimumSize = new Vector2(200, 36);
        button.Pressed += () => pressed();
        return button;
    }
}
