using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

/// <summary>
/// 贷款系统 — 公司财务运营中的借贷机制
/// </summary>
public class LoanSystem
{
    /// <summary>未偿还本金</summary>
    public float Principal { get; set; }

    /// <summary>月利率 (0.005 ~ 0.02)</summary>
    public float InterestRate { get; set; }

    /// <summary>剩余还款月数</summary>
    public int RemainingMonths { get; set; }

    /// <summary>月供</summary>
    public float MonthlyPayment { get; set; }

    internal bool ReducingBalance { get; private set; }

    /// <summary>逾期月数（不还月供累计）</summary>
    public int OverdueMonths { get; set; }

    /// <summary>是否有活跃贷款</summary>
    public bool HasActiveLoan => Principal > 0 && RemainingMonths > 0;

    /// <summary>根据公司资产和声誉计算最大贷款额度</summary>
    public float GetMaxLoanAmount(float cash, float monthlyRevenue, int reputation, bool isListed)
    {
        if (!GameplayInterceptors.Listening("loan.limit")) return BaseGetMaxLoanAmount(cash, monthlyRevenue, reputation, isListed);
        return (float)GameplayInterceptors.Number("loan.limit", new() { ["cash"] = cash, ["monthlyRevenue"] = monthlyRevenue, ["reputation"] = reputation, ["isListed"] = isListed },
            () => BaseGetMaxLoanAmount(cash, monthlyRevenue, reputation, isListed), 0, 1000000000000);
    }

    private float BaseGetMaxLoanAmount(float cash, float monthlyRevenue, int reputation, bool isListed)
    {
        float baseAmount = 200_000 + cash * 0.5f + monthlyRevenue * 12;
        float repMult = 1f + reputation / 100f;
        if (isListed) repMult += 0.5f;
        return baseAmount * repMult;
    }

    /// <summary>根据贷款额计算利率</summary>
    public float CalcInterestRate(float loanAmount, float maxLoan)
    {
        if (!GameplayInterceptors.Listening("loan.interest")) return BaseCalcInterestRate(loanAmount, maxLoan);
        return (float)GameplayInterceptors.Number("loan.interest", new() { ["loanAmount"] = loanAmount, ["maxLoan"] = maxLoan },
            () => BaseCalcInterestRate(loanAmount, maxLoan), 0, 10);
    }

    private float BaseCalcInterestRate(float loanAmount, float maxLoan)
    {
        float utilization = Math.Clamp(loanAmount / Math.Max(1, maxLoan), 0, 1);
        return .005f + .015f * utilization * utilization;
    }

    /// <summary>申请贷款</summary>
    public bool TakeLoan(float amount, float maxLoan)
    {
        if (HasActiveLoan || !float.IsFinite(amount) || !float.IsFinite(maxLoan) || amount <= 0 || amount > maxLoan) return false;
        ModAPI.FireHooks(ModAPI.GameHook.BeforeLoanTaken);
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeLoanTaken)) return false;
        Principal = amount;
        InterestRate = CalcInterestRate(amount, maxLoan);
        RemainingMonths = 12;
        ReducingBalance = true;
        MonthlyPayment = Principal / RemainingMonths + Principal * InterestRate;
        OverdueMonths = 0;
        return true;
    }

    // A billed installment is part of Principal, never a second principal liability.
    internal sealed record Installment(float Capital, float Interest);
    private readonly List<Installment> _due = new();
    internal float DueInterest => _due.Sum(row => row.Interest);
    internal float Due => _due.Sum(row => row.Capital + row.Interest);
    internal IReadOnlyList<Installment> Installments => _due;

    internal void BillNext()
    {
        int future = RemainingMonths - _due.Count;
        if (!HasActiveLoan || future <= 0) return;
        float capital = Math.Max(0, Principal - _due.Sum(row => row.Capital)) / future;
        float interest = ReducingBalance ? Principal * InterestRate : Math.Max(0, MonthlyPayment - capital);
        _due.Add(new(capital, interest));
    }

    // Oldest installment first, interest before capital within the installment.
    internal float FirstDue => _due.Count == 0 ? 0 : _due[0].Interest + _due[0].Capital;
    internal float CapitalInPayment(float payment) => _due.Count == 0 ? 0 :
        Math.Clamp(payment - _due[0].Interest, 0, _due[0].Capital);

    internal void ApplyPayment(float payment)
    {
        if (payment <= 0 || payment > FirstDue) throw new ArgumentOutOfRangeException(nameof(payment));
        var bill = _due[0];
        bool full = payment == FirstDue;
        float capital = full ? bill.Capital : CapitalInPayment(payment);
        Principal = Math.Max(0, Principal - capital);
        if (full)
        {
            _due.RemoveAt(0);
            RemainingMonths--;
        }
        else _due[0] = new(bill.Capital - capital, Math.Max(0, bill.Interest - payment));
        if (_due.Count == 0) OverdueMonths = 0;
        if (RemainingMonths == 0) PayOff();
        else if (ReducingBalance) MonthlyPayment = _due.Count > 0 ? FirstDue : Principal / RemainingMonths + Principal * InterestRate;
    }

    public float GetEarlyPayoff() => Principal + DueInterest;

    public void PayOff()
    {
        Principal = 0;
        RemainingMonths = OverdueMonths = 0;
        MonthlyPayment = 0;
        _due.Clear();
        ModAPI.FireHooks(ModAPI.GameHook.AfterLoanRepaid);
    }

    // Compatibility for callers that already debited a complete installment.
    public float ProcessMonthly()
    {
        if (_due.Count == 0) BillNext();
        float payment = FirstDue;
        if (payment > 0) ApplyPayment(payment);
        return payment;
    }

    internal void RestoreInstallments(JsonElement loan)
    {
        ReducingBalance = loan.TryGetProperty("reducingBalance", out var mode) && mode.ValueKind == JsonValueKind.True;
        if (loan.TryGetProperty("installments", out var block))
        {
            var rows = block.Deserialize<List<Installment>>();
            if (rows == null || rows.Count > RemainingMonths || rows.Any(row => row == null ||
                !float.IsFinite(row.Capital + row.Interest) || row.Capital < 0 || row.Interest < 0 || row.Capital + row.Interest <= 0) ||
                rows.Sum(row => row.Capital) > Principal + Math.Max(.01f, Principal * .000001f))
                throw new JsonException("Invalid outstanding installments");
            _due.AddRange(rows);
        }
        else for (int i = 0; i < Math.Min(OverdueMonths, RemainingMonths); i++) BillNext();
    }

    public Dictionary<string, object> Serialize()
    {
        return new()
        {
            ["principal"] = Principal,
            ["rate"] = InterestRate,
            ["months"] = RemainingMonths,
            ["payment"] = MonthlyPayment,
            ["reducingBalance"] = ReducingBalance,
            ["installments"] = JsonSerializer.SerializeToElement(_due),
            ["overdue"] = OverdueMonths
        };
    }

    public static LoanSystem Deserialize(Dictionary<string, object> d)
    {
        var result = new LoanSystem
        {
            Principal = Convert.ToSingle(d.GetValueOrDefault("principal", 0f)),
            InterestRate = Convert.ToSingle(d.GetValueOrDefault("rate", 0.01f)),
            RemainingMonths = Convert.ToInt32(d.GetValueOrDefault("months", 0)),
            MonthlyPayment = Convert.ToSingle(d.GetValueOrDefault("payment", 0f)),
            OverdueMonths = Convert.ToInt32(d.GetValueOrDefault("overdue", 0))
        };
        result.RestoreInstallments(JsonSerializer.SerializeToElement(d));
        return result;
    }
}
