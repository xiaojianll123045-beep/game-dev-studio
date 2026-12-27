using System;
using Godot;

internal partial class WorldAnnualProgressUi : Window
{
    private static readonly Color Paper = new("fffbf1"), Rust = new("883c25"), Sea = new("071c2c"), Mint = new("80dfb1");
    private Label _stage, _count, _error;
    private ProgressBar _bar;
    private Button _cancel, _back, _retry, _copy;
    private int _total, _closed;
    private string _diagnostic;
    private WorldAnnualProgress _latest;

    internal void Open(Window parent, int year, Action cancel, Action back, Action retry, bool creating = false)
    {
        Name = "WorldAnnualProgress";
        Title = creating ? Loc.UiText("创建新存档", "Creating a new save") : Loc.Tr("opening.annual.title");
        Visible = false;
        Transient = Exclusive = Borderless = Unresizable = true;
        Theme = parent.Theme;
        _total = year - 1960;
        var paper = Panel(Paper, 24, 18);
        AddChild(paper);
        paper.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        paper.AddChild(scroll);
        var body = WorkspaceUi.Stack(14);
        body.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        body.Alignment = BoxContainer.AlignmentMode.Center;
        scroll.AddChild(body);
        var header = new HBoxContainer();
        body.AddChild(header);
        var title = WorkspaceUi.Text(Title, 21, Rust);
        title.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(title);
        var span = WorkspaceUi.Text(_total == 0 ? "1960" : $"1960 – {year}", 17, Sea);
        span.AutowrapMode = TextServer.AutowrapMode.Off;
        span.VerticalAlignment = VerticalAlignment.Center;
        span.TextDirection = Control.TextDirection.Ltr;
        header.AddChild(span);
        if (creating) span.Text = year.ToString();

        var ocean = Panel(Sea, 24, 20);
        body.AddChild(ocean);
        var content = WorkspaceUi.Stack(10);
        ocean.AddChild(content);
        _stage = WorkspaceUi.Text(Loc.TrF("opening.annual.prepare", year), 26, Paper);
        _stage.Name = "AnnualStage";
        _stage.HorizontalAlignment = HorizontalAlignment.Center;
        content.AddChild(_stage);
        _bar = new ProgressBar { Name = "AnnualProgressBar", ShowPercentage = false, Step = 0,
            CustomMinimumSize = new(0, 16), MouseFilter = Control.MouseFilterEnum.Ignore };
        var track = new StyleBoxFlat { BgColor = new Color("345668") };
        var fill = new StyleBoxFlat { BgColor = Mint };
        track.SetCornerRadiusAll(8);
        fill.SetCornerRadiusAll(8);
        _bar.AddThemeStyleboxOverride("background", track);
        _bar.AddThemeStyleboxOverride("fill", fill);
        content.AddChild(_bar);
        _count = WorkspaceUi.Text(Loc.TrF("opening.annual.years", 0, _total), 18, Mint);
        _count.Name = "AnnualYears";
        _count.Visible = _total > 0;
        _count.HorizontalAlignment = HorizontalAlignment.Center;
        content.AddChild(_count);
        _error = WorkspaceUi.Text("", 15, Rust);
        _error.Visible = false;
        body.AddChild(_error);

        var actions = WorkspaceUi.Actions();
        actions.Alignment = FlowContainer.AlignmentMode.End;
        var inset = new MarginContainer();
        foreach (string side in new[] { "left", "right", "top", "bottom" })
            inset.AddThemeConstantOverride("margin_" + side, 6);
        body.AddChild(inset);
        inset.AddChild(actions);
        void CancelOrBack()
        {
            if (_error.Visible) { back(); return; }
            if (_cancel.Disabled) return;
            _cancel.Disabled = true;
            _stage.Text = Loc.Tr("opening.annual.canceling");
            cancel();
        }
        _cancel = WorkspaceUi.ActionButton(Loc.Tr("opening.annual.cancel"), CancelOrBack);
        _back = WorkspaceUi.ActionButton(Loc.Tr("opening.annual.back"), back);
        _copy = WorkspaceUi.ActionButton(Loc.Tr("opening.annual.copy"), () => {
            DisplayServer.ClipboardSet(_diagnostic);
            _copy.Text = Loc.Tr("opening.annual.copied");
        });
        _retry = WorkspaceUi.ActionButton(Loc.Tr("opening.annual.retry"), retry, primary: true);
        foreach (var button in new[] { _cancel, _back, _copy, _retry })
        {
            button.CustomMinimumSize = new(118, 40);
            actions.AddChild(button);
        }
        CloseRequested += CancelOrBack;
        WindowInput += input => {
            if (!input.IsActionPressed("ui_cancel")) return;
            SetInputAsHandled();
            CancelOrBack();
        };
        parent.AddChild(this);
        Begin(year);
        PopupCenteredClamped(new Vector2I(680, 326), .92f);
        _cancel.GrabFocus();
    }

    private static PanelContainer Panel(Color color, int x, int y)
    {
        var panel = new PanelContainer();
        var box = new StyleBoxFlat { BgColor = color, ContentMarginLeft = x, ContentMarginRight = x,
            ContentMarginTop = y, ContentMarginBottom = y };
        if (color == Sea) box.SetCornerRadiusAll(8);
        else { box.BorderWidthTop = 4; box.BorderColor = Rust; }
        panel.AddThemeStyleboxOverride("panel", box);
        return panel;
    }

    internal async System.Threading.Tasks.Task<bool> Present(string stage)
    {
        ShowCommit(stage, "", null);
        _cancel.Hide();
        if (DisplayServer.GetName() == "headless") await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        else await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion();
    }

    internal void ShowTransfer(int batch)
    {
        ShowCommit(Loc.TrF("opening.annual.prepare", 1960 + _total),
            Loc.Tr("world_dir.companies") + " · " + batch, null);
    }

    internal void ShowStep(string locKey, int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        ShowCommit(Loc.Tr(locKey), $"{percent}%", percent);
    }

    private void ShowCommit(string stage, string detail, int? percent)
    {
        _cancel.Disabled = true;
        SetProcess(false);
        _latest = null;
        _stage.Text = stage;
        ShowProgress(detail, percent);
    }

    private void ShowProgress(string detail, double? percent)
    {
        _bar.Indeterminate = !percent.HasValue;
        _bar.Value = percent ?? 0;
        _count.Text = detail;
        _count.Visible = detail.Length > 0;
    }

    internal void Begin(int year)
    {
        _latest = null;
        _closed = 0;
        _stage.Text = Loc.TrF("opening.annual.prepare", year);
        _bar.Visible = true;
        ShowProgress(_total > 0 ? Loc.TrF("opening.annual.years", 0, _total) : "", null);
        _error.Visible = _copy.Visible = _retry.Visible = _back.Visible = false;
        _copy.Text = Loc.Tr("opening.annual.copy");
        _cancel.Visible = true;
        _cancel.Disabled = false;
        if (Visible) _cancel.GrabFocus();
        SetProcess(true);
    }

    internal void Report(WorldAnnualProgress value)
    {
        if (_total > 0 || value.Stage is WorldAnnualStage.Validation or WorldAnnualStage.StartingWorker
            or WorldAnnualStage.ReadingResult) _latest = value;
    }

    public override void _Process(double delta)
    {
        // Several phases can arrive in one frame. Shape only the newest readout.
        if (_latest == null || _cancel.Disabled) return;
        var value = _latest;
        _latest = null;
        _closed = Math.Clamp(value.CompletedYears, 0, _total);
        string years = _total > 0 ? Loc.TrF("opening.annual.years", _closed, _total) : "";
        switch (value.Stage)
        {
            case WorldAnnualStage.StartingWorker:
                _stage.Text = Loc.TrF("opening.annual.prepare", 1960 + _total);
                ShowProgress(Loc.Tr("ui.loading"), null);
                return;
            case WorldAnnualStage.ReadingResult:
                _stage.Text = Loc.Tr("ui.loading");
                ShowProgress(years, null);
                return;
            case WorldAnnualStage.Validation:
                _stage.Text = Loc.Tr("opening.annual.verify");
                ShowProgress(years, null);
                return;
        }
        // Only completed years have a known denominator.
        double percent = 100.0 * _closed / _total;
        ShowProgress($"{years}   ·   {(int)percent}%", percent);
        _stage.Text = Loc.TrF("opening.annual.stage", value.Year, Loc.Tr(value.Stage switch
            {
                WorldAnnualStage.Environment => "opening.annual.environment",
                WorldAnnualStage.Decisions => "opening.annual.decisions",
                WorldAnnualStage.Settlement => "opening.annual.simulate",
                _ => "opening.annual.closed"
            }));
    }

    internal void Fail(int year, ulong? seed, Exception error)
    {
        _Process(0);
        SetProcess(false);
        if (_bar.Indeterminate) _bar.Visible = false;
        _diagnostic = $"Opening={year} | Seed={seed} | {_stage.Text} | {_closed}/{_total}\n{error}";
        _error.Text = Loc.Tr("opening.annual.failed") + " · " + error.GetBaseException().GetType().Name;
        _error.Visible = _copy.Visible = _retry.Visible = _back.Visible = true;
        _cancel.Visible = false;
        _retry.GrabFocus();
    }
}
