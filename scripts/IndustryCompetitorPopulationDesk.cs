using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public sealed record CompetitorPopulationSlots(int FullUsed,int SpecialistsUsed,
    int StarsActive,int StarsIncubating,int Dormant,int Archived);
public sealed record CompetitorPopulationJob(int CompanyId,EmpireKind Department,int Staff,int NamedStaff,
    double Knowledge,int ExplorationPercent);

public partial class GameManager
{
    private const int CompetitorDirectoryPageSize = 12;
    private static string PopulationDirectoryText(string zh, string en) => Loc.UiText(zh, en);

    private static string PopulationDirectoryName(CompetitorPopulationRow company, string playerName) =>
        company.CompanyId == 0 ? playerName : company.Name;

    private static bool PopulationDirectoryBusinessHistory(CompetitorRelation relation, int month) =>
        relation.Trust != 0 || relation.DiscountUntil > month || relation.NextSuitMonth > month ||
        relation.KnightLoan > 0 || relation.ComplaintUntil > month || relation.CaseUntil > 0 || relation.Bond > 0 ||
        relation.Settled != 0 || relation.ContractBuyer.Length > 0 || relation.Pacts(month) != CompetitorPact.None ||
        new[] { relation.LowerBuys, relation.UpperBuys }.Any(side => side.Dependency != 0 || side.QuarterPaid != 0 ||
            side.QuarterDue != 0 || side.QuarterUndelivered != 0 || side.MarginRevenue != 0 || side.Breach || side.Discount || side.Pain != 0 ||
            side.ResearchDue != 0 || side.FundedQuarters != 0 || side.Replaced);

    private bool PopulationDirectoryRelated(CompetitorPopulationRow company)
    {
        int id = company.CompanyId;
        if (id == 0 || company.ParentCompanyId >= 0 || company.InvestorId >= 0) return true;
        if (Population.Active.Any(c => c.ParentId == id || c.Funding?.InvestorId == id)) return true;
        return Industry.Diplomacy.OrderedPairs.Any(pair =>
            (pair.Key.Lower == id || pair.Key.Upper == id) && PopulationDirectoryBusinessHistory(pair.Value, GameMonth));
    }

    private List<CompetitorPopulationRow> PopulationDirectoryView(IReadOnlyList<CompetitorPopulationRow> roster, int section)
    {
        IEnumerable<CompetitorPopulationRow> view = section switch {
            1 => roster.Where(PopulationDirectoryRelated),
            2 => roster.Where(c => c.CompanyId != 0 && GameMonth - c.FoundedMonth <= 36),
            _ => roster
        };
        return section switch {
            0 => view.OrderByDescending(c => c.Tier == CompetitorTier.Full)
                .ThenByDescending(c => c.RankedYears).ThenByDescending(c => c.Cash)
                .ThenBy(c => PopulationDirectoryName(c, Founder.CompanyName), StringComparer.CurrentCulture).ToList(),
            1 => view.OrderByDescending(c => c.CompanyId == 0)
                .ThenBy(c => PopulationDirectoryName(c, Founder.CompanyName), StringComparer.CurrentCulture).ToList(),
            2 => view.OrderByDescending(c => c.Tier == CompetitorTier.Specialist)
                .ThenByDescending(c => c.RankedYears).ThenByDescending(c => c.FoundedMonth)
                .ThenByDescending(c => c.Cash).ToList(),
            _ => view.OrderBy(c => PopulationDirectoryName(c, Founder.CompanyName), StringComparer.CurrentCulture).ToList()
        };
    }

    private void BuildCompetitorCorporateDirectory(VBoxContainer body)
    {
        var roster = CompetitorPopulationCompanies();
        var card = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(card, Loc.UiText("竞争公司名录", "Company directory"),
            Loc.UiText("按经营层级与业务联系浏览，不用容量限制公司世界。", "Browse by operating tier and business connections, not capacity limits."));

        var sections = new[] {
            Loc.UiText("头部焦点", "Market leaders"),
            Loc.UiText("业务关联方", "Business connections"),
            Loc.UiText("近期黑马", "Rising newcomers"),
            Loc.UiText("完整名录", "Full directory")
        };
        var picker = new OptionButton { Name = "CompetitorDirectoryView", FitToLongestItem = false,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            AccessibilityName = Loc.UiText("名录分层", "Directory view") };
        foreach (string title in sections) picker.AddItem(title);
        card.AddChild(picker);

        var search = new LineEdit { Name = "CompetitorDirectorySearch",
            PlaceholderText = Loc.UiText("搜索公司名称", "Search company names"), ClearButtonEnabled = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            AccessibilityName = Loc.UiText("搜索公司名称", "Search company names") };
        card.AddChild(search);
        var scope = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        card.AddChild(scope);
        var result = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        result.Name = "CompetitorDirectoryResult";
        card.AddChild(result);
        var list = WorkspaceUi.Stack(8);
        card.AddChild(list);
        var pages = WorkspaceUi.Actions();
        card.AddChild(pages);
        int section = 0, page = 0;
        List<CompetitorPopulationRow> matches = new();

        string Description(int index) => index switch {
            0 => Loc.UiText("完整体系优先，再按持续上榜表现与资金排序。", "Full-scale companies first, then sustained rankings and cash."),
            1 => Loc.UiText("具有股权、创业渊源或业务往来记录的公司。", "Companies with investment, founding or business records."),
            2 => Loc.UiText("近三年成立的新公司，专业型公司与上榜表现优先。", "Companies founded in the last three years, prioritising specialists and rankings."),
            _ => Loc.UiText("全部现存公司，按名称排序；支持搜索与分页。", "Every active company, sorted by name, with search and pagination.")
        };

        void DrawPage()
        {
            WorkspaceUi.Clear(list);
            WorkspaceUi.Clear(pages);
            int totalPages = Math.Max(1, (matches.Count + CompetitorDirectoryPageSize - 1) / CompetitorDirectoryPageSize);
            page = Math.Clamp(page, 0, totalPages - 1);
            int first = page * CompetitorDirectoryPageSize;
            // Only the visible page is instantiated; a 300-company roster creates at most 12 cards.
            foreach (var firm in matches.Skip(first).Take(CompetitorDirectoryPageSize)) {
                bool selected = firm.CompanyId == _competitorRosterSelection;
                var entry = WorkspaceUi.Card(list, selected ? new Color("edf4ed") : null, selected ? WorkspaceUi.Accent : null);
                entry.GetParent().Name = "CompetitorDirectoryCompanyCard";
                var name = PopulationDirectoryName(firm, Founder.CompanyName);
                WorkspaceUi.Heading(entry, name, Loc.UiText(
                    firm.Tier == CompetitorTier.Full ? "综合经营公司" : "专业型公司",
                    firm.Tier == CompetitorTier.Full ? "Full-scale company" : "Specialist company"));
                bool listed = firm.CompanyId == 0 ? _devMgr.IsListed : RivalStudio(firm.Name)?.IsListed == true;
                entry.AddChild(WorkspaceUi.Text(Loc.TrF("loc.dynamic.23", TargetDate(firm.FoundedMonth),
                    listed ? Loc.UiText("上市公司", "Listed") : Loc.UiText("私人公司", "Private"),
                    EmpireName(PopulationDepartment(firm.Asset))),
                    13, WorkspaceUi.Muted));
                if (firm.ParentCompanyId >= 0) {
                    var parent = roster.FirstOrDefault(c => c.CompanyId == firm.ParentCompanyId);
                    if (parent != null) entry.AddChild(WorkspaceUi.Text(Loc.TrF("loc.dynamic.24",
                        PopulationDirectoryName(parent, Founder.CompanyName))));
                }
                if (firm.InvestorId >= 0) {
                    var investor = roster.FirstOrDefault(c => c.CompanyId == firm.InvestorId);
                    if (investor != null) entry.AddChild(WorkspaceUi.Text(Loc.TrF("loc.dynamic.25",
                        PopulationDirectoryName(investor, Founder.CompanyName))));
                }
                if (firm.CompanyId == 0) foreach (var unit in CompetitorPopulationJobs(0))
                    entry.AddChild(WorkspaceUi.Text(Loc.UiText($"{EmpireName(unit.Department)}：{unit.Staff} 人 · 探索 {unit.ExplorationPercent}%",
                        Loc.InlineFormat($"{EmpireName(unit.Department)}: {unit.Staff} staff · exploration {unit.ExplorationPercent}%"))));
                DrawControlledY2kAccounts(entry, firm.CompanyId, firm.Name);
                U03CompanyPartnership(entry, firm.CompanyId, firm.Name);
                if (firm.Restructuring) entry.AddChild(WorkspaceUi.Text(
                    Loc.UiText("正在重组", "Restructuring"), 14, WorkspaceUi.Warn));
            }
            if (matches.Count == 0) list.AddChild(WorkspaceUi.Text(
                Loc.UiText("当前分层没有匹配的公司，可搜索其他名称或查看完整名录。",
                    "No companies match this view. Try another name or open the full directory.")));
            result.Text = Loc.UiText($"{matches.Count} 家匹配公司 · 第 {page + 1} / {totalPages} 页",
                Loc.InlineFormat($"{matches.Count} matching companies · Page {page + 1} / {totalPages}"));
            if (totalPages <= 1) return;
            var previous = WorkspaceUi.ActionButton(Loc.UiText("上一页", "Previous"), () => { page--; DrawPage(); });
            previous.Name = "CompetitorDirectoryPrevious";
            previous.Disabled = page == 0;
            pages.AddChild(previous);
            pages.AddChild(WorkspaceUi.Text(Loc.UiText($"每页 {CompetitorDirectoryPageSize} 家",
                Loc.InlineFormat($"{CompetitorDirectoryPageSize} per page")), 13, WorkspaceUi.Muted));
            var next = WorkspaceUi.ActionButton(Loc.UiText("下一页", "Next"), () => { page++; DrawPage(); });
            next.Name = "CompetitorDirectoryNext";
            next.Disabled = page >= totalPages - 1;
            pages.AddChild(next);
        }

        var context = WorkspaceUi.Stack();
        body.AddChild(context);

        void Filter(bool changedView)
        {
            if (changedView) search.Text = "";
            string query = search.Text.Trim();
            matches = PopulationDirectoryView(roster, section).Where(c =>
                query.Length == 0 || PopulationDirectoryName(c, Founder.CompanyName)
                    .Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
            page = 0;
            _competitorRosterSelection = matches.Count > 0 ? matches[0].CompanyId : -1;
            scope.Text = Description(section);
            DrawPage();
            WorkspaceUi.Clear(context);
            if (section == 3) BuildCompetitorDirectoryContext(context);
        }
        picker.ItemSelected += selected => { section = (int)selected; Filter(true); };
        search.TextChanged += _ => Filter(false);
        picker.Select(0);
        Filter(true);

    }

    private void BuildCompetitorDirectoryContext(VBoxContainer body)
    {
        var regions = CompetitorPopulationRegions();
        if (regions.Count > 0) {
            var regional = WorkspaceUi.Card(body);
            WorkspaceUi.Heading(regional, CompetitionText("regional_ecosystem"));
            var grid = new GridContainer { Name = "CompetitorRegions", Columns = 1,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            grid.AddThemeConstantOverride("h_separation", 16);
            grid.AddThemeConstantOverride("v_separation", 10);
            grid.Resized += () => grid.Columns = grid.Size.X >= 620 ? 2 : 1;
            regional.AddChild(grid);
            foreach (var pool in regions) {
                if (!EconomicRegionCatalog.IsActive(pool.Region)) continue;
                var line = WorkspaceUi.Stack(2);
                grid.AddChild(line);
                line.AddChild(WorkspaceUi.Text(CompetitionText("regional_developers", CampusRegionName(pool.Region), pool.Developers, pool.CloneDensity)));
                line.AddChild(WorkspaceUi.Text(CompetitionText("regional_channels", pool.Piracy, pool.GrayCapacity), 13, WorkspaceUi.Muted));
            }
        }
        ShowRegionalCompanyHistory(body);
        var closed = CompetitorPopulationArchive();
        if (closed.Count == 0) return;
        var archive = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(archive, CompetitionText("closed"));
        var records = new OptionButton { Name = "CompetitorClosedFirm", FitToLongestItem = false, AccessibilityName = CompetitionText("closed") };
        foreach (var firm in closed) records.AddItem(firm.Name);
        archive.AddChild(records);
        var dates = WorkspaceUi.Text("");
        archive.AddChild(dates);
        void Show(int i) => dates.Text = CompetitionText("company_life", TargetDate(closed[i].Founded), TargetDate(closed[i].Closed));
        records.ItemSelected += i => Show((int)i);
        Show(0);
    }
    public CompetitorPopulationSlots CompetitorPopulationCapacity() => new(Population.Active.Count(c => c.Tier == CompetitorTier.Full),
        Population.Active.Count(c => c.Tier == CompetitorTier.Specialist), Population.Active.Count(c => c.ParentId >= 0),
        Population.Incubators.Count,Population.Dormant.Count,Population.Archive.Count);

    public IReadOnlyList<CompetitorPopulationJob> CompetitorPopulationJobs(int companyId)
    {
        var c = Population.Active.Find(c => c.Id == companyId);
        if (c == null) return Array.Empty<CompetitorPopulationJob>();
        if (companyId == 0) {
            var jobs = Empire.Divisions.Select(d => new CompetitorPopulationJob(0,d.Kind,d.Staff,0,d.Knowledge,(int)Math.Round(Math.Min(d.Quota, LeadershipQuotaCap) * 100))).ToList();
            // Named studio employees remain on the studio payroll even when supervising a corporate division.
            foreach (var group in _empMgr.Employees.GroupBy(e => StaffDepartment(e) switch {
                IndustryDepartment.Plant => EmpireKind.Fab, IndustryDepartment.Research => EmpireKind.Engine, _ => EmpireKind.Games })) {
                int index = jobs.FindIndex(j => j.Department == group.Key);
                if (index < 0) jobs.Add(new(0,group.Key,group.Count(),group.Count(),0,0));
                else jobs[index] = jobs[index] with { Staff=jobs[index].Staff + group.Count(), NamedStaff=group.Count() };
            }
            return jobs.OrderBy(j => j.Department).ToArray();
        }
        return RivalStudio(c.Name) is {} studio ? PopulationPayroll(c,studio.EmployeeCount) : Array.Empty<CompetitorPopulationJob>();
    }
    private SortedDictionary<EmpireKind,int> PopulationStaffTotals(CompetitorLegalCompany c,int count,IndustryRivalFirm firm)
    {
        var holdings = firm?.EmpireHoldings;
        var payroll = new SortedDictionary<EmpireKind,int>();
        int retained = 0;
        if (holdings != null) foreach (var h in holdings) {
            int employed = Math.Min(count - retained,h.RetainedStaff);
            payroll[h.Kind] = payroll.GetValueOrDefault(h.Kind) + employed;
            retained += employed;
        }
        for (int i = 0; i < c.Divisions.Count; i++) {
            var d = c.Divisions[i];
            payroll[d.Kind] = payroll.GetValueOrDefault(d.Kind) + PopulationUnitStaff(c,count - retained,i);
        }
        if (EmbeddedPatentLab(c) && payroll.GetValueOrDefault(EmpireKind.Legal) > 1) {
            payroll[EmpireKind.Legal]--;
            payroll[EmpireKind.ArchitectureLab] = 1;
        }
        return payroll;
    }
    private IReadOnlyList<CompetitorPopulationJob> PopulationPayroll(CompetitorLegalCompany c,int count)
    {
        var firm = FindRivalFirm(c.Name);
        var holdings = firm?.EmpireHoldings;
        var payroll = PopulationStaffTotals(c,count,firm);
        int named = Math.Min(count,MarketRivals.Scientists.Count(s => s.Employer == c.Name));
        var jobsByUnit = new List<CompetitorPopulationJob>(payroll.Count);
        foreach (var (kind,n) in payroll) {
            var unit = c.Divisions.Find(d => d.Kind == kind) ?? (kind == EmpireKind.ArchitectureLab && EmbeddedPatentLab(c) ? c.Divisions[0] : null);
            int people = Math.Min(named,n); named -= people;
            jobsByUnit.Add(new(c.Id,kind,n,people,unit?.Knowledge ?? holdings?.Find(h => h.Kind == kind)?.Knowledge ?? 0,(int)Math.Round(EmpireExploration.Effective(unit?.Quota ?? 0, RivalStudio(c.Name)?.IsListed == true) * 100)));
        }
        return jobsByUnit;
    }
    private static void SyncPopulationJobs(CompetitorLegalCompany company, AIStudio studio, IndustryRivalFirm firm)
    {
        int staff = studio.EmployeeCount;
        if (firm != null) foreach (var h in firm.EmpireHoldings) staff = Math.Max(0,staff - h.RetainedStaff);
        for (int i = 0; i < company.Divisions.Count; i++) company.Divisions[i].Staff = PopulationUnitStaff(company,staff,i);
    }
    private void RecordPopulationPayrollCut(IndustryRivalFirm firm, AIStudio studio, int before)
    {
        if (studio.EmployeeCount >= before || PopulationCompany(firm.Name) is not {} c) return;
        var after = PopulationPayroll(c,studio.EmployeeCount);
        foreach (var job in PopulationPayroll(c,before)) {
            int exits = job.Staff - (after.FirstOrDefault(j => j.Department == job.Department)?.Staff ?? 0);
            if (exits > 0) RecordCompetitorLayoff(firm.Name,job.Department,exits,before,job.Staff,EmpireTerms.Standard);
        }
        SyncPopulationJobs(c,studio,firm);
    }
    public int CompetitorPopulationUnassigned(int companyId)
    {
        var c = Population.Active.Find(c => c.Id == companyId);
        if (c == null || companyId == 0 || c.Divisions.Count != 0) return 0;
        var f = MarketRivals.Firms.Find(f => f.Name == c.Name);
        return Math.Max(0,(RivalStudio(c.Name)?.EmployeeCount ?? 0) - (f?.EmpireHoldings.Sum(h => h.RetainedStaff) ?? 0));
    }
    private bool EmbeddedPatentLab(CompetitorLegalCompany c) =>
        c.Divisions.Count == 1 && c.Divisions[0].Kind == EmpireKind.Legal && BoardFor(c.Id)?.Species == CompetitorSpecies.PURE_IP_NPE;

    private static int PopulationUnitStaff(CompetitorLegalCompany c, int staff, int unit)
    {
        int count = c.Divisions.Count;
        int lab = c.Divisions.FindIndex(d => d.Kind == EmpireKind.ArchitectureLab);
        if (lab >= 0 && count > 1) {
            int researcher = staff >= 2 ? 1 : 0;
            if (unit == lab) return researcher;
            staff -= researcher; count--;
            if (unit > lab) unit--;
        }
        return staff / count + (unit < staff % count ? 1 : 0);
    }
    private int CompetitorDepartmentStaff(IndustryRivalFirm firm, EmpireKind kind)
    {
        var c = PopulationCompany(firm.Name);
        if (c == null) return 0;
        int staff = RivalStudio(firm.Name)?.EmployeeCount ?? 0, employed = 0;
        foreach (var h in firm.EmpireHoldings) {
            int retained = Math.Min(staff,h.RetainedStaff);
            if (h.Kind == kind) employed += retained;
            staff -= retained;
        }
        int index = c.Divisions.FindIndex(d => d.Kind == kind);
        return employed + (index < 0 ? 0 : PopulationUnitStaff(c,staff,index));
    }
}
