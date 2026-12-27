using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private sealed partial class RailPanel : Panel
    {
        public Action<InputEventKey> Navigate;
        public override void _Input(InputEvent input)
        {
            if (input is InputEventKey { Pressed: true, CtrlPressed: false, AltPressed: false, MetaPressed: false } key && IsVisibleInTree())
                Navigate?.Invoke(key);
        }
    }

    private sealed class RailColumn(bool decision)
    {
        public readonly bool Decision = decision;
        public readonly ScrollContainer Scroll = new() { FollowFocus = true, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        public readonly VBoxContainer Rows = new() { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        public Label Header, Pending, Empty;
        public Button Hover;
        public RailItem[] Shown = [], Waiting;
        public Button[] Buttons = [];
    }

    private RailColumn _decisionRail, _newsRail;
    private Button _railHistoryButton;
    private Godot.Timer _railThaw;

    private void BuildRail()
    {
        _studioMessageButtons.Clear();
        _studioNoticeHeight = 0;
        var panel = new RailPanel { Name = "StudioMessages", ClipContents = true, Navigate = NavigateRail };
        _studioMessages = panel;
        Theme.ApplyPanel(panel, DeskPaper);
        _desktopShell.AddChild(panel);
        panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
        panel.OffsetLeft = -152; // 136 logical pixels, scaled with the desk.
        panel.OffsetRight = -16;
        panel.OffsetTop = StudioMessagesTop;
        _desktopShell.Resized += FitRail;

        _railHistoryButton = new Button { Name = "RailHistory", ClipText = true, FocusMode = Control.FocusModeEnum.All,
            Position = new(4, 4), Size = new(128, 27), MouseDefaultCursorShape = Control.CursorShape.PointingHand };
        _railHistoryButton.AddThemeFontSizeOverride("font_size", 13);
        _railHistoryButton.Pressed += () => { HideRailPreview(); OpenRailHistory(); };
        panel.AddChild(_railHistoryButton);
        _decisionRail = BuildRailColumn(true);
        _newsRail = BuildRailColumn(false);
        _studioMessageRows = _decisionRail.Rows; // TutorialSpotlight needs the decision scroll as direct parent.
        _railThaw = new Godot.Timer { WaitTime = .08, IgnoreTimeScale = true };
        panel.AddChild(_railThaw);
        _railThaw.Timeout += FlushRail;
        FitRail();
    }

    private RailColumn BuildRailColumn(bool decision)
    {
        var column = new RailColumn(decision);
        string prefix = decision ? "Decision" : "News";
        int x = decision ? 3 : 69;
        Label Caption(string suffix, Color ink)
        {
            var label = DeskLabel(_studioMessages, "", 12, ink, x, 32, 64, 35);
            label.MouseFilter = Control.MouseFilterEnum.Pass;
            label.AddThemeConstantOverride("line_spacing", 0);
            label.Name = prefix + suffix;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            label.MaxLinesVisible = 2;
            label.ClipText = true;
            return label;
        }
        column.Header = Caption("Header", decision ? DeskTeal : DeskInk);
        column.Pending = Caption("Pending", DeskTeal);
        column.Pending.Hide();
        column.Scroll.Name = prefix + "Scroll";
        _studioMessages.AddChild(column.Scroll);
        column.Scroll.AnchorBottom = 1;
        column.Scroll.OffsetTop = 68;
        column.Scroll.OffsetBottom = -5;
        column.Scroll.OffsetLeft = x;
        column.Scroll.OffsetRight = x + 64;
        column.Rows.Name = prefix + "Rows";
        column.Rows.AddThemeConstantOverride("separation", 5);
        column.Scroll.AddChild(column.Rows);
        column.Empty = StudioInboxText(Loc.Tr("rail.empty"), 12, DeskMuted);
        column.Empty.HorizontalAlignment = HorizontalAlignment.Center;
        column.Rows.AddChild(column.Empty);
        return column;
    }

    private void FitRail()
    {
        if (!Alive(_studioMessages) || !_studioMessages.IsInsideTree()) return;
        float reserve = _studioNoticeHeight > 0 ? _studioNoticeHeight + StudioMessageGap : 0;
        float available = _desktopShell.Size.Y - StudioMessagesTop - DeskNewsBottomInset - reserve;
        int rows = Math.Max(1, Math.Max(_decisionRail.Shown.Length, _newsRail.Shown.Length));
        float height = 68 + rows * 45;
        _studioMessages.OffsetBottom = StudioMessagesTop + Mathf.Clamp(available, 0, height);
    }

    private void RenderRail(RailItem[] items)
    {
        if (!Alive(_studioMessages) || !_studioMessages.IsInsideTree()) return;
        _railHistoryButton.Text = Loc.Tr("rail.history");
        FitRailText(_railHistoryButton, _railHistoryButton.Text, 112, 13);
        _railHistoryButton.TooltipText = _railHistoryButton.Text + "  ·  Shift+F6";
        // The adapter supplies newest first. Filtering preserves that order in each stream.
        UpdateRailColumn(_decisionRail, items.Where(i => i.Decision).ToArray());
        UpdateRailColumn(_newsRail, items.Where(i => !i.Decision).ToArray());
        FitRail();
    }

    private static void FitRailText(Control target, string text, int width, int size)
    {
        var font = target.GetThemeFont("font");
        while (size > 10 && font.GetStringSize(text, fontSize: size).X > width) size--;
        target.AddThemeFontSizeOverride("font_size", size);
    }

    private bool RailFrozen(RailColumn column)
    {
        if (Alive(column.Hover) && column.Hover.IsVisibleInTree()) return true;
        if (!RailPreviewActive(column.Decision)) return false;
        // An expired keyboard selection must not keep the column locked indefinitely.
        if (GetViewport().GuiGetFocusOwner() is not Button focused || focused.GetParent() != column.Rows ||
            focused.IsHovered()) return true;
        int index = Array.IndexOf(column.Buttons, focused);
        if (index >= 0 && column.Shown[index].Valid?.Invoke() == false)
        {
            focused.ReleaseFocus();
            HideRailPreview();
            return false;
        }
        return true;
    }

    private void FlushRail()
    {
        if (!Alive(_studioMessages) || !_studioMessages.IsInsideTree()) return;
        foreach (var column in new[] { _decisionRail, _newsRail })
            if (column.Waiting != null && !RailFrozen(column))
                UpdateRailColumn(column, column.Waiting);
        if (_decisionRail.Waiting == null && _newsRail.Waiting == null) _railThaw.Stop();
        FitRail();
    }

    private void UpdateRailColumn(RailColumn column, RailItem[] items)
    {
        string title = Loc.Tr(column.Decision ? "rail.decisions" : "rail.news");
        int count = items.Sum(i => i.Count);
        column.Header.Text = $"{count}  {title}";
        column.Header.TooltipText = column.Header.Text;
        FitRailText(column.Header, column.Header.Text, 64, 12);
        column.Empty.Text = Loc.Tr("rail.empty");
        if (RailFrozen(column))
        {
            // Compare the latest snapshot to the displayed one, never sum successive refreshes.
            var counts = column.Shown.ToDictionary(i => i.Id, i => i.Count);
            int added = items.Sum(i => Math.Max(0, i.Count - (counts.TryGetValue(i.Id, out int n) ? n : 0)));
            column.Waiting = items;
            column.Pending.Text = added > 0 ? Loc.TrF("rail.new", added) : "";
            column.Pending.TooltipText = column.Pending.Text;
            FitRailText(column.Pending, column.Pending.Text, 64, 12);
            column.Pending.Visible = added > 0;
            column.Header.Visible = added == 0;
            if (_railThaw.IsStopped()) _railThaw.Start();
            return;
        }

        column.Waiting = null;
        column.Pending.Hide();
        column.Pending.Text = "";
        column.Header.Show();
        column.Empty.Visible = items.Length == 0;
        if (column.Shown.SequenceEqual(items)) return;
        bool newTop = items.Length > 0 && !column.Shown.Any(i => Equals(i.Id, items[0].Id));
        foreach (var old in column.Shown)
            if (old.Id is StudioEvent studio) _studioMessageButtons.Remove(studio);
        foreach (var old in column.Buttons)
        {
            column.Rows.RemoveChild(old);
            old.QueueFree();
        }
        column.Shown = items;
        column.Buttons = new Button[items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var button = CreateRailIcon(item);
            button.MouseEntered += () => column.Hover = button;
            button.MouseExited += () =>
            {
                if (column.Hover != button) return;
                column.Hover = null;
                if (button.HasFocus()) button.ReleaseFocus();
            };
            column.Rows.AddChild(button);
            column.Buttons[i] = button;
            if (item.Id is StudioEvent studio) _studioMessageButtons[studio] = button;
        }
        if (newTop) column.Scroll.ScrollVertical = 0;
    }

    private void NavigateRail(InputEventKey key)
    {
        if (!CanUseDeskWindows || IsUIPanelOpen || Alive(spatialOverlay)) return;
        var viewport = GetViewport();
        var focus = viewport.GuiGetFocusOwner();
        if (key.Keycode == Key.F6 && key.ShiftPressed && !UiKeyboard.IsTextInput(focus))
        {
            _railHistoryButton.GrabFocus();
            viewport.SetInputAsHandled();
            return;
        }
        if (focus is not Button current || !_studioMessages.IsAncestorOf(current)) return;
        if (key.Keycode == Key.Escape)
        {
            HideRailPreview();
            current.ReleaseFocus();
        }
        else if (key.Keycode is Key.Enter or Key.KpEnter)
        {
            if (!key.Echo && !current.Disabled) current.EmitSignal(BaseButton.SignalName.Pressed);
        }
        else if (key.Keycode == Key.Tab)
        {
            var order = _decisionRail.Buttons.Concat(_newsRail.Buttons).Prepend(_railHistoryButton).ToArray();
            int next = Array.IndexOf(order, current) + (key.ShiftPressed ? -1 : 1);
            order[(next + order.Length) % order.Length].GrabFocus();
        }
        else if (key.Keycode is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            var column = current.GetParent() == _newsRail.Rows ? _newsRail : _decisionRail;
            int row = Array.IndexOf(column.Buttons, current);
            if (key.Keycode is Key.Left or Key.Right)
            {
                bool rtl = _studioMessages.IsLayoutRtl();
                column = (key.Keycode == Key.Left) != rtl ? _decisionRail : _newsRail;
                row = Math.Max(0, row);
            }
            else
            {
                if (current == _railHistoryButton && column.Buttons.Length == 0) column = _newsRail;
                row += key.Keycode == Key.Up ? -1 : 1;
            }
            if (row < 0 || column.Buttons.Length == 0) _railHistoryButton.GrabFocus();
            else column.Buttons[Math.Min(row, column.Buttons.Length - 1)].GrabFocus();
        }
        else return;
        viewport.SetInputAsHandled();
    }
}
