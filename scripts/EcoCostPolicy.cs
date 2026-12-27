using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal ExecutivePolicy GroupPolicy => Industry?.GroupPolicy is { Valid: true } p ? p : new();
    private bool EcoActionsAvailable => ProducerAvailable && !_gameOver && !ModDecisionReadOnly;

    internal bool TrySetExecutivePolicy(ExecutivePolicy policy, out string reason)
    {
        reason = !EcoActionsAvailable || _closingMonth ? "unavailable" : policy is { Valid: true } ? "" : "invalid";
        if (reason != "") return false;
        Industry.GroupPolicy = policy;
        MarkHUDDirty();
        return true;
    }

    private static readonly string[] EcoBusinesses = { "rd", "engine", "os", "chip", "factory",
        "server", "publish", "talent", "office", "language" };

    private IEnumerable<(EcoCostPlan Plan, EcoCostOffer Offer)> EcoQuotedPlans(string business, int years, int scenario)
    {
        if (!HasIndustryCampaign || !EcoBusinesses.Contains(business) || years is not (0 or 1 or 3 or 5 or 10)
            || scenario is < -1 or > 1) yield break;
        var funds = ExecutiveCashSnapshot(years == 0 ? 120 : years * 12);
        var rent = Industry.OfficeNetwork?.Offices.Values.Sum(x => x.Monthly) ?? 0;
        var balances = Enumerable.Range(0, funds.Payments.Length + 1)
            .Select(i => EcoCostForecast.Amount(funds.Balance(i) - rent * i)).ToArray();
        long Baseline(int i) => balances[Math.Min(i, balances.Length - 1)];
        var offers = EcoBusinessOffers(business).ToList();
        var reference = offers.FirstOrDefault(x => x.Name == "outsource");
        offers.InsertRange(0, EcoStaffOptions(business, funds, reference));
        int deadline = reference?.Deadline ?? 6;
        string[] required = business == "language" ? ["internal", "professional", "proof", "overflow"]
            : ["outsource", "license", "mixed"];
        foreach (string name in required)
            if (!offers.Any(q => q.Name == name)) offers.Add(new EcoCostOffer("missing/" + name, name, "", 0, 0, 0, deadline, null)
                { Reason = "unavailable", RiskPct = 100 });
        var rows = new List<(EcoCostPlan Plan, EcoCostOffer Offer)>();
        foreach (var offer in offers)
        {
            var q = offer with { Work = offer.Work > 0 ? offer.Work : deadline * 160,
                Deadline = offer.Deadline > 0 ? offer.Deadline : deadline, Quality = offer.Quality > 0 ? offer.Quality : 80 };
            var plan = EcoCostForecast.Estimate(q, business, years, scenario, GameMonth, Baseline, funds.Payments.Length);
            plan = plan with { DebtPayments = EcoCostForecast.Amount(funds.DebtDue + funds.Payments.Take(plan.DebtKnownMonths).Sum()) };
            if (!EcoActionsAvailable) plan = plan with { Reason = "unavailable" };
            rows.Add((plan, q));
        }
        foreach (var (plan, offer) in rows)
        {
            var comparable = rows.Select(x => x.Plan).FirstOrDefault(p => p.Name is "hq" or "internal" &&
                p.Work == plan.Work && p.Quality == plan.Quality && p.Deadline == plan.Deadline &&
                p.Language == plan.Language && p.Reason is "" or "preview");
            yield return (plan with { Savings = comparable == null ? 0 : comparable.FullCost - plan.FullCost }, offer);
        }
    }

    internal EcoCostView EcoCostSnapshot(string business = "rd", int years = 0, int scenario = 0) =>
        new(EcoQuotedPlans(business, years, scenario).Select(x => x.Plan).ToArray(), GroupPolicy);

    internal bool TryExecuteEcoCost(EcoCostPlan plan, out string reason) => ExecuteEcoPlan(plan, false, out reason);

    private bool _executingEcoPlan;
    private bool ExecuteEcoPlan(EcoCostPlan plan, bool automatic, out string reason)
    {
        reason = "unavailable";
        if (!EcoActionsAvailable || (!automatic && _closingMonth) || plan == null) return false;
        reason = "stale";
        if (plan.QuotedMonth != GameMonth) return false;
        var current = EcoQuotedPlans(plan.Business, plan.Years, plan.Scenario).FirstOrDefault(x => x.Plan == plan);
        if (current.Offer == null) return false;
        if (!plan.CanExecute) { reason = plan.Reason; return false; }
        if (automatic && !EcoAuthorized(GroupPolicy, plan, current.Offer)) { reason = "policy"; return false; }
        if (_executingEcoPlan) return false;
        var undo = plan.Name is "mixed" or "hq" or "overflow" or "internal" ? IndustryKernelMonthUndo.Begin(this) : null;
        _executingEcoPlan = true;
        try
        {
            if (!current.Offer.Execute()) { undo?.Restore(); return false; }
        }
        catch { undo?.Restore(); throw; }
        finally { _executingEcoPlan = false; undo?.Release(); }
        reason = "";
        MarkHUDDirty();
        return true;
    }

    internal static bool EcoInvestmentViable(double cash, double reserve, double upfront, double monthlyCost,
        double monthlyReturn, int months)
    {
        if (!double.IsFinite(cash + reserve + upfront + monthlyCost + monthlyReturn) || reserve < 0 || upfront < 0
            || monthlyCost < 0 || monthlyReturn <= monthlyCost || months is < 1 or > 120
            || cash - upfront < reserve || Math.Max(upfront, monthlyReturn) >= long.MaxValue) return false;
        var q = new EcoCostOffer("ai", "invest", "", (long)Math.Ceiling(upfront), (long)Math.Ceiling(monthlyCost),
            (long)monthlyReturn, months, null);
        var forecast = EcoCostForecast.Estimate(q, "rd", 0, 0, 0, _ => (long)Math.Min(cash, 9e18));
        return forecast.Npv > 0 && forecast.CashFloor >= reserve && forecast.PaybackMonths > 0;
    }

    internal static bool EcoAuthorized(ExecutivePolicy p, EcoCostPlan plan, EcoCostOffer offer)
    {
        if (!p.Valid || !p.AutoInvest || !plan.CanExecute || plan.Scenario != 0 || plan.Years != 0
            || plan.DebtKnownMonths < plan.Horizon || plan.Investment > p.SingleLimit || plan.CashFloor < p.CashReserve || plan.Profit < -p.MaxLoss
            || offer.Acquisition && !p.AllowAcquisition || offer.Overseas && (!p.AllowOverseas || plan.Investment > p.OverseasLimit)
            || plan.Name == "remote" && !p.AllowRemote || plan.Id.StartsWith("group/", StringComparison.Ordinal) && !p.AllowCrossIndustry)
            return false;
        if (plan.Name is "outsource" or "overflow" or "proof" or "mixed")
        {
            if (!p.AllowOutsource || p.ProtectCore && plan.Business is "chip" or "engine" or "os" ||
                plan.Name == "overflow" && !p.OutsourceOverflow) return false;
            bool savings = plan.Savings > 0 && 100m * plan.Savings >= p.MinSavingsPct * ((decimal)plan.FullCost + plan.Savings);
            if (!savings && (p.DelayMonths == 0 || plan.Deadline - plan.Months < p.DelayMonths) && plan.Business != "language") return false;
        }
        bool strategic = plan.Business == "language" && !string.IsNullOrEmpty(plan.Language) && (p.GlobalLanguages ||
            p.StrategicLanguages.Split(",", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Contains(plan.Language, StringComparer.OrdinalIgnoreCase));
        return strategic || plan.PaybackMonths > 0 && plan.PaybackMonths <= p.MaxPaybackMonths && plan.Npv > 0 && plan.Profit > 0;
    }

    internal void ApplyEcoCostPolicy()
    {
        var p = GroupPolicy;
        if (!EcoActionsAvailable || !p.AutoInvest || Industry.EcoPolicyMonth >= GameMonth) return;
        Industry.EcoPolicyMonth = GameMonth;
        Industry.EcoPolicyAction = "";
        var choices = EcoBusinesses.SelectMany(b => EcoQuotedPlans(b, 0, 0))
            .Where(x => EcoAuthorized(p, x.Plan, x.Offer))
            .OrderByDescending(x => p.InternalFirst && x.Plan.Name == "internal")
            .ThenByDescending(x => p.PreferredVendor.Length > 0 && x.Plan.Vendor == p.PreferredVendor)
            .ThenByDescending(x => x.Plan.Npv).ThenBy(x => x.Plan.RiskPct).ThenBy(x => x.Plan.Id, StringComparer.Ordinal);
        foreach (var (plan, _) in choices)
        {
            if (!ExecuteEcoPlan(plan, true, out _)) continue;
            Industry.EcoPolicyAction = plan.Id[..Math.Min(128, plan.Id.Length)];
            break;
        }
    }
}
