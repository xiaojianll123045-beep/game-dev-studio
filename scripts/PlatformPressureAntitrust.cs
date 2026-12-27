using System;
using System.Collections.Generic;
using System.Linq;

public sealed record PressureMarketKey(string RegionId, string DeviceForm, string ProductClass);
public sealed record PressureMarketSnapshot(string OwnerId, PressureMarketKey Market, double Share, decimal MonthlyRevenue, double RestrictiveBundleCoverage = 0, string[] AffectedBuyers = null, string[] BundleProducts = null)
{
    public double B09BundleUnits { get; init; }
    public B09BundledScope[] B09BundledUnits { get; init; }
}
public sealed record PressureMarketMonth(int Month, PressureMarketSnapshot Snapshot);
public sealed record PressureCompany(string Id, bool IsPlayer);
public sealed record PressureCase(string OwnerId, PressureMarketKey Market, int Deadline, bool EnforcementEnabled,
    string[] Complainants, int? ReviewUntil = null, bool Forced = false, int OpenedMonth = -1, int? ClearedMonth = null, string[] Products = null, bool BundleOrder = false)
{
    public B09RemedyScope[] B09Affected { get; init; }
    public int? B09OrderMonth { get; init; }
}
public sealed record PressureOrder(string OwnerId, PressureMarketKey Market, decimal Fine, int CommissionCapPercent, int ReviewUntil);
public sealed record PressureFine(string OwnerId, PressureMarketKey Market, int Deadline, decimal Outstanding, int LastAttemptMonth = -1);

public sealed partial class PressureState
{
    // 数值稿 2.2，沿用 world_economy/antitrust.json 的口径。
    private const double ShareThreshold = .5;
    private const int ComplianceMonths = 6, ReviewMonths = 36, CommissionCap = 25;
    private const decimal FineRate = .10m;
    public List<PressureMarketMonth> MarketMonths { get; set; } = new();
    public List<PressureCase> Cases { get; set; } = new();
    public List<PressureFine> Fines { get; set; } = new();

    public void CollectFines(int month, Func<PressureFine, decimal> pay)
    {
        if (pay == null) return;
        for (int i = 0; i < Fines.Count; i++) {
            var fine = Fines[i];
            if (fine.LastAttemptMonth >= month || fine.Outstanding <= 0) continue;
            decimal amount = Math.Clamp(pay(fine), 0, fine.Outstanding);
            Fines[i] = fine with { Outstanding = fine.Outstanding - amount, LastAttemptMonth = month };
        }
        Fines.RemoveAll(f => f.Outstanding == 0);
    }

    private bool HasRemedy(PressureProduct product, string targetId, PressureMarketKey market, int month)
    {
        foreach (var c in Cases)
            if (c.OwnerId == product.OwnerId && c.Market == market && B09OrderActive(c, month) && B09ProtectedBuyer(c, product, targetId, month)) return true;
        return false;
    }

    public bool HasBundleRemedy(string ownerId, PressureMarketKey market, int month, string product = null) => Cases.Any(c =>
        c.OwnerId == ownerId && c.Market == market && c.BundleOrder && B09OrderActive(c, month) &&
        (product == null || c.Products == null || c.Products.Length == 0 || c.Products.Contains(product)));

    public void RecordMarkets(int month, IEnumerable<PressureMarketSnapshot> markets)
    {
        var snapshots = markets.ToArray();
        if (snapshots.Any(s => s.Market == null || string.IsNullOrWhiteSpace(s.OwnerId) ||
            !double.IsFinite(s.Share) || s.Share < 0 || s.Share > 1 || s.MonthlyRevenue < 0 ||
            !double.IsFinite(s.RestrictiveBundleCoverage) || s.RestrictiveBundleCoverage is < 0 or > 1) ||
            snapshots.GroupBy(s => (s.OwnerId, s.Market)).Any(g => g.Count() != 1))
            throw new ArgumentException("Invalid or duplicate related market observation", nameof(markets));
        MarketMonths.RemoveAll(m => m.Month == month || m.Month <= month - Window);
        MarketMonths.AddRange(snapshots.Select(s => new PressureMarketMonth(month, s)));
    }

    private static bool MarketMatches(PressureProduct product, PressureMarketKey market) => market == null ||
        string.Equals(product.Kind.ToString(), market.ProductClass, StringComparison.OrdinalIgnoreCase) ||
        product.Kind == PressureProductKind.Hardware && market.ProductClass is "chip" or "isa";

    private IEnumerable<PressureEntry> MarketEvidence(string holder, PressureMarketKey market, int month) => Entries
        .Where(e => e.Product.OwnerId == holder && Chargeable(e, month) && (e.Market == market ||
            e.Market == null && Restrictions.Any(r => r.Market == market && B09SameEpisode(r, e))));

    private PressureMarketSnapshot Snapshot(string holder, PressureMarketKey market, int month) => MarketMonths
        .FirstOrDefault(m => m.Month == month && m.Snapshot.OwnerId == holder && m.Snapshot.Market == market)?.Snapshot;

    private static bool SufficientEvidence(IEnumerable<PressureEntry> entries, int complainants)
    {
        double weight = complainants > 1 ? 1.5 : 1;
        var totals = entries.GroupBy(e => e.TargetId).Select(g => g.Sum(e => e.Points)).ToArray();
        return totals.Count(n => n * weight >= 30) >= 3 || totals.Sum() * weight >= 120;
    }

    public bool CanFileComplaint(int month, int year, int level, string holder, PressureMarketKey market,
        IReadOnlyCollection<PressureCompany> complainants, int? observationMonth = null)
    {
        if (market == null || complainants == null || complainants.Count == 0 ||
            complainants.Any(c => c == null || string.IsNullOrWhiteSpace(c.Id) || c.Id == holder)) return false;
        var snapshot = B09UnremediedBundle(Snapshot(holder, market, observationMonth ?? month), Cases, month);
        if (snapshot == null || !EnforcementAvailable(year, market.RegionId) || snapshot.Share <= ShareThreshold ||
            Cases.Any(c => c.OwnerId == holder && c.Market == market && c.ReviewUntil == null)) return false;
        var evidence = B09ComplaintEvidence(holder, market, month);
        bool bundle = snapshot.RestrictiveBundleCoverage >= FixF24Regulation.Rules.BundleCoverage;
        bool Affected(string id) => evidence.Any(e => e.TargetId == id) || bundle && snapshot.AffectedBuyers?.Contains(id) == true;
        var filers = complainants.DistinctBy(c => c.Id).ToArray();
        if (filers.Any(c => !Affected(c.Id))) return false;
        if (filers.All(c => !c.IsPlayer) && level < 3 && !filers.Any(c =>
            evidence.Any(e => e.TargetId == c.Id && e.Difficulty >= 3))) return false;
        int? cleared = Cases.Where(c => c.OwnerId == holder && c.Market == market && c.ReviewUntil > month).Max(c => c.ClearedMonth);
        if (cleared is int closed && !bundle && !evidence.Any(e => e.Month > closed ||
            Restrictions.Any(r => Active(r, month) && B09SameEpisode(r, e)))) return false;
        return bundle || SufficientEvidence(evidence, filers.Length);
    }

    public bool FileComplaint(int month, int year, int level, string holder, PressureMarketKey market,
        IReadOnlyCollection<PressureCompany> complainants, int? observationMonth = null)
    {
        if (!CanFileComplaint(month, year, level, holder, market, complainants, observationMonth)) return false;
        string[] filers = complainants.Select(c => c.Id).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        var snapshot = B09UnremediedBundle(Snapshot(holder, market, observationMonth ?? month), Cases, month);
        bool bundle = snapshot.RestrictiveBundleCoverage >= FixF24Regulation.Rules.BundleCoverage;
        var evidence = B09ComplaintEvidence(holder, market, month);
        string[] products = evidence.Select(e => e.Product.ProductId)
            .Concat(bundle ? snapshot.BundleProducts ?? [] : []).Distinct(StringComparer.Ordinal).ToArray();
        Cases.Add(new(holder, market, month + ComplianceMonths, true, filers, OpenedMonth: month, Products: products, BundleOrder: bundle)
        {
            B09Affected = B09AffectedScopes(evidence, snapshot, bundle)
        });
        Notice?.Invoke(new(PressureNoticeKind.AntitrustOpened, month, holder, null, null, Market: market));
        return true;
    }

    public void FileAiComplaints(int month, int year, int level, IReadOnlyCollection<PressureCompany> companies, bool playerConsented = false)
    {
        foreach (var observation in MarketMonths.Where(m => m.Month == month && m.Snapshot.Share > ShareThreshold)) {
            var market = B09UnremediedBundle(observation.Snapshot, Cases, month);
            var prior = Snapshot(market.OwnerId, market.Market, month - 1);
            if (prior == null || prior.Share <= ShareThreshold || prior.MonthlyRevenue <= 0 || market.MonthlyRevenue <= 0) continue;
            var evidence = B09ComplaintEvidence(market.OwnerId, market.Market, month);
            var earlierEvidence = B09ComplaintEvidence(market.OwnerId, market.Market, month - 1);
            int initiative = Math.Max(level, evidence.Select(e => e.Difficulty).DefaultIfEmpty(1).Max());
            if (initiative < 3) continue;
            bool bundle = market.RestrictiveBundleCoverage >= FixF24Regulation.Rules.BundleCoverage;
            var victims = companies.Where(c => (!c.IsPlayer || playerConsented && level >= 4) && c.Id != market.OwnerId &&
                (evidence.Any(e => e.TargetId == c.Id) && earlierEvidence.Any(e => e.TargetId == c.Id) || level >= 3 && bundle &&
                    market.AffectedBuyers?.Contains(c.Id) == true && prior.AffectedBuyers?.Contains(c.Id) == true))
                .OrderBy(c => c.Id, StringComparer.Ordinal).ToArray();
            if (initiative >= 4 && victims.Length > 1 && victims.Any(c => !c.IsPlayer) &&
                FileComplaint(month, year, level, market.OwnerId, market.Market, victims)) continue;
            foreach (var filer in victims.Where(c => !c.IsPlayer))
                if (FileComplaint(month, year, level, market.OwnerId, market.Market, new[] { filer })) break;
        }
    }

    private static bool EnforcementAvailable(int year, string region) => year >=
        FixF24Regulation.Rules.EnforcementYears.GetValueOrDefault(region ?? "", FixF24Regulation.Rules.DefaultEnforcementYear);

    public bool AdoptRemedy(string ownerId, PressureMarketKey market, int month, Func<PressureOrder, bool> applyOrder)
    {
        int index = Cases.FindIndex(c => c.OwnerId == ownerId && c.Market == market && c.ReviewUntil == null);
        if (index < 0 || month >= Cases[index].Deadline) return false;
        return ResolveCase(index, month, overdue: false, applyOrder);
    }

    public void ResolveDueCases(int month, Func<PressureOrder, bool> applyOrder)
    {
        for (int i = 0; i < Cases.Count; i++) {
            var pending = Cases[i];
            if (pending.ReviewUntil != null) continue;
            bool overdue = month >= pending.Deadline;
            int observationMonths = FixF24Regulation.Rules.CleanMonths;
            int firstObservation = month - observationMonths + 1;
            bool clean = firstObservation > pending.OpenedMonth && firstObservation >= 0 &&
                !Restrictions.Any(r => r.Product.OwnerId == pending.OwnerId && (r.Market == null || r.Market == pending.Market) && Active(r, month) &&
                    (pending.Products == null || pending.Products.Contains(r.Product.ProductId)) &&
                    !HasRemedy(r.Product, r.TargetId, pending.Market, month)) &&
                Enumerable.Range(firstObservation, observationMonths).All(m => B09CleanMarket(pending.OwnerId, pending.Market, m));
            if (clean || overdue && !pending.EnforcementEnabled) {
                Cases[i] = pending with { ReviewUntil = month + ReviewMonths, ClearedMonth = month };
                Notice?.Invoke(new(PressureNoticeKind.AntitrustClosed, month, pending.OwnerId, null, null, Market: pending.Market));
            } else if (overdue) ResolveCase(i, month, overdue: true, applyOrder);
        }
        Cases.RemoveAll(c => c.ReviewUntil <= month);
    }

    private bool ResolveCase(int index, int month, bool overdue, Func<PressureOrder, bool> applyOrder)
    {
        var pending = Cases[index];
        if (!pending.EnforcementEnabled) return false;
        decimal fine = overdue ? MarketMonths.Where(m => InWindow(m.Month, month) && m.Snapshot.OwnerId == pending.OwnerId &&
            m.Snapshot.Market == pending.Market).Sum(m => m.Snapshot.MonthlyRevenue) * FineRate : 0;
        var order = new PressureOrder(pending.OwnerId, pending.Market, fine, CommissionCap, month + ReviewMonths);
        if (applyOrder?.Invoke(order) == false) return false;
        if (fine > 0) Fines.Add(new(pending.OwnerId, pending.Market, pending.Deadline, fine));
        Cases[index] = pending with { ReviewUntil = order.ReviewUntil, Forced = true, B09OrderMonth = month };
        // The order overrides access and terms in this related market during review.
        // Restrictions in other markets and accrued ecological damage remain on the books.
        Notice?.Invoke(new(overdue ? PressureNoticeKind.AntitrustEnforced : PressureNoticeKind.AntitrustClosed,
            month, pending.OwnerId, null, null, Market: pending.Market, Fine: fine));
        return true;
    }
}
