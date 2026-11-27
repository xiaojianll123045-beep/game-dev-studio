using System;
using Godot;

public partial class GameManager
{
    private enum BusinessSection { Hub, Software, Exchange, Lottery, Packs }
    private static Color BusinessAccent(BusinessSection section) => section switch {
        BusinessSection.Software => DeskTeal, BusinessSection.Exchange => new("355a7b"),
        BusinessSection.Lottery => new("87532f"), BusinessSection.Packs => new("6f5135"), _ => DeskInk
    };
    private Action _refreshBusinessHeader;

    private static StyleBoxFlat BusinessSurface(Color fill, int horizontal, int vertical, int radius = 6)
    {
        var style = Theme.Panel(fill, null, radius);
        style.ContentMarginLeft = style.ContentMarginRight = horizontal;
        style.ContentMarginTop = style.ContentMarginBottom = vertical;
        return style;
    }

    private static void BusinessButtonColors(Button button, Color surface, Color ink)
    {
        button.AddThemeStyleboxOverride("normal", BusinessSurface(surface, 9, 5));
        button.AddThemeStyleboxOverride("hover", BusinessSurface(surface.Lerp(ink, .10f), 9, 5));
        button.AddThemeStyleboxOverride("pressed", BusinessSurface(surface.Lerp(ink, .19f), 9, 5));
        var ring = Theme.Panel(Colors.Transparent, new Color("c98732"), 6, 2);
        ring.DrawCenter = false;
        button.AddThemeStyleboxOverride("focus", ring);
        foreach (string state in new[] { "font_color", "font_focus_color", "font_hover_color", "font_pressed_color" })
            button.AddThemeColorOverride(state, ink);
        button.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
    }

    private VBoxContainer BusinessPage(string zh, string en, BusinessSection section = BusinessSection.Software, string viewKey = null)
    {
        string key = $"{section}/{en}/{viewKey}";
        bool staying = GodotObject.IsInstanceValid(_businessPanel) && !_businessPanel.IsQueuedForDeletion() && IsTopManagementPanel(_businessPanel);
        int scrollY = staying && key == _businessTitle ? _businessScroll.ScrollVertical : 0;
        var previous = staying ? _businessPanel.GetRect() : default;
        var panel = CreateManagementPanel(BusinessText(zh, en), false);
        if (staying) { panel.Position = previous.Position; panel.Size = previous.Size; }
        else if (section == BusinessSection.Hub)
        {
            panel.Size = panel.Size.Min(new Vector2(1040, 550));
            panel.Position = ((GetViewport().GetVisibleRect().Size - panel.Size) / 2).Round();
        }
        _businessPanel = panel;
        _businessTitle = key;
        _businessDaily = null;
        panel.TreeExiting += () => {
            if (_businessPanel != panel) return;
            _businessPanel = null; _businessScroll = null; _businessDaily = null; _refreshBusinessHeader = null;
        };
        panel.AddThemeStyleboxOverride("panel", Theme.Panel(new Color("f2f1e9"), DeskSlate, 9, 1, 5));
        var band = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        var bandStyle = Theme.Panel(BusinessAccent(section), null, 8);
        bandStyle.CornerRadiusBottomLeft = bandStyle.CornerRadiusBottomRight = 0;
        band.AddThemeStyleboxOverride("panel", bandStyle);
        panel.AddChild(band);
        band.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        band.OffsetBottom = 56;
        panel.DragZoneHeight = 55;
        var header = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        band.AddChild(header);
        header.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        header.OffsetLeft = 16; header.OffsetRight = -10;
        header.AddThemeConstantOverride("separation", 12);
        var title = new Label { Text = BusinessText(zh, en), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        Theme.ApplyLabel(title, 23, DeskPaper);
        header.AddChild(title);
        var status = new Label { Name = "AccountStatus", MouseFilter = Control.MouseFilterEnum.Ignore };
        Theme.ApplyLabel(status, 14, Colors.White);
        header.AddChild(status);
        var close = Theme.CreateButton("×", CloseAll);
        close.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        close.CustomMinimumSize = new(32, 32);
        close.TooltipText = BusinessText("关闭（Esc）", "Close (Esc)");
        BusinessButtonColors(close, new Color("e4ede7"), DeskInk);
        header.AddChild(close);

        var nav = new HBoxContainer(); panel.AddChild(nav);
        nav.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        nav.OffsetLeft = 12; nav.OffsetRight = -12; nav.OffsetTop = 64;
        nav.AddThemeConstantOverride("separation", 6);
        (string zh, string en, string shortZh, string shortEn, Action open)[] destinations = {
            ("经营总览", "Overview", "总览", "Home", ShowBusinessHub),
            ("软件工作台", "Software studio", "软件", "Studio", ShowSoftwareDesk),
            ("证券交易所", "Stock exchange", "证券", "Market", ShowExchangeDesk),
            ("彩票销售站", "Lottery counter", "彩票", "Tickets", ShowLotteryDesk),
            ("经营礼包", "Studio packs", "礼包", "Packs", ShowBusinessPacks)
        };
        var tabs = new Button[destinations.Length];
        for (int i = 0; i < tabs.Length; i++)
        {
            var dest = destinations[i]; var tab = Theme.CreateButton(BusinessText(dest.zh, dest.en), dest.open);
            bool active = (int)section == i;
            BusinessButtonColors(tab, active ? BusinessAccent(section) : new Color("e0e5df"), active ? Colors.White : DeskInk);
            tab.TooltipText = tab.Text; tab.CustomMinimumSize = new(0, 32);
            nav.AddChild(tab); tabs[i] = tab;
        }
        var sc = AddScroll(panel);
        sc.OffsetLeft = 16; sc.OffsetRight = -16; sc.OffsetTop = 108;
        sc.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        sc.FollowFocus = true;
        _businessScroll = sc;
        var page = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        page.AddThemeConstantOverride("separation", 9);
        if (section == BusinessSection.Hub) sc.AddChild(page);
        else
        {
            var sheet = new PanelContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
            sheet.AddThemeStyleboxOverride("panel", BusinessSurface(DeskPaper, 14, 12));
            sc.AddChild(sheet);
            sheet.AddChild(page);
        }
        if (scrollY > 0) sc.SetDeferred(ScrollContainer.PropertyName.ScrollVertical, scrollY);

        (int day, float money, bool paused, bool compact) last = (-1, 0, false, false);
        void UpdateHeader()
        {
            bool compact = panel.Size.X < 610;
            var current = (BusinessDay, _res.Money, Paused, compact);
            if (current == last) return;
            last = current;
            string clock = Paused ? BusinessText("已暂停", "Paused") : BusinessText("进行中", "Running");
            status.Text = compact ? $"D{BusinessDay}  ·  ¥{_res.Money:N0}" : BusinessText($"{clock}   ·   第 {BusinessDay} 天   /   资金 ¥{_res.Money:N0}", $"{clock}   ·   Day {BusinessDay}   /   Cash ¥{_res.Money:N0}");
            for (int i = 0; i < tabs.Length; i++)
            {
                var dest = destinations[i];
                tabs[i].Text = compact ? BusinessText(dest.shortZh, dest.shortEn) : BusinessText(dest.zh, dest.en);
            }
        }
        _refreshBusinessHeader = UpdateHeader;
        panel.Resized += UpdateHeader;
        UpdateHeader();
        return page;
    }
}
