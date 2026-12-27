using System;
using System.Collections.Generic;

internal static class FixF13ComponentKitPlan
{
    internal static Action Once(Action finish)
    {
        bool completed = false;
        return () => {
            if (completed) return;
            completed = true;
            finish();
        };
    }

    internal readonly record struct SpotOffer(int Capacity, Func<int, decimal> Payment);

    internal static decimal? FirstPeriodCost(int target, int covered, IReadOnlyList<SpotOffer> offers)
    {
        int missing = Math.Max(0, target - covered);
        if (missing == 0) return 0;
        decimal total = 0;
        foreach (var offer in offers) {
            int units = Math.Min(missing, offer.Capacity);
            if (units <= 0) continue;
            total += offer.Payment(units);
            missing -= units;
            if (missing == 0) return total;
        }
        return null;
    }

    internal static decimal? FirstPeriodScenarioCost(int target, int covered, IReadOnlyList<SpotOffer> visible,
        IReadOnlyList<SpotOffer> references)
    {
        if (FirstPeriodCost(target, covered, visible) is decimal actual) return actual;
        if (FirstPeriodCost(target, covered, references) is not decimal estimate) return null;
        long visibleUnits = covered;
        foreach (var offer in visible) visibleUnits += offer.Capacity;
        // A transition to a reference quote must not lower the budget for a larger order.
        decimal boundary = FirstPeriodCost((int)Math.Min(target, visibleUnits), covered, visible) ?? 0;
        return Math.Max(estimate, boundary);
    }

    internal static int LargestQuotedTarget(int maximum, int covered, IReadOnlyList<SpotOffer> offers,
        Func<int, decimal, bool> fits, Func<int, decimal, bool> exactFits)
    {
        return LargestBudgetedTarget(maximum, units => FirstPeriodCost(units, covered, offers), fits, exactFits);
    }

    internal static int LargestBudgetedTarget(int maximum, Func<int, decimal?> estimate,
        Func<int, decimal, bool> fits, Func<int, decimal, bool> exactFits)
    {
        int candidate = LargestTarget(maximum, units => estimate(units) is decimal cost && fits(units, cost));
        // A successful float debit need not be monotone at rounding edges.
        while (candidate > 0 && !(estimate(candidate) is decimal cost && exactFits(candidate, cost))) candidate--;
        return candidate;
    }

    internal static void Commit(int memory, int media, Func<bool, int, bool> sign)
    {
        if (memory > 0 && !sign(true, memory) || media > 0 && !sign(false, media))
            throw new InvalidOperationException("Rival component kit payment failed after joint preflight");
    }

    internal static int LargestTarget(int maximum, Func<int, bool> feasible)
    {
        int low = 0, high = maximum;
        while (low < high) {
            int target = low + (int)(((long)high - low + 1) / 2);
            if (feasible(target)) low = target;
            else high = target - 1;
        }
        return low;
    }

    // Stock reflects all receipts already applied this month. Forecast only signed future receipts.
    internal static int MonthlyGap(int target, int stock, bool memory, int month, int months,
        IReadOnlyList<FixF13ComponentContract> contracts)
        => MonthlyGap(BuildSchedule(target, month, months, 0, 0, false, []), stock, memory, month, contracts);

    internal static int[] BuildSchedule(int target, int month, int months, int memory, int media, bool digital,
        IReadOnlyList<FixF13ComponentContract> contracts)
    {
        var units = new int[months];
        long memoryStock = memory, mediaStock = media;
        long memoryEnd = LastDelivery(true), mediaEnd = LastDelivery(false);
        for (int offset = 1; offset <= months; offset++) {
            long delivery = (long)month + offset;
            memoryStock += Arriving(contracts, true, delivery);
            mediaStock += Arriving(contracts, false, delivery);
            long count = target;
            if (delivery <= memoryEnd) count = Math.Min(count, memoryStock);
            if (!digital && delivery <= mediaEnd) count = Math.Min(count, mediaStock);
            units[offset - 1] = (int)count;
            memoryStock = Math.Max(0, memoryStock - count);
            mediaStock = Math.Max(0, mediaStock - count);
        }
        return units;

        long LastDelivery(bool kind) {
            long last = month;
            foreach (var contract in contracts)
                if (contract.Memory == kind && contract.RemainingMonths > 0)
                    last = Math.Max(last, (long)contract.NextDelivery + contract.RemainingMonths - 1);
            return last;
        }
    }

    private static long Arriving(IReadOnlyList<FixF13ComponentContract> contracts, bool memory, long month)
    {
        long quantity = 0;
        foreach (var contract in contracts)
            if (contract.Memory == memory && month >= contract.NextDelivery &&
                month < (long)contract.NextDelivery + contract.RemainingMonths)
                quantity += contract.Monthly;
        return quantity;
    }

    internal static int MonthlyGap(IReadOnlyList<int> target, int stock, bool memory, int month,
        IReadOnlyList<FixF13ComponentContract> contracts)
    {
        long coverage = stock;
        long demand = 0;
        int required = 0;
        for (int offset = 1; offset <= target.Count; offset++) {
            coverage += Arriving(contracts, memory, (long)month + offset);
            demand += target[offset - 1];
            long gap = demand - coverage;
            if (gap > 0) required = Math.Max(required, (int)((gap + offset - 1) / offset));
        }
        return required;
    }

    internal static bool Preflight(StudioWallet opening, double reserve, double memory, double media,
        out bool roundingBlocked)
    {
        roundingBlocked = false;
        if (!WithinBudget(opening, reserve, memory, media)) return false;
        foreach (double fee in new[] { memory, media }) {
            if (fee == 0) continue;
            if (fee > opening.Balance) return false;
            roundingBlocked |= (float)(opening.Balance - fee) == opening.Balance;
            opening = opening.Post(-fee, StudioCashRounding.Nearest, null);
        }
        return (double)opening.Available >= reserve && opening.Balance >= reserve;
    }

    internal static bool WithinBudget(StudioWallet opening, double reserve, double memory, double media) =>
        double.IsFinite(reserve) && reserve >= 0 && double.IsFinite(memory) && double.IsFinite(media) &&
        memory >= 0 && media >= 0 && memory + media <= Math.Min(opening.Balance, (double)opening.Available) - reserve;
}
