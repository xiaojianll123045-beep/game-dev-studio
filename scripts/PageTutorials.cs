using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private AcceptDialog _pageTutorial;
    private bool PageGuideVisible => IsInstanceValid(_pageTutorial) && _pageTutorial.Visible;
    private bool ReadingPageTutorial => PageGuideVisible && _pageTutorial.HasFocus();

    private void ClosePageTutorial()
    {
        if (!IsInstanceValid(_pageTutorial)) return;
        _pageTutorial.Hide();
        _pageTutorial.QueueFree();
        _pageTutorial = null;
    }

    private static Button PageGuideButton(Control owner, string id, float scale, bool managed, bool rebind = false)
    {
        bool titleBar = owner is not Container;
        const string name = "PageTutorialHelp";
        var help = owner.HasMeta(name) ? owner.GetMeta(name).AsGodotObject() as Button : null;
        if (!IsInstanceValid(help) || help.IsQueuedForDeletion()) help = null;
        if (!rebind && help != null && help.GetMeta("topic", "").AsString() == id) return null;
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
                float right = owner is DragPanel || managed ? 95 * scale : 5;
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
                        headerHelp.OffsetLeft = minimize.OffsetLeft - 4 * scale - minimize.Size.X;
                        headerHelp.OffsetRight = minimize.OffsetLeft - 4 * scale;
                        headerHelp.OffsetTop = minimize.OffsetTop;
                        headerHelp.OffsetBottom = minimize.OffsetTop + minimize.Size.Y;
                        if (caption != null && header == owner) caption.OffsetRight = headerHelp.OffsetLeft - 6 * scale;
                    }
                    Align();
                    minimize.ItemRectChanged += Align;
                }).CallDeferred();
            }
            else if (owner is Container) { owner.MoveChild(help, 0); help.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd; }
            var link = help;
            link.Pressed += () => { if (link.HasMeta("replay")) link.GetMeta("replay").AsCallable().Call(); };
            if (owner is DragPanel window) window.Activated += () => {
                if (IsInstanceValid(link) && link.HasMeta("offer_tutorial")) link.GetMeta("offer_tutorial").AsCallable().CallDeferred();
            };
        }
        help.SetMeta("topic", id);
        help.Show();
        return help;
    }

    private void ClearIndustryPageGuide(Control host)
    {
        var panel = _openPanels.FirstOrDefault(p => p == host || p.IsAncestorOf(host));
        if (panel == null || !panel.HasMeta("PageTutorialHelp")) return;
        var help = panel.GetMeta("PageTutorialHelp").AsGodotObject() as Button;
        if (!IsInstanceValid(help) || help.GetMeta("topic", "").AsString() is not ("research_portfolio" or "diplomacy")) return;
        help.Hide();
        help.SetMeta("topic", "");
        help.RemoveMeta("offer_tutorial");
        help.RemoveMeta("replay");
        if (PageGuideVisible && _pageTutorial.GetParent() == panel) ClosePageTutorial();
    }

    internal static void RegisterMenuGuide(DragPanel owner, string id, string title, string text)
    {
        var button = PageGuideButton(owner, id, 1f, false);
        if (button == null) return;
        AcceptDialog current = null;
        void Show(bool automatic)
        {
            if (!IsInstanceValid(owner) || owner.IsQueuedForDeletion() || !owner.IsVisibleInTree() ||
                !IsInstanceValid(button) || !button.IsVisibleInTree() || IsInstanceValid(current) && current.Visible) return;
            if (automatic && (!GlobalSettings.WindowGuidesEnabled || GlobalSettings.SeenWindowGuides.Contains(id) ||
                UiKeyboard.IsTextInput(owner.GetViewport().GuiGetFocusOwner()))) return;
            current = ShowPageGuide(owner, title, text);
            current.SetMeta("guide_topic", id);
            if (current.Visible && GlobalSettings.SeenWindowGuides.Add(id)) GlobalSettings.Save();
        }
        var offer = Callable.From(() => Show(true));
        button.SetMeta("replay", Callable.From(() => Show(false)));
        button.SetMeta("offer_tutorial", offer);
        owner.VisibilityChanged += () => {
            if (owner.IsVisibleInTree()) offer.CallDeferred();
            else if (IsInstanceValid(current)) { current.Hide(); current.QueueFree(); current = null; }
        };
        offer.CallDeferred();
    }

    private void ClearWindowLesson(Control owner, string id)
    {
        if (!IsInstanceValid(owner) || !owner.HasMeta("PageTutorialHelp") ||
            owner.GetMeta("PageTutorialHelp").AsGodotObject() is not Button help || !IsInstanceValid(help) ||
            help.GetMeta("topic", "").AsString() != id) return;
        help.Hide();
        help.SetMeta("topic", "");
        help.RemoveMeta("offer_tutorial");
        help.RemoveMeta("replay");
        if (PageGuideVisible && _pageTutorial.GetParent() == owner) ClosePageTutorial();
    }

    internal void RegisterPageTutorial(Control host, string id, string title, string text)
        => RegisterPageTutorial(host, id, title, text, offerAutomatically: true);

    internal void RegisterPageTutorial(Control host, string id, string title, string text, bool offerAutomatically = true)
    {
        if (!IsInstanceValid(host) || string.IsNullOrWhiteSpace(text)) return;
        var panel = _openPanels.FirstOrDefault(p => p == host || p.IsAncestorOf(host));
        // Inline trade help must not replace the project window’s production/release topic.
        Control owner = id == "physical_distribution" && host is Container ? host : panel ?? host;
        if (PageGuideVisible && _pageTutorial.GetParent() == owner && _pageTutorial.GetMeta("guide_topic", "").AsString() != id)
            ClosePageTutorial();
        // Rebind rebuilt industry cards without offering a popup during a background refresh.
        bool refreshing = id is ("research_portfolio" or "diplomacy") && owner.HasMeta("PageTutorialHelp") &&
            owner.GetMeta("PageTutorialHelp").AsGodotObject() is Button previous && IsInstanceValid(previous) &&
            previous.GetMeta("topic", "").AsString() == id;
        var button = PageGuideButton(owner, id, UIScale, panel != null, rebind: true);
        if (button == null) return;
        // A queued offer can outlive its page, even when the next binding uses the same topic.
        long revision = button.GetMeta("guide_revision", 0).AsInt64() + 1;
        button.SetMeta("guide_revision", revision);
        void Show(bool automatic)
        {
            if (!IsInstanceValid(owner) || owner.IsQueuedForDeletion() || !IsInstanceValid(button) || button.IsQueuedForDeletion() || !button.IsVisibleInTree() ||
                (automatic && (button.GetMeta("guide_revision").AsInt64() != revision || !IsInstanceValid(host) || !host.IsVisibleInTree())) || button.GetMeta("topic").AsString() != id ||
                !HasStudioClock || _gameOver) return;
            if (automatic && (UiKeyboard.IsTextInput(owner.GetViewport().GuiGetFocusOwner()) || ImportantEventWaiting)) return;
            if (automatic && (!GlobalSettings.WindowGuidesEnabled || !_tutorialMgr.PageGuidesEnabled || _tutorialMgr.SeenPages.Contains(id) ||
                panel != null && !IsTopManagementPanel(panel))) return;
            // The spotlight already teaches these exact controls. Other first-visit pages still honor the player's preference.
            if (automatic && _tutorialMgr.Active && (TeachingFirstContract && id is ("more" or "contracts" or "contract_team") ||
                id == "ledger" && _tutorialMgr.Current is (TutorialManager.Chapter.Resources or TutorialManager.Chapter.Finance))) return;
            if (PageGuideVisible || automatic && owner is Container && id == "physical_distribution" &&
                panel != null && panel.HasMeta("PageTutorialHelp") && panel.GetMeta("PageTutorialHelp").AsGodotObject() is Button other &&
                IsInstanceValid(other) && !_tutorialMgr.SeenPages.Contains(other.GetMeta("topic", "").AsString())) return;
            if (Alive(_tutorialSpotlight)) _tutorialSpotlight.Hide();
            if (Alive(_tutorialMask)) _tutorialMask.Hide();
            var popup = _pageTutorial = ShowPageGuide(owner, title, text);
            popup.SetMeta("guide_topic", id);
            if (popup.Visible) _tutorialMgr.SeenPages.Add(id);
        }
        button.SetMeta("replay", Callable.From(() => Show(false)));
        if (!offerAutomatically)
        {
            if (button.HasMeta("offer_tutorial")) button.RemoveMeta("offer_tutorial");
            return;
        }
        var offer = Callable.From(() => Show(true));
        button.SetMeta("offer_tutorial", offer);
        if (!refreshing) offer.CallDeferred();
    }

    private static AcceptDialog ShowPageGuide(Control owner, string title, string text)
    {
        var popup = new AcceptDialog { Name = "PageTutorialPopup", Title = title, Borderless = true,
            Exclusive = false, Transient = true, Unresizable = true, WrapControls = false, OkButtonText = Loc.Tr("page.got_it") };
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
        // Non-exclusive paper card; no full-screen backdrop.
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
        void CloseGuide()
        {
            if (!IsInstanceValid(popup) || popup.IsQueuedForDeletion()) return;
            popup.Hide();
            popup.QueueFree();
        }
        var close = WorkspaceUi.ActionButton("×", CloseGuide);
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
        scroll.MouseForcePassScrollEvents = false;
        var bar = scroll.GetVScrollBar();
        var navigation = new HBoxContainer { Name = "PageGuideNavigation", Visible = false };
        rows.AddChild(navigation);
        void Browse(Key key)
        {
            // Keep one line in view so the reader can pick up where the last page ended.
            double step = Math.Max(bar.Page / 2, bar.Page - body.GetLineHeight() - body.GetThemeConstant("line_spacing"));
            bar.Value = key switch
            {
                Key.Home => 0, Key.End => bar.MaxValue - bar.Page,
                Key.Pageup => bar.Value - step, _ => bar.Value + step
            };
        }
        Button Arrow(string name, string symbol, Key key)
        {
            var button = WorkspaceUi.ActionButton(symbol, () => Browse(key));
            button.Name = name;
            button.CustomMinimumSize = new(44, 32);
            button.TooltipText = button.AccessibilityName = OS.GetKeycodeString(key);
            navigation.AddChild(button);
            return button;
        }
        var up = Arrow("PageGuideUp", "↑", Key.Pageup);
        var progress = WorkspaceUi.Progress(0);
        progress.Name = "PageGuideProgress";
        progress.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        progress.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        navigation.AddChild(progress);
        var down = Arrow("PageGuideDown", "↓", Key.Pagedown);
        void UpdateReading()
        {
            double end = bar.MaxValue - bar.Page;
            navigation.Visible = bar.Page > 0 && end > 0;
            progress.Value = end > 0 ? 100 * bar.Value / end : 0;
            up.Disabled = bar.Value <= 0;
            down.Disabled = bar.Value >= end;
        }
        bar.Changed += UpdateReading;
        bar.ValueChanged += _ => UpdateReading();
        popup.WindowInput += input => {
            if (input is not InputEventKey key || key.Keycode is not (Key.Pageup or Key.Pagedown or Key.Home or Key.End)) return;
            popup.SetInputAsHandled();
            if (key.Pressed && navigation.Visible) Browse(key.Keycode);
        };
        var accept = popup.GetOkButton();
        WorkspaceUi.ButtonStyle(accept, primary: true);
        accept.AddThemeFontSizeOverride("font_size", 14);
        popup.Confirmed += CloseGuide;
        popup.Canceled += CloseGuide;
        if (GlobalSettings.WindowGuidesEnabled)
        {
            var mute = popup.AddButton(Loc.Tr("ui.dont_notify_again"), true, "mute_page_guides");
            mute.Name = "MutePageGuides";
            WorkspaceUi.ButtonStyle(mute);
            mute.AddThemeFontSizeOverride("font_size", 14);
            popup.CustomAction += action => {
                if (action != "mute_page_guides" || popup.IsQueuedForDeletion()) return;
                GlobalSettings.WindowGuidesEnabled = false;
                GlobalSettings.Save();
                CloseGuide();
            };
        }
        var viewport = owner.GetViewport();
        void Fit()
        {
            if (!IsInstanceValid(popup) || popup.IsQueuedForDeletion()) return;
            // Measure without the navigation row after a resize; it must not create its own overflow.
            navigation.Hide();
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
            string steps = source == "manual.first_game" ? TutorialProjectGuide : Loc.Tr(source + ".steps");
            body = Loc.Tr(source + ".purpose") + "\n\n" + steps;
        }
        else if (source.StartsWith("tut.window."))
        {
            string topic = source.Substring("tut.".Length);
            title = TutorialText(topic, "title");
            body = TutorialText(topic, "body");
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
