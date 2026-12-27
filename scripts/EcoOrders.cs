using System;
using System.Collections.Generic;
using System.Linq;

public sealed record EcoProductJob(string Buyer, string CompanyId, EmpireKind Kind, string Project, int Started, int Offered)
{
    public bool Signed { get; set; }
    public bool Delivered { get; set; }
}
public sealed record EcoProductOrder(long Work, string Buyer, EmpireKind Kind, CommissionOrder Order);
public sealed record EcoOrderFlow(int Month, string Company, EmpireKind Kind, decimal Receipts, decimal Delivered, decimal Refunded, int Gap);

public partial class IndustryCampaignData
{
    // Positive work serials belong to game releases. Never recycle a serial after a save/load.
    public long EcoOrderSequence { get; set; }
    public Dictionary<long, EcoProductJob> EcoProductJobs { get; set; } = new();
    public List<EcoProductOrder> EcoProductOrders { get; set; } = new();
    public List<EcoOrderFlow> EcoOrderFlows { get; set; } = new();
    public int EcoOfferMonth { get; set; } = -1;
}

public partial class GameManager
{
#if DEBUG
    private int _ecoTraceMonth = -1;
    private readonly Dictionary<string, int> _ecoOrderTrace = new(StringComparer.Ordinal);
    internal IReadOnlyDictionary<string, int> EcoOrderDiagnostics(int month) => month == _ecoTraceMonth
        ? new Dictionary<string, int>(_ecoOrderTrace) : new Dictionary<string, int>();
#endif
    [System.Diagnostics.Conditional("DEBUG")]
    internal void EcoOrderTrace(EmpireKind kind, string reason, string buyer = null)
    {
#if DEBUG
        if (_ecoTraceMonth != GameMonth) { _ecoOrderTrace.Clear(); _ecoTraceMonth = GameMonth; }
        int id = string.IsNullOrEmpty(buyer) || buyer == RivalPlayer ? 0 : Industry.CompanyRegister.Find(IndustryReplay.StudioKey(buyer));
        string key = $"{kind}.{reason}.{id}";
        _ecoOrderTrace[key] = _ecoOrderTrace.GetValueOrDefault(key) + 1;
#endif
    }

    private void EcoRecordOrder(string company, EmpireKind kind, decimal receipts, decimal delivered, decimal refunded = 0, int gap = 0)
    {
        int month = StudioPostingMonth;
        Industry.EcoOrderFlows.Add(new(month, company, kind, receipts, delivered, refunded, gap));
    }

    internal decimal EcoOrderReceipts(string company, EmpireKind kind, int month) => !HasIndustryCampaign ? 0 :
        Industry.EcoOrderFlows.Where(x => x.Month == month && x.Company == company && x.Kind == kind).Sum(x => x.Receipts);

    internal int EcoOrderGap(EmpireKind kind, int month) => !HasIndustryCampaign ? 0 :
        Industry.EcoOrderFlows.Where(x => x.Month == month && x.Kind == kind).Sum(x => x.Gap);

    internal (int Active, decimal Delivered) EcoOrderActivity(string company, EmpireKind kind, int month)
    {
        if (!HasIndustryCampaign || string.IsNullOrEmpty(company)) return default;
        int active = company == RivalPlayer
            ? OutsourceTaskPool.Count(t => t.Accepted && t.Remaining > 0 && t.F17Client != null && EcoDeliveryKind(t) == kind)
            : kind == EmpireKind.Games ? F17VendorBookings(company) - Industry.EcoProductOrders.Count(x => x.Order.F17Vendor == company)
            : Industry.EcoProductOrders.Count(x => x.Kind == kind && x.Order.F17Vendor == company && x.Order.B07AwaitingDelivery);
        return (active, Industry.EcoOrderFlows.Where(x => x.Month == month && x.Company == company && x.Kind == kind).Sum(x => x.Delivered));
    }

    private EmpireKind EcoDeliveryKind(OutsourceTask task) => task.F17Work < 0 && Industry.EcoProductJobs.TryGetValue(task.F17Work, out var job)
        ? job.Kind : EmpireKind.Games;

    private static EmpireKind? EcoProductKind(RivalProductKind kind) => kind switch
    {
        RivalProductKind.Software => EmpireKind.Software, RivalProductKind.Compiler => EmpireKind.Compiler,
        RivalProductKind.OperatingSystem => EmpireKind.OS, RivalProductKind.Chip => EmpireKind.Hardware,
        _ => null
    };

    private static (int Months, long Fee) EcoProductTerms(EmpireKind kind)
    {
        int months = F17CommissionDuration(kind is EmpireKind.OS or EmpireKind.Hardware ? CommissionService.ConsolePort : CommissionService.Art);
        return (months, ConsolePortServiceFee * months / F17CommissionDuration(CommissionService.ConsolePort));
    }

    private OsDevelopmentProject EcoOsWork(EcoProductJob job) => OsProjects.Projects.Find(o => o.CompanyId == job.CompanyId &&
        o.Id == job.Project && o.Status == OsProjectStatus.InDevelopment && o.RequiredPersonYears > o.CompletedPersonYears);

    private IndustryChipProject EcoDesignWork(EcoProductJob job) => HardwareDevelopment.Chips.Find(c => c.Id == job.Project &&
        c.Spec.OwnerId == RivalTechCompany(job.Buyer) && EcoDesignOpen(c) && c.ArchitectureWork < c.ArchitecturePersonYears);

    private static bool EcoDesignOpen(IndustryChipProject c) => c.TapeoutDueMonth == null && c.PublishedMonth == null &&
        c.ValidationDueMonth == null && !c.TapeoutPassed && c.ProductionStartMonth == null && c.MaskSpent == 0;

    private static double EcoDesignCredit(double remainingYears, int months) =>
        Math.Min(months / 12d, Math.Max(0, remainingYears / 2));

    private RivalProductResearchProject EcoProductTarget(EcoProductJob job) => _rivalProductResearch.Active.FirstOrDefault(p =>
        p.CompanyId == job.CompanyId && p.Id == job.Project && p.StartedMonth == job.Started &&
        EcoProductKind(p.Kind) == job.Kind && (job.Kind != EmpireKind.OS || EcoOsWork(job) != null) &&
        (job.Kind != EmpireKind.Hardware || EcoDesignWork(job) != null));

    private AIStudio EcoProductBuyer(OutsourceTask task)
    {
        if (!HasIndustryCampaign || !Industry.EcoProductJobs.TryGetValue(task.F17Work, out var job) || job.Signed ||
            job.Buyer != task.F17Client || !F17IndependentCompany(job.Buyer) || EcoProductTarget(job) == null) return null;
        var buyer = RivalStudio(job.Buyer);
        return CompetitorAI.IndustryStudioId(buyer) == job.CompanyId ? buyer : null;
    }

    private bool EcoDeliverProduct(long work, string buyer)
    {
        if (!Industry.EcoProductJobs.TryGetValue(work, out var job) || job.Buyer != buyer || !job.Signed || job.Delivered ||
            EcoProductTarget(job) is not { } project) return false;
        int months = EcoProductTerms(job.Kind).Months;
        if (job.Kind == EmpireKind.OS)
        {
            var os = EcoOsWork(job);
            os.CompletedPersonYears += EcoDesignCredit(os.RequiredPersonYears - os.CompletedPersonYears, months);
            project.CompletedPersonMonths = Math.Min(project.RequiredPersonMonths, (decimal)os.CompletedPersonYears * 12m);
        }
        else if (job.Kind == EmpireKind.Hardware)
        {
            // Only architecture work. The original design team must finish before masks or wafers can be ordered.
            var chip = EcoDesignWork(job);
            chip.ArchitectureWork += EcoDesignCredit(chip.ArchitecturePersonYears - chip.ArchitectureWork, months);
            project.CompletedPersonMonths = Math.Min(project.RequiredPersonMonths, (decimal)(chip.DesignPersonYears - chip.RemainingPersonYears) * 12m);
        }
        else if (project.Software is { } plan)
        {
            // Supply testing and defect repair. The product team retains ownership of release and pricing.
            plan.Defects = Math.Max(0, plan.Defects - FixF17Balance.Value.NamedWorkReviewGain);
            plan.Progress = Math.Min(100, plan.Progress + 100d * months / (double)project.RequiredPersonMonths);
            project.CompletedPersonMonths = project.RequiredPersonMonths * (decimal)(plan.Progress / 100);
        }
        else project.CompletedPersonMonths = Math.Min(project.RequiredPersonMonths,
            project.CompletedPersonMonths + months);
        job.Delivered = true;
        return true;
    }

    private void EcoOfferProductOrders()
    {
        if (Industry.EcoOfferMonth >= GameMonth) return;
        Industry.EcoOfferMonth = GameMonth;
        Industry.EcoOrderFlows.RemoveAll(x => x.Month <= StudioPostingMonth - 24);
        var jobs = Industry.EcoProductJobs;
        foreach (var (work, job) in jobs.ToArray())
        {
            if (job.Signed)
            {
                if (!Industry.EcoProductOrders.Any(x => x.Work == work) && !OutsourceTaskPool.Any(t => t.F17Work == work && t.Accepted) &&
                    (!job.Delivered || EcoProductTarget(job) == null)) jobs.Remove(work);
                continue;
            }
            // A human has one close to bid. A rotated board entry must not erase underlying demand.
            OutsourceTaskPool.RemoveAll(t => !t.Accepted && t.F17Work == work);
            if (EcoProductTarget(job) != null && F17IndependentCompany(job.Buyer) && RivalStudio(job.Buyer) is { } buyer &&
                CompetitorAI.IndustryStudioId(buyer) == job.CompanyId)
            {
                if (EcoMatchProduct(work, job, buyer)) continue;
                if (F17BuyerCanFund(buyer, EcoProductTerms(job.Kind).Fee)) EcoRecordOrder(buyer.Name, job.Kind, 0, 0, gap: 1);
            }
            jobs.Remove(work);
        }
        var buyers = _competitor.OperatingStudios.ToLookup(s => CompetitorAI.IndustryStudioId(s), StringComparer.Ordinal);
        var offered = new HashSet<EmpireKind>();
        foreach (var p in _rivalProductResearch.Active.OrderBy(p => p.StartedMonth).ThenBy(p => p.CompanyId, StringComparer.Ordinal).ThenBy(p => p.Id, StringComparer.Ordinal))
        {
            if (EcoProductKind(p.Kind) is not { } kind) continue;
            var (duration, price) = EcoProductTerms(kind);
            if (offered.Contains(kind) || p.RequiredPersonMonths - p.CompletedPersonMonths < duration || p.Software?.Progress >= 90 ||
                jobs.Values.Any(j => j.CompanyId == p.CompanyId && j.Project == p.Id && j.Started == p.StartedMonth && j.Kind == kind)) continue;
            var buyer = buyers[p.CompanyId].FirstOrDefault();
            if (buyer == null || !F17IndependentCompany(buyer.Name)) { EcoOrderTrace(kind, "buyerUnavailable", buyer?.Name); continue; }
            var candidate = new EcoProductJob(buyer.Name, p.CompanyId, kind, p.Id, p.StartedMonth, GameMonth);
            if (EcoProductTarget(candidate) == null) continue;
            EcoOrderTrace(kind, "source", buyer.Name);
            if (!F17BuyerCanFund(buyer, price))
            {
                var bid = EcoProductBid(candidate, buyer);
                if (bid == null) { EcoOrderTrace(kind, "noVendor", buyer.Name); continue; }
                if (bid.Fee > price) { EcoOrderTrace(kind, "quoteRejected", buyer.Name); continue; }
                if (!F17BuyerCanFund(buyer, bid.Fee)) { EcoOrderTrace(kind, "fundsRejected", buyer.Name); continue; }
                price = bid.Fee;
            }
            string title = kind == EmpireKind.OS ? EcoOsWork(candidate).Name : kind == EmpireKind.Hardware ?
                EcoDesignWork(candidate).Spec.Name : p.Software?.Name ?? p.Id;
            long work = checked(--Industry.EcoOrderSequence);
            jobs.Add(work, candidate);
            EcoOrderTrace(kind, "issued", buyer.Name);
            offered.Add(kind);
            if (!CommissionMarketOpen) continue;
            F17PublishNamedOutsource(new() {
                Name = Loc.Tr("outsource.func_dev"), Description = title,
                F17Title = title, F17Client = buyer.Name, F17Work = work, F17OfferMonth = GameMonth,
                Reward = price, Duration = duration, Remaining = duration, RequiredSkill = SkillType.Program,
                RequiredLevel = FixF17Balance.Value.NamedWorkSkill, Difficulty = FixF17Balance.Value.NamedWorkDifficulty
            });
        }
#if DEBUG
        foreach (var sector in new[] { EmpireKind.OS, EmpireKind.Hardware, EmpireKind.Software, EmpireKind.Compiler })
            if (!offered.Contains(sector) && (_ecoTraceMonth != GameMonth || !_ecoOrderTrace.Keys.Any(k => k.StartsWith($"{sector}.source.", StringComparison.Ordinal))))
                EcoOrderTrace(sector, "noDemand");
#endif
    }

    // One contract produces one person-month per assigned close. Payroll already includes regional insurance and rent.
    internal decimal EcoVendorWorkCost(AIStudio studio, int months) => studio is { EmployeeCount: > 0 } && months > 0
        ? Math.Max(0, (decimal)studio.MonthlyStaffCost) * months / studio.EmployeeCount : 0;

    private long EcoVendorAsk(AIStudio studio, int months)
    {
        int spare = F17VendorCapacity(studio) - F17VendorBookings(studio.Name);
        if (spare <= 0 || months <= 0) return 0;
        decimal cost = EcoVendorWorkCost(studio, months);
        decimal price = Math.Ceiling(cost * (1 + (decimal)FixF17Balance.Value.VendorLoadPremium / spare));
        return price > 0 && price <= long.MaxValue ? (long)price : 0;
    }

    internal bool EcoVendorAccepts(AIStudio studio, long serviceFee, int months) => studio != null &&
        EcoGameStartupCanSpareServiceSeat(studio) && EcoVendorAsk(studio, months) is var ask && ask > 0 && ask <= serviceFee;

    private CommissionOrder EcoProductBid(EcoProductJob job, AIStudio buyer)
    {
        int duration = EcoProductTerms(job.Kind).Months;
        int due = GameMonth + duration;
        return F17CommissionVendors(CommissionService.ConsolePort).Where(v => v.Name != buyer.Name)
            .Where(v => EcoProductVendorQualified(job, v))
            .Select(v => (Vendor: v, Price: EcoVendorAsk(v, duration)))
            .Where(b => b.Price > 0).OrderBy(b => b.Price)
            .Select(b => new CommissionOrder(CommissionService.ConsolePort, b.Price, GameMonth, due, due)
            { F17Vendor = b.Vendor.Name, F17Escrow = b.Price }).FirstOrDefault();
    }

    private bool EcoProductVendorQualified(EcoProductJob job, AIStudio vendor) => job.Kind != EmpireKind.Hardware ||
        PopulationCompany(vendor.Name) is { } company && EcoServiceStaff(vendor, company, EmpireKind.Hardware) > 0;

    private CommissionOrder EcoLimitedProductBid(EcoProductJob job, AIStudio buyer, long budget, VentureDepth depth)
    {
        int duration = EcoProductTerms(job.Kind).Months;
        int due = GameMonth + duration;
        var vendors = _competitor.OperatingStudios.Where(v => EcoCanSupplyServices(v, CommissionService.ConsolePort) &&
            EcoProductVendorQualified(job, v)).ToArray();
        AIStudio bestVendor = null;
        long bestPrice = 0;
        foreach (var vendor in EcoLimitedVendors(buyer, vendors, 1702))
        {
            long price = EcoVendorAsk(vendor, duration);
            if (price <= 0 || price > budget || !F17BuyerCanFund(buyer, price)) continue;
            if (bestVendor != null && price >= bestPrice) continue;
            bestVendor = vendor;
            bestPrice = price;
            if (depth == VentureDepth.Light) break;
        }
        return bestVendor == null ? null : new CommissionOrder(CommissionService.ConsolePort, bestPrice, GameMonth, due, due)
            { F17Vendor = bestVendor.Name, F17Escrow = bestPrice };
    }

    private bool EcoMatchProduct(long work, EcoProductJob job, AIStudio buyer)
    {
        var depth = VentureDetail(buyer);
        long budget = EcoProductTerms(job.Kind).Fee;
        var order = depth == VentureDepth.Full ? EcoProductBid(job, buyer) : EcoLimitedProductBid(job, buyer, budget, depth);
        return EcoSignProduct(work, job, buyer, order, budget, depth);
    }

    private bool EcoSignProduct(long work, EcoProductJob job, AIStudio buyer, CommissionOrder order, long budget, VentureDepth depth)
    {
        if (order == null) { EcoOrderTrace(job.Kind, "noVendor", buyer.Name); return false; }
        if (job.Signed || job.Buyer != buyer.Name || Industry.EcoProductJobs.GetValueOrDefault(work) != job ||
            !F17IndependentCompany(buyer.Name) || CompetitorAI.IndustryStudioId(buyer) != job.CompanyId || EcoProductTarget(job) == null)
        { EcoOrderTrace(job.Kind, "targetUnavailable", buyer.Name); return false; }
        if (order.Fee > budget) { EcoOrderTrace(job.Kind, "quoteRejected", buyer.Name); return false; }
        if (!F17BuyerCanFund(buyer, order.Fee)) { EcoOrderTrace(job.Kind, "fundsRejected", buyer.Name); return false; }
        var vendor = RivalStudio(order.F17Vendor);
        if ((depth == VentureDepth.Full ? order != EcoProductBid(job, buyer) :
                vendor == null || !EcoCanSupplyServices(vendor, CommissionService.ConsolePort) || !EcoProductVendorQualified(job, vendor)) ||
            !EcoVendorAccepts(vendor, order.F17Escrow, order.Due - GameMonth))
        { EcoOrderTrace(job.Kind, "quoteChanged", buyer.Name); return false; }
        buyer.PostCash(-order.F17Escrow, StudioCashKind.Contract, "commission/product/" + work, exact: -order.F17Escrow);
        Industry.EcoProductOrders.Add(new(work, buyer.Name, job.Kind, order));
        job.Signed = true;
        EcoOrderTrace(job.Kind, "signed", buyer.Name);
        return true;
    }

    private void EcoSettleProductOrders(HashSet<CommissionOrder> assignments)
    {
        foreach (var item in Industry.EcoProductOrders)
        {
            var order = item.Order;
            if (!order.B07AwaitingDelivery) continue;
            bool active = F17IndependentCompany(item.Buyer) && Industry.EcoProductJobs.TryGetValue(item.Work, out var job) && EcoProductTarget(job) != null;
            if (active && F17AdvanceCommission(order, assignments.Contains(order)) && EcoDeliverProduct(item.Work, item.Buyer))
                F17PayCommission(order, item.Buyer, "product/" + item.Work, item.Kind);
            else if (!active || F17CommissionExpired(order))
            {
                EcoRefundBuyer(item.Buyer, order.F17Escrow, "commission/refund/product/" + item.Work);
                EcoOrderTrace(item.Kind, active ? "refundExpired" : "refundTarget", item.Buyer);
                EcoRecordOrder(order.F17Vendor, item.Kind, 0, 0, order.F17Escrow);
                order.F17Escrow = 0;
                order.F17Failed = true;
            }
        }
        Industry.EcoProductOrders.RemoveAll(x => !x.Order.B07AwaitingDelivery);
    }

    internal void EcoRefundBuyer(string buyer, long amount, string source)
    {
        if (amount <= 0) return;
        if (RivalStudio(buyer) is { } studio) studio.PostCash(amount, StudioCashKind.Contract, source, exact: amount);
        else F17CreditStudioParty(buyer, amount, StudioCashKind.Contract, source);
    }
}
