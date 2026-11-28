using Godot;
using System;
using System.Text.Json;

// Wages already have a persistent owner (including in older saves and the comeback ending).
public partial class VictoryManager
{
    internal float WagesDue { get => _progress.WageArrears; set => _progress.WageArrears = value; }
    internal void NoteUnpaidWages() => _progress.FinancialCrisis = true;
}

public partial class GameManager
{
    private const int DefaultLimit = 3;
    [Flags] private enum Bill { Wages = 1, Rent = 2, Maintenance = 4, Loan = 8 }
    private sealed class CloseAccount
    {
        public int BillingMonth { get; set; } = -1;
        public int Billed { get; set; }
        public int LastClose { get; set; } = -1;
        public int Defaults { get; set; }
        public float Rent { get; set; }
        public float Maintenance { get; set; }
        public float OperatingFlow { get; set; }
    }

    private CloseAccount _account = new();
    private bool _closingMonth;
    private bool TerminalDefault => _account.Defaults == DefaultLimit;
    internal float SeniorDue => (_victoryMgr?.WagesDue ?? 0) + _account.Rent + _account.Maintenance;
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
        _victoryMgr.WagesDue += amount;
        PayWages();
    }

    internal void BillStudioRent(float amount)
    {
        if (!FirstBill(Bill.Rent)) return;
        _account.Rent += amount;
        PayRentAndWages();
    }

    private float PayOperatingBill(float balance, string category)
    {
        float paid = Math.Min(_res.Money, balance);
        return !_gameOver && paid > 0 && _res.SpendMoney(paid, category) ? balance - paid : balance;
    }

    private void PayWages()
    {
        _victoryMgr.WagesDue = PayOperatingBill(_victoryMgr.WagesDue, "salary");
        if (_victoryMgr.WagesDue > 0) _victoryMgr.NoteUnpaidWages();
    }

    private void PayRentAndWages()
    {
        PayWages();
        _account.Rent = PayOperatingBill(_account.Rent, "rent");
    }

    internal void PaySeniorBills()
    {
        PayRentAndWages();
        _account.Maintenance = PayOperatingBill(_account.Maintenance, "engine_maintenance");
    }

    private void SettleDue()
    {
        if (_gameOver || TerminalDefault) return;
        PaySeniorBills();
        while (Loan.FirstDue > 0 && _res.Money > 0)
        {
            float amount = Math.Min(Loan.FirstDue, _res.Money);
            if (!_res.SpendMoney(amount, "loan_payment")) break;
            Loan.ApplyPayment(amount);
        }
    }

    private void ClearObservationIfPaid()
    {
        if (!TerminalDefault && StudioDue == 0) _account.Defaults = 0;
    }

    private bool CloseSolvency()
    {
        if (GameMonth <= _account.LastClose || TerminalDefault) return false;
        SettleDue();
        int previous = _account.Defaults;
        _account.LastClose = GameMonth;
        _account.OperatingFlow = _res.OperatingCashFlow;
        _account.Defaults = StudioDue > 0 ? previous + 1 : 0;
        Loan.OverdueMonths = Loan.Due > 0 ? Loan.OverdueMonths + 1 : 0;
        if (TerminalDefault) ShowGameOver();
        else if (Defaults > 0 || previous > 0)
            ShowToast(BusinessText("到期应付款", "Bills due"), SolvencyStatus(), Defaults > 0 ? DeskGold : DeskMint);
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
            state.BillingMonth > month || state.Billed is < 0 or > 15 || state.Defaults is < 0 or > DefaultLimit ||
            state.Rent < 0 || state.Maintenance < 0 || !float.IsFinite(state.Rent + state.Maintenance) || !float.IsFinite(state.OperatingFlow))
            throw new JsonException("Invalid studio close");
        return state;
    }

    private void RestoreSolvency(JsonElement root)
    {
        _account = ReadSolvency(root, GameMonth);
        if (!root.TryGetProperty("studioSolvency", out _) && StudioDue > 0) _account.Defaults = 1;
        if (TerminalDefault) Callable.From(() => { if (TerminalDefault && IsInsideTree()) ShowGameOver(); }).CallDeferred();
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
            loan.MonthlyPayment < 0 || loan.RemainingMonths is < 0 or > 12 || loan.OverdueMonths < 0)
            throw new JsonException("Invalid studio loan");
        if (!block.TryGetProperty("outstandingPrincipal", out _)) loan.Principal *= loan.RemainingMonths / 12f;
        loan.RestoreInstallments(block);
        return loan;
    }
}
