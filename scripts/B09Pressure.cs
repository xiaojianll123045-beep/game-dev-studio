using System;
using System.Collections.Generic;
using System.Linq;

public sealed partial class PressureState
{
    private static bool B09SameEpisode(PressureRestriction rule, PressureEntry entry)
    {
        if (rule.TargetId != entry.TargetId || !SameProduct(rule.Product, entry.Product) ||
            (entry.Market != null && rule.Market != entry.Market)) return false;
        if (rule.B09EpisodeId.HasValue || entry.B09EpisodeId.HasValue) return rule.B09EpisodeId == entry.B09EpisodeId;

        // Legacy saves retained the last increment ID and the original effective month.
        if (entry.Id == rule.EntryId) return true;
        return entry.Month >= rule.EffectiveMonth && (rule.EntryId == 0 || entry.Id < rule.EntryId) &&
            (entry.Action.HasValue ? entry.Action == rule.Measure.Action && entry.ApprovalId == rule.Measure.ApprovalId :
                rule.EntryId == 0 && entry.Refusal == (rule.Measure.Action == PressureAction.Refuse));
    }

    internal static int B09TermMonths(PressureMeasure measure) =>
        measure.Terms.HasFlag(PressureLicenseTerms.LimitedTerm) ? (measure.TermMonths > 0 ? measure.TermMonths : Window) : 0;

    private static bool B09TermExpired(PressureRestriction rule, int month) =>
        B09TermMonths(rule.Measure) is > 0 and var duration && (long)month - rule.EffectiveMonth >= duration;

    private static bool B09CurrentMeasure(PressureRestriction rule, int month) => Active(rule, month) && !B09TermExpired(rule, month);

    private bool B09CleanMarket(string owner, PressureMarketKey market, int month)
    {
        var snapshot = B09UnremediedBundle(Snapshot(owner, market, month), Cases, month);
        if (snapshot == null) return MarketMonths.Any(row => row.Month == month && row.Snapshot.Market == market);
        return snapshot.Share <= ShareThreshold && snapshot.RestrictiveBundleCoverage < FixF24Regulation.Rules.BundleCoverage;
    }

    private static bool B09OrderActive(PressureCase item, int month) =>
        item.Forced && item.ReviewUntil > month && (item.B09OrderMonth == null || item.B09OrderMonth <= month);

    private bool B09ProtectedBuyer(PressureCase item, PressureProduct product, string targetId, int month)
    {
        if (item.B09Affected != null) return item.B09Affected.Any(scope => scope.ProductId == product.ProductId && scope.BuyerId == targetId);
        if (item.Products != null && !item.Products.Contains(product.ProductId)) return false;
        if (item.Complainants == null || item.Complainants.Length == 0 || item.Complainants.Contains(targetId)) return true;
        // Pending and enforced cases from older saves did not persist the non-filing buyers.
        if (item.OpenedMonth < 0) return false;
        return Entries.Any(entry => entry.Month <= item.OpenedMonth && SameProduct(entry.Product, product) &&
            entry.TargetId == targetId && (entry.Market == item.Market || entry.Market == null &&
                Restrictions.Any(rule => rule.Market == item.Market && B09SameEpisode(rule, entry))) &&
            (InWindow(entry.Month, item.OpenedMonth) || Restrictions.Any(rule =>
                Active(rule, Math.Min(month, item.OpenedMonth)) && B09SameEpisode(rule, entry))));
    }

    private PressureEntry[] B09ComplaintEvidence(string holder, PressureMarketKey market, int month) =>
        MarketEvidence(holder, market, month).Where(entry => !HasRemedy(entry.Product, entry.TargetId, market, month)).ToArray();

    private static PressureMarketSnapshot B09UnremediedBundle(PressureMarketSnapshot snapshot, IEnumerable<PressureCase> cases, int month)
    {
        if (snapshot == null) return null;
        var orders = cases.Where(item => item.OwnerId == snapshot.OwnerId && item.Market == snapshot.Market &&
            item.BundleOrder && B09OrderActive(item, month)).ToArray();
        if (orders.Length == 0) return snapshot;
        if (snapshot.B09BundledUnits == null)
        {
            bool covered = snapshot.BundleProducts?.Length > 0
                ? snapshot.BundleProducts.All(product => orders.Any(item => item.Products == null || item.Products.Contains(product)))
                : orders.Any(item => item.Products == null || item.Products.Length == 0);
            return covered ? snapshot with { RestrictiveBundleCoverage = 0 } : snapshot;
        }
        var outstanding = snapshot.B09BundledUnits.Where(row => !orders.Any(item =>
            item.Products == null || item.Products.Length == 0 || item.Products.Contains(row.Scope.ProductId))).ToArray();
        return snapshot with
        {
            B09BundledUnits = outstanding,
            RestrictiveBundleCoverage = snapshot.B09BundleUnits > 0 ? outstanding.Sum(row => row.Units) / snapshot.B09BundleUnits : 0,
            AffectedBuyers = outstanding.Select(row => row.Scope.BuyerId).Distinct().ToArray(),
            BundleProducts = outstanding.Select(row => row.Scope.ProductId).Distinct().ToArray()
        };
    }

    private static B09RemedyScope[] B09AffectedScopes(PressureEntry[] evidence, PressureMarketSnapshot snapshot, bool bundle)
    {
        var scopes = evidence.Select(entry => new B09RemedyScope(entry.Product.ProductId, entry.TargetId));
        if (bundle) scopes = scopes.Concat(snapshot.B09BundledUnits?.Select(row => row.Scope) ??
            (snapshot.BundleProducts ?? []).SelectMany(product => (snapshot.AffectedBuyers ?? []).Select(buyer => new B09RemedyScope(product, buyer))));
        return scopes.Distinct().ToArray();
    }
}

public sealed record B09RemedyScope(string ProductId, string BuyerId);
public sealed record B09BundledScope(B09RemedyScope Scope, double Units);

public partial class GameManager
{
    private static PressureMarketSnapshot B09BundleAttribution(PressureMarketSnapshot snapshot, F24BundleExposure[] rows, double baseUnits) =>
        snapshot with
        {
            B09BundleUnits = baseUnits,
            B09BundledUnits = rows.Where(row => row.BundledUnits > 0 && row.Product != null && row.Buyer != null)
                .GroupBy(row => new B09RemedyScope(row.Product, row.Buyer))
                .Select(group => new B09BundledScope(group.Key, group.Sum(row => row.BundledUnits))).ToArray()
        };
}
