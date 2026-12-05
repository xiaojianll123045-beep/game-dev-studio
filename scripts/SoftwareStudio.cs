using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private SoftwareState _software = new();
    internal SoftwareState ModSoftware => _software;
    public bool SoftwareProjectOccupied => _software.Current != null;
    private int SoftwareYear => StudioCalendar.StartYear + GameYear - 1;
    public static void ValidateSoftware(string json) => SoftwareState.Parse(json);
    private string SoftwareSave() => JsonSerializer.Serialize(_software);
    private int _lastSoftwareDay;
    private void SoftwareLoad(string json)
    {
        _software = SoftwareState.Parse(json, BusinessDay, _calendar);
        _lastSoftwareDay = BusinessDay;
    }

    private bool SoftwareKnows(string id) => _techMgr?.ResearchedTech.GetValueOrDefault(id) == true;
    private bool SoftwareStaffAvailable(Employee employee) => !employee.OnVacation && employee.SickDays == 0 &&
        employee.TrainingLeaveMonths == 0 && !_teamMgr.IsOnTeamVacation(employee) && !_teamMgr.Teams.Any(team => team.Task != TeamTask.None && team.Members.Any(m => m.Id == employee.Id));
    private double SoftwareFreeShare(int person) => (100-Math.Clamp(SideReserved(person),0,100))/100d;
    private IEnumerable<Employee> SoftwareAvailableStaff() => _empMgr.Employees.Where(e => !e.IsFounder && SoftwareStaffAvailable(e) && SoftwareFreeShare(e.Id)>0);
    // The founder is person 0 in parallel scheduling and employee 1 in the mother game.
    private (Employee lead, double leadShare, double helpers) SoftwareCrew(int leadId, List<Employee> staff)
    {
        var founder = _empMgr.Employees.FirstOrDefault(e => e.IsFounder);
        double founderShare = founder != null && SoftwareStaffAvailable(founder) ? SoftwareFreeShare(0) : 0;
        Employee lead = staff.Find(e=>e.Id==leadId);
        if (lead==null && founderShare==0) lead=staff.OrderByDescending(e=>SoftwareFreeShare(e.Id)).FirstOrDefault();
        double leadShare = lead==null ? founderShare : SoftwareFreeShare(lead.Id);
        double helpers = staff.Where(e=>e!=lead).Sum(e=>SoftwareFreeShare(e.Id)) + (lead==null ? 0 : founderShare);
        return (lead,leadShare,helpers);
    }
    private static readonly SkillType[] SoftwareSkills = { SkillType.Program, SkillType.Art, SkillType.AI, SkillType.Audio };
    private double SoftwareSkill(Employee lead, int axis)
    {
        lead ??= _empMgr.Employees.FirstOrDefault(e => e.IsFounder);
        int level = lead?.GetSkillLevel(SoftwareSkills[axis]) ?? (axis switch {0 => Founder.Programming, 1 => Founder.Art, 2 => Founder.AI, _ => Founder.Audio});
        return 35 + Math.Clamp(level,0,10)*6;
    }
    private IEnumerable<Employee> SoftwareLeadRoster() => _empMgr.Employees.Where(e => SoftwareStaffAvailable(e) && SoftwareFreeShare(e.IsFounder ? 0 : e.Id) > 0);
    private int SoftwareWorkMask(SoftwareProject p)
    {
        int mask = ProjectLeads.SoftwareMask(p);
        if (p.Progress < 100 || mask == 0) return mask;
        var (lead, _, _) = SoftwareCrew(p.Leads[p.Stage], SoftwareAvailableStaff().ToList());
        for (int i = 0; i < 4; i++)
            if (p.Metrics[i] >= 9 + .64 * SoftwareSkill(lead, i)) mask &= ~(1 << i);
        return mask;
    }
    internal void RemoveSoftwareLead(Employee employee) => _software.Current?.ModuleLeads.RemoveEmployee(employee.Id);
    private double SoftwareRate(SoftwareProject p, int stage, Employee lead, double leadShare, double helpers)
    {
        if (!GameplayInterceptors.Listening("software.production_rate")) return BaseSoftwareRate(p, stage, lead, leadShare, helpers);
        return (double)GameplayInterceptors.Number("software.production_rate", new() { ["p"] = p?.Name ?? "", ["stage"] = stage, ["lead"] = lead?.Name ?? "", ["leadShare"] = leadShare, ["helpers"] = helpers },
            () => BaseSoftwareRate(p, stage, lead, leadShare, helpers), 0, 100000);
    }

    private double BaseSoftwareRate(SoftwareProject p, int stage, Employee lead, double leadShare, double helpers)
    {
        double skill = stage switch {0 => (SoftwareSkill(lead,0)+SoftwareSkill(lead,2))/2, 1 => SoftwareSkill(lead,0), _ => .65*SoftwareSkill(lead,0)+.35*SoftwareSkill(lead,1)};
        double capacity = leadShare*(1 + Math.Max(-.12,(skill-45)*.007)) + Math.Min(2,helpers*.14);
        if (SoftwareKnows("multithread")) capacity *= 1.2;
        if (_software.Library.Any(r => r.MaintenanceDue > 0)) capacity *= helpers == 0 ? .6 : .85;
        var axisLeads = p.ModuleLeads.Owners;
        if (axisLeads.Any(id => id > 0))
        {
            var owners = SoftwareLeadRoster().ToDictionary(e => e.Id);
            int mask = SoftwareWorkMask(p);
            double weightedLevel = 0;
            for (int i = 0; i < 4; i++) if ((mask & 1 << i) != 0 && owners.TryGetValue(axisLeads[i], out var owner))
                weightedLevel += ProjectLeads.Effective(axisLeads, owner, i, mask, true) * p.Allocation[i] / 100d;
            capacity *= 1 + .03 * weightedLevel;
        }
        double days = p.Scope switch {0 => 82, 1 => 150, _ => 275};
        days *= 1.08 * (1+.08*SoftwareMarket.Count(p.Features)) * (1+.12*(p.Effort[stage]-2)) * (1+.04*p.Platform) * (1-.0018*p.Ai);
        return 100*capacity/days * (p.Focus switch {1 => .8, 2 => .68, _ => 1});
    }
    private int SoftwareDaysLeft(SoftwareProject p)
    {
        var staff = SoftwareAvailableStaff().ToList();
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
        if (SoftwareProjectOccupied || VoiceProjectOccupied) return BusinessText("主开发档期已占用。", "The main production slot is occupied.");
        if (string.IsNullOrWhiteSpace(p.Name)) return BusinessText("请填写软件名称。", "Enter a product name.");
        if (SideSoftwareNameReserved(p.Name.Trim()) || _software.Library.Any(r => string.Equals(r.Plan.Name,p.Name.Trim(),StringComparison.OrdinalIgnoreCase))) return BusinessText("作品库或开发队列已有同名软件。", "That title is already in the catalog or production queue.");
        if (p.Allocation.Sum() != 100) return BusinessText("四项投入合计须为 100%。", "Allocate exactly 100% across the four skills.");
        return "";
    }
    private bool SoftwareStart(SoftwareProject plan)
    {
        if (SoftwareStartBlock(plan).Length != 0) return false;
        plan.Name = plan.Name.Trim();
        _software.Current = plan;
        _software.Draft = null;
        return true;
    }
    private static readonly int[,] SoftwareStageWeights = { {37,9,41,8}, {62,13,13,12}, {55,22,14,9} };
    private static readonly int[] SoftwareBaseAllocation = {28,28,28,16};
    private void SoftwareDevelop(SoftwareProject p)
    {
        if (p.Progress == 100 && p.Focus == 0) return;
        var staff = SoftwareAvailableStaff().ToList();
        double left = 1;
        while (left > 1e-8)
        {
            int stage = p.Stage;
            var (lead,share,helpers) = SoftwareCrew(p.Leads[stage],staff);
            bool polishing = p.Progress >= 100;
            double rate = SoftwareRate(p,stage,lead,share,helpers);
            if (rate<=0) return;
            double boundary = (stage+1)*100d/3;
            double points = polishing ? 0 : Math.Min(left*rate, boundary-p.Progress);
            double time = polishing ? left : points/rate;
            int mask = SoftwareWorkMask(p);
            var owners = p.ModuleLeads.Owners;
            var leads = SoftwareLeadRoster().Where(e => Array.IndexOf(owners, e.Id) >= 0).ToDictionary(e => e.Id);
            for (int i = 0; i < 4; i++)
            {
                double skill = SoftwareSkill(lead,i);
                double allocation = (double)p.Allocation[i]/SoftwareBaseAllocation[i];
                double gain = (.105 + .00325*skill + .03*(p.Effort[stage]-2) + .0002*p.Ai) * (.86 + .0055*SoftwareStageWeights[stage,i]) * allocation;
                if (polishing) gain = p.Focus == 0 ? 0 : Math.Min(gain*rate*.10,Math.Max(0,9+.64*skill-p.Metrics[i])*.023*allocation) * time;
                else gain *= points * (p.Focus == 1 ? 1.08 : p.Focus == 2 ? .94 : 1);
                if ((mask & 1 << i) != 0 && leads.TryGetValue(owners[i], out var owner))
                    gain *= 1 + .03 * ProjectLeads.Effective(owners, owner, i, mask, true);
                p.Metrics[i] = Math.Min(100,p.Metrics[i]+gain);
            }
            foreach (var owner in leads.Values) ProjectLeads.Charge(owner, ProjectLeads.Load(owners, owner.Id, mask), (float)time);
            if ((stage == 2 || polishing) && p.Focus != 0) p.Defects = Math.Max(0,p.Defects-time*Math.Min(1,share+.14*helpers)*(p.Focus == 2 ? .65 : .30));
            else p.Defects = Math.Min(100,p.Defects + points*(.06+.014*p.Scope+.012*SoftwareMarket.Count(p.Features)+.00035*p.Ai)*Math.Max(.45,1.25-.006*SoftwareSkill(lead,0))*(p.Focus==2 ? .45 : 1)*(SoftwareKnows("memory_v1") ? .8 : 1));
            p.Progress = Math.Min(boundary,p.Progress + points);
            left -= time;
            if (polishing || p.Progress == 100) break;
        }
    }
    private void SoftwareRework(SoftwareProject p)
    {
        if (p != _software.Current || p.LaunchDay != 0 || p.Ai == 0) return;
        p.Ai = 0;
        p.Progress = p.Defects = 0;
        Array.Clear(p.Metrics);
    }
    private bool SoftwareCanConfigureRelease(SoftwareProject project) =>
        project != null && (project == _software.Current || _side.Shelf.Contains(project));

    private string SoftwareSubmitBlock(SoftwareProject project)
    {
        if (!SoftwareCanConfigureRelease(project)) return BusinessText("该软件已不在待发行列表。", "This software is no longer available to release.");
        if (!project.HasValidPrices) return ProductPricing.RangeHint;
        if (project.Progress < 100) return BusinessText("完成开发后即可发行。", "Complete development to publish.");
        return "";
    }

    private bool SoftwareSubmit(SoftwareProject project)
    {
        if (SoftwareSubmitBlock(project).Length > 0) return false;
        var release = SoftwarePublish(project, BusinessDay);
        if (release == null) return false;
        SoftwareTrade(release, new SoftwareMarket.MarketDay(BusinessDay, _software.Library, _calendar));
        return true;
    }

    private bool _publishingSoftware;
    private SoftwareRelease SoftwarePublish(SoftwareProject project, int launchDay)
    {
        // Forecast invokes synchronous mod hooks. Keep the pending title reserved until its terms are final.
        if (_publishingSoftware || !project.HasValidPrices) return null;
        _publishingSoftware = true;
        try
        {
            var release = SoftwareMarket.Forecast(project.LaunchPreview(launchDay), SoftwareYear, _fanMgr.TotalFans);
            if (_software.Current == project) _software.Current = null;
            else if (!_side.Shelf.Remove(project)) return null;
            _software.Library.Add(release);
            return release;
        }
        finally { _publishingSoftware = false; }
    }

    private void SoftwareTrade(SoftwareRelease r, SoftwareMarket.MarketDay market)
    {
        long users = SoftwareMarket.Trade(r, BusinessDay, market, listed: true);
        if (users > 0) _fanMgr.ChangeFans(casual:(int)Math.Max(1,users*(40+r.Rating)/500));
    }
    private int SoftwareUpdateDays(SoftwareUpdate kind)
    {
        bool tester = SoftwareAvailableStaff().Any(e => e.GetSkillLevel(SkillType.Program) >= 6);
        int days = kind switch { SoftwareUpdate.Stability => tester ? 5 : 7, SoftwareUpdate.Compatibility => tester ? 8 : 12, _ => tester ? 16 : 21 };
        return SoftwareKnows("multithread") ? days-days/4 : days;
    }
    private bool SoftwareMaintain(SoftwareRelease r, SoftwareUpdate kind)
    {
        if (!_software.Library.Contains(r) || kind == SoftwareUpdate.None || SidePatchReserved(r) || _software.Library.Any(w => w.MaintenanceDue > 0)) return false;
        r.Maintenance = kind;
        r.MaintenanceDue = BusinessDay + SoftwareUpdateDays(kind);
        return true;
    }
    private void SoftwareFinishUpdate(SoftwareRelease r)
    {
        var kind = r.Maintenance;
        int fixes = kind == SoftwareUpdate.Stability ? 6 : kind == SoftwareUpdate.Compatibility ? 2 : 0;
        if (fixes > 0 && SoftwareAvailableStaff().Any(e => e.GetSkillLevel(SkillType.Program) >= 6)) fixes += 2;
        r.Bugs = Math.Max(0,r.Bugs-fixes);
        r.Rating = Math.Min(100,r.Rating+(kind == SoftwareUpdate.Content ? 4 : kind == SoftwareUpdate.Compatibility ? 1 : 0));
        r.Updates++;
        r.LastUpdate = kind;
        r.UpdatedDay = BusinessDay;
        r.Maintenance = SoftwareUpdate.None;
        r.MaintenanceDue = 0;
    }
    private void SoftwareCloseMonth(int month)
    {
        // Collect store remittances before paying any title's service bill from company cash.
        var closing = _software.Library.Where(r => r.LastCloseMonth < month && r.Plan.LaunchDay <= _calendar.Start(month)).ToList();
        foreach (var r in closing)
        {
            long income = r.Pending;
            if (income > 0)
            {
                _res.EarnMoney(income, "software", r.Plan.Name, "cashbook.software.remittance");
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
            long payment = (long)Math.Min(r.Overdue, Math.Max(0d, _res.Money));
            if (payment > 0 && _res.SpendMoney(payment, "software_service", r.Plan.Name)) r.ServicePaid += payment;
        }
    }
    // Settle the previous month before trading on the first day of the new month.
    private void SoftwareAdvanceDay()
    {
        int today = BusinessDay;
        if (today <= _lastSoftwareDay) return;
        _lastSoftwareDay = today;
        int month = _calendar.MonthOf(today);
        if (today - 1 == _calendar.Start(month)) SoftwareCloseMonth(month);
        var p = _software.Current;
        if (p != null)
        {
            if (p.LaunchDay == 0) SoftwareDevelop(p);
            // Honor automatic launch dates already scheduled in older saves.
            else if (p.LaunchDay <= today) SoftwarePublish(p, p.LaunchDay);
        }
        var market = new SoftwareMarket.MarketDay(today, _software.Library, _calendar);
        foreach (var r in _software.Library)
        {
            if (r.MaintenanceDue > 0 && r.MaintenanceDue <= today) SoftwareFinishUpdate(r);
            SoftwareTrade(r, market);
        }
    }
}
