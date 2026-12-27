using System;
using System.Linq;

public partial class GameManager
{
    private CorporateWorkoutProjection ProjectCompanyWorkout(AIStudio studio, CompanyFinanceAccount account, double cash,
        double monthlyRigid, double arrears, LoanSystem loan, int through)
    {
        int horizon = CompanyFinanceRules.RestructuringMonths;
        arrears += (double)(studio == null ? B12PlayerIncomeTaxDue : B12RivalIncomeTaxDue(studio));
        var (receipts, observedCosts) = CapitalOperatingCash(studio, through);
        var costs = Enumerable.Repeat(Math.Max(monthlyRigid, observedCosts), horizon).ToArray();
        if (loan is { HasActiveLoan: true }) {
            arrears += loan.Installments.Sum(b => (double)b.Total);
            var projection = LoanSystem.Deserialize(loan.Serialize());
            while (projection.FirstDueExact > 0)
                projection.ApplyPayment(projection.QuotePayment(projection.FirstDueExact), player: false);
            for (int i = 0; i < horizon && projection.HasActiveLoan; i++) {
                projection.BillNext();
                var bill = projection.QuotePayment(projection.FirstDueExact);
                if (bill.Total <= 0) break;
                costs[i] += (double)bill.Total;
                projection.ApplyPayment(bill, player: false);
            }
        }
        foreach (var bond in account.Bonds) {
            var remaining = bond;
            if (bond.Due > 0 || bond.DueInterest > 0) {
                arrears += (double)(bond.Due + bond.DueInterest);
                remaining = AfterBondPayment(bond);
            }
            for (int i = 0; i < horizon && remaining.Months > 0 && remaining.Principal > 0; i++) {
                var bill = CompanyFinanceRules.BillBond(remaining);
                costs[i] += (double)(bill.Due + bill.DueInterest);
                remaining = AfterBondPayment(bill);
            }
        }
        var dealer = studio == null ? Channels : FindRivalFirm(studio.Name)?.Manufacturing?.Dealers;
        // Collections of existing credit invoices are projected separately from repeatable operating receipts.
        var collections = new double[horizon];
        B12DealerFinance.B12ScheduleCollections(dealer, through, collections, F21InvoiceRate);
        for (int i = 0; i < horizon; i++) costs[i] -= collections[i];
        return CorporateGovernance.Project(cash, arrears, receipts * F22Policy.Value.WorkoutReceiptFactor, costs);
    }

    private static CompanyBond AfterBondPayment(CompanyBond bill) => bill with {
        Principal = bill.Principal - bill.Due, Months = bill.Months - 1, Due = 0, DueInterest = 0
    };
}
