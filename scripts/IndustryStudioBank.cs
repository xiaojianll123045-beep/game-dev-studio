using System.Collections.Generic;
using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using WorldEconomy;

public sealed partial class CompetitorWorkout
{
    public int LastBankBill { get; set; } = -1;
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] internal Area? BankRegion { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool BankCalled { get; set; }
    [JsonIgnore] internal decimal BilledCapital => BankCalled ? BankPrincipal : TermLoan?.BilledPrincipal ?? 0;
    public bool CoverageBreach { get; set; }
    public double StaffWriteOff { get; set; }
    private LoanSystem _termLoan;
    private long _bankContractGeneration;
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    internal long BankContractGeneration
    {
        get => _bankContractGeneration;
        private set => _bankContractGeneration = value >= 0 ? value : throw new JsonException("Invalid competitor bank contract generation");
    }
    [JsonIgnore] internal LoanSystem TermLoan
    {
        get => _termLoan;
        set
        {
            if (value != null && !ReferenceEquals(_termLoan, value))
                BankContractGeneration = checked(BankContractGeneration + 1);
            _termLoan = value;
        }
    }
    internal void IdentifyExistingBankContract()
    {
        if (BankContractGeneration == 0 && _termLoan != null) BankContractGeneration = 1;
    }
    [JsonIgnore] internal double BankPayoff => TermLoan != null ? (double)TermLoan.Payoff : (double)BankPrincipal;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? InstalmentContract {
        get => TermLoan == null ? null : JsonSerializer.SerializeToElement(TermLoan.Serialize());
        set {
            if (value is not {} v) { TermLoan = null; return; }
            var loan = new LoanSystem {
                Principal = v.GetProperty("principal").GetSingle(), InterestRate = v.GetProperty("rate").GetSingle(),
                RemainingMonths = v.GetProperty("months").GetInt32(), MonthlyPayment = v.GetProperty("payment").GetSingle(),
                OverdueMonths = v.GetProperty("overdue").GetInt32()
            };
            if (!loan.HasActiveLoan || loan.RemainingMonths > CompanyFinanceRules.MaximumExtendedBankMonths || loan.OverdueMonths < 0 || loan.InterestRate < 0 ||
                loan.MonthlyPayment < 0 || !float.IsFinite(loan.Principal + loan.MonthlyPayment + loan.InterestRate))
                throw new JsonException("Invalid competitor bank contract");
            loan.RestoreInstallments(v);
            _termLoan = loan; // The separately saved generation belongs to this same contract.
        }
    }
}

public partial class GameManager
{
    internal float StudioHiringLiabilities(AIStudio s) => s.SeniorPayrollDue + (HasIndustryCampaign
        ? Court.Companies.GetValueOrDefault(CompetitorCompanyId(s.Name))?.TermLoan?.Due ?? 0 : 0);

    private void SettleStudioBank(AIStudio studio, CompetitorWorkout workout, bool accelerate = false, bool ordinary = false)
    {
        if (workout.TermLoan is not {} loan) return;
        bool planned = ordinary && !accelerate && !workout.BankCalled && DmFirmRiskOpen is { } risk &&
            _dmFirmRiskPhase == DmRivalBankPhase &&
            risk.Pending.ContainsKey(DmRivalBankId(CompetitorCompanyId(studio.Name), workout.BankContractGeneration, GameMonth));
        if (workout.LastBankBill < GameMonth) {
            var region = workout.BankRegion ?? BankArea(studio.Name);
            if (loan.FloatingAnnualMargin.HasValue)
                loan.RepriceFloatingRate((double)(EconomicRegion(region.ToString())?.NextAnnualLoanRate ?? EconomyRules.BaseAnnualRate));
            decimal due = loan.BillNext(planned ? GameMonth : 0);
            if (!workout.BankCalled && due > 0) PostRivalBank(studio.Name, workout, Credit.Book(due: due));
            workout.LastBankBill = GameMonth;
            if (loan.FirstDue > 0) loan.OverdueMonths++;
        }
        if (accelerate) CallStudioPrincipal(studio.Name, workout);
        studio.PayStaffArrears();
        PostStudioStaffAccrual(studio);
        var scheduled = planned ? ConfirmDmRivalBankDue(studio, workout, loan) : null;
        void PostPayment(LoanSystem.Installment payment)
        {
            studio.PostBankCash(-payment.Interest, StudioCashKind.Interest);
            studio.PostBankCash(-payment.Capital, StudioCashKind.Principal);
            loan.ApplyPayment(payment, player: false);
            if (payment.Capital <= 0) return;
            workout.BankRecovery += payment.Capital;
            PostRivalBank(studio.Name, workout, Credit.Book(repaid: payment.Capital));
        }
        while (loan.HasActiveLoan) {
            var payment = loan.QuotePayment(studio.Wallet.Available, prepay: accelerate);
            if (scheduled != null && loan.Installments.FirstOrDefault() is { } bill && bill.BankDueMonth == GameMonth)
            {
                DmFirmRiskOpen.ResolveDue(scheduled, scheduled.At, DmFirmRivalCash(studio), () =>
                {
                    if (payment.Total > 0) PostPayment(payment);
                    return DmFirmMinor(bill.Total - payment.Total);
                }, independentCompanyOrder: true);
                scheduled = null;
                if (payment.Total < bill.Total) break;
                continue;
            }
            if (payment.Total == 0) break;
            PostPayment(payment);
        }
        if (scheduled != null)
            DmFirmRiskOpen.ResolveDue(scheduled, scheduled.At, DmFirmRivalCash(studio), () => scheduled.Amount,
                independentCompanyOrder: true);
        if (studio.FinanceBook is {} accounts) {
            double accrued = loan.DueInterest;
            accounts.Period(StudioPostingMonth).Interest += accrued - accounts.PriorBankInterest;
            accounts.PriorBankInterest = accrued;
        }
        workout.BankPrincipal = loan.ExactPrincipal;
        if (!loan.HasActiveLoan) workout.TermLoan = null;
    }

    private void CallStudioPrincipal(string name, CompetitorWorkout workout)
    {
        if (workout.BankCalled) return;
        decimal future = workout.BankPrincipal - workout.BilledCapital;
        if (future > 0) PostRivalBank(name, workout, Credit.Book(accelerated: future));
        workout.BankCalled = true;
        RetireDmRivalBankDue(CompetitorCompanyId(name));
    }

    internal float WriteOffStudioBank(AIStudio studio)
    {
        if (!HasIndustryCampaign || PopulationCompany(studio.Name) is not {} company ||
            Court.Companies.GetValueOrDefault(company.Id) is not { BankPrincipal: > 0 } account) return 0;
        CallStudioPrincipal(studio.Name, account);
        double claim = account.BankPayoff;
        PostRivalBank(studio.Name, account, Credit.Book(loss: account.BankPrincipal));
        account.BankWriteOff = claim; // Court receipt includes accrued interest. The regional ledger carries only principal.
        account.TermLoan = null;
        account.BankPrincipal = 0;
        RetireDmRivalBankDue(company.Id);
        return (float)claim;
    }
}
