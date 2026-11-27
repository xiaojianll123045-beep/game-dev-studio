using Godot;

public partial class GameManager
{
    internal bool CanPresentMarketingPopup => _toastPanel == null && _pausePanel == null && _saveLoadPanel == null &&
        !IsAnyModalOpen && (!_openPanels.TryPeek(out var top) || top is not DragPanel { Protected: true });

    internal void CloseMarketingPopup(MarketingPopup panel)
    {
        // A new panel may have opened over an expired offer. Only pop our own panel.
        panel.Hide();
        if (IsTopManagementPanel(panel)) PopTopPanel();
    }
}

public partial class MarketingPopup : Panel
{
    private GameManager _gm;
    private GameDevManager _dev;
    private GameProject _project;
    private int _month;
    private ResourceManager _resources;
    private readonly Button[] _buttons = new Button[MarketingAction.Choices.Length];

    internal void Open(GameManager gm, GameDevManager dev, GameProject project, int month, ResourceManager resources)
    {
        _gm = gm;
        _dev = dev;
        _project = project;
        _month = month;
        _resources = resources;
        var viewport = gm.GetViewport().GetVisibleRect().Size;
        float scale = gm.UIScale;
        float pad = 16 * scale;
        float width = Mathf.Min(480 * scale, viewport.X - 2 * pad);
        global::Theme.ApplyPanel(this, global::Theme.BgPanel, global::Theme.BorderAccent, 10, 2, 4);
        var rows = new VBoxContainer { Position = new Vector2(pad, pad), Size = new Vector2(width - 2 * pad, 0) };
        rows.AddThemeConstantOverride("separation", (int)(6 * scale));
        AddChild(rows);
        int spent = project.MarketingSprintSpent, total = project.MarketingSprintMonths;
        var title = new Label { Text = Loc.TrF("dev.marketing_title", total - spent) };
        global::Theme.ApplyLabel(title, 18, global::Theme.AccentDark);
        rows.AddChild(title);
        var status = new Label { Text = Loc.TrF("dev.marketing_status", project.Name, spent + 1, total, project.MarketingHype),
            AutowrapMode = TextServer.AutowrapMode.WordSmart, MaxLinesVisible = 5 };
        global::Theme.ApplyLabel(status);
        rows.AddChild(status);
        for (int i = 0; i < _buttons.Length; i++)
        {
            var action = MarketingAction.Choices[i];
            var button = global::Theme.CreateButton(action.Label, () =>
            {
                if (IsQueuedForDeletion() || !Visible || !gm.IsTopManagementPanel(this) || !gm.CanPresentMarketingPopup) return;
                if (dev.TryApplyMarketing(project, month, action)) gm.CloseMarketingPopup(this);
            });
            button.CustomMinimumSize = new Vector2(0, 32 * scale);
            button.Disabled = !action.Affordable(resources.Money);
            rows.AddChild(button);
            _buttons[i] = button;
        }
        void Fit()
        {
            Size = new Vector2(width, rows.Size.Y + 2 * pad);
            Position = (gm.GetViewport().GetVisibleRect().Size - Size) / 2;
        }
        rows.Resized += Fit;
        gm.PushPanel(this);
        Fit();
    }

    public override void _Process(double delta)
    {
        if (IsQueuedForDeletion()) return;
        if (!_dev.IsCurrentMarketingChoice(_project, _month))
        {
            _gm.CloseMarketingPopup(this);
            return;
        }
        for (int i = 0; i < _buttons.Length; i++)
            _buttons[i].Disabled = !MarketingAction.Choices[i].Affordable(_resources.Money);
    }
}
