#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Godot;

public partial class BrandUiProbe : Node
{
    private static readonly Vector2I Pixels = new(1280, 720);
    private const string FixtureKey = "brand-ui-qa-german-studio";
    private const string CreditsPath = "res://data/brand_names/credits.txt";
    private readonly List<string> failures = new();
    private string output;

    public override async void _Ready()
    {
        var tree = GetTree();
        tree.CreateTimer(120).Timeout += () => { GD.PrintErr("BRAND_UI_TIMEOUT"); tree.Quit(2); };
        try
        {
            SetupProfile();
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = Array.IndexOf(Loc.LangNames, "zh");
            GlobalSettings.UIScale = 1;
            GlobalSettings.DisplayMode = 0;
            GlobalSettings.Resolution = Array.IndexOf(GlobalSettings.Resolutions, Pixels);
            GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = false;
            GlobalSettings.ReportPopupsEnabled = GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            GetWindow().Mode = Window.ModeEnum.Windowed;
            GetWindow().Size = Pixels;
            await Frames();
            await Run("About and full license notice", About);
            await Run("Chinese directory, four modes and company card", DirectoryAndCard);
            GD.Print($"BRAND_UI_RESULT checks=2 failures={failures.Count} [{string.Join(" | ", failures)}]");
            tree.Quit(failures.Count == 0 ? 0 : 1);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"BRAND_UI_FATAL {ex}");
            tree.Quit(1);
        }
    }

    private void SetupProfile()
    {
        string profile = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot/brand-ui-qa"));
        string user = Path.GetFullPath(OS.GetUserDataDir());
        Need(SteamManager.QaIsolationActive && user.StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
            "isolated Steam and user data profile");
        Need(DisplayServer.GetName() != "headless", "rendered viewport required");
        output = Path.Combine(profile, "screenshots");
        Directory.CreateDirectory(output);
        using var stream = System.IO.File.OpenRead(ProjectSettings.GlobalizePath("res://.godot/mono/temp/bin/Debug/GameTycoon.dll"));
        using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
        var metadata = pe.GetMetadataReader();
        var mvid = metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
        Need(mvid == typeof(GameManager).Module.ModuleVersionId, "loaded module matches Debug DLL on disk");
        stream.Position = 0;
        GD.Print($"BRAND_UI_BUILD sha256={Convert.ToHexString(SHA256.HashData(stream))} mvid={mvid} user={user}");
    }

    private async Task About()
    {
        var menu = GD.Load<PackedScene>("res://scenes/menu.tscn").Instantiate<MenuManager>();
        GetTree().Root.AddChild(menu);
        try
        {
            await Frames(12);
            var noticeConfirm = menu.FindChildren("*", "Button", true, false).OfType<Button>()
                .FirstOrDefault(button => button.IsVisibleInTree() && button.Text == Loc.Tr("boot.ea_notice.confirm"));
            if (noticeConfirm != null) await Click(noticeConfirm);
            for (int i = 0; i < 60 && menu.FindChild("AboutSheet", true, false) == null; i++) await Frames(1);
            var shortcut = Find<Button>(menu, "About");
            Need(shortcut.AccessibilityName == Loc.Tr("menu.about"), "localized About shortcut");
            await Click(shortcut);
            var sheet = Find<DragPanel>(menu, "AboutSheet");
            var toggle = Find<Button>(sheet, "BrandCreditsToggle");
            var reader = Find<TextEdit>(sheet, "BrandCreditsText");
            var outer = Find<ScrollContainer>(sheet, "*");
            Need(sheet.IsVisibleInTree() && !reader.Visible && !toggle.ButtonPressed, "About opens with the license disclosure collapsed");
            Need(Encloses(GetViewport().GetVisibleRect(), Box(sheet)), "About sheet fits the viewport");
            outer.EnsureControlVisible(toggle);
            await Presented();
            await Click(toggle);
            Need(reader.IsVisibleInTree() && reader.HasFocus() && toggle.ButtonPressed && !reader.Editable,
                "license disclosure opens a focused read-only text field");
            string notice = FileAccess.GetFileAsString(CreditsPath);
            Need(notice.Contains("Joyful 1.3.1 license") && notice.Contains("friendly-words 1.3.1 license") && reader.Text == notice,
                "both full license notices exactly match the bundled resource");
            Need(reader.WrapMode != TextEdit.LineWrappingMode.None && reader.Size.X <= outer.Size.X, "license wraps within the visible sheet");
            await Capture("00-about-license-expanded");
            var readerBounds = Box(reader);
            var visible = readerBounds.Intersection(Box(outer)).Intersection(Box(sheet)).Intersection(GetViewport().GetVisibleRect());
            var (contrast, inkPixels) = MeasureLicenseContrast(visible);
            GD.Print($"BRAND_UI_LICENSE_VISUAL reader={readerBounds} clipped={visible} contrast={contrast:F2} contrastingPixels={inkPixels}");
            Need(visible.Size.Y >= 140 && visible.Size.Y >= readerBounds.Size.Y * .85f &&
                visible.Size.X >= readerBounds.Size.X * .95f, "expanded reader immediately reveals at least 140px and 85% of its height");
            Need(contrast >= 4.5 && inkPixels >= 24, "rendered license text reaches 4.5:1 contrast against its actual background");
            await KeyStroke(GetWindow(), Key.Home, ctrl: true);
            await Presented();
            await Capture("01-about-license-start");
            int firstVisible = reader.GetFirstVisibleLine();
            await KeyStroke(GetWindow(), Key.End, ctrl: true);
            await Presented();
            var scrollbar = reader.GetVScrollBar();
            Need(reader.GetCaretLine() == reader.GetLineCount() - 1 && reader.GetFirstVisibleLine() > firstVisible &&
                scrollbar.Value + scrollbar.Page >= scrollbar.MaxValue - 1, "keyboard reaches the final license paragraph");
            await Capture("02-about-license-end");
            outer.EnsureControlVisible(toggle);
            await Presented();
            await Click(toggle);
            Need(!reader.Visible && !toggle.ButtonPressed, "license disclosure collapses again");
            GD.Print($"BRAND_UI_LICENSE chars={notice.Length} lines={reader.GetLineCount()} viewport={Box(sheet)} reader={Box(reader)}");
        }
        finally
        {
            menu.QueueFree();
            await Frames(4);
        }
    }

    private (double Contrast, int InkPixels) MeasureLicenseContrast(Rect2 visible)
    {
        if (visible.Size.X < 30 || visible.Size.Y < 24) return (0, 0);
        using var image = GetViewport().GetTexture().GetImage();
        var area = GetViewport().GetFinalTransform() * visible;
        int left = (int)area.Position.X + 10, top = (int)area.Position.Y + 8;
        int right = Math.Min(image.GetWidth() - 1, (int)area.End.X - 20);
        int bottom = Math.Min(image.GetHeight() - 1, (int)area.End.Y - 8);
        var samples = new Dictionary<Color, int>();
        for (int y = top; y < bottom; y++)
        for (int x = left; x < right; x++)
        {
            var pixel = image.GetPixel(x, y);
            samples[pixel] = samples.GetValueOrDefault(pixel) + 1;
        }
        if (samples.Count == 0) return (0, 0);
        double background = Luminance(samples.MaxBy(pair => pair.Value).Key);
        double Ratio(Color color)
        {
            double foreground = Luminance(color);
            return (Math.Max(foreground, background) + .05) / (Math.Min(foreground, background) + .05);
        }
        var ink = samples.Where(pair => pair.Value >= 8 && Ratio(pair.Key) >= 4.5).ToArray();
        return (ink.Select(pair => Ratio(pair.Key)).DefaultIfEmpty(1).Max(), ink.Sum(pair => pair.Value));

        static double Luminance(Color c)
        {
            static double Linear(float n) => n <= .04045 ? n / 12.92 : Math.Pow((n + .055) / 1.055, 2.4);
            return .2126 * Linear(c.R) + .7152 * Linear(c.G) + .0722 * Linear(c.B);
        }
    }

    private async Task DirectoryAndCard()
    {
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.Founder.HasCreated = true;
        game.Founder.CompanyName = "Brand UI QA";
        game.SetCareerOpening(1980, "NA", WorldOpening.For(1980).Area("NA").StandardCash, "USA");
        game.BrandUiQaSetAnnualSeed(19801215UL);
        GetTree().Root.AddChild(game);
        await Frames(15);
        game.Paused = true;
        game.CloseAll();
        game.GetNode<TutorialManager>("TutorialManager").LoadProgress(-1, true);
        await Frames(5);
        Need(Loc.CurrentLangCode == "zh", "Chinese UI locale");
        var brand = game.BrandUiQaAddGermanStudio(FixtureKey);
        Need(brand.BinaryNameId.HasValue && brand.OriginalName != brand.TranslatedName &&
            brand.OriginalName.Any(char.IsAsciiLetter) && brand.TranslatedName.Any(ch => ch is >= '一' and <= '鿿'),
            "German original and Chinese translation are independently identifiable");
        GD.Print($"BRAND_UI_FIXTURE code={brand.BinaryNameId} original={brand.OriginalName} translation={brand.TranslatedName} logoSeed={brand.LogoSeed}");

        game.BrandUiQaOpenDirectory();
        await Presented();
        var search = Find<LineEdit>(game, "CompanyBrandSearch");
        var select = Find<OptionButton>(game, "CompanyBrandMode");
        var panel = Ancestor<DragPanel>(search);
        Need(Encloses(GetViewport().GetVisibleRect(), Box(panel)) && Encloses(Box(panel), Box(search)) &&
            Encloses(Box(panel), Box(select)) && !Box(search).Intersects(Box(select)), "directory controls fit at 720p");
        Need(select.ItemCount == 4, "all four display modes available");
        var modes = new[]
        {
            (BrandNameMode.Translated, brand.TranslatedName, ""),
            (BrandNameMode.Original, brand.OriginalName, ""),
            (BrandNameMode.TranslationFirst, brand.TranslatedName, brand.OriginalName),
            (BrandNameMode.OriginalFirst, brand.OriginalName, brand.TranslatedName)
        };
        string logoHash = null;
        foreach (var (mode, primary, secondary) in modes)
        {
            await Select(select, mode);
            foreach (string query in new[] { brand.OriginalName.ToUpperInvariant(), brand.TranslatedName })
            {
                await Search(search, query);
                var row = StudioRow(panel);
                AssertRow(row, primary, secondary, brand);
                Need(Rows(panel).Length == 1, $"{mode} filters to exactly one match for {query}");
                string hash = TextureHash(Find<TextureRect>(row, "CompanyBrandLogo"));
                logoHash ??= hash;
                Need(logoHash == hash, "row logo is independent of search term and display mode");
                GD.Print($"BRAND_UI_SEARCH mode={mode} query={query} row={RowCaption(row).Text.Replace(System.Environment.NewLine, " / ").Replace((char)10, '/')}");
            }
            await Capture($"03-directory-{mode}");
        }
        await Search(search, "qqq-brand-ui-qa-does-not-exist-zzz");
        Need(Rows(panel).Length == 0, "unmatched query shows no company rows");
        await Search(search, "");
        Need(Rows(panel).Length > 1, "clearing search restores other companies");
        await Search(search, brand.OriginalName);
        var selectedRow = StudioRow(panel);
        await Click(selectedRow);
        await Click(selectedRow);
        var detail = Find<DragPanel>(game, "CompanyDetail");
        var card = Find<HBoxContainer>(detail, "CompanyBrandCard");
        var names = card.GetChildren().OfType<VBoxContainer>().Single();
        Need(names.GetChild<Label>(0).Text == brand.OriginalName && names.GetChild<Label>(1).Visible &&
            names.GetChild<Label>(1).Text == brand.TranslatedName, "double-clicked studio card presents German then Chinese");
        var mark = Find<TextureRect>(card, "CompanyBrandLogo");
        Need(TextureHash(mark) == logoHash, "directory and company card render the same logo");
        Need(Encloses(GetViewport().GetVisibleRect(), Box(detail)) && Encloses(Box(detail), Box(card)) &&
            Encloses(Box(card), Box(mark)) && Encloses(Box(card), Box(names)), "company card and names fit the 720p sheet");
        await Capture("04-company-card");
        GD.Print($"BRAND_UI_CARD logoSha256={logoHash} logo={Box(mark)} card={Box(card)} detail={Box(detail)}");
    }

    private static PanelContainer[] Rows(Node panel) => panel.FindChildren("*", "PanelContainer", true, false)
        .OfType<PanelContainer>().Where(row => row.HasMeta("company_key") && row.IsVisibleInTree() && !row.IsQueuedForDeletion()).ToArray();

    private static PanelContainer StudioRow(Node panel) => Rows(panel).Single(row => row.GetMeta("company_key").AsString() == FixtureKey);

    private static Label RowCaption(PanelContainer row) => row.FindChildren("*", "Label", true, false).OfType<Label>().First();

    private static void AssertRow(PanelContainer row, string primary, string secondary, CompanyBrand brand)
    {
        var caption = RowCaption(row);
        var lines = caption.Text.Split((char)10);
        Need(lines.Length == (secondary.Length == 0 ? 1 : 2) && lines[0].StartsWith(primary, StringComparison.Ordinal) &&
            (lines.Length == 1 || lines[1].StartsWith(secondary, StringComparison.Ordinal)), "row preserves the requested language order");
        if (secondary.Length == 0)
            Need(!caption.Text.Contains(primary == brand.OriginalName ? brand.TranslatedName : brand.OriginalName, StringComparison.Ordinal),
                "single-name mode shows only its requested language");
        Need(caption.GetLineCount() <= caption.MaxLinesVisible &&
            Encloses(Box(row), Box(caption)), "names fit without exceeding the row line limit");
    }

    private async Task Select(OptionButton control, BrandNameMode mode)
    {
        int target = control.GetItemIndex((int)mode);
        Need(target >= 0, $"present mode {mode}");
        if (control.Selected != target)
        {
            await Click(control);
            var popup = control.GetPopup();
            for (int step = 0; popup.Visible && popup.GetFocusedItem() != target && step < popup.ItemCount; step++)
                await KeyStroke(popup, popup.GetFocusedItem() < target ? Key.Down : Key.Up);
            Need(popup.Visible && popup.GetFocusedItem() == target, $"mode popup focuses {mode}");
            await KeyStroke(popup, Key.Enter);
            await Presented();
        }
        Need(control.Selected == target && GameManager.DirectoryMode == mode, $"mode option applied {mode}");
    }

    private async Task Search(LineEdit search, string query)
    {
        await Click(search);
        await KeyStroke(GetWindow(), Key.A, ctrl: true);
        await KeyStroke(GetWindow(), Key.Backspace);
        foreach (char character in query)
        {
            using var input = new InputEventKey { WindowId = GetWindow().GetWindowId(), Unicode = character, Pressed = true };
            GetViewport().PushInput(input, true);
        }
        await Presented();
        Need(search.Text == query, $"search field accepted {query}");
    }

    private async Task Click(Control target)
    {
        Vector2 point = Box(target).GetCenter();
        Need(target.IsVisibleInTree() && GetViewport().GetVisibleRect().HasPoint(point), $"visible click target {target.Name} at {point}");
        using var move = new InputEventMouseMotion { Position = point, GlobalPosition = point };
        GetViewport().PushInput(move, true);
        foreach (bool down in new[] { true, false })
        {
            using var mouse = new InputEventMouseButton { Position = point, GlobalPosition = point, ButtonIndex = MouseButton.Left,
                Pressed = down, ButtonMask = down ? MouseButtonMask.Left : 0 };
            GetViewport().PushInput(mouse, true);
            await Frames(1);
        }
        await Presented();
    }

    private async Task KeyStroke(Window window, Key key, bool ctrl = false)
    {
        foreach (bool down in new[] { true, false })
        {
            using var input = new InputEventKey { WindowId = window.GetWindowId(), Keycode = key, PhysicalKeycode = key,
                Pressed = down, CtrlPressed = ctrl };
            if (window == GetWindow()) GetViewport().PushInput(input, true);
            else Input.ParseInputEvent(input);
            await Frames(1);
        }
    }

    private async Task Capture(string name)
    {
        await Presented();
        using var image = GetViewport().GetTexture().GetImage();
        Need(image != null && image.GetSize() == Pixels, $"{name} screenshot is 1280×720");
        Need(image.SavePng(Path.Combine(output, name + ".png")) == Error.Ok, $"saved viewport {name}");
        GD.Print($"BRAND_UI_SCREENSHOT {name} sha256={Convert.ToHexString(SHA256.HashData(image.GetData()))}");
    }

    private static string TextureHash(TextureRect mark)
    {
        Need(mark.Texture != null && mark.Texture.GetWidth() >= 24 && mark.IsVisibleInTree(), "company logo has a visible texture");
        using var image = mark.Texture.GetImage();
        Need(image != null && image.GetData().Length > 0 && image.GetPixel(image.GetWidth() / 2, image.GetHeight() / 2).A > .9f,
            "logo raster has opaque content");
        return Convert.ToHexString(SHA256.HashData(image.GetData()));
    }

    private static Rect2 Box(Control control) => control.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, control.Size);
    private static bool Encloses(Rect2 bounds, Rect2 inner) => inner.Size.X > 0 && inner.Size.Y > 0 && bounds.Grow(1).Encloses(inner);
    private static T Find<T>(Node root, string name) where T : Node => root.FindChildren(name, "", true, false).OfType<T>()
        .First(node => !node.IsQueuedForDeletion());

    private static T Ancestor<T>(Node node) where T : Node
    {
        for (Node parent = node.GetParent(); parent != null; parent = parent.GetParent())
            if (parent is T result) return result;
        throw new InvalidOperationException($"No ancestor {typeof(T).Name} for {node.Name}");
    }

    private async Task Frames(int count = 2)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Presented()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await Frames();
    }

    private async Task Run(string name, Func<Task> test)
    {
        try { await test(); GD.Print($"BRAND_UI_PASS {name}"); }
        catch (Exception ex) { failures.Add(name); GD.PrintErr($"BRAND_UI_FAIL {name}: {ex}"); }
    }

    private static void Need(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

public partial class GameManager
{
    internal void BrandUiQaSetAnnualSeed(ulong seed) => _annualOpeningSeed = seed;
    internal void BrandUiQaOpenDirectory() => ShowCompanyPanel();

    internal CompanyBrand BrandUiQaAddGermanStudio(string name)
    {
        var studio = new AIStudio { Name = name, Money = 250_000f, EmployeeCount = 4, Fans = 120 };
        _competitor.Studios.Add(studio);
        var register = Industry.CompanyRegister;
        string key = IndustryReplay.StudioKey(studio.Name);
        int code = BrandNameCodec.Generate(key, "de", 19801215, register.HasBrandCombination);
        register.RecordBrand(key, code);
        return GetCompanyBrand(studio);
    }
}
#endif
