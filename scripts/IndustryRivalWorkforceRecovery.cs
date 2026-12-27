using System;
using System.Collections.Generic;
using System.Linq;
using WorldEconomy;

public partial class GameManager
{
    private readonly record struct WorkforceOpportunity(int Months, decimal Contribution, decimal WorkingCapital);

    private bool WorkforceEmployer(AIStudio studio) => HasIndustryCampaign && studio is { IsOperating: true, IsAcquired: false } &&
        !ControlsCorporateStudio(studio) && PopulationCompany(studio.Name) is { InRestructuring: false } c &&
        !CourtFrozen(c.Id) && GetCompanyFinance(c.Id)?.Frozen != true && studio.SeniorPayrollDue == 0;

    // Only firm-specific demand/net proceeds, never aggregate buying power as a sales promise.
    private WorkforceOpportunity? ReadWorkforceOpportunity(AIStudio studio, TalentMarketDomain domain, bool retaining)
    {
        if (!WorkforceEmployer(studio)) return null;
        if (domain == TalentMarketDomain.Games && PopulationPublishesGames(studio.Name)) {
            var orders = Industry.OriginalProductOrders;
            if (orders == null) return null;
            foreach (var order in orders.Where(o => o.Closed == null && o.Contractor == studio.Name && o.Producer != studio.Name &&
                o.Agreement != OriginalProductAgreement.CoProduction && o.DeveloperProgress < o.DeveloperWork && o.TargetMonth > GameMonth)
                .OrderBy(o => o.TargetMonth).ThenBy(o => o.Id, StringComparer.Ordinal)) {
                int contractMonths = Math.Max(3, order.TargetMonth - GameMonth);
                double monthsToDeadline = order.TargetMonth - GameMonth;
                double currentWork = OriginalMonthlyWork(order, studio.Name, orders);
                double changedWork = WorkforceContractCapacity(studio, order, orders, retaining ? -1 : 1);
                double required = (order.DeveloperWork - order.DeveloperProgress) / monthsToDeadline;
                if (!OriginalProductionEligible(order) || !OriginalCanShip(order) ||
                    !WorkforceCrossesDeliveryThreshold(required, currentWork, changedWork, retaining)) continue;
                int stage = Math.Clamp(order.Milestones, 0, 3);
                double pendingCost = order.DeveloperCost - Math.Floor(order.DeveloperCost * stage / 3);
                double pendingGross = order.SponsorCost - Math.Floor(order.SponsorCost * stage / 3);
                if (!double.IsFinite(pendingGross + pendingCost) || pendingGross <= pendingCost || pendingCost < 0 ||
                    OriginalPartyCash(order.Producer) < pendingGross) continue;
                return new(contractMonths, (decimal)(pendingGross - pendingCost), (decimal)pendingCost);
            }
            return null;
        }
        if (domain != TalentMarketDomain.Hardware || FindRivalFirm(studio.Name) is not {} firm || !PopulationDeviceMaker(firm) ||
            IndustryRivalFactoryAvailability(firm) <= 0 || firm.Manufacturing is not {} book ||
            MarketPeriodAt(GameMonth) is not {} era || book.Models.Find(m => m.Id == firm.ModelQuarter + 1 && !m.Retired && !m.Runout) is not {} model)
            return null;
        var monthsClosed = book.RecentRetail.OrderByDescending(m => m.Month).Take(2).ToArray();
        if (monthsClosed.Length != 2 || monthsClosed[0].Month < GameMonth - 1 || monthsClosed[0].Month > GameMonth ||
            monthsClosed[1].Month != monthsClosed[0].Month - 1) return null;
        var sales = monthsClosed.Select(m => m.Products.Find(p => p.Model == model.Id)).ToArray();
        if (sales.Any(s => s == null)) return null;

        // Reuse the actual department allocation: never promise another worker's output if
        // the next total seat would be assigned elsewhere or is constrained by wafers.
        var company = PopulationCompany(studio.Name);
        int index = company.Divisions.FindIndex(d => d.Kind == EmpireKind.Hardware);
        if (index < 0) return null;
        var unit = company.Divisions[index];
        if (studio.EmployeeCount == int.MaxValue || retaining && studio.EmployeeCount == 0) return null;
        double perWorker = era.Rules.RivalMonthlyUnitsPerWorker;
        double quota = PopulationExplorationQuota(studio, unit);
        int HardwareStaff(int headcount)
        {
            int assigned = 0;
            foreach (var holding in firm.EmpireHoldings) {
                int count = Math.Min(headcount, holding.RetainedStaff);
                if (holding.Kind == EmpireKind.Hardware) assigned += count;
                headcount -= count;
            }
            return assigned + PopulationUnitStaff(company, headcount, index);
        }
        var lease = ReadCompetitorFactoryLeaseAllocation(firm);
        int netLease = lease.Incoming - lease.Outgoing;
        int current = ReadCompetitorProductionCapacity(firm, studio, netLease);
        double changedStaffSlots = EmpireExploration.SplitStaff(HardwareStaff(studio.EmployeeCount + (retaining ? -1 : 1)), quota).Delivery * perWorker;
        int changed = ReadCompetitorProductionCapacity(firm, studio, netLease, staffedSlots: changedStaffSlots);
        int lead = IndustryHardwareDesign.LeadMonths(model.Blueprint.Bid);
        int months = Math.Max(3, Math.Max(CompetitorConfig.Value.RecoveryMonths, lead));
        if (WorkforceHardwareStockCredit(firm, model, monthsClosed[0].Month, sales[0], (long)GameMonth + lead) is not long credit)
            return null;
        double units = WorkforceMarginalDeliveries(sales[0], sales[1], credit,
            retaining ? current : changed, retaining ? changed : current);
        double cost = firm.LastUnitCost, price = CurrentCompetitorShelfPrice(firm);
        if (units < 1 || cost <= 0 || price <= cost || !double.IsFinite(units * (price + cost))) return null;
        // Only one evidenced month of contribution is underwritten; no speculative extrapolation.
        return new(months, (decimal)(Math.Floor(units) * (price - cost)), (decimal)(Math.Floor(units) * cost));
    }

    private double WorkforceContractCapacity(AIStudio studio, OriginalProductOrder order, List<OriginalProductOrder> orders, int delta)
    {
        int headcount = studio.EmployeeCount + delta;
        if (headcount <= 0) return 0;
        // A hire books the necessary office at settlement; retention does not buy new space.
        long seats = studio.OfficeSeats ?? headcount;
        if (delta > 0 && seats < headcount) {
            var bookings = new List<StudioOfficeOrder>();
            QuoteStudioHiringOffices(studio, 1, bookings);
            seats += bookings.Sum(q => (q.Full?.Seats ?? 0L) + (q.Tail?.Seats ?? 0L));
        }
        int prior = orders.TakeWhile(o => o.Id != order.Id).Count(o => o.Closed == null &&
            (o.Producer == studio.Name && o.SponsorProgress < o.SponsorWork || o.Contractor == studio.Name && o.DeveloperProgress < o.DeveloperWork));
        int titles = _competitor.UpcomingReleases.Count(t => t.studio == studio);
        double reserved = ReservedResearchCollaboration(PatentParty(studio.Name));
        return WorkforceClampedContractWork(Math.Min(headcount, seats), titles + prior, reserved, F16Development.Value.ProductTeam);
    }

    private static double WorkforceClampedContractWork(double seats, int earlierTeams, double reserved, int teamSize) =>
        Math.Clamp(seats - earlierTeams * (double)teamSize - reserved, 0, teamSize);

    private static bool WorkforceCrossesDeliveryThreshold(double required, double current, double changed, bool retaining) =>
        retaining ? changed < required && required <= current : current < required && required <= changed;

    private long? WorkforceHardwareStockCredit(IndustryRivalFirm firm, IndustryHardwareProduct model, int retailMonth,
        CompetitorRetailReceipt retail, long deliveryMonth)
    {
        var book = firm.Manufacturing;
        var timely = model.InTransit.Where(lot => lot.DueMonth <= deliveryMonth).ToArray();
        var shelves = book.Dealers.Shelves.Where(lot => lot.Device == model.Id && lot.Units > 0).ToArray();
        if (model.Inventory == 0 && shelves.Length == 0 && timely.Length == 0) return 0;
        if (model.F13Service.Incident != null || !FixF21HardwareOrigin.ValidStock(model) ||
            model.Inventory > 0 && model.StockOrigins == null || Industry.Economy is not {} ledger) return null;

        // Regions on RecentRetail are fills. Only the original SKU vouchers expose unfilled regional orders.
        string actor = IndustryReplay.StudioKey(firm.Name), sku = RivalRegionalModel(firm, model);
        IEnumerable<Voucher> vouchers = ledger.Published is { } closed && closed.Next.Closed == retailMonth
            ? closed.Applied : ledger.Pending;
        var regional = new Dictionary<string, long>(StringComparer.Ordinal);
        long orders = 0, filled = 0;
        foreach (var row in vouchers) {
            if (row.Id.Close != retailMonth || row.Id.Actor != actor || row.Id.Business != "sale" || row.Id.Document != sku ||
                row.Entry is not Sale { Intermediate: false } sale || sale.Product != EconomyProduct(model.Blueprint)) continue;
            orders += sale.Orders;
            filled += sale.Units;
            if (sale.Orders > sale.Units) {
                string region = row.Area.ToString();
                regional[region] = regional.GetValueOrDefault(region) + sale.Orders - sale.Units;
            }
        }
        if (orders != (long)retail.Orders - retail.CutOrders || filled != (long)retail.Units - retail.CutUnits) return null;

        var stock = new Dictionary<string, long>(StringComparer.Ordinal);
        bool Add(string region, int units)
        {
            if (region == null || !FixF21HardwareOrigin.ValidRegion(region)) return false;
            stock[region] = stock.GetValueOrDefault(region) + units;
            return true;
        }
        if (model.StockOrigins != null)
            foreach (var lot in model.StockOrigins)
                if (!Add(lot.ClearedRegion, lot.Units)) return null;
        foreach (var shelf in shelves)
            if (!Add(shelf.Region, shelf.Units)) return null;
        foreach (var lot in timely)
            if (!lot.ValidFoundryPurchase(GameMonth) || !lot.OwnLine && lot.FoundryPurchase == null ||
                !Add(lot.ClearedRegion, lot.Units)) return null;

        string owner = RivalTechCompany(firm.Name);
        long credit = 0;
        foreach (var (region, units) in stock) {
            if (!regional.TryGetValue(region, out long unfilled)) return null;
            if (!QuoteHardwareSafety(firm.Name, model, region, book.Models).Approved ||
                DealerShipmentPreload(model, sku, owner, region) != null || !HardwareFallbackSystem(model, owner).HasValue) return null;
            credit += Math.Min(units, unfilled);
        }
        return credit;
    }

    private static double WorkforceMarginalDeliveries(CompetitorRetailReceipt latest, CompetitorRetailReceipt previous,
        long stockCredit, int high, int low)
    {
        static double Orders(CompetitorRetailReceipt row) => (double)row.Orders - row.CutOrders;
        static bool Short(CompetitorRetailReceipt row) => Orders(row) > (double)row.Units - row.CutUnits;
        if (high <= low || !Short(latest) || !Short(previous)) return 0;
        // Both staffing scenarios use the same evidenced demand and one-period stock credit.
        double demand = Math.Max(0, Math.Min(Orders(latest), Orders(previous)) - stockCredit);
        return Math.Min(high, demand) - Math.Min(low, demand);
    }

    private decimal? WorkforceRequiredCash(AIStudio studio, WorkforceOpportunity offer, TalentMarketDomain domain, int salary,
        int unpaidFees, int previousSalary = 0, StudioEmployment existing = null)
    {
        if (salary <= previousSalary || !WorkforceEmployer(studio)) return null;
        var department = existing?.Department ?? ContractDepartment(domain);
        string region = existing?.Region ?? StudioOfficeRegion(studio) ?? HomeRegion;
        float pay = studio.QuotedSalary(salary, department);
        float old = previousSalary == 0 ? 0 : studio.QuotedSalary(previousSalary, department);
        decimal additional = (decimal)(double)pay - (decimal)(double)old +
            (decimal)F19SocialInsurance(pay, region, GameMonth) - (decimal)F19SocialInsurance(old, region, GameMonth);
        var office = previousSalary == 0 ? QuoteStudioHiringOffices(studio, 1) : default;
        decimal upfront = unpaidFees + (decimal)office.MoveCost;
        decimal increment = upfront + offer.Months * (additional + office.Rent);
        // Existing commitments cannot finance a new role. At least the actual cash cover is required;
        // expected revenue is only a return test, never cash in the wallet.
        decimal operating = (decimal)(double)studio.MonthlyStaffCost * offer.Months +
            (decimal)(double)studio.SeniorPayrollDue + RivalResearchDebtDue(studio);
        var desk = Industry.Competitors.Firms.Find(f => f.Name == studio.Name);
        string company = CompetitorAI.IndustryStudioId(studio);
        decimal committed = (decimal)Outstanding(desk?.Project) + _rivalProductResearch.Active.Where(p => p.CompanyId == company)
            .Sum(p => RemainingRivalResearchBudget(studio, p));
        return additional >= 0 && offer.Contribution >= increment
            ? operating + committed + offer.WorkingCapital + increment : null;
    }

    private bool WorkforceBudget(AIStudio studio, WorkforceOpportunity offer, TalentMarketDomain domain, int salary,
        int unpaidFees, int previousSalary = 0, StudioEmployment existing = null) =>
        WorkforceRequiredCash(studio, offer, domain, salary, unpaidFees, previousSalary, existing) is decimal required &&
            studio.Wallet.Available >= required;

    private bool CanSettleRivalRecoveryHire(AIStudio studio, TalentMarketDomain domain, int salary) =>
        ReadWorkforceOpportunity(studio, domain, false) is {} opportunity && WorkforceBudget(studio, opportunity, domain, salary, 0);

    private bool TryRecoverRivalWorkforce(AIStudio studio, int month, ISet<(string, TalentMarketDomain)> planned,
        Func<TalentVacancy, TalentApplicant, int, int, Func<int, bool>, TalentOffer> submit = null)
    {
        if (!WorkforceEmployer(studio) || Recruitment.Pending.Any(p => p.Company == studio.Name) ||
            Recruitment.Jobs.Any(j => j.Company == studio.Name && j.Automatic && month - j.Month <= TalentMarket.OfferMonths)) return false;
        foreach (var domain in new[] { TalentMarketDomain.Games, TalentMarketDomain.Hardware }) {
            if (ReadWorkforceOpportunity(studio, domain, false) is not {} opportunity) continue;
            var area = StudioOfficeRegion(studio) ?? HomeRegion;
            // No posting, payment or roster change occurs until this search returns.
            var attractionByWage = new Dictionary<int,int>();
            var rejectedSalaries = new HashSet<int>();
            double wageIndex = CurrentRegionalWageIndex(area);
            var candidates = Recruitment.ApplicantsInDomain(domain).Where(p => p.Arrival <= month &&
                Recruitment.CanJoin(p, studio.Name, domain, month)).OrderBy(p => CareerMobility.RelocationPremium(p.Region, area, p.Rank))
                .ThenByDescending(p => p.Ability).ThenBy(p => p.Id);
            foreach (var person in candidates) {
                // A funded, verifiable payroll offer is safer than an unfunded vacancy. This
                // adds at most 20 points to this job, never to reputation or to other offers.
                int market = MarketWageAtIndex(person, wageIndex);
                if (!attractionByWage.TryGetValue(market, out int attraction))
                    attractionByWage[market] = attraction = Math.Min(100, MarketAttraction(domain, market, studio) + 20);
#if DEBUG
                if (VerifyRecoveryQuotes && (market != MarketWage(person, area) || attraction != Math.Min(100, MarketAttraction(domain, market, studio) + 20)))
                    throw new InvalidOperationException("Recovery wage mismatch");
#endif
                if (attraction < 30 + 10 * (person.Rank / 3)) continue;
                // No permanent schema change: Automatic is reserved for managed recovery offers on AI jobs.
                var preview = new TalentVacancy(0, studio.Name, domain, person.Rank, person.Rank, 1, int.MaxValue,
                    attraction, month - TalentMarket.OfferMonths, false, true, true);
                int salary = Recruitment.QuoteOffer(preview, person, market);
                if (salary <= 0) continue;
                if (rejectedSalaries.Contains(salary)) {
#if DEBUG
                    if (VerifyRecoveryQuotes && WorkforceBudget(studio, opportunity, domain, salary, TalentMarket.PostingFee + TalentMarket.OfferFee))
                        throw new InvalidOperationException("Recovery budget mismatch");
                    _recoverySkipped++;
#endif
                    continue;
                }
#if DEBUG
                _recoveryChecks++;
#endif
                if (!WorkforceBudget(studio, opportunity, domain, salary, TalentMarket.PostingFee + TalentMarket.OfferFee)) {
                    rejectedSalaries.Add(salary);
                    continue;
                }
                // Stage the service charges locally. Neither the posting nor a failed offer
                // may debit the wallet unless a ready offer has actually been submitted.
                int due = 0;
                bool Stage(int fee) {
                    if (fee < 0 || studio.Wallet.Available < (decimal)due + fee) return false;
                    due += fee;
                    return true;
                }
                var job = Recruitment.Post(studio.Name, domain, person.Rank, person.Rank, 1, salary, attraction,
                    preview.Month, Stage, temporary: true, automatic: true);
                if (job == null) return false;
                var bid = submit == null
                    ? Recruitment.Offer(job.Id, person.Id, salary, market, month, Stage, CurrentRegionalWageIndex(area))
                    : submit(job, person, salary, market, Stage);
                if (bid?.State != TalentOfferState.Ready || due != TalentMarket.PostingFee + TalentMarket.OfferFee ||
                    !PayRivalMarketFee(studio, due)) {
                    Recruitment.CancelJob(job.Id, studio.Name);
                    return false;
                }
#if DEBUG
                EcoRecruitQuote?.Invoke(studio, job.Id, person.Id);
#endif
                RecordCompetitorRecruitment(studio.Name, domain.ToString(), 1);
                planned.Add((studio.Name, domain));
                return true;
            }
        }
        return false;
    }

    private bool TryFundRivalRetention(AIStudio studio, TalentApplicant staff, int market)
    {
        if (market <= staff.Salary || staff.Contract == null || F19Work(staff).Course != null ||
            ReadWorkforceOpportunity(studio, staff.Domain, true) is not {} opportunity || studio.Payroll?.Contracts is not {} contracts) return false;
        int index = contracts.FindIndex(c => c.Source == staff.Contract && c.Count == 1 && c.Salary == staff.Salary);
        if (index < 0) return false;
        var contract = contracts[index];
        if (!WorkforceBudget(studio, opportunity, staff.Domain, market, 0, staff.Salary, contract)) return false;
        if (!Recruitment.UpdateIncumbent(studio.Name, staff with { Salary = market, ReviewSince = -1,
            RaiseProtectedUntil = GameMonth + StaffPolicy.Current.RaiseProtectionMonths })) return false;
        contracts[index] = contract with { Salary = market };
        Recruitment.RecordWage(staff.Domain, staff.Rank, GameMonth, market, CurrentRegionalWageIndex(StudioOfficeRegion(studio) ?? HomeRegion));
        return true;
    }
}
