using Godot;
using System;

public partial class GameManager
{
    private Panel _railPreview;
    private Button _railPreviewAnchor;
    private bool _railPreviewDecision;
    private Godot.Timer _railPreviewDelay;

    private void ShowRailPreview(Button anchor, RailItem item)
    {
        if (!Alive(anchor) || !anchor.IsVisibleInTree() || !Alive(_desktopShell) || item.Valid?.Invoke() == false) return;
        if (_railPreviewAnchor == anchor && Alive(_railPreview))
        {
            _railPreviewDelay.Stop();
            return;
        }

        HideRailPreview();
        var preview = _railPreview = new Panel { Name = "RailPreview", MouseFilter = Control.MouseFilterEnum.Stop };
        _railPreviewAnchor = anchor;
        _railPreviewDecision = item.Decision;
        Theme.ApplyPanel(preview, DeskPaper);
        // Keep the preview outside the scrolling column, below management windows.
        _desktopShell.AddChild(preview);
        UiEscape.Bind(preview, HideRailPreview);

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        preview.AddChild(scroll);
        scroll.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect, margin: 12);
        var body = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 7);
        scroll.AddChild(body);
        var accent = RailImpactColor(item.Impact);
        body.AddChild(new ColorRect { Color = accent, CustomMinimumSize = new(0, 4), MouseFilter = Control.MouseFilterEnum.Ignore });
        body.AddChild(StudioInboxText(Loc.Tr("rail." + item.Kind) + "  ·  " + Loc.Tr("rail." + item.Impact), 13, DeskSlate));
        body.AddChild(StudioInboxText(item.Title, 16, DeskInk));
        string summary = item.Summary?.Invoke();
        if (!string.IsNullOrWhiteSpace(summary)) body.AddChild(StudioInboxText(summary, 14, DeskInk));

        void Place()
        {
            if (_railPreview != preview || !Alive(anchor)) return;
            const float margin = 8;
            var toDesk = _desktopShell.GetGlobalTransform().AffineInverse();
            var rect = toDesk * _studioMessages.GetGlobalRect();
            float anchorY = (toDesk * anchor.GetGlobalRect()).Position.Y;
            float left = rect.Position.X - 2 * margin;
            float right = _desktopShell.Size.X - rect.End.X - 2 * margin;
            bool onLeft = left >= 240 || left >= right;
            float width = Mathf.Min(380, onLeft ? left : right);
            float bottom = _desktopShell.Size.Y - DeskNewsBottomInset - 42;
            if (width < 80 || bottom < 100) { HideRailPreview(); return; }
            float height = Mathf.Min(bottom - margin, Mathf.Clamp(body.GetCombinedMinimumSize().Y + 28, 112, 320));
            preview.Size = new(width, height);
            preview.Position = new(onLeft ? rect.Position.X - margin - width : rect.End.X + margin,
                Mathf.Clamp(anchorY, margin, bottom - height));
        }

        var delay = _railPreviewDelay = new Godot.Timer { OneShot = true, WaitTime = .18, IgnoreTimeScale = true };
        preview.AddChild(delay);
        delay.Timeout += () =>
        {
            if (_railPreview != preview) return;
            var hovered = GetViewport().GuiGetHoveredControl();
            if (hovered != null && (hovered == preview || preview.IsAncestorOf(hovered))) return;
            if (Alive(anchor) && (anchor.IsHovered() || anchor.HasFocus())) return;
            HideRailPreview();
        };
        preview.MouseEntered += delay.Stop;
        preview.MouseExited += () => DeferHideRailPreview(anchor);
        void AnchorExiting()
        {
            if (_railPreview == preview) HideRailPreview();
        }
        anchor.TreeExiting += AnchorExiting;
        _desktopShell.Resized += Place;
        preview.TreeExiting += () =>
        {
            if (IsInstanceValid(anchor)) anchor.TreeExiting -= AnchorExiting;
            if (IsInstanceValid(_desktopShell)) _desktopShell.Resized -= Place;
        };
        body.MinimumSizeChanged += Place;
        Place();
        Callable.From(Place).CallDeferred();
    }

    private void DeferHideRailPreview(Button anchor)
    {
        if (anchor == _railPreviewAnchor && Alive(_railPreviewDelay)) _railPreviewDelay.Start();
    }

    private bool RailPreviewActive(bool decision) => _railPreviewDecision == decision &&
        Alive(_railPreview) && _railPreview.IsVisibleInTree() && Alive(_railPreviewAnchor) && _railPreviewAnchor.IsVisibleInTree();

    private void HideRailPreview()
    {
        var preview = _railPreview;
        _railPreview = null;
        _railPreviewAnchor = null;
        _railPreviewDelay = null;
        if (!Alive(preview)) return;
        preview.Hide();
        preview.QueueFree();
    }

    private void ConfirmRailAction(string title, string detail, Action accept)
    {
        HideRailPreview();
        var dialog = new ConfirmationDialog
        {
            Name = "RailActionConfirmation", Title = title, Exclusive = true, Transient = true,
            OkButtonText = Loc.Tr("rail.confirm"), CancelButtonText = Loc.Tr("rail.cancel")
        };
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        dialog.AddChild(scroll);
        var text = new Label { Text = detail, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(text);
        AddChild(dialog);
        dialog.Confirmed += () => { dialog.QueueFree(); accept(); };
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCenteredClamped(new Vector2I(520, 260), .9f);
        dialog.GetCancelButton().GrabFocus();
    }
}
