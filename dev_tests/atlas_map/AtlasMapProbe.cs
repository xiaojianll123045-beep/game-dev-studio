#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Godot;

public partial class AtlasMapProbe : Node
{
    private static readonly Vector2I Pixels = new(1280, 720);
    private const ulong OpeningSeed = 19801215UL;
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo MapPressed = typeof(WorldMapCanvas).GetField("pressed", PrivateInstance);
    private static readonly FieldInfo MapDragging = typeof(WorldMapCanvas).GetField("dragging", PrivateInstance);
    private static readonly FieldInfo DeskDragging = typeof(DragPanel).GetField("_dragging", PrivateInstance);
    private static readonly FieldInfo DeskResizing = typeof(DragPanel).GetField("_resizing", PrivateInstance);
    private readonly List<string> failures = new();
    private string output;
    private GameManager game;
    private DragPanel desk;
    private WorldMapCanvas canvas;
    private TextureRect surface;
    private WorldMapGeometry geometry;
    private Dictionary<string, Vector2[]> interiors;
    private OptionButton metric, source, scale, region;
    private HSlider timeline;
    private PanelContainer drawer;

    public override async void _Ready()
    {
        var tree = GetTree();
        tree.CreateTimer(180).Timeout += () =>
        {
            GD.PrintErr("ATLAS_MAP_TIMEOUT");
            tree.Quit(2);
        };
        try
        {
            var profile = ProjectSettings.GlobalizePath("res://.godot/atlas-map-qa");
            var userDir = Path.GetFullPath(OS.GetUserDataDir());
            Need(SteamManager.QaIsolationActive && userDir.StartsWith(Path.GetFullPath(profile) + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase), "isolated Steam and user data profile");
            Need(DisplayServer.GetName() != "headless", "a rendered viewport is required");
            output = Path.Combine(profile, "screenshots");
            Directory.CreateDirectory(output);
            string assemblyPath = ProjectSettings.GlobalizePath("res://.godot/mono/temp/bin/Debug/GameTycoon.dll");
            using (var input = System.IO.File.OpenRead(assemblyPath))
            using (var pe = new PEReader(input, PEStreamOptions.LeaveOpen))
            {
                var metadata = pe.GetMetadataReader();
                var mvid = metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
                Need(mvid == typeof(GameManager).Module.ModuleVersionId, "loaded module matches the Debug DLL on disk");
                input.Position = 0;
                GD.Print($"ATLAS_MAP_BUILD sha256={Convert.ToHexString(SHA256.HashData(input))} mvid={mvid} user={userDir}");
            }

            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = Array.IndexOf(Loc.LangNames, "en");
            GlobalSettings.UIScale = 1;
            GlobalSettings.DisplayMode = 0;
            GlobalSettings.Resolution = Array.IndexOf(GlobalSettings.Resolutions, Pixels);
            GlobalSettings.NewGame = GlobalSettings.TutorialCompleted = GlobalSettings.IndustryCareerStarted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = false;
            GlobalSettings.ReportPopupsEnabled = GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            var window = GetWindow();
            window.Mode = Window.ModeEnum.Windowed;
            window.Size = Pixels;
            game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.Founder.HasCreated = true;
            game.Founder.CompanyName = "Atlas QA";
            game.SetCareerOpening(1980, "NA", WorldOpening.For(1980).Area("NA").StandardCash, "USA");
            game.AtlasMapQaSetOpeningSeed(OpeningSeed);
            GD.Print($"ATLAS_MAP_OPENING year=1980 region=NA economy=USA annualSeed={OpeningSeed}");
            await Frames();
            tree.Root.AddChild(game);
            await Frames(15);
            game.Paused = true;
            game.CloseAll();
            game.GetNode<TutorialManager>("TutorialManager").LoadProgress(-1, true);
            window.Size = Pixels;
            await Frames(12);
            await OpenMap();
            geometry = WorldMapGeometry.Load();
            interiors = FindInteriors();
            await Check("720p career", Career);
            await Check("16-region pointer input", Regions);
            await Check("wheel/buttons/pan/reset", Zoom);
            await Check("timeline navigation", Timeline);
            await Check("timeline playback and stop", Playback);
            await Check("trend point selection", Trend);
            await Check("legend and shader", Legend);
            await Check("default career versus explicit latest", CareerLatest);
            await Check("German and 125% UI scale", LongText);
            GD.Print($"ATLAS_MAP_RESULT checks=9 failures={failures.Count} [{string.Join(" | ", failures)}]");
            tree.Quit(failures.Count == 0 ? 0 : 1);
        }
        catch (Exception ex)
        {
            GD.PrintErr($"ATLAS_MAP_FATAL {ex}");
            tree.Quit(1);
        }
    }

    private async Task OpenMap()
    {
        game.ShowWorldMap();
        await Delay(.25);
        desk = Find<DragPanel>(game, "WorldMapDesk");
        canvas = Find<WorldMapCanvas>(desk, "WorldMapCanvas");
        drawer = Find<PanelContainer>(desk, "WorldMapDetails");
        metric = Find<OptionButton>(desk, "WorldMapMetric");
        source = Find<OptionButton>(desk, "WorldMapSource");
        scale = Find<OptionButton>(desk, "WorldMapScale");
        region = Find<OptionButton>(desk, "WorldMapRegion");
        timeline = Find<HSlider>(desk, "WorldMapTimeline");
        surface = canvas.GetChildren().OfType<TextureRect>().Single(item => item.Material is ShaderMaterial);
    }

    private async Task Career()
    {
        using var shot = await Capture("01-career-720p");
        Need(desk.IsVisibleInTree() && game.GameMonth == 0, "visible world-map panel in the founding month");
        var frame = game.ReadWorldMap(new());
        Need(source.Selected == (int)WorldMapSourceMode.Career && timeline.MaxValue == frame.AvailablePeriods.Count - 1 &&
            timeline.Value == timeline.MaxValue, "career opens at its latest opening period");
        Need(timeline.AccessibilityName == Loc.TrF("world_map.opening", 1980), "career opening caption");
        Need(Contains(GetViewport().GetVisibleRect(), Box(desk)) && Contains(Box(desk), Box(timeline)), "desk and timeline fit 720p");
        GD.Print($"ATLAS_MAP_LAYOUT desk={Box(desk)} stage={Box(canvas)} timeline={Box(timeline)}");
    }

    private async Task CareerLatest()
    {
        game.CloseAll();
        await Frames();
        if (OS.GetCmdlineUserArgs().Contains("verify-month-close"))
        {
            try { Need(game.AdvanceIndustryOneMonth() && game.GameMonth == 1, "career settles January 1980"); }
            finally { await Reopen(); }
        }
        else
        {
            game.AtlasMapQaSetClosedMonth();
            GD.Print("ATLAS_MAP_FIXTURE January 1980 settled-month cursor only");
            await Reopen();
        }
        var recorded = game.ReadWorldMap(new());
        var january = WorldMapPeriod.ThroughMonth(1980, 1);
        var latest = game.ReadWorldMap(new(Period: january));
        string recordedCaption = Loc.TrF("world_map.opening", 1980);
        string latestCaption = Loc.TrF("world_map.as_of", 1980, 1);
        bool defaultUi = timeline.AccessibilityName == recordedCaption && canvas.Readings.Values.Any(value => !value.Hatch);
        using var defaultImage = await Capture("08-career-latest-recorded");
        await Press("latest");
        using var latestImage = await Capture("09-career-latest-explicit");
        GD.Print($"ATLAS_MAP_LATEST default={recorded.Period} latest={latest.Period} caption={timeline.AccessibilityName} " +
            $"visibleRows={recorded.Legend.VisibleCount}/{latest.Legend.VisibleCount} hatch={canvas.Readings.Values.Count(value => value.Hatch)}");
        Need(recorded.Period == WorldMapPeriod.Opening(1980) && recorded.LatestCareerPeriod == january &&
            recorded.ShowingLatestRecordedPeriod && recorded.Legend.VisibleCount > 0 && defaultUi,
            "implicit career period displays the recorded opening with its own caption and colors");
        Need(latest.Period == january && latest.Legend.VisibleCount == 0 && !latest.ShowingLatestRecordedPeriod &&
            latest.Rows.All(row => row.Period == january && row.Status == WorldMapStatus.Missing),
            "explicit latest career frame preserves the missing evidence");
        Need(timeline.AccessibilityName == latestCaption && timeline.Value == timeline.MaxValue &&
            canvas.Readings.Values.All(value => value.Hatch && ColorDistance(value.Fill, new Color("d4dadd")) < .05f),
            "latest button shows the current-period caption with gray missing areas");
        var fill = canvas.Readings["NA"].Fill;
        var samples = Samples(latestImage, "NA").ToArray();
        Need(samples.Any(pixel => ColorDistance(pixel, fill) < .035f) &&
            samples.Any(pixel => ColorDistance(pixel, fill * .79f) < .05f), "explicit latest gray hatching renders in the viewport");

        async Task Reopen()
        {
            game.CloseAll();
            await Frames(4);
            await OpenMap();
        }
    }

    private Dictionary<string, Vector2[]> FindInteriors()
    {
        Need(geometry.Regions.Count == 16 && geometry.Coastlines.Count > 0, "16-region geometry and coastlines");
        var points = geometry.Regions.ToDictionary(shape => shape.Id, _ => new List<Vector2>());
        var step = new Vector2(5f / geometry.Width, 5f / geometry.Height);
        for (int y = 8; y < geometry.Height - 8; y += 5)
        for (int x = 8; x < geometry.Width - 8; x += 5)
        {
            var uv = new Vector2((x + .5f) / geometry.Width, (y + .5f) / geometry.Height);
            var id = geometry.HitTest(uv);
            if (id != null && geometry.HitTest(uv - step) == id && geometry.HitTest(uv + step) == id &&
                geometry.HitTest(uv + new Vector2(step.X, -step.Y)) == id &&
                geometry.HitTest(uv + new Vector2(-step.X, step.Y)) == id) points[id].Add(uv);
        }
        return points.ToDictionary(item => item.Key, item => item.Value.ToArray());
    }

    private async Task Regions()
    {
        await Choose(source, (int)WorldMapSourceMode.HistoricalReference);
        await PickScale(WorldMapScaleMode.Relative);
        await CloseDrawer();
        await Press("reset");
        Need(region.ItemCount == geometry.Regions.Count + 1, "one picker option for each map region plus world");
        var results = new List<string>();
        foreach (var shape in geometry.Regions)
        {
            Need(geometry.HitTest(shape.Anchor) == shape.Id && interiors[shape.Id].Length > 0, $"raster interior for {shape.Id}");
            Vector2 hit = default;
            bool selected = false;
            var points = interiors[shape.Id].OrderBy(uv => uv.DistanceSquaredTo(shape.Anchor)).Take(240).Append(shape.Anchor);
            foreach (var uv in points)
            {
                var pixel = MapPoint(uv);
                if (pixel.Y < 42 || !new Rect2(Vector2.Zero, canvas.Size).HasPoint(pixel)) continue;
                if (uv != shape.Anchor && geometry.Regions.Any(other =>
                    MapPoint(other.Anchor).DistanceSquaredTo(pixel) < 169)) continue;
                await Click(Point(canvas, pixel));
                selected = canvas.Selected == shape.Id && drawer.Visible &&
                    region.GetItemText(region.Selected) == EconomicRegionCatalog.Label(shape.Id);
                if (selected) { hit = uv; break; }
                await CloseDrawer();
            }
            if (selected) results.Add($"{shape.Id}@{hit.X:F3},{hit.Y:F3}{(hit == shape.Anchor ? "(anchor)" : "")}");
            await CloseDrawer();
        }
        GD.Print($"ATLAS_MAP_HITS {results.Count}/16 {string.Join(" ", results)}");
        Need(results.Count == 16, "pointer selects every economic region");
        var ocean = new Vector2(.47f, .78f);
        Need(geometry.HitTest(ocean) == null, "ocean fixture");
        await Click(Point(canvas, MapPoint(ocean)));
        Need(canvas.Selected == null && !drawer.Visible, "ocean pointer remains unselected");
    }

    private async Task Zoom()
    {
        await CloseDrawer();
        await Press("reset");
        var size = surface.Size;
        var pos = surface.Position;
        var cursor = new Vector2(canvas.Size.X * .37f, canvas.Size.Y * .46f);
        var uv = (cursor - pos) / size;
        var at = Point(canvas, cursor);
        await Mouse(at, MouseButton.WheelUp, true);
        await Mouse(at, MouseButton.WheelUp, false);
        await Presented();
        Trace("zoom", "wheel-presented", at, canvas);
        bool wheelAnchored = surface.Size.X > size.X * 1.15f && MapPoint(uv).DistanceTo(cursor) < 2;
        var beforePan = surface.Position;
        await Mouse(at, MouseButton.Left, true);
        Trace("zoom", "drag-down", at, canvas);
        var delta = new Vector2(-60, 16);
        Motion(at + delta, delta, MouseButtonMask.Left);
        await Presented();
        Trace("zoom", "drag-motion-presented", at + delta, canvas);
        await Mouse(at + delta, MouseButton.Left, false);
        await Presented();
        Trace("zoom", "drag-release-presented", at + delta, canvas);
        bool panned = surface.Position.DistanceTo(beforePan) > 10 && canvas.Selected == null;
        using var shot = await Capture("02-zoom-and-pan");
        float width = surface.Size.X;
        await Press("zoom_in", trace: true);
        float zoomedIn = surface.Size.X;
        await Press("zoom_out", trace: true);
        float zoomedOut = surface.Size.X;
        await Press("reset", trace: true);
        bool restored = surface.Size.DistanceTo(size) < 2 && surface.Position.DistanceTo(pos) < 2;
        Need(wheelAnchored && panned && zoomedIn > width && zoomedOut < zoomedIn && Mathf.Abs(zoomedOut - width) < 2 && restored,
            $"zoom sequence wheelAnchored={wheelAnchored} panned={panned} width={width:F1}->{zoomedIn:F1}->{zoomedOut:F1} restored={restored}");
    }

    private async Task Timeline()
    {
        var expected = await OpenReference();
        await Press("first", trace: true);
        Need(timeline.Value == 0 && Button("previous").Disabled && DateAt(expected[0]),
            $"earliest button and lower boundary (value={timeline.Value}, previousDisabled={Button("previous").Disabled}, caption={timeline.AccessibilityName})");
        await Press("next");
        Need(timeline.Value == 1 && DateAt(expected[1]), "next button");
        await Press("previous");
        Need(timeline.Value == 0 && DateAt(expected[0]), "previous button");
        await SeekByPointer(.52f);
        int midpoint = (int)timeline.Value;
        Need(midpoint > 1 && midpoint < timeline.MaxValue - 1 && DateAt(expected[midpoint]), "slider pointer seeks to an interior period");
        await Press("latest");
        Need(timeline.Value == timeline.MaxValue && Button("next").Disabled && DateAt(expected[^1]), "latest button and upper boundary");
        await Choose(source, (int)WorldMapSourceMode.FutureScenario);
        Need(!timeline.Editable && timeline.MaxValue == 0 && Button("play").Disabled, "scenario is a single period");
        GD.Print($"ATLAS_MAP_TIMELINE reference={expected.Count} first={expected[0].Year} latest={expected[^1].Year} scenario={timeline.AccessibilityName}");
    }

    private async Task Playback()
    {
        var expected = await OpenReference();
        var play = Button("play");
        var body = play.GetParent().GetParent();
        var timer = body.GetChildren().OfType<Godot.Timer>().Single();
        await Choose(region, 1);
        string selectedRegion = canvas.Selected;
        Need(selectedRegion == EconomicRegionCatalog.ActiveIds[0], "playback starts with North America selected");
        int initial = (int)timeline.Value;
        Need(initial < timeline.MaxValue - 2, $"reference starts before the playback boundary (index={initial})");
        ulong startedAt = Time.GetTicksMsec();
        await Press("play", trace: true);
        Need(play.AccessibilityName == Loc.Tr("world_map.pause"), "play control enters the active state");
        await Until(() => timeline.Value > initial, "playback advances from the initial period");
        int advanced = (int)timeline.Value;
        GD.Print($"ATLAS_MAP_PLAYBACK phase=advanced ms={Time.GetTicksMsec() - startedAt} index={initial}->{advanced} caption={timeline.AccessibilityName}");
        Need(DateAt(expected[advanced]), "playing date follows the advancing cursor");
        ulong stoppingAt = Time.GetTicksMsec();
        await Press("play", trace: true);
        int stopped = (int)timeline.Value;
        string caption = timeline.AccessibilityName;
        int stoppedYear = expected[stopped].Year;
        GD.Print($"ATLAS_MAP_PLAYBACK phase=stop-click ms={Time.GetTicksMsec() - stoppingAt} index={advanced}->{stopped} " +
            $"year={stoppedYear} region={canvas.Selected} action={play.AccessibilityName} timerPeriod={timer.WaitTime:F3} untilTick={timer.TimeLeft:F3}");
        Need(play.AccessibilityName == Loc.Tr("world_map.play") && DateAt(expected[stopped]), "pause publishes the play action and the stopped period");
        ulong waitingAt = Time.GetTicksMsec();
        await Delay(timer.WaitTime * 2 + .1);
        await Presented();
        GD.Print($"ATLAS_MAP_PLAYBACK phase=stop-observed ms={Time.GetTicksMsec() - waitingAt} index={stopped}->{timeline.Value} caption={timeline.AccessibilityName}");
        var chart = Find<WorldMapTrendChart>(desk, "WorldMapTrend");
        Need(stopped == timeline.Value && caption == timeline.AccessibilityName && canvas.Selected == selectedRegion &&
            chart.Selected == stopped && chart.Points[chart.Selected].Year == stoppedYear,
            "pause keeps the same cursor, region and year across two timer intervals");
        await Press("play", trace: true);
        await Until(() => timeline.Value > stopped, "playback advances again after resuming");
        int resumed = (int)timeline.Value;
        GD.Print($"ATLAS_MAP_PLAYBACK phase=resumed index={stopped}->{resumed} region={canvas.Selected} caption={timeline.AccessibilityName}");
        Need(canvas.Selected == selectedRegion && DateAt(expected[resumed]), "resumed playback advances the year for the same region");
    }

    private async Task Trend()
    {
        var expected = await OpenReference();
        await Choose(region, 1);
        var chart = Find<WorldMapTrendChart>(desk, "WorldMapTrend");
        var scroll = drawer.FindChildren("*", "ScrollContainer", true, false).OfType<ScrollContainer>().Single();
        scroll.EnsureControlVisible(chart);
        await Presented();
        Need(chart.Points.Length == expected.Count && chart.Size.X > 20, "trend covers available years");
        int initial = (int)timeline.Value;
        int target = expected.Count * 2 / 3;
        Need(initial != target, "trend click starts from a different period");
        var point = Point(chart, new Vector2(10 + (chart.Size.X - 20) * target / (expected.Count - 1), 45));
        await Click(point, chart, "trend");
        var refreshed = Find<WorldMapTrendChart>(desk, "WorldMapTrend");
        GD.Print($"ATLAS_MAP_TREND index={initial}->{timeline.Value} target={target} chartSelection={refreshed.Selected} caption={timeline.AccessibilityName}");
        Need(timeline.Value == target && refreshed.Selected == target && DateAt(expected[target]), "trend pointer navigates timeline");
        using var shot = await Capture("03-reference-trend");
    }

    private async Task<IReadOnlyList<WorldMapPeriod>> OpenReference()
    {
        game.CloseAll();
        await Presented();
        await OpenMap();
        await Choose(source, (int)WorldMapSourceMode.HistoricalReference);
        var periods = game.ReadWorldMap(new(SourceMode: WorldMapSourceMode.HistoricalReference)).AvailablePeriods;
        Need(timeline.Editable && timeline.MaxValue == periods.Count - 1 && periods.Count > 10, "reference timeline matches available periods");
        return periods;
    }

    private Task SeekByPointer(float fraction)
    {
        var area = Box(timeline);
        return Click(new Vector2(area.Position.X + area.Size.X * fraction, area.GetCenter().Y), timeline, "slider");
    }

    private bool DateAt(WorldMapPeriod period) => timeline.AccessibilityName == Loc.TrF("world_map.year_end", period.Year);

    private async Task Legend()
    {
        await CloseDrawer();
        await Press("reset");
        await Choose(source, (int)WorldMapSourceMode.HistoricalReference);
        await Choose(metric, MetricIndex(WorldMapMetricId.ComputerAdoption));
        await Press("latest");
        await PickScale(WorldMapScaleMode.Absolute);
        var (ramp, swatch, labels) = LegendControls();
        Need(labels[0].Text == 0d.ToString("P1", U01Numbers.Culture) && labels[1].Text == 1d.ToString("P1", U01Numbers.Culture),
            "absolute legend endpoints");
        Need(labels[2].Text.Contains(Loc.Tr("world_map.missing")) && labels[2].Text.Contains(Loc.Tr("world_map.estimate")) &&
            labels[2].Text.Contains(Loc.Tr("world_map.schematic")), "legend explains missing, estimated and schematic data");
        using (var image = await Capture("04-absolute"))
        {
            Need(ColorDistance(Pixel(image, Point(ramp, new Vector2(3, ramp.Size.Y / 2))), Colors.White) < .18f &&
                ColorDistance(Pixel(image, Point(ramp, new Vector2(ramp.Size.X - 4, ramp.Size.Y / 2))), new Color(0, 1, 0)) < .18f,
                "rendered absolute ramp goes from white to green");
        }
        var absolute = canvas.Readings.ToDictionary(item => item.Key, item => item.Value.Fill);
        await PickScale(WorldMapScaleMode.Relative);
        Need(labels[2].Text.Contains(Loc.Tr("world_map.relative_hint")) && canvas.Readings.Any(entry =>
            ColorDistance(absolute[entry.Key], entry.Value.Fill) > .10f), "relative mode recalculates displayed colors");
        using (var image = await Capture("05-relative-shader"))
        {
            var seen = new List<string>();
            foreach (var (id, reading) in canvas.Readings.Where(item => !item.Value.Hatch))
                if (Samples(image, id).Any(actual => ColorDistance(actual, reading.Fill) < .10f)) seen.Add(id);
            Need(seen.Count >= 12 && seen.Select(id => canvas.Readings[id].Fill).Distinct().Count() >= 3,
                $"GPU renders expected interior palette colors ({seen.Count}/16)");
            GD.Print($"ATLAS_MAP_SHADER palette={seen.Count}/16 regions={string.Join(",", seen)}");
        }
        await Choose(metric, MetricIndex(WorldMapMetricId.HardwareSales));
        Need(scale.Selected == (int)WorldMapScaleMode.Relative && scale.IsItemDisabled(0), "count metric requires relative scale");
        Need(canvas.Readings.Values.All(reading => reading.Hatch), "unavailable reference marks all regions missing");
        using (var image = await Capture("06-missing-hatch"))
        {
            Color fill = canvas.Readings["NA"].Fill;
            var pixels = Samples(image, "NA").ToArray();
            int light = pixels.Count(actual => ColorDistance(actual, fill) < .035f);
            int dark = pixels.Count(actual => ColorDistance(actual, fill * .79f) < .05f);
            var hatch = Enumerable.Range(2, Math.Max(1, (int)swatch.Size.X - 4)).Select(x =>
                Pixel(image, Point(swatch, new Vector2(x, swatch.Size.Y / 2)))).ToArray();
            GD.Print($"ATLAS_MAP_HATCH light={light} dark={dark} swatchColors={hatch.Distinct().Count()}");
            Need(light > 0 && dark > 0 && hatch.Distinct().Count() >= 2, "rendered missing polygons and legend swatch both hatch");
        }
    }

    private async Task LongText()
    {
        Loc.CurrentLang = Array.IndexOf(Loc.LangNames, "de");
        GlobalSettings.UIScale = 1.25f;
        GetWindow().ContentScaleFactor = GlobalSettings.UIScale;
        await Until(() => source.GetItemText(1) == Loc.Tr("world_map.reference"), "live language refresh");
        await Choose(source, (int)WorldMapSourceMode.HistoricalReference);
        await Choose(metric, MetricIndex(WorldMapMetricId.PurchasingPower));
        await Choose(region, 1);
        await Press("latest");
        desk.Size = desk.MinimumWindowSize;
        desk.FitToAvailableBounds();
        await Frames(6);
        using var image = await Capture("07-de-125pct-compact");
        var (_, _, labels) = LegendControls();
        var bodyText = drawer.FindChildren("*", "Label", true, false).OfType<Label>()
            .FirstOrDefault(label => label.Text == Loc.Tr("world_map.power"));
        Need(metric.Text == Loc.Tr("world_map.power") && metric.TooltipText == metric.Text &&
            metric.TextOverrunBehavior == TextServer.OverrunBehavior.TrimEllipsis, "long German menu text has a full tooltip");
        Need(bodyText != null && bodyText.AutowrapMode != TextServer.AutowrapMode.Off &&
            Contains(Box(drawer), Box(bodyText)), "long detail text wraps within the drawer");
        Need(Contains(Box(desk), Box(labels[2])) && Contains(Box(desk), Box(timeline)) &&
            Contains(Box(desk), Box(Button("latest"))) && Contains(Box(desk), Box(Button("reset"))), "legend and controls remain inside the compact window");
        Need(Mathf.Abs(GetWindow().ContentScaleFactor - 1.25f) < .01f, "125% viewport scale");
        GD.Print($"ATLAS_MAP_LONG_TEXT factor={GetWindow().ContentScaleFactor} viewport={GetViewport().GetVisibleRect().Size} " +
            $"desk={Box(desk)} picker={Box(metric)} detail={Box(bodyText)} legend={Box(labels[2])}");
    }

    private (WorldMapRamp Ramp, WorldMapRamp Swatch, Label[] Labels) LegendControls()
    {
        var ramps = desk.FindChildren("*", "", true, false).OfType<WorldMapRamp>().ToArray();
        var ramp = ramps.Single(item => !item.Hatched);
        var swatch = ramps.Single(item => item.Hatched);
        return (ramp, swatch, ramp.GetParent().GetChildren().OfType<Label>().ToArray());
    }

    private IEnumerable<Color> Samples(Image image, string id) => interiors[id]
        .Select(MapPoint).Where(point => new Rect2(8, 44, canvas.Size.X - 16, canvas.Size.Y - 52).HasPoint(point))
        .Select(point => Pixel(image, Point(canvas, point)));

    private static float ColorDistance(Color a, Color b) => Math.Max(Math.Abs(a.R - b.R),
        Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

    private Color Pixel(Image image, Vector2 position)
    {
        var point = (Vector2I)(GetViewport().GetFinalTransform() * position);
        return image.GetPixel(point.X, point.Y);
    }

    private Vector2 MapPoint(Vector2 uv) => surface.Position + uv * surface.Size;
    private static Vector2 Point(Control control, Vector2 local) => control.GetGlobalTransformWithCanvas() * local;
    private static Rect2 Box(Control control) => new(Point(control, Vector2.Zero), control.Size * control.GetGlobalTransformWithCanvas().Scale.Abs());
    private static bool Contains(Rect2 outer, Rect2 inner) => outer.Grow(1).Encloses(inner);
    private static T Find<T>(Node root, string name) where T : Node => root.FindChildren(name, "", true, false).OfType<T>()
        .First(node => !node.IsQueuedForDeletion());
    private Button Button(string key) => Find<Button>(desk, "WorldMap_" + key);
    private int MetricIndex(WorldMapMetricId id) => WorldMapMetrics.All.ToList().FindIndex(item => item.Id == id);
    private Task PickScale(WorldMapScaleMode mode) => Choose(scale, (int)mode);
    private Task CloseDrawer() => drawer.Visible ? Press("close") : Task.CompletedTask;

    private async Task Choose(OptionButton option, int index)
    {
        Need(index >= 0 && index < option.ItemCount && !option.IsItemDisabled(index), $"selectable option {option.Name} {index}");
        if (option.Selected == index) return;
        await Click(Box(option).GetCenter(), option, option == region ? "region-picker" : null);
        var menu = option.GetPopup();
        Need(menu.Visible, $"{option.Name} popup opens through the viewport (hover={Describe(GetViewport().GuiGetHoveredControl())})");
        for (int step = 0; menu.Visible && menu.GetFocusedItem() != index && step < menu.ItemCount; step++)
        {
            var direction = menu.GetFocusedItem() <= index ? Key.Down : Key.Up;
            await PopupKey(menu, direction);
        }
        Need(menu.Visible && menu.GetFocusedItem() == index,
            $"{option.Name} popup focuses option {index} (actual={menu.GetFocusedItem()}, visible={menu.Visible}, window={menu.GetWindowId()})");
        await PopupKey(menu, Key.Enter);
        await Presented();
        Need(option.Selected == index && !menu.Visible, $"{option.Name} selects {index}, got {option.Selected}");
    }

    private async Task PopupKey(PopupMenu menu, Key key)
    {
        foreach (bool down in new[] { true, false })
        {
            using var input = new InputEventKey { WindowId = menu.GetWindowId(), Keycode = key, PhysicalKeycode = key, Pressed = down };
            Input.ParseInputEvent(input);
            await Frames(1);
        }
    }

    private async Task Press(string key, bool trace = false)
    {
        var button = Button(key);
        Need(button.IsVisibleInTree() && !button.Disabled, $"enabled button {key}");
        await Click(Box(button).GetCenter(), button, trace ? key : null);
    }

    private async Task Click(Vector2 point, Control target = null, string trace = null)
    {
        var button = target as BaseButton;
        ulong started = Time.GetTicksMsec();
        void Log(string stage) { if (trace != null) Trace(trace, stage, point, target, Time.GetTicksMsec() - started); }
        void Down() => Log("signal-button_down");
        void Pressed() => Log("signal-pressed");
        void Up() => Log("signal-button_up");
        void Received(InputEvent input)
        {
            if (input is InputEventMouseButton mouse && mouse.ButtonIndex == MouseButton.Left)
                Log(mouse.Pressed ? "target-gui-down" : "target-gui-up");
        }
        if (trace != null)
        {
            target.GuiInput += Received;
            if (button != null)
            {
                button.ButtonDown += Down;
                button.Pressed += Pressed;
                button.ButtonUp += Up;
            }
        }
        try
        {
            Log("before-motion");
            Motion(point, point - GetViewport().GetMousePosition(), 0);
            if (trace != null) await Presented();
            Log("hover-presented");
            await Mouse(point, MouseButton.Left, true);
            Log("down-process");
            if (trace != null) await Presented();
            Log("down-presented");
            await Mouse(point, MouseButton.Left, false);
            Log("up-process");
            await Presented();
            Log("up-presented");
        }
        finally
        {
            if (trace != null && GodotObject.IsInstanceValid(target)) target.GuiInput -= Received;
            if (trace != null && GodotObject.IsInstanceValid(button))
            {
                button.ButtonDown -= Down;
                button.Pressed -= Pressed;
                button.ButtonUp -= Up;
            }
        }
    }

    private void Trace(string step, string stage, Vector2 point, Control target, ulong? elapsed = null)
    {
        var viewport = GetViewport();
        bool alive = GodotObject.IsInstanceValid(target);
        var bounds = alive ? Box(target) : default;
        string button = alive && target is BaseButton b
            ? $"disabled={b.Disabled} down={b.ButtonPressed} action={b.ActionMode}" : "button=n/a";
        if (alive && target is Button labeled) button += $" label={labeled.Text}";
        GD.Print($"ATLAS_MAP_INPUT step={step} phase={stage} tick={Time.GetTicksMsec()} elapsedMs={elapsed} " +
            $"processFrame={Engine.GetProcessFrames()} renderFrame={Engine.GetFramesDrawn()} " +
            $"point={point} actualMouse={viewport.GetMousePosition()} target={Describe(target)} bounds={bounds} inside={alive && bounds.HasPoint(point)} " +
            $"hover={Describe(viewport.GuiGetHoveredControl())} focus={Describe(viewport.GuiGetFocusOwner())} {button} " +
            $"canvasPressed={MapPressed?.GetValue(canvas)} canvasDragging={MapDragging?.GetValue(canvas)} " +
            $"deskDragging={DeskDragging?.GetValue(desk)} deskResizing={DeskResizing?.GetValue(desk)} " +
            $"deskSize={desk.Size} canvasSize={canvas.Size} surfaceSize={surface.Size} surfacePosition={surface.Position} " +
            $"timeline={timeline.Value}/{timeline.MaxValue} date={timeline.AccessibilityName}");
    }

    private static string Describe(Control control) => GodotObject.IsInstanceValid(control)
        ? $"{control.Name}#{control.GetInstanceId()}:{control.GetClass()}" : "none";

    private async Task Mouse(Vector2 point, MouseButton button, bool pressed)
    {
        using var input = new InputEventMouseButton { Position = point, GlobalPosition = point, ButtonIndex = button,
            Pressed = pressed, ButtonMask = pressed && button == MouseButton.Left ? MouseButtonMask.Left : 0 };
        GetViewport().PushInput(input, true);
        await Frames(1);
    }

    private void Motion(Vector2 point, Vector2 relative, MouseButtonMask buttons)
    {
        using var input = new InputEventMouseMotion { Position = point, GlobalPosition = point, Relative = relative, ButtonMask = buttons };
        GetViewport().PushInput(input, true);
    }

    private async Task<Image> Capture(string name)
    {
        await Frames(3);
        await Presented();
        var image = GetViewport().GetTexture().GetImage();
        Need(image != null && image.GetSize() == Pixels, $"{name} viewport is exactly {Pixels}, got {image?.GetSize()}");
        Need(image.SavePng(Path.Combine(output, name + ".png")) == Error.Ok, $"saved viewport {name}");
        return image;
    }

    private async Task Frames(int count = 2)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Presented()
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await Frames(1);
    }

    private async Task Delay(double seconds) => await ToSignal(GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);

    private async Task Until(Func<bool> condition, string message)
    {
        for (int i = 0; i < 30 && !condition(); i++) await Delay(.08);
        Need(condition(), message);
    }

    private async Task Check(string name, Func<Task> check)
    {
        try { await check(); GD.Print($"ATLAS_MAP_PASS {name}"); }
        catch (Exception ex) { failures.Add(name); GD.PrintErr($"ATLAS_MAP_FAIL {name}: {ex}"); }
    }

    private static void Need(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

public partial class GameManager
{
    internal void AtlasMapQaSetOpeningSeed(ulong seed) => _annualOpeningSeed = seed;

    internal void AtlasMapQaSetClosedMonth()
    {
        if (GameMonth != 0 || Industry.LastMonth != 0)
            throw new InvalidOperationException("Atlas map fixture requires a fresh career");
        GameMonth = Industry.LastMonth = 1;
    }
}
#endif
