using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;

public partial class GameManager
{
    private static string ArchiveText(string chinese, string english) => Loc.UiText(chinese, english);
    internal static string IndustryArchiveTitle => ArchiveText("物理档案室", "Physical archives");
    internal void OpenIndustryArchive() => ShowIndustryDesk("archive");

    private enum ArchiveKind { All, Game, Hardware, Chip, Chronicle }
    private sealed record ArchiveCard(string Id, ArchiveKind Kind, int Month, string Title, IndustryArchiveGame Game = null,
        GameProject LegacyGame = null, IndustryArchiveDevice Device = null, IndustryArchiveEvent Event = null);
    private sealed class ArchiveView { public ArchiveKind Kind; public int Year = -1; public int Page; public string Selected; }
    private readonly ConditionalWeakTable<Control, ArchiveView> _archiveViews = new();
    private const int ArchivePageSize = 6;
    private static string KindName(ArchiveKind kind) => kind switch {
        ArchiveKind.Game => ArchiveText("游戏", "Games"), ArchiveKind.Hardware => ArchiveText("整机与外设", "Systems and peripherals"),
        ArchiveKind.Chip => ArchiveText("芯片与显卡", "Chips and graphics cards"), ArchiveKind.Chronicle => ArchiveText("编年史", "Chronicle"),
        _ => ArchiveText("全部类别", "All categories") };
    private string ArchiveDate(int month) => Loc.TrF("industry.date", CalendarYearAt(month), month % 12 + 1);

    private List<ArchiveCard> ArchiveCards()
    {
        var a = Industry.Archive;
        var cards = new Dictionary<string, ArchiveCard>(StringComparer.Ordinal);
        void Game(string id, IndustryArchiveGame game, GameProject legacy = null) =>
            cards.TryAdd("game/" + id, new("game/" + id, ArchiveKind.Game, game.Month, game.Name, game, legacy));
        foreach (var (id, g) in a.Games) Game(id, g);
        foreach (var p in _devMgr.ReleasedGameSources()) {
            if (a.Games.TryGetValue(p.DesktopId, out var g) && g.Receipt != null) continue;
            cards["game/" + p.DesktopId] = new("game/" + p.DesktopId, ArchiveKind.Game, g?.Month ?? p.OriginalReleaseMonth,
                g?.Name ?? p.Name, g ?? ArchiveGame(p), p);
        }
        void Device(int id, IndustryArchiveDevice d) {
            var kind = d.Design.Form is IndustryDevice.Coprocessor or IndustryDevice.GraphicsCard ? ArchiveKind.Chip : ArchiveKind.Hardware;
            string key = "device/" + id.ToString(CultureInfo.InvariantCulture);
            cards.TryAdd(key, new(key, kind, d.Month, d.Name, Device: d));
        }
        foreach (var (id, d) in a.Devices) Device(id, d);
        foreach (var p in Industry.Hardware.Products)
            if (p.FirstSale != null && !a.Devices.ContainsKey(p.Id)) Device(p.Id, ArchiveDevice(p));
        // A core can debut inside a console. File each shipped core/process family once under its first carrier.
        foreach (var family in cards.Values.Where(c => c.Device != null).OrderBy(c => c.Month)
            .ThenBy(c => int.Parse(c.Id.AsSpan(7), CultureInfo.InvariantCulture)).GroupBy(c => c.Device.Design.LearningKey).ToArray()) {
            var carrier = family.First();
            if (carrier.Kind == ArchiveKind.Chip) continue;
            var chip = carrier.Device.Design;
            string id = "core/" + family.Key;
            string title = ArchiveText("核心芯片", "Core chip") + $" · G{chip.Architecture} / P{chip.Process} · " + carrier.Title;
            cards.Add(id, new(id, ArchiveKind.Chip, carrier.Month, title, Device: carrier.Device));
        }
        void Event(IndustryArchiveEvent e) {
            var entry = e.Entry;
            cards.TryAdd("event/" + entry.Id, new("event/" + entry.Id, ArchiveKind.Chronicle, entry.Month, IndustryMilestoneText(entry), Event: e));
        }
        foreach (var ev in a.Events.Values) Event(ev);
        bool hasInnovation = a.Events.Keys.Any(id => id.StartsWith("commerce.proof.", StringComparison.Ordinal));
        foreach (var m in Industry.Milestones.OrderBy(m => m.Month)) {
            if (m.Id.StartsWith("release:", StringComparison.Ordinal) && m.Names.Length > 0) {
                string key = "game/" + m.Id[8..];
                cards.TryAdd(key, new(key, ArchiveKind.Game, m.Month, m.Names[0]));
            }
            if (!IsArchiveMilestone(m.Id) || a.Events.ContainsKey(m.Id)) continue;
            if (m.Id.StartsWith("commerce.proof.", StringComparison.Ordinal)) {
                if (hasInnovation || Industry.Commerce.Trials.GetValueOrDefault(m.Id[15..])?.Pioneer != IndustryCommerceModel.Player) continue;
                hasInnovation = true;
            }
            Event(new(m, new()));
        }
        return cards.Values.OrderByDescending(c => c.Month).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
    }

    internal void BuildIndustryArchive(VBoxContainer body)
    {
        Control host = body;
        for (Node n = body; n != null; n = n.GetParent()) if (n is ScrollContainer scroll) { host = scroll; break; }
        var state = _archiveViews.GetOrCreateValue(host);
        var cards = ArchiveCards();
        var pane = WorkspaceUi.Stack(8);
        pane.Name = "ArchiveCabinet";
        body.AddChild(pane);
        void Draw(bool focus = false) {
            WorkspaceUi.Clear(pane);
            if (cards.Find(c => c.Id == state.Selected) is { } chosen) {
                var back = WorkspaceUi.ActionButton(ArchiveText("返回陈列墙", "Back to collection"), () => { state.Selected = null; Draw(true); });
                back.Name = "ArchiveBack";
                pane.AddChild(back);
                DrawArchiveFile(pane, chosen, cards, id => { state.Selected = id; Draw(true); });
                if (focus) back.GrabFocus();
                return;
            }
            state.Selected = null;
            var filters = WorkspaceUi.Actions();
            pane.AddChild(filters);
            var kinds = Enum.GetValues<ArchiveKind>();
            OptionButton Picker(string name, string caption, string[] values, int index, Action<int> change) {
                var picker = new OptionButton { Name = name, AccessibilityName = caption };
                StyleBusinessPicker(picker);
                foreach (string value in values) picker.AddItem(value);
                picker.Select(index);
                picker.ItemSelected += i => { change((int)i); state.Page = 0; Draw(); if (pane.FindChild(name, true, false) is Control { } replacement && replacement.IsInsideTree()) replacement.GrabFocus(); };
                filters.AddChild(picker);
                return picker;
            }
            var typePicker = Picker("ArchiveKind", ArchiveText("类别", "Category"), kinds.Select(KindName).ToArray(), (int)state.Kind, i => state.Kind = kinds[i]);
            var years = cards.Select(c => CalendarYearAt(c.Month)).Distinct().OrderDescending().Prepend(-1).ToArray();
            if (!years.Contains(state.Year)) state.Year = -1;
            Picker("ArchiveYear", ArchiveText("年份", "Year"), years.Select(y => y < 0 ? ArchiveText("全部年份", "All years") : y.ToString()).ToArray(),
                Array.IndexOf(years, state.Year), i => state.Year = years[i]);
            var filtered = cards.Where(c => (state.Kind == ArchiveKind.All || c.Kind == state.Kind) && (state.Year < 0 || CalendarYearAt(c.Month) == state.Year)).ToList();
            int pages = Math.Max(1, (filtered.Count + ArchivePageSize - 1) / ArchivePageSize);
            state.Page = Math.Clamp(state.Page, 0, pages - 1);
            if (filtered.Count > 0)
            {
                var nav = WorkspaceUi.Actions();
                pane.AddChild(nav);
                void Shift(int by) { state.Page += by; Draw(true); }
                var previous = WorkspaceUi.ActionButton(ArchiveText("上一页", "Previous page"), () => Shift(-1));
                previous.Name = "ArchivePrevious"; previous.Disabled = state.Page == 0; nav.AddChild(previous);
                var count = WorkspaceUi.Text($"{state.Page + 1} / {pages}  ·  " + Loc.TrF("industry.record_count", filtered.Count));
                count.AutowrapMode = TextServer.AutowrapMode.Off;
                count.Name = "ArchivePageCount";
                nav.AddChild(count);
                var next = WorkspaceUi.ActionButton(ArchiveText("下一页", "Next page"), () => Shift(1));
                next.Name = "ArchiveNext"; next.Disabled = state.Page + 1 >= pages; nav.AddChild(next);
            }
            foreach (var c in filtered.Skip(state.Page * ArchivePageSize).Take(ArchivePageSize)) {
                var face = ArchiveFace(pane, c, false);
                var open = WorkspaceUi.ActionButton(ArchiveText("翻开档案卡", "Open file"), () => { state.Selected = c.Id; Draw(true); });
                open.AccessibilityName = open.Text + " · " + c.Title;
                face.AddChild(open);
            }
            if (filtered.Count == 0) pane.AddChild(WorkspaceUi.Text(ArchiveText("当前筛选下没有档案。", "No files match these filters.")));
            if (focus) typePicker.GrabFocus();
        }
        Draw();
    }

    private void DrawArchiveFile(VBoxContainer body, ArchiveCard card, List<ArchiveCard> cards, Action<string> select)
    {
        ArchiveFace(body, card, true);
        DrawArchiveDetail(body, card, cards, select);
    }

    private VBoxContainer ArchiveFace(VBoxContainer pane, ArchiveCard c, bool detail)
    {
        var card = WorkspaceUi.Card(pane, WorkspaceUi.Paper, WorkspaceUi.Accent);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        card.AddChild(row);
        var preview = new IndustryArchiveThumbnail { CustomMinimumSize = new(detail ? 122 : 94, detail ? 82 : 65),
            MouseFilter = Control.MouseFilterEnum.Ignore, Month = c.Month, Score = c.Game?.Score, IsGame = c.Kind == ArchiveKind.Game };
        if (c.Device is { } d) {
            preview.Areas = d.DieAreas ?? HardwareEngineeringPhysics.Layout(d.Design).Modules.ToDictionary(m => m.Id, m => m.Area);
            preview.TooltipText = DieCaption(d);
        }
        row.AddChild(preview);
        var title = WorkspaceUi.Stack(3); row.AddChild(title);
        title.AddChild(WorkspaceUi.Text(ArchiveDate(c.Month) + "  ·  " + KindName(c.Kind), 12, WorkspaceUi.Muted));
        title.AddChild(WorkspaceUi.Text(c.Title, detail ? 19 : 16));
        if (c.Game is { } g) title.AddChild(WorkspaceUi.Text(g.Genre.Name() + " · " + g.Platform.Name() + (g.Score is int s ? " · " + Review(s) : "")));
        if (c.Device is { } hw) title.AddChild(WorkspaceUi.Text(HwChoice(hw.Design.Form) + " · " + ArchiveText("首批出货", "First shipment") + $" {hw.Units:N0}"));
        if (!detail) {
            if (c.Game?.Receipt is { } signed) {
                title.AddChild(WorkspaceUi.Text(ArchiveText("首月应结", "Launch net payable") + "  " + ReportMoney(signed.Net), 13));
            } else if (c.Device is { } signedDevice) {
                title.AddChild(WorkspaceUi.Text(HardwareText("net") + "  " + ReportMoney(signedDevice.Gross + signedDevice.Software - signedDevice.Cost), 13));
            }
        }
        return card;
    }
    private static string Review(int score) => ArchiveText("发表评分", "Published review") + $" {score}/100";
    private static string DieCaption(IndustryArchiveDevice d) => d.DieAreas == null ? ArchiveText("按留存蓝图重绘的裸片", "Die layout reconstructed from the retained blueprint") : ArchiveText("首发裸片", "Launch die layout");

    private string ArchiveOrigin(IndustryMilestone e)
    {
        if (e.Id == "first-hit") {
            if (Industry.Archive.FirstHitGame is string signedId) return "game/" + signedId;
            int index = Industry.Milestones.FindIndex(m => m.Id == e.Id);
            if (index > 0 && Industry.Milestones[index - 1] is { } release && release.Month == e.Month &&
                release.Id.StartsWith("release:", StringComparison.Ordinal) && release.Names.SequenceEqual(e.Names)) return "game/" + release.Id[8..];
        }
        if (Industry.Archive.Events.GetValueOrDefault(e.Id)?.DeviceId is int deviceId) return "device/" + deviceId.ToString(CultureInfo.InvariantCulture);
        if (e.Id.StartsWith("genre:", StringComparison.Ordinal) && e.Id.LastIndexOf(':') > 6) return "game/" + e.Id[6..e.Id.LastIndexOf(':')];
        return null;
    }
    partial void DrawCampusMilestoneReview(VBoxContainer file, IndustryMilestone entry, List<ArchiveCard> cards, Action<string> select);

    private void DrawArchiveDetail(VBoxContainer parent, ArchiveCard c, List<ArchiveCard> cards, Action<string> select)
    {
        var file = WorkspaceUi.Card(parent);
        if (c.Device is { } d) {
            if (c.Id.StartsWith("core/", StringComparison.Ordinal)) file.AddChild(WorkspaceUi.Text(
                ArchiveText("首搭产品及其发售财报", "First shipping product and its launch accounts") + " · " + d.Name));
            var areas = d.DieAreas ?? HardwareEngineeringPhysics.Layout(d.Design).Modules.ToDictionary(m => m.Id, m => m.Area);
            file.AddChild(WorkspaceUi.Text(DieCaption(d) + $" · {areas.Values.Sum():N2} mm²"));
            file.AddChild(WorkspaceUi.Text(string.Join("  ·  ", areas.Where(kv => kv.Value > 0).Select(kv => IndustryArchiveThumbnail.ModuleName(kv.Key) + $" {kv.Value:N2} mm²")), 12));
            if (ArchiveHasAttribution(d)) file.AddChild(WorkspaceUi.Text(HardwareText("attribution", d.NeutralOrders, d.PriceEffect, d.SdkEffect, d.FatigueEffect, d.Orders)));
            file.AddChild(WorkspaceUi.Text(ArchiveText("实际玩家装机", "Player installs") + $" {d.Players:N0} · " + ArchiveText("付费软件份数", "Paid software copies") + $" {d.Copies:N0}"));
            if (d.DieAreas != null || d.Bom > 0) file.AddChild(WorkspaceUi.Text($"BOM {ReportMoney(d.Bom)}" + (d.Retail is double price ? " · " + HardwareText("price", price) : "") +
                (d.Yield is double yield ? " · " + ArchiveText("良率", "Yield") + $" {yield:P1}" : "") + (d.Watts is double watts ? $" · {watts:N1} W" : "")));
            if (d.Funnel is { } funnel) {
                file.AddChild(WorkspaceUi.Text(HardwareText("conversion", d.Units, funnel.Alpha, d.Players, funnel.Tie, funnel.Beta, d.Copies)));
                if (funnel.WriteDown > 0) file.AddChild(WorkspaceUi.Text(HardwareText("write.down", funnel.WriteDown)));
            }
            double net = d.Gross + d.Software - d.Cost;
            string verdict = net < 0 ? ArchiveText("首批出货后，生产支出超过回款。", "Production outlays exceeded receipts on the first shipment.") :
                net > 0 ? ArchiveText("首批出货带来正净现金流。", "The first shipment generated positive net cash.") : ArchiveText("首批出货现金收支持平。", "Cash broke even on the first shipment.");
            file.AddChild(WorkspaceUi.Text(verdict, 15));
            foreach (var milestone in cards.Where(x => x.Event != null && ArchiveOrigin(x.Event.Entry) == c.Id))
                file.AddChild(WorkspaceUi.ActionButton(milestone.Title, () => select(milestone.Id)));
            var tabs = WorkspaceUi.Actions(); file.AddChild(tabs);
            var report = WorkspaceUi.Stack(5); file.AddChild(report);
            void Cash() {
                WorkspaceUi.Clear(report);
                ArchiveChart(report, ArchiveDate(d.Month), [new(HardwareText("cash.production"), 0, -d.Cost),
                new(HardwareText("cash.hardware"), -d.Cost, d.Gross - d.Cost), new(HardwareText("cash.packin"), d.Gross - d.Cost, net), new(HardwareText("net"), net, net, Total: true)]);
            }
            tabs.AddChild(WorkspaceUi.ActionButton(HardwareText("cashflow.title"), Cash));
            var orders = WorkspaceUi.ActionButton(ArchiveText("查看订单归因", "Inspect order attribution"), () => DrawArchiveOrders(report, d));
            orders.Name = "ArchiveOrders"; tabs.AddChild(orders);
            Cash();
        } else if (c.Event is { } ev) {
            DrawCampusMilestoneReview(file, ev.Entry, cards, select);
            foreach (var (key, value) in ev.Facts) file.AddChild(WorkspaceUi.Text(ArchiveFact(key, value)));
            if (ArchiveOrigin(ev.Entry) is string id && cards.Find(x => x.Id == id) is { } origin)
                file.AddChild(WorkspaceUi.ActionButton(origin.Title, () => select(id)));
            if (ev.Facts.TryGetValue("income", out double income) && ev.Facts.TryGetValue("cost", out double cost))
                ArchiveChart(file, ArchiveDate(c.Month), [new(ArchiveText("收入", "Income"), 0, income), new(ArchiveText("成本", "Cost"), income, income-cost), new(ArchiveText("经营净额", "Operating net"), income-cost, income-cost, Total: true)]);

        } else {
            foreach (var e in cards.Where(x => x.Event != null && ArchiveOrigin(x.Event.Entry) == c.Id)) file.AddChild(WorkspaceUi.ActionButton(e.Title, () => select(e.Id)));
            var receipt = c.Game?.Receipt;
            if (receipt == null && c.LegacyGame?.Market is { } account && account.Receipts.FirstOrDefault(r => r.Age == 0) is { } first)
                receipt = ArchiveReceipt(account, first);
            if (receipt == null) { file.AddChild(WorkspaceUi.Text(ArchiveText("尚无可核对的首月结算单。", "No first-month receipt is on file."))); return; }
            file.AddChild(WorkspaceUi.Text(ArchiveText("首月销量", "Launch units") + $" {receipt.Units:N0} · " + ArchiveText("退款", "Refunds") + $" {receipt.Refunds:N0}"));
            string note = ArchiveDate(receipt.Month) + " · " + ArchiveText("毛收入", "Gross") + " " + ReportMoney(receipt.Gross);
            if (receipt.Paid == null) note += "\n" + ArchiveText("仅留存首月应结金额，实际到款未归档。", "Only the first-month settlement was retained. Cash received was not archived.");
            double running = 0;
            var rows = new List<IndustryWaterfallRow>();
            foreach (var s in receipt.Steps) {
                string label = s.Key switch { "factor" => GameSalesReport.Name(s.Argument), "archive.net" => ArchiveText("应结净额", "Net payable"),
                    "black_swan" or "regional_demand" => GameSalesReport.Name(s.Key),
                    "culture_market" => Loc.TrF("industry.report.culture_market", s.Argument ?? ""), "media" => Loc.Tr("industry.crisis.media"), _ => ReportText(s.Key) };
                rows.Add(new(label, running, s.After, s.Basis, s.Total, s.Key is "holiday" or "holiday_loss")); running = s.After;
            }
            ArchiveChart(file, note, rows);
        }
    }
    private static void ArchiveChart(VBoxContainer parent, string note, List<IndustryWaterfallRow> rows)
    {
        var chart = WorkspaceUi.Stack(4); parent.AddChild(chart);
        DrawIndustryReport(chart, ArchiveText("结算瀑布图", "Settlement waterfall"), note, rows);
        EnableIndustryArchiveWaterfall(chart);
    }
    private static string ArchiveFact(string key, double value)
    {
        (string label, string format) = key switch {
            "share" => (ArchiveText("玩家厂商份额", "Player market share"), "P1"), "commission" => (ArchiveText("商店佣金率", "Commission rate"), "P1"),
            "customers" => (ArchiveText("客户数", "Customers"), "N0"), "penetration" => (ArchiveText("渗透率", "Penetration"), "P1"),
            "income" => (ArchiveText("本月收入", "Monthly income"), "money"), "cost" => (ArchiveText("本月成本", "Monthly cost"), "money"),
            "claims" => (ArchiveText("应付赔款", "Claims due"), "money"), "trustLost" => (ArchiveText("损失的信任点数", "Trust points lost"), "N0"),
            "pledged" => (ArchiveText("已质押回款", "Pledged receipts"), "money"), "recoveries" => (ArchiveText("重组次数", "Restructurings"), "N0"),
            "trust" => (ArchiveText("签署时的品牌信任", "Brand trust at signing"), "N1"), "publishing" => (Loc.Tr("campus.archive.publishing"), "money"),
            "licensing" => (Loc.Tr("campus.archive.licensing"), "money"), "hardware" => (Loc.Tr("campus.archive.hardware"), "money"), _ => (key, "N2") };
        return label + "  " + (format == "money" ? ReportMoney(value) : value.ToString(format));
    }
}
