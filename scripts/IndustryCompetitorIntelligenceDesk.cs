using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private void DrawCompetitorBelief(Container body, string maker)
    {
        DrawCompetitorEstimates(body, maker);
        DrawCompetitorReleaseReports(body, CompetitorCompanyId(maker));
    }

    private void DrawCompetitorEstimates(Container body, string maker)
    {
        var b = ObserveCompetitorIntelligence(RivalPlayer,maker);
        if (b == null) return;
        void Line(string key, params object[] values) => body.AddChild(WorkspaceUi.Text(CompetitionText(key, values)));
        if (b.CashRange is {} cash) body.AddChild(WorkspaceUi.Text(CompareText("cash") + " · " +
            DisplayIntelRange(cash.Range, "¥#,0;−¥#,0;¥0") + " · " + TargetDate(cash.Month)));
        else body.AddChild(WorkspaceUi.Text(CompareText("cash") + " · " + CompetitionText("undisclosed")));
        if (b.RetailPrice > 0) Line("retail_sales", b.RetailPrice, b.EstimatedSales);
        if (b.Accounts is {} q) {
            Line("quarterly", q.Revenue, q.Ebitda, q.MarketCap);
            if (q.Audit is {} audit) {
                body.AddChild(WorkspaceUi.Text(Loc.TrF("loc.dynamic.20", audit.Profit, audit.Depreciation)));
                body.AddChild(WorkspaceUi.Text(Loc.TrF("loc.dynamic.21",
                    audit.InventoryChange, audit.FacilityExpense, audit.FacilityCashPaid)));
                body.AddChild(WorkspaceUi.Text(Loc.TrF("loc.dynamic.22", audit.WarehouseExpense, audit.WarehousePaid)));
            }
            foreach (var s in q.Segments) Line("segment", IntelDivisionName(s.Division), s.Revenue, s.Ebitda);
            if (q.DebtRatio is {} debt) Line("debt_ratio", debt);
            if (q.Inventory is {} units) Line("inventory", units);
        }
        DrawCompetitorPlanningSignals(body,b);
        if (b.TeardownMonth is {} teardown && b.EstimatedPerformance is {} perf) {
            body.AddChild(WorkspaceUi.Text(string.Format(BusinessText("拆解 · 观察于 {0}", "Teardown · Observed {0}"), TargetDate(teardown))));
            Line("compute", perf, b.PerformanceBand);
        }
        if (b.ProcessD0 is {} d0) Line("interview", TargetDate(b.LastPoachMonth), IntelDivisionName(b.Department), d0, d0, IntelConfig.Value.PoachBand);
        DrawCompetitorPromise(body,maker);
    }
    private void DrawCompetitorPlanningSignals(Container body, CompetitorBelief belief)
    {
        void Text(string text) => body.AddChild(WorkspaceUi.Text(text));
        void Source(string channel, int month, int available) => Text(string.Format(
            BusinessText("{0} · 观察于 {1} · 公开于 {2}", "{0} · Observed {1} · Public since {2}"),
            RivalText("channel." + channel), TargetDate(month), TargetDate(available)));
        string undisclosed = CompetitionText("undisclosed");
        if (belief.Research is {} research) {
            Source("patent",research.Month,research.Available);
            string direction = research.Direction.Length > 0 ? IntelTopicName(research.Direction,"wall") : undisclosed;
            string funding = research.Funding is {} range ? $"¥{range.Minimum:N0}–¥{range.Maximum:N0}" : undisclosed;
            Text(string.Format(BusinessText("研发方向 · {0} · 方向可信度 {1:P0} · 承诺投入估计 {2}",
                "Research direction · {0} · Direction confidence {1:P0} · Estimated funding commitment {2}"),
                direction,research.DirectionConfidence,funding));
        }
        if (belief.Expo is {} expo) {
            Source("expo",expo.Month,expo.Available);
            Text(string.Format(BusinessText("样机算力估计 {0:N1}–{1:N1} · {2} · 展会时预计上市 {3} 至 {4} · 历史发布信誉 {5:P0}",
                "Prototype compute estimate {0:N1}–{1:N1} · {2} · Launch window at demo {3} to {4} · Publisher credibility {5:P0}"),
                expo.Compute.Minimum,expo.Compute.Maximum,IntelFeatureName(expo.Feature),
                TargetDate(expo.FirstLaunchMonth),TargetDate(expo.LastLaunchMonth),expo.PublisherCredibility));
        }
        if (belief.Recruitment is {} hiring) {
            Source("jobs",hiring.Month,hiring.Available);
            string openings = hiring.Openings is {} count ? count.ToString("N0") : undisclosed;
            Text(string.Format(BusinessText("招聘方向 · {0} · 估计岗位数 {1}",
                "Recruitment direction · {0} · Estimated openings {1}"),
                hiring.Direction.Length > 0 ? IntelTopicName(hiring.Direction,"move") : undisclosed,openings));
        }
    }

    private static string IntelDivisionName(string id) => id switch {
        "GraphicsAPI" => CompetitionText("graphics_api"),
        "Other" => CompetitionText("other_segments"),
        _ when Enum.TryParse<EmpireKind>(id, out var kind) && Enum.IsDefined(kind) => EmpireName(kind),
        _ => CompetitionText("undisclosed")
    };

    private static string IntelTopicName(string id, string family)
    {
        if (id == "corporate") return CompetitionText("corporate_affairs");
        if (id is "supplier-replacement" or "substitute") return CompetitionText("supplier_replacement");
        string key = "industry.rivals." + family + "." + id;
        return Loc.HasKey(key) ? Loc.Tr(key) : IntelDivisionName(id);
    }

    private static string IntelFeatureName(string id)
    {
        if (Enum.TryParse<IndustryDevice>(id, out var form) && Enum.IsDefined(form)) return HwChoice(form);
        string key = "industry.rivals.type." + id;
        return Loc.HasKey(key) ? Loc.Tr(key) : CompetitionText("undisclosed");
    }

    private void DrawCompetitorPromise(Container body,string maker)
    {
        int issuer = CompetitorCompanyId(maker);
        var publicStatus = Intel.Observe(-1, issuer, GameMonth, IntelSeed, false, IntelConfig.Value);
        if (publicStatus?.Announcement is {} notice) body.AddChild(WorkspaceUi.Text(CompetitionText("announced", notice.Claim, TargetDate(notice.Due))));
        if (publicStatus?.LastPublicMiss is int missed) body.AddChild(WorkspaceUi.Text(CompetitionText("missed", TargetDate(missed), publicStatus.PublisherCredibility)));
    }
    internal void BuildCompetitorIntelligence(VBoxContainer body)
    {
        var section = WorkspaceUi.Stack(6);
        body.AddChild(section);
        DrawCompetitorAnnouncementDesk(section);
        DrawCompetitorReleaseReports(WorkspaceUi.Card(section));
    }

    private void DrawCompetitorReleaseReports(Container body, int? issuer = null)
    {
        var reports = ObserveCompetitorGameReleases(GameMonth, issuer)
            .OrderByDescending(report => report.Available)
            .ThenBy(report => report.WorkId, StringComparer.Ordinal)
            .ToArray();
        WorkspaceUi.Heading(body, BusinessText("公开发售报告", "Public release reports"));
        if (reports.Length == 0) {
            body.AddChild(WorkspaceUi.Text(BusinessText("暂无已公开的发售报告。", "No release reports are public yet.")));
            return;
        }

        var picker = new OptionButton { FitToLongestItem = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            AccessibilityName = BusinessText("选择发售报告", "Select release report") };
        body.AddChild(picker);
        const int pageSize = 12;
        int page = 0;
        var dates = WorkspaceUi.Text("");
        var classification = WorkspaceUi.Text("");
        body.AddChild(dates);
        body.AddChild(classification);
        var modules = WorkspaceUi.Text("");
        body.AddChild(modules);
        void ShowReport(int index)
        {
            var report = reports[page * pageSize + index];
            dates.Text = string.Format(BusinessText("首月销售回执 · 观察于 {0} · 公开于 {1}",
                "First-month sales receipt · Observed {0} · Public since {1}"),
                TargetDate(report.MarketMonth), TargetDate(report.Available));
            classification.Text = string.Format(BusinessText("类型 · {0}　题材 · {1}　题材漏识率 {2:P0}",
                "Genre · {0}　Theme · {1}　Chance of an unidentified theme {2:P0}"),
                report.Genre.Name(), report.Theme?.Name() ?? CompetitionText("undisclosed"), 1 - IntelConfig.Value.GameThemeAccuracy);
            string observed = report.ObservedDesign() is {} design
                ? string.Join(" · ", IndustryInfluence.Modules.Where(bit => (design.ModuleMask & bit) != 0).Select(InfluenceModule))
                : CompetitionText("undisclosed");
            modules.Text = string.Format(BusinessText("已观察的设计模块 · {0}", "Observed design modules · {0}"), observed);
        }
        picker.ItemSelected += index => ShowReport((int)index);
        void ShowPage()
        {
            picker.Clear();
            foreach (var report in reports.Skip(page * pageSize).Take(pageSize)) {
                string work = string.IsNullOrEmpty(report.StudioName) ? report.Title : $"{report.Title} · {report.StudioName}";
                picker.AddItem(string.Format(BusinessText("{0} · 发售于 {1}", "{0} · Released {1}"), work, TargetDate(report.ReleaseMonth)));
            }
            picker.Select(0);
            ShowReport(0);
        }
        if (reports.Length <= pageSize) {
            ShowPage();
            return;
        }

        int lastPage = (reports.Length - 1) / pageSize;
        var paging = WorkspaceUi.Actions();
        body.AddChild(paging);
        var number = WorkspaceUi.Text("");
        Button previous = null, next = null;
        previous = WorkspaceUi.ActionButton(BusinessText("上一页", "Previous page"), () => ChangePage(-1));
        next = WorkspaceUi.ActionButton(BusinessText("下一页", "Next page"), () => ChangePage(1));
        paging.AddChild(previous);
        paging.AddChild(number);
        paging.AddChild(next);
        void ChangePage(int offset)
        {
            page += offset;
            ShowPage();
            number.Text = $"{page + 1} / {lastPage + 1}";
            previous.Disabled = page == 0;
            next.Disabled = page == lastPage;
        }
        ChangePage(0);
    }

    private void DrawCompetitorAnnouncementDesk(VBoxContainer section)
    {
        var card = WorkspaceUi.Card(section);
        WorkspaceUi.Heading(card,BusinessText("公开情报与新品宣发","Disclosures and product announcements"));
        var promise = WorkspaceUi.Stack(4);
        card.AddChild(promise);
        DrawCompetitorPromise(promise,RivalPlayer);
        bool Eligible(IndustryHardwareBlueprint board) => !board.Slim && IndustryHardwareDesign.IsPlatform(board.Form) && !IndustryCommercialEdition(board);
        var products = Hardware.Products.Where(p => !p.Retired && p.ShippedUnits == 0 && Eligible(p.Blueprint)).ToList();
        string name = Hardware.DraftName.Trim();
        IndustryHardwareProduct draft = null;
        if (name.Length is > 0 and <= 60 && Eligible(Hardware.Draft) && !Hardware.Products.Any(p => p.Name.Equals(name,StringComparison.OrdinalIgnoreCase))) {
            draft = new() { Name = name, Blueprint = Hardware.Draft with {} };
            products.Add(draft);
        }
        if (products.Count == 0) {
            card.AddChild(WorkspaceUi.Text(BusinessText("在硬件设计台为正代消费主机草案命名后，可在这里官宣。已定型但尚未出货的机型也可演示。","Name a consumer platform design at the hardware desk to announce it here. Commissioned models can also be demonstrated before shipment.")));
            return;
        }
        var picker = new OptionButton(); card.AddChild(picker);
        foreach (var p in products) picker.AddItem(p.Name);
        var r = IntelConfig.Value;
        card.AddChild(WorkspaceUi.Text(BusinessText("承诺几个月后上市","Months until promised launch")));
        var lead = new SpinBox { MinValue = 1, MaxValue = r.MaxPromiseLead, Value = r.ExpoLeadMin }; card.AddChild(lead);
        card.AddChild(WorkspaceUi.Text(BusinessText("宣称综合算力","Advertised compute")));
        var claim = new SpinBox { MinValue = 1, AllowGreater = true }; card.AddChild(claim);
        double Compute(IndustryHardwareProduct p) => HardwareQuote(p.Blueprint,HardwareEfficiency(p.Blueprint),p.CrossArchitecture).Performance;
        void Select() => claim.Value = Math.Ceiling(Compute(products[picker.Selected]) * r.ClaimPremium);
        picker.ItemSelected += _ => Select(); Select();
        var panelState = Intel; int opened = GameMonth;
        bool Current(IndustryHardwareProduct p) => !_gameOver && opened == GameMonth && Intel == panelState && (p == draft ?
            Hardware.DraftName.Trim() == name && Hardware.Draft == draft.Blueprint : Hardware.Products.Contains(p) && !p.Retired && p.ShippedUnits == 0);
        card.AddChild(WorkspaceUi.Text(CompetitionText("announcement_risk", r.GraceMonths, r.PerformanceShortfall)));
        Button announce = null, expo = null;
        announce = WorkspaceUi.ActionButton(BusinessText("官宣上市计划","Announce launch"),() => {
            var p = products[picker.Selected];
            if (Current(p) && Intel.Announce(0,p == draft ? "draft/"+name : RivalHardwareId(p),GameMonth,GameMonth+(int)lead.Value,claim.Value,r)) {
                WorkspaceUi.Clear(promise);
                DrawCompetitorPromise(promise,RivalPlayer);
                announce.Disabled = true;
                (expo.Disabled ? (Control)picker : expo).GrabFocus();
            }
        });
        announce.Name = "CompetitorAnnounce";
        announce.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        announce.Disabled = Intel.Find(0)?.Promise != null;
        card.AddChild(announce);
        expo = WorkspaceUi.ActionButton(BusinessText("展会演示原型","Demo prototype at trade show"),() => {
            var p = products[picker.Selected];
            if (Current(p) && RecordCompetitorExpo(RivalPlayer,GameMonth+(int)lead.Value,Compute(p),p.Blueprint.Form.ToString())) {
                ExpoAvailability();
                (announce.Disabled ? (Control)picker : announce).GrabFocus();
            }
        });
        card.AddChild(expo);
        void ExpoAvailability() => expo.Disabled = lead.Value < r.ExpoLeadMin || lead.Value > r.ExpoLeadMax || Intel.Find(0)?.Signals.Exists(s => s.Channel == "expo" && GameMonth-s.Month < r.ExpoInterval) == true;
        lead.ValueChanged += _ => ExpoAvailability(); ExpoAvailability();
    }
}
