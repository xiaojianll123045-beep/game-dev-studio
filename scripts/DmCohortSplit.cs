using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

public static partial class DmCohortService
{
    private static readonly StringComparer Ordinal = StringComparer.Ordinal;
    private static bool HasId(string value) => !string.IsNullOrWhiteSpace(value);
    private static string Key(params string[] parts) => string.Concat(parts.Select(part =>
        part.Length.ToString(CultureInfo.InvariantCulture) + ":" + part));
    private static string Key(string a, string b) => string.Create(CultureInfo.InvariantCulture, $"{a.Length}:{a}{b.Length}:{b}");
    private static string StableId(string key) => StableIdSpan(key);
    private static string StableIdSpan(ReadOnlySpan<char> key)
    {
        int bytes = Encoding.UTF8.GetByteCount(key);
        Span<byte> input = bytes <= 1024 ? stackalloc byte[bytes] : new byte[bytes];
        Encoding.UTF8.GetBytes(key, input);
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(input, digest);
        return Convert.ToHexString(digest);
    }

    private static string SplitBranchId(string parent, int month, string stage, int ordinal, string kind, string side)
    {
        // Frame lengths count UTF-16 code units, even though the hash receives UTF-8.
        Span<char> nested = stackalloc char[512];
        Span<char> key = stackalloc char[768];
        var culture = CultureInfo.InvariantCulture;
        string m = month.ToString(culture), d = ordinal.ToString(culture);
        const string domain = "dm.cohort.branch.v1";
        if (nested.TryWrite(culture, $"{kind.Length}:{kind}{side.Length}:{side}", out int n) &&
            key.TryWrite(culture, $"{domain.Length}:{domain}{parent.Length}:{parent}{m.Length}:{m}{stage.Length}:{stage}{d.Length}:{d}{n}:{nested[..n]}", out int length))
            return StableIdSpan(key[..length]);
        return BranchId(parent, month, stage, ordinal, Key(kind, side));
    }

    public static string BranchId(string parentId, int month, string stage, int decisionOrdinal, string branchKind)
    {
        const string domain = "dm.cohort.branch.v1";
        string m = month.ToString(CultureInfo.InvariantCulture), d = decisionOrdinal.ToString(CultureInfo.InvariantCulture);
        return StableId(string.Create(CultureInfo.InvariantCulture,
            $"{domain.Length}:{domain}{parentId.Length}:{parentId}{m.Length}:{m}{stage.Length}:{stage}{d.Length}:{d}{branchKind.Length}:{branchKind}"));
    }

    // Uses an isolated project replay stream. A retry starts from the same origin and never moves the world RNG.
    private static long SampleHistory(long population, long owners, long draws, ulong seed, string streamKey)
    {
        if (draws == 0 || owners == 0) return 0;
        if (draws == population) return owners;
        if (owners == population) return draws;
        if (DmExposureDecision.HistoryDraw is {} sample && !string.IsNullOrEmpty(streamKey))
        {
            long result = sample(population, owners, draws, seed, streamKey, streamKey.Length);
            if (result < 0 || (DmExposureDecision.VerifySlices && result != SampleHistoryReference(population, owners, draws, seed, streamKey)))
                throw new InvalidOperationException("Native cohort history mismatch");
            return result;
        }
        return SampleHistoryReference(population, owners, draws, seed, streamKey);
    }

    internal static long SampleHistoryReference(long population, long owners, long draws, ulong seed, string streamKey)
    {
        // Complement and swap the two subsets to sample the smallest relevant side.
        if (draws > population - draws) return owners - SampleHistoryReference(population, owners, population - draws, seed, streamKey);
        if (owners > population - owners) return draws - SampleHistoryReference(population, population - owners, draws, seed, streamKey);
        if (owners < draws) (draws, owners) = (owners, draws);
        var rng = new IndustryReplayState { Seed = seed }.Get(streamKey);
        long count = 0;
        while (draws > 0 && owners > 0)
        {
            if (owners == population) return count + draws;
            if (rng.NextInt64(population) < owners) { count++; owners--; }
            population--;
            draws--;
        }
        return count;
    }

    private static DmCohortLayer CopyLayer(DmCohortLayer parent, string id, bool split = false)
    {
        var next = new DmCohortLayer
        {
            Id = id, ParentId = id == parent.Id ? parent.ParentId : parent.Id,
            RootId = HasId(parent.RootId) ? parent.RootId : parent.Id, Count = parent.Count,
            WalletMinor = parent.WalletMinor, LockedMinor = parent.LockedMinor, TimeMinutes = parent.TimeMinutes, Attention = parent.Attention,
            HardwareSavingsMinor = parent.HardwareSavingsMinor, HardwareSavingRoomMinor = parent.HardwareSavingRoomMinor,
            HardwareSavingsPendingMinor = parent.HardwareSavingsPendingMinor, CashByUse = parent.CashByUse,
            OrdinaryRefundCarry = parent.OrdinaryRefundCarry,
            HardwareSavingsDeferredRefundMinor = parent.HardwareSavingsDeferredRefundMinor,
            HardwareSavingIntentMonth = parent.HardwareSavingIntentMonth, HardwareSavingTargetId = parent.HardwareSavingTargetId,
            DevicesComplete = parent.DevicesComplete, RightsComplete = parent.RightsComplete
        };
        if (parent.HasDevices)
        {
            next.Devices.EnsureCapacity(parent.Devices.Count);
            foreach (var item in parent.Devices) next.Devices.Add(item.Key, item.Value);
        }
        if (parent.HasEntitlements)
        {
            next.Entitlements.EnsureCapacity(parent.Entitlements.Count);
            foreach (var item in parent.Entitlements) next.Entitlements.Add(item.Key, CopyEntitlement(item.Value));
        }
        if (parent.HasUnverifiedLicenseIds)
        {
            next.UnverifiedLicenseIds.UnionWith(parent.UnverifiedLicenseIds);
        }
        if (parent.HasCategories)
        {
            next.Categories.EnsureCapacity(parent.Categories.Count);
            foreach (var item in parent.Categories) next.Categories.Add(item.Key, item.Value with { });
        }
        if (parent.HasProducts)
        {
            next.Products.EnsureCapacity(parent.Products.Count);
            foreach (var item in parent.Products) next.Products.Add(item.Key, item.Value with { });
        }
        if (parent.HasMemorySummaries)
        {
            next.MemorySummaries.AddRange(parent.MemorySummaries);
        }
        // Split assigns household spans and distributes history separately to both children.
        if (split) return next;
        next.HouseholdSpans.AddRange(parent.HouseholdSpans);
        if (parent.HasHistory) next.History = new(parent.History, Ordinal);
        if (!parent.HasHistoryClusters) return next;
        foreach (var cluster in parent.HistoryClusters)
            next.HistoryClusters.Add(cluster with
            {
                Buckets = cluster.Buckets.Select(bucket => bucket with { SkuIds = new(bucket.SkuIds) }).ToList()
            });
        return next;
    }

    private static DmCohortEntitlement CopyEntitlement(DmCohortEntitlement entitlement) => entitlement with
    {
        InitialEndMonthExclusive = entitlement.InitialEndMonthExclusive ?? (entitlement.RenewalTerms.Count == 0 ? entitlement.EndMonthExclusive : null),
        RenewalTerms = new(entitlement.RenewalTerms, Ordinal)
    };

    // Only the unpublished remainder of a previous cut in this action list can be consumed.
    internal static (DmCohortLayer Selected, DmCohortLayer Remainder) SplitRetailRemainder(
        DmCohortLayer layer, long count, ulong seed, int month, string stage, int ordinal, string kind, bool owned, long planned = -1)
    {
        if (!owned || count <= 0 || count >= layer.Count || layer.HasHistory || layer.HasHistoryClusters ||
            layer.HouseholdSpans.Count != 1 || layer.HouseholdSpans[0].Count != layer.Count ||
            !HasId(layer.Id) || month < 0 || ordinal < 0 || !HasId(stage) || !HasId(kind))
            return Split(layer, count, seed, month, stage, ordinal, kind);
        var span = layer.HouseholdSpans[0];
        var selected = CopyLayer(layer, SplitBranchId(layer.Id, month, stage, ordinal, kind, "selected"), split: true);
        selected.Count = count;
        selected.HouseholdSpans.Add(span with { Count = count });
        string restId = SplitBranchId(layer.Id, month, stage, ordinal, kind, "remaining");
        long remaining = planned >= 0 ? planned : span.Count - count;
        if (remaining <= 0 || remaining != span.Count - count) throw new InvalidOperationException("Invalid retail remainder");
        var tail = span with { Start = checked(span.Start + count), Count = remaining };
        layer.ParentId = layer.Id;
        layer.RootId = selected.RootId;
        layer.Id = restId;
        layer.Count = tail.Count;
        layer.HouseholdSpans[0] = tail;
        return (selected, layer);
    }

    public static (DmCohortLayer Selected, DmCohortLayer Remainder) Split(DmCohortLayer layer, long branchCount,
        ulong seed, int month, string stage, int decisionOrdinal, string branchKind, DmCohortSplitEvidence evidence = null)
    {
        ArgumentNullException.ThrowIfNull(layer);
        if (!HasId(layer.Id) || layer.Count <= 0 || branchCount < 0 || branchCount > layer.Count ||
            month < 0 || decisionOrdinal < 0 || !HasId(stage) || !HasId(branchKind))
            throw new ArgumentException("Invalid cohort split");
        var selected = branchCount == 0 ? null : CopyLayer(layer, branchCount == layer.Count ? layer.Id :
            SplitBranchId(layer.Id, month, stage, decisionOrdinal, branchKind, "selected"), split: true);
        var remaining = branchCount == layer.Count ? null : CopyLayer(layer, branchCount == 0 ? layer.Id :
            SplitBranchId(layer.Id, month, stage, decisionOrdinal, branchKind, "remaining"), split: true);
        if (selected != null) selected.Count = branchCount;
        if (remaining != null) remaining.Count = layer.Count - branchCount;
        if (layer.HouseholdSpans.Count == 0)
        {
            selected?.HouseholdSpans.Add(new(layer.Id, 0, branchCount));
            remaining?.HouseholdSpans.Add(new(layer.Id, branchCount, remaining.Count));
        }
        else if (selected == null || remaining == null)
            (selected ?? remaining).HouseholdSpans.AddRange(layer.HouseholdSpans);
        else
            DmCountryUnits.SplitHouseholds(layer, selected, remaining);
        if (evidence == null && !layer.HasHistory && !layer.HasHistoryClusters)
            return (selected, remaining);
        // A whole branch always has all owners or none, so neither it nor its joint buckets use replay keys.
        string sampleKey = selected == null || remaining == null ? null :
            Key("dm.cohort.history.v1", BranchId(layer.Id, month, stage, decisionOrdinal, branchKind));
        foreach (var (sku, count) in layer.History.OrderBy(pair => pair.Key, Ordinal))
        {
            selected?.UnverifiedLicenseIds.Add(sku);
            remaining?.UnverifiedLicenseIds.Add(sku);
            var fact = evidence?.BySku.GetValueOrDefault(sku);
            long first = AllocateHistory(layer.Count, count, branchCount, fact, seed, sampleKey == null ? null : Key(sampleKey, "sku", sku));
            if (first > 0) selected.History.Add(sku, first);
            if (count > first) remaining.History.Add(sku, count - first);
        }
        if (evidence != null && (evidence.BySku.Keys.Any(sku => !layer.History.ContainsKey(sku)) ||
            evidence.ByCluster.Keys.Any(id => !layer.HistoryClusters.Any(cluster => cluster.Id == id))))
            throw new ArgumentException("Split evidence refers to absent history");
        foreach (var cluster in layer.HistoryClusters.OrderBy(cluster => cluster.Id, Ordinal))
        {
            var facts = evidence?.ByCluster.GetValueOrDefault(cluster.Id);
            if (facts != null && facts.Keys.Any(id => !cluster.Buckets.Any(bucket => bucket.Id == id)))
                throw new ArgumentException("Split evidence refers to absent joint bucket");
            long slots = branchCount, population = layer.Count;
            var left = new List<DmCohortHistoryBucket>();
            var right = new List<DmCohortHistoryBucket>();
            foreach (var bucket in cluster.Buckets.OrderByDescending(bucket => (int?)facts?.GetValueOrDefault(bucket.Id)?.Kind ?? -1)
                .ThenBy(bucket => bucket.Id, Ordinal))
            {
                selected?.UnverifiedLicenseIds.UnionWith(bucket.SkuIds);
                remaining?.UnverifiedLicenseIds.UnionWith(bucket.SkuIds);
                var fact = facts?.GetValueOrDefault(bucket.Id);
                long first = AllocateHistory(population, bucket.Count, slots, fact, seed,
                    sampleKey == null ? null : Key(sampleKey, "cluster", cluster.Id, bucket.Id));
                if (first > 0) left.Add(bucket with { Count = first, SkuIds = new(bucket.SkuIds) });
                if (bucket.Count > first) right.Add(bucket with { Count = bucket.Count - first, SkuIds = new(bucket.SkuIds) });
                slots -= first;
                population -= bucket.Count;
            }
            if (left.Count > 0) selected.HistoryClusters.Add(new(cluster.Id, left));
            if (right.Count > 0) remaining.HistoryClusters.Add(new(cluster.Id, right));
        }
        return (selected, remaining);
    }

    private static long AllocateHistory(long population, long owners, long draws, DmCohortHistoryEvidence fact, ulong seed, string key)
    {
        if (owners <= 0 || owners > population || draws < 0 || draws > population || fact != null &&
            (!Enum.IsDefined(fact.Kind) || fact.Count < Math.Max(0, owners - (population - draws)) || fact.Count > Math.Min(owners, draws)))
            throw new ArgumentException("Inconsistent cohort history allocation");
        return fact?.Count ?? SampleHistory(population, owners, draws, seed, key);
    }

    public static long HistoricalHolders(DmCohortLayer layer, string skuId) => checked(layer.History.GetValueOrDefault(skuId) +
        layer.HistoryClusters.SelectMany(cluster => cluster.Buckets).Where(bucket => bucket.SkuIds.Contains(skuId, Ordinal))
            .Sum(bucket => bucket.Count));
}
