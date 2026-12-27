#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

// Debug-only scene. Synthetic fixtures supplement (never replace) the actual career pages.
public partial class TermHoverProbe : Node
{
    private const string ScenePath = "res://dev_tests/term_hover/probe.tscn";
    private const ulong Seed = 198019;
    private const int OpeningYear = 2010;
    private const string Economy = "USA";
    private GameManager game;
    private string layout;
    private string checkpoint = "boot";
    private Window Root => GetTree().Root;

    public override async void _Ready()
    {
        try
        {
            CheckIsolation();
            layout = OS.GetCmdlineUserArgs().Single(x => x is "narrow" or "wide");
            await Boot();
            await Pages();
            await Fixtures();
            await Languages();
            Need(!SteamManager.Initialized && game.GameMonth == 0, "unexpected profile or clock state");
            Log($"PASS {layout}");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"TERM_HOVER FAIL {layout} checkpoint={checkpoint} {error}");
            if (Alive(game))
            {
                try { await Capture("failure"); } catch (Exception captureError) { GD.PrintErr(captureError.Message); }
            }
            GetTree().Quit(1);
        }
    }

    private void CheckIsolation()
    {
        Need(SceneFilePath == ScenePath && DisplayServer.GetName() != "headless" && SteamManager.QaIsolationActive && !SteamManager.Initialized,
            "isolated graphical Debug runner required");
        var profile = Path.GetFullPath(OS.GetEnvironment("APPDATA"));
        var cache = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot"));
        var user = Path.GetFullPath(OS.GetUserDataDir());
        Need(string.Equals(Path.GetDirectoryName(profile), cache, StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(profile).StartsWith("term-hover-qa-", StringComparison.Ordinal) &&
            user.StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
            StudioSaveLibrary.List().Count == 0, "fresh isolated profile required");
        Log($"PROFILE {user} mvid={typeof(GameManager).Module.ModuleVersionId}");
    }

    private async Task Boot()
    {
        GlobalSettings.EnsureLoaded();
        GlobalSettings.Language = 0;
        GlobalSettings.UIScale = 1;
        GlobalSettings.DisplayMode = 0;
        GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        GlobalSettings.CustomSavePath = "";
        Loc.InitBoot();
        Need(!Loc.CatalogReady && Loc.CurrentLangCode == "zh", "expected boot-only catalogue");
        await Frames(2);
        bool resumed = false;
        FirstLaunchNotice.Show(this, () => resumed = true);
        await Frames(12);
        int bootVersion = TermLexicon.Version;
        string caption = Loc.Tr("boot.ea_notice.confirm");
        Need(caption != "boot.ea_notice.confirm" && TermLexicon.Find("操作系统").Single().Title.Contains("操作系统"), "boot strings");
        await Capture("notice");
        await Click(Visible<Button>(this).Single(b => b.Text == caption));
        await Until(() => resumed, "initial notice closed");
        Loc.Init();
        Loc.SetLang(0);
        Need(Loc.CatalogReady && TermLexicon.Version > bootVersion, "boot index survived catalogue load");
        Log($"BOOT catalogue={bootVersion}->{TermLexicon.Version}");
        var requested = layout == "narrow" ? new Vector2I(750, 500) : new Vector2I(1440, 900);
        GD.Seed(Seed);
        game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.SetIndustryReplaySeed(Seed);
        string region = EconomicRegionCatalog.ForEconomy(Economy);
        game.SetCareerOpening(OpeningYear, region, WorldOpening.For(OpeningYear).Area(region).StandardCash, Economy);
        game.Founder.HasCreated = true;
        game.Founder.CompanyName = "百科回归工作室";
        game.Paused = true;
        await Frames(1);
        Root.AddChild(game);
        GetTree().CurrentScene = game;
        ulong bootStarted = Time.GetTicksMsec();
        await Until(() => Visible<Control>(game, "CompanySummary").Any(), "studio HUD built", 240_000);
        Log($"BOOT hudBuiltMs={Time.GetTicksMsec() - bootStarted}");
        game.SetStudioClockPaused(true);
        game.CloseAll();
        await Frames();
        if (Visible<Button>(game, "DeclineTutorial").FirstOrDefault() is { } decline) await Click(decline);
        Root.Mode = Window.ModeEnum.Windowed;
        Root.MinSize = new(640, 480);
        Root.Size = requested;
        if (layout == "narrow") Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        await Frames(18);
        game.Paused = true;
        await Frames(2);
        Need(game.Paused && game.GameMonth == 0, $"studio clock must be paused at the opening checkpoint, paused={game.Paused} month={game.GameMonth}");
        Need(Root.Size == requested && Loc.CurrentLangCode == "zh" && !SteamManager.Initialized,
            $"unexpected launch setup, got {Root.Size}, wanted {requested}");
        Log($"VIEW {layout} physical={Root.Size} logical={Root.GetVisibleRect()} scale={Root.ContentScaleMode}");
        Need(Root.GetNodeOrNull<CanvasLayer>("TermHover") != null, "global hover layer installed");
    }

    private async Task DevelopmentCenter()
    {
        game.CloseAll();
        await Frames(10);
        checkpoint = "desktop";
        var business = Visible<Button>(game, "IndustryProductionAction").SingleOrDefault();
        if (business == null)
        {
            var rail = Find<Control>(game, "CompanyRail");
            var drawer = Visible<Button>(rail).Single(b => b.Text == "经营中心");
            await Click(drawer);
        }
        checkpoint = "business";
        await Until(() => Visible<Button>(game, "IndustryProductionAction").Any(), "business creates production action");
        business = Find<Button>(game, "IndustryProductionAction");
        Need(business.Text == "开发游戏", $"unexpected business action {business.Text}");
        await Reveal(business, Visible<ScrollContainer>(game, "IndustryOperatingDesk").Single());
        await Click(business);
        checkpoint = "development-center";
        await Until(() => Visible<Button>(game, "DevelopmentNewProject").Any(), "development center new project");
        var initial = Visible<Button>(game).Last(b => b.Text == "操作系统");
        await Frames(25);
        Log($"REBUILD originalLive={On(initial)} current={Visible<Button>(game).Last(b => b.Text == "操作系统").Name}");
    }

    private async Task Pages()
    {
        await DevelopmentCenter();
        var osButton = Visible<Button>(game).Last(b => b.Text == "操作系统");
        int presses = 0;
        osButton.Pressed += () => presses++;
        await Hover(Box(osButton).GetCenter(), TermLexicon.Find(osButton.Text).Single());
        await Click(osButton);
        Need(!On(Card) && presses == 1, $"development center press count={presses} staleCard={On(Card)}");
        Log("PRESS hovered OS button dispatched once");
        checkpoint = "os-lab";
        await Until(() => Top<Control>("OsProjectStageCard") != null, "OS lab stage card");
        await Frames(20);
        await Capture("os-first");
        await RealTerm(Top<Control>("OsProjectStageCard"), "os-card");
        await DevelopmentCenter();
        await Click(Find<Button>(game, "DevelopmentNewProject"));
        checkpoint = "project";
        await Until(() => Top<NewGameWizard>("DevelopmentGameWizard") != null, "ordinary project wizard");
        await Frames(15);
        var wizard = Top<NewGameWizard>("DevelopmentGameWizard");
        Need(wizard.CurrentPage == 1, "concept page");
        await Capture("project-first");
        await RealTerm(wizard, "project-card");
        foreach (string sample in new[] { "射击", "校园" })
        {
            var button = Visible<Button>(wizard).Single(b => b.Text == sample);
            var choices = Visible<Button>(button.GetParent()).Where(b => b.ButtonGroup == button.ButtonGroup).ToArray();
            var misses = choices.Where(b => !TermLexicon.Find(b.Text).Any(m => m.Start == 0 && m.Length == b.Text.Length)).ToArray();
            Log($"CHOICES {sample} covered={choices.Length - misses.Length}/{choices.Length} misses={string.Join(",", misses.Select(b => b.Text))}");
            Need(misses.Length == 0, "uncovered project choices");
            Need(choices.All(b => Crop(b, out _)), $"clipped choice in group {sample}");
            await CheckChoiceInk(button);
            await Hover(Box(button).GetCenter(), TermLexicon.Find(sample).Single());
            await Capture(sample == "射击" ? "genre" : "theme");
            await Leave();
        }
        var nameField = Find<LineEdit>(wizard, "ProjectName");
        if (!Crop(nameField, out _)) await Reveal(nameField, Ancestors(nameField).OfType<ScrollContainer>().First());
        await Edit(Find<LineEdit>(wizard, "ProjectName"), "HoverQA");
        await Click(Find<Button>(wizard, "WizardPrimary"));
        await Until(() => wizard.CurrentPage == 2, "wizard market page");
        Need(!On(Card), "old card survived page change");
        await Click(Find<Button>(wizard, "WizardBack"));
        Need(wizard.CurrentPage == 1 && Find<LineEdit>(wizard, "ProjectName").Text == "HoverQA", "wizard back/edit");
        game.CloseAll();
        await Frames(10);
        checkpoint = "encyclopedia";
        foreach (bool down in new[] { true, false })
        {
            using var key = new InputEventKey { Keycode = Key.F1, PhysicalKeycode = Key.F1, Pressed = down };
            Root.PushInput(key, true);
        }
        await Until(() => Top<LineEdit>("EncyclopediaSearch") != null, "F1 opens encyclopedia");
        await Frames(12);
        var search = Top<LineEdit>("EncyclopediaSearch");
        foreach (string word in new[] { "操作系统", "指令集", "ISA", "默契度", "承接外包", "委外开发" })
        {
            await Edit(search, word);
            await Frames();
            var index = game.GetNode<EncyclopediaManager>("EncyclopediaManager");
            var expected = TermLexicon.Find(word).Single();
            var article = Top<RichTextLabel>("EncyclopediaArticle").GetParsedText();
            Need(index.Search(word).Any() && article.Contains(expected.Description), $"wrong article for {word}: {article}");
            Log($"SEARCH word={word} title={expected.Title} article={article.Length}");
        }
        await Capture("encyclopedia");
        game.CloseAll();
        await Frames(10);
    }

    private async Task RealTerm(Control page, string capture)
    {
        var options = Visible<Control>(page).Where(c => c is Label or Button && c is not HoverHintText &&
            string.IsNullOrEmpty(c.TooltipText) && Crop(c, out _)).ToArray();
        var targets = options.SelectMany(c => {
            string text = TermTextLayout.GetText(c);
            using var measure = TermTextLayout.Create(c, text);
            return TermLexicon.Find(text).SelectMany(m => measure.Measure(m.Start, m.Length)
                .Where(r => r.HasArea()).Select(r => (c, m, box: c.GetGlobalTransformWithCanvas() * r))).ToArray();
        }).OrderByDescending(x => x.m.Length).ToArray();
        Log($"COVER page={checkpoint} candidates={options.Length} words={targets.Length} unique={targets.Select(t => t.m.Title).Distinct().Count()} text={string.Join(",", targets.Select(t => t.m.Title).Distinct().Take(30))}");
        Need(targets.Length > 0, $"no first-screen terms: {string.Join(",", options.Select(TermTextLayout.GetText))}");
        var hit = targets.First();
        Log($"TARGET node={hit.c.GetPath()} source={TermTextLayout.GetText(hit.c)}");
        await Hover(hit.box.GetCenter(), hit.m);
        await Capture(capture);
        await Leave();
    }

    private PanelContainer Card => Root.GetNodeOrNull<PanelContainer>("TermHover/TermHoverCard");

    private void Move(Vector2 point)
    {
        using var motion = new InputEventMouseMotion { GlobalPosition = point, Position = point };
        Root.PushInput(motion, true);
    }

    private async Task Leave()
    {
        Move(new Vector2(8, 8));
        await Frames(3);
        Need(!On(Card), "card survived departure");
    }

    private async Task Hover(Vector2 point, TermLexicon.Match expected, bool? above = null)
    {
        ulong start = Time.GetTicksMsec();
        Move(point);
        await Frames(2);
        Need(!On(Card), $"no delay after moving to {point}");
        while (!On(Card) && Time.GetTicksMsec() - start < 1800)
        {
            Move(point); // stationary viewport motion; do not move the desktop cursor
            await Frames(1);
        }
        Need(On(Card), $"no hover {expected.Title} at {point}, owner={Root.GuiGetHoveredControl()?.Name}");
        ulong ms = Time.GetTicksMsec() - start;
        var first = Box(Card);
        Need(Root.GetVisibleRect().Grow(1).Encloses(first) && !first.HasPoint(point), $"bad first frame {first}");
        await Frames(3);
        Need(ms >= 700 && ms < 1550, $"wrong delay {ms}ms");
        var title = Find<Label>(Card, "TermTitle");
        var body = Find<Label>(Card, "TermDescription");
        var rect = Box(Card);
        Need(first == rect, $"card jumped from {first} to {rect}");
        Log($"HOVER page={checkpoint} xy={point} delayMs={ms} title={title.Text} length={body.Text.Length} card={rect}");
        Need(title.Text == expected.Title && body.Text == expected.Description && body.Text.Length > 0, $"wrong text {title.Text}/{body.Text}, expected {expected.Title}/{expected.Description}");
        Need(Root.GetVisibleRect().Grow(1).Encloses(rect) && !rect.HasPoint(point), "clipped or overlapping card");
        if (above.HasValue) Need(above.Value ? rect.End.Y < point.Y : rect.Position.Y > point.Y, "wrong edge placement");
        Need(Card.MouseFilter == Control.MouseFilterEnum.Ignore, "card blocks input");
    }

    private async Task Quiet(Vector2 point, string reason)
    {
        Move(point);
        ulong start = Time.GetTicksMsec();
        do { await Frames(1); Need(!On(Card), reason); } while (Time.GetTicksMsec() - start < 1050);
        Log($"QUIET {reason} xy={point} owner={Root.GuiGetHoveredControl()?.Name}");
    }

    // Character bounds are read directly from Godot for the fixture, not the production layout helper.
    private static Rect2 Glyph(Label label, int i) => label.GetGlobalTransformWithCanvas() * label.GetCharacterBounds(i);

    private async Task CheckChoiceInk(Button button)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = Root.GetTexture().GetImage();
        var scale = new Vector2(image.GetWidth(), image.GetHeight()) / Root.GetVisibleRect().Size;
        Rect2 box = Box(button), visible = box.Intersection(Box(Ancestors(button).OfType<ScrollContainer>().First()));
        var tail = new Rect2(box.Position.X + 5, box.GetCenter().Y + 4, box.Size.X - 10, box.Size.Y / 2 - 4);
        int runs = Strokes(image, scale, visible.Intersection(tail), 0);
        Log($"DASH choice={button.Text} box={box} visible={visible} runs={runs}");
        Need(runs >= 2, $"missing visible dashed ink for {button.Text}");
    }

    private async Task CheckInk(Label line, Label plain)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = Root.GetTexture().GetImage();
        var scale = new Vector2(image.GetWidth(), image.GetHeight()) / Root.GetVisibleRect().Size;
        int Runs(Label label, int first, int last) => Strokes(image, scale, Glyph(label, first).Merge(Glyph(label, last)), 2);
        int left = Runs(line, 0, 3), right = Runs(line, 4, 6), none = Runs(plain, 0, 6);
        Log($"DASH scaled={scale} left={left} right={right} plain={none}");
        Need(left >= 3 && right >= 3 && none == 0, "expected separate dashed runs only on terms");
    }

    private static int Strokes(Image image, Vector2 scale, Rect2 area, int padding)
    {
        int max = 0;
        for (int y = (int)(area.Position.Y * scale.Y); y < (int)((area.End.Y + padding) * scale.Y); y++)
        {
            int runs = 0;
            bool previous = false;
            for (int x = (int)(area.Position.X * scale.X); x < (int)(area.End.X * scale.X); x++)
            {
                Color p = image.GetPixel(x, y);
                bool ink = p.G - p.R > .025f && p.B - p.R > .015f;
                if (ink && !previous) runs++;
                previous = ink;
            }
            max = Math.Max(max, runs);
        }
        return max;
    }

    private ColorRect Sheet()
    {
        var layer = new CanvasLayer { Layer = 211 };
        game.AddChild(layer);
        var sheet = new ColorRect { Size = Root.GetVisibleRect().Size, Color = Colors.White };
        layer.AddChild(sheet);
        return sheet;
    }

    private static Label Sample(Control parent, string text, float x, float y)
    {
        var l = new Label { Position = new(x, y), Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        l.AddThemeColorOverride("font_color", Colors.Black);
        l.AddThemeFontSizeOverride("font_size", 20);
        parent.AddChild(l);
        return l;
    }

    private async Task Fixtures()
    {
        checkpoint = "fixture";
        var sheet = Sheet();
        var line = Sample(sheet, "操作系统指令集操作系统", 35, 265);
        var plain = Sample(sheet, "今天阳光很明媚", 35, 315);
        var words = TermLexicon.Find(line.Text);
        Need(words.Select(w => w.Start).SequenceEqual(new[] { 0, 4, 7 }) && words[0].Title == words[2].Title &&
            words[0].Title != words[1].Title, "adjacent and repeated matches");
        Need(TermLexicon.Find("🐾主机操作系统").Single() is { Start: 2, Length: 6 }, "longest match, UTF-16 offsets");
        Need(TermLexicon.Find(plain.Text).Count == 0 && TermLexicon.Find("COST DISABLE OS_tag").Count == 0, "ordinary text and identifiers");
        await Leave();
        await Frames(8);
        await CheckInk(line, plain);
        await Capture("dashes");
        await Hover(Glyph(line, 1).GetCenter(), words[0], true);
        await Hover(Glyph(line, 5).GetCenter(), words[1], true);
        await Hover(Glyph(line, 9).GetCenter(), words[2], true);
        await Leave();
        await Quiet(Glyph(plain, 1).GetCenter(), "ordinary text");
        var block = new ColorRect { Color = Colors.Gray, Position = line.Position, Size = line.Size };
        sheet.AddChild(block);
        await Frames();
        await Quiet(Glyph(line, 1).GetCenter(), "covered label");
        block.QueueFree();
        await Frames();
        await Hover(Glyph(line, 1).GetCenter(), words[0]);
        line.Text = plain.Text;
        await Frames();
        Need(!On(Card), "changed text left stale card");

        checkpoint = "aliases";
        line.Text = "化学值 默契值 默契度 承接外包 委外开发";
        await Frames();
        var variants = TermLexicon.Find(line.Text);
        Need(variants.Select(m => m.Start).SequenceEqual(new[] { 0, 4, 8, 12, 17 }) &&
            variants.Select(m => m.Length).SequenceEqual(new[] { 3, 3, 3, 4, 4 }), "overlapping or missing alias");
        Need(variants.Take(3).All(m => m.Title == "化学值" && m.Description == variants[0].Description) &&
            variants[3].Description.Contains("收款") && variants[4].Description.Contains("付费"), "wrong direction or chemistry");
        await Capture("aliases");
        foreach (var variant in variants) await Hover(Glyph(line, variant.Start + 1).GetCenter(), variant);
        await Leave();
        checkpoint = "clipping";
        var clip = new Control { ClipContents = true, Size = new(90, 45), Position = new(35, 120) };
        sheet.AddChild(clip);
        var child = Sample(clip, "操作系统　指令集", 0, 0);
        await Frames();
        await Quiet(Glyph(child, 6).GetCenter(), "clipped term");
        await Hover(Glyph(child, 1).GetCenter(), words[0]);
        clip.Hide();
        await Frames();
        Need(!On(Card), "hidden parent left stale card");
        line.Hide();
        var wrap = Sample(sheet, "操作系统", 350, 225);
        wrap.AutowrapMode = TextServer.AutowrapMode.Arbitrary;
        await Frames();
        wrap.Size = new(45, 100);
        await Frames();
        Need(Glyph(wrap, 0).Position.Y < Glyph(wrap, 3).Position.Y, "fixture did not wrap");
        await Hover(Glyph(wrap, 0).GetCenter(), words[0]);
        await Hover(Glyph(wrap, 3).GetCenter(), words[0]);
        using (var wheel = new InputEventMouseButton { Position = Glyph(wrap, 3).GetCenter(), ButtonIndex = MouseButton.WheelDown, Pressed = true, Factor = 1 })
            Root.PushInput(wheel, true);
        await Frames();
        Need(!On(Card), "wheel left stale card");
        var edge = Sample(sheet, "操作系统", sheet.Size.X - 89, 2);
        await Frames();
        await Hover(Glyph(edge, 3).GetCenter(), words[0], false);
        await Capture("edge");
        var data = EncyclopediaManager.GetData();
        var all = data.mechanics.Items.Values.SelectMany(c => c.sections.Select(s => s.heading).Append(c.title))
            .Concat(data.genre_guide.Select(g => g.name)).Concat(data.theme_guide.Select(t => t.name)).Concat(data.tech_tree.Select(t => t.name));
        var longest = all.SelectMany(s => TermLexicon.Find(s)).MaxBy(m => m.Description.Length);
        var bottom = Sample(sheet, longest.Title, 10, sheet.Size.Y - 40);
        await Frames();
        await Hover(Glyph(bottom, 0).GetCenter(), longest, true);
        await Capture("longest");
        bottom.Position = new(12, sheet.Size.Y / 2 - 16);
        await Frames();
        await Hover(Glyph(bottom, 0).GetCenter(), longest);
        var longBody = Find<Label>(Card, "TermDescription");
        int last = Math.Max(0, longBody.GetLineCount() - longBody.MaxLinesVisible);
        Need(longBody.LinesSkipped == 0, "long text did not start at first line");
        if (layout == "narrow") Need(last > 0, "long text fixture must overflow");
        for (int step = 1; step <= last; step++)
        {
            await Until(() => On(Card) && longBody.LinesSkipped == step, $"long text step {step}/{last}", 6000);
            Need(Root.GetVisibleRect().Encloses(Box(Card)), "scroll left viewport");
        }
        Log($"READ long={longBody.GetLineCount()} max={longBody.MaxLinesVisible} skipped={longBody.LinesSkipped} expected={last}");
        await Capture("longest-end");
        await Hover(Glyph(edge, 3).GetCenter(), words[0], false);
        ulong hold = Time.GetTicksMsec();
        while (Time.GetTicksMsec() - hold < 4800)
        {
            await Frames(1);
            Need(On(Card) && longBody.LinesSkipped == 0, "short article moved");
        }
        Log("READ short fixed for 4800ms");
        await Leave();

        checkpoint = "richtext";
        var rich = new RichTextLabel { Position = new(380, 155), Size = new(275, 55),
            BbcodeEnabled = true, Text = "[b]操作系统[/b] · 指令集", SelectionEnabled = true };
        sheet.AddChild(rich);
        await Frames();
        await Hover(Box(rich).Position + new Vector2(23, 12), words[0]);
        rich.QueueFree();
        await Frames();
        Need(!On(Card), "freed source left stale card");

        checkpoint = "button";
        var action = new Button { Position = new(35, 195), Size = new(160, 44), Text = "操作系统" };
        sheet.AddChild(action);
        await Frames();
        await Hover(Box(action).GetCenter(), words[0]);
        const string reason = "原始禁用原因";
        action.Disabled = true;
        action.TooltipText = reason;
        await Leave();
        await Quiet(Box(action).GetCenter(), "disabled native tooltip");
        Need(action.Disabled && action.TooltipText == reason && Root.GuiGetHoveredControl() == action, "disabled reason lost");
        await Capture("disabled");
        var old = WorkspaceUi.HintText("操作系统", "原始帮助内容");
        old.Position = new(35, 360);
        old.Size = new(180, 44);
        sheet.AddChild(old);
        await Frames();
        await Quiet(Glyph(old, 1).GetCenter(), "old HoverHintText");
        Need(old.TooltipText == "原始帮助内容" && old.AccessibilityDescription == old.TooltipText && Root.GuiGetHoveredControl() == old, "legacy help lost");
        await Capture("legacy");
        await Leave();
        sheet.GetParent().QueueFree();
        await Frames();
    }

    private async Task Languages()
    {
        checkpoint = "languages";
        var sheet = Sheet();
        var control = Sample(sheet, "操作系统", 45, 290);
        await Frames(8);
        var chinese = TermLexicon.Find(control.Text).Single();
        await Hover(Glyph(control, 1).GetCenter(), chinese);
        var manager = game.GetNode<EncyclopediaManager>("EncyclopediaManager");
        foreach (int i in Enumerable.Range(0, Loc.LangNames.Length))
        {
            if (i != 0) Loc.SetLang(i);
            var items = manager.GetMechanics().Items;
            var labels = manager.GetAllGenres().Select(g => EncyclopediaManager.GenreLabel(g.id))
                .Concat(manager.GetAllThemes().Select(t => EncyclopediaManager.ThemeLabel(t.id))).ToArray();
            var missed = labels.Where(label => !TermLexicon.Find(label).Any(m => m.Start == 0 && m.Length == label.Length)).ToArray();
            Log($"LABELS lang={Loc.CurrentLangCode} matched={labels.Length - missed.Length}/{labels.Length} misses={string.Join(",", missed)}");
            var extra = items.Where(p => p.Key.StartsWith("term/", StringComparison.Ordinal)).Select(p => p.Value).ToArray();
            int matched = extra.Count(e => TermLexicon.Find(e.title).Any(m => m.Start == 0 && m.Length == e.title.Length && m.Description.Length > 0));
            Log($"COVER lang={Loc.CurrentLangCode} titles={TermLexicon.EntryCount} aliases={TermLexicon.AliasCount} unique={TermLexicon.Count} conflicts={TermLexicon.ConflictCount} added={matched}/{extra.Length} genres={manager.GetAllGenres().Count} themes={manager.GetAllThemes().Count} tech={manager.GetAllTech().Count}");
            Need(TermLexicon.EntryCount > 0 && TermLexicon.Count == TermLexicon.EntryCount + TermLexicon.AliasCount && matched > 0, "empty lexicon");
            if (Loc.CurrentLangCode == "ko")
            {
                Need(matched == extra.Length && matched >= 461, "missing Korean title");
                var team = TermLexicon.Find("팀").Single();
                Need(team.Title == "팀" && team.Start == 0 && team.Length == 1, "standalone Korean team");
                foreach (var text in new[] { "(팀)", "개발 팀", "팀!" })
                    Need(TermLexicon.Find(text).Any(m => m.Title == team.Title && m.Length == 1 && m.Start == text.IndexOf('팀')), text);
                foreach (var text in new[] { "개발팀", "팀장", "팀을", "팀_1", "A팀", "팀2" })
                    Need(!TermLexicon.Find(text).Any(m => m.Length == 1 && m.Title == team.Title), text);
                Log("KO standalone=팀/(팀)/개발 팀/팀! excluded=개발팀/팀장/팀을/팀_1/A팀/팀2");
                control.Text = "팀";
                await Frames(10);
                await Hover(Glyph(control, 0).GetCenter(), team);
                await Leave();
            }
            else Need(TermLexicon.Find("팀").Count == 0, "Korean single-character exception crossed locales");
            if (i == 1)
            {
                control.Text = "Operating system";
                await Frames(10);
                Need(!On(Card), "stale Chinese card after language switch");
                var english = TermLexicon.Find(control.Text).Single();
                Need(!english.Description.Any(c => c >= 0x4e00 && c <= 0x9fff) && english.Description != chinese.Description, "Chinese body in English card");
                Need(TermLexicon.Find("Contract Work").Single().Description.Contains("collects") &&
                    TermLexicon.Find("Outsourced module development").Single().Description.Contains("Pay"), "English outsourcing aliases");
                Need(english.Title.Contains("Operating", StringComparison.OrdinalIgnoreCase) && manager.Search(control.Text).Any(), "English title and search");
                await Hover(Glyph(control, 3).GetCenter(), english);
                await Capture("english");
                await Leave();
            }
        }
        Loc.SetLang(0);
        control.Text = "操作系统";
        await Frames(8);
        await Hover(Glyph(control, 1).GetCenter(), chinese);
        await Leave();
        int version = TermLexicon.Version;
        manager.Reload();
        Need(TermLexicon.Version != version && TermLexicon.Find("操作系统").Single().Title.Contains("操作系统"), "reload or language cache");
        const string sample = "操作系统 / ISA / CPU / OEM / RAM / 指令集 / 操作系统";
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        int count = 0;
        for (int i = 0; i < 10000; i++) count += TermLexicon.Find(sample).Count;
        Log($"PERF lookups=10000 hits={count} elapsedMs={System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1}");
        sheet.GetParent().QueueFree();
        await Frames();
    }

    // ── Input helpers: every interaction is real mouse / wheel / keyboard input ──
    private async Task Edit(LineEdit field, string value)
    {
        await Click(field);
        Need(field.HasFocus(), $"mouse focuses {field.Name}");
        foreach (bool down in new[] { true, false })
        {
            using var key = new InputEventKey { WindowId = Root.GetWindowId(), Keycode = Key.A, PhysicalKeycode = Key.A, Pressed = down, CtrlPressed = true };
            Input.ParseInputEvent(key);
        }
        Input.FlushBufferedEvents();
        foreach (bool down in new[] { true, false })
        {
            using var key = new InputEventKey { WindowId = Root.GetWindowId(), Keycode = Key.Backspace, PhysicalKeycode = Key.Backspace, Pressed = down };
            Input.ParseInputEvent(key);
        }
        Input.FlushBufferedEvents();
        foreach (char c in value)
        {
            foreach (bool down in new[] { true, false })
            {
                using var key = new InputEventKey { WindowId = Root.GetWindowId(), Keycode = Key.None, Pressed = down, Unicode = c };
                Input.ParseInputEvent(key);
            }
        }
        Input.FlushBufferedEvents();
        await Frames(2);
        await Until(() => field.Text == value, $"GUI text entry sets {field.Name} to {value}, got {field.Text}");
        Log($"EDIT node={field.Name} text={field.Text}");
    }

    private async Task Reveal(Control target, ScrollContainer scroll) => await Reveal(() => target, scroll, target.Name);

    // Resolves the control again if a periodic redraw replaced it while scrolling.
    private async Task<Control> Reveal(Func<Control> resolve, ScrollContainer scroll, string what)
    {
        Control target = resolve();
        for (int i = 0; i < 300; i++)
        {
            if (!Alive(target)) target = resolve();
            if (target == null) { await Frames(2); continue; }
            if (Crop(target, out _)) break;
            var area = Box(scroll);
            var wanted = Box(target);
            await Wheel(scroll, wanted.End.Y > area.End.Y ? MouseButton.WheelDown : MouseButton.WheelUp);
        }
        target = Alive(target) ? target : resolve();
        Need(target != null, $"wheel scrolling did not reveal {what}: missing");
        Need(Crop(target, out var reason), $"wheel scrolling did not reveal {what}: {reason}");
        Log($"WHEEL revealed node={what} scroll={scroll.Name} offset={scroll.ScrollHorizontal}/{scroll.ScrollVertical}");
        return target;
    }

    private async Task Wheel(ScrollContainer scroll, MouseButton direction)
    {
        var point = Box(scroll).GetCenter();
        using var move = new InputEventMouseMotion { Position = point, GlobalPosition = point };
        Root.PushInput(move, true);
        await Frames(1);
        foreach (bool down in new[] { true, false })
        {
            using var wheel = new InputEventMouseButton { Position = point, GlobalPosition = point, Factor = 1, ButtonIndex = direction, Pressed = down };
            Root.PushInput(wheel, true);
        }
        await Frames(2);
    }

    private async Task Click(Control target)
    {
        Vector2 point = await Target(target);
        foreach (bool down in new[] { true, false })
        {
            using var click = new InputEventMouseButton { Position = point, GlobalPosition = point, Factor = 1,
                ButtonIndex = MouseButton.Left, ButtonMask = down ? MouseButtonMask.Left : 0, Pressed = down };
            Root.PushInput(click, true);
        }
        Log($"CLICK checkpoint={checkpoint} node={target.Name} xy={point}");
        await Frames();
    }

    private async Task<Vector2> Target(Control target)
    {
        Full(target);
        Need(target.GetViewport() == Root, $"unexpected viewport for {target.Name}");
        Need(target is not BaseButton { Disabled: true }, $"unexpected disabled target {target.Name}");
        var point = Box(target).GetCenter();
        using var move = new InputEventMouseMotion { Position = point, GlobalPosition = point };
        Root.PushInput(move, true);
        await Frames(1);
        var hovered = Root.GuiGetHoveredControl();
        Need(hovered == target || hovered != null && target.IsAncestorOf(hovered), $"{target.Name} at {point} is obstructed by {hovered?.Name}");
        Full(target);
        Log($"HIT checkpoint={checkpoint} node={target.Name} caption={(target as Button)?.Text} rect={Box(target)} xy={point} hit={hovered.Name}");
        return point;
    }

    private static void Full(Control control)
    {
        Need(Crop(control, out var reason), $"first-screen control {control?.Name}: {reason}");
        string scrolls = string.Join(",", Ancestors(control).OfType<ScrollContainer>().Select(s => $"{s.Name}={s.ScrollHorizontal}/{s.ScrollVertical}"));
        Log($"RECT node={control.Name} bounds={Box(control)} scrollParents=[{scrolls}]");
    }

    private static bool Crop(Control control, out string reason)
    {
        reason = "not visible";
        if (!On(control)) return false;
        Rect2 rect = Box(control);
        var view = control.GetViewport().GetVisibleRect();
        reason = $"rect={rect} viewport={view}";
        if (!rect.HasArea() || !view.Grow(.5f).Encloses(rect)) return false;
        foreach (var parent in Ancestors(control).OfType<Control>().Where(p => p.ClipContents || p is ScrollContainer))
        {
            var clip = Box(parent);
            if (parent is ScrollContainer scroll)
            {
                if (scroll.GetVScrollBar().IsVisibleInTree()) clip.Size -= new Vector2(scroll.GetVScrollBar().Size.X, 0);
                if (scroll.GetHScrollBar().IsVisibleInTree()) clip.Size -= new Vector2(0, scroll.GetHScrollBar().Size.Y);
            }
            if (clip.Grow(.5f).Encloses(rect)) continue;
            reason = $"rect={rect} clipped by {parent.Name} clip={clip}";
            return false;
        }
        return true;
    }

    private static Rect2 Box(Control control)
    {
        var transform = control.GetGlobalTransformWithCanvas();
        return new Rect2(transform.Origin, transform * control.Size - transform.Origin).Abs();
    }

    private async Task Capture(string label)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string path = Path.Combine(OS.GetEnvironment("APPDATA"), label + ".png");
        var rendered = Root.GetTexture().GetImage();
        Need(rendered.SavePng(path) == Error.Ok, $"capture {path}");
        Log($"IMAGE {rendered.GetSize()} {path}");
    }

    private async Task Frames(int count = 5)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Until(Func<bool> test, string detail, ulong timeout = 8000)
    {
        ulong end = Time.GetTicksMsec() + timeout;
        while (Time.GetTicksMsec() < end)
        {
            if (test()) return;
            await Frames(1);
        }
        throw new TimeoutException(detail);
    }

    private static IEnumerable<Node> Ancestors(Node node)
    {
        for (var parent = node.GetParent(); parent != null; parent = parent.GetParent()) yield return parent;
    }

    private static IEnumerable<T> Visible<T>(Node root, string name = "*") where T : Control =>
        root == null ? Enumerable.Empty<T>() : root.FindChildren(name, "", true, false).OfType<T>().Where(On);
    private static T Find<T>(Node root, string name) where T : Control => Visible<T>(root, name).Single();
    // Topmost live control with this name (a later workspace window may sit above an older one).
    private T Top<T>(string name) where T : Control => game.FindChildren(name, "", true, false).OfType<T>().Where(On).LastOrDefault();
    private static bool Alive(Node node) => IsInstanceValid(node) && !node.IsQueuedForDeletion();
    private static bool On(Control control) => Alive(control) && control.IsVisibleInTree();
    private static void Need(bool passed, string detail) { if (!passed) throw new InvalidOperationException(detail); }
    private static void Log(string text) => GD.Print("TERM_HOVER " + text);
}
#endif
