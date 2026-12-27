using System;
using System.Collections.Generic;
using System.Linq;

public enum IndustryKernelAssetKind { Cleanroom, Equipment, Packaging, Datacenter, Gpu }
public enum IndustryBasisSource { LegacyPool, Posted, MatchedReceipt, Estimated }
internal static class IndustryStatementAmounts
{
    internal static double InventoryChange(double closing, double? opening) => closing - (opening ?? closing);
}

public sealed record IndustryKernelAsset(IndustryKernelAssetKind Kind, int Start, double Cost, int Owner = 0,
    IndustryBasisSource Source = IndustryBasisSource.LegacyPool, int ReceiptDay = 0, double ReceiptAmount = 0)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool OpticalTooling { get; init; }
    public int? RemainingLifeMonths { get; init; }
    internal int LifeMonths(IndustryKernelRules rules) => RemainingLifeMonths ?? (int)rules.AssetLifeYears[(int)Kind]*12;
}
public sealed record IndustryBasisVoucher(int Owner, int Start, double OriginalCost, IndustryBasisSource Source,
    int ReceiptDay, int RecordedMonth, double CarryingValue, bool Disposed, double ReceiptAmount = 0);
internal sealed record IndustryBasisOwner(int Owner, int? FirstClose, double Weight, bool PreviouslySold = false);
internal sealed record IndustryBasisReceipt(int Day, double Paid);

public sealed record IndustryKernelStatement(int Month, double Opening, double Closing, double Receipts, double Payments,
    double Financing, double Capex, double InventoryChange, double Depreciation, double Income, double Profit,
    double Assets, double MarketCap, double Rate, double Credit, bool StopLending)
{
    public decimal IncomeTax { get; init; }
    public decimal IncomeTaxPaid { get; init; }
    public decimal CustomsDuty { get; init; }
    public FixF21TaxStatement TaxDetails { get; init; } = new();
    public FixF21DevelopmentPeriod Development { get; init; } = new();
    public double Debt { get; init; }
    public decimal RestrictedAssets { get; init; }
    public double OperatingExpense { get; init; }
    public double InsuranceRecovery { get; init; }
    public double WarehouseExpense { get; init; }
    public double WarehousePaid { get; init; }
    public double WarehousePayable { get; init; }
    public double DealerReceivable { get; init; }
    public double WholesaleRevenue { get; init; }
    public double DealerBadDebt { get; init; }
    public double Interest { get; init; }
    public double DisposalGain { get; init; }
    public bool CoverageBreach { get; init; }
}
public sealed partial class IndustryKernelJournal
{
    public double? Opening { get; set; }
    public double InsuranceRecovery { get; set; }
    public double Receipts { get; set; }
    public double Payments { get; set; }
    public double FinancingIn { get; set; }
    public double FinancingOut { get; set; }
    public double Capex { get; set; }
    public double ConvertedPayables { get; set; }
    public double ConvertedInterest { get; set; }
    public double InterestAccrual { get; set; }
    public double ComputerInventoryTransfer { get; set; }
    public double DisposedBasis { get; set; }
    public double DisposalProceeds { get; set; }
    public double? DivisionCapex { get; set; }
    public decimal EligibleResearch { get; set; }
    public FixF21TaxStatement TradeTaxes { get; set; }
    public double ClassifiedLabEquipment { get; set; }
    public double InputVatPaid { get; set; }
    public double InputVatRecovered { get; set; }
    public double Recurring { get; set; }
    public double Interest { get; set; }
}
public sealed class IndustryKernelFinance
{
    public List<IndustryKernelAsset> Assets { get; set; } = [];
    public FixF21DevelopmentLedger Development { get; set; } = new();
    public List<IndustryKernelStatement> Statements { get; set; } = [];
    public IndustryKernelJournal Pending { get; set; } = new();
    public int LastLineId { get; set; }
    public bool LegacyBasisAllocated { get; set; }
    public List<IndustryBasisVoucher> BasisVouchers { get; set; } = [];
    public double? PriorDivisionAssets { get; set; }
    public double? PriorPayables { get; set; }
    public double? PriorInterestDue { get; set; }
    public double? PriorInventory { get; set; }
    public double[] RollingIncome { get; set; } = new double[36];
    public double[] RollingEbitda { get; set; } = new double[12];
    public double[] RollingRecurring { get; set; } = new double[12];
    public double[] RollingCoreProfit { get; set; } = new double[12];

    // Record an actual transfer exactly once. The asset basis uses the real posted delta, including float cash precision.
    internal void Post(int nextClose, double previous, double delta, double principal, bool recurring, double interest, IndustryKernelAssetKind? asset, int owner = 0,
        int? remainingLifeMonths = null, bool opticalTooling = false)
    {
        var p = Pending;
        p.Opening ??= previous;
        if (delta > 0) { p.Receipts += delta; p.FinancingIn += principal; if (recurring) p.Recurring += delta; }
        else { p.Payments -= delta; p.FinancingOut += principal; p.Interest += interest; }
        if (asset is not { } kind || delta >= 0) return;
        p.Capex -= delta;
        int last = Assets.FindLastIndex(a => a.Start == nextClose && a.Kind == kind && a.Owner == owner && a.Source == IndustryBasisSource.Posted
            && a.RemainingLifeMonths == remainingLifeMonths && a.OpticalTooling == opticalTooling);
        if (last < 0) Assets.Add(new(kind, nextClose, -delta, owner, IndustryBasisSource.Posted) { RemainingLifeMonths = remainingLifeMonths, OpticalTooling = opticalTooling });
        else Assets[last] = Assets[last] with { Cost = Assets[last].Cost - delta };
    }

    internal double CarryingValue(IndustryKernelRules rules, IndustryKernelAsset asset, int month)
    {
        int life = asset.LifeMonths(rules);
        return asset.Cost * Math.Clamp(1 - (month - asset.Start + 1d) / life, 0, 1);
    }

    internal void RetireEquipment(IndustryKernelRules rules, int owner, int lastClose)
    {
        if (owner == 0) {
            if (Assets.Any(a => a.Owner == 0 && a.Source == IndustryBasisSource.LegacyPool && a.Kind == IndustryKernelAssetKind.Equipment))
                throw new InvalidOperationException("Unassigned equipment must be migrated before sale");
            return;
        }
        foreach (var asset in Assets.Where(a => a.Owner == owner)) {
            double book = CarryingValue(rules, asset, lastClose);
            Pending.DisposedBasis += book;
            BasisVouchers.Add(new(owner, asset.Start, asset.Cost, asset.Source, asset.ReceiptDay, lastClose + 1, book, true, asset.ReceiptAmount));
        }
        Assets.RemoveAll(a => a.Owner == owner);
    }

    // Preserve each vintage and its remaining service life; no migration postings flow through the wallet.
    internal void AllocateLegacyLot(IndustryKernelRules rules, IndustryKernelAsset lot, int month,
        IReadOnlyList<IndustryBasisOwner> owners, IReadOnlyList<IndustryBasisReceipt> factory, double protectedCost)
    {
        int index = Assets.IndexOf(lot);
        if (index < 0 || lot.Owner != 0 || lot.Source != IndustryBasisSource.LegacyPool) throw new InvalidOperationException("Invalid legacy lot");
        double remaining = lot.Cost;
        double reserve = Math.Clamp(protectedCost, 0, remaining);
        var eligible = owners.Where(o => o.FirstClose == null || o.FirstClose <= lot.Start).OrderBy(o => o.Owner).ToArray();
        void Assign(IndustryBasisOwner owner, double cost, IndustryBasisSource source, int day, double paid) {
            cost = Math.Min(cost, remaining - reserve);
            if (cost <= 0) return;
            var split = lot with { Owner = owner.Owner, Cost = cost, Source = source, ReceiptDay = day, ReceiptAmount = paid };
            double book = CarryingValue(rules, split, month);
            BasisVouchers.Add(new(owner.Owner, lot.Start, cost, source, day, month, book, owner.PreviouslySold, paid));
            if (!owner.PreviouslySold) Assets.Add(split);
            remaining -= cost;
        }
        var matched = new HashSet<int>();
        var unassignedReceipts = factory.ToList();
        foreach (var receipt in factory) {
            // Anonymous wallet entries are exact only with a unique installation and matching amount in the same vintage.
            var match = eligible.Where(o => !matched.Contains(o.Owner) && (o.FirstClose == lot.Start || o.Owner < 0) &&
                Math.Abs(o.Weight - receipt.Paid) < .01).ToArray();
            if (match.Length != 1 || receipt.Paid > remaining - reserve || factory.Count(r => Math.Abs(r.Paid-receipt.Paid)<.01) != 1) continue;
            Assign(match[0], receipt.Paid, IndustryBasisSource.MatchedReceipt, receipt.Day, receipt.Paid);
            unassignedReceipts.Remove(receipt);
            matched.Add(match[0].Owner);
        }
        var pool = eligible.Where(o => !matched.Contains(o.Owner)).ToArray();
        if (pool.Length == 0) pool = eligible; // Improvements can share an acquisition vintage.
        double weight = pool.Sum(o => o.Weight);
        void Distribute(double amount, int day, double paid) {
            double left = Math.Min(amount, remaining - reserve), total = left;
            for (int i = 0; i < pool.Length && left > 0; i++) {
                double share = i == pool.Length - 1 ? left : Math.Min(left, total * (pool[i].Weight / weight));
                Assign(pool[i], share, IndustryBasisSource.Estimated, day, paid);
                left -= share;
            }
        }
        foreach (var receipt in unassignedReceipts) Distribute(receipt.Paid, receipt.Day, receipt.Paid);
        Distribute(remaining - reserve, 0, 0);
        if (remaining <= 0) Assets.RemoveAt(index);
        else Assets[index] = lot with { Cost = remaining };
    }

    internal IndustryKernelStatement Close(IndustryKernelRules r, int month, double cash, double debt, double inventory,
        double divisionCapex = 0, double divisionAssets = 0, double divisionDepreciation = 0,
        double? contractedInterest = null, double floatingDebt = 0, double operatingPayables = 0, double bankInterestDue = 0, double securities = 0,
        double warehouseExpense = 0, double warehousePaid = 0, double warehousePayable = 0, double collateralAdjustment = 0,
        Func<double, (decimal Assessed, decimal Paid)> settleTax = null, Func<double> closingCash = null, decimal customsDuty = 0, double wholesaleRevenue = 0, double dealerCollections = 0, double dealerBadDebt = 0, double dealerReceivable = 0, FixF21DevelopmentPeriod development = null,
        Func<double> B12ClosingDebt = null, decimal restrictedAssets = 0m)
    {
        var p = Pending;
        development ??= new();
        double basis = 0, depreciation = 0;
        for (int i = Assets.Count - 1; i >= 0; i--)
        {
            var a = Assets[i];
            int life = a.LifeMonths(r);
            int age = month - a.Start;
            if (age < 0) continue;
            depreciation += a.Cost / life;
            basis += a.Cost * (life - age - 1) / life;
            if (age + 1 == life) Assets.RemoveAt(i);
        }
        double inc = p.Receipts - p.FinancingIn - p.InsuranceRecovery - p.InputVatRecovered + wholesaleRevenue - dealerCollections;
        double stockChange = IndustryStatementAmounts.InventoryChange(inventory, PriorInventory);
        // Division capex has already passed through corporate_investment. Move it out of the financing column;
        // the division register owns its assets, including their derecognition on disposal.
        double financingOut = p.FinancingOut - divisionCapex - p.EquipmentEscrowCapex;
        double capex = p.Capex + divisionCapex + p.EquipmentEscrowCapex + development.Additions;
        double disposalCost = PriorDivisionAssets.HasValue ? Math.Max(0, PriorDivisionAssets.Value + divisionCapex - divisionDepreciation - divisionAssets) : 0;
        double operatingExpense = p.Payments - p.FinancingOut - p.Capex - p.Interest - stockChange - p.ComputerInventoryTransfer - development.Additions - p.InputVatPaid;
        // Unpaid bills are expenses when incurred. A repayment of previously recognized arrears is cash only.
        operatingExpense += operatingPayables - (PriorPayables ?? 0) + p.ConvertedPayables - p.InterestAccrual + dealerBadDebt;
        // Accepted survey and procurement services consume escrow funded through financing cash postings.
        operatingExpense += p.DmSurveyExpense + p.DmBusinessExpense;
        double interest = p.Interest + bankInterestDue - (PriorInterestDue ?? 0) + p.ConvertedInterest + p.InterestAccrual;
        depreciation += divisionDepreciation;
        basis += divisionAssets;
        double disposalGain = p.DisposalProceeds - p.DisposedBasis - disposalCost;
        double profit = inc - operatingExpense - interest - depreciation + disposalGain + p.InsuranceRecovery - development.Amortization - development.Impairment;
        int slot = (month - 1) % 12;
        RollingIncome[(month - 1) % RollingIncome.Length] = inc;
        RollingRecurring[slot] = p.Recurring;
        RollingCoreProfit[slot] = profit - disposalGain - p.InsuranceRecovery - p.Recurring;
        RollingEbitda[slot] = profit - disposalGain - p.InsuranceRecovery + depreciation + interest + development.Amortization + development.Impairment;
        // Assess on pre-tax accrual profit. Tax postings join the still-open ledger.
        var tax = settleTax?.Invoke(profit + development.TaxAdjustment) ?? default;
        cash = closingCash?.Invoke() ?? cash;
        debt = B12ClosingDebt?.Invoke() ?? debt;
        var v = Quote(r, month, basis + inventory + dealerReceivable, cash + securities, debt, contractedInterest, floatingDebt, collateralAdjustment);
        var line = new IndustryKernelStatement(month, p.Opening ?? cash, cash, p.Receipts, p.Payments, p.FinancingIn - financingOut - p.DisposalProceeds,
            capex, stockChange, depreciation, inc, profit - (double)tax.Assessed, basis + development.BookValue + dealerReceivable + (double)restrictedAssets, v.Cap, v.Rate, v.Credit, v.Stop) {
            RestrictedAssets = restrictedAssets,
            InsuranceRecovery = p.InsuranceRecovery, WarehouseExpense = warehouseExpense, WarehousePaid = warehousePaid, WarehousePayable = warehousePayable,
            IncomeTax = tax.Assessed, IncomeTaxPaid = tax.Paid, CustomsDuty = customsDuty,
            Debt = debt, OperatingExpense = operatingExpense, Interest = interest, DisposalGain = disposalGain,
            CoverageBreach = v.CoverageBreach, DealerReceivable = dealerReceivable,
            WholesaleRevenue = wholesaleRevenue, DealerBadDebt = dealerBadDebt, Development = development
        };
        Statements.Add(line);
        Pending = new();
        PriorInventory = inventory;
        PriorDivisionAssets = divisionAssets;
        PriorPayables = operatingPayables;
        PriorInterestDue = bankInterestDue;
        return line;
    }
    private double RollingIncomeForMonth(int month, int offset = 0)
    {
        double total = 0;
        for (int i = 0; i < 12; i++) total += RollingIncome[(month - 1 + 36 - i - offset) % 36];
        return total;
    }

    internal (double Cap, double Rate, double Credit, bool Stop, bool CoverageBreach) Quote(IndustryKernelRules r, int month, double nav, double cash, double debt,
        double? contractedInterest = null, double floatingDebt = 0, double collateralAdjustment = 0)
    {
        double income12 = RollingIncomeForMonth(month), old12 = RollingIncomeForMonth(month, 24);
        double growth = old12 > 0 && month >= 36 ? Math.Clamp(Math.Sqrt(income12 / old12), r.AssetFloor, 1 / r.AssetFloor) : 1;
        double pledge = Math.Max(0, nav + collateralAdjustment + cash - debt);
        return Value(r, RollingCoreProfit.Sum(), Math.Max(0, income12 - RollingRecurring.Sum()), RollingRecurring.Sum(), growth,
            nav, pledge, cash, debt, RollingEbitda.Sum() / 4, contractedInterest, floatingDebt);
    }
    internal static (double Cap, double Rate, double Credit, bool Stop, bool CoverageBreach) Value(IndustryKernelRules r, double coreProfit, double sales,
        double arr, double growth, double nav, double pledge, double cash, double debt, double ebitda, double? contractedInterest = null, double floatingDebt = 0)
    {
        double core = coreProfit > 0 ? coreProfit * r.ProfitMultiple : Math.Min(sales * r.LossSalesMultiple, nav);
        double cap = Math.Max(r.AssetFloor * pledge, (core + arr * r.RecurringMultiple) * growth - debt + cash);
        double eff = Math.Max(ebitda, Math.Max(r.EbitdaFloor, r.RevenueFloorRatio * (arr + sales)));
        double rate = ebitda <= 0 ? r.MaxRate : Math.Clamp(r.BaseRate * (1 + Math.Pow(Math.Min(debt / eff, r.LeverageCap), r.LeverageExponent)), r.BaseRate, r.MaxRate);
        double annualInterest = contractedInterest.HasValue ? contractedInterest.Value + floatingDebt * rate : debt * rate;
        bool breach = eff < r.MinCoverage * annualInterest;
        return (cap, rate, r.AssetCredit * pledge + r.EbitdaCredit * Math.Max(0, ebitda), ebitda <= 0 || breach, breach);
    }
}

// Balance remaining, rather than a lump-sum research pulse. Reassigning money cannot extend the fiscal year.
public sealed record IndustryBudgetTransfer(int Month, int From, int To, double Gross, double Loss);
public sealed class IndustryKernelBudget
{
    public int LastMonth { get; set; }
    public int End { get; set; }
    public double[] Remaining { get; set; } = new double[6];
    public double[] Released { get; set; } = new double[6];
    public List<IndustryBudgetTransfer> Transfers { get; set; } = [];
    internal void Allocate(int nextMonth, int through, int area, double effective)
    {
        if ((uint)area >= Remaining.Length || nextMonth <= LastMonth || through < nextMonth || (End >= nextMonth && End != through) ||
            !double.IsFinite(effective) || effective < 0) throw new ArgumentOutOfRangeException(nameof(effective));
        End = through;
        Remaining[area] += effective;
    }
    internal double Shift(int from, int to, double amount, IndustryKernelRules r)
    {
        if ((uint)from >= Remaining.Length || (uint)to >= Remaining.Length || from == to || LastMonth >= End || !double.IsFinite(amount) || amount <= 0 || amount > Remaining[from]) throw new ArgumentOutOfRangeException(nameof(amount));
        Remaining[from] -= amount;
        Remaining[to] += amount * (1 - r.ShiftFriction);
        double loss = amount * r.ShiftFriction;
        Transfers.Add(new(LastMonth, from, to, amount, loss));
        return loss;
    }
    internal void Close(int month)
    {
        if (month != LastMonth + 1) throw new InvalidOperationException("Non-contiguous budget release");
        for (int i = 0; i < Remaining.Length; i++)
        {
            Released[i] = month <= End ? Remaining[i] / (End - month + 1) : 0;
            Remaining[i] -= Released[i];
        }
        LastMonth = month;
    }
}
