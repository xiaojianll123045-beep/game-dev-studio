using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    public CompetitorCourtData Liquidation { get; set; } = new();
}

public enum CompetitorCourtStage { Monitoring, Divestment, Court, Recovered, Archived }
public enum CompetitorLotKind { Division, Line, Patent, IP, Platform, Holding, Technology }
public enum CompetitorLotResult { Open, Sold, NoBid, Withdrawn }

public sealed partial class CompetitorWorkout
{
    public int Quarter { get; set; } = -1;
    public int Denials { get; set; }
    public CompetitorCourtStage Stage { get; set; }
    public int Until { get; set; }
    public Dictionary<IndustryDevice,int> ClearedByForm { get; set; } = new();
    public int Cleared { get; set; }
    public int ShockUntil { get; set; }
    public double Shock { get; set; }
    public float ClearanceCash { get; set; }
    // Outstanding principal of cash actually advanced by the bank. Overdraft is already in AIStudio.Money.
    public decimal BankPrincipal { get; set; }
    public decimal BankRecovery { get; set; }
    public float BadDebt { get; set; }
    public double ProtectionWriteOff { get; set; }
    public double WarehouseWriteOff { get; set; }
    public double MarkdownWriteOff { get; set; }
    public double OverdraftWriteOff { get; set; }
    public double BankWriteOff { get; set; }
    public double SupplierWriteOff { get; set; }
    public Dictionary<int,double> LenderWriteOffs { get; set; } = new();
}

public sealed record CompetitorCourtBidBatch(int SignedMonth, Dictionary<int,float> Offers);

public sealed class CompetitorCourtLot
{
    public int Id { get; set; }
    public int Seller { get; set; }
    public CompetitorLotKind Kind { get; set; }
    public string Key { get; set; }
    public string Title { get; set; }
    public EmpireKind? Department { get; set; }
    public int OpenedAt { get; set; }
    public int ClosedAt { get; set; }
    public double Book { get; set; }
    public double Liability { get; set; }
    public double Reserve => Math.Ceiling(Book - Liability);
    public int EndOfLife { get; set; }
    public double D0Penalty { get; set; }
    public int Winner { get; set; } = -1;
    public float Paid { get; set; }
    public CompetitorLotResult Result { get; set; }
    public Dictionary<int,float> Bids { get; set; } = new();
    public CompetitorCourtBidBatch PendingBids { get; set; }
}

public sealed class CompetitorCourtData
{
    public int Month { get; set; } = -1;
    public int LastLot { get; set; }
    public Dictionary<int,CompetitorWorkout> Companies { get; set; } = new();
    public List<CompetitorCourtLot> Auctions { get; set; } = new();
}

internal sealed record CompetitorCourtRules(int Denials, int AuctionMonths, double ClearancePrice,
    int ShockMonths, double ShockCap, int UsedLifeMonths, double D0Penalty, double BidIncrement, double IpPerCopy,
    double PlatformPerUser, double DivisionKnowledge, double DivisionDelivery, double TechDebtCost);

public partial class GameManager
{
    private static readonly Lazy<CompetitorCourtRules> CourtRules = new(() => {
        var r = IndustryCompetitorSpec.Section("liquidation").Deserialize<CompetitorCourtRules>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (r is not { Denials: >= 2, AuctionMonths: > 0, UsedLifeMonths: > 0, ShockMonths: > 0, D0Penalty: > 0,
            ClearancePrice: > 0 and < 1, ShockCap: > 0 and <= 1, BidIncrement: > 0,
            IpPerCopy: > 0, PlatformPerUser: > 0, DivisionKnowledge: > 0, DivisionDelivery: > 0, TechDebtCost: > 0 }) throw new JsonException("Invalid liquidation rules");
        return r;
    });
    public event Action<int,CompetitorCourtStage> CompetitorLiquidationSettled;
    private CompetitorCourtData Court => Industry.Liquidation;
    private string CourtName(int id) => id == 0 ? RivalPlayer : PopulationById(id)?.Name ?? Population.Archive.Find(c => c.Id == id)?.Name;
    private IndustryRivalFirm CourtFirm(int id) => CourtName(id) is {} name ? FindRivalFirm(name) : null;
    private CompetitorWorkout CourtAccount(int id)
    {
        if (!Court.Companies.TryGetValue(id,out var c)) Court.Companies.Add(id,c = new());
        return c;
    }
    private bool CourtFrozen(int id) => Court.Companies.GetValueOrDefault(id)?.Stage is CompetitorCourtStage.Divestment or CompetitorCourtStage.Court;
    internal bool CourtFrozen(string name) => HasIndustryCampaign && CourtFrozen(CompetitorCompanyId(name));
    private IEnumerable<(CompetitorRelation Contract,string Lender)> CourtLoans(string borrower)
    {
        int borrowerId = Diplomacy.CompanyId(borrower);
        // Peers are ordered by company ID, matching the order of the previous full roster scan.
        foreach (int lenderId in Diplomacy.Peers(borrowerId))
            if (Diplomacy.Company(lenderId) is {} lender && Diplomacy.PairById(borrowerId, lenderId) is { KnightLoan: > 0 } loan &&
                loan.Borrower == borrower)
                yield return (loan, lender.Name);
    }
    private (double Rate,double Available,bool Breach,bool Stop) CourtCredit(AIStudio s, IndustryRivalFirm f, CompetitorWorkout c, double draw)
    {
        var terms = StudioCapitalQuote(s, draw, KernelLastStatement?.Month ?? Kernel.Month);
        var (_, debt) = TierOneAssets(s);
        var account = GetCompanyFinance(CompetitorCompanyId(s.Name));
        int id = CompetitorCompanyId(s.Name);
        double available = AvailableBankCredit(terms.Credit * F22VentureCreditFactor(id), debt - (double)(account.BondPrincipal + account.BondInterestDue),
            terms.Stop || account.StopsNewBankLoans || !F22PrivateEquityDebtAllowed(id, s, draw), c.CoverageBreach);
        var region = EconomicRegion(BankArea(s.Name).ToString());
        double spread = (double)((region?.NextAnnualLoanRate ?? EconomyRules.BaseAnnualRate) - EconomyRules.BaseAnnualRate);
        return (Math.Min(KernelRules.MaxRate, terms.Rate + spread), available * (double)(region?.CreditEase ?? 1), terms.CoverageBreach, terms.Stop);
    }
    public bool DrawCompetitorWorkingCapital(string name, float amount) =>
        TryDrawRivalBankLoan(name, amount, double.PositiveInfinity);
    internal int CourtDemand(IndustryDevice form, int demand)
    {
        if (!HasIndustryCampaign || demand <= 0) return demand;
        double shock = 0;
        foreach (var c in Court.Companies.Values) if (c.ShockUntil > GameMonth && c.Cleared > 0) shock += c.Shock*c.ClearedByForm.GetValueOrDefault(form)/c.Cleared;
        return shock <= 0 ? demand : (int)Math.Floor(demand*(1-Math.Min(CourtRules.Value.ShockCap,shock)));
    }
    private void StartWorkout(CompetitorLegalCompany company, AIStudio s, IndustryRivalFirm f, CompetitorWorkout c)
    {
        c.Stage = CompetitorCourtStage.Divestment;
        RetireDmRivalBankDue(company.Id);
        company.InRestructuring = true;
        c.Cleared = 0; c.ClearedByForm.Clear(); c.ClearanceCash = 0;
        if (f?.Manufacturing is {} book) {
            book.Mask = null; book.Order = null;
            if (book.Contract is {} contract) {
                int months = Math.Max(0,contract.End - Math.Max(contract.Start,book.BilledThrough+1));
                book.PenaltyDue += months*(double)contract.Monthly*contract.Unit*(contract.UnusedRate-contract.DepositRate);
                book.Contract = null;
            }
        }
        // Keep the actual process knowledge with the workforce after selling the fab division.
        if (f?.Asset == "foundry" && s.EmployeeCount > 0) {
            int node = RivalModelBlueprint(f,f.ModelQuarter).Process;
            f.ProcessDensity.TryAdd(node,RivalProcessDensity(f,node));
        }
        if (Industry.Competitors.Firms.Find(d => d.Name == s.Name) is {} desk) desk.Project = null;
        if (f != null) {
            f.Move = f.Target = ""; f.LastOrders = 0; f.MarketShare = 0;
        }
        OpenCourtAssetWindow(company, f, s, c, final: false);
    }

    private void OpenCourtAssetWindow(CompetitorLegalCompany company, IndustryRivalFirm firm, AIStudio studio,
        CompetitorWorkout court, bool final)
    {
        if (firm != null) ListCourtAssets(company, firm, studio, court, final);
        else court.Until = GameMonth + CourtRules.Value.AuctionMonths;
    }
    private void OpenFinalRivalCourtCase(CompetitorLegalCompany company, AIStudio studio, IndustryRivalFirm firm, CompetitorWorkout court)
    {
        if (court.Stage is CompetitorCourtStage.Court or CompetitorCourtStage.Archived) return;
        if (court.Stage != CompetitorCourtStage.Divestment) StartWorkout(company, studio, firm, court);
        court.Stage = CompetitorCourtStage.Court;
        OpenCourtAssetWindow(company, firm, studio, court, final: true);
    }

    private void SweepCourtInventory(IndustryRivalFirm f,AIStudio s,CompetitorWorkout c)
    {
        if (f?.Manufacturing is not {} book || book.Dealers.LastClose >= GameMonth) return;
        var dealers = book.Dealers;
        double Price(int model) => ShelfPrice(f,book.Models.Single(p => p.Id == model))*CourtRules.Value.ClearancePrice;
        dealers.Protect((id,_) => Price(id));
        double receipts = F21CollectDealerInvoices(dealers, s);
        dealers.LastClose = GameMonth;
        foreach (var p in book.Models) {
            var intake = IndustryHardwareFactory.Receive(p, GameMonth);
            if (intake.Units > 0) PostFoundryIntake(IndustryReplay.StudioKey(f.Name), BankArea(f.Name), p.Id, intake);
            if (p.F13Service.Incident != null) continue;
            int factory = p.Inventory;
            int channel = dealers.Shelves.Where(l => l.Device == p.Id).Sum(l => l.Units);
            if (factory+channel == 0) continue;
            // Dealer stock has already been invoiced. Only the factory stock earns a new receipt.
            receipts += factory * Price(p.Id);
            book.WriteDown += Math.Max(0,p.InventoryValue-factory*Price(p.Id));
            RemoveFactoryStock(p,factory);
            dealers.Shelves.RemoveAll(l => l.Device == p.Id);
            c.Cleared += factory+channel;
            c.ClearedByForm[p.Blueprint.Form] = c.ClearedByForm.GetValueOrDefault(p.Blueprint.Form)+factory+channel;
            c.ShockUntil = GameMonth+CourtRules.Value.ShockMonths;
            c.Shock = Math.Min(CourtRules.Value.ShockCap,c.Cleared/(double)Math.Max(1,book.RetailOrders));
        }
        if (receipts > 0) {
            var before = s.Wallet;
            ReceiveStudioRevenue(s, (float)receipts, StudioCashKind.Hardware, "court-clearance", gross: receipts, exact: (decimal)receipts);
            c.ClearanceCash += (float)s.Wallet.ChangeFrom(before);
        }
        foreach (var p in book.Models.Where(p => p.BinBook.Stock > 0 && p.F13Service.Incident == null)) {
            var bins = p.BinBook;
            double impairment = bins.At(GameMonth).WriteDown;
            int cleared = bins.Sell(GameMonth, p.Blueprint.CutPrice * CourtRules.Value.ClearancePrice, bins.Stock,
                () => s.Money, amount => PayFactory(s, amount), amount => {
                    float before = s.Money;
                    ReceiveStudioRevenue(s, (float)amount, StudioCashKind.Hardware, "court-clearance/cut/" + p.Id);
                    c.ClearanceCash += s.Money - before;
                });
            book.WriteDown += bins.At(GameMonth).WriteDown - impairment;
            if (cleared == 0) continue;
            c.Cleared += cleared;
            c.ClearedByForm[p.Blueprint.Form] = c.ClearedByForm.GetValueOrDefault(p.Blueprint.Form) + cleared;
            c.ShockUntil = GameMonth + CourtRules.Value.ShockMonths;
            c.Shock = Math.Min(CourtRules.Value.ShockCap, c.Cleared / (double)Math.Max(1, book.RetailOrders));
        }
    }
    private static double CourtTradeDue(CompetitorManufacturingBook book) => book == null ? 0 :
        book.PenaltyDue + book.Dealers.ProtectionDue + book.Dealers.MarkdownDue + book.Warehouse.Due;

    private void PayCourtSuppliers(AIStudio s,CompetitorManufacturingBook book,bool recordPayment = false)
    {
        if (book == null) return;
        var dealers = book.Dealers;
        double Settle(double due, string source, out double paid)
        {
            decimal tender = IndustryDistributionState.ExactTradeTender(due, s.Wallet.Available);
            paid = (double)tender;
            if (tender <= 0) return due;
            s.PostCash(-paid, StudioCashKind.Expense, source, exact: -tender);
            return IndustryDistributionState.ExactTradeRemainder(due, tender);
        }
        dealers.ProtectionDue = Settle(dealers.ProtectionDue,"dealer-protection",out double protection);
        dealers.ProtectionPaid += protection;
        double markdown = (double)PayCompetitorMarkdown(dealers,s);
        if (recordPayment) {
            double delta = -markdown - book.Warehouse.B10PayStudioOutstanding(GameMonth, s);
            if ((book.QuarterCloseMonth ?? book.MarketMonth) == GameMonth) book.ClosedCash += delta;
            else book.QuarterCash += delta;
        }
        book.PenaltyDue = Settle(book.PenaltyDue,"contract-penalty",out double supplier);
        book.PenaltyPaid += supplier;
    }
    private void PayCourtDebt(AIStudio s, CompetitorWorkout c, bool workoutDivestment = false)
    {
        foreach (var (contract,lender) in CourtLoans(s.Name)) {
            if (CourtFrozen(CompetitorCompanyId(s.Name)) && RivalStudio(lender) is {} creditor && creditor != s &&
                contract.KnightLoan < (double)decimal.MaxValue) {
                // Audited wallets can carry the same exact principal even when their float balances use different grids.
                decimal principalDue = (decimal)contract.KnightLoan;
                decimal recovered = Math.Min(s.Wallet.Available, principalDue);
                if (recovered <= 0) continue;
                s.PostCash(-(double)recovered, StudioCashKind.Principal, lender, exact: -recovered);
                creditor.PostCash((double)recovered, StudioCashKind.Principal, s.Name, exact: recovered);
                contract.KnightLoan = (double)(principalDue - recovered);
            } else {
                contract.KnightLoan -= DipTransfer(s.Name,lender,contract.KnightLoan,"corporate_investment","corporate_recovery");
            }
        }
        if (c.TermLoan != null) {
            SettleStudioBank(s, c, accelerate: workoutDivestment || CourtFrozen(CompetitorCompanyId(s.Name)));
            return;
        }
        if (c.BankPrincipal > 0 && CourtFrozen(CompetitorCompanyId(s.Name))) CallStudioPrincipal(s.Name, c);
        decimal principal = c.BankPrincipal;
        decimal paid = Math.Min(s.Wallet.Available, principal);
        if (paid <= 0) return;
        s.PostBankCash(-paid, StudioCashKind.Principal);
        c.BankPrincipal = principal - paid;
        c.BankRecovery += paid;
        PostRivalBank(s.Name, c, WorldEconomy.Credit.Book(repaid: paid, prepaid: c.BankCalled ? 0 : paid));
    }
    private void CloseCourtCase(CompetitorLegalCompany company, AIStudio s, IndustryRivalFirm f, CompetitorWorkout c)
    {
        var book = f?.Manufacturing;
        if (c.Stage is not (CompetitorCourtStage.Divestment or CompetitorCourtStage.Court)) return;
        var finance = GetCompanyFinance(company.Id);
        double amountDue = s.StaffPayable + CourtTradeDue(book) + c.BankPayoff + CourtLoans(s.Name).Sum(l => l.Contract.KnightLoan)
            + (double)(finance.BondPrincipal + finance.BondInterestDue);
        _competitor.RealizeCourtSecurities(s,amountDue);
        s.PayStaffArrears();
        PostStudioStaffAccrual(s);
        PayCourtSuppliers(s,book,true);
        PayCourtDebt(s,c);
        SettleCompanyBonds(company.Id, s, divestment: true);
        double bondDebt = (double)(finance.BondPrincipal + finance.BondInterestDue);
        var loans = CourtLoans(s.Name).ToArray();
        bool solvent = s.Money >= 0 && (double)s.Wallet.Available >= CourtTradeDue(book) + s.StaffPayable && c.BankPayoff == 0 && loans.Length == 0 && bondDebt == 0 && finance.Phase != CompanyFinancePhase.Liquidation;
        // Keep the selling studio on the roster until its existing invoices have cleared on their own dates.
        // An unfunded first auction can still advance to Court on schedule.
        if ((solvent || c.Stage == CompetitorCourtStage.Court) &&
            (s.HasPendingTitlePayments() || book != null && (book.Pipeline > 0 || book.Dealers.Invoices.Count > 0))) return;
        if (solvent) {
            if (CompleteCompetitorRestructuring(s.Name)) {
                c.Stage = CompetitorCourtStage.Recovered;
                CompetitorLiquidationSettled?.Invoke(company.Id,c.Stage);
            }
            else {
                company.InRestructuring = false; c.Stage = CompetitorCourtStage.Monitoring; c.Denials = 0;
            }
            ScheduleDmRivalBankDue(company.Id, c);
            return;
        }
        if (c.Stage == CompetitorCourtStage.Divestment) {
            c.Stage = CompetitorCourtStage.Court; OpenCourtAssetWindow(company, f, s, c, final: true); return;
        }
        double shortfall = s.StaffPayable + CourtTradeDue(book) + c.BankPayoff + bondDebt + loans.Sum(l => l.Contract.KnightLoan) - s.Money;
        if (shortfall > 0 && _competitor.CourtSecuredByHaltedShares(s,shortfall)) return;
        // The existing recovery and deferral gates are exhausted. Refunds owned by the estate
        // join the remaining claims in their original order. Third-party escrow goes to its owner.
        decimal spendableBeforeSurvey = s.Wallet.Available;
        if (CloseDmSurveyCompanyBeforeArchive(s))
        {
            if (s.Wallet.Available > spendableBeforeSurvey)
            {
                s.PayStaffArrears();
                PostStudioStaffAccrual(s);
                PayCourtSuppliers(s, book, true);
                PayCourtDebt(s, c);
                SettleCompanyBonds(company.Id, s, divestment: true);
            }
            bondDebt = (double)(finance.BondPrincipal + finance.BondInterestDue);
            loans = CourtLoans(s.Name).ToArray();
            shortfall = s.StaffPayable + CourtTradeDue(book) + c.BankPayoff + bondDebt + loans.Sum(l => l.Contract.KnightLoan) - s.Money;
        }
        // Crystallize each unpaid contract once in the existing closure receipt before population archives it.
        c.SupplierWriteOff = book?.PenaltyDue ?? 0;
        c.ProtectionWriteOff = book?.Dealers.ProtectionDue ?? 0;
        foreach (var (contract,lender) in loans) c.LenderWriteOffs[CompetitorCompanyId(lender)] = contract.KnightLoan;
        c.WarehouseWriteOff = book?.Warehouse.WriteOff(GameMonth) ?? 0;
        c.MarkdownWriteOff = book?.Dealers.WriteOffMarkdown() ?? 0;
        c.StaffWriteOff = s.StaffPayable;
        c.OverdraftWriteOff = Math.Max(0,-s.Money);
        if (book != null) { book.PenaltyDue = 0; book.Dealers.ProtectionDue = 0; }
        c.BadDebt = (float)Math.Max(0,shortfall);
        finance.Bonds.Clear();
        foreach (var (contract,_) in loans) contract.KnightLoan = 0;
        s.EndCashPeriod(); // The court now replaces the operating wallet with the final unpaid claim.
        s.Money = -c.BadDebt;
        c.Stage = CompetitorCourtStage.Archived;
        _competitor.FinishCourtClosure(s);
        CompetitorLiquidationSettled?.Invoke(company.Id,c.Stage);
    }
    private void ObserveSpecialistStaffDefault(CompetitorLegalCompany company, AIStudio studio)
    {
        // Staffing closes before the court. Give any later receipts in this close a chance
        // to satisfy priority claims before recording a missed payment.
        studio.PayStaffArrears();
        PostStudioStaffAccrual(studio);
        double remaining = studio.SeniorPayrollDue;
        ObserveCompanyFinance(company.Id, studio, remaining > 0, (double)studio.Wallet.Available,
            studio.MonthlyStaffCost, remaining, null, GameMonth);
        if (GetCompanyFinance(company.Id).Phase == CompanyFinancePhase.Restructuring)
            CloseRivalCompanyFinance(company, studio, CourtFirm(company.Id), CourtAccount(company.Id));
    }

    // Once a documented staff default is in the monthly finance process, the legacy
    // negative-balance path must not archive the issuer ahead of its creditors.
    internal bool CourtHandlesSpecialistDefault(AIStudio studio) => HasIndustryCampaign &&
        PopulationCompany(studio.Name) is { Tier: CompetitorTier.Specialist } company &&
        !ControlsCorporateStudio(studio) && CourtFirm(company.Id)?.Parent.Length is not > 0 &&
        (CourtFrozen(company.Id) || GetCompanyFinance(company.Id).Frozen ||
            GetCompanyFinance(company.Id).Phase == CompanyFinancePhase.Default && studio.SeniorPayrollDue > 0);

    private sealed class CourtLotBatch(List<CompetitorCourtLot> lots)
    {
        private readonly Dictionary<int, List<CompetitorCourtLot>> byParty = new();
        private int scanned;
        private void Add(int id, CompetitorCourtLot lot)
        {
            if (!byParty.TryGetValue(id, out var rows)) byParty.Add(id, rows = new());
            rows.Add(lot);
        }
        internal IEnumerable<CompetitorCourtLot> Related(int id)
        {
            // Lots append during settlement. Recheck withdrawals and removed bids on each lookup.
            while (scanned < lots.Count) {
                var lot = lots[scanned++];
                if (lot.Result != CompetitorLotResult.Open) continue;
                Add(lot.Seller, lot);
                if (lot.PendingBids is { } bids)
                    foreach (int bidder in bids.Offers.Keys) if (bidder != lot.Seller) Add(bidder, lot);
            }
            bool Matches(CompetitorCourtLot lot) => lot.Result == CompetitorLotResult.Open &&
                (lot.Seller == id || lot.PendingBids?.Offers.ContainsKey(id) == true);
            IEnumerable<CompetitorCourtLot> result = byParty.TryGetValue(id, out var rows) ? rows.Where(Matches) : Array.Empty<CompetitorCourtLot>();
#if DEBUG
            if (Environment.GetEnvironmentVariable("GDT_VERIFY_LOTS") == "1" && !result.SequenceEqual(lots.Where(Matches)))
                throw new InvalidOperationException("Court lot order mismatch");
#endif
            return result;
        }
        internal void Reset() { scanned = 0; byParty.Clear(); }
    }
    private CourtLotBatch _courtLotBatch;

    public void TickCompetitorLiquidation()
    {
        if (!HasIndustryCampaign || _competitor == null || Court.Month >= GameMonth) return;
        foreach (var lot in Court.Auctions) {
            if (lot.Seller != 0 && lot.Result == CompetitorLotResult.Open && (CourtName(lot.Seller) is not {} seller || RivalStudio(seller) is not {} issuer || ControlsCorporateStudio(issuer) || CourtFirm(lot.Seller)?.Parent.Length > 0)) {
                lot.PendingBids = null;
                lot.Result = CompetitorLotResult.Withdrawn;
            }
        }
        CloseF22EquityWindow();
        _courtOriginIds = new(StringComparer.Ordinal);
        var courtAi = _competitor;
        var priorScratch = courtAi.CourtPortfolioScratch;
        var priorDirty = courtAi.CourtBatchPortfolioDirty;
        var priorDiplomacy = _courtBatchDiplomacyDirty;
        var priorExitIndex = _courtBatchExitIndexDirty;
        var priorExitOwners = _courtBatchExitOwners;
        var priorSorted = _courtArchiveSorted;
        var priorAnnualModels = _courtAnnualModels;
        try {
            _courtAnnualModels = null;
            _courtArchiveSorted = true;
            var archive = Population.Archive;
            for (int i = 1; i < archive.Count; i++)
                if (archive[i-1].Id > archive[i].Id) { _courtArchiveSorted = false; break; }
            _courtBatchDiplomacyDirty = true;
            _courtBatchExitIndexDirty = true;
            var exits = MarketLifecycle.Exits;
            _courtBatchExitOwners = exits.Pending.Concat(exits.Delivered)
                .Where(row => row.Kind == MarketCompetitionExitKind.Bankruptcy)
                .Select(row => row.CompanyId).ToHashSet(StringComparer.Ordinal);
            courtAi.CourtPortfolioScratch = new(StringComparer.Ordinal);
            courtAi.CourtBatchPortfolioDirty = true;
            var priorLots = _courtLotBatch;
            _courtLotBatch = new(Court.Auctions);
            var priorScientists = _courtScientists;
            var priorFirms = _courtFirms;
            var priorOrders = _courtOrderExits;
            var priorSurveys = _courtSurveys;
            var priorHoldings = courtAi.CourtHoldings;
            var priorOwners = courtAi.CourtPortfolioOwners;
            var priorRegional = courtAi.CourtRegional;
            _courtOrderExits = new();
            try {
                courtAi.CourtRegional = CompetitorAI.IndexCourtRegional(IndustryPopulationSecurities.Values);
                courtAi.CourtHoldings = CompetitorAI.IndexCourtHoldings(courtAi.Studios);
                courtAi.CourtPortfolioOwners = CompetitorAI.IndexCourtOwners(courtAi.Studios);
                _courtSurveys = DmSurveyBook?.Contracts is { } contracts ? new CourtSurveyIndex(contracts.Values) : null;
                _courtScientists = MarketRivals.Scientists.ToLookup(s => s.Employer, StringComparer.Ordinal);
                _courtFirms = new(StringComparer.Ordinal);
                foreach (var firm in MarketRivals.Firms) _courtFirms.TryAdd(firm.Name, firm);
                try { ProcessCourtCompanies(); }
                finally {
                    _courtOrderExits.Flush(Industry.CompetitorBoardReviews, Industry.CompetitorChiefOrders, Industry.CompetitorChannelOrders,
                        Industry.Population.PackagingOrders, Industry.Population.LicenseOrders);
                    Industry.RivalResourceOrders = _courtOrderExits.FilterResources(Industry.RivalResourceOrders);
                }
            } finally {
                courtAi.CourtRegional = priorRegional;
                courtAi.CourtPortfolioOwners = priorOwners;
                courtAi.CourtHoldings = priorHoldings;
                _courtSurveys = priorSurveys;
                _courtOrderExits = priorOrders;
                _courtScientists = priorScientists;
                _courtFirms = priorFirms;
                _courtLotBatch = priorLots; priorLots?.Reset();
            }
#if DEBUG
            if (SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_CHECK_ROSTER") == "1") {
                if (_courtArchiveSorted) for (int i = 1; i < archive.Count; i++)
                    if (archive[i-1].Id > archive[i].Id) throw new InvalidOperationException("Archive order mismatch");
                Godot.GD.Print($"ARCHIVE CHECK month={GameMonth} sorted={_courtArchiveSorted} rows={archive.Count}");
                if (_populationByName.Count != Population.Active.Count) throw new InvalidOperationException("Roster size mismatch");
                foreach (var row in Population.Active)
                    if (!ReferenceEquals(PopulationCompany(row.Name), row) || !ReferenceEquals(PopulationById(row.Id), row))
                        throw new InvalidOperationException("Roster lookup mismatch");
                Godot.GD.Print($"ROSTER PASS month={GameMonth} active={Population.Active.Count} archived={Population.Archive.Count}");
            }
#endif
            if (courtAi.CourtBatchPortfolioDirty) courtAi.RebuildCourtPortfoliosAfterBatch();
            if (_courtBatchDiplomacyDirty) RefreshDiplomats();
        } finally {
            _courtAnnualModels = priorAnnualModels;
            _courtArchiveSorted = priorSorted;
            _courtBatchExitIndexDirty = priorExitIndex;
            _courtBatchExitOwners = priorExitOwners;
            _courtBatchDiplomacyDirty = priorDiplomacy;
            courtAi.CourtPortfolioScratch = priorScratch;
            courtAi.CourtBatchPortfolioDirty = priorDirty;
            _courtOriginIds = null;
        }
        Court.Month = GameMonth;
    }
    private void ProcessCourtCompanies()
    {
#if DEBUG
        bool monitor = SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_COURT_TRACE") == "1";
        var startCourt = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        foreach (var company in Population.Active.ToArray()) {
#if DEBUG
            if (monitor && System.Diagnostics.Stopwatch.GetElapsedTime(startCourt).TotalSeconds > 15)
                throw new TimeoutException($"QA court stop month={GameMonth} next={company.Id}");
            using var caseTiming = new RivalCloseMeasurement("Court.Company", GameMonth);
#endif
            if (company.Id == 0 || RivalStudio(company.Name) is not { IsOperating: true } studio || ControlsCorporateStudio(studio)) continue;
            var firm = CourtFirm(company.Id);
            if (firm?.Parent.Length > 0) continue;
            var finance = GetCompanyFinance(company.Id);
            bool ordinary = !studio.IsAcquired && !CourtFrozen(company.Id);
            if (!ordinary && !finance.Frozen && !CourtFrozen(company.Id)) {
                if (company.Tier == CompetitorTier.Specialist &&
                    (studio.SeniorPayrollDue > 0 || finance.Phase == CompanyFinancePhase.Default))
                    ObserveSpecialistStaffDefault(company, studio);
                continue;
            }
            var court = CourtAccount(company.Id);
            if (finance.Phase == CompanyFinancePhase.Liquidation) OpenFinalRivalCourtCase(company, studio, firm, court);
            if (court.Stage == CompetitorCourtStage.Archived) continue;
            if (court.Stage is CompetitorCourtStage.Divestment or CompetitorCourtStage.Court)
                SweepCourtInventory(firm, studio, court);
            if (court.Stage == CompetitorCourtStage.Court) {
                if (GameMonth >= court.Until) {
                    foreach (var lot in _courtLotBatch.Related(company.Id).Where(a => a.Seller == company.Id)
                        .OrderBy(a => a.Reserve < 0).ThenBy(a => a.Id)) SettleCourtLot(lot);
#if DEBUG
                    using var closingTiming = new RivalCloseMeasurement("Court.CloseCase", GameMonth);
#endif
                    CloseCourtCase(company, studio, firm, court);
                }
                continue;
            }
            if (finance.Phase == CompanyFinancePhase.Liquidation) continue;
            if (ordinary && CanFinanceCompany(company.Id, out _)) PlanRivalBankDraw(company.Id, studio, firm);
            if (ordinary || finance.Frozen) CloseRivalCompanyFinance(company, studio, firm, court);
            else if (court.Stage == CompetitorCourtStage.Divestment && GameMonth >= court.Until) CloseCourtCase(company, studio, firm, court);
        }
    }
}

public partial class CompetitorAI
{
    internal bool CourtSecuredByHaltedShares(AIStudio owner,double shortfall) => FrozenCollateral(owner) >= shortfall;
    internal void RealizeCourtSecurities(AIStudio owner,double due)
    {
        if (owner.Money >= due) return;
        foreach (var issuer in CourtIssuers(owner.Name)) {
            if (issuer == owner || !issuer.CanTradeShares || !issuer.Shareholders.TryGetValue(owner.Name,out int held) || held <= 0) continue;
            int quantity = (int)Math.Min(held,Math.Ceiling((due-owner.Money)/issuer.SharePrice));
            StudioShares.Transfer(issuer,owner.Name,StudioShares.Public,quantity);
            issuer.TradingVolume += quantity; owner.PostCash(quantity*issuer.SharePrice, StudioCashKind.EquityTrade, issuer.Name);
            if (owner.Money >= due) break;
        }
        if (CourtBatchPortfolioDirty) CourtBatchPortfolioDirty = true; else RebuildStudioPortfolios();
    }
    internal void FinishCourtClosure(AIStudio studio)
    {
        if (!studio.IsOperating) return;
        studio.MarketRecord.UnpaidDebtAtClosure = Math.Max(0, -studio.Money);
        CloseInsolventStudio(studio);
        if (CourtBatchPortfolioDirty) CourtBatchPortfolioDirty = true; else RebuildStudioPortfolios();
        CompanyMarketChanged?.Invoke();
    }
}
