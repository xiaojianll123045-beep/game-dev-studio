using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

public enum DmAdvisorDemand { People, Intent, PayableOrders }
public enum DmAdvisorAction { Observe, Pilot, Research, Prepare, Defer }
public enum DmAdvisorConstraint { MissingEvidence, MissingPlan, Channel, Capacity, Window, CashReserve, Risk }
public sealed record DmAdvisorQuery(string EconomyId = null, string RegionId = null, string PlatformId = null,
    string Category = null, DmAdvisorDemand Demand = DmAdvisorDemand.PayableOrders, int SalesMonths = 6);
public sealed record DmAdvisorScope(string EconomyId, string RegionId, string PlatformId, string Category);
public readonly record struct DmAdvisorRange(decimal Low, decimal High);
public sealed record DmAdvisorRow(string Id, DmAdvisorScope Scope, DmAdvisorRange? Demand, DmAdvisorRange? ServiceableDemand,
    DmAdvisorRange? ExpectedProfitCents, DmAdvisorRange? ProfitProbability, DmAdvisorRange? LowestCashCents,
    int? WorstPaybackMonths, int? DemandRank, int? ServiceRank, int? ProfitRank, int? ProbabilityRank,
    int? RiskRank, int? ReleaseMonth, int? LastUsefulMonth, DmAdvisorAction Action,
    IReadOnlyList<DmAdvisorConstraint> Constraints, IReadOnlyList<DmAdvisorCitation> Evidence,
    int? LatestHistoricalMonth, string InformationVersion)
{
    public DmAdvisorRange? DownsideProfitCents { get; init; }
    public long? LandedUnitPriceCents { get; init; }
}
public sealed record DmAdvisorCitation(string Id, string Source, int ObservedMonth, int VisibleMonth);
public sealed record DmAdvisorRanking(int ClosedMonth, IReadOnlyList<DmAdvisorRow> Rows);
public sealed record DmAdvisorWindowCheck(DmAdvisorRow Current, bool NeedsConfirmation, bool WindowShortened, bool WindowMissed);

internal static class DmAdvisor
{
    // Evidence enters here only after the shared public/report access and precision projection.
    internal sealed record Scenario(decimal Probability, DmAdvisorRange PayableOrders);
    internal sealed record Evidence(DmAdvisorCitation Citation, DmAdvisorScope Scope, int SalesMonths,
        DmAdvisorRange? People, DmAdvisorRange? Intent, IReadOnlyList<Scenario> Scenarios, int? LastUsefulMonth)
    {
        internal string CandidateId { get; init; }
    }
    internal sealed record Candidate(string Id, DmAdvisorScope Scope, Plan OperatingPlan = null);
    internal sealed record Plan(int ReleaseMonth, bool ChannelApproved, long InventoryUnits, long MonthlyCapacity,
        long OpeningCashCents, long ReserveCents, long LandedUnitPriceCents, long NetUnitRevenueAfterRefundsCents,
        long UnitVariableCostCents, long UnitTaxCents, long ChannelCents, long DeliveryCents, long DevelopmentCents,
        long MarketingCents, long FixedTaxCents, long InventoryRiskCents, decimal MinimumProfitProbability)
    {
        public long PriorInvestmentCents { get; init; }
    }
    private sealed record Outcome(decimal Profit, decimal LowCash, long Units, int? Payback);

    internal static DmAdvisorRanking Rank(int closedMonth, int asOfMonth, DmAdvisorQuery query,
        IEnumerable<Candidate> ownCandidates, IEnumerable<Evidence> authorizedEvidence)
    {
        query ??= new();
        if (closedMonth < 0 || asOfMonth < closedMonth || query.SalesMonths is < 1 or > 120 || !Enum.IsDefined(query.Demand))
            return new(closedMonth, []);
        var evidence = authorizedEvidence.Where(e => e?.Citation != null && e.Scope != null &&
            e.Citation.ObservedMonth >= 0 && e.Citation.ObservedMonth <= closedMonth &&
            e.Citation.VisibleMonth >= e.Citation.ObservedMonth && e.Citation.VisibleMonth <= asOfMonth).ToLookup(e => e.Scope);
        var rows = ownCandidates.Where(c => c?.Scope != null && !string.IsNullOrWhiteSpace(c.Id) && Matches(c.Scope, query))
            .GroupBy(c => c.Id, StringComparer.Ordinal).Where(g => g.Count() == 1)
            .Select(g => Evaluate(g.First(), query, closedMonth, asOfMonth, evidence[g.First().Scope]))
            .OrderBy(r => r.Id, StringComparer.Ordinal).ToArray();
        var demand = Ranks(rows, r => r.Demand);
        var service = Ranks(rows, r => r.ServiceableDemand);
        var profit = Ranks(rows, r => r.ExpectedProfitCents);
        var probability = Ranks(rows, r => r.ProfitProbability);
        var risk = Ranks(rows, r => r.DownsideProfitCents);
        return new(closedMonth, rows.Select(r => r with { DemandRank = demand.GetValueOrDefault(r.Id),
            ServiceRank = service.GetValueOrDefault(r.Id), ProfitRank = profit.GetValueOrDefault(r.Id),
            ProbabilityRank = probability.GetValueOrDefault(r.Id), RiskRank = risk.GetValueOrDefault(r.Id) }).ToArray());
    }

    private static bool Matches(DmAdvisorScope scope, DmAdvisorQuery q) =>
        (string.IsNullOrEmpty(q.EconomyId) || scope.EconomyId == q.EconomyId) &&
        (string.IsNullOrEmpty(q.RegionId) || scope.RegionId == q.RegionId) &&
        (string.IsNullOrEmpty(q.PlatformId) || scope.PlatformId == q.PlatformId) &&
        (string.IsNullOrEmpty(q.Category) || scope.Category == q.Category);

    private static Dictionary<string, int?> Ranks(DmAdvisorRow[] rows, Func<DmAdvisorRow, DmAdvisorRange?> metric)
    {
        var result = new Dictionary<string, int?>(StringComparer.Ordinal);
        decimal groupLow = 0m;
        int seen = 0, place = 0;
        // Overlapping published intervals share a visible rank. Stable IDs affect presentation only.
        foreach (var row in rows.Select(row => (row.Id, Range: metric(row))).Where(item => item.Range.HasValue)
                     .OrderByDescending(item => item.Range.Value.High).ThenBy(item => item.Id, StringComparer.Ordinal))
        {
            var band = row.Range.Value;
            if (seen == 0 || band.High < groupLow) { place = seen + 1; groupLow = band.Low; }
            else groupLow = Math.Min(groupLow, band.Low);
            result.Add(row.Id, place);
            seen++;
        }
        return result;
    }

    private static bool Valid(DmAdvisorRange r) => r.Low >= 0 && r.High >= r.Low && r.High <= long.MaxValue;
    private static bool ValidScenarios(Evidence e) => e.Scenarios is { Count: > 0 and <= 64 } &&
        e.Scenarios.All(s => s != null && s.Probability is > 0 and <= 1 && Valid(s.PayableOrders)) &&
        e.Scenarios.Sum(s => s.Probability) == 1m;
    private static bool ValidPlan(Plan p) => p != null && p.ReleaseMonth >= 0 && p.InventoryUnits >= 0 &&
        p.MonthlyCapacity >= 0 && p.OpeningCashCents >= 0 && p.ReserveCents >= 0 && p.LandedUnitPriceCents >= 0 &&
        p.NetUnitRevenueAfterRefundsCents >= 0 && p.UnitVariableCostCents >= 0 && p.UnitTaxCents >= 0 &&
        p.ChannelCents >= 0 && p.DeliveryCents >= 0 && p.DevelopmentCents >= 0 && p.MarketingCents >= 0 &&
        p.FixedTaxCents >= 0 && p.InventoryRiskCents >= 0 && p.PriorInvestmentCents >= 0 && p.MinimumProfitProbability is >= 0 and <= 1;

    private static DmAdvisorRow Evaluate(Candidate c, DmAdvisorQuery query, int closedMonth, int asOfMonth, IEnumerable<Evidence> evidence)
    {
        var visible = evidence.Where(e => e.SalesMonths == query.SalesMonths &&
            (e.CandidateId == null || e.CandidateId == c.Id)).ToArray();
        var fresh = visible.Where(e => e.Citation.ObservedMonth >= closedMonth - 1)
            .OrderByDescending(e => e.Citation.ObservedMonth).ThenByDescending(e => e.Citation.VisibleMonth)
            .ThenBy(e => e.Citation.Id, StringComparer.Ordinal).ToArray();
        int? history = visible.Where(e => e.Citation.ObservedMonth < closedMonth - 1)
            .Select(e => (int?)e.Citation.ObservedMonth).Max();
        DmAdvisorRange? ReadDemand(Evidence e) => query.Demand switch
        {
            DmAdvisorDemand.People => e.People,
            DmAdvisorDemand.Intent => e.Intent,
            _ => ValidScenarios(e) ? new(e.Scenarios.Min(s => s.PayableOrders.Low), e.Scenarios.Max(s => s.PayableOrders.High)) : null
        };
        var demandSource = fresh.FirstOrDefault(e => ReadDemand(e) is { } band && Valid(band));
        var orderSource = fresh.FirstOrDefault(ValidScenarios);
        var windowSource = fresh.FirstOrDefault(e => e.LastUsefulMonth is >= 0);
        var citations = new[] { demandSource, orderSource, windowSource }.Where(e => e != null).Select(e => e.Citation)
            .Concat(fresh.Length > 0 ? [fresh[0].Citation] : Array.Empty<DmAdvisorCitation>()).Distinct().ToArray();
        var demand = demandSource == null ? null : ReadDemand(demandSource);
        int? lastUseful = windowSource?.LastUsefulMonth;
        var plan = ValidPlan(c.OperatingPlan) ? c.OperatingPlan : null;
        DmAdvisorRange? service = null, profit = null, chance = null, cash = null, downside = null;
        int? payback = null;
        List<DmAdvisorConstraint> issues = [];
        if (orderSource == null) issues.Add(DmAdvisorConstraint.MissingEvidence);
        if (plan == null) issues.Add(DmAdvisorConstraint.MissingPlan);
        if (plan != null)
        {
            if (!plan.ChannelApproved) issues.Add(DmAdvisorConstraint.Channel);
            if (plan.MonthlyCapacity == 0 && plan.InventoryUnits == 0) issues.Add(DmAdvisorConstraint.Capacity);
            if (plan.ReleaseMonth < asOfMonth || lastUseful is int last && plan.ReleaseMonth > last) issues.Add(DmAdvisorConstraint.Window);
        }
        if (plan != null && orderSource != null)
        {
            var horizon = issues.Contains(DmAdvisorConstraint.Window) || !plan.ChannelApproved ? 0 : query.SalesMonths;
            var results = orderSource.Scenarios.Select(s => (s.Probability,
                A: Project(plan, horizon, s.PayableOrders.Low), B: Project(plan, horizon, s.PayableOrders.High))).ToArray();
            service = new(results.Min(r => r.A.Units), results.Max(r => r.B.Units));
            profit = new(results.Sum(r => r.Probability * Math.Min(r.A.Profit, r.B.Profit)),
                results.Sum(r => r.Probability * Math.Max(r.A.Profit, r.B.Profit)));
            downside = new(results.Min(r => Math.Min(r.A.Profit, r.B.Profit)), results.Min(r => Math.Max(r.A.Profit, r.B.Profit)));
            chance = new(results.Where(r => Math.Min(r.A.Profit, r.B.Profit) > 0).Sum(r => r.Probability),
                results.Where(r => Math.Max(r.A.Profit, r.B.Profit) > 0).Sum(r => r.Probability));
            cash = new(results.Min(r => Math.Min(r.A.LowCash, r.B.LowCash)), results.Min(r => Math.Max(r.A.LowCash, r.B.LowCash)));
            if (results.All(r => r.A.Payback.HasValue && r.B.Payback.HasValue))
                payback = results.Max(r => Math.Max(r.A.Payback.GetValueOrDefault(), r.B.Payback.GetValueOrDefault()));
            if (cash.Value.Low < plan.ReserveCents) issues.Add(DmAdvisorConstraint.CashReserve);
            if (chance.Value.Low < plan.MinimumProfitProbability || profit.Value.Low <= 0m) issues.Add(DmAdvisorConstraint.Risk);
        }
        var action = issues.Count == 0 ? DmAdvisorAction.Prepare :
            issues.Any(x => x is DmAdvisorConstraint.CashReserve or DmAdvisorConstraint.Risk or DmAdvisorConstraint.Window or
                DmAdvisorConstraint.Channel or DmAdvisorConstraint.Capacity) ? DmAdvisorAction.Defer :
            demand is { High: > 0 } ? DmAdvisorAction.Pilot : citations.Length > 0 ? DmAdvisorAction.Research : DmAdvisorAction.Observe;
        var version = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { c.Id, c.Scope, query.Demand, query.SalesMonths, plan, demandSource, orderSource, windowSource })));
        return new(c.Id, c.Scope, demand, service, profit, chance, cash, payback, null, null, null, null, null,
            plan?.ReleaseMonth, lastUseful, action, issues.ToArray(), citations, history, version)
        { DownsideProfitCents = downside, LandedUnitPriceCents = plan?.LandedUnitPriceCents };
    }

    private static Outcome Project(Plan plan, int salesMonths, decimal demand)
    {
        decimal upfront = (decimal)plan.ChannelCents + plan.DeliveryCents + plan.DevelopmentCents + plan.MarketingCents +
            plan.FixedTaxCents + plan.InventoryRiskCents;
        decimal cashFlow = -upfront, lowCash = cashFlow;
        long units = 0;
        int? payback = upfront == 0m && plan.PriorInvestmentCents == 0 ? 0 : null;
        decimal unitCost = (decimal)plan.UnitVariableCostCents + plan.UnitTaxCents;
        decimal maxUnits = (decimal)plan.InventoryUnits + (decimal)plan.MonthlyCapacity * salesMonths;
        if (maxUnits > 0 && Math.Max(unitCost, plan.NetUnitRevenueAfterRefundsCents) > decimal.MaxValue / 1024m / maxUnits)
            return new(-decimal.MaxValue / 256, -decimal.MaxValue / 256, 0, null);
        long target = (long)Math.Min(decimal.Floor(demand), maxUnits);
        for (int month = 1; month <= salesMonths; month++)
        {
            long sold = (long)Math.Min(target - units, plan.MonthlyCapacity + (month == 1 ? (decimal)plan.InventoryUnits : 0m));
            units += sold;
            lowCash = Math.Min(lowCash, cashFlow - sold * unitCost);
            cashFlow += sold * ((decimal)plan.NetUnitRevenueAfterRefundsCents - unitCost);
            if (cashFlow >= plan.PriorInvestmentCents) payback ??= month;
            else payback = null;
        }
        return new(cashFlow - plan.PriorInvestmentCents, lowCash + plan.OpeningCashCents, units, payback);
    }

    internal static DmAdvisorRow ChooseAi(DmAdvisorRanking ranking, bool riskAverse, Func<DmAdvisorRow, bool> specialty) =>
        ranking.Rows.Where(r => r.Action == DmAdvisorAction.Prepare)
            .OrderBy(r => riskAverse ? r.ProbabilityRank : r.ProfitRank)
            .ThenByDescending(r => specialty?.Invoke(r) == true).ThenBy(r => r.Id, StringComparer.Ordinal).FirstOrDefault();

    internal static DmAdvisorWindowCheck Recheck(DmAdvisorRow previous, DmAdvisorRow current) => new(current,
        current == null || previous == null || current.InformationVersion != previous.InformationVersion || current.Action != previous.Action,
        current?.LastUsefulMonth is int revised && previous?.LastUsefulMonth is int prior && revised < prior,
        current?.Constraints.Contains(DmAdvisorConstraint.Window) == true);
}
