using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager
{
    internal void ShowWorldMap()
    {
        var window = MakeWorkspaceWindow(Loc.Tr("world_map.title"), new(1500, 830), new(570, 390));
        window.Name = "WorldMapDesk";
        var body = WorkspaceUi.Body(window);
        body.OffsetTop = ManagementHeaderHeight * UIScale + 5;
        body.OffsetBottom = -8;
        body.AddThemeConstantOverride("separation", 5);
        new MapDeskView(this, window, body).Build();
    }

    private sealed class MapDeskView(GameManager owner, DragPanel window, VBoxContainer root)
    {
        private WorldMapQuery query = new();
        private MapFrame frame;
        private readonly WorldMapCanvas canvas = new() { Name = "WorldMapCanvas" };
        private readonly Control stage = new() { SizeFlagsVertical = Control.SizeFlags.ExpandFill, ClipContents = true };
        private readonly PanelContainer drawer = new() { Name = "WorldMapDetails", Visible = false };
        private readonly ScrollContainer scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        private readonly VBoxContainer details = WorkspaceUi.Stack(6);
        private readonly HSlider slider = new() { Name = "WorldMapTimeline", Step = 1, LayoutDirection = Control.LayoutDirectionEnum.Ltr };
        private readonly WorldMapDecades ticks = new() { CustomMinimumSize = new(0, 16), MouseFilter = Control.MouseFilterEnum.Ignore };
        private readonly Godot.Timer timer = new() { WaitTime = .8, Autostart = true };
        private readonly string[] regions = EconomicRegionCatalog.ActiveIds.ToArray();
        private readonly List<Action> translations = new();
        private readonly List<OptionButton> choices = new();
        private OptionButton metric, source, scale, region;
        private Label when, legendNote, low, high;
        private Button previous, next, play, first, latest;
        private int language = -1, index;
        private bool playing, updating;
        private static string T(string key) => Loc.Tr("world_map." + key);
        private static string Metric(WorldMapMetricId id) => T(id switch
        {
            WorldMapMetricId.ComputerAdoption => "pc", WorldMapMetricId.ComputerUsers => "users",
            WorldMapMetricId.InternetUsers => "internet", WorldMapMetricId.Population => "population",
            WorldMapMetricId.PurchasingPower => "power", WorldMapMetricId.InstalledComputers => "hardware",
            WorldMapMetricId.HardwareSales => "hardware_sales", WorldMapMetricId.GameReleases => "games",
            WorldMapMetricId.GameSales => "game_sales", _ => "companies"
        });
        private static string Date(WorldMapPeriod p) => p.Kind switch
        {
            WorldMapPeriodKind.Opening => Loc.TrF("world_map.opening", p.Year),
            WorldMapPeriodKind.YearEnd => Loc.TrF("world_map.year_end", p.Year),
            _ => Loc.TrF("world_map.as_of", p.Year, p.Month)
        };
        private static string Percent(double n) => n > 0 && n < .00001
            ? "<" + .00001d.ToString("P3", U01Numbers.Culture)
            : n.ToString(n > 0 && n < .001 ? "P3" : "P1", U01Numbers.Culture);
        private static string Number(double n) => n > 0 && n < 1 ? "<1" : n.ToString("N0", U01Numbers.Culture);
        private string Value(double? n) => n is not double v ? "—" : frame.Legend.Unit == "%" ? Percent(v) : Number(v);
        private static string Status(WorldMapRow r) => T(r.Status.ToString().ToLowerInvariant());
        private static HBoxContainer Row(Control parent)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 5);
            parent.AddChild(row);
            return row;
        }
        private OptionButton Choice(Control parent, string name, float weight, Action<int> select)
        {
            var picker = new OptionButton { Name = "WorldMap" + name, FitToLongestItem = false,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, SizeFlagsStretchRatio = weight,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            StyleBusinessPicker(picker);
            picker.CustomMinimumSize = new(48, 32);
            picker.ItemSelected += i => { if (!updating) select((int)i); };
            choices.Add(picker);
            parent.AddChild(picker);
            return picker;
        }
        private Button ActionKey(Control parent, string key, string symbol, Action press)
        {
            var button = new Button { Name = "WorldMap_" + key, Text = symbol, CustomMinimumSize = new(34, 32),
                MouseDefaultCursorShape = Control.CursorShape.PointingHand };
            button.AddThemeFontSizeOverride("font_size", 15);
            button.Pressed += press;
            parent.AddChild(button);
            translations.Add(() => button.AccessibilityName = button.TooltipText = T(key));
            return button;
        }
        private static Label Line(Control parent, int size = 13)
        {
            var label = WorkspaceUi.Text("", size);
            label.AutowrapMode = TextServer.AutowrapMode.Off;
            label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            parent.AddChild(label);
            return label;
        }

        internal void Build()
        {
            var top = Row(root);
            metric = Choice(top, "Metric", 2, i => Change(query with { MetricId = WorldMapMetrics.All[i].Id }));
            source = Choice(top, "Source", 1.2f, i => Change(query with { SourceMode = (WorldMapSourceMode)i, Period = null }));
            scale = Choice(top, "Scale", 1, i => Change(query with { ScaleMode = (WorldMapScaleMode)i }));
            root.AddChild(stage);
            canvas.Pick = Select;
            stage.AddChild(canvas);
            var tools = Row(stage);
            tools.LayoutDirection = Control.LayoutDirectionEnum.Ltr;
            tools.MouseFilter = Control.MouseFilterEnum.Ignore;
            region = Choice(tools, "Region", 1, i => { Select(i == 0 ? null : regions[i - 1]); canvas.Locate(query.RegionId); });
            region.GetPopup().AboutToPopup += () =>
            {
                var menu = region.GetPopup();
                var viewport = window.GetViewport().GetVisibleRect().Size;
                menu.MaxSize = new Vector2I((int)(viewport.X - 24), (int)(viewport.Y * .68f));
            };
            ActionKey(tools, "zoom_out", "−", () => canvas.Zoom(.8f));
            ActionKey(tools, "zoom_in", "+", () => canvas.Zoom(1.25f));
            ActionKey(tools, "reset", "↺", canvas.ResetView);
            stage.AddChild(drawer);
            drawer.AddThemeStyleboxOverride("panel", UiTheme.Box("card", "Fieldnotes"));
            var sidebar = WorkspaceUi.Stack(5);
            drawer.AddChild(sidebar);
            var header = Row(sidebar);
            var regionName = Line(header, 17);
            regionName.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            ActionKey(header, "close", "×", () => Select(null));
            scroll.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
            sidebar.AddChild(scroll);
            scroll.AddChild(details);
            void Layout()
            {
                float w = stage.Size.X, h = stage.Size.Y;
                float side = Mathf.Min(w, w < 760 ? Mathf.Clamp(w * .41f, 222, 260) : Mathf.Clamp(w * .245f, 286, 336));
                bool dock = w >= 1090 && drawer.Visible;
                bool compact = drawer.Visible && w < 1090;
                float mapWidth = Mathf.Max(1, w - (dock || compact ? side + 6 : 0));
                canvas.Size = new(mapWidth, h);
                drawer.Size = new(side, h);
                drawer.Position = new(w - side, 0);
                float available = mapWidth;
                float bar = Mathf.Clamp(available - 14, 200, 404);
                region.AddThemeFontSizeOverride("font_size", compact && available < 400 ? 13 : 14);
                regionName.AddThemeFontSizeOverride("font_size", side < 260 ? 14 : 17);
                tools.Size = new(bar, 32);
                tools.Position = new(available - bar - 7, 6);
                if (query.RegionId != null) regionName.Text = regionName.TooltipText = EconomicRegionCatalog.Label(query.RegionId);
            }
            stage.Resized += Layout;
            drawer.VisibilityChanged += Layout;
            updateLayout = Layout;
            var legend = Row(root);
            legend.LayoutDirection = Control.LayoutDirectionEnum.Ltr;
            low = Line(legend);
            var ramp = new WorldMapRamp { CustomMinimumSize = new(92, 20), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            legend.AddChild(ramp);
            high = Line(legend);
            legend.AddChild(new WorldMapRamp { Hatched = true, CustomMinimumSize = new(22, 20) });
            legendNote = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
            legendNote.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            legendNote.SizeFlagsStretchRatio = 2.8f;
            legend.AddChild(legendNote);
            var time = Row(root);
            when = Line(time, 14);
            when.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            when.TooltipText = when.Text;
            first = ActionKey(time, "first", "|‹", () => Seek(0));
            previous = ActionKey(time, "previous", "‹", () => Seek(index - 1));
            play = ActionKey(time, "play", "▶", Toggle);
            foreach (var key in new[] { "font_color", "font_hover_color", "font_focus_color", "font_pressed_color", "font_hover_pressed_color" })
                play.AddThemeColorOverride(key, new Color("123c49"));
            play.AddThemeColorOverride("font_disabled_color", new Color("627d84"));
            play.AddThemeFontSizeOverride("font_size", 17);
            var track = WorkspaceUi.Stack(0);
            track.SizeFlagsStretchRatio = 2.4f;
            time.AddChild(track);
            track.AddChild(slider);
            track.AddChild(ticks);
            slider.ValueChanged += v => { if (!updating) Seek((int)v); };
            next = ActionKey(time, "next", "›", () => Seek(index + 1));
            latest = ActionKey(time, "latest", "»", () => Change(query with { Period = query.SourceMode == WorldMapSourceMode.Career
                ? frame.LatestCareerPeriod : frame.AvailablePeriods.Count > 0 ? frame.AvailablePeriods[^1] : null }));
            latest.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            latest.CustomMinimumSize = new(80, 32);
            timer.Timeout += Tick;
            root.AddChild(timer);
            Refresh();
        }
        private Action updateLayout;

        private void Select(string id)
        {
            if (query.RegionId != id) scroll.ScrollVertical = 0;
            query = query with { RegionId = id };
            Refresh();
        }
        private void Change(WorldMapQuery value)
        {
            playing = false;
            query = value;
            Refresh();
        }
        private void Seek(int i)
        {
            if ((uint)i < (uint)frame.AvailablePeriods.Count) Change(query with { Period = frame.AvailablePeriods[i] });
        }
        private void Toggle()
        {
            playing = !playing;
            if (playing && index >= frame.AvailablePeriods.Count - 1) query = query with { Period = frame.AvailablePeriods[0] };
            timer.Start();
            Refresh();
        }
        private void Tick()
        {
            if (!window.IsVisibleInTree() || window.IsQueuedForDeletion() || choices.Any(p => p.GetPopup().Visible)) return;
            if (playing && index + 1 < frame.AvailablePeriods.Count)
            {
                query = query with { Period = frame.AvailablePeriods[index + 1] };
                if (index + 2 == frame.AvailablePeriods.Count) playing = false;
                Refresh();
            }
            else Refresh(true);
        }
        private void Translate()
        {
            language = Loc.CurrentLang;
            window.SetWorkspaceTitle(T("title"));
            foreach (var picker in choices) picker.Clear();
            foreach (var item in WorldMapMetrics.All) metric.AddItem(Metric(item.Id));
            foreach (string key in new[] { "game", "reference", "scenario" }) source.AddItem(T(key));
            scale.AddItem(T("absolute"));
            scale.AddItem(T("relative"));
            region.AddItem(T("region"));
            foreach (string id in regions) region.AddItem(EconomicRegionCatalog.Label(id));
            foreach (var translate in translations) translate();
            latest.Text = T("latest");
            canvas.AccessibilityName = T("title");
        }
        private void Refresh(bool checkRevision = false)
        {
            bool absolute = WorldMapMetrics.Get(query.MetricId).AbsoluteMaximum.HasValue;
            if (!absolute) query = query with { ScaleMode = WorldMapScaleMode.Relative };
            var read = owner.ReadWorldMap(query);
            if (checkRevision && language == Loc.CurrentLang && frame.Revision == read.Revision && frame.Period == read.Period
                && frame.Rows.Select(r => (r.Status, r.Value)).SequenceEqual(read.Rows.Select(r => (r.Status, r.Value)))) return;
            frame = read;
            updating = true;
            try
            {
                if (language != Loc.CurrentLang) Translate();
                metric.Select(WorldMapMetrics.All.ToList().FindIndex(m => m.Id == query.MetricId));
                source.Select((int)query.SourceMode);
                scale.Select((int)query.ScaleMode);
                scale.SetItemDisabled(0, !absolute);
                scale.SetItemDisabled(1, !frame.Legend.RelativeAvailable);
                scale.Disabled = !absolute || !frame.Legend.RelativeAvailable && query.ScaleMode == WorldMapScaleMode.Absolute;
                region.Select(Array.IndexOf(regions, query.RegionId) + 1);
                foreach (var picker in choices) picker.AccessibilityName = picker.TooltipText = picker.Text;
                var periods = frame.AvailablePeriods;
                index = Math.Max(0, periods.ToList().IndexOf(frame.Period));
                when.Text = when.TooltipText = slider.AccessibilityName = Date(frame.Period);
                latest.Disabled = query.SourceMode == WorldMapSourceMode.Career ? !frame.LatestCareerPeriod.HasValue : periods.Count == 0;
                latest.TooltipText = latest.AccessibilityName = frame.ShowingLatestRecordedPeriod && frame.LatestCareerPeriod is WorldMapPeriod current
                    ? T("latest") + " · " + Date(current) : T("latest");
                first.Disabled = previous.Disabled = index == 0;
                next.Disabled = index >= periods.Count - 1;
                play.Disabled = periods.Count < 2;
                slider.Editable = periods.Count > 1;
                slider.MaxValue = Math.Max(0, periods.Count - 1);
                slider.Value = index;
                if (play.Disabled) playing = false;
                play.Text = playing ? "Ⅱ" : "▶";
                play.TooltipText = play.AccessibilityName = T(playing ? "pause" : "play");
                ticks.Years = periods.Select(p => p.Year).ToArray();
                ticks.QueueRedraw();
                low.Text = Value(frame.Legend.Min);
                high.Text = Value(frame.Legend.Max);
                low.CustomMinimumSize = new(low.GetThemeFont("font").GetStringSize(low.Text, fontSize: 13).X + 4, 0);
                high.CustomMinimumSize = new(high.GetThemeFont("font").GetStringSize(high.Text, fontSize: 13).X + 4, 0);
                var notes = new List<string> { T("missing"), "≈ " + T("estimate"), T("schematic") };
                if (query.ScaleMode == WorldMapScaleMode.Relative) notes.Add(T("relative_hint"));
                if (frame.Legend.Uniform) notes.Add(T("equal"));
                if (frame.Legend.VisibleCount == 0) notes.Add(frame.Rows.Any(r => r.Status == WorldMapStatus.Restricted) ? T("restricted") : T("no_history"));
                legendNote.Text = string.Join("   ·   ", notes);
                legendNote.TooltipText = query.MetricId == WorldMapMetricId.ComputerAdoption ? T("definition") : Metric(query.MetricId);
                canvas.Selected = query.RegionId;
                canvas.Readings.Clear();
                foreach (var row in frame.Rows)
                {
                    bool locked = row.Status == WorldMapStatus.Restricted;
                    string value = row.Value.HasValue ? Value(row.Value) : Status(row);
                    string text = row.Value.HasValue ? (row.Status == WorldMapStatus.Estimate ? "≈" : "") + value : locked ? "×" : "";
                    var fill = row.ColorPosition is double p ? WorldMapRamp.At(p) : locked ? new Color("758897") : new Color("d4dadd");
                    string hint = string.Join("\n", EconomicRegionCatalog.Label(row.RegionId), value, Date(row.Period));
                    if (row.Value.HasValue) hint += " · " + Status(row);
                    canvas.Readings[row.RegionId] = new(fill, !row.Value.HasValue, text, hint);
                }
                canvas.PaintRows();
                drawer.Visible = query.RegionId != null;
                updateLayout();
                DrawDetails();
            }
            finally { updating = false; }
        }

        private void DrawDetails()
        {
            WorkspaceUi.Clear(details);
            var row = frame.Rows.FirstOrDefault(r => r.RegionId == query.RegionId);
            if (row == null) return;
            void Detail(string text, int size = 14, Color? ink = null) => details.AddChild(WorkspaceUi.Text(text, size, ink));
            Detail(Metric(row.MetricId), 14, WorkspaceUi.Muted);
            Detail(row.Value.HasValue ? Value(row.Value) : Status(row), row.Value.HasValue ? 28 : 18, WorkspaceUi.Accent);
            Detail(Date(row.Period) + " · " + source.Text, 13);
            if (row.Value.HasValue) Detail(Status(row) + (row.Min.HasValue ? "  " + Value(row.Min) + " – " + Value(row.Max) : ""), 13, WorkspaceUi.Muted);
            if (row.Coverage is double c) Detail(Loc.TrF("world_map.coverage", Percent(c)));
            details.AddChild(new HSeparator());
            Detail(T("trend"), 15);
            if (frame.VisibleTrend.Any(r => r.Value.HasValue))
            {
                var points = frame.VisibleTrend.Select(r => new WorldMapTrendChart.Point(r.Period.Year, r.Value,
                    r.Status == WorldMapStatus.Estimate, r.Period.Year + "  ·  " + (r.Status == WorldMapStatus.Estimate ? "≈" : "") + Value(r.Value))).ToArray();
                details.AddChild(new WorldMapTrendChart { Name = "WorldMapTrend", Points = points, Selected = index, Seek = Seek, AccessibilityName = T("trend") });
            }
            else Detail(row.Status == WorldMapStatus.Restricted ? T("restricted") : T("no_history"), 13, WorkspaceUi.Muted);
            if (row.Status == WorldMapStatus.Restricted) return;
            if (row.SampleValue is double sample) Detail(T("sample") + "  " + Percent(sample));
            if (row.Users is long users) Detail(T("users") + "  " + Number(users));
            if (row.Population is long pop) Detail(T("population") + "  " + Number(pop));
            if (row.MetricId == WorldMapMetricId.ComputerAdoption) Detail(T("definition"), 13, WorkspaceUi.Muted);
            if (row.KnownAt is DateOnly known) Detail(known.ToString("d", U01Numbers.Culture), 13, WorkspaceUi.Muted);
            if (row.SourceRefs.Count > 0) Detail(string.Join(" · ", row.SourceRefs), 12, WorkspaceUi.Muted);
        }
    }
}

internal partial class WorldMapRamp : Control
{
    internal bool Hatched;
    // OKLab interpolation from sRGB white to pure green, with exact gamut endpoints.
    internal static Color At(double position)
    {
        float t = Mathf.Clamp((float)position, 0, 1);
        if (t <= 0) return Colors.White;
        if (t >= 1) return new Color(0, 1, 0);
        float l = 1 - .1335604f * t, a = -.2338876f * t, b = .1794985f * t;
        static float Cube(float x) => x * x * x;
        float x = Cube(l + .39633778f * a + .21580376f * b);
        float y = Cube(l - .10556135f * a - .06385417f * b);
        float z = Cube(l - .08948418f * a - 1.29148555f * b);
        return new Color(Mathf.Clamp(4.0767417f*x - 3.3077116f*y + .23096993f*z, 0, 1), 1,
            Mathf.Clamp(-.00419609f*x - .7034186f*y + 1.7076147f*z, 0, 1)).LinearToSrgb();
    }
    public override void _Draw()
    {
        var box = new Rect2(0, Size.Y / 2 - 6, Size.X, 12);
        if (Hatched)
        {
            DrawRect(box, new Color("d4dadd"));
            for (float i = 2; i < Size.X - 10; i += 6) DrawLine(new(i, box.End.Y), new(i + 10, box.Position.Y), new Color("8896a2"), 2);
        }
        else for (int i = 0; i < 96; i++) DrawRect(new(Size.X * i / 96, box.Position.Y, Size.X / 96 + .6f, 12), At(i / 95d));
        DrawRect(box, new Color("748381"), false, 1);
    }
}
