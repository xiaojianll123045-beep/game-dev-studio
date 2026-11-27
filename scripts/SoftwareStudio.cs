using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private SoftwareState _software = new();
    public bool SoftwareProjectOccupied => _software.Current != null;
    private int SoftwareYear => 2024 + GameYear;
    public static void ValidateSoftware(string json) => SoftwareState.Parse(json);
    private string SoftwareSave() => JsonSerializer.Serialize(_software);
    private void SoftwareLoad(string json) => _software = SoftwareState.Parse(json);

    private bool SoftwareKnows(string id) => _techMgr?.ResearchedTech.GetValueOrDefault(id) == true;
    private bool SoftwareStaffAvailable(Employee employee) => !employee.OnVacation && employee.SickDays == 0 &&
        employee.TrainingLeaveMonths == 0 && !_teamMgr.Teams.Any(team => team.Task != TeamTask.None && team.Members.Any(m => m.Id == employee.Id));
    private double SoftwareFreeShare(int person) => (100-Math.Clamp(SideReserved(person),0,100))/100d;
    private IEnumerable<Employee> SoftwareAvailableStaff() => _empMgr.Employees.Where(e => e.Id != 1 && SoftwareStaffAvailable(e) && SoftwareFreeShare(e.Id)>0);
    // The founder is person 0 in parallel scheduling and employee 1 in the mother game.
    private (Employee lead, double leadShare, double helpers) SoftwareCrew(int leadId, List<Employee> staff)
    {
        var founder = _empMgr.Employees.FirstOrDefault(e=>e.Id==1);
        double founderShare = founder==null || SoftwareStaffAvailable(founder) ? SoftwareFreeShare(0) : 0;
        Employee lead = staff.Find(e=>e.Id==leadId);
        if (lead==null && founderShare==0) lead=staff.OrderByDescending(e=>SoftwareFreeShare(e.Id)).FirstOrDefault();
        double leadShare = lead==null ? founderShare : SoftwareFreeShare(lead.Id);
        double helpers = staff.Where(e=>e!=lead).Sum(e=>SoftwareFreeShare(e.Id)) + (lead==null ? 0 : founderShare);
        return (lead,leadShare,helpers);
    }
    private static readonly SkillType[] SoftwareSkills = { SkillType.Program, SkillType.Art, SkillType.AI, SkillType.Audio };
    private double SoftwareSkill(Employee lead, int axis)
    {
        int level = lead?.GetSkillLevel(SoftwareSkills[axis]) ?? (axis switch {0 => Founder.Programming, 1 => Founder.Art, 2 => Founder.AI, _ => Founder.Audio});
        return 35 + Math.Clamp(level,0,10)*6;
    }
    private double SoftwareRate(SoftwareProject p, int stage, Employee lead, double leadShare, double helpers)
    {
        double skill = stage switch {0 => (SoftwareSkill(lead,0)+SoftwareSkill(lead,2))/2, 1 => SoftwareSkill(lead,0), _ => .65*SoftwareSkill(lead,0)+.35*SoftwareSkill(lead,1)};
        double capacity = leadShare*(1 + Math.Max(-.12,(skill-45)*.007)) + Math.Min(2,helpers*.14);
        if (SoftwareKnows("multithread")) capacity *= 1.2;
        if (_software.Library.Any(r => r.MaintenanceDue > 0)) capacity *= helpers == 0 ? .6 : .85;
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
    private bool SoftwareAcceptCompleted(SoftwareProject p)
    {
        if (p == null || p.Progress != 100 || p.LaunchDay != 0 || SoftwareProjectOccupied || VoiceProjectOccupied ||
            _software.Library.Any(r => string.Equals(r.Plan.Name,p.Name,StringComparison.OrdinalIgnoreCase))) return false;
        // Older saves can contain an already-due application on the shelf.
        SoftwareResolvePermits(p, BusinessDay);
        _software.Current = p;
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
            for (int i = 0; i < 4; i++)
            {
                double skill = SoftwareSkill(lead,i);
                double allocation = (double)p.Allocation[i]/SoftwareBaseAllocation[i];
                double gain = (.105 + .00325*skill + .03*(p.Effort[stage]-2) + .0002*p.Ai) * (.86 + .0055*SoftwareStageWeights[stage,i]) * allocation;
                if (polishing) gain = p.Focus == 0 ? 0 : Math.Min(gain*rate*.10,Math.Max(0,9+.64*skill-p.Metrics[i])*.023*allocation) * time;
                else gain *= points * (p.Focus == 1 ? 1.08 : p.Focus == 2 ? .94 : 1);
                p.Metrics[i] = Math.Min(100,p.Metrics[i]+gain);
            }
            if ((stage == 2 || polishing) && p.Focus != 0) p.Defects = Math.Max(0,p.Defects-time*Math.Min(1,share+.14*helpers)*(p.Focus == 2 ? .65 : .30));
            else p.Defects = Math.Min(100,p.Defects + points*(.06+.014*p.Scope+.012*SoftwareMarket.Count(p.Features)+.00035*p.Ai)*Math.Max(.45,1.25-.006*SoftwareSkill(lead,0))*(p.Focus==2 ? .45 : 1)*(SoftwareKnows("memory_v1") ? .8 : 1));
            p.Progress = Math.Min(boundary,p.Progress + points);
            left -= time;
            if (polishing || p.Progress == 100) break;
        }
    }
    private static void SoftwareResolvePermits(SoftwareProject p, int today)
    {
        if (p.CopyrightDue > 0 && p.CopyrightDue <= today) p.CopyrightDue = -1;
        if (p.LicenseDue > 0 && p.LicenseDue <= today) p.LicenseDue = -1;
    }
    private bool SoftwareApplyPermit(SoftwareProject p, bool copyright)
    {
        if (p != _software.Current || p.LaunchDay != 0) return false;
        if (copyright)
        {
            if (p.CopyrightDue != 0 || p.Ai > 0) return false;
            p.CopyrightDue = BusinessDay+7;
        }
        else
        {
            if (p.LicenseDue != 0 || !_res.SpendMoney(SoftwareLicenseFee,"software_permit")) return false;
            p.LicenseDue = BusinessDay+30;
        }
        return true;
    }
    private int SoftwareLicenseFee => SoftwareYear >= 2026 ? 4800 : 4633;
    private void SoftwareRework(SoftwareProject p)
    {
        if (p != _software.Current || p.LaunchDay != 0 || p.Ai == 0) return;
        p.Ai = p.CopyrightDue = p.LicenseDue = 0;
        p.Progress = p.Defects = 0;
        Array.Clear(p.Metrics);
    }
    private string SoftwareSubmitBlock(SoftwareProject p)
    {
        if (p != _software.Current || p.LaunchDay != 0) return BusinessText("档期已锁定。", "Release schedule locked.");
        if (p.Progress < 100) return BusinessText("请先完成三个开发阶段。", "Complete all three development stages.");
        if (p.Ai > 50) return BusinessText("AI 占比超过 50%，需要无 AI 返工。", "AI use exceeds 50%. Rework without AI.");
        if (p.Quality < SoftwareMarket.Minimum[p.Platform] || p.Bugs > SoftwareMarket.BugLimit(p)) return BusinessText("需要打磨品质或修复缺陷。", "Polish quality or reduce the defect count.");
        if (!SoftwareMarket.Supports(p)) return BusinessText("此渠道不支持广告，请调整盈利方式。", "This channel does not carry ads. Change the business model.");
        if (!p.Overseas && p.HasAds && p.CopyrightDue != -1) return BusinessText("国内广告需要已获批的软著。", "Domestic advertising requires an approved copyright registration.");
        if (!p.Overseas && (p.HasPurchases || p.Mode == SoftwareMode.Buyout) && p.LicenseDue != -1) return BusinessText("国内内购或买断需要已获批的版号。", "Domestic purchases and buyouts require an approved publishing license.");
        if ((p.Deal == SoftwareDeal.Sponsored && p.Mode != SoftwareMode.Free) || (p.Deal == SoftwareDeal.Guarantee && p.Mode == SoftwareMode.Free)) return BusinessText("盈利方式与合同不符。", "The business model is incompatible with this contract.");
        if (_res.Money < SoftwareMarket.Fee(p,SoftwareYear)) return BusinessText("现金不足以支付发行费。", "Insufficient cash for the platform fee.");
        return "";
    }
    private bool SoftwareSubmit(SoftwareProject p)
    {
        if (SoftwareSubmitBlock(p).Length > 0 || !_res.SpendMoney(SoftwareMarket.Fee(p,SoftwareYear),"software_launch")) return false;
        p.LaunchDay = BusinessDay + SoftwareMarket.LaunchIn(p);
        if (p.LaunchDay == BusinessDay) SoftwareTrade(SoftwarePublish(p));
        return true;
    }
    private SoftwareRelease SoftwarePublish(SoftwareProject p)
    {
        var r = SoftwareMarket.Forecast(p,SoftwareYear,_fanMgr.TotalFans);
        _software.Library.Add(r);
        _software.Current = null;
        return r;
    }
    private void SoftwareTrade(SoftwareRelease r)
    {
        long users = SoftwareMarket.Trade(r,BusinessDay);
        if (users > 0) _fanMgr.ChangeFans(casual:(int)Math.Max(1,users*(40+r.Rating)/500));
    }
    private int SoftwareUpdateDays(SoftwareUpdate kind)
    {
        bool tester = SoftwareAvailableStaff().Any(e => e.GetSkillLevel(SkillType.Program) >= 3);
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
        if (fixes > 0 && SoftwareAvailableStaff().Any(e => e.GetSkillLevel(SkillType.Program) >= 3)) fixes += 2;
        r.Bugs = Math.Max(0,r.Bugs-fixes);
        r.Rating = Math.Min(100,r.Rating+(kind == SoftwareUpdate.Content ? 4 : kind == SoftwareUpdate.Compatibility ? 1 : 0));
        r.Updates++;
        long newUsers = r.Users/(12L+3L*r.Updates) * (kind == SoftwareUpdate.Content ? 150 : kind == SoftwareUpdate.Compatibility ? 50 : 0)/100;
        newUsers = Math.Min(newUsers,r.Audience-r.Users);
        r.Users += newUsers;
        if (r.Plan.Mode != SoftwareMode.Buyout) r.Active += newUsers;
        r.LastUpdate = kind;
        r.UpdatedDay = BusinessDay;
        r.Maintenance = SoftwareUpdate.None;
        r.MaintenanceDue = 0;
    }
    // Day 31 is the first day of month two. The parent advances business before closing month one.
    private void SoftwareAdvanceDay()
    {
        int today = BusinessDay;
        if ((today-1)%BusinessDaysPerMonth == 0)
            foreach (var r in _software.Library)
            {
                long income = r.Pending;
                if (income == 0) continue;
                _res.EarnMoney(income,"software");
                _devMgr.TotalRevenue += income;
                _devMgr.MonthlyRevenueLog.Add(((today-1)/BusinessDaysPerMonth,r.Plan.Name,income));
                r.Paid += income;
            }
        foreach (var staged in _side.Shelf) SoftwareResolvePermits(staged, today);
        var p = _software.Current;
        if (p != null)
        {
            SoftwareResolvePermits(p, today);
            if (p.LaunchDay == 0) SoftwareDevelop(p);
            else if (p.LaunchDay <= today) SoftwarePublish(p);
        }
        foreach (var r in _software.Library)
        {
            if (r.MaintenanceDue > 0 && r.MaintenanceDue <= today) SoftwareFinishUpdate(r);
            SoftwareTrade(r);
        }
    }
}
