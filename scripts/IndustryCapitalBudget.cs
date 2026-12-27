using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    // Migrate prepaid plan instalments and pending one-off supplements exactly once, including old saves.
    private void CapitalFundRemaining(IndustryKernelBudget budget, int end)
    {
        for (int i = 0; i < Gov.MonthlyPlan.Length; i++)
        {
            double unspent = Gov.MonthlyPlan[i] * Gov.PaymentMonthsLeft + Gov.Supplement[i];
            if (unspent > 0) budget.Allocate(budget.LastMonth + 1, end, i, unspent);
            Gov.MonthlyPlan[i] = Gov.Supplement[i] = 0;
        }
        Gov.PaymentMonthsLeft = 0;
    }

    private double CapitalBudgetForClose(int area)
    {
        var b = Kernel.Budget;
        if (b.LastMonth == GameMonth) return b.Released[area];
        int months = 12 - (GameMonth - 1) % 12;
        return (b.Remaining[area] + Gov.Supplement[area]) / months + (Gov.PaymentMonthsLeft > 0 ? Gov.MonthlyPlan[area] : 0);
    }

    private static bool ValidCapitalAccounts(IndustryKernelFinance f)
    {
        static bool Amount(double n) => n >= 0 && double.IsFinite(n);
        var p = f.Pending;
        return f.LastLineId >= 0 && Amount(f.PriorDivisionAssets ?? 0) && Amount(f.PriorPayables ?? 0) && Amount(f.PriorInterestDue ?? 0) &&
            double.IsFinite(p.Opening ?? 0) && Amount(p.Receipts) && Amount(p.Payments) && Amount(p.FinancingIn) && Amount(p.FinancingOut) &&
            Amount(p.EquipmentEscrowCapex) && Amount(p.Capex) && Amount(p.DivisionCapex ?? 0) && Amount(p.ConvertedPayables) && Amount(p.ConvertedInterest) &&
            Amount(p.InterestAccrual) && Amount(p.DisposedBasis) && Amount(p.DisposalProceeds) && Amount(p.Interest) && Amount(p.Recurring) &&
            f.RollingEbitda is { Length: 12 } && f.RollingEbitda.All(double.IsFinite) && f.RollingCoreProfit is { Length: 12 } && f.RollingCoreProfit.All(double.IsFinite) &&
            f.Assets.All(a => a != null && Amount(a.Cost) && a.Owner >= -3 && a.Owner <= f.LastLineId) &&
            f.Statements.All(s => s != null && Amount(s.Debt) && Amount(s.MarketCap) && Amount(s.Rate) && Amount(s.Credit) &&
                double.IsFinite(s.Profit) && double.IsFinite(s.OperatingExpense) && double.IsFinite(s.Interest) && double.IsFinite(s.DisposalGain));
    }

    private static bool ValidCapitalTransfers(IndustryKernelBudget b, int month) => b.Transfers != null && b.Transfers.All(t =>
        t != null && t.Month >= 0 && t.Month <= month && (uint)t.From < 6 && (uint)t.To < 6 && t.From != t.To &&
        double.IsFinite(t.Gross) && double.IsFinite(t.Loss) && t.Gross > 0 && t.Loss >= 0 && t.Loss <= t.Gross);

    private void DrawCapitalTransfers(VBoxContainer body, Action<Func<bool>> act)
    {
        var b = Kernel.Budget;
        var card = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(card, BusinessText("跨部门调拨", "Department budget transfers"));
        var controls = WorkspaceUi.Actions(); card.AddChild(controls);
        var from = new OptionButton(); var to = new OptionButton();
        for (int i = 0; i < b.Remaining.Length; i++)
        {
            from.AddItem($"{AreaTitle(i)}   ¥{CapitalUnspent(i):N0}");
            to.AddItem(AreaTitle(i));
        }
        to.Select(1); controls.AddChild(from); controls.AddChild(to);
        var amount = new SpinBox { MinValue = 0, MaxValue = Enumerable.Range(0, 6).Max(CapitalUnspent), Step = 1, Prefix = "¥" };
        controls.AddChild(amount);
        var preview = WorkspaceUi.Text(""); card.AddChild(preview);
        void Preview() => preview.Text = BusinessText("到达预算 / 调拨损耗", "Budget received / transfer loss") +
            $"   ¥{amount.Value * (1 - KernelRules.ShiftFriction):N2} / {amount.Value * KernelRules.ShiftFriction:N2}";
        amount.ValueChanged += _ => Preview(); Preview();
        GovernanceButton(controls, BusinessText("确认调拨", "Transfer budget"), () => act(() =>
            ShiftCapitalBudget(from.Selected, to.Selected, amount.Value)), CanShiftCapitalBudget && amount.MaxValue >= 1);
        foreach (var t in b.Transfers.Where(t => CalendarYearAt(t.Month) == IndustryYear))
            card.AddChild(WorkspaceUi.Text($"{CalendarYearAt(t.Month)}-{t.Month % 12 + 1:D2}   {AreaTitle(t.From)} −¥{t.Gross:N2} → {AreaTitle(t.To)} +¥{t.Gross - t.Loss:N2}   " +
                BusinessText("损耗", "Loss") + $" ¥{t.Loss:N2}"));
    }

    private bool CanShiftCapitalBudget => IndustryGroupActive && !_gameOver && !_closingMonth && GameMonth % 12 != 0 && GameMonth >= Gov.EnforcedUntil;

    private bool ShiftCapitalBudget(int from, int to, double amount)
    {
        if (!CanShiftCapitalBudget || (uint)from >= 6 || (uint)to >= 6 || from == to || !double.IsFinite(amount) ||
            amount <= 0 || amount > CapitalUnspent(from)) return false;
        var budget = Kernel.Budget;
        CapitalFundRemaining(budget, (GameMonth / 12 + 1) * 12);
        budget.Shift(from, to, amount, KernelRules);
        return true;
    }

    private double CapitalUnspent(int area) => Kernel.Budget.Remaining[area] + Gov.MonthlyPlan[area] * Gov.PaymentMonthsLeft + Gov.Supplement[area];
}
