using Godot;

internal partial class StudioHostHandoffDialog : Window
{
    private Label _status;
    private HFlowContainer _actions;
    private Button _retry;

    internal static void Bind(GameManager game, StudioMultiplayer room)
    {
        StudioHostHandoffDialog dialog = null;
        void Close()
        {
            if (IsInstanceValid(dialog))
            {
                dialog.Hide();
                dialog.QueueFree();
            }
            dialog = null;
        }
        void Refresh()
        {
            if (room.HandoffState == HostHandoffState.Idle) { Close(); return; }
            if (!IsInstanceValid(dialog))
            {
                dialog = new StudioHostHandoffDialog();
                dialog.Build(room);
                dialog.PopupExclusiveCenteredClamped(game, new Vector2I(540, 180), .92f);
            }
            dialog.ShowState(room.HandoffState);
        }
        room.HandoffChanged += Refresh;
        game.TreeExiting += () => { room.HandoffChanged -= Refresh; Close(); };
    }

    private void Build(StudioMultiplayer room)
    {
        Name = "HostHandoffDialog";
        Title = Loc.Tr("multiplayer.mode.career");
        Visible = false;
        Transient = Exclusive = true;
        ProcessMode = ProcessModeEnum.Always;
        Theme = UiTheme.Current;
        SetLayoutDirection(LayoutDirection.ApplicationLocale);

        var paper = new PanelContainer();
        var surface = UiTheme.Box("panel", "AcceptDialog");
        surface.SetContentMarginAll(UiTheme.Metric("window_inset"));
        paper.AddThemeStyleboxOverride("panel", surface);
        AddChild(paper);
        paper.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        paper.AddChild(scroll);
        var body = WorkspaceUi.Stack();
        scroll.AddChild(body);
        _status = WorkspaceUi.Text("", UiTheme.Size("body"));
        _status.Name = "HandoffStatus";
        _status.FocusMode = Control.FocusModeEnum.All;
        _status.AccessibilityLive = AccessibilityServer.AccessibilityLiveMode.Polite;
        body.AddChild(_status);
        _actions = WorkspaceUi.Actions();
        body.AddChild(_actions);
        _retry = WorkspaceUi.ActionButton(Loc.Tr("multiplayer.handoff.retry"), room.RetryHostHandoff, primary: true);
        _retry.Name = "HandoffRetry";
        _actions.AddChild(_retry);
        var stay = WorkspaceUi.ActionButton(Loc.Tr("multiplayer.stay"), room.StayAfterHandoffFailure);
        stay.Name = "HandoffStay";
        _actions.AddChild(stay);
        CloseRequested += room.StayAfterHandoffFailure;
        WindowInput += input =>
        {
            if (!input.IsActionPressed("ui_cancel")) return;
            SetInputAsHandled();
            room.StayAfterHandoffFailure();
        };
    }

    private void ShowState(HostHandoffState state)
    {
        bool saving = state == HostHandoffState.Saving;
        _status.Text = Loc.Tr(state switch
        {
            HostHandoffState.LocalFailure => "multiplayer.handoff.save_failed",
            HostHandoffState.GuestUnconfirmed => "multiplayer.handoff.unconfirmed",
            _ => "multiplayer.handoff.saving"
        });
        _status.AddThemeColorOverride("font_color", saving ? WorkspaceUi.Ink : WorkspaceUi.Warn);
        _actions.Visible = !saving;
        if (saving) _status.GrabFocus();
        else _retry.GrabFocus();
    }
}
