using System;
using System.Linq;
using System.Collections.Generic;
using WorldEconomy;

public partial class GameManager
{
    private void PlanF22RivalWorkingCapital()
    {
        foreach (var company in Population.Active)
            if (company.Id > 0 && CanFinanceCompany(company.Id, out var studio))
                PlanRivalBankDraw(company.Id, studio, CourtFirm(company.Id));
    }

    internal static bool RivalBankSlotAvailable(CompetitorWorkout account, int month) =>
        account == null || account.BankPrincipal == 0 && account.TermLoan == null && account.LastBankBill < month;

    private void PlanRivalBankDraw(int id, AIStudio studio, IndustryRivalFirm firm)
    {
        if (firm?.Parent.Length > 0) return;
        var finance = GetCompanyFinance(id);
        // Suspension prevents all new draws. Monthly compliance review runs independently.
        if (!finance.CanRaiseCapital || finance.StopsNewBankLoans ||
            !RivalBankSlotAvailable(Court.Companies.GetValueOrDefault(id), GameMonth)) return;
        var config = F22Policy.Value;
        int horizon = config.RivalBankForecastMonths;
        double income = 0, cost = 0;
        bool observed = false;
        foreach (var row in ClosedStudioAccounts(studio, GameMonth)) {
            if (row.Month >= GameMonth || row.Month < GameMonth - horizon) continue;
            observed = true;
            income += Math.Max(0, row.Income);
            cost += Math.Max(0, row.Cost);
        }
        if (!observed) return;
        double receipts = income / horizon;
        double regularCost = Math.Max(studio.MonthlyStaffCost, cost / horizon);
        double facilityCost = firm?.DivestedLines.Sum(l => l.RivalMonthlyCashCharge) ?? 0;
        regularCost = Math.Max(regularCost, studio.MonthlyStaffCost + facilityCost);
        double existingBills = studio.SeniorPayrollDue + CourtTradeDue(firm?.Manufacturing);
        double repaymentRoom = receipts * config.RivalBankReceiptFactor - regularCost;
        if (repaymentRoom <= 0) return;
        // Bridge one operating cycle before ordinary receipts arrive. Stressed recurring surplus caps the installment.
        double cashNeed = existingBills + regularCost - (double)studio.Wallet.Available;
        if (cashNeed > 0) TryDrawRivalBankLoan(studio.Name, AIStudio.AtLeast(cashNeed), repaymentRoom);
    }

    private bool TryDrawRivalBankLoan(string name, float amount, double monthlyPaymentLimit)
    {
        int id = CompetitorCompanyId(name);
        var firm = id > 0 ? CourtFirm(id) : null;
        if (id <= 0 || !CanFinanceCompany(id, out var studio) || firm?.Parent.Length > 0 ||
            !GetCompanyFinance(id).CanRaiseCapital ||
            !ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem) || !float.IsFinite(amount) || amount <= 0 ||
            !float.IsFinite(studio.Money + amount) || (double)amount >= (double)decimal.MaxValue) return false;
        var account = Court.Companies.GetValueOrDefault(id) ?? new CompetitorWorkout();
        if (!RivalBankSlotAvailable(account, GameMonth)) return false;
        var terms = CourtCredit(studio, firm, account, amount);
        var finance = GetCompanyFinance(id);
        double collateral = CompanyCollateralList(id).Sum(c => c.Value) - TierOneAssets(studio).Debt +
            (double)(finance.BondPrincipal + finance.BondInterestDue);
        var region = BankArea(name);
        double benchmark = (double)(EconomicRegion(region.ToString())?.NextAnnualLoanRate ?? EconomyRules.BaseAnnualRate);
        double normalRate = (double)EconomyRules.BaseAnnualRate;
        var personality = BoardFor(id) is {} board ? IndustryAiBrain.PersonalityFor(board.Species) : AiCompanyPersonality.Content;
        double stress = F22Policy.Value.RivalBankRateStress;
        double expectedChange = (normalRate - benchmark) / 2;
        double riskPremium = personality is AiCompanyPersonality.Price or AiCompanyPersonality.Technology ? stress / 2 : stress;
        var offers = from bank in IndustryBanks.Value
                     let quote = ApplyBankPolicy(bank, terms.Available, terms.Rate, collateral)
                     let evidence = CorporateDebtEvidence(id, studio, quote.AnnualRate)
                     where amount <= quote.Available
                     from months in Enumerable.Range(1, LoanSystem.MaximumTermMonths / 12).Select(years => years * 12)
                     from floating in new[] { false, true }
                     let stressedRate = quote.AnnualRate + (floating ? stress : 0)
                     where LoanSystem.LevelInstallment(amount, stressedRate / 12, months) <= monthlyPaymentLimit &&
                         amount <= CorporateGovernance.DebtCapacity(evidence.Surplus, evidence.Service, evidence.Debt,
                             quote.AnnualRate + (floating ? CorporateGovernance.FloatingStress : 0), months, false, quote.Available).MaximumNewDebt
                     let expectedRate = Math.Max(0, quote.AnnualRate + (floating ? expectedChange + riskPremium : 0))
                     orderby LoanSystem.LevelInstallment(amount, expectedRate / 12, months) * months, months, floating, bank.Id
                     select (quote, months, floating);
        var selected = offers.FirstOrDefault();
        if (selected.months == 0) return false;
        var loan = new LoanSystem();
        if (!loan.SignTerms(amount, (float)Math.Min((double)float.MaxValue, selected.quote.Available),
            (float)(selected.quote.AnnualRate / 12), selected.months, _ => selected.quote, levelPayments: true)) return false;
        if (selected.floating) loan.SetFloatingRate(benchmark);
        studio.OpenOperatingBooks(StudioPostingMonth);
        studio.PostBankCash(loan.ExactPrincipal, StudioCashKind.Loan);
        account.BankPrincipal = loan.ExactPrincipal;
        account.TermLoan = loan;
        account.LastBankBill = GameMonth;
        account.BankCalled = false;
        account.BankRegion = region;
        Court.Companies[id] = account;
        PostRivalBank(name, account, Credit.Book(drawn: loan.ExactPrincipal));
        ScheduleDmRivalBankDue(id, account);
        return true;
    }
}
