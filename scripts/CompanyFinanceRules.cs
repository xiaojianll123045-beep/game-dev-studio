using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public enum CompanyFinancePhase { Healthy, Default, Restructuring, Liquidation }
public enum CompanyEquityRound { Angel, Venture, PrivateEquity }
public enum CompanyWorkoutPlan { DebtForEquity, Extension, Divestiture }
public enum CompanyCollateralKind { Building, Equipment, Inventory, ProductionLine, LicensedIp }
public enum CompanyTechnologyKind { Language, OperatingSystem, Engine, ChipArchitecture }

public sealed record CompanyCollateral(CompanyCollateralKind Kind, string Id, double Value);
public sealed record CompanyTechnologyValue(CompanyTechnologyKind Kind, string Id, double AnnualLicenseRevenue,
    double AdoptionPercent = 0, double InstalledDevices = 0, bool OpenSource = false)
{
    public double? CollateralReceipts { get; init; }
}
public sealed record CompanyEquityQuote(CompanyEquityRound Round, double Valuation, double Fraction, decimal Proceeds);
public sealed record CompanyBond(decimal Principal, decimal AnnualRate, int Months, int SignedMonth, decimal Due = 0,
    decimal DueInterest = 0);
public sealed record CompanyLicenseReceipt(string Id, int Month, double Receipts);
public sealed record CompanyFinancePeriod(int Month, double Income, double AfterTaxProfit);

public static class CompanyFinanceRules
{
    // numeric/数值稿.md v1 §§6.1–6.4
    public const int RestructuringDefaults = 2, RestructuringMonths = 6, LendingRecoveryMonths = 6,
        ReputationRecoveryMonths = 24, MinimumBondMonths = 36, MaximumBondMonths = 120, ListingProfitableQuarters = 4;
    public const decimal PublicFloat = .25m;
    internal const int MaximumExtendedBankMonths = 120;

    public static bool Eligible(CompanyEquityRound round, int headcount, double fraction) => round switch
    {
        CompanyEquityRound.Angel => headcount is >= 0 and < 40 && fraction is >= .10 and <= .20,
        CompanyEquityRound.Venture => headcount is >= 10 and < 200 && fraction is >= .15 and <= .25,
        CompanyEquityRound.PrivateEquity => headcount is >= 40 and < 1000 && fraction is >= .10 and <= .20,
        _ => false
    };

    public static double Value(double profit, double reputation, double sentiment, double growth, double bookEquity,
        double industryRevenueScale, IEnumerable<CompanyTechnologyValue> technologies)
    {
        double pe = (10 + Math.Clamp(reputation, 0, 100) * .2) * Math.Clamp(sentiment, .75, 1.30) * Math.Clamp(1 + growth, .5, 3);
        double lineage = technologies.Where(t => !t.OpenSource).Sum(t => 4 * Math.Max(0, t.AnnualLicenseRevenue) +
            (t.Kind switch {
                CompanyTechnologyKind.Language => Math.Clamp(t.AdoptionPercent, 0, 100) * 1_000_000,
                CompanyTechnologyKind.OperatingSystem or CompanyTechnologyKind.Engine => Math.Max(0, t.InstalledDevices) * 5,
                _ => 0
            }) * Math.Max(0, industryRevenueScale));
        return Math.Max(Math.Max(profit * pe, lineage), bookEquity);
    }

    public static double CollateralValue(CompanyCollateralKind kind, double basis) => Math.Max(0, basis) * (kind switch
    {
        CompanyCollateralKind.Building => 1, CompanyCollateralKind.Equipment or CompanyCollateralKind.ProductionLine => .35,
        CompanyCollateralKind.Inventory => .40, CompanyCollateralKind.LicensedIp => 1.5, _ => 0
    });

    public static decimal BondRate(decimal benchmark, double compliance) => benchmark + .02m + .04m * (1 - (decimal)Math.Clamp(compliance, 0, 1));
    public static bool CanIssueBond(int headcount, int months) => headcount >= 40 && months is >= MinimumBondMonths and <= MaximumBondMonths;
    public static bool EnoughPublicFloat(int publiclyHeld, int total) => total > 0 && publiclyHeld >= total * PublicFloat;
    public static bool ProfitableQuarters(IEnumerable<CompanyFinancePeriod> periods, int completeThrough)
    {
        var series = periods.ToDictionary(p => p.Month, p => p.AfterTaxProfit);
        for (int quarter = 0; quarter < ListingProfitableQuarters; quarter++) {
            double profit = 0;
            for (int i = 0; i < 3; i++) {
                int month = completeThrough - 3 * quarter - i;
                if (month <= 0 || !series.TryGetValue(month, out double value)) return false;
                profit += value;
            }
            if (!(profit > 0)) return false;
        }
        return true;
    }

    internal static int NewShares(int existing, double fraction)
    {
        if (existing <= 0 || !double.IsFinite(fraction) || fraction is <= 0 or >= 1) return 0;
        double shares = Math.Ceiling(existing * fraction / (1 - fraction));
        return shares <= int.MaxValue - existing ? (int)shares : 0;
    }

    internal static CompanyBond BillBond(CompanyBond b)
    {
        if (b.Months <= 0 || b.Due > 0 || b.DueInterest > 0) return b;
        return b with { Due = b.Months == 1 ? b.Principal : decimal.Round(b.Principal / b.Months, 8),
            DueInterest = decimal.Round(b.Principal * b.AnnualRate / 12, 8) };
    }
}

public sealed class CompanyFinanceAccount : IJsonOnDeserialized
{
    [JsonInclude] public CompanyFinancePhase Phase { get; private set; }
    [JsonInclude] public int DefaultMonths { get; private set; }
    [JsonInclude] public int StartedMonth { get; private set; } = -1;
    [JsonInclude] public int LastObserved { get; private set; } = -1;
    [JsonInclude] public int RecoveredMonth { get; private set; } = -1;
    [JsonInclude] public bool LendingSuspended { get; private set; }
    [JsonInclude] public int ComplianceBits { get; private set; }
    [JsonInclude] public int ComplianceMonths { get; private set; }
    [JsonIgnore] public double BondCompliance => ComplianceMonths == 0 ? 0 : (double)System.Numerics.BitOperations.PopCount((uint)ComplianceBits) / ComplianceMonths;
    [JsonInclude] public int GoodStatements { get; private set; }
    [JsonInclude] public int LastStatement { get; private set; } = -1;
    [JsonInclude] public CompanyWorkoutPlan? Plan { get; internal set; }
    [JsonInclude] public int PrivateShares { get; internal set; }
    [JsonInclude] public int FundShares { get; internal set; }
    [JsonInclude] public int CreditorShares { get; internal set; }
    [JsonInclude] public int RaisedRounds { get; internal set; }
    [JsonInclude] public double WorkoutValue { get; internal set; }
    [JsonInclude] public int LastBondClose { get; internal set; } = -1;
    [JsonInclude] public List<CompanyLicenseReceipt> LicenseReceipts { get; private set; } = new();
    [JsonInclude] public List<CompanyBond> Bonds { get; private set; } = new();

    [JsonIgnore] public bool Frozen => Phase is CompanyFinancePhase.Restructuring or CompanyFinancePhase.Liquidation;
    [JsonIgnore] public bool StopsNewBankLoans => Frozen || Phase == CompanyFinancePhase.Default || LendingSuspended;
    [JsonIgnore] public bool CanRaiseCapital => Phase == CompanyFinancePhase.Healthy;
    [JsonIgnore] public decimal BondPrincipal => Bonds.Sum(b => b.Principal);
    [JsonIgnore] public decimal BondDue => Bonds.Sum(b => b.Due + b.DueInterest);
    [JsonIgnore] public decimal BondInterestDue => Bonds.Sum(b => b.DueInterest);

    internal bool StartWorkout(int month, double valuation)
    {
        if (Frozen) return false;
        Phase = CompanyFinancePhase.Restructuring;
        StartedMonth = month;
        WorkoutValue = Math.Max(0, valuation);
        Plan = null;
        Suspend();
        return true;
    }

    internal static bool FundsWorkout(double cash, double monthlyReceipts, double arrears, IReadOnlyList<double> monthlyCosts)
    {
        cash -= arrears;
        if (!double.IsFinite(cash) || !double.IsFinite(monthlyReceipts) || cash < 0) return false;
        foreach (double cost in monthlyCosts) {
            cash += monthlyReceipts - cost;
            if (!double.IsFinite(cash) || cash < 0) return false;
        }
        return true;
    }

    internal void Observe(int month, bool unpaid, bool bondDefault, double valuation, double cash, double threeMonthAverageIncome,
        double sixMonthRigidCosts) => Observe(month, unpaid, bondDefault, valuation,
            FundsWorkout(cash, threeMonthAverageIncome, 0, Enumerable.Repeat(sixMonthRigidCosts / 6, 6).ToArray()));

    internal void Observe(int month, bool unpaid, bool bondDefault, double valuation, bool fundedForecast)
    {
        if (LastObserved >= month || Phase == CompanyFinancePhase.Liquidation) return;
        bool consecutive = LastObserved == month - 1;
        LastObserved = month;
        if (Phase == CompanyFinancePhase.Restructuring) {
            if (month - StartedMonth < CompanyFinanceRules.RestructuringMonths) return;
            if (fundedForecast) {
                Phase = CompanyFinancePhase.Healthy;
                DefaultMonths = 0;
                RecoveredMonth = month;
            } else Phase = CompanyFinancePhase.Liquidation;
            return;
        }
        DefaultMonths = unpaid || bondDefault ? (consecutive ? DefaultMonths + 1 : 1) : 0;
        Phase = DefaultMonths > 0 ? CompanyFinancePhase.Default : CompanyFinancePhase.Healthy;
        if (DefaultMonths > 0) Suspend();
        if (bondDefault || DefaultMonths >= CompanyFinanceRules.RestructuringDefaults) StartWorkout(month, valuation);
    }

    internal void Statement(int month, bool compliant)
    {
        if (month <= LastStatement) return;
        bool consecutive = month == LastStatement + 1;
        LastStatement = month;
        ComplianceBits = ((ComplianceBits << 1) | (compliant ? 1 : 0)) & 4095;
        ComplianceMonths = Math.Min(12, ComplianceMonths + 1);
        if (!compliant || Phase != CompanyFinancePhase.Healthy) { Suspend(); return; }
        if (!LendingSuspended) return;
        GoodStatements = consecutive ? GoodStatements + 1 : 1;
        if (GoodStatements == CompanyFinanceRules.LendingRecoveryMonths) LendingSuspended = false;
    }

    private void Suspend() { LendingSuspended = true; GoodStatements = 0; }
    public double ReputationRecovery(int month) => Frozen ? 0 : RecoveredMonth < 0 ? 1 :
        Math.Clamp((month - RecoveredMonth) / (double)CompanyFinanceRules.ReputationRecoveryMonths, 0, 1);

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (!Enum.IsDefined(Phase) || ComplianceBits is < 0 or > 4095 || ComplianceMonths is < 0 or > 12 || DefaultMonths is < 0 or > CompanyFinanceRules.RestructuringDefaults || StartedMonth < -1 || LastObserved < -1 ||
            RecoveredMonth < -1 || LastStatement < -1 || LastBondClose < -1 || GoodStatements is < 0 or > CompanyFinanceRules.LendingRecoveryMonths ||
            Frozen && StartedMonth < 0 || Plan.HasValue && !Enum.IsDefined(Plan.Value) || PrivateShares < 0 || FundShares < 0 || CreditorShares < 0 ||
            RaisedRounds is < 0 or > 7 || !double.IsFinite(WorkoutValue) || WorkoutValue < 0 || LicenseReceipts == null || LicenseReceipts.Any(r => r == null || string.IsNullOrWhiteSpace(r.Id) || r.Month < 0 || !double.IsFinite(r.Receipts) || r.Receipts <= 0) || Bonds == null || Bonds.Any(b => b == null ||
                b.Principal <= 0 || b.AnnualRate < 0 || b.Months is < 1 or > CompanyFinanceRules.MaximumBondMonths || b.SignedMonth < 0 ||
                b.Due < 0 || b.Due > b.Principal || b.DueInterest < 0)) throw new JsonException("Invalid company finance account");
    }
}
