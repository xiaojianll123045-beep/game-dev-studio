using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public static partial class DmCohortService
{
    public static void Validate(DmCohortState state, int month, DmRetailState retail = null)
    {
        if (state == null || state.LastOpenedMonth < -1 || state.LastOpenedMonth > month || state.Groups == null ||
            state.OpeningHouseholdsVersion is < 0 or > DmCohortState.OpeningHouseholdsCurrentVersion ||
            (state.OpeningHouseholdsVersion == 0 ? state.OpeningDevicesAsOfMonth != -1 :
                state.OpeningDevicesAsOfMonth < 0 || state.OpeningDevicesAsOfMonth > month) ||
            state.OpeningAllocations == null || state.OpeningHouseholdsVersion == 0 && state.OpeningAllocations.Count != 0 ||
            state.OpeningAllocations.Any(row => !HasId(row.Key) || row.Value == null || row.Value.AssignedUnits <= 0 || row.Value.SourceUnits < row.Value.AssignedUnits) ||
            state.Capacity == null || state.OpeningDeviceCoverage == null ||
            state.Capacity.Any(row => !HasId(row.Key) || row.Value == null || row.Value.Month < 0 || row.Value.Month > month ||
                row.Value.GroupsBefore < 0 || row.Value.GroupsAfter < 0 || row.Value.ExactLayers < 0 ||
                row.Value.PeakGroups < Math.Max(row.Value.GroupsBefore, row.Value.GroupsAfter) || row.Value.PeakWork < 0 || row.Value.DeferredOptional < 0) ||
            state.OpeningDeviceCoverage.Any(row => !HasId(row.Key) || row.Value == null || row.Value.Any(device =>
                device == null || !HasId(device.PlatformId) || device.Units <= 0 || device.SystemMajor < 0)))
            throw new JsonException("Invalid cohort state");
        var groupIds = new HashSet<string>(Ordinal);
        var layerIds = new HashSet<string>(Ordinal);
        var slots = new List<DmCountryHouseholdSpan>();
        var laterRefunds = retail?.Refunds?.Values.Where(refund => refund != null && refund.Revokes && refund.Minor > 0 &&
            refund.Month == (long)month + 1).ToLookup(refund => refund.ReceiptId, Ordinal);
        foreach (var group in state.Groups)
        {
            if (group == null || !HasId(group.Id) || !groupIds.Add(group.Id) || !HasId(group.EconomyId) || !HasId(group.ClassId) ||
                group.SourceGroupIds == null || group.SourceGroupIds.Any(id => !HasId(id)))
                throw new JsonException("Invalid cohort group");
            ValidateSavings(group);
            DmCohortLayer previousView = null;
            long minimumHouseholds = 0;
            foreach (var layer in ValidationLayers(group))
            {
                bool checkProfile = group.SavingsBuckets == null || !ReferenceEquals(previousView, layer);
                previousView = layer;
                if (checkProfile && !ValidHistory(layer, out minimumHouseholds) || layer.Count < minimumHouseholds)
                    throw new JsonException("Invalid cohort layer");
                if (!ValidLayer(layer, month, group, retail, laterRefunds, checkProfile) || !layerIds.Add(layer.Id))
                    throw new JsonException("Invalid cohort layer");
                slots.AddRange(DmCountryUnits.Households(layer));
                if (!checkProfile || !layer.HasDevices) continue;
                bool found = false;
                foreach (var (id, device) in layer.Devices)
                {
                    if (device == null || !HasId(id) || id != device.Id || !HasId(device.PlatformId) || device.SystemMajor < 0)
                        throw new JsonException("Invalid cohort layer");
                    if (device.OpeningSourceId == null) continue;
                    if (found || state.OpeningHouseholdsVersion == 0 || !HasId(device.OpeningSourceId) ||
                        device.OpeningSourceId != id || !state.OpeningAllocations.ContainsKey(id) || device.OpeningPurchaseMonth is null or > 0)
                        throw new JsonException("Invalid opening device provenance");
                    found = true;
                }
            }
        }
        CheckSavingsOverlap(slots);
    }

    private static bool ValidLayer(DmCohortLayer layer, int month, DmCohortGroup group, DmRetailState retail,
        ILookup<string, DmRetailRefundEntry> laterRefunds, bool checkProfile)
    {
        if (layer == null || !HasId(layer.Id) || layer.Count <= 0 || layer.LockedMinor < 0 || layer.LockedMinor > layer.WalletMinor ||
            layer.HardwareSavingsMinor < 0 || layer.HardwareSavingsPendingMinor < 0 || !DmCountryUnits.ValidHouseholds(layer) ||
            layer.HardwareSavingsDeferredRefundMinor < 0 ||
            !ValidOrdinaryRefundCarry(layer.OrdinaryRefundCarry) ||
            !ValidCashByUse(layer.CashByUse, layer.AvailableMinor) || layer.HardwareSavingRoomMinor < 0 || layer.HardwareSavingIntentMonth < -1 ||
            layer.HardwareSavingIntentMonth > month || (layer.HardwareSavingIntentMonth >= 0) != HasId(layer.HardwareSavingTargetId) ||
            layer.TimeMinutes < 0 || layer.Attention < 0 || layer.HasUnverifiedLicenseIds && layer.UnverifiedLicenseIds.Any(id => !HasId(id)) ||
            layer.HasEntitlements && layer.Entitlements.Any(row => !ValidEntitlement(row.Key, row.Value, month,
                row.Value?.RevokedMonth == (long)month + 1 && ValidNextPeriodRevocation(group, layer, row.Value, retail, laterRefunds)))) return false;
        if (!checkProfile) return true;
        return ValidProfileMemory(layer, month);
    }

    private static bool ValidProfileMemory(DmCohortLayer layer, int month)
    {
        if (
            layer.HasCategories && layer.Categories.Any(row => !HasId(row.Key) || row.Value is not { } value || !Enum.IsDefined(value.Stage) ||
                !Unit(value.Exposure) || !Unit(value.Liking) || !Unit(value.Fatigue) || !Unit(value.Seeking) || !Unit(value.Recommendation) ||
                value.WaitMonths < 0 || value.LastMeaningfulMonth < 0 || value.LastMeaningfulMonth > month || value.LastAgedMonth < -1 || value.LastAgedMonth > month) ||
            layer.HasProducts && layer.Products.Any(row => !HasId(row.Key) || row.Value is not { } value || !Enum.IsDefined(value.Stage) ||
                value.UseMinutes < 0 || value.LastUseMonth < -1 || value.LastUseMonth > value.LastMeaningfulMonth || value.LastMeaningfulMonth < 0 ||
                value.LastMeaningfulMonth > month || value.Satisfaction is double satisfaction && !Unit(satisfaction)) ||
            layer.HasMemorySummaries && layer.MemorySummaries.Any(row => row == null || !Unit(row.Recall) ||
                row.LastMeaningfulMonth < 0 || row.LastMeaningfulMonth > month)) return false;
        return true;
    }

    private static bool ValidHistory(DmCohortLayer layer, out long minimumHouseholds)
    {
        minimumHouseholds = 0;
        if (layer.HasHistory)
            foreach (var row in layer.History)
            {
                if (!HasId(row.Key) || row.Value <= 0) return false;
                minimumHouseholds = Math.Max(minimumHouseholds, row.Value);
            }
        if (!layer.HasHistoryClusters) return true;
        var clusterIds = new HashSet<string>(Ordinal);
        var skus = layer.History.Keys.ToHashSet(Ordinal);
        foreach (var cluster in layer.HistoryClusters)
        {
            if (cluster == null || !HasId(cluster.Id) || !clusterIds.Add(cluster.Id) || cluster.Buckets is not { Count: > 0 }) return false;
            var bucketIds = new HashSet<string>(Ordinal);
            var clusterSkus = new HashSet<string>(Ordinal);
            long remaining = layer.Count;
            foreach (var bucket in cluster.Buckets)
            {
                if (bucket == null || !HasId(bucket.Id) || !bucketIds.Add(bucket.Id) || bucket.Count <= 0 || bucket.Count > remaining ||
                    bucket.SkuIds is not { Count: > 0 } || bucket.SkuIds.Any(id => !HasId(id)) ||
                    bucket.SkuIds.Distinct(Ordinal).Count() != bucket.SkuIds.Count) return false;
                remaining -= bucket.Count;
                clusterSkus.UnionWith(bucket.SkuIds);
            }
            minimumHouseholds = Math.Max(minimumHouseholds, layer.Count - remaining);
            if (clusterSkus.Any(id => !skus.Add(id))) return false;
        }
        return true;
    }

    private static bool ValidEntitlement(string id, DmCohortEntitlement right, int month, bool nextPeriodRefund)
    {
        if (right == null || !HasId(id) || id != right.Id || !HasId(right.LicenseId) || !HasId(right.SeatId) || !HasId(right.OrderId) ||
            right.StartMonth < 0 || right.StartMonth > month || right.RevokedMonth < right.StartMonth ||
            right.RevokedMonth > month && !nextPeriodRefund ||
            right.EndMonthExclusive <= right.StartMonth || right.InitialEndMonthExclusive <= right.StartMonth ||
            right.BaseLicenseId == right.LicenseId || right.RenewalTerms == null ||
            right.RenewalTerms.Any(term => !HasId(term.Key) || term.Value <= 0)) return false;
        if (right.RenewalTerms.Count == 0) return right.InitialEndMonthExclusive == null || right.InitialEndMonthExclusive == right.EndMonthExclusive;
        // Expired subscriptions can restart later. Receipts store purchased duration, not the gap.
        return right.InitialEndMonthExclusive is int initial && right.EndMonthExclusive is int end &&
            initial + right.RenewalTerms.Values.Sum(term => (long)term) <= end;
    }

    private static bool ValidNextPeriodRevocation(DmCohortGroup group, DmCohortLayer layer, DmCohortEntitlement right,
        DmRetailState retail, ILookup<string, DmRetailRefundEntry> laterRefunds)
    {
        if (laterRefunds == null || retail.Receipts == null || !retail.Receipts.TryGetValue(right.OrderId, out var receipt) ||
            receipt?.Payers is not { Count: > 0 } || receipt.UnitMinor <= 0 || receipt.RevokedUnits <= 0 ||
            receipt.RevokedUnits > receipt.Units || receipt.RevocableMinor / receipt.UnitMinor != receipt.RevokedUnits ||
            receipt.Month != right.StartMonth || receipt.RenewalLicenseId != null) return false;
        long later = laterRefunds[right.OrderId].Sum(refund => refund.Minor);
        if (later <= 0 || later > receipt.RevocableMinor) return false;
        long before = (receipt.RevocableMinor - later) / receipt.UnitMinor;
        long through = receipt.RevokedUnits;
        long offset = 0;
        var approved = new Dictionary<string, List<(long Start, long End)>>(Ordinal);
        foreach (var payer in receipt.Payers)
        {
            if (payer?.Household is not { Count: > 0, Start: >= 0 } span || !HasId(span.SourceId)) return false;
            long start = Math.Clamp(before - offset, 0, span.Count);
            long end = Math.Clamp(through - offset, 0, span.Count);
            if (end > start && payer.EconomyId == group.EconomyId && payer.CurrencyId == group.CurrencyId)
            {
                if (!approved.TryGetValue(span.SourceId, out var ranges)) approved.Add(span.SourceId, ranges = new());
                ranges.Add((checked(span.Start + start), checked(span.Start + end)));
            }
            offset = checked(offset + span.Count);
        }
        return offset == receipt.Units && DmCountryUnits.Households(layer).All(span =>
            approved.TryGetValue(span.SourceId, out var ranges) && CoversRefundSlots(span, ranges));
    }

    private static bool CoversRefundSlots(DmCountryHouseholdSpan span, List<(long Start, long End)> ranges)
    {
        long cursor = span.Start;
        foreach (var (start, end) in ranges.OrderBy(range => range.Start))
        {
            if (start > cursor) break;
            cursor = Math.Max(cursor, end);
            if (cursor >= span.End) return true;
        }
        return false;
    }
}
