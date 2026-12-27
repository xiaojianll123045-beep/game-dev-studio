using System;
using System.Linq;

public partial class GameManager
{
    // Billed principal is already in Loan.Principal. Only its accrued interest is additional debt.
    private double IndustryCompanyDebt => (double)Loan.GetEarlyPayoff() + CapitalPayables + (_exchange?.Debt ?? 0) + (_exchange?.S.ShortDebt ?? 0) + (_exchange?.ShortMarketLiability ?? 0)
        + (double)(GetCompanyFinance().BondPrincipal + GetCompanyFinance().BondInterestDue)
        + Crisis.Deals.Sum(deal => (double)deal.Principal) + Frontiers.PledgedReceipts + Hardware.DepreciationDue + Empire.RescueDebt + Estate.Sites().Sum(s=>s.Lien) + (double)B12PlayerIncomeTaxDue;

    private decimal B12PlayerIncomeTaxDue => Math.Max(0, Empire.IncomeTaxAccount?.Balance ?? Empire.CorporateTaxPayable);
    private double B12PlayerDealerReceivables => B12DealerFinance.B12NetReceivables(Channels);

    private double CapitalSecurities => _exchange?.PortfolioAssets ?? 0;
    private double CapitalPayables => Industry.Warehouse.Due + SeniorDue + (double)OperatingCompany.AdministrativeDue + (double)Crisis.UnpaidMediaCost + Engineering.ContractArrears + Empire.Arrears
        + ServiceBook.Contracts.Values.Sum(c => (double)c.Arrears) + HardwareWarrantyLiability;
    private double ContractedCapitalInterest => Estate.Sites().Sum(s=>s.Lien*s.LienRate) + Loan.ContractInterestRemaining() + GetCompanyFinance().Bonds.Sum(b => (double)(b.Principal * b.AnnualRate)) + (_exchange?.AnnualBorrowCost ?? 0);
    private double DivisionBookValue(int month) => Empire.Assets.Sum(asset => EmpireState.BookValue(asset, month)) + Estate.Book(CR,month) + HeatBook.Book(month) + (double)CompanyEquipmentBook(month);

    // The investment register retains leasehold improvements and instruments at historical cost.
    private double CampusCollateralAdjustment(int month) => Estate.RealEstateNav(CR, month) - Estate.Book(CR, month);
    private double CompanyCollateralAdjustment(int month) => CampusCollateralAdjustment(month)
        + (double)(CompanyEquipmentCollateral(month) - CompanyEquipmentBook(month)) + F21LicensedCollateral(0, null) - B12PlayerDealerReceivables;
    private double CapitalOperatingAssets => Kernel.Finance.Assets.Sum(a => Kernel.Finance.CarryingValue(KernelRules, a, KernelLastStatement?.Month ?? Kernel.Month)) + DivisionBookValue(GameMonth) + KernelInventory() + B12PlayerDealerReceivables;

    private (double Cap, double Rate, double Credit, bool Stop, bool CoverageBreach) CapitalQuote(double draw) =>
        BusinessCapitalQuote(Kernel.Finance, KernelLastStatement?.Month ?? Kernel.Month, CapitalOperatingAssets,
            _res.Money + CapitalSecurities, IndustryCompanyDebt, ContractedCapitalInterest, Empire.RescueDebt, draw, CompanyCollateralAdjustment(GameMonth));

    private static (double Cap,double Rate,double Credit,bool Stop,bool CoverageBreach) BusinessCapitalQuote(IndustryKernelFinance accounts,
        int month, double assets, double liquidity, double debt, double interest, double floating, double draw, double collateral) =>
        accounts.Quote(KernelRules, month, assets, liquidity + draw, debt + draw, interest, floating + draw * 6.5 / 12, collateral);

    private static double AvailableBankCredit(double credit, double debt, bool stop, bool priorBreach) =>
        stop || priorBreach ? 0 : Math.Max(0, credit - debt);

    private (double Available, double AnnualRate)? UnderwriteIndustryLoan(float amount) =>
        UnderwriteIndustryLoan(amount, LoanSystem.MaximumTermMonths);

    private (double Available, double AnnualRate)? UnderwriteIndustryLoan(float amount, int months,
        Func<float, (double Available, double AnnualRate)?> bank = null, bool floating = false, bool level = true)
    {
        if (!HasIndustryCampaign) return null;
        if (_res == null || _gameOver || GetCompanyFinance().StopsNewBankLoans || IndustryKernelHalted || !float.IsFinite(amount) || amount < 0 ||
            !F22PrivateEquityDebtAllowed(0, null, amount))
            return (0, KernelRules.MaxRate);
        var terms = CapitalQuote(amount);
        double available = AvailableBankCredit(terms.Credit * F22VentureCreditFactor(0), IndustryCompanyDebt - (double)(GetCompanyFinance().BondPrincipal + GetCompanyFinance().BondInterestDue), terms.Stop, KernelLastStatement?.CoverageBreach == true);
        var regional=EconomicRegion(EconomyHome.ToString());
        double rate = RegionalCapitalRate(terms.Rate);
        double collateral = available * (double)(regional?.CreditEase ?? 1) * OpeningBusinessCreditMultiplier;
        if (bank?.Invoke(amount) is {} offer) {
            collateral = Math.Min(collateral, offer.Available);
            rate = offer.AnnualRate;
        }
        double cap = ReadCorporateDebtCapacity(0, null, rate, months, false, collateral, floating, level).MaximumNewDebt;
        return (cap, rate);
    }

    internal bool FundStudioLoan(float amount, float maximum, float? quotedRate = null, int months = 12,
        Func<float, (double Available, double AnnualRate)?> underwrite = null, bool floating = false)
    {
        if (_gameOver || _res == null || !ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem) || amount <= 0 ||
            !float.IsFinite(_res.Money + amount) || _res.Money + amount == _res.Money) return false;
        (double Available, double AnnualRate)? VerifyCapacity(float draw) =>
            UnderwriteIndustryLoan(draw, months, underwrite, floating, level: underwrite != null);
        if (!Loan.TakeLoan(amount, maximum, quotedRate, months, HasIndustryCampaign ? VerifyCapacity : underwrite,
            levelPayments: HasIndustryCampaign && underwrite != null)) return false;
        if (floating && HasIndustryCampaign) Loan.SetFloatingRate(RegionalBankBenchmark);
        // A newly signed contract has no opening accrued interest, even on the first observed close of an old slot.
        if (HasIndustryCampaign) Kernel.Finance.PriorInterestDue ??= 0;
        _res.EarnMoney(amount, "loan");
        if (HasIndustryCampaign) PostPlayerPrincipal("loan", WorldEconomy.Credit.Book(drawn: Loan.ExactPrincipal));
        ScheduleDmPlayerBankDue();
        return true;
    }

    private bool PayOffStudioLoan(float payoff)
    {
        if (PlayerFinanceFrozen || !_res.SpendMoney(payoff, "loan_payoff")) return false;
        if (HasIndustryCampaign) PostPlayerPrincipal("loan_payoff", WorldEconomy.Credit.Book(repaid: Loan.ExactPrincipal,
            prepaid: Loan.ExactPrincipal - Loan.BilledPrincipal));
        Loan.PayOff();
        ScheduleDmPlayerBankDue();
        return true;
    }

    private int _capitalEquipmentOwner;

    private IndustryKernelAssetKind _capitalEquipmentKind = IndustryKernelAssetKind.Equipment;

    private int? _capitalEquipmentLife;
    private bool _capitalOpticalTooling;

    private bool SpendEquipment(double price, int owner, IndustryKernelAssetKind kind = IndustryKernelAssetKind.Equipment,
        int? remainingLifeMonths = null, bool opticalTooling = false)
    {
        int previous = _capitalEquipmentOwner;
        var previousKind = _capitalEquipmentKind;
        var previousLife = _capitalEquipmentLife;
        bool previousOptical = _capitalOpticalTooling;
        _capitalEquipmentLife = remainingLifeMonths;
        _capitalOpticalTooling = opticalTooling;
        _capitalEquipmentKind = kind;
        _capitalEquipmentOwner = owner;
        try { return HardwareSpend(price, "factory"); }
        finally {
            _capitalEquipmentOwner = previous; _capitalEquipmentKind = previousKind;
            _capitalEquipmentLife = previousLife; _capitalOpticalTooling = previousOptical;
        }
    }

    private bool InvestInLine(IndustryHardwareLine line, double price, bool opticalTooling = false)
    {
        int id = line.CapitalId != 0 ? line.CapitalId : checked(Kernel.Finance.LastLineId + 1);
        if (!SpendEquipment(price, id, opticalTooling: opticalTooling)) return false;
        line.CapitalId = id;
        Kernel.Finance.LastLineId = Math.Max(id, Kernel.Finance.LastLineId);
        return true;
    }

    private void SellCapitalEquipment(int owner, float proceeds, string category, string detail, string reason)
    {
        Kernel.Finance.RetireEquipment(KernelRules, owner, KernelLastStatement?.Month ?? Kernel.Month);
        float opening = _res.Money;
        _res.EarnMoney(proceeds, category, detail, reason);
        Kernel.Finance.Pending.DisposalProceeds += _res.ExactCash == null ? (double)(opening + proceeds) - opening : proceeds;
    }

    internal void RecordKernelCash(ResourceManager.CashEntry entry, double previous)
    {
        if (!HasIndustryCampaign || Industry?.Kernel == null) return;
        double delta = entry.BankPayment is {} bank ? -(double)bank.Total : entry.ExactPosting is {} exact ? (double)exact : entry.ExactBalance == null ? entry.Balance - previous : entry.Amount;
        ObservePlayerRevenue(entry, delta);
        if (entry.Category == "input_vat" && delta > 0) Kernel.Finance.Pending.InputVatRecovered += delta;
        if (delta < 0 && entry.Category == "research" && entry.ReasonKey == "industry.tech.tx.prototype")
            F21RecordResearch(null, "portfolio/prototypes", -(decimal)delta);
        if (entry.Category == "insurance_recovery") Kernel.Finance.Pending.InsuranceRecovery += delta;
        double principal = entry.Category switch {
            "campus_deposit" when delta < 0 => -delta,
            "company_bond_draw" or "loan" or "ipo" or "acquisition" or "stock" or "office_resale" or "corporate_dividend" or "corporate_recovery" when delta > 0 => delta,
            "cash_adjustment" or "founder_funding" => Math.Abs(delta),
            "buy_stock" or "corporate_investment" or "company_equipment" or "dividend" when delta < 0 => -delta,
            "loan" when delta < 0 && entry.ReasonKey == "industry.crisis.repayment" => -delta,
            "company_bond_payment" when delta < 0 => (double)(entry.BankPayment?.Capital ?? 0),
            "loan_payoff" when delta < 0 => (double)(entry.BankPayment?.Capital ?? Loan.ExactPrincipal),
            "loan_payment" when delta < 0 => (double)(entry.BankPayment?.Capital ?? Loan.QuotePayment((decimal)-delta).Capital), _ => 0 };
        if (entry.Category == "company_equipment" && delta < 0) Kernel.Finance.Pending.ClassifiedLabEquipment -= delta;
        IndustryKernelAssetKind? asset = entry.ReasonKey switch {
            "industry.hardware.cash.engineering" when entry.Category != "industry_development" && !string.IsNullOrEmpty(entry.Detail) => IndustryKernelAssetKind.Equipment,
            "industry.hardware.cash.factory" => _capitalEquipmentKind,
            _ => null };
        bool recurring = entry.Category is "subscription" or "server_hosting" || entry.ReasonKey is "industry.hardware.cash.packin" or "industry.commerce.income.subscription" or "industry.commerce.income.cloud";
        var interest = delta < 0 && entry.Category is ("loan_payment" or "loan_payoff" or "company_bond_payment") ? -delta - principal : 0;
        Kernel.Finance.Post(KernelNextBookMonth, previous, delta, principal, recurring, interest, asset,
            asset.HasValue ? _capitalEquipmentOwner : 0, _capitalEquipmentLife, _capitalOpticalTooling);
    }

    private bool PayDivisionCash(double amount, string category)
    {
        if (!double.IsFinite(amount) || amount < 0 || GovernanceCash < amount) return false;
        if (category != "division_capex") return _res.SpendMoney((float)amount, category);
        float cash = _res.Money;
        if (!_res.SpendMoney((float)amount, "corporate_investment")) return false;
        // Posting uses the wallet's float precision. PendingCapex includes earlier purchases from pre-upgrade saves.
        var journal = Kernel.Finance.Pending;
        journal.DivisionCapex = (journal.DivisionCapex ?? Empire.PendingCapex) + (_res.ExactCash == null ? (double)cash - (cash - (float)amount) : (float)amount);
        return true;
    }

    private void ReceiveEmpireSoftwareSettlement(double combined, double productSales) =>
        ReceiveDivisionCash(combined, "software", 1, Math.Clamp(productSales / combined, 0, 1));

    private void ReceiveDivisionCash(double amount, string category) => ReceiveDivisionCash(amount, category, 0, 1);

    private void ReceiveDivisionCash(double amount, string category, double enjoinableShare, double operatingShare)
    {
        float cash = _res.Money;
        if (category == "division_sale") {
            if (!_res.PostExactCorporateCash((decimal)amount, "stock")) throw new InvalidOperationException("Division sale posting failed");
            Kernel.Finance.Pending.DisposalProceeds += amount;
            return;
        }
        _res.EarnMoney((float)amount, category, null, null, enjoinableShare, operatingShare);
        if (category != "software" || amount <= 0) return;
        double recurring = Empire.LastCloudSales + Empire.Products.Where(p => p.Model is EmpireModel.SaaS or EmpireModel.WebApps or EmpireModel.MaaS).Sum(p => p.LastSales);
        Kernel.Finance.Pending.Recurring += (_res.ExactCash == null ? (double)(cash + (float)amount) - cash : (float)amount) * Math.Clamp(recurring / amount, 0, 1);
    }

    private double RegionalBankBenchmark => (double)F21BankBenchmark(EconomyHome);

    private decimal F21BankBenchmark(WorldEconomy.Area area) => EconomicRegion(area.ToString())?.NextAnnualLoanRate ??
        EconomyRules.Monetary?.Neutral(area, _calendar.StartYear, EconomyRules.BaseAnnualRate) ?? EconomyRules.BaseAnnualRate;
    private double RegionalCapitalRate(double companyRate) => RegionalBankBenchmark + Math.Max(0, companyRate - KernelRules.BaseRate);

    private EmpireValuation CapitalDivisionValuation()
    {
        var q = CapitalQuote(0);
        var statements = Kernel.Finance.Statements.TakeLast(12).Where(s => s.Month > (KernelLastStatement?.Month ?? Kernel.Month) - 12);
        double nav = CapitalOperatingAssets + Kernel.Finance.Development.BookValue + CampusCollateralAdjustment(GameMonth) + _res.Money + CapitalSecurities - IndustryCompanyDebt;
        nav += (double)DmCoreRestrictedAssets(PlayerTechCompany);
        return new(statements.Sum(s => s.Income), Kernel.Finance.RollingEbitda.Sum(), statements.Sum(s => s.Profit),
            Math.Max(0, nav), q.Cap, q.Credit, RegionalCapitalRate(q.Rate), q.Stop);
    }

    private void CloseCapitalBooks()
    {
        int month = GameMonth;
        if (KernelLastStatement?.Month >= month) return;
        // The division register owns its asset lots and removes them upon sale. Take its carrying value once.
        // Empire closes during the following organization phase, so its unclosed investing outlays belong here.
        double capex = Kernel.Finance.Pending.DivisionCapex ?? Empire.PendingCapex;
        double depreciation = Empire.Assets.Sum(asset => EmpireState.BookValue(asset, month - 1) - EmpireState.BookValue(asset, month))
            + (double)CompanyEquipmentDepreciation(month);
        depreciation += Estate.MonthlyDepreciation(CR, month) + HeatBook.Depreciation(month);
        var finance = Kernel.Finance;
        double purchasedEquipment = _res.Cashbook.Where(e => e.Category == "company_equipment" && e.Amount < 0 &&
            (e.AccountingMonth ?? PostingMonth(e.Day)) == month).Sum(e => (double)(e.ExactPosting ?? (decimal)e.Amount) * -1);
        finance.Pending.FinancingOut += Math.Clamp(purchasedEquipment - finance.Pending.ClassifiedLabEquipment, 0, Math.Max(0, capex));
        // For pre-ledger saves the opening payable balance predates our first observed accrual.
        if (Kernel.FirstObserved > 1 && finance.Statements.Count == 0)
        {
            finance.PriorPayables ??= CapitalPayables;
            finance.PriorInterestDue ??= Loan.DueInterest;
        }
        if (Kernel.FirstObserved <= 1) finance.PriorDivisionAssets ??= 0;
        ResumeF21PriorityBills();
        ClosePlayerWarehouse();
        PayCompanyAdministrativeCosts();
        // The saved operating-payables baseline excludes legacy line debt. Only this month's
        // observed repayment belongs on the opening side of the accrual adjustment. Close
        // records the ordinary closing payables as the baseline again for the following month.
        if (Hardware.LastMonth == month && Hardware.LastLineFees > 0)
            finance.PriorPayables = (finance.PriorPayables ?? 0) + Hardware.LastLineFees;
        var trade = F21CloseInputVat(null, finance.Pending.TradeTaxes ?? new());
        var development = F21CloseDevelopment(month);
        var row = finance.Close(KernelRules, month, _res.Money, IndustryCompanyDebt, KernelInventory(),
            capex, DivisionBookValue(month), depreciation, ContractedCapitalInterest, Empire.RescueDebt, CapitalPayables, Loan.DueInterest + (double)GetCompanyFinance().BondInterestDue, CapitalSecurities,
            Industry.Warehouse.Expense(month,month), Industry.Warehouse.CashPaid(month), Industry.Warehouse.Due, CompanyCollateralAdjustment(month),
            profit => CloseCorporateTax(month, profit), () => _res.Money, Empire.PendingCustomsDuty,
            Channels.F13Wholesale.Where(r => r.Month == month).Sum(r => r.Revenue),
            Channels.Payments.Where(r => r.Month == month && r.Accrued).Sum(r => r.Amount - (double)r.ForeignExchangeGain),
            Channels.F13BadDebts.Where(r => r.Month == month).Sum(r => r.Amount), B12PlayerDealerReceivables, development,
            B12ClosingDebt: () => IndustryCompanyDebt, restrictedAssets: DmCoreRestrictedAssets(PlayerTechCompany));
        var tax = Empire.IncomeTaxAccount;
        row = row with { TaxDetails = trade with { LossCarryforward = tax.RemainingLoss,
            CurrentYearLoss = tax.CurrentYearLoss, PrepaidIncomeTax = Math.Max(0, -tax.Balance), ResearchTaxSavings = tax.ResearchTaxSavings, CustomsDuty = row.CustomsDuty } };
        finance.Statements[^1] = row;
        Empire.ApplyClosedTax(row);
        if (Empire.Find(EmpireKind.Fab) is { PendingWorkoutSale: true } fab) SellWorkoutFab(fab);
        RecordPlayerCompanyLicenseReceipts(row);
    }

    private string CapitalReportText()
    {
        if (KernelLastStatement is not {} row) return "";
        return "\n" + BusinessText($"第 {row.Month} 月结账", Loc.InlineFormat($"Month {row.Month} close")) +
            "\n" + BusinessText("期初现金 / 现金流入 / 现金流出 / 期末现金", "Opening cash / receipts / payments / closing cash") +
            $"   ¥{row.Opening:N0} / {row.Receipts:N0} / {row.Payments:N0} / {row.Closing:N0}" +
            "\n" + BusinessText("资本支出 / 经营支出 / 折旧 / 净利", "CapEx / operating expenses / depreciation / profit") +
            $"   ¥{row.Capex:N0} / {row.OperatingExpense:N0} / {row.Depreciation:N0} / {row.Profit:N0}" +
            "\n" + BusinessText("经营收入 / 利息 / 资产处置损益 / 融资净流入", "Operating revenue / interest / disposal gain / net financing") +
            $"   ¥{row.Income:N0} / {row.Interest:N0} / {row.DisposalGain:N0} / {row.Financing:N0}" +
            $"\n{Loc.Tr("world_economy.tax.income")} ¥{row.IncomeTax:N2} · {Loc.Tr("world_economy.tax.paid")} ¥{row.IncomeTaxPaid:N2} · {Loc.Tr("world_economy.tax.customs")} ¥{row.CustomsDuty:N2}" +
            "\n" + BusinessText("市值 / 债务 / 年利率", "Equity value / debt / annual rate") +
            $"   ¥{row.MarketCap:N0} / {row.Debt:N0} / {row.Rate:P2}" +
            (row.InsuranceRecovery > 0 ? "\n" + InsuranceName("insurance_recovery") + $"   ¥{row.InsuranceRecovery:N2}" : "") +
            (row.WarehouseExpense + row.WarehousePaid + row.WarehousePayable > 0 ?
                "\n" + BusinessText("成品仓储费 / 实付 / 应付余额", "Finished goods storage / paid / payable") +
                $"   ¥{row.WarehouseExpense:N2} / {row.WarehousePaid:N2} / {row.WarehousePayable:N2}" : "") +
            (row.StopLending ? "   · " + BusinessText("银行停贷", "Lending suspended") : "");
    }
}
