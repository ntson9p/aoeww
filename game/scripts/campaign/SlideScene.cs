using Godot;

namespace Entrenched.Game;

/// <summary>
/// The slide player and historical-briefing screen (M10-T1).
///
/// Slides are locale keys, one panel at a time, click or space to advance and Esc to skip the
/// rest. Full-art plates and VO are M12 work; until those exist this renders the same script
/// typographically, which is deliberate — the writing is what the tone checklist (DESIGN §15)
/// reviews, and it has to be readable and skippable long before there is art behind it.
/// </summary>
public partial class SlideScene : Control
{
    private Label _body = null!;
    private Label _footer = null!;
    private Label _source = null!;
    private ColorRect _plate = null!;

    private int _index;
    private bool _showingBriefing;

    public override void _Ready()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        Locale.EnsureLoaded(Profile.Current.Language);

        ColorRect background = new ColorRect { Color = new Color(0.07f, 0.07f, 0.08f) };
        background.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(background);

        // Stands in for the art plate, so the layout is already the shipping layout.
        _plate = new ColorRect { Color = new Color(0.13f, 0.13f, 0.15f) };
        _plate.SetAnchorsPreset(LayoutPreset.TopWide);
        _plate.OffsetLeft = 120;
        _plate.OffsetRight = -120;
        _plate.OffsetTop = 60;
        _plate.OffsetBottom = 330;
        AddChild(_plate);

        _source = new Label { Text = "[slide art pending — M12 asset pipeline]" };
        _source.Position = new Vector2(140, 300);
        AddChild(_source);

        _body = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _body.Position = new Vector2(140, 360);
        _body.CustomMinimumSize = new Vector2(1000, 260);
        _body.Size = new Vector2(1000, 260);
        _body.AddThemeFontSizeOverride("font_size", 20);
        AddChild(_body);

        _footer = new Label { Text = "Space or click to continue     Esc to skip" };
        _footer.Position = new Vector2(140, 650);
        AddChild(_footer);

        Show();
    }

    private void Show()
    {
        if (_index < CampaignFlow.PendingSlides.Count)
        {
            _body.Text = Locale.Text(CampaignFlow.PendingSlides[_index]);
            _footer.Text = "Slide " + (_index + 1) + " of " + CampaignFlow.PendingSlides.Count +
                           "     Space or click to continue     Esc to skip";
            return;
        }

        if (!_showingBriefing && CampaignFlow.PendingBriefingKey.Length > 0)
        {
            _showingBriefing = true;
            _source.Text = "WHAT REALLY HAPPENED";
            _body.Text = Locale.Text(CampaignFlow.PendingBriefingKey);
            _footer.Text = "Space or click to continue";
            return;
        }

        Finish();
    }

    private void Advance()
    {
        if (_index < CampaignFlow.PendingSlides.Count) { _index++; Show(); return; }
        if (!_showingBriefing && CampaignFlow.PendingBriefingKey.Length > 0) { Show(); return; }
        Finish();
    }

    private void Finish()
    {
        string next = CampaignFlow.SlidesLeadTo;
        CampaignFlow.PendingSlides.Clear();
        CampaignFlow.PendingBriefingKey = "";
        GetTree().ChangeSceneToFile(next);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        InputEventKey key = @event as InputEventKey;
        if (key != null && key.Pressed && !key.Echo)
        {
            if (key.Keycode == Key.Escape) { Finish(); return; }
            if (key.Keycode == Key.Space || key.Keycode == Key.Enter) Advance();
            return;
        }

        InputEventMouseButton button = @event as InputEventMouseButton;
        if (button != null && button.Pressed && button.ButtonIndex == MouseButton.Left) Advance();
    }
}
