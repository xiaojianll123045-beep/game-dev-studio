using System;
using System.Collections.Generic;
using Godot;

public partial class StudioMenuHome : Control
{
    internal static Color Paper => UiTheme.Color("paper");
    internal static Color Ink => UiTheme.Color("ink");
    internal static Color Teal => UiTheme.Color("accent");
    internal static Color Line => UiTheme.Color("rule");
    internal static Color Amber => UiTheme.Color("warning_bg");
    private readonly List<Button> _icons = new();
    private Control _surface, _slideLayer;
    private Tween _slide;
#if DEBUG
    internal bool EntryPlaying => _slide != null;
#endif
    private int _entryFrame;
    private float _entryOffset;
    private ScrollContainer _scroll;
    private TextureRect _mark;
    private Panel _banner;
    private VBoxContainer _visualSide;
    private Button _company;
    internal static readonly Color Canvas = new("faf7ef"), Forest = new("20594f"), Deep = new("19333c"), Mint = new("e0ede1"), Gold = new("dba544");
    private MenuButton _start;
    private Button _play, _resume, _folder, _settings, _last;
    private Label _title, _indexTitle, _clock, _gesture;
    
    private Label _actionTitle;
    private static float M(string key) => StudioMenuWorkbench.Metric(key);
    private long _minute = -1;
    internal enum Glyph { Play, Resume, Folder, Settings, Mods, Dlc, Records, About, Exit, Gamepad, Console, Multiplayer, Feature }
    internal static StyleBoxFlat Box(Color fill, Color edge, int border = 1) => global::Theme.Panel(fill, edge, 4, border);

    internal void Build(Action newGame, Action resume, Action refreshSaveActions, Action folder, Action settings, Action mods, Action dlc,
        Action records, Action about, Action quit, Action minigames, Action multiplayer, Action featured, Action<string> company)
    {
        MouseFilter = MouseFilterEnum.Ignore;
        _scroll = new ScrollContainer { Name = "DesktopScroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        AddChild(_scroll);
        _scroll.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _scroll.OffsetBottom = -48;
        _surface = new Control { Name = "DesktopIcons", MouseFilter = MouseFilterEnum.Pass, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _scroll.AddChild(_surface);
        _slideLayer = new Control { Name = "MenuColumn", MouseFilter = MouseFilterEnum.Ignore };
        _surface.AddChild(_slideLayer);
        _slideLayer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _banner = new Panel { MouseFilter = MouseFilterEnum.Ignore };
        _banner.AddThemeStyleboxOverride("panel", global::Theme.Panel(new Color("faf7eff5"), new Color("ded9cb"), 16, 1));
        _slideLayer.AddChild(_banner);
        _mark = new TextureRect { Texture = GD.Load<Texture2D>("res://assets/boot/studio_mark.png"), MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered };
        AddChild(_mark);
        MoveChild(_mark, 0);
        _mark.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
        _mark.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _actionTitle = WorkspaceUi.Title(Loc.Tr("home.start"));
        _slideLayer.AddChild(_actionTitle);
        _title = WorkspaceUi.Title(Loc.Tr("menu.title"));
        _slideLayer.AddChild(_title);
        _indexTitle = WorkspaceUi.Title(Loc.Tr("home.tools_collections"));
        _slideLayer.AddChild(_indexTitle);
        foreach (var label in new[] { _title, _actionTitle, _indexTitle })
        {
            label.AddThemeColorOverride("font_color", Deep);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        }

        var bar = new PanelContainer { Name = "Taskbar" };
        var strip = Box(Canvas, new Color("d7ddd2"));
        strip.ContentMarginLeft = strip.ContentMarginRight = 14;
        strip.ContentMarginTop = strip.ContentMarginBottom = 2;
        bar.AddThemeStyleboxOverride("panel", strip);
        AddChild(bar);
        bar.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
        bar.OffsetTop = -48;
        var line = new HBoxContainer();
        line.AddThemeConstantOverride("separation", 14);
        bar.AddChild(line);
        _start = new MenuButton { Name = "Start", Text = Loc.Tr("home.start"), Flat = false, FocusMode = FocusModeEnum.All };
        WorkspaceUi.ButtonStyle(_start);
        UiIcons.ForButton(_start, "home", _start.Text);
        UiIcons.Ink(_start, Ink);
        _start.AddThemeColorOverride("icon_normal_color", Ink);
        line.AddChild(_start);
        _gesture = WorkspaceUi.Text(Loc.Tr("home.gesture"), 13, WorkspaceUi.Muted);
        _gesture.AutowrapMode = TextServer.AutowrapMode.Off;
        _gesture.ClipText = true;
        _gesture.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        line.AddChild(_gesture);
        var version = WorkspaceUi.Text("v" + ProjectSettings.GetSetting("application/config/version").AsString(), 13, WorkspaceUi.Muted);
        version.TextDirection = TextDirection.Ltr;
        version.AutowrapMode = TextServer.AutowrapMode.Off;
        line.AddChild(version);
        _clock = WorkspaceUi.Text("", 13);
        _clock.Name = "SystemClock";
        _clock.AutowrapMode = TextServer.AutowrapMode.Off;
        _clock.HorizontalAlignment = HorizontalAlignment.Right;
        _clock.TextDirection = TextDirection.Ltr;
        _clock.AddThemeConstantOverride("line_spacing", -3);
        line.AddChild(_clock);
        _start.GetPopup().AboutToPopup += () => refreshSaveActions();
        _start.GetPopup().IdPressed += id => _icons[(int)id].EmitSignal(BaseButton.SignalName.Pressed);

        _play = Shortcut(Loc.Tr("menu.new_game"), Glyph.Play, newGame, primary: true);
        _resume = Shortcut(Loc.Tr("menu.continue"), Glyph.Resume, resume);
        _folder = Shortcut(Loc.Tr("home.saves"), Glyph.Folder, folder);
        _settings = Shortcut(Loc.Tr("menu.settings"), Glyph.Settings, settings);
        Shortcut(Loc.Tr("multiplayer.title"), Glyph.Multiplayer, multiplayer);
        Shortcut(Loc.Tr("menu.dlc"), Glyph.Dlc, dlc);
        Shortcut(Loc.Tr("mod.title"), Glyph.Mods, mods);
        if (minigames != null) Shortcut(Loc.Tr("menu.minigames"), Glyph.Gamepad, minigames);
        Shortcut(RecordAlbumMenu.MenuTitle, Glyph.Records, records);
        Shortcut(Loc.Tr("ach.talent_zero_feature"), Glyph.Feature, featured);
        Shortcut(Loc.Tr("modui.console.menu"), Glyph.Console, ModConsole.Toggle);
        Shortcut(Loc.Tr("menu.about"), Glyph.About, about);
        Shortcut(Loc.Tr("menu.exit"), Glyph.Exit, quit);
        _company = WorkspaceUi.ActionButton("", () =>
        {
            if (!_company.Visible) return;
            _last = _company;
            company(_company.Text);
        });
        _company.Name = "CompanyProfile";
        _company.ClipText = true;
        _company.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _company.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        _company.Hide();
        _slideLayer.AddChild(_company);

        _visualSide = WorkspaceUi.Stack(UiTheme.Metric("gap_tight"));
        _visualSide.MouseFilter = MouseFilterEnum.Ignore;
        _surface.AddChild(_visualSide);
        var corner = StudioVisualPresentation.Mount(_visualSide, "menu_corner");
        var thanks = StudioVisualPresentation.Mount(_visualSide, "menu_thanks");
        void ReflowVisualCorner() => Callable.From(() =>
        {
            if (IsInsideTree() && !IsQueuedForDeletion()) Arrange();
        }).CallDeferred();
        _visualSide.MinimumSizeChanged += ReflowVisualCorner;
        corner.VisibilityChanged += ReflowVisualCorner;
        thanks.VisibilityChanged += ReflowVisualCorner;
        _surface.Resized += Arrange;
        _scroll.Resized += Arrange;
        var window = GetWindow();
        window.SizeChanged += Arrange;
        TreeExiting += () => window.SizeChanged -= Arrange;
        Arrange();
        _Process(0);
    }

    internal void SetSaveAvailable(bool enabled, string reason)
    {
        _resume.Disabled = !enabled;
        _resume.TooltipText = enabled ? _resume.Text : _resume.Text + "\n" + reason;
        _resume.AccessibilityDescription = reason ?? "";
        var caption = _resume.GetNode<Label>("ShortcutCaption");
        caption.AddThemeColorOverride("font_color", enabled ? Ink : WorkspaceUi.Muted);
        int index = _icons.IndexOf(_resume);
        var popup = _start.GetPopup();
        popup.SetItemDisabled(index, !enabled);
        popup.SetItemTooltip(index, reason ?? "");
    }

    internal void SetCompany(string name)
    {
        bool show = !string.IsNullOrWhiteSpace(name);
        bool changed = _company.Visible != show;
        _company.Text = _company.TooltipText = _company.AccessibilityName = name ?? "";
        _company.Visible = show;
        if (changed) Arrange();
    }

    internal void RestoreFocus() => (_last is { Disabled: false, Visible: true } ? _last : _play).GrabFocus();

    public override void _Process(double delta)
    {
        if (_slide != null)
        {
            // Keep the initial pose until the renderer has presented the menu.
            // Window focus can arrive after _Ready on a cold executable launch.
            if (GetWindow().HasFocus())
            {
                if (Engine.GetFramesDrawn() != _entryFrame)
                    _slide.CustomStep(Math.Min(delta, 1.0 / 30.0));
            }
        }
        var now = DateTime.Now;
        long minute = now.Ticks / TimeSpan.TicksPerMinute;
        if (_clock == null || minute == _minute) return;
        _minute = minute;
        _clock.Text = now.ToString("HH:mm\nyyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }

    internal void PlayEntry(bool returning = false)
    {
        FinishEntry();
        if (DisplayServer.GetName() == "headless") return;
        _entryFrame = Engine.GetFramesDrawn();
        SetEntryOffset(1f);
        _slide = CreateTween().SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        _slide.Pause(); // Advance only with bounded presentation steps, not loading time.
        _slide.TweenMethod(Callable.From<float>(SetEntryOffset), 1f, 0f, returning ? .36 : .18);
        _slide.Finished += () => { _slide = null; SetEntryOffset(0f); };
    }

    private void FinishEntry()
    {
        _slide?.Kill();
        _slide = null;
        SetEntryOffset(0f);
    }

    private void SetEntryOffset(float fraction)
    {
        _entryOffset = fraction;
        _slideLayer.Position = new Vector2(-(_banner.GetRect().End.X + 2f) * fraction, 0f);
    }

    private Button Shortcut(string text, Glyph glyph, Action open, bool primary = false)
    {
        var button = new Button { Name = glyph.ToString(), Text = text, TooltipText = text, AccessibilityName = text,
            ClipText = true, ClipContents = true, FocusMode = FocusModeEnum.All };
        WorkspaceUi.ButtonStyle(button, primary);
        global::Theme.ApplyButtonTextColor(button, Colors.Transparent);
        button.AddThemeColorOverride("font_disabled_color", Colors.Transparent);
        button.AddThemeColorOverride("font_outline_color", Colors.Transparent);
        int index = _icons.Count;
        bool directory = index >= 4;
        StyleBoxFlat Tile(Color fill, Color edge, int border = 1) => global::Theme.Panel(fill, edge, 10, border);
        button.AddThemeStyleboxOverride("normal", Tile(primary ? Forest : directory ? Canvas : Colors.White, primary ? Forest : directory ? Canvas : new Color("d4dbd1")));
        button.AddThemeStyleboxOverride("hover", Tile(primary ? new Color("307467") : Mint, Forest));
        var pressed = Tile(primary ? Deep : new Color("c5dbcc"), Deep, 2);
        button.AddThemeStyleboxOverride("pressed", pressed);
        button.AddThemeStyleboxOverride("hover_pressed", pressed);
        button.AddThemeStyleboxOverride("disabled", Tile(new Color("ebece5"), new Color("d9ddd4")));
        button.AddThemeStyleboxOverride("focus", Tile(Colors.Transparent, Gold, 3));
        int fontSize = (int)M(primary ? "featureSize" : directory ? "bodySize" : "supportSize");
        var caption = WorkspaceUi.Text(text, fontSize, primary ? Paper : Ink);
        if (!directory) caption.AddThemeFontOverride("font", UiTheme.Heading);
        caption.Name = "ShortcutCaption";
        caption.VerticalAlignment = VerticalAlignment.Center;
        caption.MaxLinesVisible = -1;
        caption.ClipText = true;
        caption.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        caption.MouseFilter = MouseFilterEnum.Ignore;
        button.AddChild(caption);
        caption.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        string symbol = glyph switch {
            Glyph.Play or Glyph.Resume => "play", Glyph.Folder => "folder", Glyph.Settings or Glyph.Mods => "tools",
            Glyph.Dlc => "project", Glyph.Records => "library", Glyph.Gamepad => "game",
            Glyph.Multiplayer => "people", Glyph.About => "text", Glyph.Console => "dev",
            Glyph.Feature => "market", _ => "close"
        };
        var icon = new TextureRect { Texture = UiIcons.Get(symbol, primary ? Colors.White : Forest, 40),
            MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered };
        button.AddChild(icon);
        icon.AnchorTop = icon.AnchorBottom = .5f;
        icon.OffsetTop = -10; icon.OffsetBottom = 10;
        icon.AnchorLeft = icon.AnchorRight = IsLayoutRtl() ? 1 : 0;
        icon.OffsetLeft = IsLayoutRtl() ? -34 : 14; icon.OffsetRight = IsLayoutRtl() ? -14 : 34;
        caption.OffsetLeft = IsLayoutRtl() ? 12 : 44;
        caption.OffsetRight = IsLayoutRtl() ? -44 : -12;
        // BaseButton handles release, drag cancellation, focus and ui_accept.
        // Ignore the second press of an OS double-click even if its interval is long.
        button.GuiInput += ev => {
            if (ev is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true, DoubleClick: true })
                button.AcceptEvent();
        };
        ulong nextActivation = 0;
        button.Pressed += () => {
            ulong now = Time.GetTicksMsec();
            if (button.Disabled || now < nextActivation) return;
            nextActivation = now + 301;
            _last = button;
            open();
        };
        _start.GetPopup().AddItem(text, _icons.Count);
        _icons.Add(button);
        _slideLayer.AddChild(button);
        return button;
    }

    private void Arrange()
    {
        if (_settings == null || _surface.Size.X < 1) return;
        float width = _surface.Size.X;
        float margin = width < M("compactWidth") ? M("compactMargin") : Mathf.Max(M("margin"), (width - M("pageWidth")) / 2);
        float page = Mathf.Max(1, width - 2 * margin);
        float physical = GetWindow().Size.X;
        float readability = Mathf.Clamp(1280f / Mathf.Max(1, physical), 1, 1.55f);
        void Place(Control control, float x, float y, float w, float h)
        {
            control.Position = new(IsLayoutRtl() ? width - margin - x - w : margin + x, y);
            control.Size = new(Mathf.Max(1, w), h);
        }
        float y = M("top"), gap = M("columnGap"), pad = M("inset");
        page = Mathf.Min(page, 430);
        margin = Mathf.Min(margin, 44);
        y = 24;
        float titleWidth = page - 2 * pad;
        _title.AddThemeFontSizeOverride("font_size", (int)M("compactTitleSize"));
        Place(_title, pad, y + pad, titleWidth, 1);
        y += pad + _title.GetCombinedMinimumSize().Y + 20;
        float cardWidth = page;
        margin += pad;
        page -= 2 * pad;
        void Heading(Label heading)
        {
            heading.AddThemeFontSizeOverride("font_size", (int)M("sectionSize"));
            Place(heading, 0, y, page, M("sectionLabelHeight"));
            y += heading.Size.Y + gap;
        }
        void Grid(int first, int end, int columns, float height)
        {
            height *= readability;
            float cell = (page - (columns - 1) * gap) / columns;
            for (int row = first; row < end; row += columns)
            {
                float rowHeight = height;
                int limit = Mathf.Min(row + columns, end);
                for (int i = row; i < limit; i++)
                {
                    var caption = _icons[i].GetNode<Label>("ShortcutCaption");
                    int size = Mathf.RoundToInt(M(i == 0 ? "featureSize" : i < 4 ? "supportSize" : "bodySize") * readability);
                    caption.AddThemeFontSizeOverride("font_size", size);
                    float textWidth = Mathf.Max(1, cell - 56);
                    _icons[i].Size = new(cell, height);
                    float measured = caption.GetThemeFont("font").GetMultilineStringSize(caption.Text,
                        HorizontalAlignment.Left, textWidth, size, brkFlags: TextServer.LineBreakFlag.Mandatory |
                        TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.Adaptive).Y;
                    float lineHeight = caption.GetLineHeight() + caption.GetThemeConstant("line_spacing");
                    rowHeight = Mathf.Max(rowHeight, Mathf.Max(Mathf.Ceil(measured * 1.25f), caption.GetLineCount() * lineHeight) + 12);
                }
                for (int i = row; i < limit; i++) Place(_icons[i], (i - row) * (cell + gap), y, cell, rowHeight);
                y += rowHeight + gap;
            }
        }
        _actionTitle.Hide();
        if (_company.Visible)
        {
            Place(_company, 0, y, page, 34);
            y += _company.Size.Y + gap;
        }
        Grid(0, 4, page >= 290 ? 2 : 1, 52);
        y += gap;
        Heading(_indexTitle);
        Grid(4, _icons.Count, page >= 290 ? 2 : 1, 40);
        margin -= pad;
        Place(_banner, 0, 24, cardWidth, y + pad - 24);
        float contentBottom = y + pad;
        if (_visualSide.GetCombinedMinimumSize().Y > 0)
        {
            // Reserve the clear corner opposite the menu; use normal scroll flow on narrow screens.
            float remaining = width - 2 * margin - cardWidth - gap;
            bool beside = remaining >= 224;
            float w = beside ? Mathf.Min(remaining, 280) : cardWidth;
            float cornerY = beside ? 24 : contentBottom + gap;
            float x = beside ? width - 2 * margin - w : 0;
            Place(_visualSide, x, cornerY, w, 0);
            contentBottom = Mathf.Max(contentBottom, cornerY + _visualSide.Size.Y + pad);
        }
        _surface.CustomMinimumSize = new(0, contentBottom);
        SetEntryOffset(_entryOffset);
    }

    public override void _Draw() => DrawRect(new Rect2(Vector2.Zero, Size), Canvas);
}
