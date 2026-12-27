using System;
using System.Linq;
using System.Collections.Generic;
using WorldEconomy;

public partial class LoanSystem
{
    // §6.3: signed bank terms are unchanged until a workout extends them.
    internal bool ExtendForCompanyWorkout(double multiplier)
    {
        if (!HasActiveLoan || !double.IsFinite(multiplier) || multiplier is < 1.5 or > 2) return false;
        int months = Math.Min(CompanyFinanceRules.MaximumExtendedBankMonths, (int)Math.Ceiling(RemainingMonths * multiplier));
        if (months <= RemainingMonths) return false;
        RemainingMonths = months;
        InterestRate += .02f / 12;
        FloatingAnnualMargin = null;
        ReducingBalance = LevelPayments = true;
        RefreshNextPayment();
        return true;
    }
}

public partial class GameManager
{
    internal bool TryStartCompanyWorkout(int id = 0)
    {
        if (!CanFinanceCompany(id, out var studio) || !CompanyFinanceBook(id).StartWorkout(GameMonth,
            ReadCompanyValuation(id, studio, distressed: true).Equity)) return false;
        ApplyCompanyFinancePhase(id, studio, CompanyFinancePhase.Restructuring);
        return true;
    }

    internal bool TryChooseCompanyWorkout(int id, CompanyWorkoutPlan plan, double extensionMultiplier = 1.5)
    {
        if (!CanFinanceCompany(id, out var studio) || GetCompanyFinance(id) is not { Phase: CompanyFinancePhase.Restructuring, Plan: null } book ||
            GameMonth - book.StartedMonth >= CompanyFinanceRules.RestructuringMonths) return false;
        var court = studio == null ? null : CourtAccount(id);
        var loan = studio == null ? Loan : court.TermLoan;
        switch (plan) {
            case CompanyWorkoutPlan.DebtForEquity:
                decimal bank = loan?.Payoff ?? court?.BankPrincipal ?? 0;
                decimal debt = bank + book.BondPrincipal + book.BondInterestDue;
                double fraction = CorporateGovernance.ConversionFraction((double)debt, book.WorkoutValue);
                if (fraction <= 0) return false;
                if (!IssueFinanceEquity(id, studio, fraction, 0, 2, out _)) return false;
                if (bank > 0) {
                    if (studio == null) {
                        Kernel.Finance.Pending.ConvertedInterest += Loan.DueInterest;
                        ConvertPlayerBankClaim();
                    } else {
                        CallStudioPrincipal(studio.Name, court);
                        PostRivalBank(studio.Name, court, Credit.Book(converted: court.BankPrincipal));
                        if (studio.FinanceBook != null) studio.FinanceBook.PriorBankInterest = 0;
                        court.TermLoan = null;
                        court.BankPrincipal = 0;
                        RetireDmRivalBankDue(id);
                    }
                }
                book.Bonds.Clear();
                break;
            case CompanyWorkoutPlan.Extension:
                // Company bonds cannot be extended via the bank agreement.
                if (!double.IsFinite(extensionMultiplier) || loan?.ExtendForCompanyWorkout(extensionMultiplier) != true) return false;
                break;
            case CompanyWorkoutPlan.Divestiture:
                if (studio == null) DivestPlayerForWorkout();
                else if (PopulationById(id) is {} company) StartWorkout(company, studio, CourtFirm(id), court);
                else return false;
                break;
            default: return false;
        }
        book.Plan = plan;
        return true;
    }

    private void DivestPlayerForWorkout(bool courtFinal = false)
    {
        double Due() => SeniorDue + (courtFinal ? Industry.Warehouse.Due : 0) + Loan.GetEarlyPayoff() +
            (double)(GetCompanyFinance().BondPrincipal + GetCompanyFinance().BondInterestDue);
        foreach (var issuer in _competitor.OperatingStudios.Where(s => s.CanTradeShares && s.Shareholders.GetValueOrDefault(StudioShares.Player) > 0).ToArray()) {
            if (Due() <= _res.Money) break;
            int count = (int)Math.Min(issuer.Shareholders[StudioShares.Player], Math.Ceiling((Due() - _res.Money) / (issuer.SharePrice * .99)));
            _competitor.TryTradeStudioShares(issuer, StudioShares.Player, count, issuer.SharePrice);
        }
        foreach (var product in Hardware.Products.Where(p => p.Inventory > 0 && p.InventoryValue > 0).OrderBy(p => p.LastSale?.NetCash ?? 0)) {
            double shortfall = Due() - _res.Money;
            if (shortfall <= 0) break;
            double salvage = CompanyFinanceRules.CollateralValue(CompanyCollateralKind.Inventory, product.InventoryValue) / product.Inventory;
            int count = (int)Math.Min(product.Inventory, Math.Ceiling(shortfall / salvage));
            IndustryHardwareMarkets.RemoveStock(product, count);
            _res.EarnMoney((float)(count * salvage), "corporate_recovery", product.Name, FrontierPrefix + "bill.liquidation");
        }
        foreach (var line in Hardware.Lines.OrderBy(l => l.Efficiency).ToArray()) {
            if (Due() <= _res.Money) break;
            Hardware.Lines.Remove(line);
            double value = CompanyFinanceRules.CollateralValue(CompanyCollateralKind.ProductionLine, IndustryHardwareFactory.LinePrice(0, line.Process));
            SellCapitalEquipment(line.CapitalId, (float)value, "corporate_recovery", null, FrontierPrefix + "bill.liquidation");
        }
        IndustryMonthlyDepreciation = (float)IndustryHardwareMonthlyDepreciation;
        while (Due() > _res.Money && Engineering.InstalledTier > 0) {
            int tier = Engineering.InstalledTier--;
            double value = CompanyFinanceRules.CollateralValue(CompanyCollateralKind.Equipment, HardwareEngineeringBalance.At("capex", tier));
            SellCapitalEquipment(-tier, (float)value, "corporate_recovery", null, FrontierPrefix + "bill.liquidation");
        }
        foreach (var division in Empire.Divisions.ToArray()) {
            if (Due() <= _res.Money) break;
            Empire.DisposeDivision(EmpireContext(), division, true, EmpireTerms.Standard);
        }
        if (courtFinal) SettleSeniorClaims();
        else PaySeniorBills();
        if (SeniorDue > 0) return;
        if (courtFinal) {
            PayPlayerWarehouseOutstanding();
            if (Industry.Warehouse.Due > 0) return;
        }
        while (Loan.HasActiveLoan) {
            var payment = Loan.QuotePayment(_res.AvailableForBank(Loan.Payoff), prepay: true);
            decimal prepaid = Loan.BilledPrincipal == 0 && Loan.FirstDueExact == 0 ? payment.Capital : 0;
            if (!_res.SpendBankPayment(payment, "loan_payment")) break;
            Loan.ApplyPayment(payment, player: true);
            if (payment.Capital > 0) PostPlayerPrincipal("workout-sale", Credit.Book(repaid: payment.Capital, prepaid: prepaid));
        }
        if (!Loan.HasActiveLoan) SettleCompanyBonds(0, null, divestment: true);
    }


    private void RecordPlayerCompanyLicenseReceipts(IndustryKernelStatement row)
    {
        var account = CompanyFinanceBook(0);
        account.LicenseReceipts.RemoveAll(r => r.Month <= row.Month - 12);
        for (int i = 0; i < Engines.Count; i++)
            if (Engines[i].MonthlyRevenue > 0) account.LicenseReceipts.Add(new("player-engine/" + i, row.Month, Engines[i].MonthlyRevenue));
        if (OsProduct.Statement is { Royalties: > 0 } os && os.Month == row.Month)
            account.LicenseReceipts.Add(new("player-os", row.Month, os.Royalties));
    }

    private void ClosePlayerCompanyFinance(IndustryKernelStatement row)
    {
        var account = CompanyFinanceBook(0);
        double rigid = _empMgr.Employees.Sum(IndustryPayrollCost) + (_roomMgr?.TotalMonthlyRent ?? 0) + Engines.Sum(e => e.AppliedTechs.Count * 2000d);
        ObserveCompanyFinance(0, null, StudioDue > 0, _res.Money, rigid, SeniorDue, Loan, row.Month);
        account.Statement(row.Month, !row.StopLending && !row.CoverageBreach);
        ReviewF22InvestorTerms(0, null, row.Month);
    }

    private IEnumerable<CompetitorCourtLot> OpenWorkoutLots(int id) =>
        (_courtLotBatch?.Related(id) ?? Court.Auctions)
            .Where(lot => lot.Seller == id && lot.Result == CompetitorLotResult.Open);

    private void ObserveCompanyFinance(int id, AIStudio studio, bool unpaid, double cash, double monthlyRigid,
        double arrears, LoanSystem loan, int through)
    {
        var a = CompanyFinanceBook(id);
        if (a.LastObserved >= GameMonth) return;
        bool bondDefault = a.BondDue > 0;
        double value = 0;
        if (!a.Frozen && (unpaid || bondDefault)) {
#if DEBUG
            using var valuationTime = new RivalCloseMeasurement("Court.Valuation", GameMonth);
#endif
            value = ReadCompanyValuation(id, studio, through, distressed: true).Equity;
        }
        bool funded = false;
        if (a.Phase == CompanyFinancePhase.Restructuring && GameMonth - a.StartedMonth >= CompanyFinanceRules.RestructuringMonths) {
#if DEBUG
            using var forecastTime = new RivalCloseMeasurement("Court.WorkoutForecast", GameMonth);
#endif
            funded = ProjectCompanyWorkout(studio, a, cash, monthlyRigid, arrears, loan, through).Funded;
        }
        var prior = a.Phase;
        a.Observe(GameMonth, unpaid, bondDefault, value, funded);
        if (a.Phase != prior) ApplyCompanyFinancePhase(id, studio, a.Phase);
    }

    private void ApplyCompanyFinancePhase(int id, AIStudio studio, CompanyFinancePhase phase)
    {
#if DEBUG
        using var phaseTime = new RivalCloseMeasurement("Court.Phase", GameMonth);
#endif
        if (studio != null && PopulationById(id) is {} company) {
            var court = CourtAccount(id);
            if (phase == CompanyFinancePhase.Restructuring) company.InRestructuring = true;
            if (phase == CompanyFinancePhase.Liquidation) OpenFinalRivalCourtCase(company, studio, CourtFirm(id), court);
            if (phase == CompanyFinancePhase.Healthy) {
                if (court.Stage == CompetitorCourtStage.Divestment) {
                    foreach (var lot in OpenWorkoutLots(id)) {
                        lot.PendingBids = null;
                        lot.Result = CompetitorLotResult.Withdrawn;
                    }
                    court.Stage = CompetitorCourtStage.Recovered;
                }
                company.InRestructuring = false;
            }
#if DEBUG
            using var dueTime = new RivalCloseMeasurement("Court.ScheduleDue", GameMonth);
#endif
            ScheduleDmRivalBankDue(id, court);
        }
        if (id == 0 && phase == CompanyFinancePhase.Liquidation) OpenPlayerCourtCase();
        CompanyFinancePhaseChanged?.Invoke(id, phase);
    }

    private void CloseRivalCompanyFinance(CompetitorLegalCompany company, AIStudio studio, IndustryRivalFirm firm, CompetitorWorkout bank)
    {
        int id = company.Id;
        var a = CompanyFinanceBook(id);
        if (a.Phase == CompanyFinancePhase.Liquidation) return;
#if DEBUG
        using var financeTime = new RivalCloseMeasurement("Court.Finance", GameMonth);
#endif
        if (!a.Frozen) {
#if DEBUG
            using (new RivalCloseMeasurement("Court.Angel", GameMonth))
#endif
            PlanF22AngelIntroduction(id);
            if (a.CanRaiseCapital && !Industry.F22EquityApplications.ContainsKey(id) &&
                studio.Money < studio.SeniorPayrollDue + studio.MonthlyStaffCost) {
#if DEBUG
                using var capitalTime = new RivalCloseMeasurement("Court.Capital", GameMonth);
#endif
                double shortage = studio.SeniorPayrollDue + studio.MonthlyStaffCost - studio.Money;
                var offer = new[] { CompanyEquityRound.Angel, CompanyEquityRound.Venture, CompanyEquityRound.PrivateEquity }
                    .Select(round => QuoteCompanyEquity(id, round, .20)).Where(q => q != null && (double)q.Proceeds >= shortage)
                    .MinBy(q => q.Proceeds);
                if (offer != null) TryRaiseCompanyEquity(id, offer.Round, offer.Fraction);
                else if (a.Bonds.Count == 0) TryIssueCompanyBond(id, (decimal)Math.Ceiling(shortage), CompanyFinanceRules.MinimumBondMonths);
            }
#if DEBUG
            using (new RivalCloseMeasurement("Court.PayStaff", GameMonth))
#endif
            studio.PayStaffArrears();
#if DEBUG
            using (new RivalCloseMeasurement("Court.StaffAccrual", GameMonth))
#endif
            PostStudioStaffAccrual(studio);
#if DEBUG
            using (new RivalCloseMeasurement("Court.Bank", GameMonth))
#endif
            if (bank.TermLoan != null) SettleStudioBank(studio, bank, ordinary: true);
#if DEBUG
            using (new RivalCloseMeasurement("Court.Suppliers", GameMonth))
#endif
            if (studio.SeniorPayrollDue <= 0 && bank.TermLoan?.Due is not > 0 && CourtTradeDue(firm?.Manufacturing) > 0)
                PayCourtSuppliers(studio, firm.Manufacturing, true);
#if DEBUG
            using (new RivalCloseMeasurement("Court.Admin", GameMonth))
#endif
            if (F21RivalOrdinaryBillsAllowed(studio, firm)) {
                studio.PayStudioAdministration();
                PostStudioStaffAccrual(studio);
#if DEBUG
                using (new RivalCloseMeasurement("Court.Bonds", GameMonth))
#endif
                SettleCompanyBonds(id, studio);
            }
            else BillUnpaidCompanyBonds(a);
        } else if (a.Plan == CompanyWorkoutPlan.Divestiture) {
#if DEBUG
            using var divestTime = new RivalCloseMeasurement("Court.Divest", GameMonth);
#endif
            if (GameMonth >= bank.Until)
                foreach (var lot in OpenWorkoutLots(id).OrderBy(l => l.Reserve < 0).ThenBy(l => l.Id)) SettleCourtLot(lot);
            studio.PayStaffArrears();
            PostStudioStaffAccrual(studio);
            PayCourtSuppliers(studio, firm?.Manufacturing, true);
            PayCourtDebt(studio, bank, workoutDivestment: true);
            if (studio.SeniorPayrollDue <= 0 && bank.BankPrincipal == 0) SettleCompanyBonds(id, studio, divestment: true);
        }
        double tradeDue = CourtTradeDue(firm?.Manufacturing);
        double arrears = studio.SeniorPayrollDue + tradeDue + (bank.TermLoan == null ? (double)bank.BankPrincipal : 0);
#if DEBUG
        using (new RivalCloseMeasurement("Court.Observe", GameMonth))
#endif
        ObserveCompanyFinance(id, studio, studio.SeniorPayrollDue > 0 || bank.TermLoan?.Due > 0 || tradeDue > 0,
            studio.Money, studio.MonthlyStaffCost, arrears, bank.TermLoan, GameMonth);
        if (a.Phase == CompanyFinancePhase.Restructuring && a.Plan == null) {
#if DEBUG
            using var workoutTime = new RivalCloseMeasurement("Court.Workout", GameMonth);
#endif
            if (!TryChooseCompanyWorkout(id, CompanyWorkoutPlan.DebtForEquity) &&
                (a.BondDue > 0 || !TryChooseCompanyWorkout(id, CompanyWorkoutPlan.Extension)))
                TryChooseCompanyWorkout(id, CompanyWorkoutPlan.Divestiture);
        }
#if DEBUG
        using (new RivalCloseMeasurement("Court.Review", GameMonth))
#endif
        ReviewF22InvestorTerms(id, studio, GameMonth);
        if (firm == null || company.Tier != CompetitorTier.Full) return;
#if DEBUG
        using var creditTime = new RivalCloseMeasurement("Court.Credit", GameMonth);
#endif
        var quote = CourtCredit(studio, firm, bank, 0);
        a.Statement(GameMonth, !quote.Breach && !quote.Stop);
        bank.CoverageBreach = quote.Breach;
    }

    private void BillUnpaidCompanyBonds(CompanyFinanceAccount a)
    {
        if (a.LastBondClose >= GameMonth) return;
        a.LastBondClose = GameMonth;
        for (int i = 0; i < a.Bonds.Count; i++)
            if (a.Bonds[i].SignedMonth < GameMonth) a.Bonds[i] = CompanyFinanceRules.BillBond(a.Bonds[i]);
    }
}
