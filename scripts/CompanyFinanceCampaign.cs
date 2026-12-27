using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using WorldEconomy;

public partial class IndustryCampaignData
{
    public Dictionary<int, CompanyFinanceAccount> CompanyFinance { get; set; } = new();
}

public partial class GameManager
{
    internal CompanyFinanceAccount GetCompanyFinance(int companyId = 0) =>
        (HasIndustryCampaign ? Industry.CompanyFinance?.GetValueOrDefault(companyId) : null) ?? new();

    private CompanyFinanceAccount CompanyFinanceBook(int id)
    {
        if (!Industry.CompanyFinance.TryGetValue(id, out var book)) Industry.CompanyFinance.Add(id, book = new());
        return book;
    }

    private static void ValidateCompanyFinance(IndustryCampaignData state, int month)
    {
        ValidateF22Equity(state, month);
        ValidateCorporateIntegrations(state, month);
        if (state.CompanyFinance == null || state.CompanyFinance.Any(p => p.Key < 0 || p.Value is not {} a ||
            a.StartedMonth > month || a.LastObserved > month || a.LastStatement > month || a.RecoveredMonth > month ||
            a.LastBondClose > month || a.Bonds.Any(b => b.SignedMonth > month) || a.LicenseReceipts.Any(r => r.Month > month)) ||
            state.CompanyFinanceTechnology == null || state.CompanyFinanceTechnology.Any(p => p.Key < 0 || p.Value == null ||
                p.Value.Any(t => t == null || !Enum.IsDefined(t.Kind) || string.IsNullOrWhiteSpace(t.Id) ||
                    !double.IsFinite(t.AnnualLicenseRevenue + t.AdoptionPercent + t.InstalledDevices) || t.AnnualLicenseRevenue < 0 ||
                    t.AdoptionPercent is < 0 or > 100 || t.InstalledDevices < 0) || p.Value.Select(t => t.Id).Distinct(StringComparer.Ordinal).Count() != p.Value.Count))
            throw new JsonException("Invalid company finance history");
    }

    public event Action<int, CompanyFinancePhase> CompanyFinancePhaseChanged;
    private bool PlayerFinanceFrozen => HasIndustryCampaign && GetCompanyFinance().Frozen;
    internal bool PlayerFinanceControlLost => HasIndustryCampaign && IssuerPrivateOutsideShares > 0 && 2L * IssuerFounderShares < IssuerShares;
    private static int FinanceInvestorShares(CompanyFinanceAccount a) => checked(a.PrivateShares + a.FundShares + a.CreditorShares);
    private bool CanFinanceCompany(int id, out AIStudio studio)
    {
        studio = null;
        if (!HasIndustryCampaign || _gameOver || IndustryKernelHalted || id < 0) return false;
        if (id == 0) return true;
        studio = CourtName(id) is {} name ? RivalStudio(name) : null;
        return studio is { IsOperating: true, IsAcquired: false } && !ControlsCorporateStudio(studio) && !CourtFrozen(id);
    }

    private CompanyFinancePeriod[] FinancePeriods(AIStudio studio, int through) => studio == null
        ? Kernel.Finance.Statements.Where(r => r.Month > B10PlayerFinanceStart && r.Month <= through).Select(r => new CompanyFinancePeriod(r.Month, r.Income, r.Profit)).ToArray()
        : ClosedStudioAccounts(studio, through).Select(r => new CompanyFinancePeriod(r.Month, r.Income, r.Income - r.StatementCost - (double)r.IncomeTax)).ToArray();

    // Supplemental product evidence must be owned and deduplicated by product ID. Adapters can publish
    // usage for simulation modules whose product books are not in the base campaign.
    internal IEnumerable<CompanyTechnologyValue> CompanyFinanceTechnology(int id, AIStudio studio, int? month = null)
    {
        int through = month ?? GameMonth;
        var supplemental = Industry.CompanyFinanceTechnology.GetValueOrDefault(id) ?? new();
        var receipts = GetCompanyFinance(id).LicenseReceipts.Where(r => r.Month > through - 12 && r.Month <= through)
            .GroupBy(r => r.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Sum(r => r.Receipts), StringComparer.Ordinal);
        var published = PublishedTechnologyEvidence(studio, through).ToLookup(t => t.Id, StringComparer.Ordinal);
        foreach (var group in published.SelectMany(g => g).Concat(supplemental)
            .Concat(F21LicensedTechnology(studio, through, published)).GroupBy(t => t.Id, StringComparer.Ordinal)) {
            var tech = group.First();
            yield return tech with {
                AnnualLicenseRevenue = Math.Max(group.Max(t => t.AnnualLicenseRevenue), receipts.GetValueOrDefault(tech.Id)),
                CollateralReceipts = Math.Max(group.Max(t => t.CollateralReceipts ?? t.AnnualLicenseRevenue), receipts.GetValueOrDefault(tech.Id)),
                AdoptionPercent = group.Max(t => t.AdoptionPercent), InstalledDevices = group.Max(t => t.InstalledDevices),
                OpenSource = group.Any(t => t.OpenSource) };
        }
    }

    internal double CompanyEquityValue(int id, AIStudio studio, int? month = null) => ReadCompanyValuation(id, studio, month).Equity;

    private CorporateValuation ReadCompanyValuation(int id, AIStudio studio, int? month = null, bool distressed = false)
    {
        int through = month ?? KernelLastStatement?.Month ?? Kernel.Month;
        double cash = studio == null ? _res.Money : studio.Money;
        var (assets, debt) = studio == null ?
            (CapitalOperatingAssets + Kernel.Finance.Development.BookValue + CapitalSecurities, IndustryCompanyDebt) : TierOneAssets(studio);
        if (studio != null) assets += studio.FinanceBook?.Development.BookValue ?? 0;
        assets += (double)DmCoreRestrictedAssets(TechParty(studio));
        var account = GetCompanyFinance(id);
        return CorporateGovernance.Value(FinancePeriods(studio, through), through, cash + assets - debt, cash, debt,
            studio == null ? _economySys?.IndustryReputation ?? 0 : studio.Reputation, _competitor?.MarketSentiment ?? 1,
            CompanyFinanceTechnology(id, studio, through).Where(t => !t.OpenSource).Sum(t => t.AnnualLicenseRevenue),
            distressed || account.Phase != CompanyFinancePhase.Healthy);
    }

    internal CompanyEquityQuote QuoteCompanyEquity(int id, CompanyEquityRound round, double fraction)
    {
        if (!CanFinanceCompany(id, out var studio) || (studio?.IsListed ?? _devMgr.IsListed) ||
            (id == 0 ? _issuer.Pending != IssuerBook.Application.None : HasStudioOffering(id))) return null;
        var book = GetCompanyFinance(id);
        if (!book.CanRaiseCapital || !CompanyFinanceRules.Eligible(round, studio?.EmployeeCount ?? _empMgr.Employees.Count, fraction) ||
            (book.RaisedRounds & (1 << (int)round)) != 0 || !F22RoundUnderwritten(studio, round)) return null;
        double value = CompanyEquityValue(id, studio);
        int total = studio == null ? IssuerShares : StudioPlacementBase(studio);
        int issued = CompanyFinanceRules.NewShares(total, fraction);
        double gross = issued > 0 ? value * issued / total : 0;
        if (!double.IsFinite(gross) || gross is <= 0 or > 1e15) return null;
        decimal proceeds = decimal.Round((decimal)gross, 2);
        return proceeds > 0 ? new(round, value, fraction, proceeds) : null;
    }

    internal bool TryRaiseCompanyEquity(int id, CompanyEquityRound round, double fraction)
    {
        var quote = QuoteCompanyEquity(id, round, fraction);
        if (quote == null || !CanFinanceCompany(id, out var studio) || !CorporatePlacementApproved(studio, fraction, quote.Proceeds) ||
            Industry.F22EquityApplications.ContainsKey(id) || id == 0 && (_closingMonth || ModDecisionReadOnly)) return false;
        Industry.F22EquityApplications[id] = new(round, fraction, GameMonth, F22NextEquityWindow);
        return true;
    }

    internal bool TryIssueCompanyFundEquity(int companyId, double fraction, decimal proceeds, out int shares)
    {
        shares = 0;
        return proceeds > 0 && CanFinanceCompany(companyId, out var studio) && GetCompanyFinance(companyId).CanRaiseCapital &&
            IssueFinanceEquity(companyId, studio, fraction, proceeds, 1, out shares);
    }

    internal bool TryRetireCompanyFundEquity(int companyId, int shares)
    {
        if (shares <= 0 || !CanFinanceCompany(companyId, out var studio) || GetCompanyFinance(companyId).FundShares < shares) return false;
        var book = CompanyFinanceBook(companyId);
        if (studio == null) _devMgr.SharesOutstanding -= shares;
        else {
            int held = studio.Shareholders.GetValueOrDefault(StudioShares.Institution);
            if (shares > held) return false;
            if (shares == held) studio.Shareholders.Remove(StudioShares.Institution);
            else studio.Shareholders[StudioShares.Institution] = held - shares;
            studio.SharesOutstanding -= shares;
        }
        book.FundShares -= shares;
        return true;
    }

    private bool IssueFinanceEquity(int id, AIStudio studio, double fraction, decimal cash, int kind, out int shares)
    {
        int existing = studio == null ? IssuerShares : StudioPlacementBase(studio);
        shares = CompanyFinanceRules.NewShares(existing, fraction);
        if (shares <= 0 || kind != 2 && !CorporatePlacementApproved(studio, fraction, cash)) return false;
        var account = CompanyFinanceBook(id);
        if (cash > 0) {
            if (studio == null) {
                if (!_res.PostExactCorporateCash(cash, "stock", kind == 1 ? null : "industry.company_finance.equity_inflow")) return false;
            } else {
                studio.OpenOperatingBooks(StudioPostingMonth);
                studio.PostCash((double)cash, StudioCashKind.ShareIssue, "company-finance-equity", exact: cash);
            }
        }
        if (studio == null) _devMgr.SharesOutstanding = existing + shares;
        else {
            if (studio.Shareholders.Count == 0) studio.Shareholders[StudioShares.Founder] = existing;
            string holder = kind == 2 ? StudioShares.Creditors : StudioShares.Institution;
            studio.Shareholders[holder] = studio.Shareholders.GetValueOrDefault(holder) + shares;
            studio.SharesOutstanding = existing + shares;
        }
        if (kind == 0) account.PrivateShares += shares;
        if (kind == 1) account.FundShares += shares;
        if (kind == 2) account.CreditorShares += shares;
        _companyListNeedRebuild = true;
        return true;
    }

    internal bool TryIssueCompanyBond(int id, decimal principal, int months)
    {
        if (principal is <= 0 or > 1_000_000_000_000_000m || !CanFinanceCompany(id, out var studio) ||
            !GetCompanyFinance(id).CanRaiseCapital || !F22PrivateEquityDebtAllowed(id, studio, (double)principal) ||
            !CompanyFinanceRules.CanIssueBond(studio?.EmployeeCount ?? _empMgr.Employees.Count, months)) return false;
        double compliance = studio == null ? PlayerBondCompliance() : RivalBondCompliance(id, studio);
        decimal benchmark = F21BankBenchmark(studio == null ? EconomyHome : BankArea(studio.Name));
        var bond = new CompanyBond(principal, CompanyFinanceRules.BondRate(benchmark, compliance), months, GameMonth);
        double cap = ReadCorporateDebtCapacity(id, studio, (double)bond.AnnualRate, months, true, 1e15).MaximumNewDebt;
        if ((double)principal > cap) return false;
        if (studio == null) {
            if (!_res.PostExactCorporateCash(principal, "company_bond_draw", "industry.company_finance.bond_inflow")) return false;
        } else {
            studio.OpenOperatingBooks(StudioPostingMonth);
            studio.PostBankCash(principal, StudioCashKind.Loan);
        }
        CompanyFinanceBook(id).Bonds.Add(bond);
        return true;
    }

    private double PlayerBondCompliance() => _devMgr.IsListed ? GetCompanyFinance().BondCompliance : 0;
    private double RivalBondCompliance(int id, AIStudio studio) => studio.IsListed ? GetCompanyFinance(id).BondCompliance : 0;

    private bool PlayerCompanyListingReady(IssuerBook.Size size, decimal? percent)
    {
        if (!GetCompanyFinance().CanRaiseCapital) return false;
        int through = Math.Min(IssuerMonth, KernelLastStatement?.Month ?? 0);
        through -= through % 3;
        int issued = _issuer.FirstListed == 0 ? IssuerIssueSize(IssuerShares, size, percent) : 0;
        return CompanyFinanceRules.EnoughPublicFloat(IssuerPublicShares + issued, IssuerShares + issued) &&
            CompanyFinanceRules.ProfitableQuarters(FinancePeriods(null, through), through);
    }

    private bool RivalCompanyListingReady(AIStudio studio, int issued, int total)
    {
        int id = CompetitorCompanyId(studio.Name);
        int through = Math.Min(IssuerMonth, KernelLastStatement?.Month ?? 0);
        through -= through % 3;
        return GetCompanyFinance(id).CanRaiseCapital && GetCompanyFinance(id).LastObserved >= 0 &&
            CompanyFinanceRules.EnoughPublicFloat(studio.Shareholders.GetValueOrDefault(StudioShares.Public) + issued, total) &&
            CompanyFinanceRules.ProfitableQuarters(FinancePeriods(studio, through), through);
    }

    private void SettleCompanyBonds(int id, AIStudio studio, bool divestment = false)
    {
        var book = GetCompanyFinance(id);
        if ((!divestment && book.Frozen) || book.Bonds.Count == 0) return;
        if (!divestment) BillUnpaidCompanyBonds(book);
        for (int i = 0; i < book.Bonds.Count; i++) {
            var original = book.Bonds[i];
            var due = divestment ? original with { Due = original.Principal } : original;
            decimal claim = due.Due + due.DueInterest;
            if (claim <= 0) continue;
            decimal cash = studio == null ? _res.AvailableForBank(claim) : Math.Min(studio.Wallet.Available, claim);
            decimal interest = Math.Min(due.DueInterest, cash), capital = cash - interest;
            if (cash > 0) {
                if (studio == null) {
                    if (!_res.SpendBankPayment(new(capital, interest), "company_bond_payment")) continue;
                } else {
                    studio.PostBankCash(-interest, StudioCashKind.Interest);
                    studio.PostBankCash(-capital, StudioCashKind.Principal);
                }
            }
            if (due.Principal == capital) { book.Bonds.RemoveAt(i--); continue; }
            book.Bonds[i] = due with { Principal = due.Principal - capital, DueInterest = due.DueInterest - interest,
                Due = divestment ? Math.Max(0, original.Due - capital) : due.Due - capital,
                Months = !divestment && cash == claim ? due.Months - 1 : due.Months };
        }
    }

    internal IReadOnlyList<CompanyCollateral> CompanyCollateralList(int id = 0)
    {
        if (!HasIndustryCampaign || id != 0 && !CanFinanceCompany(id, out _)) return Array.Empty<CompanyCollateral>();
        var list = new List<CompanyCollateral>();
        void Add(CompanyCollateralKind kind, string key, double basis) {
            double value = CompanyFinanceRules.CollateralValue(kind, basis);
            if (value > 0) list.Add(new(kind, key, value));
        }
        AIStudio studio = null;
        if (id == 0) {
            Add(CompanyCollateralKind.Building, "campus", Estate.RealEstateNav(CR, GameMonth));
            var lineIds = Hardware.Lines.Select(l => l.CapitalId).Where(n => n > 0).ToHashSet();
            foreach (var asset in Kernel.Finance.Assets) Add(lineIds.Contains(asset.Owner) ? CompanyCollateralKind.ProductionLine : CompanyCollateralKind.Equipment,
                $"capital/{asset.Owner}/{asset.Start}", Kernel.Finance.CarryingValue(KernelRules, asset, GameMonth));
            foreach (var asset in Empire.Assets) Add(CompanyCollateralKind.Equipment, "division-equipment", EmpireState.BookValue(asset, GameMonth));
            Add(CompanyCollateralKind.Inventory, "warehouse", KernelInventory());
        } else {
            studio = RivalStudio(CourtName(id));
            var firm = FindRivalFirm(studio.Name);
            Add(CompanyCollateralKind.Inventory, "warehouse", StudioInventoryBasis(firm?.Manufacturing));
            if (firm != null) foreach (var line in firm.DivestedLines) Add(CompanyCollateralKind.ProductionLine, "production-line", CourtLineValue(line).Book);
        }
        foreach (var tech in CompanyFinanceTechnology(id, studio))
            if (!tech.OpenSource && tech.AnnualLicenseRevenue > 0) Add(CompanyCollateralKind.LicensedIp, tech.Id, tech.CollateralReceipts ?? tech.AnnualLicenseRevenue);
        return list;
    }
}

public partial class IndustryCampaignData
{
    public Dictionary<int, List<CompanyTechnologyValue>> CompanyFinanceTechnology { get; set; } = new();
}
