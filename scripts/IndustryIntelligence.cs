using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public readonly record struct CompetitorDatedRange(CompetitorIntelRange Range, int Month, int Available, string Source);
public readonly record struct CompetitorMarketResearchQuote(string Status, double Cost, int? Available);
public sealed record CompetitorMarketSample(int Month, double Turnover, long Units, double? Share, double CoveredTurnover = 0);
public sealed record CompetitorMarketResearchOrder(int Observer, int Target, int Ordered, int Available, CompetitorMarketSample Sample);

public sealed partial class IndustryCompetitorIntelligence
{
    internal const int MarketResearchDelay = 1;
    internal const float MarketResearchCost = 30_000;
    // Turnover is a sampled retail proxy, never an issuer's private receivables or cash book.
    private const double TurnoverStep = 10_000;
    private const double ShareStep = .025;
    private const double ResearchBand = .18;
    private const double ValuationBand = .45;
    private const double MonthlyRetailValueMultiple = 12;
    private const double MaxMarketTurnover = 1e30;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int, List<CompetitorMarketSample>> MarketSamples { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CompetitorMarketResearchOrder> MarketResearchOrders { get; set; }

    internal void RecordMarketSample(int id, int month, double turnover, long units, double? share, CompetitorIntelRules rules,
        double coveredTurnover = 0)
    {
        if (id < 0 || month < 0 || !double.IsFinite(turnover) || turnover is < 0 or > MaxMarketTurnover || units < 0 ||
            share is double s && (!double.IsFinite(s) || s is < 0 or > 1) || turnover == 0 && units == 0 && !share.HasValue) return;
        var samples = MarketSamples ??= [];
        if (!samples.TryGetValue(id, out var rows)) samples.Add(id, rows = []);
        if (rows.Count > 0 && rows[^1].Month >= month) return;
        double rounded = turnover == 0 ? 0 : Math.Max(TurnoverStep, Math.Round(turnover / TurnoverStep) * TurnoverStep);
        long roundedUnits = units == 0 ? 0 : units / 100 * 100 + (units % 100 >= 50 && units / 100 < long.MaxValue / 100 ? 100 : 0);
        double? shareBucket = share is double observed ? Math.Min(1 - ShareStep, Math.Floor(observed / ShareStep) * ShareStep) : null;
        double covered = double.IsFinite(coveredTurnover) ? Math.Clamp(Math.Round(coveredTurnover / TurnoverStep) * TurnoverStep, 0, rounded) : 0;
        rows.Add(new(month, rounded, Math.Max(units == 0 ? 0 : 1, roundedUnits), shareBucket, covered));
        rows.RemoveAll(row => (long)month - row.Month >= (long)rules.GameReleaseDelay + rules.QuarterMonths);
    }

    private CompetitorMarketSample ReleasedMarketSample(int id, int month, CompetitorIntelRules rules, bool requireShare = false) =>
        MarketSamples?.GetValueOrDefault(id)?.FindLast(s => s.Month <= month - rules.GameReleaseDelay &&
            s.Month > (long)month - rules.GameReleaseDelay - rules.QuarterMonths && (requireShare ? s.Share.HasValue : s.Turnover > 0));

    internal CompetitorDatedRange? PublicPlatformShare(int id, int month, CompetitorIntelRules rules)
    {
        var sample = ReleasedMarketSample(id, month, rules, requireShare: true);
        if (sample?.Share is not double low) return null;
        return new(new(low, Math.Min(1, low + ShareStep)), sample.Month, sample.Month + rules.GameReleaseDelay, "market");
    }

    private CompetitorMarketResearchOrder FindMarketResearch(int observer, int target) =>
        MarketResearchOrders?.Find(order => order.Observer == observer && order.Target == target);

    internal CompetitorMarketResearchQuote MarketResearchQuote(int observer, int target, int month, double cash, CompetitorIntelRules rules)
    {
        if (observer < 0 || target < 0 || observer == target || month < 0 || month == int.MaxValue ||
            observer != 0 && Find(observer) == null || Find(target) is not { Listed: false })
            return new("unavailable", 0, null);
        var order = FindMarketResearch(observer, target);
        if (order != null && order.Available > month) return new("pending", MarketResearchCost, order.Available);
        var sample = ReleasedMarketSample(target, month, rules);
        if (sample == null) return new("no_evidence", 0, null);
        if (HasCurrentMarketResearch(order, sample, month, rules))
            return new("ready", MarketResearchCost, order.Available);
        return new(cash >= MarketResearchCost ? "available" : "insufficient", MarketResearchCost, month + MarketResearchDelay);
    }

    private static bool HasCurrentMarketResearch(CompetitorMarketResearchOrder order, CompetitorMarketSample sample,
        int month, CompetitorIntelRules rules) => order != null && order.Available <= month &&
        (long)month - order.Available < rules.QuarterMonths && sample.Month / rules.QuarterMonths == order.Sample.Month / rules.QuarterMonths;

    internal CompetitorMarketResearchQuote OrderMarketResearch(int observer, int target, int month, double cash,
        CompetitorIntelRules rules, Func<float, bool> pay)
    {
        var quote = MarketResearchQuote(observer, target, month, cash, rules);
        if (quote.Status != "available") return quote;
        var sample = ReleasedMarketSample(target, month, rules);
        if (!pay(MarketResearchCost)) return quote with { Status = "insufficient" };
        var orders = MarketResearchOrders ??= [];
        orders.RemoveAll(order => order.Observer == observer && order.Target == target);
        orders.Add(new(observer, target, month, quote.Available.Value, sample));
        return quote with { Status = "ordered" };
    }

    private (CompetitorDatedRange? Cash, CompetitorDatedRange? Value, long Units) ObserveMarketFinancials(
        int observer, int target, int month, CompetitorFiling filing, bool listed, CompetitorIntelRules rules)
    {
        if (filing != null) return (new(new(filing.Cash, filing.Cash), filing.Month, filing.Month + rules.DisclosureDelay, "filing"),
            new(new(filing.MarketCap, filing.MarketCap), filing.Month, filing.Month + rules.DisclosureDelay, "filing"), filing.Sales);
        var sample = ReleasedMarketSample(target, month, rules);
        if (sample == null) return (null, null, 0);
        var order = listed ? null : FindMarketResearch(observer, target);
        bool researched = HasCurrentMarketResearch(order, sample, month, rules);
        if (researched) sample = order.Sample;
        string source = researched ? "research" : "market";
        int available = researched ? order.Available : sample.Month + rules.GameReleaseDelay;
        CompetitorDatedRange Range(double center, double band) => new(new(Math.Max(0, center * (1 - band) - TurnoverStep),
            center * (1 + band) + TurnoverStep), sample.Month, available, source);
        return (Range(sample.Turnover * rules.SalesCashMultiple, researched ? ResearchBand : rules.PrivateCashBand),
            Range(sample.Turnover * MonthlyRetailValueMultiple, researched ? ResearchBand : ValuationBand), sample.Units);
    }

    private void ValidateMarketEvidence(int month)
    {
        static bool Valid(CompetitorMarketSample row, int through) => row != null && row.Month >= 0 && row.Month <= through &&
            double.IsFinite(row.Turnover) && row.Turnover is >= 0 and <= MaxMarketTurnover && double.IsFinite(row.CoveredTurnover) &&
            row.CoveredTurnover >= 0 && row.CoveredTurnover <= row.Turnover && row.Units >= 0 &&
            (row.Share == null || row.Share is >= 0 and <= 1);
        if (MarketSamples != null) foreach (var (id, rows) in MarketSamples) {
            if (Find(id) == null || rows == null || rows.Count == 0) throw new JsonException("Invalid public market samples");
            int prior = -1;
            foreach (var row in rows) {
                if (!Valid(row, month) || row.Month <= prior) throw new JsonException("Invalid public market sample");
                prior = row.Month;
            }
        }
        if (MarketResearchOrders == null) return;
        var pairs = new HashSet<(int, int)>();
        foreach (var order in MarketResearchOrders)
            if (order == null || order.Observer < 0 || order.Target == order.Observer || Find(order.Target) == null ||
                (order.Observer != 0 && Find(order.Observer) == null) || !pairs.Add((order.Observer, order.Target)) || order.Ordered < 0 || order.Ordered > month ||
                (long)order.Available != (long)order.Ordered + MarketResearchDelay || !Valid(order.Sample, order.Ordered - 1) || order.Sample.Turnover <= 0)
                throw new JsonException("Invalid recipient market research order");
    }
}

