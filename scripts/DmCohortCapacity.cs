using System;
using System.Collections.Generic;
using System.Linq;

public static partial class DmCohortService
{
    public static void OpenMonth(DmCohortState state, int month,
        Func<DmCohortGroup, DmCohortLayer, DmCohortMonthlyResources> resources, DmCohortMemoryPolicy policy = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(month);
        if (month == state.LastOpenedMonth) return;
        if (month < state.LastOpenedMonth) throw new InvalidOperationException("Cohort month already sealed");
        policy = MemoryPolicy(policy);
        var updates = state.Groups.OrderBy(group => group.Id, Ordinal).Select(group => (Group: group, Layers:
            (group.SavingsBuckets == null ? group.Layers.OrderBy(layer => layer.Id, Ordinal) : ReadExactLayers(group)).Select(layer =>
            {
                var limits = resources(group, layer);
                if (limits == null || limits.IncomeMinor < 0 || limits.SavingsLimitMinor < 0 || limits.TimeMinutes < 0 || limits.Attention < 0 ||
                    layer.LockedMinor < 0 || layer.LockedMinor > layer.WalletMinor) throw new ArgumentException("Invalid cohort opening resources");
                var next = CopyLayer(layer, layer.Id);
                next.WalletMinor = checked(Math.Min(layer.AvailableMinor, limits.SavingsLimitMinor) + layer.LockedMinor + limits.IncomeMinor);
                // Opening income is unclassified until the opening allocator supplies its new purpose ledger.
                if (next.WalletMinor != layer.WalletMinor || limits.IncomeMinor != 0 || limits.SavingsLimitMinor < layer.AvailableMinor)
                    next.CashByUse = null;
                PromotePendingSavings(next);
                next.TimeMinutes = limits.TimeMinutes;
                next.Attention = limits.Attention;
                AgeMemory(next, month, policy, false);
                return next;
            }).ToList())).ToArray();
        foreach (var update in updates)
        {
            update.Group.Layers = update.Layers;
            update.Group.SavingsBuckets = null;
        }
        state.LastOpenedMonth = month;
    }

    private static (string, string, string, string, string) HardKey(DmCohortGroup group) =>
        (group.ClassId, group.PurposeId, group.CurrencyId, group.HardConstraintId, group.ContactTierId);

    private static (double Exposure, double Liking, double Fatigue) SoftProfile(DmCohortGroup group)
    {
        double exposure = 0, liking = 0, fatigue = 0, weight = 0;
        foreach (var layer in group.Layers.OrderBy(layer => layer.Id, Ordinal))
        foreach (var category in layer.Categories.OrderBy(row => row.Key, Ordinal).Select(row => row.Value))
        {
            exposure += category.Exposure * layer.Count;
            liking += category.Liking * layer.Count;
            fatigue += category.Fatigue * layer.Count;
            weight += layer.Count;
        }
        return weight > 0 ? (exposure / weight, liking / weight, fatigue / weight) : default;
    }

    public static DmCohortCapacityReport Compact(DmCohortState state, string economyId, int month, DmCohortCapacityPolicy policy,
        int pendingBranches = 0, long optionalWork = 0)
        => CompactPartition(state, economyId, month, policy, pendingBranches, optionalWork, null);

    internal static void CompactMonth(DmCohortState state, int month)
    {
        foreach (var partition in state.Groups.GroupBy(g => g.EconomyId, Ordinal).OrderBy(p => p.Key, Ordinal))
        {
            var groups = partition.OrderBy(g => g.Id, Ordinal).ToList();
            var policy = GameManager.CohortPolicyForResidents(groups.Sum(g => g.Count));
            CompactPartition(state, partition.Key, month, policy, 0, 0, groups);
        }
    }

    // Run after all retail, refunds and saving deposits. Exact per-household money
    // and the source interval stay unchanged. Skip historical order sources up front.
    internal static void CompactRetailScalarLayers(DmCohortState state, DmRetailState retail)
    {
        HashSet<string> protectedSources = null;
        foreach (var group in state.Groups)
        {
            // Legacy unnamed deposit evidence still resolves the original LayerId.
            if (group.PurposeId != "household" || group.HardConstraintId == "legacy-region" ||
                group.SavingsBuckets != null || group.Layers.Count < 2) continue;
            var candidates = group.Layers.Where(IsRetailScalarLayer).ToArray();
            if (candidates.Length < 2) continue;
            // One scan for the entire close, and only if a group can actually merge.
            protectedSources ??= retail.Receipts.Values.SelectMany(receipt => receipt.Payers)
                .Select(payer => payer.Household.SourceId).ToHashSet(Ordinal);
            var ordered = candidates.Where(layer => !protectedSources.Contains(layer.HouseholdSpans[0].SourceId))
                .OrderBy(layer => layer.HouseholdSpans[0].SourceId, Ordinal)
                .ThenBy(layer => layer.HouseholdSpans[0].Start);
            DmCohortLayer keep = null;
            HashSet<DmCohortLayer> absorbed = null;
            foreach (var layer in ordered)
            {
                var span = layer.HouseholdSpans[0];
                if (keep == null || keep.HouseholdSpans[0].SourceId != span.SourceId ||
                    keep.HouseholdSpans[0].End != span.Start || ScalarProfile(keep) != ScalarProfile(layer))
                {
                    keep = layer;
                    continue;
                }
                keep.Count = checked(keep.Count + layer.Count);
                keep.HouseholdSpans[0] = keep.HouseholdSpans[0] with { Count = keep.Count };
                (absorbed ??= new()).Add(layer);
            }
            if (absorbed != null) group.Layers.RemoveAll(absorbed.Contains);
        }
    }

    private static (long Wallet, long Locked, long Savings, long Room, int Minutes, int Attention, bool DevicesComplete)
        ScalarProfile(DmCohortLayer layer) => (layer.WalletMinor, layer.LockedMinor, layer.HardwareSavingsMinor,
            layer.HardwareSavingRoomMinor, layer.TimeMinutes, layer.Attention, layer.DevicesComplete);

    private static bool IsRetailScalarLayer(DmCohortLayer layer) =>
        layer.RightsComplete && layer.HouseholdSpans is { Count: 1 } && layer.HouseholdSpans[0].Count == layer.Count &&
        layer.HouseholdSpans[0].SourceId != layer.Id && DmCountryUnits.ValidHouseholds(layer) &&
        !layer.HasDevices && !layer.HasEntitlements && !layer.HasUnverifiedLicenseIds && !layer.HasCategories &&
        !layer.HasProducts && !layer.HasMemorySummaries && !layer.HasHistory && !layer.HasHistoryClusters &&
        layer.CashByUse == null && layer.OrdinaryRefundCarry == null &&
        layer.HardwareSavingTargetId == null && layer.HardwareSavingsPendingMinor == 0 &&
        layer.HardwareSavingsDeferredRefundMinor == 0 && layer.HardwareSavingIntentMonth < 0;
#if DEBUG
    internal static void CheckCompactMonth()
    {
        static DmCohortState Sample()
        {
            var state = new DmCohortState();
            for (int i = 639; i >= 0; i--)
                state.Groups.Add(new() { Id = $"g{i}", EconomyId = $"e{i%16}", ClassId = $"c{i%3}",
                    Layers = [new() { Id = $"l{i}", Count = i % 5 == 0 ? 1500000 : 2, WalletMinor = i }] });
            return state;
        }
        var reference = Sample(); var actual = Sample();
        foreach (var id in reference.Groups.Select(g => g.EconomyId).Distinct(Ordinal).OrderBy(id => id, Ordinal).ToArray())
            Compact(reference, id, 1, new(32, reference.Groups.Where(g => g.EconomyId == id).Sum(g => g.Count) >= 10000000 ? 256 : 128));
        CompactMonth(actual, 1);
        if (System.Text.Json.JsonSerializer.Serialize(reference) != System.Text.Json.JsonSerializer.Serialize(actual))
            throw new InvalidOperationException("Cohort compaction mismatch");
        Godot.GD.Print($"COMPACT PASS economies={actual.Capacity.Count} before=640 after={actual.Groups.Count}");
    }
#endif
    private static DmCohortCapacityReport CompactPartition(DmCohortState state, string economyId, int month,
        DmCohortCapacityPolicy policy, int pendingBranches, long optionalWork, List<DmCohortGroup> groups)
    {
        if (month < 0 || !HasId(economyId) || policy.GroupLimit <= 0 || policy.WorkLimit <= 0 || policy.ReservedBranches < 0 ||
            policy.SmallGroupLimit <= 0 || pendingBranches < 0 || optionalWork < 0) throw new ArgumentException("Invalid cohort capacity");
        var memory = MemoryPolicy(policy.Memory);
        groups ??= state.Groups.Where(group => group.EconomyId == economyId).OrderBy(group => group.Id, Ordinal).ToList();
        if (groups.Any(group => group.SavingsBuckets != null))
            throw new InvalidOperationException("Cohort capacity changes require an open working set");
        int before = groups.Count;
        var reason = DmCohortCapacityReason.None;
        int reserve = Math.Min(policy.ReservedBranches, policy.WorkLimit - 1);
        int layers = groups.Sum(group => group.Layers.Count);
        int projected = checked(layers + pendingBranches);
        if (before >= policy.GroupLimit || projected > policy.WorkLimit - reserve)
            foreach (var layer in groups.SelectMany(group => group.Layers)) AgeMemory(layer, month, memory, true);
        if (before >= policy.GroupLimit)
        {
            reason |= DmCohortCapacityReason.GroupLimit;
            var profiles = new Dictionary<DmCohortGroup, (double Exposure, double Liking, double Fatigue)>();
            (double Exposure, double Liking, double Fatigue) Profile(DmCohortGroup group)
            {
                if (!profiles.TryGetValue(group, out var profile)) profiles.Add(group, profile = SoftProfile(group));
                return profile;
            }
            foreach (var source in groups.Where(group => group.Count < policy.SmallGroupLimit).ToArray())
            {
                if (groups.Count < policy.GroupLimit) break;
                if (!groups.Contains(source)) continue;
                var hardKey = HardKey(source);
                var (e, l, f) = Profile(source);
                double Distance(DmCohortGroup target)
                {
                    var (te, tl, tf) = Profile(target);
                    return Math.Abs(e - te) + Math.Abs(l - tl) + Math.Abs(f - tf);
                }
                var target = groups.Where(row => row != source && HardKey(row) == hardKey)
                    .OrderBy(Distance).ThenBy(row => row.Id, Ordinal).FirstOrDefault();
                if (target == null) continue;
                target.Layers = target.Layers.Concat(source.Layers).OrderBy(layer => layer.Id, Ordinal).ToList();
                profiles.Remove(target);
                target.SourceGroupIds = target.SourceGroupIds.Concat(source.SourceGroupIds).Append(source.Id)
                    .Distinct(Ordinal).OrderBy(id => id, Ordinal).ToList();
                groups.Remove(source);
                state.Groups.Remove(source);
            }
        }
        if (pendingBranches > 0 && projected > policy.WorkLimit - reserve && reserve > 0) reason |= DmCohortCapacityReason.BranchReserve;
        if (projected > policy.WorkLimit) reason |= DmCohortCapacityReason.Batched;
        long deferred = projected > policy.WorkLimit || groups.Count > policy.GroupLimit ? optionalWork : 0;
        if (deferred > 0) reason |= DmCohortCapacityReason.OptionalDeferred;
        var previous = state.Capacity.GetValueOrDefault(economyId);
        int peakGroups = Math.Max(before, previous?.Month == month ? previous.PeakGroups : 0);
        int peakWork = Math.Max(Math.Min(projected, policy.WorkLimit), previous?.Month == month ? previous.PeakWork : 0);
        var report = new DmCohortCapacityReport(month, before, groups.Count, layers, peakGroups, peakWork, deferred, reason);
        state.Capacity[economyId] = report;
        return report;
    }

    // Caller commits each complete batch or resumes from its own stable checkpoint.
    public static IEnumerable<DmCohortWorkBatch> WorkBatches(DmCohortState state, string economyId, DmCohortCapacityPolicy policy)
    {
        if (policy.WorkLimit <= 0 || policy.ReservedBranches < 0) throw new ArgumentException("Invalid cohort batch capacity");
        int limit = policy.WorkLimit - Math.Min(policy.ReservedBranches, policy.WorkLimit - 1);
        var groups = state.Groups.Where(group => group.EconomyId == economyId).ToArray();
        if (groups.Any(group => group.SavingsBuckets != null))
            throw new InvalidOperationException("Cohort work batches require an open working set");
        bool optional = groups.Length <= policy.GroupLimit && groups.Sum(group => group.Layers.Count) <= policy.WorkLimit &&
            (state.Capacity.GetValueOrDefault(economyId)?.Reason & DmCohortCapacityReason.OptionalDeferred) != DmCohortCapacityReason.OptionalDeferred;
        foreach (var batch in groups.SelectMany(group => group.Layers).OrderBy(layer => layer.Id, Ordinal).Chunk(limit))
            yield return new(batch, optional);
    }
}
