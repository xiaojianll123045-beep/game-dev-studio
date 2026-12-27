using System;

internal static class EcoCostForecast
{
    // 6% nominal annual hurdle. The alternative yield is disclosed separately, never subtracted from NPV.
    private const decimal Rate = .06m / 12;
    internal static long Amount(decimal n) => (long)Math.Clamp(decimal.Round(n), long.MinValue, long.MaxValue);

    internal static EcoCostPlan Estimate(EcoCostOffer q, string business, int years, int scenario, int month,
        Func<int, long> baseline, int knownMonths = 120)
    {
        int duration = Math.Clamp(q.Months, 1, 120);
        int horizon = years == 0 ? duration : years * 12;
        int active = q.Recurring ? horizon : Math.Min(horizon, duration);
        int risk = Math.Clamp(q.RiskPct - scenario * 10, 0, 100);
        decimal income = q.MonthlyReturn * (1m + .20m * scenario);
        decimal cash = -(decimal)q.Upfront, npv = cash, discount = 1, sales = 0, capital = 0;
        decimal floor = baseline(0) + cash;
        int lowMonth = 0, payback = -1;
        for (int i = 1; i <= horizon; ++i)
        {
            capital += Math.Max(0m, -cash) * Rate;
            decimal earned = i <= active && i > q.ReturnDelay ? income : 0;
            decimal delta = earned - (i <= active ? q.Monthly : 0) - (i == 1 ? q.JoiningBonus : 0);
            sales += earned;
            cash += delta;
            discount *= 1 + Rate;
            npv += delta / discount;
            if (cash >= 0 && payback < 0) payback = i;
            if (cash < 0) payback = -1;
            if (i > knownMonths) continue;
            decimal balance = baseline(i) + cash;
            if (balance < floor) { floor = balance; lowMonth = i; }
        }

        decimal scale = (decimal)active / duration;
        long payroll = Amount(q.Payroll * scale), office = Amount(q.OfficeSetup + q.Office * scale);
        // Language QA is a fixed part of the signed fee, not a second risk allowance.
        long rework = business == "language" ? q.Rework : Amount(q.Rework * scale * (1m - scenario * .25m));
        decimal spent = (decimal)q.Upfront + q.JoiningBonus + (decimal)q.Monthly * active;
        // Providers without a breakdown still carry their unallocated operating costs.
        decimal allocated = (decimal)payroll + office + q.Training + q.Purchase + rework;
        long purchase = Amount(q.Purchase + Math.Max(0m, spent - allocated));
        decimal full = (decimal)payroll + office + q.Training + purchase + rework;
        long units = Math.Max(1, Amount((q.Units > 0 ? q.Units : Math.Max(1, q.Work)) * scale));
        long threshold = sales > 0 && q.Units > 0 ? Amount(decimal.Ceiling(full / sales * units)) : -1;
        long lost = Math.Max(0, q.LostOrders);
        // A missed slot and the alternative order compete for the same time.
        long delay = Math.Max(0, q.DelayLoss - lost);
        string reason = q.Reason;
        if (q.Months <= 0 || q.Upfront < 0 || q.Monthly < 0) reason = "invalid";
        else if (reason == "" && q.Execute == null) reason = "preview";
        else if (reason == "" && q.Upfront > baseline(0)) reason = "cash";
        return new(business, years, scenario, month, q.Id, q.Name, q.Detail, reason, q.Source, q.Vendor, q.Language,
            q.Work, q.Quality, q.Deadline, duration, horizon, risk, q.Upfront, q.JoiningBonus, q.Monthly, Amount(income),
            Amount(cash), Amount(floor), lowMonth, payroll, office, q.Training, purchase, rework, Amount(full),
            lost, delay, Amount(capital), Amount(lost + (decimal)delay + Amount(capital)), Amount(spent),
            Amount(full / units), 0, Amount(sales - full), Amount(npv), payback, threshold)
            { DebtKnownMonths = Math.Min(horizon, knownMonths) };
    }
}
