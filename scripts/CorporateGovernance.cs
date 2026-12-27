using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal enum CorporateValuationStage { Seed, Growth, Established, Distressed }
internal sealed record CorporateValuation(CorporateValuationStage Stage, double Equity, double BookEquity,
    double RevenueTtm, double ProfitTtm, int Months);
internal sealed record CorporateDebtCapacity(double MonthlyCashSurplus, double MonthlyDebtService,
    double MonthlyNewService, double ExistingDebt, double MaximumNewDebt);
public sealed record CorporateIntegration(string Target, int Month, double Risk, double Cost);
internal sealed record CorporateWorkoutProjection(double StartingCash, double Arrears, double EndingCash,
    double MinimumCash, bool Funded, int HorizonMonths);
internal sealed record CorporateCapitalSnapshot(CorporateValuation Valuation, CorporateDebtCapacity Credit,
    double FounderFraction, CorporateIntegration Integration, CorporateWorkoutProjection Workout);

internal static class CorporateGovernance
{
    // Internal planning assumptions, not a quoted market price. Amounts are ¥ and rates are fractions.
    internal const string VoteDeclined = "fix.capital.vote_declined";
    internal const double Coverage = 1.25, FloatingStress = .02;

    internal static CorporateValuation Value(CompanyFinancePeriod[] closed, int through, double bookEquity,
        double cash, double debt, double rep, double sentiment, double licenses, bool distressed)
    {
        var recent = closed.Where(p => p.Month > through - 12 && p.Month <= through).ToArray();
        double revenue = recent.Sum(p => p.Income), profit = recent.Sum(p => p.AfterTaxProfit);
        int months = recent.Length;
        bool established = CompanyFinanceRules.ProfitableQuarters(closed, through - through % 3);
        var stage = distressed ? CorporateValuationStage.Distressed : established ? CorporateValuationStage.Established :
            months < 6 || revenue <= 0 ? CorporateValuationStage.Seed : CorporateValuationStage.Growth;
        var previous = closed.Where(p => p.Month > through - 24 && p.Month <= through - 12).ToArray();
        double prior = previous.Sum(p => p.Income);
        double growth = months == 12 && previous.Length == 12 && prior > 0 ? Math.Clamp(revenue / prior - 1, -.5, 1) : 0;
        double mood = Math.Clamp(sentiment, .75, 1.30), reputation = Math.Clamp(rep, 0, 100) / 100;
        // Receipts from licenses are already in earnings; take the stronger benchmark, never add them twice.
        double commercial = stage switch {
            CorporateValuationStage.Seed => Math.Max(.4 * revenue, 2 * licenses),
            CorporateValuationStage.Growth => Math.Max(Math.Max(0, .8 * revenue + 2 * Math.Min(0, profit)), 3 * licenses) * (1 + growth * .5),
            CorporateValuationStage.Established => Math.Max(profit * (8 + 6 * reputation), 3 * licenses) * (1 + growth * .5),
            _ => 0
        };
        double equity = distressed ? Math.Max(0, cash + .55 * Math.Max(0, bookEquity + debt - cash) - debt) :
            Math.Max(0, Math.Max(bookEquity, commercial * mood));
        return new(stage, equity, bookEquity, revenue, profit, months);
    }

    internal static CorporateDebtCapacity DebtCapacity(double surplus, double service, double debt,
        double annualRate, int months, bool linear, double collateralRoom)
    {
        if (!double.IsFinite(surplus + service + debt + annualRate + collateralRoom) || months <= 0 || service < 0) return new(0, 0, 0, 0, 0);
        double available = Math.Max(0, surplus / Coverage - service);
        double rate = Math.Max(0, annualRate) / 12;
        double unitPayment = linear ? 1d / months + rate : LoanSystem.LevelInstallment(1, rate, months);
        if (!double.IsFinite(unitPayment) || unitPayment <= 0) return new(surplus, service, 0, debt, 0);
        return new(surplus, service, available, debt, Math.Clamp(available / unitPayment, 0, Math.Max(0, collateralRoom)));
    }

    internal static double ConversionFraction(double claim, double preMoney) => claim > 0 && preMoney >= 0
        // A distressed equity stub is kept at 5% minimum; actual share rounding still applies.
        ? Math.Min(.95, claim / (claim + preMoney)) : 0;

    // Proposals use one vote per existing share and a majority of outstanding votes. This is
    // not the charter's takeover/control threshold; automatic/hostile sale and endings stay unchanged.
    internal static bool Passes(int outstanding, int founderYes, int outsideYes) => outstanding > 0 &&
        founderYes >= 0 && outsideYes >= 0 && (long)founderYes + outsideYes <= outstanding &&
        2L * (founderYes + (long)outsideYes) > outstanding;

    internal static CorporateWorkoutProjection Project(double cash, double arrears, double receipts, IReadOnlyList<double> costs)
    {
        double balance = cash - arrears, minimum = balance;
        foreach (double cost in costs) { balance += receipts - cost; minimum = Math.Min(minimum, balance); }
        return new(cash, arrears, balance, minimum, double.IsFinite(balance + minimum) && minimum >= 0, costs.Count);
    }
}

public partial class IndustryCampaignData
{
    // Most recent closed integration per acquirer; an absent field is valid on old saves.
    public Dictionary<string, CorporateIntegration> CorporateIntegrations { get; set; } = new(StringComparer.Ordinal);
}

public partial class GameManager
{
    private const string PlayerIntegrationKey = "player/";

    private static void ValidateCorporateIntegrations(IndustryCampaignData state, int month)
    {
        if (state.CorporateIntegrations == null || state.CorporateIntegrations.Any(p => string.IsNullOrWhiteSpace(p.Key) ||
            p.Value is not {} row || string.IsNullOrWhiteSpace(row.Target) || row.Month < 0 || row.Month > month ||
            !double.IsFinite(row.Risk + row.Cost) || row.Risk is < 0 or > 1 || row.Cost < 0))
            throw new JsonException("Invalid corporate integration records");
    }

    private double CapitalRigidCost(AIStudio studio) => studio == null
        ? _empMgr.Employees.Sum(IndustryPayrollCost) + (_roomMgr?.TotalMonthlyRent ?? 0) + Engines.Sum(e => e.AppliedTechs.Count * 2000d)
        : studio.MonthlyStaffCost + (FindRivalFirm(studio.Name)?.DivestedLines.Sum(l => l.RivalMonthlyCashCharge) ?? 0);

    private (double Receipts, double Costs) CapitalOperatingCash(AIStudio studio, int through)
    {
        var dealer = studio == null ? Channels : FindRivalFirm(studio.Name)?.Manufacturing?.Dealers;
        if (studio == null) {
            var rows = Kernel.Finance.Statements.Where(r => r.Month > through - 3 && r.Month <= through && r.Month > B10PlayerFinanceStart).ToArray();
            return (rows.Sum(r => B12DealerFinance.B12PlayerOperatingReceipts(r, dealer)) / 3,
                Math.Max(CapitalRigidCost(null), rows.Sum(r => Math.Max(0, r.OperatingExpense) + (double)r.IncomeTax) / 3));
        }
        var rivalRows = ClosedStudioAccounts(studio, through).Where(r => r.Month > through - 3).ToArray();
        return (rivalRows.Sum(r => Math.Max(0, (r.B12OperatingCashReceipts ?? r.Income - r.F13HardwareAccrual) -
                B12DealerFinance.B12CreditCollections(dealer, r.Month))) / 3,
            Math.Max(CapitalRigidCost(studio), rivalRows.Sum(r => Math.Max(0, r.OperatingCost) + (double)r.IncomeTax) / 3));
    }

    private CorporateDebtCapacity ReadCorporateDebtCapacity(int id, AIStudio studio, double annualRate, int months,
        bool bond, double collateralRoom, bool floating = false, bool level = true)
    {
        var (surplus, service, debt) = CorporateDebtEvidence(id, studio, annualRate);
        return CorporateGovernance.DebtCapacity(surplus, service, debt,
            annualRate + (floating ? CorporateGovernance.FloatingStress : 0), months, bond || !level, collateralRoom);
    }

    private (double Surplus, double Service, double Debt) CorporateDebtEvidence(int id, AIStudio studio, double annualRate)
    {
        var account = GetCompanyFinance(id);
        var court = studio == null ? null : Court.Companies.GetValueOrDefault(id);
        var loan = studio == null ? Loan : court?.TermLoan;
        double debt = studio == null ? IndustryCompanyDebt : TierOneAssets(studio).Debt;
        double service = (loan is { HasActiveLoan: true } ? Math.Max(loan.MonthlyPayment, (double)loan.Installments.Sum(b => b.Total)) : 0) +
            (double)(court?.TermLoan == null ? court?.BankPrincipal ?? 0 : 0) +
            account.Bonds.Sum(b => (double)Math.Max(b.Due + b.DueInterest, b.Principal / b.Months + b.Principal * b.AnnualRate / 12));
        // Include the estimated interest cost of other funded obligations in addition to loan/bond bills.
        double covered = (double)((loan?.Payoff ?? court?.BankPrincipal ?? 0) + account.BondPrincipal + account.BondInterestDue);
        service += Math.Max(0, debt - covered) * Math.Max(0, annualRate) / 12;
        var (receipts, costs) = CapitalOperatingCash(studio, KernelLastStatement?.Month ?? Kernel.Month);
        return (receipts * .85 - costs, service, debt);
    }

    private bool CorporatePlacementApproved(AIStudio studio, double fraction, decimal proceeds)
    {
        int total = studio == null ? IssuerShares : StudioPlacementBase(studio);
        int newShares = CompanyFinanceRules.NewShares(total, fraction);
        if (newShares == 0 || proceeds <= 0) return false;
        int founders = studio == null ? IssuerFounderShares : studio.Shareholders.Count == 0 ? total : studio.Shareholders.GetValueOrDefault(StudioShares.Founder);
        int outside = Math.Max(0, total - founders);
        double cash = studio == null ? _res.Money : studio.Money;
        var (receipts, costs) = CapitalOperatingCash(studio, KernelLastStatement?.Month ?? Kernel.Month);
        // Minority shareholders back dilutive issues if new cash closes a genuine working-capital gap.
        bool fundedBridge = cash < costs * 2 && cash + (double)proceeds >= costs && (double)proceeds >= Math.Max(0, costs - receipts);
        return CorporateGovernance.Passes(total, founders, fundedBridge ? outside : 0);
    }

    private bool CorporateAcquisitionApproved(AIStudio studio, double required)
    {
        int total = studio == null ? IssuerShares : StudioPlacementBase(studio);
        int founders = studio == null ? IssuerFounderShares : studio.Shareholders.Count == 0 ? total : studio.Shareholders.GetValueOrDefault(StudioShares.Founder);
        double cash = studio == null ? _res.Money : studio.Money;
        bool reserveIntact = cash - required >= 3 * CapitalRigidCost(studio);
        return CorporateGovernance.Passes(total, founders, reserveIntact ? Math.Max(0, total - founders) : 0);
    }

    private CorporateIntegration QuoteCorporateIntegration(AIStudio target, AIStudio acquirer, bool hostile)
    {
        double liabilities = target == null ? (double)AcquisitionDebt : TierOneAssets(target).Debt;
        double cash = target == null ? _res.Money : target.Money;
        double targetCost = CapitalRigidCost(target), buyerCost = CapitalRigidCost(acquirer);
        double mismatch = targetCost / Math.Max(1, targetCost + buyerCost);
        double leverage = Math.Max(0, liabilities) / Math.Max(1, Math.Max(0, cash) + Math.Max(0, liabilities));
        double risk = Math.Clamp(.1 + .35 * mismatch + .25 * leverage + (hostile ? .20 : 0), 0, 1);
        return new(target?.Name ?? Founder.CompanyName, GameMonth, risk, Math.Ceiling(risk * targetCost * 100) / 100);
    }

    internal CorporateCapitalSnapshot ReadPlayerCorporateCapital()
    {
        if (!HasIndustryCampaign) return null;
        var terms = UnderwriteIndustryLoan(0) ?? (0d, RegionalBankBenchmark);
        var credit = ReadCorporateDebtCapacity(0, null, terms.Item2, LoanSystem.MaximumTermMonths, false, terms.Item1);
        var account = GetCompanyFinance();
        var workout = account.Phase != CompanyFinancePhase.Restructuring ? null :
            ProjectCompanyWorkout(null, account, _res.Money, CapitalRigidCost(null), SeniorDue, Loan, KernelLastStatement?.Month ?? Kernel.Month);
        var integration = Industry.CorporateIntegrations.GetValueOrDefault(PlayerIntegrationKey);
        return new(ReadCompanyValuation(0, null), credit, IssuerFounderShares / (double)Math.Max(1, IssuerShares),
            integration?.Month > B10PlayerFinanceStart ? integration : null, workout);
    }
}
