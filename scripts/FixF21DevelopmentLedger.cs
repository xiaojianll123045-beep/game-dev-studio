using System;
using System.Collections.Generic;
using System.Linq;

public sealed record FixF21DevelopmentPeriod(double Additions = 0, double Amortization = 0, double Impairment = 0, double BookValue = 0)
{
    internal double TaxAdjustment => Amortization + Impairment - Additions;
}

public sealed record FixF21DevelopmentAsset(string Id, double Balance, int? ReadyMonth = null, double MonthlyCharge = 0, double PendingAddition = 0);

public sealed class FixF21DevelopmentLedger
{
    public List<FixF21DevelopmentAsset> Assets { get; set; } = new();
    public int ClosedMonth { get; set; }
    public List<FixF21DevelopmentAsset> Abandoned { get; set; } = new();
    internal double BookValue => Assets.Sum(a => a.Balance);

    internal void MarkAbandoned(string id)
    {
        int index = Assets.FindIndex(a => a.Id == id);
        if (index < 0) return;
        Abandoned.Add(Assets[index]);
        Assets.RemoveAt(index);
    }

    internal void Attribute(string id, double cost)
    {
        if (cost <= 0 || !double.IsFinite(cost)) return;
        int index = Assets.FindIndex(a => a.Id == id);
        if (index < 0) { Assets.Add(new(id, 0, PendingAddition: cost)); return; }
        var asset = Assets[index];
        if (asset.ReadyMonth == null) Assets[index] = asset with { PendingAddition = asset.PendingAddition + cost };
    }

    internal FixF21DevelopmentPeriod Close(int month, int usefulMonths, Func<string, (bool Active, int? Available)> state)
    {
        if (month <= ClosedMonth) return new(BookValue: BookValue);
        double additions = Abandoned.Sum(a => a.PendingAddition), amortization = 0;
        double impairment = Abandoned.Sum(a => a.Balance + a.PendingAddition);
        Abandoned.Clear();
        for (int i = Assets.Count - 1; i >= 0; i--) {
            var asset = Assets[i];
            var (active, available) = state(asset.Id);
            double balance = asset.Balance + asset.PendingAddition;
            additions += asset.PendingAddition;
            if (!active && available == null) {
                impairment += balance;
                Assets.RemoveAt(i);
                continue;
            }
            int? ready = asset.ReadyMonth ?? (available.HasValue ? Math.Max(ClosedMonth + 1, available.Value) : null);
            double charge = asset.ReadyMonth.HasValue ? asset.MonthlyCharge : ready.HasValue ? balance / usefulMonths : 0;
            if (ready <= month) {
                double deduction = Math.Min(balance, charge * (month - Math.Max(ClosedMonth + 1, ready.Value) + 1));
                amortization += deduction;
                balance -= deduction;
            }
            if (balance <= .000001) Assets.RemoveAt(i);
            else Assets[i] = asset with { Balance = balance, ReadyMonth = ready, MonthlyCharge = charge, PendingAddition = 0 };
        }
        ClosedMonth = month;
        return new(additions, amortization, impairment, BookValue);
    }
}
