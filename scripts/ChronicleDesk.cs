using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager
{
    // One view per window. Never persist a filter or a translated label as simulation data.
    private sealed class ChronicleView
    {
        public string Page = "timeline", Company = "", Region = "";
        public int Year, Offset, LegacyOffset, TalentMode;
        public bool Mine;
    }

    private static Button ChronicleAction(Container host, string id, string label, Action action, bool primary = false)
    {
        var button = WorkspaceUi.ActionButton(label, action, primary);
        button.Name = "Chronicle" + id;
        host.AddChild(button);
        return button;
    }

    private static void ChroniclePicker(Container host, string id, string[] items, int selected, Action<int> change)
    {
        var picker = new OptionButton { Name = "Chronicle" + id, FitToLongestItem = false,
            CustomMinimumSize = new(152, 32), TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        StyleBusinessPicker(picker);
        foreach (string item in items) picker.AddItem(item);
        picker.Select(Math.Max(0, selected));
        picker.TooltipText = items[picker.Selected];
        picker.ItemSelected += i => change((int)i);
        host.AddChild(picker);
    }

    private void BuildChronicleDesk(VBoxContainer body, ChronicleView view)
    {
        var host = WorkspaceUi.Stack();
        host.Name = "ChronicleDesk";
        body.AddChild(host);
        void Draw()
        {
            WorkspaceUi.Clear(host);
            var nav = WorkspaceUi.Actions();
            host.AddChild(nav);
            void Tab(string id, string title) => ChronicleAction(nav, "_" + id, title, () => {
                if (view.Page != id) { view.Page = id; view.Offset = view.Year = 0; view.Company = ""; view.Mine = false; }
                Draw();
            }, view.Page == id);
            Tab("timeline", Loc.Tr("industry_model.history.timeline"));
            Tab("trend", Loc.Tr("industry_model.history.trend"));
            Tab("events", Loc.Tr("industry_model.history.events"));
            Tab("lineage", Loc.Tr("industry_model.history.lineage"));
            Tab("capital", Loc.Tr("industry_model.history.capital"));
            Tab("talent", Loc.Tr("industry_model.history.talent"));
            Tab("macro", Loc.Tr("industry_model.history.macro"));
            Tab("legacy", Loc.Tr("industry.tab.history"));
            ChronicleAction(nav, "Refresh", Loc.Tr("industry_model.history.refresh"), Draw);
            var rows = WorkspaceUi.Stack(6);
            rows.Name = "ChronicleRows";
            host.AddChild(rows);
            switch (view.Page)
            {
                case "legacy": BuildIndustryHistory(rows, view.LegacyOffset, n => view.LegacyOffset = n); break;
                case "capital": ChronicleCapital(rows); break;
                case "talent": ChronicleTalent(rows, view, Draw); break;
                case "macro": ChronicleMacro(rows, view, Draw); break;
                default: ChronicleRecords(rows, view, Draw); break;
            }
        }
        Draw();
    }

    private static IEnumerable<T> ChroniclePage<T>(VBoxContainer host, T[] rows, ChronicleView view, Action redraw)
    {
        const int size = 8;
        view.Offset = Math.Min(view.Offset, Math.Max(0, rows.Length - 1) / size * size);
        if (rows.Length == 0) host.AddChild(WorkspaceUi.Text(Loc.Tr("industry_model.history.empty")));
        if (rows.Length > size)
        {
            var nav = WorkspaceUi.Actions();
            host.AddChild(nav);
            ChronicleAction(nav, "Newer", Loc.Tr("industry.history.next"), () => { view.Offset -= size; redraw(); }).Disabled = view.Offset == 0;
            nav.AddChild(WorkspaceUi.Text($"{view.Offset / size + 1} / {(rows.Length + size - 1) / size}"));
            ChronicleAction(nav, "Older", Loc.Tr("industry.history.previous"), () => { view.Offset += size; redraw(); }).Disabled = view.Offset + size >= rows.Length;
        }
        return rows.Skip(view.Offset).Take(size);
    }

    private void ChronicleRecords(VBoxContainer host, ChronicleView view, Action redraw)
    {
        IndustryChronicleKind? kind = view.Page switch {
            "trend" => IndustryChronicleKind.MarketShare,
            "lineage" => IndustryChronicleKind.Product,
            _ => null };
        const int limit = 500;
        var disclosed = IndustryChronicleEntries(kind, limit: limit);
        var entries = disclosed.Where(e => e.AvailableMonth <= GameMonth && e.Month <= GameMonth &&
            (view.Page != "events" || e.Kind is not (IndustryChronicleKind.Product or IndustryChronicleKind.MarketShare)))
            .OrderByDescending(e => e.Month).ToArray();
        var filters = WorkspaceUi.Actions();
        host.AddChild(filters);
        void Reset() { view.Offset = 0; redraw(); }
        var years = entries.Select(e => CalendarYearAt(e.Month)).Distinct().Prepend(0).ToArray();
        if (!years.Contains(view.Year)) view.Year = 0;
        ChroniclePicker(filters, "Year", years.Select(y => y == 0 ? Loc.Tr("industry_model.history.all") : y.ToString()).ToArray(),
            Array.IndexOf(years, view.Year), i => { view.Year = years[i]; Reset(); });
        var companies = entries.Select(e => e.Company).Concat(entries.Where(e => e.Kind == IndustryChronicleKind.Acquisition).Select(e => e.Related))
            .Where(id => !string.IsNullOrEmpty(id)).Distinct().Prepend("").ToArray();
        if (!companies.Contains(view.Company)) view.Company = "";
        var labels = companies.Select(id => id == "" ? Loc.Tr("industry_model.history.companies") : IndustryChronicleCompanyName(id) ?? "—").ToArray();
        foreach (var group in Enumerable.Range(1, companies.Length - 1).GroupBy(i => labels[i]).Where(g => g.Count() > 1))
        {
            int suffix = 1;
            foreach (int i in group.OrderBy(i => companies[i], StringComparer.Ordinal)) labels[i] += $" · #{suffix++}";
        }
        ChroniclePicker(filters, "Company", labels,
            Array.IndexOf(companies, view.Company), i => { view.Company = companies[i]; Reset(); });
        var mine = ChronicleAction(filters, "Mine", Loc.Tr("industry_model.history.mine"), () => { view.Mine = !view.Mine; Reset(); }, view.Mine);
        mine.ToggleMode = true;
        mine.SetPressedNoSignal(view.Mine);
        if (disclosed.Count == limit) host.AddChild(WorkspaceUi.Text(Loc.TrF("industry_model.history.limit", limit), 13, WorkspaceUi.Muted));
        var filtered = entries.Where(e => (!view.Mine || e.PlayerInvolved) && (view.Company == "" || e.Company == view.Company || e.Kind == IndustryChronicleKind.Acquisition && e.Related == view.Company)
            && (view.Year == 0 || CalendarYearAt(e.Month) == view.Year)).ToArray();
        if (view.Page == "trend" && filtered.Length > 1)
        {
            // Plot only one company and one market at a time. Never interpolate an unreported month.
            var latest = filtered[0];
            var series = filtered.Where(e => e.Company == latest.Company && e.Subject == latest.Subject)
                .OrderBy(e => e.Month).ToArray();
            if (series.Length > 1 && latest.Month > series[0].Month && series.Any(e => e.Value.HasValue && e.Quality != IndustryChronicleQuality.Unknown))
            {
                var plot = new Control { Name = "ChronicleTrendPlot", CustomMinimumSize = new(0, 108), MouseFilter = Control.MouseFilterEnum.Ignore };
                host.AddChild(WorkspaceUi.Text($"{IndustryChronicleCompanyName(latest.Company)} · {Loc.Tr("industry_model.history.market.platform_orders")} · {ArchiveDate(series[0].Month)} → {ArchiveDate(latest.Month)} · 0–100%"));
                host.AddChild(plot);
                plot.Draw += () => {
                    float width = Math.Max(0, plot.Size.X - 10);
                    float Y(double v) => 103 - 98 * (float)Math.Clamp(v, 0, 1);
                    foreach (double tick in new[] { 0d, .5, 1 }) plot.DrawLine(new(5, Y(tick)), new(5 + width, Y(tick)), WorkspaceUi.Muted);
                    Vector2 previous = default;
                    int previousMonth = int.MinValue;
                    foreach (var point in series)
                    {
                        if (point.Quality == IndustryChronicleQuality.Unknown) continue;
                        float x = 5 + width * (point.Month - series[0].Month) / (latest.Month - series[0].Month);
                        if (point.Low is double lo && point.High is double hi && hi > lo)
                            plot.DrawLine(new(x, Y(lo)), new(x, Y(hi)), DeskGold, 3);
                        if (point.Value is not double v || !double.IsFinite(v)) continue;
                        var current = new Vector2(x, Y(v));
                        if (point.Month == previousMonth + 1) plot.DrawLine(previous, current, DeskTeal, 2, true);
                        plot.DrawCircle(current, 3, point.Quality == IndustryChronicleQuality.Estimated ? DeskGold : DeskTeal);
                        previous = current;
                        previousMonth = point.Month;
                    }
                };
            }
        }
        foreach (var e in ChroniclePage(host, filtered, view, redraw))
        {
            var card = WorkspaceUi.Card(host, WorkspaceUi.Soft, e.PlayerInvolved ? DeskTeal : WorkspaceUi.Muted);
            string company = !string.IsNullOrEmpty(e.CompanyName) ? e.CompanyName : string.IsNullOrEmpty(e.Company) ? "" : IndustryChronicleCompanyName(e.Company);
            string title = e.Name;
            if (e.Kind == IndustryChronicleKind.MarketShare && e.Subject == "platform-orders")
                title = Loc.Tr("industry_model.history.market.platform_orders");
            if (e.Kind == IndustryChronicleKind.First)
            {
                string tech = e.Subject ?? "";
                if (tech.StartsWith("publication/", StringComparison.Ordinal) || tech.StartsWith("deployment/", StringComparison.Ordinal))
                    tech = tech[(tech.IndexOf('/') + 1)..];
                title = tech is "open_world" or "" ? e.RelatedName : OpenSourceTechName(tech);
                if (title == tech) title = e.RelatedName;
            }
            if (e.Kind == IndustryChronicleKind.PlayerImpact && !string.IsNullOrEmpty(e.RelatedName))
                title = title + " → " + e.RelatedName;
            if (e.TextKey != null && Industry.Milestones.FirstOrDefault(m => m.Month == e.Month && m.Key == e.TextKey && m.Id == e.Evidence) is {} milestone)
                title = IndustryMilestoneText(milestone);
            if (e.Kind == IndustryChronicleKind.Product && !string.IsNullOrEmpty(e.RelatedName)) title = e.RelatedName + " → " + title;
            if (e.Kind == IndustryChronicleKind.Acquisition && !string.IsNullOrEmpty(e.Related))
                title = company + " → " + (string.IsNullOrEmpty(e.RelatedName) ? IndustryChronicleCompanyName(e.Related) : e.RelatedName);
            string date = ArchiveDate(e.Month);
            if (e.AvailableMonth != e.Month) date += " · " + Loc.TrF("industry_model.history.available", ArchiveDate(e.AvailableMonth));
            string category = (e.Kind, e.Subject) switch {
                (IndustryChronicleKind.Leadership, "promotion") => Loc.Tr("industry_model.history.promotion"),
                (IndustryChronicleKind.Leadership, "restructuring") => Loc.Tr("industry.competition.restructuring"),
                (IndustryChronicleKind.First, "open_world") => Loc.Tr("industry_model.history.open_world"),
                (IndustryChronicleKind.First, string subject) when subject.StartsWith("publication/", StringComparison.Ordinal) => Loc.Tr("industry_model.history.publication"),
                (IndustryChronicleKind.First, string subject) when subject.StartsWith("deployment/", StringComparison.Ordinal) => Loc.Tr("industry_model.history.deployment"),
                _ => Loc.Tr("industry_model.history.kind." + e.Kind)
            };
            card.AddChild(WorkspaceUi.Text(date + " · " + category, 14, DeskTeal));
            if (e.Kind != IndustryChronicleKind.Acquisition && company != title && company.Length > 0)
                title = string.IsNullOrEmpty(title) ? company : company + " · " + title;
            if (!string.IsNullOrEmpty(title)) card.AddChild(WorkspaceUi.Text(title));
            string note = Loc.Tr("industry_model.history.source." + e.Source) + " · " + Loc.Tr("industry_model.history.quality." + e.Quality);
            if (e.Kind == IndustryChronicleKind.MarketShare && e.Quality != IndustryChronicleQuality.Unknown)
            {
                if (e.Value is double value && double.IsFinite(value))
                {
                    note += $" · {value:P1}";
                    card.AddChild(WorkspaceUi.Progress(value));
                }
                if (e.Low is double low && e.High is double high && low != high) note += $" [{low:P1} – {high:P1}]";
            }
            card.AddChild(WorkspaceUi.Text(note, 13, WorkspaceUi.Muted));
        }
    }

    private void ChronicleTalent(VBoxContainer host, ChronicleView view, Action redraw)
    {
        var data = ReadCareerMobility();
        var nav = WorkspaceUi.Actions();
        host.AddChild(nav);
        ChroniclePicker(nav, "TalentMode", new[] { Loc.Tr("industry.career.staff"), Loc.Tr("industry.career.region"), Loc.Tr("industry.career.spinouts") },
            view.TalentMode, i => { view.TalentMode = i; view.Offset = 0; redraw(); });
        ChronicleAction(nav, "Recruit", Loc.Tr("tasks.recruit"), ShowRecruitPanel, true);
        if (view.TalentMode == 1)
        {
            foreach (var r in ChroniclePage(host, data.RegionalSupply, view, redraw))
                host.AddChild(WorkspaceUi.Text($"{CampusRegionName(r.Region)} · {Loc.Tr("industry.career.supply")} {r.Jobseekers:N0} · {Loc.Tr("industry.career.graduates")} {r.Graduates:N0} · {Loc.Tr("industry.career.wage_index")} ×{r.WageIndex:F2}"));
            return;
        }
        if (view.TalentMode == 2)
        {
            foreach (var s in ChroniclePage(host, data.Spinouts.OrderByDescending(x => x.Month).ToArray(), view, redraw))
                host.AddChild(WorkspaceUi.Text($"{ArchiveDate(s.Month)} · {s.Company} · {Loc.Tr("industry.career.founders")} {s.Founders} · {Loc.Tr("industry.career.capital")} ¥{s.Capital:N0}"));
            return;
        }
        foreach (var s in ChroniclePage(host, data.Staff.OrderByDescending(x => x.CareerPressure).ThenBy(x => x.EmployeeId).ToArray(), view, redraw))
        {
            var row = WorkspaceUi.Card(host);
            row.AddChild(WorkspaceUi.Text($"{s.Name} · {Loc.Tr("industry.career.months_worked")} {s.MonthsWorked} · {Loc.Tr("industry.career.knowledge")} {s.Knowledge:F1} · {Loc.Tr("industry.career.career_pressure")} {s.CareerPressure}"));
            row.AddChild(WorkspaceUi.Text($"{Loc.Tr("industry.career.salary")} ¥{s.Salary:N0} · {Loc.Tr("industry.career.market_wage")} ¥{s.MarketWage:N0}"));
            var history = WorkspaceUi.Stack(4);
            history.Name = "ChronicleTenures" + s.EmployeeId;
            history.Hide();
            var toggle = ChronicleAction(row, "History" + s.EmployeeId, Loc.Tr("ui.history_log"), () => {
                if (history.Visible) { history.Hide(); return; }
                if (history.GetChildCount() == 0)
                {
                    foreach (var job in s.History.TakeLast(8).Reverse())
                    {
                        string employer = job.Employer;
                        if (employer == TalentMarket.Player || employer?.StartsWith(TalentMarket.Player + "/", StringComparison.Ordinal) == true)
                            employer = Founder?.CompanyName;
                        if (string.IsNullOrWhiteSpace(employer)) employer = "—";
                        string region = string.IsNullOrWhiteSpace(job.Region) ? "" : " · " + CampusRegionName(job.Region);
                        string start = job.Started < 0 ? "—" : ArchiveDate(job.Started);
                        string end = job.Ended == -1 ? "…" : job.Ended < 0 ? "—" : ArchiveDate(job.Ended);
                        history.AddChild(WorkspaceUi.Text($"{start} → {end} · {employer}{region}", 14,
                            job.Ended == -1 ? DeskTeal : WorkspaceUi.Ink));
                    }
                    if (history.GetChildCount() == 0) history.AddChild(WorkspaceUi.Text(Loc.Tr("industry_model.history.empty")));
                }
                history.Show();
            });
            toggle.ToggleMode = true;
            row.AddChild(history);
            var employee = _empMgr.Employees.FirstOrDefault(e => e.Id == s.EmployeeId);
            if (employee == null || employee.IsFounder) continue;
            var message = WorkspaceUi.Text("", 13, WorkspaceUi.Warn);
            var raise = ChronicleAction(row, "Raise" + s.EmployeeId, Loc.Tr("staff.raise"), () => {
                if (!CanChangeStaffPay(employee)) { message.Text = Loc.Tr("industry_model.history.rejected"); return; }
                ShowStaffPay(new[] { employee }, StaffPayAction.Raise);
            });
            raise.Disabled = !CanChangeStaffPay(employee);
            row.AddChild(message);
        }
    }

    private void ChronicleMacro(VBoxContainer host, ChronicleView view, Action redraw)
    {
        var regions = EconomicRegionCatalog.ActiveIds.ToArray();
        if (!regions.Contains(view.Region)) view.Region = regions.Contains(HomeRegion) ? HomeRegion : regions[0];
        var nav = WorkspaceUi.Actions();
        host.AddChild(nav);
        ChroniclePicker(nav, "Region", regions.Select(CampusRegionName).ToArray(), Array.IndexOf(regions, view.Region),
            i => { view.Region = regions[i]; redraw(); });
        ChronicleAction(nav, "Distribution", DistributionTitle, ShowIndustryDistribution);
        var m = RegionalMacro(view.Region);
        if (m == null) { host.AddChild(WorkspaceUi.Text(Loc.Tr("industry_model.history.empty"))); return; }
        var card = WorkspaceUi.Card(host, WorkspaceUi.Soft, DeskTeal);
        WorkspaceUi.Heading(card, CampusRegionName(m.Region), ArchiveDate(m.ClosedMonth));
        void Line(string label, string value) => card.AddChild(WorkspaceUi.Text(label + "  " + (value ?? "—")));
        Line(Loc.Tr("macro.real_purchasing_power"), m.RealPurchasingPower.ToString("F3"));
        Line(Loc.Tr("macro.nominal_wage"), m.NominalWageIndex.ToString("F3"));
        Line(Loc.Tr("macro.price_index"), m.PriceIndex?.ToString("F3"));
        Line(Loc.Tr("macro.inflation"), m.Inflation?.ToString("P2"));
        Line(Loc.Tr("macro.matched_items"), m.MatchedItems.ToString("N0"));
        Line(Loc.Tr("macro.opening_population"), m.OpeningPopulation?.ToString("N0"));
        Line(Loc.Tr("macro.opening_market"), m.OpeningMarketUnits.ToString("N0"));
        Line(Loc.Tr("macro.employed"), m.Employed?.ToString("N0"));
        Line(Loc.Tr("macro.jobseekers"), m.Jobseekers?.ToString("N0"));
        Line(Loc.Tr("macro.unemployment"), m.Unemployment?.ToString("P2"));
        card.AddChild(WorkspaceUi.Text(Loc.Tr("macro.scope"), 13, WorkspaceUi.Muted));
    }

    private void ChronicleCapital(VBoxContainer host)
    {
        var snapshot = ReadPlayerCorporateCapital();
        if (snapshot == null) { host.AddChild(WorkspaceUi.Text(Loc.Tr("industry_model.history.empty"))); return; }
        var v = snapshot.Valuation;
        var c = snapshot.Credit;
        static string Yen(double amount) => $"¥{amount:N0}";
        var card = WorkspaceUi.Card(host, WorkspaceUi.Soft, DeskTeal);
        WorkspaceUi.Heading(card, v.Stage switch {
            CorporateValuationStage.Seed => Loc.Tr("industry_model.history.capital_seed"),
            CorporateValuationStage.Growth => Loc.Tr("industry_model.history.capital_growth"),
            CorporateValuationStage.Established => Loc.Tr("industry_model.history.capital_established"),
            _ => Loc.Tr("industry_model.history.capital_distressed") });
        void Line(string text) => card.AddChild(WorkspaceUi.Text(text));
        Line(Loc.TrF("industry_model.history.valuation", Yen(v.Equity), Yen(v.BookEquity), snapshot.FounderFraction.ToString("P1")));
        Line(Loc.TrF("industry_model.history.ttm", v.Months, Yen(v.RevenueTtm), Yen(v.ProfitTtm)));
        Line(Loc.TrF("industry_model.history.debt", Yen(c.ExistingDebt), Yen(c.MaximumNewDebt)));
        Line(Loc.TrF("industry_model.history.service", Yen(c.MonthlyCashSurplus), Yen(c.MonthlyDebtService), Yen(c.MonthlyNewService)));
        if (snapshot.Integration is {} deal)
            Line(ArchiveDate(deal.Month) + " · " + Loc.TrF("industry_model.history.integration", deal.Target, deal.Risk.ToString("P1"), Yen(deal.Cost)));
        if (snapshot.Workout is {} plan)
        {
            Line(Loc.TrF("industry_model.history.workout", plan.HorizonMonths, Yen(plan.StartingCash), Yen(plan.Arrears), Yen(plan.MinimumCash), Yen(plan.EndingCash)));
            Line(plan.Funded ? Loc.Tr("industry_model.history.funded") : Loc.Tr("industry_model.history.shortfall"));
        }
        var links = WorkspaceUi.Actions();
        host.AddChild(links);
        ChronicleAction(links, "Finance", DeskText("finance"), ShowFinancePanel, true);
        if (IndustryGovernanceOpen) ChronicleAction(links, "Governance", Loc.Tr("industry.tab.governance"), () => ShowIndustryDesk("governance"));
    }
}
