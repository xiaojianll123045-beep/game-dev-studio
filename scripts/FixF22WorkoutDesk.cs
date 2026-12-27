using System;
using System.Linq;

internal sealed record F22WorkoutPreview(CompanyWorkoutPlan? Plan, int Deadline, double Cash, decimal Claim,
    int NewShares, double FounderFraction, int TermMonths, double MonthlyPayment, double TotalInterest,
    double DivestibleAssets, bool StopsLending, string Reason)
{
    internal bool Available => Reason == null;
}

public partial class GameManager
{
    internal F22WorkoutPreview PreviewPlayerCompanyWorkout(CompanyWorkoutPlan? plan = null, double extensionMultiplier = 1.5)
    {
        var account = GetCompanyFinance();
        int deadline = (account.Phase == CompanyFinancePhase.Restructuring ? account.StartedMonth : GameMonth) + CompanyFinanceRules.RestructuringMonths;
        var empty = new F22WorkoutPreview(plan, deadline, _res?.Money ?? 0, 0, 0, 0, 0, 0, 0, 0, true, Loc.Tr(F22Unavailable));
        if (_closingMonth || ModDecisionReadOnly || !CanFinanceCompany(0, out _)) return empty;
        if (!plan.HasValue) return account.Frozen ? empty : empty with { Reason = null };
        if (account.Phase != CompanyFinancePhase.Restructuring || account.Plan.HasValue || GameMonth >= deadline) return empty;
        decimal claim = Loan.Payoff + account.BondPrincipal + account.BondInterestDue;
        if (plan == CompanyWorkoutPlan.DebtForEquity) {
            int shares = CompanyFinanceRules.NewShares(IssuerShares, CorporateGovernance.ConversionFraction((double)claim, account.WorkoutValue));
            return empty with { Claim = claim, NewShares = shares, FounderFraction = IssuerFounderShares / (double)(IssuerShares + (long)shares),
                Reason = shares > 0 ? null : Loc.Tr("fix.f22.conversion_unavailable") };
        }
        if (plan == CompanyWorkoutPlan.Extension) {
            var extended = LoanSystem.Deserialize(Loan.Serialize());
            if (!extended.ExtendForCompanyWorkout(extensionMultiplier)) return empty with { Reason = Loc.Tr("fix.f22.extension_unavailable") };
            return empty with { Claim = Loan.Payoff, TermMonths = extended.RemainingMonths, MonthlyPayment = extended.MonthlyPayment,
                TotalInterest = extended.DueInterest + extended.ContractInterestRemaining(), Reason = null };
        }
        if (plan == CompanyWorkoutPlan.Divestiture) {
            double eligible = CompanyCollateralList().Where(c => c.Kind is CompanyCollateralKind.Inventory or CompanyCollateralKind.ProductionLine or CompanyCollateralKind.Equipment)
                .Sum(c => c.Value) + CapitalSecurities;
            return empty with { Claim = claim + (decimal)SeniorDue, DivestibleAssets = eligible,
                Reason = claim > 0 || SeniorDue > 0 ? null : Loc.Tr("fix.f22.no_claims") };
        }
        return empty;
    }

    internal bool TryStartPlayerCompanyWorkout() => PreviewPlayerCompanyWorkout().Available && TryStartCompanyWorkout();
    internal bool TryChoosePlayerCompanyWorkout(CompanyWorkoutPlan plan, double extensionMultiplier = 1.5) =>
        PreviewPlayerCompanyWorkout(plan, extensionMultiplier).Available && TryChooseCompanyWorkout(0, plan, extensionMultiplier);
}
