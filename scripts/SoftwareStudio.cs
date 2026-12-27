using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private SoftwareState _software = new() { TerminalExpenditure = new() { FirstObservedDay = 1 } };
    internal SoftwareState ModSoftware => _software;
    public bool SoftwareProjectOccupied => _software.Current != null;
    private int SoftwareYear => CalendarYearAt(GameMonth);
    public static void ValidateSoftware(string json) => SoftwareState.Parse(json);
    private string SoftwareSave() => JsonSerializer.Serialize(_software);
    private int _lastSoftwareDay;
    private void SoftwareLoad(string json)
    {
        _software = SoftwareState.Parse(json, BusinessDay, _calendar);
        RestoreSoftwareStores();
        foreach (var release in _software.Library.Where(release => release.ProductLine != null))
            foreach (var (region, account) in release.ProductLine.Regions)
                account.InitializeSystems(release, system => SettlementSoftwareChannels(release, system, region, GameMonth, SoftwarePlayerOwner, null).Count > 0);
        RestoreF09SoftwareLifecycle();
        // An older slot cannot recover the gross customer charges through the loaded day.
        _software.TerminalExpenditure ??= new() { FirstObservedDay = checked(BusinessDay + 1) };
        _lastSoftwareDay = BusinessDay;
    }

    private bool SoftwareKnows(string id) => WorldTechnology.IsAvailable(id);
    private bool SoftwareAiAvailable => SoftwareKnows("ml_ai");
    private bool SoftwareStaffAvailable(Employee employee) => !IsActiveTalentSupervisor(employee) && GameDevManager.WorkingToday(employee) && employee.SickDays == 0 && !_teamMgr.IsOnTeamVacation(employee) && !_teamMgr.Teams.Any(team => team.Task != TeamTask.None && team.Members.Any(m => m.Id == employee.Id));
    private double SoftwareFreeShare(int person) => (100-Math.Clamp(SideReserved(person),0,100))/100d;
    private IEnumerable<Employee> SoftwareAvailableStaff() => _empMgr.Employees.Where(e => !e.IsFounder && SoftwareStaffAvailable(e) && SoftwareFreeShare(e.Id)>0);
    private double SoftwareDeliveryShare(Employee employee) => LeadershipDeliveryShare(employee) * (1 - LeadershipParallelFraction(employee));
    private IEnumerable<Employee> SoftwareDeliveryStaff() => _empMgr.Employees.Where(e => !e.IsFounder && SoftwareStaffAvailable(e) && SoftwareDeliveryShare(e)>0 && InSoftwareProductionCrew(e));
    // The founder is person 0 in parallel scheduling and employee 1 in the mother game.
    private (Employee lead, double leadShare, double helpers) SoftwareCrew(int leadId, List<Employee> staff)
    {
        var founder = _empMgr.Employees.FirstOrDefault(e => e.IsFounder);
        double Delivery(Employee person) => SoftwareDeliveryShare(person) * SoftwareProductWorkShare(person);
        double founderShare = founder != null && SoftwareStaffAvailable(founder) && InSoftwareProductionCrew(founder) ? Delivery(founder) : 0;
        Employee lead = staff.Find(e=>e.Id==leadId);
        if (lead==null && founderShare==0) lead=staff.OrderByDescending(Delivery).FirstOrDefault();
        double leadShare = lead==null ? founderShare : Delivery(lead);
        double helpers = staff.Where(e=>e!=lead).Sum(Delivery) + (lead==null ? 0 : founderShare);
        return (lead,leadShare,helpers);
    }
    private static readonly SkillType[] SoftwareSkills = { SkillType.Program, SkillType.Art, SkillType.AI, SkillType.Audio };
    private double SoftwareSkill(Employee lead, int axis)
    {
        lead ??= _empMgr.Employees.FirstOrDefault(e => e.IsFounder);
        int level = lead?.GetSkillLevel(SoftwareSkills[axis]) ?? (axis switch {0 => Founder.Programming, 1 => Founder.Art, 2 => Founder.AI, _ => Founder.Audio});
        return 35 + Math.Clamp(level,0,10)*6;
    }
    private IEnumerable<Employee> SoftwareLeadRoster() => _empMgr.Employees.Where(e => SoftwareStaffAvailable(e) && SoftwareDeliveryShare(e) > 0 && InSoftwareProductionCrew(e));
    private int SoftwareWorkMask(SoftwareProject p)
    {
        int mask = ProjectLeads.SoftwareMask(p);
        if (p.Progress < 100 || mask == 0) return mask;
        var (lead, _, _) = SoftwareCrew(p.Leads[p.Stage], SoftwareDeliveryStaff().ToList());
        for (int i = 0; i < 4; i++)
            if (p.Metrics[i] >= 9 + .64 * SoftwareSkill(lead, i)) mask &= ~(1 << i);
        return mask;
    }
    internal void RemoveSoftwareAssignments(Employee employee)
    {
        _software.Current?.ModuleLeads.RemoveEmployee(employee.Id);
        foreach (var job in _side.Jobs) job.Allocation.Remove(SidePersonId(employee));
        foreach (var project in FixF10PortProjects(includePaused: true))
            foreach (var port in project.ProductLine?.IndependentPorts ?? []) port.Workers.Remove(SidePersonId(employee));
    }
    private double SoftwareRate(SoftwareProject p, int stage, Employee lead, double leadShare, double helpers)
    {
        if (!GameplayInterceptors.Listening("software.production_rate")) return BaseSoftwareRate(p, stage, lead, leadShare, helpers);
        return (double)GameplayInterceptors.Number("software.production_rate", new() { ["p"] = p?.Name ?? "", ["stage"] = stage, ["lead"] = lead?.Name ?? "", ["leadShare"] = leadShare, ["helpers"] = helpers },
            () => BaseSoftwareRate(p, stage, lead, leadShare, helpers), 0, 100000);
    }

    private double BaseSoftwareRate(SoftwareProject p, int stage, Employee lead, double leadShare, double helpers)
    {
        double skill = stage switch {0 => (SoftwareSkill(lead,0)+SoftwareSkill(lead,2))/2, 1 => SoftwareSkill(lead,0), _ => .65*SoftwareSkill(lead,0)+.35*SoftwareSkill(lead,1)};
        double weightedLevel = 0;
        var axisLeads = p.ModuleLeads.Owners;
        if (axisLeads.Any(id => id > 0))
        {
            var owners = SoftwareLeadRoster().ToDictionary(e => e.Id);
            int mask = SoftwareWorkMask(p);
            for (int i = 0; i < 4; i++) if ((mask & 1 << i) != 0 && owners.TryGetValue(axisLeads[i], out var owner))
                weightedLevel += ProjectLeads.Effective(axisLeads, owner, i, mask, true) * p.Allocation[i] / 100d;
        }
        double capacity = SoftwareProductLine.ProjectCapacity(skill, leadShare, helpers, SoftwareKnows("multithread"),
            _software.Library.Any(r => r.MaintenanceDue > 0), weightedLevel);
        double days = SoftwareProductLine.BaseProjectDays(p, stage) * (p.ProductLine?.MainProjectWorkMultiplier ?? 1);
        double studioRate = HasIndustryCampaign ? 1 + LegacyTalents.GetCommercialSoftwareBonus() : 1;
        return 100 * capacity / days * F11SoftwareBenefits(p).Work *
            SoftwareDevelopmentTraining(p.ProductLine, p.ProductLine?.Targets) *
            F19RAndDManagement(SoftwareLeadRoster(), SoftwareCrewId(p)) * studioRate * (p.Focus switch { 1 => .8, 2 => .68, _ => 1 });
    }
    private int SoftwareDaysLeft(SoftwareProject p)
    {
        var staff = SoftwareDeliveryStaff().ToList();
        double days = 0;
        for (int s = p.Stage; s < 3; s++)
        {
            var (lead,share,helpers) = SoftwareCrew(p.Leads[s],staff);
            double rate = SoftwareRate(p,s,lead,share,helpers);
            if (rate<=0) return p.Progress==100 ? 0 : -1;
            days += Math.Max(0,(s+1)*100d/3 - Math.Max(p.Progress,s*100d/3)) / rate;
        }
        return (int)Math.Ceiling(days);
    }
    private string SoftwareStartBlock(SoftwareProject p)
    {
        if (AcquisitionBusinessBlockReason(EmpireKind.Software) is { } acquisition) return acquisition;
        if (SoftwareProjectOccupied || VoiceProjectOccupied) return BusinessText("主开发档期已占用。", "The main production slot is occupied.");
        if (p.ProductLine != null && !SoftwareCategoryReady((SoftwareCategory)p.Genre)) return Loc.Tr("software.line.category_unavailable");
        if (!SoftwarePlatformAvailable(p, p.Platform)) return Loc.Tr("industry.era.infrastructure");
        if (p.Ai > 0 && !SoftwareAiAvailable) return Loc.Tr("tech.ml_ai");
        if (string.IsNullOrWhiteSpace(p.Name)) return BusinessText("请填写软件名称。", "Enter a product name.");
        if (SideSoftwareNameReserved(p.Name.Trim()) || _software.Library.Any(r => string.Equals(r.Plan.Name,p.Name.Trim(),StringComparison.OrdinalIgnoreCase))) return BusinessText("作品库或开发队列已有同名软件。", "That title is already in the catalog or production queue.");
        if (p.ProductLine is { } line)
        {
            if (SoftwareProductLine.ValidatePlan(p, SoftwareYear) is { } routeBlock) return Loc.Tr(routeBlock);
            var quote = B05QuoteSoftwareTechnology(line, SoftwareDeliveryStaff().Count(),
                line.Targets.Concat(line.IndependentPorts.Select(port => port.System)));
            if (quote.BlockReason != null) return quote.BlockReason;
            if (!F11CanPay(ProductResearchCompany, quote.Cost)) return Loc.Tr("fix.f10.funds");
        }
        if (SoftwareChannelBlock(p) is { Length: > 0 } channelBlock) return channelBlock;
        if (p.Allocation.Sum() != 100) return BusinessText("四项投入合计须为 100%。", "Allocate exactly 100% across the four skills.");
        return "";
    }
    private bool SoftwareStart(SoftwareProject plan)
    {
        if (SoftwareStartBlock(plan).Length != 0) return false;
        if (plan.ProductLine is { } line)
        {
            var quote = B05QuoteSoftwareTechnology(line, SoftwareDeliveryStaff().Count(),
                line.Targets.Concat(line.IndependentPorts.Select(port => port.System)));
            if (!B05BuySoftwareTechnology(plan, quote, 0)) return false;
        }
        _ = plan.DesktopId;
        plan.Name = plan.Name.Trim();
        _software.Current = plan;
        _software.Draft = null;
        return true;
    }
    private void SoftwareDevelop(SoftwareProject p)
    {
        if (p.Progress == 100 && p.Focus == 0) return;
        if (p.ProductLine is { } plan && !SoftwareDevelopmentEntitled(plan, plan.Targets)) return;
        var staff = SoftwareDeliveryStaff().ToList();
        var founder = SoftwareLeadRoster().FirstOrDefault(e => e.IsFounder && SoftwareProductWorkShare(e) > 0);
        bool founderAssigned = founder != null && ProductAssignment(founder) == SoftwareCrewId(p);
        if ((staff.Count == 0 && !founderAssigned) || !B07EnsureSoftwareEngine(p, GameMonth, Math.Max(1, staff.Count))) return;
        int workMonth = GameMonth;
        int workMonthDays = _calendar.MonthLength(workMonth);
        double left = 1;
        while (left > 1e-8)
        {
            int stage = p.Stage;
            var (lead,share,helpers) = SoftwareCrew(p.Leads[stage],staff);
            bool polishing = p.Progress >= 100;
            double rate = SoftwareRate(p,stage,lead,share,helpers);
            if (rate<=0) return;
            if (left == 1)
                foreach (var worker in SoftwareLeadRoster()) TrackSoftwareWork(worker, SoftwareCrewId(p));
            double boundary = (stage+1)*100d/3;
            double points = polishing ? 0 : Math.Min(left*rate, boundary-p.Progress);
            double time = polishing ? left : points/rate;
            int mask = SoftwareWorkMask(p);
            var owners = p.ModuleLeads.Owners;
            var leads = SoftwareLeadRoster().Where(e => Array.IndexOf(owners, e.Id) >= 0).ToDictionary(e => e.Id);
            var gains = new double[4];
            var toolchain = F11SoftwareBenefits(p);
            for (int i = 0; i < 4; i++)
            {
                double leadLevel = (mask & 1 << i) != 0 && leads.TryGetValue(owners[i], out var owner)
                    ? ProjectLeads.Effective(owners, owner, i, mask, true) : 0;
                gains[i] = SoftwareProductLine.ProjectMetricGain(p, stage, i, SoftwareSkill(lead, i), points, rate, time, polishing, leadLevel);
            }
            foreach (var owner in leads.Values) ProjectLeads.Charge(owner, ProjectLeads.Load(owners, owner.Id, mask), (float)time);
            double defects = SoftwareProductLine.ProjectDefectDelta(p, stage, SoftwareSkill(lead, 0), points, time,
                polishing, share, helpers, SoftwareKnows("memory_v1"));
            if (p.ProductLine != null && HasIndustryCampaign) {
                int posting = KernelNextBookMonth;
                double wage = staff.Sum(e => IndustryPayrollCost(e) * SoftwareDeliveryShare(e));
                double cost = wage * time / _calendar.MonthLength(posting - 1);
                if (!polishing) F21RecordResearch(null, p.DesktopId, (decimal)cost);
                F21AttributeSoftware(p, stage, posting, cost);
            }
            gains[0] *= toolchain.Performance;
            SoftwareProductLine.AdvanceProject(p, points, gains, toolchain.Defects(defects));
            if (points > 0)
                RecordStudioPractice(StudioLegacy.Branch.CommercialSoftware, time / workMonthDays, workMonth);
            if (time > 0)
                foreach (var employee in staff.Concat(leads.Values).Append(lead).Append(founder).Where(e => e != null).Distinct())
                {
                    var role = employee.Hr.F19RotationProject == SoftwareCrewId(p) && employee.Hr.F19RotationAbility is int trainingRole
                        ? (TalentAbility)trainingRole : stage switch { 0 => TalentAbility.SoftwareArchitecture,
                            1 => TalentAbility.Compatibility, _ => TalentAbility.Interaction };
                    if (employee.Hr.F19RotationProject != SoftwareCrewId(p) || F19FindMentor(employee, SoftwareCrewId(p), role) != null)
                        F19RecordResearchWork(SoftwareCrewId(p), employee, role, time * SoftwareDeliveryShare(employee) *
                            (employee.IsFounder ? SoftwareProductWorkShare(employee) : 1) /
                            (employee.IsFounder ? workMonthDays : Math.Max(1, WorkMonthDays)), workMonth: workMonth);
                }
            p.Progress = Math.Min(boundary, p.Progress);
            left -= time;
            if (polishing || p.Progress == 100) break;
        }
    }
    private void SoftwareRework(SoftwareProject p)
    {
        if (p != _software.Current || p.LaunchDay != 0 || p.Ai == 0) return;
        if (HasIndustryCampaign) Kernel.Finance.Development.MarkAbandoned(p.DesktopId);
        p.Ai = 0;
        p.Progress = p.Defects = 0;
        Array.Clear(p.Metrics);
    }
    private bool SoftwareCanConfigureRelease(SoftwareProject project) =>
        project != null && (project == _software.Current || _side.Shelf.Contains(project));

    private string SoftwareSubmitBlock(SoftwareProject project, string partner = null, bool configurationOnly = false)
    {
        if (project?.F09CustomOrder?.Status == SoftwareCustomStatus.InProgress) return Loc.Tr("fix.f09.contract_obligation");
        if (!SoftwareCanConfigureRelease(project)) return BusinessText("该软件已不在待发行列表。", "This software is no longer available to release.");
        if (!EraSoftwareMode(project.Mode)) return Loc.Tr("industry.era.infrastructure");
        if (!project.HasValidPrices) return ProductPricing.RangeHint;
        if (HasIndustryCampaign && _side.Shelf.Contains(project) && project.ProductLine == null) return Loc.Tr("software.line.route_required");
        if (project.ProductLine is { } languagePlan && !SoftwareDevelopmentEntitled(languagePlan, languagePlan.Targets))
            return Loc.Tr(F11Unavailable);
        if (HasIndustryCampaign && project.ProductLine is { } line && line.Targets.Any(t =>
            FixF10OsPermission(t) < line.RequiredSystemPermission || !B06SoftwareCanUse(PlayerTechCompany, t.SystemId, SoftwareProductLine.DevelopmentLanguage(line, t), t.MajorVersion)))
            return Loc.Tr("fix.f10.technology");
        if (project.ProductLine != null && SoftwareProductLine.ValidatePlan(project, SoftwareYear) is { } routeBlock) return Loc.Tr(routeBlock);
        if (project.ProductLine?.Targets.Any(target => !HasSoftwarePlatformSdk(TechAvailabilityState.PlayerCompanyId,
            new(target.SystemId, target.MajorVersion))) == true) return Loc.Tr(GameManager.SdkRequired);
        if (B07PreviewSoftwareEngineRenewal(project).Reason is { } engineBlock) return engineBlock;
        if (project.Progress < 100) return BusinessText("完成开发后即可发行。", "Complete development to publish.");
        return configurationOnly ? "" : PreviewSoftwareLaunch(project, partner).Block;
    }

    internal bool SoftwareSubmit(SoftwareProject project, string partner = null)
    {
        partner ??= project?.SoftwareLaunchPartner;
        if (SoftwareSubmitBlock(project, partner).Length > 0) return false;
        var release = SoftwarePublish(project, BusinessDay, partner);
        if (release == null) return false;
        SoftwareTrade(release, SoftwareMarketDay(BusinessDay));
        return true;
    }

    private bool _publishingSoftware;
    private SoftwareRelease SoftwarePublish(SoftwareProject project, int launchDay, string partner = null)
    {
        // Forecast invokes synchronous mod hooks. Keep the pending title reserved until its terms are final.
        if (_publishingSoftware || !project.HasValidPrices || project.F09CustomOrder?.Status == SoftwareCustomStatus.InProgress) return null;
        _publishingSoftware = true;
        try
        {
            partner ??= project.SoftwareLaunchPartner;
            if (SoftwareSubmitBlock(project, partner, configurationOnly: true).Length > 0 ||
                !B07EnsureSoftwareEngine(project, GameMonth, project.ProductLine?.F07EngineDeal?.Terms?.PerSeat == true ? SoftwareDeliveryStaff().Count() : 1)) return null;
            var release = ForecastSoftwareMarket(project, launchDay);
            SoftwareProductLine.InitializeRelease(release, _calendar.MonthOf(launchDay));
            if (!SoftwareCanConfigureRelease(project)) return null;
            var quote = PreviewSoftwareLaunchFor(project, SoftwarePlayerOwner, HomeRegion, release.Rating, partner,
                skipReview: project.LaunchDay != 0 && !project.F02AutoPublish);
            if (quote.NeedsSubmission)
            {
                FixF02PrepareSoftware(project, quote: quote);
                return null;
            }
            if (!CommitSoftwareLaunch(release, quote, SoftwarePlayerOwner)) return null;
            if (_software.Current == project) _software.Current = null;
            else if (!_side.Shelf.Remove(project)) return null;
            _software.Library.Add(release);
            RecordTechnicalAssetRelease(release);
            F19CompleteResearch(SoftwareCrewId(project), project.Name, industryAchievement: release.Rating >= F19Payroll.Rules.SoftwareAchievementRating);
            return release;
        }
        finally { _publishingSoftware = false; }
    }

    private void SoftwareTrade(SoftwareRelease r, SoftwareMarket.MarketDay market)
    {
        if (r.ProductLine != null || r.F09ServiceEnded || IndustryServiceLifeSoftwareEnded(r.Plan.DesktopId)) { r.LastTradeDay = BusinessDay; return; }
        int month = _calendar.MonthOf(BusinessDay);
        FixF09SoftwareBusiness.ApplyOperatingChange(r, month);
        var before = SoftwareCustomerPayments.Cumulative(r);
        long users = SoftwareMarket.Trade(r, BusinessDay, market, listed: true,
            acceptOrders: FixF02SoftwareOrders(r) && IndustryServiceLifeAcceptsOrders(r.Plan.DesktopId), billingMonth: month);
        if (HasIndustryCampaign && _software.TerminalExpenditure is { } journal && BusinessDay >= journal.FirstObservedDay)
        {
            var payments = SoftwareCustomerPayments.Cumulative(r) - before;
            if (payments != default)
                journal.Record(_calendar.MonthOf(BusinessDay) + 1, r.Plan.DesktopId,
                    r.Plan.Overseas ? null : EconomyHome, payments);
        }
        ObserveServiceLifeSoftware(r);
        if (users > 0) _fanMgr.ChangeFans(casual:(int)Math.Max(1,users*(40+r.Rating)/500));
    }
    private int SoftwareUpdateDays(SoftwareUpdate kind)
    {
        bool tester = SoftwareAvailableStaff().Any(e => e.GetSkillLevel(SkillType.Program) >= 6);
        return SoftwareMaintenanceDays(kind, tester, SoftwareKnows("multithread"));
    }

    internal static int SoftwareMaintenanceDays(SoftwareUpdate kind, bool tester, bool multithread)
    {
        int days = kind switch { SoftwareUpdate.Stability => tester ? 5 : 7, SoftwareUpdate.Compatibility => tester ? 8 : 12, _ => tester ? 16 : 21 };
        return multithread ? days-days/4 : days;
    }
    private bool SoftwareMaintain(SoftwareRelease r, SoftwareUpdate kind)
    {
        var preview = PreviewSoftwareMaintenance(r, kind);
        return preview.BlockedReason == null && ScheduleSoftwareMaintenance(r, kind, preview.EarliestDay - BusinessDay, null);
    }

    private void SoftwareFinishUpdate(SoftwareRelease r)
    {
        var pendingSystem = r.ProductLine?.Work?.System;
        if (pendingSystem != null && (!SoftwareDevelopmentEntitled(r.Plan.ProductLine, [pendingSystem]) ||
                FixF10OsPermission(pendingSystem) < r.Plan.ProductLine.RequiredSystemPermission || !HasSoftwarePlatformSdk(ProductResearchCompany, pendingSystem)) ||
            !B07EnsureSoftwareEngine(r.Plan, GameMonth, r.Plan.ProductLine?.F07EngineDeal?.Terms?.PerSeat == true ? SoftwareDeliveryStaff().Count() : 1) ||
            !FixF02PrepareSoftwareUpdate(r, major: false))
        {
            r.MaintenanceDue = BusinessDay + 1;
            return;
        }
        SoftwareProductLine.CompleteUpdate(r, BusinessDay, SoftwareAvailableStaff().Any(e => e.GetSkillLevel(SkillType.Program) >= 6));
        if (pendingSystem != null && r.ProductLine.Supports(pendingSystem.SystemId, pendingSystem.MajorVersion))
            RecordTechnicalAssetSoftwarePort(r, pendingSystem);
    }

    private void SoftwareCloseMonth(int month)
    {
        // Collect store remittances before paying any title's service bill from company cash.
        var closing = _software.Library.Where(r => r.ProductLine == null && r.LastCloseMonth < month && r.Plan.LaunchDay <= _calendar.Start(month)).ToList();
        foreach (var r in closing)
        {
            long income = r.Pending;
            if (income > 0)
            {
                _res.EarnMoney(income, "software", r.Plan.Name, "cashbook.software.remittance", enjoinableShare: 1);
                _devMgr.TotalRevenue += income;
                _devMgr.MonthlyRevenueLog.Add((month, r.Plan.Name, income));
                r.Paid += income;
            }
            r.LastCloseMonth = month;
            r.LastClose = r.Period;
            r.Period = new();
        }
        foreach (var r in closing)
        {
            long payment = (long)_res.AvailableForBank(r.Overdue);
            bool paid = payment > 0 && _res.PostExactCorporateCash(-payment, "software_service", r.Plan.Name);
            r.B05SettleServiceBill(paid ? payment : 0);
        }
    }
    // Settle the previous month before trading on the first day of the new month.
    private void SoftwareAdvanceDay()
    {
        int today = BusinessDay;
        if (today <= _lastSoftwareDay) return;
        if (today > Math.Max(1, _lastSoftwareDay) + 1 && _software.TerminalExpenditure is { } journal)
            journal.FirstObservedDay = today;
        _lastSoftwareDay = today;
        int month = _calendar.MonthOf(today);
        FixF10AdvanceSoftwarePorts(month);
        if (today - 1 == _calendar.Start(month)) SoftwareCloseMonth(month);
        var p = _software.Current;
        if (p != null)
        {
            if (p.LaunchDay == 0)
            {
                SoftwareDevelop(p);
                AdvanceF09PlayerCustomOrder(p, month);
            }
            // Honor automatic launch dates already scheduled in older saves.
            else if (p.LaunchDay <= today) SoftwarePublish(p, p.LaunchDay);
        }
        foreach (var queued in _side.Shelf.Where(pending => pending.F02AutoPublish).Concat(
            _software.Current is { LaunchDay: 0, F02AutoPublish: true } pending ? new[] { pending } : []).ToArray())
            SoftwarePublish(queued, today);
        SettleF05SoftwarePorts();
        var market = SoftwareMarketDay(today);
        AdvanceSoftwareMaintenance(today);
        foreach (var r in _software.Library) SoftwareTrade(r, market);
    }
}
