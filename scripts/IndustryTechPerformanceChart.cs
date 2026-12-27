using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed record IndustryTechChartPoint(int Month, double? Industry, double? Flagship, string Model, double? Gain, int? StrikeMonth, double? FlagshipDelta, double? ResearchPaid, string IndustryModel, bool MarketClose, bool PartialMarket = false)
{
    internal double? FlagshipGain => ResearchPaid > 0 ? 1000 * FlagshipDelta / ResearchPaid : null;
}

public partial class GameManager
{
    // LastOrders and PriorPerformance are replaced at the next retail close. A generation
    // may already have changed in the subsequent competitor phase of the same month.
    private (int Month, string Model, double Score)? LastChartMarketClose()
    {
        var market = MarketRivals;
        var close = Kernel.World.LastOrDefault(w => w.Month / 3 == market.Quarter && w.RivalShipments > 0);
        if (close == null) return null;
        var sellers = market.Firms.Where(f => f.LastOrders > 0 && f.MarketShare > 0).ToArray();
        // Use the settled share even if the firm was acquired after this close.
        if (sellers.Sum(f => (long)f.LastOrders) != close.RivalShipments) return null;
        var best = sellers.MaxBy(f => f.PriorPerformance);
        if (best == null || !double.IsFinite(best.PriorPerformance) || best.PriorPerformance <= 0) return null;
        if (!best.ShippedModels.TryGetValue(best.ModelQuarter, out var model) || model.FirstShipment > close.Month ||
            model.TotalShipped < best.LastOrders) return null;
        // An order total may include runout stock. An older, multi-model catalogue does not
        // identify which SKU sold this quarter unless the current model actually debuted in it.
        if (model.FirstShipment != close.Month && best.ShippedModels.Count > 1) return null;
        return (close.Month, $"{best.Name} ({EngineeringDate(best.ModelQuarter * 3)})", best.PriorPerformance);
    }

    internal IndustryTechChartPoint[] TechnologyChartHistory()
    {
        var tech = IndustryTech;
        var launches = (from product in Hardware.Products
            where product.FirstSale is { Units: > 0 } && product.ShippedUnits > 0 &&
                (!product.Blueprint.Binning || product.BinBook.Months.GetValueOrDefault(product.FirstSale.Month)?.FlagSold > 0) &&
                (IndustryHardwareDesign.IsPlatform(product.Blueprint.Form) || product.Blueprint.Form == IndustryDevice.Arcade)
            join receipt in MarketRivals.Hardware on RivalHardwareId(product) equals receipt.Id
            let month = product.FirstSale.Month
            where receipt.Quarter == month / 3 && month <= GameMonth && double.IsFinite(receipt.Performance) && receipt.Performance > 0
            select (Month: month, product.Name, Score: receipt.Performance))
            .OrderBy(p => p.Month).ToArray();
        var samples = tech.PerformanceHistory.ToLookup(p => p.Month);
        var funding = tech.RecentFunding.Where(r => r.Architecture + r.Process + r.Compiler > 0).Select(r => r.Month).ToHashSet();
        var strikes = Frontiers.Races.Where(r => r.StrikeMonth >= 0).Select(r => r.StrikeMonth).ToHashSet();
        // The cash journal retains whole fiscal years even after the monthly transaction buffer rolls over.
        // Group appropriations are booked as industry_budget, separately from direct research charges.
        var appropriations = Gov.Receipts.Where(r => TechRoadmap.Focuses.Contains(r.Area)).ToLookup(r => CalendarYearAt(r.Month));
        var years = _res.AnnualCashHistory().Where(y => !y.Partial && y.Year >= CampaignStartYear && y.Year <= CalendarYearAt(tech.LastSettledMonth))
            .ToDictionary(y => Math.Min(tech.LastSettledMonth, (y.Year - CampaignStartYear) * 12 + 11), y =>
                -y.Lines.Where(l => l.Category == "research" && !l.Income).Sum(l => l.Amount) + appropriations[y.Year].Sum(r => r.Paid));
        var closes = Industry.MarketDeviceSales.GroupBy(s => s.Month).ToDictionary(g => g.Key, g => (
            Best: g.Where(s => s.Performance.HasValue).MaxBy(s => s.Performance), Partial: g.Any(s => !s.Performance.HasValue)));
        var market = closes.Count == 0 ? LastChartMarketClose() : null;
        // Current retail specifications are identifiable for catalogued, shipped rival models.
        // Query them only for today. Reading an old save must never backdate a live listing.
        var shelf = MarketRivals.Firms.Where(f => IndependentRival(f) && f.ShippedModels.TryGetValue(f.ModelQuarter, out var shipped) &&
            shipped.Players > 0 && shipped.FirstShipment <= GameMonth && double.IsFinite(f.Performance) && f.Performance > 0)
            .MaxBy(f => f.Performance);
        var months = samples.Select(g => g.Key).Concat(closes.Keys).Concat(years.Keys).Concat(launches.Select(p => p.Month)).Concat(strikes).Append(market?.Month ?? tech.LastSettledMonth).Append(tech.LastSettledMonth).Distinct().Order();
        var points = new List<IndustryTechChartPoint>();
        double? own = null;
        string model = "";
        int launch = 0;
        foreach (int month in months)
        {
            var sample = samples[month].LastOrDefault();
            bool recorded = closes.TryGetValue(month, out var sold);
            bool atClose = recorded || market?.Month == month;
            bool live = !atClose && month == GameMonth && shelf != null;
            double? rival = recorded ? sold.Best?.Performance : atClose ? market.Value.Score : live ? shelf.Performance : null;
            string rivalName = sold.Best is {} best ? $"{best.Maker} ({EngineeringDate(best.ModelQuarter * 3)})" :
                market?.Month == month ? market.Value.Model : live ? $"{shelf.Name} ({EngineeringDate(shelf.ModelQuarter * 3)})" : null;
            while (launch < launches.Length && launches[launch].Month == month)
            {
                var device = launches[launch++];
                if (!own.HasValue || device.Score > own) { own = device.Score; model = device.Name; }
            }
            // A zero receipt historically represented both an unfunded month and a zero gain.
            // Only show a measured zero when the corresponding paid allocation is still available.
            double? gain = null;
            if (sample != null && (sample.GainPerThousand != 0 || funding.Contains(month)))
                gain = sample.GainPerThousand;
            double? delta = null, spent = null;
            if (years.TryGetValue(month, out var expense) && own.HasValue) {
                int firstMonth = month - month % 12;
                double? opening = launches.Where(l => l.Month < firstMonth).Max(l => (double?)l.Score);
                if (opening.HasValue) { delta = own.Value - opening.Value; spent = expense; }
            }
            double? industry = rival.HasValue ? Math.Max(rival.Value, own ?? 0) : null;
            points.Add(new(month, industry, own, model, gain, strikes.Contains(month) ? month : null, delta, spent,
                industry.HasValue && own >= rival ? model : rivalName, atClose, sold.Partial));
        }
        return points.ToArray();
    }

    private void BuildTechnologyPlot(Container parent, Node desk)
    {
        var box = WorkspaceUi.Card(parent);
        var graph = new IndustryTechPerformanceChart { Name = "TechnologyPlot", Points = TechnologyChartHistory(), Date = EngineeringDate,
            CustomMinimumSize = new(0, 147), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            FocusMode = Control.FocusModeEnum.All, MouseFilter = Control.MouseFilterEnum.Pass };
        var legend = WorkspaceUi.Actions(); box.AddChild(legend);
        void Key(string label, Color ink, bool dashed)
        {
            var row = new HBoxContainer(); legend.AddChild(row);
            var swatch = new Control { CustomMinimumSize = new(24, 0), MouseFilter = Control.MouseFilterEnum.Ignore };
            row.AddChild(swatch);
            swatch.Draw += () => {
                var a = new Vector2(1, swatch.Size.Y / 2); var b = a + new Vector2(22, 0);
                if (dashed) swatch.DrawDashedLine(a, b, ink, 2, 4); else swatch.DrawLine(a, b, ink, 3);
            };
            var caption = WorkspaceUi.Text(label, 14);
            caption.AutowrapMode = TextServer.AutowrapMode.Off;
            row.AddChild(caption);
        }
        Key(IndustryTechPerformanceChart.IndustryLabel, IndustryTechPerformanceChart.IndustryInk, false);
        Key(IndustryTechPerformanceChart.OwnLabel, WorkspaceUi.Accent, true);
        var toggle = new CheckBox { Name = "TechnologyGain", Text = Loc.UiText("显示每 ¥1,000 研发经费带来的性能增量（紫线，右轴）", "Show performance gained per ¥1,000 of research spending (purple, right axis)"), AutowrapMode = TextServer.AutowrapMode.WordSmart,
            ButtonPressed = desk.HasMeta("tech_gain") && desk.GetMeta("tech_gain").AsBool() };
        box.AddChild(toggle);
        var measure = new OptionButton { Name = "TechnologyGainMeasure", FitToLongestItem = false, Visible = toggle.ButtonPressed,
            AccessibilityName = Loc.UiText("经费回报口径", "Research return measure") };
        measure.AddItem(Loc.UiText("出货旗舰 · 每年实际支出（当年截至本月）", "Shipped flagship · annual cash spent (current year to date)"));
        measure.AddItem(Loc.UiText("实验室架构 · 采样月实际投入", "Lab architecture · settled funding in the sample month"));
        measure.Select(desk.HasMeta("tech_lab_gain") && desk.GetMeta("tech_lab_gain").AsBool() ? 1 : 0);
        box.AddChild(measure);
        graph.LabGain = measure.Selected == 1;
        graph.ShowGain = toggle.ButtonPressed;
        box.AddChild(graph);
        var detail = WorkspaceUi.Text(""); detail.Name = "TechnologyReading"; box.AddChild(detail);
        graph.Readout = detail;
        graph.AccessibilityName = TechText("chart");
        graph.SelectPoint(graph.Points.Length - 1);
        toggle.Toggled += on => { desk.SetMeta("tech_gain", on); measure.Visible = graph.ShowGain = on; graph.SelectPoint(graph.Selected); };
        measure.ItemSelected += choice => { graph.LabGain = choice == 1; desk.SetMeta("tech_lab_gain", graph.LabGain); graph.SelectPoint(graph.Selected); };
        box.AddChild(WorkspaceUi.Text(Loc.UiText("左轴为设备性能指数（对数刻度）。灰点比较有性能读数的实售型号与自家出货旗舰。悬停或用左右键查看型号、季结或当月在售来源。缺测月份留空。",
            "Device performance index (log scale, left). Gray points compare measured retail models with your shipped flagship. Hover or use arrow keys for the model and source (shipment close or current listing). Gaps indicate missing readings."), 12, WorkspaceUi.Muted));
    }
}

internal partial class IndustryTechPerformanceChart : Control
{
    internal static readonly Color IndustryInk = new("818888"), GainInk = new("7b4ca5");
    internal static string IndustryLabel => Loc.UiText("全行业顶尖", "Industry best");
    internal static string OwnLabel => Loc.UiText("自家出货旗舰", "Your shipped flagship");
    internal IndustryTechChartPoint[] Points;
    internal Func<int, string> Date;
    internal Label Readout;
    internal bool ShowGain, LabGain;
    private double? Return(IndustryTechChartPoint point) => LabGain ? point.Gain : point.FlagshipGain;
    internal int Selected;
    private int _pinned;
    private Rect2 Plot => new(47, 10, Math.Max(1, Size.X - (ShowGain ? 111 : 63)), Math.Max(1, Size.Y - 36));
    private float X(int index) => Plot.Position.X + Plot.Size.X * (Points[index].Month - Points[0].Month) / Math.Max(1, Points[^1].Month - Points[0].Month);
    public override void _Ready()
    {
        _pinned = Points.Length - 1;
        MouseExited += () => SelectPoint(_pinned);
        FocusEntered += () => { SelectPoint(_pinned); QueueRedraw(); };
        FocusExited += QueueRedraw;
    }
    internal void SelectPoint(int i)
    {
        Selected = i;
        var p = Points[i];
        var missing = Loc.UiText("无记录", "No record");
        string own = p.Flagship.HasValue ? $"{p.Model} {p.Flagship:N1}" : Loc.UiText("暂无出货记录", "No shipment recorded");
        string source = p.MarketClose ? Loc.UiText("出货季结", "shipment close") : Loc.UiText("当月在售", "current listing");
        string market = p.Industry.HasValue ? $"{p.Industry:N2} · {p.IndustryModel} · {source}" : missing;
        if (p.PartialMarket) market += Loc.UiText("（部分实售型号缺测）", " (some sold models lack a reading)");
        string text = $"{Date(p.Month)}  ·  {IndustryLabel} {market}  ·  {OwnLabel} {own}";
        if (p.StrikeMonth is int date) text += "  ·  " + Loc.UiText("对手破壁", "Rival breakthrough") + " " + Date(date);
        if (ShowGain) {
            text += "  ·  Δ / ¥1,000  " + (Return(p)?.ToString("0.####") ?? "—");
            if (!LabGain && p.FlagshipDelta.HasValue) text += $"  (Δ {p.FlagshipDelta:0.##} / ¥{p.ResearchPaid:N0})";
        }
        Readout.Text = AccessibilityDescription = text;
        QueueRedraw();
    }
    public override string _GetTooltip(Vector2 atPosition) => AccessibilityDescription;
    public override void _GuiInput(InputEvent e)
    {
        int Nearest(float x) => Enumerable.Range(0, Points.Length).MinBy(i => Math.Abs(x - X(i)));
        if (e is InputEventMouseMotion motion) { SelectPoint(Nearest(motion.Position.X)); return; }
        int next;
        switch (e) {
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } click: next = Nearest(click.Position.X); break;
            case InputEventScreenTouch { Pressed: true } touch: next = Nearest(touch.Position.X); break;
            case InputEventKey { Pressed: true } key:
                next = key.Keycode switch { Godot.Key.Left => Selected - 1, Godot.Key.Right => Selected + 1,
                    Godot.Key.Home => 0, Godot.Key.End => Points.Length - 1, _ => -2 };
                if (next == -2) return;
                break;
            default: return;
        }
        _pinned = Math.Clamp(next, 0, Points.Length - 1);
        GrabFocus(); SelectPoint(_pinned); AcceptEvent();
    }
    public override void _Draw()
    {
        if (Points == null || Points.Length == 0) return;
        var plot = Plot;
        double high = Math.Max(2, Points.Max(p => Math.Max(p.Industry ?? 0, p.Flagship ?? 0)));
        double gainMax = Points.Max(p => Return(p) ?? 0);
        float Y(double value) => plot.End.Y - plot.Size.Y * (float)(Math.Log(1 + value) / Math.Log(1 + high));
        var font = GetThemeDefaultFont();
        void Caption(float x, float y, string text, Color ink) => DrawString(font, new(x, y), text, fontSize: 11, modulate: ink);
        for (int j = 0; j <= 2; j++) {
            float y = plot.End.Y - plot.Size.Y * j / 2;
            DrawLine(new(plot.Position.X, y), new(plot.End.X, y), new Color("d7dfd8"));
            Caption(1, y + 4, (Math.Pow(1 + high, j / 2d) - 1).ToString("0.#"), WorkspaceUi.Muted);
            if (ShowGain && gainMax > 0) Caption(plot.End.X + 4, y + 4, (gainMax * j / 2).ToString("0.###"), GainInk);
        }
        Caption(plot.Position.X, Size.Y - 5, Date(Points[0].Month), WorkspaceUi.Muted);
        if (Points.Length > 1) Caption(plot.End.X - 44, Size.Y - 5, Date(Points[^1].Month), WorkspaceUi.Muted);
        DrawLine(new(X(Selected), plot.Position.Y), new(X(Selected), plot.End.Y), WorkspaceUi.Muted);
        Vector2? lastBest = null, lastOwn = null, lastGain = null;
        int lastClose = -1;
        for (int i = 0; i < Points.Length; i++) {
            var p = Points[i]; float x = X(i);
            if (p.Industry is double best) {
                var now = new Vector2(x, Y(best));
                if (lastBest is { } prior && p.MarketClose && p.Month / 3 == lastClose / 3 + 1 && p.Month - lastClose <= 3) {
                    if (p.StrikeMonth.HasValue || p.Flagship == p.Industry && p.Flagship > Points[i - 1].Flagship.GetValueOrDefault()) { DrawLine(prior, new(x, prior.Y), IndustryInk, 3, true); prior.X = x; }
                    DrawLine(prior, now, IndustryInk, 3, true);
                }
                DrawCircle(now, i == Selected ? 3.5f : 2.5f, IndustryInk);
                lastBest = p.MarketClose ? now : null;
                lastClose = p.Month;
            } else if (p.MarketClose) lastBest = null;
            if (p.Flagship is double own) {
                var now = new Vector2(x, Y(own));
                if (lastOwn is { } prior) {
                    DrawDashedLine(prior, new(x, prior.Y), WorkspaceUi.Accent, 2, 5);
                    if (now.Y != prior.Y) DrawLine(new(x, prior.Y), now, WorkspaceUi.Accent, 2, true);
                }
                if (i == Selected || lastOwn == null) DrawRect(new Rect2(now - new Vector2(2, 2), new Vector2(4, 4)), WorkspaceUi.Accent);
                lastOwn = now;
            }
            if (ShowGain && Return(p) is double gain) {
                var now = new Vector2(x, plot.End.Y - plot.Size.Y * (float)(gainMax > 0 ? gain / gainMax : 0));
                if (lastGain.HasValue) DrawLine(lastGain.Value, now, GainInk, 1.5f, true);
                DrawCircle(now, i == Selected ? 3 : 1.8f, GainInk);
                lastGain = now;
            } else if (LabGain || p.Month % 12 == 11) lastGain = null;
        }
        if (HasFocus()) DrawRect(new Rect2(Vector2.One, Size - Vector2.One * 2), WorkspaceUi.Accent, false, 2);
    }
}
