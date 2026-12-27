using System;
using System.Collections.Generic;
using System.Linq;

public sealed record EcoVendorMonth(int Month, long Revenue, int Delivered);

public partial class IndustryCampaignData
{
    public Dictionary<string, List<EcoVendorMonth>> EcoVendorReceipts { get; set; } = new(StringComparer.Ordinal);
}

public partial class GameManager
{
    private int EcoServiceStaff(AIStudio studio, CompetitorLegalCompany company, EmpireKind kind)
    {
        if (FindRivalFirm(studio.Name) is {} firm) return CompetitorDepartmentStaff(firm, kind);
        int index = company.Divisions.FindIndex(d => d.Kind == kind);
        return index < 0 ? 0 : PopulationUnitStaff(company, studio.EmployeeCount, index);
    }

    internal bool EcoIsSpecialistVendor(string name) => HasIndustryCampaign &&
        PopulationCompany(name) is { Id: > 0, Tier: CompetitorTier.Specialist, InRestructuring: false } c &&
        c.Divisions.FirstOrDefault()?.Kind == EmpireKind.Software && F17IndependentCompany(name) &&
        EcoServiceStaff(RivalStudio(name), c, EmpireKind.Software) > 0;

    // Qualification is independent of the startup category. Shared capacity is allocated by F17.
    internal bool EcoCanSupplyServices(AIStudio studio, CommissionService? service = null)
    {
        if (!HasIndustryCampaign || studio == null || studio.EmployeeCount <= 0 || !F17IndependentCompany(studio.Name)) return false;
        if (!EcoGameStartupCanSpareServiceSeat(studio)) return false;
        var c = PopulationCompany(studio.Name);
        if (c == null) return studio.Releases.Count > 0;
        if (c.InRestructuring || c.Id <= 0) return false;
        if (service == CommissionService.Localization)
            return GameLocalizationLanguages(StudioOfficeRegion(studio)).Count > 0;
        if (EcoServiceStaff(studio, c, EmpireKind.Software) > 0 || EcoServiceStaff(studio, c, EmpireKind.Games) > 0) return true;
        if (service == null) return EcoCanSupplyServices(studio, CommissionService.Localization);
        return service == CommissionService.ConsolePort && (EcoServiceStaff(studio, c, EmpireKind.Engine) > 0 ||
            EcoServiceStaff(studio, c, EmpireKind.Compiler) > 0 ||
            EcoServiceStaff(studio, c, EmpireKind.OS) > 0 || EcoServiceStaff(studio, c, EmpireKind.Hardware) > 0);
    }

    // Receipt statistics only. The contract settlement already posted the transfer to both books.
    internal void EcoRecordVendorReceipt(string name, long amount)
    {
        if (!HasIndustryCampaign || string.IsNullOrEmpty(name) || amount <= 0) return;
        var book = Industry.EcoVendorReceipts;
        if (!book.TryGetValue(name, out var months)) book.Add(name, months = new());
        int month = StudioPostingMonth;
        months.RemoveAll(x => x.Month <= month - 12);
        int index = months.FindIndex(x => x.Month == month);
        if (index < 0) months.Add(new(month, amount, 1));
        else months[index] = new(month, checked(months[index].Revenue + amount), months[index].Delivered + 1);
    }

    internal (long Revenue, int Delivered, int Active) EcoVendorPerformance(string name)
    {
        if (!HasIndustryCampaign || string.IsNullOrEmpty(name)) return default;
        long revenue = 0;
        int delivered = 0;
        if (Industry.EcoVendorReceipts.TryGetValue(name, out var months))
            foreach (var item in months.Where(x => x.Month > GameMonth - 12 && x.Month <= GameMonth)) {
                revenue += item.Revenue;
                delivered += item.Delivered;
            }
        return (revenue, delivered, F17VendorBookings(name));
    }

    internal long EcoVendorQuarterRevenue(string name, int through) => HasIndustryCampaign &&
        Industry.EcoVendorReceipts.TryGetValue(name, out var months)
            ? months.Where(x => x.Month > through - 3 && x.Month <= through).Sum(x => x.Revenue) : 0;

    internal bool EcoVendorHasBusiness(string name) => HasIndustryCampaign &&
        (F17VendorBookings(name) > 0 || EcoVendorQuarterRevenue(name, GameMonth) > 0);

    internal bool EcoReserveDeliveryTeam(AIStudio studio) => HasIndustryCampaign && studio.Releases.Count == 0 &&
        (EcoIsSpecialistVendor(studio.Name) || EcoVendorHasBusiness(studio.Name)) &&
        CompetitorGameStaff(studio) <= F17VendorBookings(studio.Name);

    private const int EcoLimitedVendorCount = 4;

    private IEnumerable<AIStudio> EcoLimitedVendors(AIStudio buyer, AIStudio[] vendors, int salt)
    {
        if (vendors.Length == 0) yield break;
        // Rotate the shortlist deterministically without rolling the shared simulation RNG.
        int start = (int)(VentureDraw(buyer, GameMonth, salt) * vendors.Length);
        int count = 0;
        for (int step = 0; step < vendors.Length && count < EcoLimitedVendorCount; step++)
        {
            var vendor = vendors[(start + step) % vendors.Length];
            if (vendor.Name == buyer.Name) continue;
            count++;
            yield return vendor;
        }
    }

    internal int EcoVendorDemandGap()
    {
        if (!HasIndustryCampaign || _competitor == null || _gameOver || !ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem)) return 0;
        var busy = Industry.F17RivalCommissions.Select(c => c.Buyer).ToHashSet(StringComparer.Ordinal);
        int demand = _competitor.UpcomingReleases.Where(r => !busy.Contains(r.studio.Name) &&
            F17CanProcure(r.studio, r.game, r.monthsUntil, F17CommissionDuration(F17RivalService)) &&
            F17BuyerCanFund(r.studio, F17ServiceFee(F17RivalService))).Select(r => r.studio.Name).Distinct().Count();
        if (demand == 0) return 0;
        int duration = F17CommissionDuration(F17RivalService);
        int supply = F17CommissionVendors(F17RivalService).Where(s => EcoVendorAccepts(s,
            F17QuoteNamedCommission(F17RivalService, F17ServiceFee(F17RivalService), GameMonth + duration, s).F17Escrow, duration))
            .Sum(s => Math.Max(0, F17VendorCapacity(s) - F17VendorBookings(s.Name)));
        return Math.Max(0, demand - supply);
    }

    private void EcoAutoAcceptOrders()
    {
        if (_teamMgr == null || !GroupPolicy.AutoAcceptOrders) return;
        var policy = GroupPolicy;
        // Existing contracts still need payroll. Never count an unearned final payment as free cash.
        double committed = _teamMgr.Teams.Where(t => t.CurrentContract?.DeliveryTask != null)
            .Sum(t => Math.Ceiling((double)t.Members.Sum(IndustryPayrollCost) * Math.Max(0, t.OutsourceMonthsRemaining)));
        if (!double.IsFinite(committed) || committed < 0) return;
        foreach (var task in OutsourceTaskPool.Where(t => !t.Accepted && t.F17Client != null && t.Duration > 0 &&
            float.IsFinite(t.Reward) && t.Reward > 0).OrderByDescending(t => t.Reward / t.Duration).ToArray())
        {
            var candidates = _teamMgr.Teams.Where(t => t.Task == TeamTask.None && t.CurrentContract == null &&
                t.CurrentProject == null && t.Members.Count > 0 && DeliveryOutput(t, task) > 0)
                .Select(t => (Team: t, Months: DeliveryEstimate(t, task), Wages: t.Members.Sum(IndustryPayrollCost)))
                .Where(x => x.Months <= task.Duration && x.Months <= DeliveryLimit(task)).OrderBy(x => x.Wages * x.Months);
            foreach (var candidate in candidates)
            {
                double cost = Math.Ceiling((double)candidate.Wages * candidate.Months);
                if (!double.IsFinite(cost) || cost < 0 || cost > policy.SingleLimit || cost - task.Reward > policy.MaxLoss ||
                    _res.Money - committed - cost < policy.CashReserve) continue;
                var quote = PreviewOutsourceDelivery(candidate.Team, task);
                if (quote.DisabledReason != null || !SignOutsourceDelivery(candidate.Team, task, quote)) continue;
                committed += cost;
                break;
            }
        }
    }
}
