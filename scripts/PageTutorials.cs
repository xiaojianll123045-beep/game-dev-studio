using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private AcceptDialog _pageTutorial;
    private bool ReadingPageTutorial => IsInstanceValid(_pageTutorial) && _pageTutorial.Visible;

    private void ClosePageTutorial()
    {
        if (!IsInstanceValid(_pageTutorial)) return;
        _pageTutorial.Hide();
        _pageTutorial.QueueFree();
        _pageTutorial = null;
    }

    internal void RegisterPageTutorial(Control host, string id, string title, string text)
    {
        if (!IsInstanceValid(host) || string.IsNullOrWhiteSpace(text)) return;
        var panel = _openPanels.FirstOrDefault(p => p == host || p.IsAncestorOf(host));
        Control owner = panel ?? host;
        bool titleBar = owner is not Container;
        const string name = "PageTutorialHelp";
        var help = owner.HasMeta(name) ? owner.GetMeta(name).AsGodotObject() as Button : null;
        if (!IsInstanceValid(help) || help.IsQueuedForDeletion()) help = null;
        if (help != null && help.GetMeta("topic", "").AsString() == id) return;
        if (help == null)
        {
            help = new Button { Text = titleBar ? "" : Loc.Tr("page.help") };
            WorkspaceUi.ButtonStyle(help);
            help.Name = name;
            help.TooltipText = Loc.Tr("page.help");
            help.AccessibilityName = Loc.Tr("page.help");
            owner.AddChild(help);
            owner.SetMeta(name, help);
            if (titleBar)
            {
                help.Icon = GD.Load<Texture2D>("res://assets/icons/window-help.svg");
                help.IconAlignment = HorizontalAlignment.Center;
                help.VerticalIconAlignment = VerticalAlignment.Center;
                help.AddThemeFontSizeOverride("font_size", 1);
                foreach (string state in new[] { "normal", "hover", "pressed", "disabled" })
                {
                    var style = help.GetThemeStylebox(state);
                    style.SetContentMarginAll(2);
                }
                help.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
                float right = owner is DragPanel || panel != null ? 95 * UIScale : 5;
                help.OffsetLeft = -right - 34; help.OffsetRight = -right; help.OffsetTop = 5; help.OffsetBottom = 35;
                help.CustomMinimumSize = new(30, 28);
                var caption = owner.GetNodeOrNull<Label>("WindowTitle");
                if (caption != null) caption.OffsetRight = -right - 40;
                var headerHelp = help;
                Callable.From(() => {
                    if (!IsInstanceValid(headerHelp) || !IsInstanceValid(owner) || owner.IsQueuedForDeletion()) return;
                    var minimize = owner.FindChild("WindowMinimize", true, false) as Button;
                    if (minimize?.GetParent() is not Control header) { owner.MoveChild(headerHelp, -1); return; }
                    if (headerHelp.GetParent() != header) headerHelp.Reparent(header, false);
                    header.MoveChild(headerHelp, minimize.GetIndex());
                    if (header is Container)
                    {
                        headerHelp.CustomMinimumSize = minimize.GetCombinedMinimumSize();
                        headerHelp.SizeFlagsVertical = minimize.SizeFlagsVertical;
                        return;
                    }
                    void Align()
                    {
                        if (!IsInstanceValid(headerHelp)) return;
                        headerHelp.CustomMinimumSize = Vector2.Zero;
                        headerHelp.AnchorLeft = headerHelp.AnchorRight = minimize.AnchorLeft;
                        headerHelp.AnchorTop = headerHelp.AnchorBottom = minimize.AnchorTop;
                        headerHelp.OffsetLeft = minimize.OffsetLeft - 4 * UIScale - minimize.Size.X;
                        headerHelp.OffsetRight = minimize.OffsetLeft - 4 * UIScale;
                        headerHelp.OffsetTop = minimize.OffsetTop;
                        headerHelp.OffsetBottom = minimize.OffsetTop + minimize.Size.Y;
                        if (caption != null && header == owner) caption.OffsetRight = headerHelp.OffsetLeft - 6 * UIScale;
                    }
                    Align();
                    minimize.ItemRectChanged += Align;
                }).CallDeferred();
            }
            else if (owner is Container) { owner.MoveChild(help, 0); help.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd; }
            var link = help;
            link.Pressed += () => link.GetMeta("replay").AsCallable().Call();
            if (owner is DragPanel window) window.Activated += () => {
                if (IsInstanceValid(link) && link.HasMeta("offer_tutorial")) link.GetMeta("offer_tutorial").AsCallable().CallDeferred();
            };
        }
        help.SetMeta("topic", id);
        var button = help;
        void Show(bool automatic)
        {
            if (!IsInstanceValid(owner) || owner.IsQueuedForDeletion() || !IsInstanceValid(button) || button.IsQueuedForDeletion() || !button.IsVisibleInTree() ||
                (automatic && (!IsInstanceValid(host) || !host.IsVisibleInTree())) || button.GetMeta("topic").AsString() != id ||
                !HasStudioClock || _tutorialOfferPending || _tutorialOfferOpen || _gameOver) return;
            if (automatic && (!GlobalSettings.WindowGuidesEnabled || !_tutorialMgr.PageGuidesEnabled || _tutorialMgr.SeenPages.Contains(id) ||
                panel != null && !IsTopManagementPanel(panel))) return;
            if (ReadingPageTutorial) return;
            var popup = ShowPageGuide(owner, title, text);
            popup.SetMeta("guide_topic", id);
            if (popup.Visible) _tutorialMgr.SeenPages.Add(id);
        }
        help.SetMeta("replay", Callable.From(() => Show(false)));
        var offer = Callable.From(() => Show(true));
        help.SetMeta("offer_tutorial", offer);
        offer.CallDeferred();
    }

    private AcceptDialog ShowPageGuide(Control owner, string title, string text)
    {
        var popup = new AcceptDialog { Name = "PageTutorialPopup", Title = title, Borderless = true,
            Exclusive = true, Transient = true, Unresizable = true, WrapControls = false, OkButtonText = Loc.Tr("page.got_it") };
        const int corner = 14;
        popup.TransparentBg = true;
        popup.Transparent = true;
        var paper = Theme.Panel(WorkspaceUi.Paper, WorkspaceUi.Accent, corner, 1);
        paper.BorderWidthTop = 4;
        paper.ContentMarginLeft = paper.ContentMarginRight = 18;
        paper.ContentMarginTop = paper.ContentMarginBottom = 14;
        popup.Theme = new Godot.Theme();
        popup.Theme.SetStylebox("panel", "AcceptDialog", paper);
        popup.Theme.SetConstant("buttons_separation", "AcceptDialog", 14);
        owner.AddChild(popup);
        var backdrop = new CanvasLayer { Layer = 250, Visible = false };
        owner.AddChild(backdrop);
        var shade = new ColorRect { Color = new Color(.06f, .12f, .15f, .28f), MouseFilter = Control.MouseFilterEnum.Ignore };
        backdrop.AddChild(shade);
        shade.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        popup.VisibilityChanged += () => { if (IsInstanceValid(backdrop)) backdrop.Visible = popup.Visible; };
        popup.TreeExiting += () => { if (IsInstanceValid(backdrop)) { backdrop.Hide(); backdrop.QueueFree(); } };
        var rows = WorkspaceUi.Stack(12);
        popup.AddChild(rows);
        var band = new PanelContainer();
        var ink = Theme.Panel(WorkspaceUi.Ink, radius: corner - 1);
        ink.CornerRadiusBottomLeft = ink.CornerRadiusBottomRight = 0;
        ink.ExpandMarginLeft = ink.ExpandMarginRight = paper.ContentMarginLeft - 1;
        ink.ExpandMarginTop = paper.ContentMarginTop - paper.BorderWidthTop;
        ink.ExpandMarginBottom = 3;
        band.AddThemeStyleboxOverride("panel", ink);
        rows.AddChild(band);
        var header = new HBoxContainer();
        band.AddChild(header);
        var caption = WorkspaceUi.Text(title, 20, WorkspaceUi.Paper);
        caption.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        header.AddChild(caption);
        var close = WorkspaceUi.ActionButton("×", ClosePageTutorial);
        close.Name = "PageGuideClose";
        close.AddThemeFontSizeOverride("font_size", 22);
        close.TooltipText = close.AccessibilityName = Loc.Tr("ui.close");
        close.CustomMinimumSize = new(36, 36);
        header.AddChild(close);
        var scroll = new ScrollContainer { Name = "PageGuideScroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill, FollowFocus = true };
        rows.AddChild(scroll);
        var body = WorkspaceUi.Text(text, 16);
        body.Name = "PageGuideText";
        body.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        body.AddThemeConstantOverride("line_spacing", 4);
        scroll.AddChild(body);
        var accept = popup.GetOkButton();
        WorkspaceUi.ButtonStyle(accept, primary: true);
        accept.AddThemeFontSizeOverride("font_size", 14);
        popup.Confirmed += ClosePageTutorial;
        popup.Canceled += ClosePageTutorial;
        if (GlobalSettings.WindowGuidesEnabled)
        {
            var mute = popup.AddButton(Loc.Tr("ui.dont_notify_again"), true, "mute_page_guides");
            mute.Name = "MutePageGuides";
            WorkspaceUi.ButtonStyle(mute);
            mute.AddThemeFontSizeOverride("font_size", 14);
            popup.CustomAction += action => {
                if (action != "mute_page_guides" || _pageTutorial != popup) return;
                GlobalSettings.WindowGuidesEnabled = false;
                GlobalSettings.Save();
                ClosePageTutorial();
            };
        }
        _pageTutorial = popup;
        var viewport = owner.GetViewport();
        void Fit()
        {
            if (_pageTutorial != popup || popup.IsQueuedForDeletion()) return;
            var available = viewport.GetVisibleRect().Size * .92f;
            int width = Mathf.Min(540, Mathf.FloorToInt(available.X));
            float innerWidth = Mathf.Max(1, width - paper.GetMinimumSize().X);
            static float TextHeight(Label label, float width)
            {
                label.Size = new Vector2(width, 0);
                int lines = label.GetLineCount();
                return lines * label.GetLineHeight() + (lines - 1) * label.GetThemeConstant("line_spacing");
            }
            float titleHeight = TextHeight(caption, Mathf.Max(1, innerWidth - close.GetCombinedMinimumSize().X - header.GetThemeConstant("separation")));
            float height = paper.GetMinimumSize().Y + Mathf.Max(close.GetCombinedMinimumSize().Y, titleHeight) + rows.GetThemeConstant("separation")
                + TextHeight(body, Mathf.Max(1, innerWidth - scroll.GetVScrollBar().GetCombinedMinimumSize().X)) + popup.Theme.GetConstant("buttons_separation", "AcceptDialog") + accept.GetCombinedMinimumSize().Y;
            popup.PopupCenteredClamped(new Vector2I(width, Mathf.CeilToInt(height)), .92f);
        }
        viewport.SizeChanged += Fit;
        popup.TreeExiting += () => viewport.SizeChanged -= Fit;
        Fit();
        accept.GrabFocus();
        return popup;
    }

    internal void RegisterLesson(Control host, string id, string source)
    {
        string title, body;
        if (source.StartsWith("manual."))
        {
            title = Loc.Tr(source + ".title");
            body = Loc.Tr(source + ".purpose") + "\n\n" + Loc.Tr(source + ".steps");
        }
        else if (source.StartsWith("money."))
        {
            string key = MoneyGuide + source.Substring(6) + ".";
            title = Loc.Tr(key + "title");
            body = Loc.Tr(key + "flow") + "\n\n" + Loc.Tr(key + "cash");
        }
        else
        {
            title = Loc.Tr(source + ".title");
            body = Loc.Tr(source + ".body");
        }
        RegisterPageTutorial(host, id, title, body);
    }
}
