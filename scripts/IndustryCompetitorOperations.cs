using System;
using System.Collections.Generic;
using System.Linq;

public sealed record CompetitorOperatingClose(int Quarter, double WorkingCapital, double Change);

public sealed partial class IndustryRivalFirm
{
    public CompetitorOperatingClose OperatingClose { get; set; }
}

internal static class IndustryCompetitorOperations
{
    internal static void CloseManufacturing(IndustryRivalFirm firm)
    {
        var book = firm.Manufacturing;
        if (book == null || book.Quarter < 0 || firm.OperatingClose?.Quarter == book.Quarter) return;
        // Dealer deliveries already have an invoice. Including dealer shelves as stock here
        // would recognize the same units twice. A receipt only converts an existing asset.
        double capital = book.Models.Sum(p => p.InventoryValue + p.InTransit.Sum(l => l.Cost) + p.BinBook.TotalInventoryValue) +
            book.Dealers.Invoices.Sum(i => i.Amount) - book.PenaltyDue - book.Dealers.ProtectionDue - book.Dealers.MarkdownDue - book.Warehouse.Due;
        var previous = firm.OperatingClose;
        double change = previous?.Quarter == book.Quarter - 1 ? capital - previous.WorkingCapital : 0;
        firm.OperatingClose = new(book.Quarter,capital,change);
    }

    internal static double HardwareContribution(IndustryRivalFirm firm, int quarter)
    {
        if (firm.Manufacturing is {} book) {
            if (book.Quarter != quarter) return 0;
            return book.ClosedCash + (firm.OperatingClose is {} close && close.Quarter == quarter ? close.Change : 0);
        }
        return firm.EntrantRetailMonth >= 0 && firm.EntrantRetailMonth / 3 == quarter ? firm.RetailMargin : 0;
    }

    internal static void ReviewQuarter(AIStudio studio, double hardwareMargin, double reserve, int recoveryMonths,
        double retentionBudget = 0, EmpireLegalRules.Policy? layoffPolicy = null, Func<int, long, int> retainGameTeam = null)
    {
        int staff = studio.EmployeeCount;
        if (staff <= 1) return;
        double payroll = studio.MonthlyStaffCost;
        double expenses = Math.Max(0, studio.LastQuarterExpense - 3 * payroll);
        double receipts = (hardwareMargin + studio.LastQuarterRevenue - expenses) / 3;
        double burn = payroll - receipts;
        // Reserve outstanding wages and exact rent before quoting a paid reduction.
        decimal afterRent = studio.Wallet.Available - (studio.Payroll?.RentBalance ?? 0);
        double wagesDue = studio.Payroll?.WagesDue ?? 0;
        if (afterRent < 0 || wagesDue >= (double)decimal.MaxValue) return;
        decimal availableForSeverance = afterRent - (decimal)wagesDue;
        if (availableForSeverance < 0) return;
        double cash = (double)availableForSeverance;
        if (cash >= payroll && (burn <= 0 || cash >= reserve + burn * recoveryMonths)) return;
        double funded = Math.Clamp(retentionBudget, 0, Math.Max(0, cash-reserve));
        double wageBudget = Math.Min(cash, receipts + funded / Math.Max(1,recoveryMonths)) - studio.OfficeRent;
        int affordable = 1, upper = staff;
        while (affordable < upper) {
            int keep = affordable + (int)(((long)upper - affordable + 1) / 2);
            if (studio.ContractWages(keep) <= wageBudget) affordable = keep;
            else upper = keep - 1;
        }
        int excess = staff - affordable;
        var terms = EmployeeStaffingCosts.OrdinarySeveranceTerms;
        long unitFee = EmployeeStaffingCosts.Severance(1, terms, layoffPolicy);
        int cuts = unitFee == 0 ? excess : (int)Math.Min(excess, decimal.Floor(availableForSeverance / unitFee));
        if (cuts == 0) return;
        if (retainGameTeam != null)
            cuts = staff - Math.Clamp(retainGameTeam(staff - cuts, unitFee), staff - cuts, staff);
        if (cuts == 0) return;
        long fee = cuts * unitFee;
        studio.PostCash(-fee, StudioCashKind.Payroll, "severance", exact: -fee);
        (studio.CashManager ?? Services.GameManager)?.ReleaseRivalLayoffs(studio, cuts);
        studio.EmployeeCount = staff - cuts;
    }
}

public partial class GameManager
{
    // Sell an existing tradable position only for the next payroll or an outstanding supplier bill.
    // The exchange moves real shares and posts cash; frozen and privately held positions cannot fund payroll.
    private void FundCompetitorPayroll(AIStudio studio, IndustryRivalFirm firm)
    {
        double due = studio.MonthlyStaffCost + studio.SeniorPayrollDue + CourtTradeDue(firm.Manufacturing);
        if (studio.Money < due && studio.Portfolio.Count > 0)
            _competitor.RealizeCourtSecurities(studio,due);
    }

    private double CompetitorQuarterlyFactoryExpense(IndustryRivalFirm firm) =>
        3 * firm.DivestedLines.Sum(line => line.RivalMonthlyCashCharge);

    // A paid lot is evidence for retaining staff until retail close. Its expected margin is a
    // forecast for staffing only. Neither the cash ledger nor the quarterly profit receives it.
    private double CompetitorPayrollMargin(IndustryRivalFirm firm, AIStudio studio)
    {
        double closed = IndustryCompetitorOperations.HardwareContribution(firm,RivalQuarter);
        if (firm.Manufacturing is not {} book || book.MarketMonth != GameMonth || book.RetailOrders <= 0 ||
            !PopulationDeviceMaker(firm) || studio.EmployeeCount <= 1) return closed;
        var model = book.Models.Find(p => p.Id == firm.ModelQuarter + 1);
        if (model == null || model.InTransit.Count == 0) return closed;
        int due = model.InTransit.Min(l => l.DueMonth);
        int months = Math.Max(1, due - GameMonth);
        double overhead = months * (CompetitorQuarterlyFactoryExpense(firm) / 3);
        if (studio.Money < months * studio.MonthlyStaffCost + CourtTradeDue(book) + overhead) return closed;
        int horizon = CompetitorConfig.Value.RecoveryMonths;
        int lastRetail = GameMonth + horizon;
        long flagshipStock = model.Inventory + book.Dealers.Shelves.Where(l => l.Device == model.Id).Sum(l => (long)l.Units);
        var latest = book.RecentRetail.LastOrDefault()?.Products.Find(p => p.Model == model.Id);
        double demand = Math.Max(0, (latest == null ? book.FlagshipOrders / 3d : latest.Orders - latest.CutOrders) - flagshipStock);
        double price = ShelfPrice(firm,model), contribution = 0;
        foreach (var lot in model.InTransit.Where(l => l.DueMonth <= lastRetail).OrderBy(l => l.DueMonth)) {
            if (demand <= 0) break;
            double units = Math.Min(demand,lot.Units);
            contribution += units * (price - lot.Cost / lot.Units);
            demand -= units;
        }
        // The staffing review uses a quarterly rate over its recovery period. Spread this single
        // order book and the costs of its paid lots across that period exactly once.
        return Math.Max(closed,Math.Min(0,closed) + contribution * 3 / horizon);
    }

    // Cash that can leave the business after funding the next retail close. Factory stock and
    // lots in transit have already been paid for. Only issued dealer invoices can offset a bill.
    private double CompetitorOperatingWallet(IndustryRivalFirm firm, AIStudio studio)
    {
        double wallet = CompetitorConfig.Value.Wallet(studio.Money, studio.EmployeeCount);
        return wallet <= 0 ? 0 : Math.Min(wallet, CompetitorCashAfterOperations(firm, studio));
    }

    internal double CompetitorInvestmentCash(AIStudio studio)
    {
        if (!HasIndustryCampaign || PopulationCompany(studio.Name) == null) return Math.Max(0,studio.Money);
        int months = _competitor.UpcomingReleases.Where(x => x.studio == studio).Select(x => x.monthsUntil).DefaultIfEmpty().Max();
        double committed = Outstanding(Industry.Competitors.Firms.Find(d => d.Name == studio.Name)?.Project);
        foreach (var order in Industry.CompetitorChannelOrders) {
            if (order.Company != studio.Name) continue;
            if (order.Signed == GameMonth) committed += order.Budget;
            else if (order.Signed == GameMonth - 1 && ExecutableChannelOrder(order,out _,out _,out double due)) committed += due;
        }
        return InvestmentCashAfterCommitments(studio,months,committed);
    }

    internal double ReadSecuritiesInvestmentCash(AIStudio studio,int payrollMonths,double committed) =>
        PopulationCompany(studio.Name) == null ? Math.Max(0,studio.Money) : InvestmentCashAfterCommitments(studio,payrollMonths,committed);

    private double InvestmentCashAfterCommitments(AIStudio studio,int payrollMonths,double committed)
    {
        double wallet = CompetitorConfig.Value.Wallet(studio.Money,studio.EmployeeCount);
        if (wallet <= 0) return 0;
        double available = CompetitorCashAfterOperations(FindRivalFirm(studio.Name),studio,payrollMonths);
        return Math.Max(0,Math.Min(wallet,available) - committed);
    }

    internal void ReadSecuritiesCommitments(Dictionary<string,double> commitments)
    {
        commitments.Clear();
        foreach (var desk in Industry.Competitors.Firms)
            if (desk.Project != null) commitments.Add(desk.Name,Outstanding(desk.Project));
        foreach (var order in Industry.CompetitorChannelOrders) {
            // Decisions produced by another planner in this close do not belong to the frozen input.
            if (order.Signed == GameMonth - 1 && ExecutableChannelOrder(order,out _,out _,out double due))
                commitments[order.Company] = commitments.GetValueOrDefault(order.Company) + due;
        }
    }

    private readonly record struct CompetitorOperatingClose(double Cash, double Payroll, int FundedMonths, double Peak, double Balance)
    {
        internal double Reserve(int gameMonths) => Math.Max(Peak, Balance + Math.Max(0, gameMonths - FundedMonths) * Payroll);
        internal double Available(int gameMonths) => Math.Max(0, Cash - Reserve(gameMonths));
        internal double Shortfall(int months, double bills) => Math.Max(0, bills + Reserve(months) - Cash);
    }

    private readonly Dictionary<IndustryRivalFirm, CompetitorOperatingClose> _rivalDecisionOperations = new();

    private double CompetitorCashAfterOperations(IndustryRivalFirm firm, AIStudio studio, int gameMonths = 0) =>
        CompetitorOperatingCloseForDecision(firm, studio).Available(gameMonths);

    private CompetitorOperatingClose CompetitorOperatingCloseForDecision(IndustryRivalFirm firm, AIStudio studio)
    {
        if (KernelPhase != IndustryKernelPhase.Rivals || firm?.Manufacturing == null)
            return ReadCompetitorOperatingClose(firm, studio);
        if (!_rivalDecisionOperations.TryGetValue(firm, out var close))
            _rivalDecisionOperations.Add(firm, close = ReadCompetitorOperatingClose(firm, studio));
        return close;
    }

    private CompetitorOperatingClose ReadCompetitorOperatingClose(IndustryRivalFirm firm, AIStudio studio)
    {
        // The commercial headcount limits production. The cash reserve must still cover the whole payroll.
        double gamePayroll = studio.MonthlyStaffCost + (double)RivalCompanyAdministration(studio);
        double cash = studio.Money - studio.StaffPayable;
        if (firm?.Manufacturing is not {} book || !PopulationDeviceMaker(firm))
            return new(cash, gamePayroll, 0, 0, 0);
        // An owned fab's lead is fixed. Only a foundry order reads the model and supply route.
        int lead = OwnRivalFab(firm) ? IndustryHardwareFactory.OwnLead : IndustryHardwareFactory.FoundryLead(
            RivalModelBlueprint(firm, firm.ModelQuarter).Bid, FoundryEmbargoDelay + (RivalOpeningSupply(firm)?.ExtraChipMonths ?? 0));
        int capacity = CompetitorProductionCapacity(firm,studio);
        long stock = 0, pipeline = 0;
        int firstDelivery = int.MaxValue;
        foreach (var model in book.Models) {
            stock += model.Inventory;
            foreach (var lot in model.InTransit) {
                pipeline += lot.Units;
                firstDelivery = Math.Min(firstDelivery, lot.DueMonth);
            }
        }
        foreach (var lot in book.Dealers.Shelves) stock += lot.Units;
        if (stock > 0) firstDelivery = GameMonth + 1;
        else if (capacity > 0 || firstDelivery == int.MaxValue) firstDelivery = Math.Min(firstDelivery, GameMonth + lead);
        int until = Math.Max(GameMonth + 1,firstDelivery);
        double overhead = CompetitorQuarterlyFactoryExpense(firm) / 3;
        double balanceNeeded = CourtTradeDue(book);
        if (book.Mask is {} mask) balanceNeeded += mask.Funded ? mask.Product.RespinDue : mask.Nre;
        else if (firm.Move == "generation" && BoardFor(CompetitorCompanyId(firm.Name))?.PendingMask is {} pending)
            balanceNeeded += IndustryHardwareDesign.MaskNre(pending);
        double rate = Math.Min(capacity, Math.Max(book.Ewma, book.FlagshipOrders / 3d));
        double need = Math.Max(0, rate * lead - stock - pipeline);
        double unit = need <= 0 || capacity == 0 ? 0 : firm.LastUnitCost > 0 ? firm.LastUnitCost : RivalUnitCost(firm);
        double peak = balanceNeeded;
        int collectedThrough = book.MarketMonth;
        void RetailClose(int month) {
            // Dealers settle existing invoices at the same close at which the factory pays its fee.
            double invoices = 0;
            foreach (var invoice in book.Dealers.Invoices)
                if (invoice.Due > collectedThrough && invoice.Due <= month) invoices += invoice.Amount;
            balanceNeeded += overhead - invoices;
            peak = Math.Max(peak,balanceNeeded);
            collectedThrough = month;
        }
        if (book.MarketMonth < GameMonth) RetailClose(GameMonth);
        for (int month = GameMonth + 1; month <= until; month++) {
            int units = (int)Math.Min(capacity,Math.Ceiling(need));
            need = Math.Max(0,need - units);
            int reserved = 0;
            if (book.Contract is {} c && month >= c.Start && month < c.End) {
                if (c.Model == firm.ModelQuarter + 1) reserved = Math.Min(c.Monthly,units);
                balanceNeeded += c.Unit * (reserved * (1 - c.DepositRate) + (c.Monthly - reserved) * (c.UnusedRate - c.DepositRate));
            }
            balanceNeeded += gamePayroll + (units - reserved) * unit;
            peak = Math.Max(peak,balanceNeeded);
            RetailClose(month);
            if (peak >= cash) break;
        }
        return new(cash, gamePayroll, until - GameMonth, peak, balanceNeeded);
    }

    internal int CompetitorGameStaff(AIStudio studio)
    {
        var company = PopulationCompany(studio.Name);
        if (!HasIndustryCampaign || company == null) return studio.EmployeeCount;
        int index = company.Divisions.FindIndex(d => d.Kind == EmpireKind.Games);
        var unit = index < 0 ? null : company.Divisions[index];
        int staff = FindRivalFirm(studio.Name) is {} maker
            ? CompetitorDepartmentStaff(maker, EmpireKind.Games)
            : index < 0 ? 0 : PopulationUnitStaff(company, studio.EmployeeCount, index);
        return PopulationDeliveryStaff(studio, unit, staff);
    }

    // An ordinary title signs its own content invoice. The flagship uses its existing paid board order.
    internal bool FundCompetitorTitle(AIStudio studio, ref AIStudio.AIGameRelease title, int duration)
    {
        if (!CanFundCompetitorTitle(studio, duration, out double content)) return false;
        PayCompetitorTitle(studio, ref title, content);
        return true;
    }

    internal bool CanFundCompetitorTitle(AIStudio studio, int duration, out double content, double tools = 0)
    {
        content = 0;
        if (!HasIndustryCampaign || PopulationCompany(studio.Name) is not {} company) return true;
        int gameStaff = CompetitorGameStaff(studio);
        int reserved = (int)ReservedOriginalProductStaff(studio.Name);
        int staff = Math.Max(0, gameStaff - reserved);
        int ongoing = _competitor.UpcomingReleases.Count(x => x.studio == studio);
        var desk = Industry.Competitors.Firms.Find(d => d.Name == studio.Name);
        if (desk?.Project?.Move == "flagship") ongoing++;
        int vendorBookings = F17VendorBookings(studio.Name);
        if (ongoing + vendorBookings >= staff) {
#if DEBUG
            if (CompetitorAI.RivalGameDecisionTraceEnabled)
                CompetitorAI.TraceRivalGameDecision(GameMonth, company.Id, studio.Name, "staff_committed",
                    new { duration, gameStaff, reserved, staff, ongoing, vendorBookings });
#endif
            return false;
        }
        var rules = DesignBlueprint.Rules;
        content = rules.ArtCost(rules.Starter);
        var firm = MarketRivals.Firms.Find(f => f.Name == studio.Name);
        // Ordinary production must cover the team's wages to the last signed delivery.
        // The board's discretionary acquisition reserve does not pay any of those invoices.
        int months = _competitor.UpcomingReleases.Where(x => x.studio == studio).Select(x => x.monthsUntil)
            .Append(duration).Max();
        var close = CompetitorOperatingCloseForDecision(firm, studio);
        double available = close.Available(months);
        double outstanding = Outstanding(desk?.Project);
        bool funded = available - outstanding >= content + tools;
#if DEBUG
        if (CompetitorAI.RivalGameDecisionTraceEnabled)
            CompetitorAI.TraceRivalGameDecision(GameMonth, company.Id, studio.Name, funded ? "budget_pass" : "budget_shortfall",
                new { duration, months, gameStaff, reserved, staff, ongoing, vendorBookings, close.Cash, close.Payroll,
                    close.FundedMonths, close.Peak, close.Balance, available, outstanding, content,
                    tools, reserve = close.Reserve(months), shortfall = close.Shortfall(months, content + tools + outstanding) });
#endif
        return funded;
    }

    internal void PayCompetitorTitle(AIStudio studio, ref AIStudio.AIGameRelease title, double content)
    {
        if (content > 0) studio.PostCash(-content,StudioCashKind.Investment,"production/" + title.WorkSerial);
        title.ProductionCost = content;
    }

    internal static (long Orders, int Months) CompetitorHiringDemand(CompetitorManufacturingBook book, int month, int model)
    {
        if (month < 0 || book.MarketMonth != month) return default;
        var retail = book.RecentRetail;
        if (retail.Count == 0)
        {
            // Old quarterly books had no monthly rows and stored their close in MarketMonth.
            return book.QuarterCloseMonth == null && book.Quarter == month / 3 ? (book.FlagshipOrders, 3) : default;
        }
        if (retail[^1].Month != month) return default;
        long orders = 0;
        int months = 0;
        for (int i = retail.Count - 1; i >= 0 && months < 3 && retail[i].Month == month - months; i--)
        {
            // A listed product with zero orders still counts. An observed closed
            // shelf has zero demand; a different SKU cannot stand in for this one.
            var row = retail[i].Products.Find(product => product.Model == model);
            if (row == null)
            {
                if (months == 0) return (0, 1);
                break;
            }
            orders += (long)row.Orders - row.CutOrders;
            months++;
        }
        return (orders, months);
    }

    internal static bool CompetitorPoolHireAffordable(double uncoveredDemand, int marginalCapacity, double unitMargin,
        decimal monthly, decimal upfront, int months, decimal reserve, decimal runway) =>
        // Existing fixed costs belong to runway, not to the incremental hiring decision.
        Math.Floor(Math.Min(uncoveredDemand, marginalCapacity)) * unitMargin > (double)(monthly + upfront / months) &&
        runway >= reserve + upfront + months * monthly;

    // Same nominal wage ceiling as the hardware vacancy in SettleEmpire. The talent
    // market cannot accept a competing bid or counter above the job's WageCap.
    private int CompetitorPoolHardwareWageCap(AIStudio studio) => (int)(MarketWage(
        new(0, null, TalentMarketDomain.Hardware, 3, 20, 0, 0, 0, TalentSource.Opening), StudioOfficeRegion(studio)) * 1.2);

    // Sign only the employees needed to fill observed orders and affordable through the factory lead time.
    internal int CompetitorPoolHires(IndustryRivalFirm firm, int offered) => CompetitorPoolHires(firm, offered, null);

    private int CompetitorPoolHires(IndustryRivalFirm firm, int offered, int? wageCeiling)
    {
        if (offered <= 0 || firm?.Manufacturing is not {} book || !PopulationDeviceMaker(firm) ||
            IndustryRivalFactoryAvailability(firm) <= 0 || MarketPeriodAt(GameMonth) is not {} market ||
            RivalStudio(firm.Name) is not { IsOperating: true, EmployeeCount: >= 0 } studio ||
            PopulationCompany(firm.Name) is not {} company ||
            book.Models.Find(p => p.Id == firm.ModelQuarter + 1 && !p.Retired && !p.Runout && p.F13Service.Incident == null) is not {} model)
            return 0;
        int index = company.Divisions.FindIndex(d => d.Kind == EmpireKind.Hardware);
        var (orders, coverage) = CompetitorHiringDemand(book, GameMonth, model.Id);
        double margin = CurrentCompetitorShelfPrice(firm) - firm.LastUnitCost;
        if (index < 0 || orders <= 0 || firm.LastUnitCost <= 0 || margin <= 0 || !double.IsFinite(margin)) return 0;
        var rules = CompetitorConfig.Value;
        int months = Math.Max(rules.RecoveryMonths, IndustryHardwareDesign.LeadMonths(model.Blueprint.Bid));
        int capacity = CompetitorProductionCapacity(firm, studio);
        // Flagship demand can only be filled by this SKU's full-grade stock.
        long stock = (long)model.Inventory + book.Dealers.Shelves.Where(lot => lot.Device == model.Id).Sum(lot => (long)lot.Units);
        long pipeline = model.InTransit.Where(lot => lot.DueMonth <= GameMonth + months).Sum(lot => (long)lot.Units);
        double deficit = orders / (double)coverage - (stock + pipeline) / (double)months - capacity;
        if (OpenDmFirmCapacity != null && HardwareSegment(model.Blueprint) == 0) {
            long verified = DmFirmPersistentHardwareGap(firm, model, months, GameMonth - 1);
            if (book.Built < capacity || model.Blueprint.ChipId != null || !OwnRivalFab(firm)) return 0;
            int components = model.F13Components.Available;
            int usable = B08LimitOwnedSilicon(RivalTechCompany(firm.Name), model.Blueprint, components,
                RivalBoardQuote(firm, model.Blueprint, model).Wafer);
            deficit = Math.Min(deficit, Math.Min(verified - capacity, (long)usable - capacity));
        }
        int limit = Math.Min(offered, int.MaxValue - studio.EmployeeCount);
        if (deficit < 1 || limit <= 0) return 0;
        decimal runway = StudioPoolHiringBudget(studio, months);
        if (runway <= 0) return 0;
        var depth = VentureDetail(studio);
        if (depth == VentureDepth.Light && !VentureGrowthAttempt(studio,
                TalentMarket.PostingFee + TalentMarket.OfferFee + months * (double)studio.MonthlyStaffCost / Math.Max(1, studio.EmployeeCount),
                (double)runway, 0x485752)) return 0;
        // Light quotes one seat; Standard also compares a small set of larger batches.
        // The same marginal capacity, office, payroll and runway tests apply at every depth.
        var batches = depth switch {
            VentureDepth.Light => Enumerable.Range(1, 1),
            VentureDepth.Standard => new[] { 1, 2, 4, 8 }.Where(n => n < limit).Append(limit),
            _ => Enumerable.Range(1, limit)
        };
        double perWorker = market.Rules.RivalMonthlyUnitsPerWorker;
        double quota = PopulationExplorationQuota(studio, company.Divisions[index]);
        var lease = ReadCompetitorFactoryLeaseAllocation(firm);
        double nonStaff = (double)lease.Incoming - lease.Outgoing;
        if (OwnRivalFab(firm))
            nonStaff += firm.DivestedLines.Where(line => line.Tooling == IndustryTooling.Assembly && RivalLineAvailable(firm, line)).Sum(line => (double)line.Capacity);
        double waferCap = firm.Stage > 0 && MarketRivals.Wafers.Find(w => w.Quarter == RivalQuarter) is {} wafers
            ? wafers.Units.GetValueOrDefault(firm.Name) : double.PositiveInfinity;
        int CapacityAfter(int headcount)
        {
            int staff = 0;
            foreach (var holding in firm.EmpireHoldings) {
                int retained = Math.Min(headcount, holding.RetainedStaff);
                if (holding.Kind == EmpireKind.Hardware) staff += retained;
                headcount -= retained;
            }
            staff += PopulationUnitStaff(company, headcount, index);
            double staffed = EmpireExploration.SplitStaff(staff, quota).Delivery * perWorker;
            return CompetitorExperimentalUnits(firm.Name, (int)Math.Clamp(
                Math.Floor(Math.Min(staffed + nonStaff, waferCap) * LegacyWaferCapacityFactor), 0, int.MaxValue));
        }
        int wageCap = wageCeiling ?? CompetitorPoolHardwareWageCap(studio);
        if (wageCap <= 0) return 0;
        double wage = studio.QuotedSalary(wageCap, ContractDepartment(TalentMarketDomain.Hardware));
        decimal loadedWage = (decimal)(wage + F19SocialInsurance(wage, StudioOfficeRegion(studio) ?? HomeRegion, GameMonth));
        // Price the smallest batch for each attainable capacity; unused seats do not contribute to profit.
        int best = 0, previousCapacity = capacity;
        foreach (int n in batches) {
            int next = CapacityAfter(studio.EmployeeCount + n);
            if (next <= previousCapacity) continue;
            previousCapacity = next;
            var office = QuoteStudioHiringOffices(studio, n);
            decimal monthly = n * loadedWage + office.Rent;
            decimal upfront = TalentMarket.PostingFee + (decimal)n * TalentMarket.OfferFee + office.MoveCost;
            if (CompetitorPoolHireAffordable(deficit, next - capacity, margin, monthly, upfront,
                months, (decimal)rules.Reserve(studio.EmployeeCount + n), runway)) best = n;
            if (next - capacity >= deficit) break;
        }
        return best;
    }
}
