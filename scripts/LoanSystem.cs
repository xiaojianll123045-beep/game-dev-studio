using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

/// <summary>
/// 贷款系统 — 公司财务运营中的借贷机制
/// </summary>
public partial class LoanSystem
{
    /// <summary>未偿还本金</summary>
    public float Principal
    {
        get => (float)ExactPrincipal;
        set => ExactPrincipal = decimal.Parse(value.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
    }
    internal decimal ExactPrincipal { get; private set; }

    /// <summary>签约月利率，产业银行报价的年率除以 12。</summary>
    public float InterestRate { get; set; }

    /// <summary>剩余还款月数</summary>
    public int RemainingMonths { get; set; }
    internal const int MaximumTermMonths = 60;

    /// <summary>月供</summary>
    public float MonthlyPayment { get; set; }

    internal bool ReducingBalance { get; private set; }
    internal bool LevelPayments { get; private set; }

    internal static double LevelInstallment(double principal, double monthlyRate, int months) =>
        monthlyRate < 1e-9 ? principal / months : principal * monthlyRate / (1 - Math.Pow(1 + monthlyRate, -months));

    private void RefreshNextPayment()
    {
        if (_due.Count > 0) MonthlyPayment = (float)FirstDueExact;
        else if (LevelPayments) MonthlyPayment = (float)LevelInstallment((double)ExactPrincipal, InterestRate, RemainingMonths);
        else if (ReducingBalance) MonthlyPayment = Principal / RemainingMonths + Principal * InterestRate;
    }
    internal float? FloatingAnnualMargin { get; private set; }
    internal sealed record BankScheduleIdentity(long Contract, int LastBilled);
    internal BankScheduleIdentity BankIdentity { get; private set; }

    // For an existing save this marks only future bills, never legacy arrears.
    internal void StartBankSchedule() => BankIdentity ??= new(1, 0);
    internal int NextBankSequence => checked((BankIdentity?.LastBilled ?? 0) + 1);

    internal void SetFloatingRate(double benchmark)
    {
        FloatingAnnualMargin = InterestRate * 12 - (float)benchmark;
    }

    internal void RepriceFloatingRate(double benchmark)
    {
        if (!HasActiveLoan || FloatingAnnualMargin is not float margin) return;
        InterestRate = (float)Math.Max(0,(benchmark + margin) / 12);
        RefreshNextPayment();
    }


    /// <summary>逾期月数（不还月供累计）</summary>
    public int OverdueMonths { get; set; }

    /// <summary>是否有活跃贷款</summary>
    public bool HasActiveLoan => ExactPrincipal > 0 && RemainingMonths > 0;

    // Restored contracts keep their signed rate. Only fresh offers consult the campaign bank.
    internal Func<float, (double Available, double AnnualRate)?> Underwrite { get; set; }

    /// <summary>根据公司资产和声誉计算最大贷款额度</summary>
    public float GetMaxLoanAmount(float cash, float monthlyRevenue, int reputation, bool isListed)
    {
        if (Underwrite?.Invoke(0) is {} bank) return (float)bank.Available;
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
        if (Underwrite?.Invoke(loanAmount) is {} bank) return (float)(bank.AnnualRate / 12);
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
    public bool TakeLoan(float amount, float maxLoan) => TakeLoan(amount, maxLoan, null);

    internal bool TakeLoan(float amount, float maxLoan, float? quotedRate, int months = 12,
        Func<float, (double Available, double AnnualRate)?> underwrite = null, bool levelPayments = false)
    {
        if (HasActiveLoan || !float.IsFinite(amount) || (double)amount >= (double)decimal.MaxValue || !float.IsFinite(maxLoan) || amount <= 0 || amount > maxLoan) return false;
        ModAPI.FireHooks(ModAPI.GameHook.BeforeLoanTaken);
        if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeLoanTaken)) return false;
        long contract = checked((BankIdentity?.Contract ?? 0) + 1);
        if (!SignTerms(amount, maxLoan, quotedRate, months, underwrite, levelPayments)) return false;
        BankIdentity = new(contract, 0);
        return true;
    }

    // Company-side origination has its own owner and never fires player hooks.
    internal bool SignTerms(float amount, float maxLoan, float? quotedRate, int months = 12,
        Func<float, (double Available, double AnnualRate)?> underwrite = null, bool levelPayments = false)
    {
        if (HasActiveLoan || !float.IsFinite(amount) || (double)amount >= (double)decimal.MaxValue || !float.IsFinite(maxLoan) || amount <= 0 || amount > maxLoan) return false;
        if (months is < 12 or > MaximumTermMonths || months % 12 != 0) return false;
        var bank = (underwrite ?? Underwrite)?.Invoke(amount);
        if (bank.HasValue && !(amount <= bank.Value.Available)) return false;
        float rate = bank.HasValue ? (float)(bank.Value.AnnualRate / 12) : CalcInterestRate(amount, maxLoan);
        if (!float.IsFinite(rate) || rate < 0) return false;
        if (quotedRate.HasValue && rate != quotedRate.Value) return false;
        FloatingAnnualMargin = null;
        Principal = amount;
        InterestRate = rate;
        RemainingMonths = months;
        ReducingBalance = true;
        LevelPayments = levelPayments;
        RefreshNextPayment();
        OverdueMonths = 0;
        return true;
    }

    // A billed installment is part of Principal, never a second principal liability.
    internal sealed record Installment(decimal Capital, decimal Interest)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public int BankSequence { get; init; }
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        public int BankDueMonth { get; init; }
        [System.Text.Json.Serialization.JsonIgnore] internal decimal Total => Capital + Interest;
    }
    private readonly List<Installment> _due = new();
    internal float DueInterest => (float)_due.Sum(row => row.Interest);
    internal float Due => (float)_due.Sum(row => row.Total);
    internal IReadOnlyList<Installment> Installments => _due;
    internal decimal BilledPrincipal => _due.Sum(row => row.Capital);
    internal decimal Payoff => ExactPrincipal + _due.Sum(row => row.Interest);

    internal decimal BillNext(int dueMonth = 0)
    {
        if (PreviewNextBankBill() is not { } bill) return 0;
        if (dueMonth > 0 && bill.Total > 0)
        {
            StartBankSchedule();
            int sequence = NextBankSequence;
            bill = bill with { BankSequence = sequence, BankDueMonth = dueMonth };
            BankIdentity = BankIdentity with { LastBilled = sequence };
        }
        _due.Add(bill);
        return bill.Capital;
    }

    internal Installment PreviewNextBankBill()
    {
        int future = RemainingMonths - _due.Count;
        if (!HasActiveLoan || future <= 0) return null;
        decimal unbilled = ExactPrincipal - BilledPrincipal;
        // Keep sub-cent precision and assign the division remainder to the final bill.
        decimal capital = future == 1 ? unbilled : Math.Min(unbilled, decimal.Round(unbilled / future, 8));
        if (LevelPayments && future > 1) {
            decimal scheduled = (decimal)LevelInstallment((double)unbilled, InterestRate, future);
            capital = Math.Clamp(decimal.Round(scheduled - unbilled * (decimal)(double)InterestRate, 8), 0, unbilled);
        }
        decimal interest = ReducingBalance ? ExactPrincipal * (decimal)(double)InterestRate : Math.Max(0, (decimal)(double)MonthlyPayment - capital);
        return new(capital, decimal.Round(interest, 8));
    }

    internal decimal FirstDueExact => _due.Count == 0 ? 0 : _due[0].Total;
    internal float FirstDue => (float)FirstDueExact;
    internal Installment QuoteDebitedPayment(float amount) => QuotePayment(amount == FirstDue ? FirstDueExact : (decimal)(double)amount);
    internal float CapitalInPayment(float amount) => (float)QuoteDebitedPayment(amount).Capital;
    internal void ApplyPayment(float amount, bool player = true)
    {
        if (!float.IsFinite(amount) || amount <= 0 || amount > FirstDue) throw new ArgumentOutOfRangeException(nameof(amount));
        ApplyPayment(QuoteDebitedPayment(amount), player);
    }
    internal Installment QuotePayment(decimal available, bool prepay = false)
    {
        if (available <= 0) return new(0, 0);
        if (_due.Count == 0) return new(prepay ? Math.Min(ExactPrincipal, available) : 0, 0);
        var bill = _due[0];
        decimal interest = Math.Min(bill.Interest, available);
        return new(Math.Min(bill.Capital, available - interest), interest);
    }

    internal void ApplyPayment(Installment payment, bool player)
    {
        if (payment.Total <= 0 || payment != QuotePayment(payment.Total, prepay: true)) throw new ArgumentOutOfRangeException(nameof(payment));
        ExactPrincipal -= payment.Capital;
        if (_due.Count > 0) {
            var bill = _due[0];
            if (bill.Total == payment.Total) { _due.RemoveAt(0); RemainingMonths--; }
            else _due[0] = bill with { Capital = bill.Capital - payment.Capital, Interest = bill.Interest - payment.Interest };
        }
        if (_due.Count == 0) OverdueMonths = 0;
        if (ExactPrincipal == 0 && Payoff == 0) ClearContract(player);
        else RefreshNextPayment();
    }

    internal double ContractInterestRemaining()
    {
        int count = RemainingMonths - _due.Count;
        double billed = (double)BilledPrincipal;
        double futureCapital = (double)(ExactPrincipal - BilledPrincipal);
        if (LevelPayments && count > 0)
            return Math.Max(0, count * LevelInstallment(futureCapital, InterestRate, count) - futureCapital) + count * billed * InterestRate;
        return ReducingBalance ? InterestRate * (count * billed + futureCapital * (count + 1) / 2) : Math.Max(0, count * (double)MonthlyPayment - futureCapital);
    }

    public float GetEarlyPayoff() => (float)Payoff;

    public void PayOff() => ClearContract(true);

    internal void ClearContract(bool player)
    {
        FloatingAnnualMargin = null;
        Principal = 0;
        RemainingMonths = OverdueMonths = 0;
        MonthlyPayment = 0;
        _due.Clear();
        if (player) ModAPI.FireHooks(ModAPI.GameHook.AfterLoanRepaid);
    }

    // Compatibility for callers that already debited a complete installment.
    public float ProcessMonthly()
    {
        if (_due.Count == 0) BillNext();
        var payment = QuotePayment(FirstDueExact);
        if (payment.Total > 0) ApplyPayment(payment, true);
        return (float)payment.Total;
    }

    internal void RestoreInstallments(JsonElement loan, bool readPrincipal = true)
    {
        BankIdentity = loan.TryGetProperty("bankIdentity", out var identity) && identity.ValueKind != JsonValueKind.Null
            ? identity.Deserialize<BankScheduleIdentity>() : null;
        if (BankIdentity is { } bank && (bank.Contract <= 0 || bank.LastBilled < 0))
            throw new JsonException("Invalid bank schedule identity");
        if (readPrincipal && loan.TryGetProperty("principal", out _))
            ExactPrincipal = loan.GetProperty("principal").GetDecimal();
        if (loan.TryGetProperty("floatingAnnualMargin",out var floating) && floating.ValueKind != JsonValueKind.Null) {
            float margin = floating.GetSingle();
            if (!float.IsFinite(margin)) throw new JsonException("Invalid floating loan margin");
            FloatingAnnualMargin = margin;
        }
        ReducingBalance = loan.TryGetProperty("reducingBalance", out var mode) && mode.ValueKind == JsonValueKind.True;
        LevelPayments = ReducingBalance && loan.TryGetProperty("levelPayments", out var level) && level.ValueKind == JsonValueKind.True;
        if (loan.TryGetProperty("installments", out var block))
        {
            var rows = block.Deserialize<List<Installment>>();
            if (rows == null || rows.Count > RemainingMonths || rows.Any(row => row == null ||
                row.Capital < 0 || row.Interest < 0 || row.Capital + row.Interest <= 0) ||
                rows.Sum(row => row.Capital) > ExactPrincipal + Math.Max(.01m, ExactPrincipal * .000001m))
                throw new JsonException("Invalid outstanding installments");
            // Old float bills can exceed the saved balance by a fraction or leave a tail at maturity.
            decimal allocated = 0;
            int priorSequence = 0, priorMonth = 0;
            foreach (var bill in rows) {
                if (bill.BankSequence < 0 || bill.BankDueMonth < 0 ||
                    (bill.BankSequence == 0) != (bill.BankDueMonth == 0) ||
                    (bill.BankSequence == 0 ? priorSequence > 0 : BankIdentity == null || bill.BankSequence <= priorSequence ||
                        bill.BankSequence > BankIdentity.LastBilled || bill.BankDueMonth <= priorMonth))
                    throw new JsonException("Invalid bank installment identity");
                priorSequence = bill.BankSequence;
                priorMonth = bill.BankDueMonth;
                decimal cap = Math.Min(bill.Capital, ExactPrincipal - allocated);
                if (_due.Count + 1 == RemainingMonths) cap = ExactPrincipal - allocated;
                _due.Add(bill with { Capital = cap });
                allocated += cap;
            }
        }
        else for (int i = 0; i < Math.Min(OverdueMonths, RemainingMonths); i++) BillNext();
    }

    internal void ValidateBankBillDates(int savedMonth)
    {
        if (_due.Any(bill => bill.BankDueMonth > savedMonth))
            throw new JsonException("Bank installment was billed after the save month");
    }

    public Dictionary<string, object> Serialize()
    {
        return new()
        {
            ["principal"] = ExactPrincipal,
            ["rate"] = InterestRate,
            ["months"] = RemainingMonths,
            ["payment"] = MonthlyPayment,
            ["reducingBalance"] = ReducingBalance,
            ["levelPayments"] = LevelPayments,
            ["floatingAnnualMargin"] = FloatingAnnualMargin,
            ["bankIdentity"] = BankIdentity,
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
