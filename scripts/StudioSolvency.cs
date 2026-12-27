using Godot;
using System;
using System.Linq;
using System.Text.Json;

// Keep wages with the existing persistent account so older careers retain their balance.
public partial class VictoryManager
{
    internal float WagesDue { get => _progress.WageArrears; set => _progress.WageArrears = value; }
}

public partial class GameManager
{
    private const int DefaultLimit = 3;
    [Flags] private enum Bill { Wages = 1, Rent = 2, Maintenance = 4, Loan = 8, SocialInsurance = 16 }
    private sealed class CloseAccount
    {
        public int BillingMonth { get; set; } = -1;
        public int Billed { get; set; }
        public int LastClose { get; set; } = -1;
        public int Defaults { get; set; }
        public float Rent { get; set; }
        public float Maintenance { get; set; }
        public float F19SocialInsuranceDue { get; set; }
        public F19CrunchLedger F19Crunch { get; set; } = new();
        public float OperatingFlow { get; set; }
        public System.Collections.Generic.List<F06ContractRefund> F06Refunds { get; set; } = new();
    }

    private CloseAccount _account = new();
    private bool _closingMonth;
    private bool TerminalDefault => _account.Defaults == DefaultLimit;
    internal float SeniorDue => (_victoryMgr?.WagesDue ?? 0) + _account.Rent + _account.Maintenance + F06ContractRefundDue + _account.F19SocialInsuranceDue;
    internal float StudioDue => SeniorDue + Loan.Due;
    private int Defaults => StudioDue > 0 ? _account.Defaults : 0;

    private bool FirstBill(Bill kind)
    {
        if (GameMonth <= _account.LastClose || TerminalDefault) return false;
        if (_account.BillingMonth != GameMonth)
        {
            _account.BillingMonth = GameMonth;
            _account.Billed = 0;
        }
        if ((_account.Billed & (int)kind) != 0) return false;
        _account.Billed |= (int)kind;
        return true;
    }

    internal void BillStudioWages(float amount)
    {
        if (amount <= 0 || !FirstBill(Bill.Wages)) return;
        F19AttributeCrunchPayroll();
        _victoryMgr.WagesDue += amount;
        PayWages();
    }

    internal void F19BillSocialInsurance(float amount)
    {
        if (amount <= 0 || !FirstBill(Bill.SocialInsurance)) return;
        _account.F19SocialInsuranceDue += amount;
        F19PaySocialInsurance();
    }

    private void F19PaySocialInsurance()
    {
        float due = _account.F19SocialInsuranceDue;
        _account.F19SocialInsuranceDue = SettleDmPlayerOperatingDue("social-insurance", due, Pay);

        float Pay()
        {
            float amount = Math.Min(_res.Money, due);
            return !_gameOver && amount > 0 && _res.SpendMoney(amount, "salary", null, "fix.f19.social_insurance")
                ? due - amount : due;
        }
    }

    internal void BillStudioRent(float amount)
    {
        if (!FirstBill(Bill.Rent)) return;
        _account.Rent += amount;
        if (HasIndustryCampaign && _closingMonth) _account.Rent = PayOperatingBill(_account.Rent, "rent");
        else PayRentAndWages();
    }

    private float PayOperatingBill(float balance, string category)
    {
        return SettleDmPlayerOperatingDue(category, balance, Pay);

        float Pay()
        {
            float paid = Math.Min(_res.Money, balance);
            return !_gameOver && paid > 0 && _res.SpendMoney(paid, category) ? balance - paid : balance;
        }
    }

    private void PayWages()
    {
        _victoryMgr.WagesDue = PayOperatingBill(_victoryMgr.WagesDue, "salary");
    }

    private void PayRentAndWages()
    {
        PayWages();
        _account.Rent = PayOperatingBill(_account.Rent, "rent");
    }

    internal void PaySeniorBills()
    {
        if (HasIndustryCampaign && _closingMonth) return;
        SettleSeniorClaims();
    }

    private void SettleSeniorClaims()
    {
        PayRentAndWages();
        F19PaySocialInsurance();
        _account.Maintenance = PayOperatingBill(_account.Maintenance, "engine_maintenance");
        SettleDmPlayerHardDue("contract-refund", DmFirmMajor(F06ContractRefundDue), () =>
        {
            PayF06ContractRefunds();
            return DmFirmMajor(F06ContractRefundDue);
        });
    }

    private void ResumeF21PriorityBills()
    {
        if (_gameOver || TerminalDefault) return;
        if (StudioDue > 0 || HasIndustryCampaign && GetCompanyFinance().BondDue > 0) SettleDue();
    }

    private void SettleDue()
    {
        if (_dmPlayerBankPaying) return;
        var scheduled = DmPlayerBankDueNow();
        if (scheduled != null && (_gameOver || TerminalDefault || PlayerFinanceFrozen ||
            !Loan.Installments.Any(row => row.BankDueMonth == GameMonth)))
        {
            DmFirmRiskOpen.ClearDue(scheduled);
            scheduled = null;
        }
        if (_gameOver || TerminalDefault) return;
        SettleSeniorClaims();
        if (PlayerFinanceFrozen)
        {
            if (scheduled != null) DmFirmRiskOpen.ClearDue(scheduled);
            return;
        }
        if (SeniorDue > 0) {
            decimal legacyDue = Loan.Installments.Where(row => row.BankSequence == 0).Sum(row => row.Total);
            SettleDmPlayerHardDue("bank-installment-deferred", legacyDue, () => legacyDue);
            if (scheduled != null) ResolveDmPlayerBankDue(scheduled, blocked: true);
            if (HasIndustryCampaign) SettleDmPlayerBonds(blocked: true);
            return;
        }
        while (Loan.FirstDueExact > 0)
        {
            var bill = Loan.Installments[0];
            decimal unpaid;
            if (scheduled != null && bill.BankSequence > 0 &&
                DmBankId(Loan.BankIdentity.Contract, bill.BankSequence) == scheduled.Id)
            {
                unpaid = ResolveDmPlayerBankDue(scheduled, blocked: false);
                scheduled = null;
            }
            else unpaid = RetryDmPlayerBankInstallment(bill);
            if (unpaid >= bill.Total) break;
        }
        if (scheduled != null) ResolveDmPlayerBankDue(scheduled, blocked: true);
        if (HasIndustryCampaign) SettleDmPlayerBonds(blocked: Loan.Due > 0);
    }

    private void SettleDmPlayerBonds(bool blocked)
    {
        var company = GetCompanyFinance();
        if (blocked || DmFirmRiskOpen != null) BillUnpaidCompanyBonds(company);
        SettleDmPlayerHardDue("company-bond", company.BondDue, () =>
        {
            if (!blocked) SettleCompanyBonds(0, null);
            return company.BondDue;
        });
    }

    private void ClearObservationIfPaid()
    {
        if (!TerminalDefault && StudioDue == 0) _account.Defaults = 0;
    }

    private bool CloseSolvency(bool settleDue = true)
    {
        if (GameMonth <= _account.LastClose || TerminalDefault) return false;
        if (settleDue) SettleDue();
        if (HasIndustryCampaign) {
            if (KernelLastStatement is {} close && close.Month == GameMonth) ClosePlayerCompanyFinance(close);
            _account.LastClose = GameMonth;
            _account.OperatingFlow = _res.OperatingCashFlow;
            _account.Defaults = GetCompanyFinance().DefaultMonths;
            if (!PlayerFinanceFrozen) Loan.OverdueMonths = Loan.Due > 0 ? Loan.OverdueMonths + 1 : 0;
            TickPlayerCourtCase();
            CompleteDmPlayerRiskReview();
            return true;
        }
        if (StudioDue > 0 && _account.Defaults == DefaultLimit - 1 && IndustryRescueAwaitingDecision)
        {
            Crisis.DeferredSolvencyMonth = GameMonth;
            return false;
        }
        int previous = _account.Defaults;
        _account.LastClose = GameMonth;
        _account.OperatingFlow = _res.OperatingCashFlow;
        _account.Defaults = StudioDue > 0 ? previous + 1 : 0;
        Loan.OverdueMonths = Loan.Due > 0 ? Loan.OverdueMonths + 1 : 0;
        if (TerminalDefault && !TryRestructureIndustry())
        {
            RecordInboxItem(InboxEventKind.CompanyLiquidation, "baseline:player", Founder.CompanyName);
            ShowGameOver();
        }
        return true;
    }

    private string SaveSolvency()
    {
        ClearObservationIfPaid();
        return JsonSerializer.Serialize(_account);
    }
    private static CloseAccount ReadSolvency(JsonElement root, int month)
    {
        if (!root.TryGetProperty("studioSolvency", out var block)) return new() { LastClose = month };
        var state = block.Deserialize<CloseAccount>();
        if (state == null || state.LastClose < -1 || state.LastClose > month || state.BillingMonth < -1 ||
            state.BillingMonth > month || state.Billed is < 0 or > 31 || state.Defaults is < 0 or > DefaultLimit ||
            state.F06Refunds == null || !state.F06Refunds.TrueForAll(r => r != null && float.IsFinite(r.Balance) && r.Balance > 0) ||
            state.Rent < 0 || state.Maintenance < 0 || state.F19SocialInsuranceDue < 0 ||
            state.F19Crunch == null || !state.F19Crunch.Valid(month) ||
            !float.IsFinite(state.Rent + state.Maintenance + state.F19SocialInsuranceDue) || !float.IsFinite(state.OperatingFlow))
            throw new JsonException("Invalid studio close");
        return state;
    }

    private void RestoreSolvency(JsonElement root)
    {
        _account = ReadSolvency(root, GameMonth);
        if (HasIndustryCampaign) DynamicMarket.Enterprise?.Risk?.RebuildQueues();
        if (!root.TryGetProperty("studioSolvency", out _) && StudioDue > 0) _account.Defaults = 1;
        if (!HasIndustryCampaign && TerminalDefault) Callable.From(() => { if (TerminalDefault && IsInsideTree() && !TryRestructureIndustry()) ShowGameOver(); }).CallDeferred();
    }

    private static LoanSystem ReadStudioLoan(JsonElement root)
    {
        if (!root.TryGetProperty("loan", out var block)) return new();
        var loan = new LoanSystem
        {
            Principal = TryGetPropFloat(block, "principal", 0),
            InterestRate = TryGetPropFloat(block, "rate", .01f),
            RemainingMonths = TryGetPropInt(block, "months", 0),
            MonthlyPayment = TryGetPropFloat(block, "payment", 0),
            OverdueMonths = TryGetPropInt(block, "overdue", 0)
        };
        if (!float.IsFinite(loan.Principal + loan.MonthlyPayment + loan.InterestRate) || loan.Principal < 0 ||
            loan.MonthlyPayment < 0 || loan.RemainingMonths is < 0 or > CompanyFinanceRules.MaximumExtendedBankMonths || loan.OverdueMonths < 0)
            throw new JsonException("Invalid studio loan");
        if (!block.TryGetProperty("outstandingPrincipal", out _)) loan.Principal *= loan.RemainingMonths / 12f;
        loan.RestoreInstallments(block, readPrincipal: block.TryGetProperty("outstandingPrincipal", out _));
        return loan;
    }
}
