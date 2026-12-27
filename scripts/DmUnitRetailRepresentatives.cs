using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

public partial class GameManager
{
    private void DecideDmRetailRepresentatives(DmCoreMonth active, IEnumerable<DmRetailLayer> buyers, int round,
        bool useOnly, bool contentOnly = false)
    {
        var country = DynamicMarket.CountryUnits;
        var retail = active.Retail;
        var actions = new List<DmExposureAction>();
        var allocated = new List<(DmExposureAction Action, long Count)>();
        var batch = DmExposureDecision.SplitBatch;
        long[] sizes = Array.Empty<long>();
        var cuts = Array.Empty<DmExposureDecision.Slice>();
        var expectations = new Dictionary<(string Economy, string Class, string Offer), DmTrustExpectation>();
        var productTrust = new Dictionary<string, DmTrustExpectation>(DmRetailOrdinal);
        // Genre demand is frozen for this pass. Never share values with another round or month.
        var preferences = new Dictionary<(string Economy, string Class, string Category), double>();
#if DEBUG
        bool sampleSix = SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_SAMPLE_SIX") == "1";
        bool measureDemand = SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_MEASURE_DEMAND") == "1";
        long purchaseCount = 0, saveCount = 0, bundleCount = 0;
        var seenOffers = measureDemand ? new HashSet<string>(StringComparer.Ordinal) : null;
        bool checkPreference = SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_VERIFY_PREFERENCE") == "1";
        bool reference = SteamManager.QaIsolationActive &&
            Environment.GetEnvironmentVariable("GDT_RETAIL_DECISION_REFERENCE") == "1";
        var timing = _closingMonth && Kernel.InFlight == active.Month && SteamManager.QaIsolationActive &&
            Environment.GetEnvironmentVariable("GDT_MARKET_PHASE_TRACE") == "1" ? new DmExposureDecision.RetailProfileTiming() : null;
        var pauseBeforeRetail = GC.GetTotalPauseDuration();
        var prepareStart = timing == null ? default : DmExposureDecision.RetailProfileTiming.Start();
#else
        const bool reference = false;
#endif
        bool bounded = !reference && DmBoundedRetailEnabled && DynamicMarket.Version >= DmCoreState.ConsumerVersion;
        var budget = bounded ? new DmRetailCohortBudget(active, round) : null;
        var representatives = new Dictionary<(string Market, string Id, DmCountryComputerAccess Access, long? Unit), List<DmRetailLayer>>();
        var passiveViews = new Dictionary<(string Market, DmCountryComputerAccess Access, string Platform), List<(long Start, long End)>>();
        var visibleOffers = useOnly ? Array.Empty<DmRetailOffer>() : retail.Offers.Values
            .Where(offer => offer.PublicShelf || offer.PlatformShelf && !string.IsNullOrEmpty(offer.PlatformId)).ToArray();
        var storeRegions = useOnly ? null : visibleOffers.Where(offer => offer.PlatformShelf).Select(offer => offer.Region).ToHashSet(DmRetailOrdinal);
        var byRegion = useOnly ? null : visibleOffers.Where(offer => offer.OnSale && offer.HouseholdRetail &&
                (!contentOnly || offer.Kind == DmExposureProductKind.Content) && retail.Managed.Contains((offer.Region, offer.ProductId)))
            .GroupBy(offer => offer.Region, DmRetailOrdinal)
            .ToDictionary(region => region.Key, region => region.Chunk(32).Select(rows => new DmRetailActivityQuoteBlock(rows)).ToArray(),
                DmRetailOrdinal);
        var layerIndices = new DmRetailLayerIndices();
        var runs = new List<DmCountryCohortRun>();
        var emptyRights = new Dictionary<DmRetailOffer, DmExposureBlock>(ReferenceEqualityComparer.Instance);
        var markets = new Dictionary<DmCohortGroup, (string Region, string Pool, DmRetailActivityQuoteBlock[] Blocks)>(ReferenceEqualityComparer.Instance);
#if DEBUG
        bool checkMarkets = SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_CHECK_MARKETS") == "1";
        bool checkActivity = SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_CHECK_ACTIVITY") == "1";
        int compared = 0;
        int marketReads = 0;
        bool verifyRuns = SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_VERIFY_RUNS") == "1";
        int checkedLayers = 0;
#endif
        // The first round snapshots each economy before its own layers can split. Later rounds use private lists.
        foreach (var buyer in buyers)
        {
#if DEBUG
            if (timing != null) timing.BuyerLayers++;
#endif
            var group = buyer.Group;
            var layer = buyer.Layer;
            if (layer == null || layer.Count <= 0) continue;
            if (!markets.TryGetValue(group, out var info)) {
                var area = DmCohortGroupRegion(group);
                markets.Add(group, info = (area, DmRetailPoolEconomy(group.EconomyId, area), area == null ? null : byRegion?.GetValueOrDefault(area)));
            }
            var (region, market, blocks) = info;
#if DEBUG
            if (checkMarkets) {
                marketReads++;
                var area = DmCohortGroupRegion(group);
                if (area != region || DmRetailPoolEconomy(group.EconomyId, area) != market ||
                    !ReferenceEquals(blocks, area == null ? null : byRegion?.GetValueOrDefault(area)))
                    throw new InvalidOperationException("Retail group inputs changed during decision");
            }
#endif
            bool canAct = DmRetailCanAct(active, buyer, round, blocks, reference ? null : emptyRights);
#if DEBUG
            if (checkActivity) {
                if (canAct != DmRetailCanAct(active, buyer, round, blocks, null))
                    throw new InvalidOperationException("Retail activity eligibility mismatch");
                compared++;
            }
#endif
            if (bounded && group.PurposeId == "household")
            {
                if (canAct)
                {
                    string representative = layer.Id;
                    bool hasCountryUnit = false;
                    if (group.Layers.Count == 1 && country?.Month == active.Month)
                    {
                        runs.Clear();
                        DmCountryUnits.AppendCohortRuns(country, group, layer, runs);
                        hasCountryUnit = runs.Exists(static run => run.UnitSize.HasValue);
                    }
                    // A standalone layer with no country unit already has a stable decision key.
                    if (group.Layers.Count != 1 || hasCountryUnit)
                        representative = budget.Representative(buyer);
                    Add(buyer, market, representative);
                }
                else retail.RepresentativeInactiveLayers++;
                continue;
            }
            // Unfunded long-tail populations stay as intervals, even with a nationwide free offer.
            if (layer.AvailableMinor == 0 && layer.HardwareSavingsMinor == 0 &&
                DmCountryUnits.IsOpeningPotentialPopulation(group))
            {
                if (canAct)
                    Add(buyer, market, layer.Id);
                else retail.RepresentativeInactiveLayers++;
                continue;
            }
            if (!canAct && (useOnly || !layer.HasDevices || !storeRegions.Contains(region)))
            {
                retail.RepresentativeInactiveLayers++;
                continue;
            }

            // Snapshot the intersections before Append splits the live layer. Passive viewers need them too.
            runs.Clear();
            if (country?.Month == active.Month)
            {
                DmCountryUnits.AppendCohortRuns(country, group, layer, runs);
#if DEBUG
                if (verifyRuns)
                {
                    var original = DmCountryUnits.CohortRuns(country, group, layer).ToArray();
                    if (!runs.SequenceEqual(original)) throw new InvalidOperationException("Retail interval mismatch");
                    checkedLayers++;
                }
#endif
            }
            if (!canAct)
            {
                retail.RepresentativeInactiveLayers++;
                // Shared candidate pulls still see the platforms these households contribute.
                foreach (var run in runs)
                {
                    if (run.FirstUnit is not long first || run.LastUnit is not long last) continue;
                    foreach (string platform in layer.Devices.Values.Select(device => device.PlatformId).Distinct(DmRetailOrdinal))
                    {
                        var key = (market, run.Access, platform);
                        if (!passiveViews.TryGetValue(key, out var ranges)) passiveViews.Add(key, ranges = new());
                        ranges.Add((first, last));
                    }
                }
                continue;
            }
            if (!runs.Exists(static run => run.UnitSize.HasValue))
            {
                Add(buyer, market, layer.Id);
                continue;
            }
            long covered = 0;
            foreach (var run in runs) covered = checked(covered + run.Households.Count);
            if (covered != layer.Count)
                throw new InvalidOperationException("Country retail runs do not cover the household layer");
            foreach (var run in runs)
            {
                if (run.FirstUnit is not long first || run.LastUnit is not long last)
                {
                    Append(run.Households, DmExposurePools.Key("unclassified", run.Households.SourceId,
                        DmExposurePools.Number(run.Households.Start)));
                    continue;
                }
                for (long unit = first; unit <= last; unit++)
                    Append(run.HouseholdsInUnit(unit), DmExposurePools.Key("country-retail", run.EconomyId,
                        DmExposurePools.Number((int)run.Access), DmExposurePools.Number(unit)), run.Access, unit);
            }

            void Append(DmCountryHouseholdSpan span, string representative,
                DmCountryComputerAccess access = DmCountryComputerAccess.Unknown, long? unit = null)
            {
                var current = buyer.Layer;
                var opening = DmCountryUnits.Households(current)[0];
                if (opening.SourceId != span.SourceId || opening.Start != span.Start || opening.Count < span.Count)
                    throw new InvalidOperationException("Country retail run changed stable household slots");
                if (span.Count == current.Count)
                {
                    Add(new(group, current), market, representative, access, unit);
                    return;
                }
                var (selected, remaining) = DmCohortService.Split(current, span.Count, unchecked((uint)active.Seed),
                    active.Month, "retail-representative", round, representative);
                ReplaceDmRetailLayer(buyer, selected, remaining, layerIndices);
                retail.RepresentativeSplits++;
                Add(new(group, selected), market, representative, access, unit);
            }
        }

#if DEBUG
        if (checkMarkets) Godot.GD.Print($"MARKET INPUT PASS month={active.Month} round={round} groups={markets.Count} layers={marketReads}");
        if (checkActivity) Godot.GD.Print($"ACTIVITY PASS month={active.Month} round={round} compared={compared} cachedOffers={emptyRights.Count}");
        if (verifyRuns) Godot.GD.Print($"RUN CHECK month={active.Month} round={round} layers={checkedLayers}");
#endif
        var passiveByMarket = passiveViews.Select(row => (row.Key.Market, row.Key.Access, row.Key.Platform,
                Ranges: MergeDmRetailViewRanges(row.Value)))
            .ToLookup(row => (row.Market, row.Access));
        var bytes = new System.Buffers.ArrayBufferWriter<byte>(1024);
        using var profileWriter = new Utf8JsonWriter(bytes);
        long cheapest = 0;
#if DEBUG
        bool bands = !reference && !useOnly && SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_SAVING_BANDS") == "1";
        int mixed = 0;
        bool saturated = bands && Environment.GetEnvironmentVariable("GDT_SAVING_SATURATED") == "1";
        long ceiling = long.MaxValue;
        int capped = 0;
#endif
        string Profile(DmRetailLayer layer) {
            var row = layer.Layer;
            long savings = row.HardwareSavingsMinor;
#if DEBUG
            if (savings > ceiling) { savings = ceiling; capped++; }
#endif
            // Share behavior only below every hardware price. Never modify the cash ledger.
            if (savings > 0 && savings < cheapest && row.AvailableMinor < cheapest - savings &&
                DmUnitCash.Available(row, DmUnitCashUse.Hardware) < cheapest - savings) savings = 0;
            return WriteRetailProfileKey(layer, bytes, profileWriter, savings);
        }
        Func<DmRetailLayer, string> profileKey = Profile;
#if DEBUG
        timing?.Prepare.Finish(prepareStart);
        if (timing != null) timing.Representatives = representatives.Count;
        if (timing != null) profileKey = buyer =>
        {
            var start = DmExposureDecision.RetailProfileTiming.Start();
            string key = Profile(buyer);
            timing.ProfileKeys.Finish(start);
            timing.ProfileKeyCalls++;
            return key;
        };
#endif
        var platformSet = new HashSet<string>(DmRetailOrdinal);
        var platforms = new List<string>();
        foreach (var (key, members) in representatives.OrderBy(row => row.Key.Market, DmRetailOrdinal)
            .ThenBy(row => row.Key.Id, DmRetailOrdinal))
        {
#if DEBUG
            var pullStart = timing == null ? default : DmExposureDecision.RetailProfileTiming.Start();
#endif
            var candidates = Array.Empty<DmExposureListing[]>();
            if (!useOnly)
            {
                platformSet.Clear();
                foreach (var member in members)
                {
                    if (!member.Layer.HasDevices) continue;
                    foreach (var device in member.Layer.Devices.Values)
                        if (!string.IsNullOrEmpty(device.PlatformId)) platformSet.Add(device.PlatformId);
                }
                if (key.Unit is long unit)
                    foreach (var view in passiveByMarket[(key.Market, key.Access)])
                        if (!string.IsNullOrEmpty(view.Platform) && DmRetailViewCovers(view.Ranges, unit)) platformSet.Add(view.Platform);
                platforms.Clear();
                platforms.AddRange(platformSet);
                platforms.Sort(DmRetailOrdinal);
                var viewer = new DmExposureBuyer(key.Id, key.Market, 0, 0, 0) { AccessiblePlatforms = platforms };
                candidates = DmExposureDecision.PullShared(retail.Pools, viewer, round);
#if DEBUG
                if (sampleSix && candidates.Length > 6)
                {
                    var rng = new DmExposureRandom(retail.Pools.Seed("qa-sample-six-v1", viewer, round));
                    int kept = 0;
                    for (int i = 0; kept < 6; ++i)
                        if (rng.Below(candidates.Length - i) < 6 - kept) candidates[kept++] = candidates[i];
                    Array.Resize(ref candidates, kept);
                }
                if (measureDemand) foreach (var quotes in candidates)
                    foreach (var quote in quotes) seenOffers.Add(quote.Offer.OfferId);
#endif
            }
#if DEBUG
            if (bands) {
                cheapest = members.Count > 1 ? long.MaxValue : 0;
                ceiling = saturated && members.Count > 1 ? 0 : long.MaxValue;
                foreach (var quotes in candidates) foreach (var quote in quotes)
                    if (quote.Offer.Kind == DmExposureProductKind.Hardware) {
                        cheapest = Math.Min(cheapest, quote.Offer.PriceMinor);
                        ceiling = Math.Max(ceiling, quote.Offer.PriceMinor);
                    }
            }
            timing?.Pull.Finish(pullStart);
            var groupStart = timing == null ? default : DmExposureDecision.RetailProfileTiming.Start();
#endif
            if (members.Count == 1 && !reference) ProcessProfile(profileKey(members[0]), members);
            else foreach (var profile in members.GroupBy(profileKey, DmRetailOrdinal).OrderBy(p => p.Key, DmRetailOrdinal))
            {
                var rows = profile.ToArray();
                if (rows.Length > 1) rows = rows.OrderBy(b => DmCountryUnits.Households(b.Layer)[0].SourceId, DmRetailOrdinal)
                    .ThenBy(b => DmCountryUnits.Households(b.Layer)[0].Start).ToArray();
                ProcessProfile(profile.Key, rows);
            }
            void ProcessProfile(string id, IReadOnlyList<DmRetailLayer> matching)
            {
#if DEBUG
                timing?.Group.Finish(groupStart);
                if (timing != null) {
                    timing.Profiles++;
                    timing.MatchingLayers += matching.Count;
                }
#endif
                var exact = matching[0];
#if DEBUG
                if (bands) foreach (var member in matching) {
                    if (member.Layer.HardwareSavingsMinor == exact.Layer.HardwareSavingsMinor) continue;
                    mixed++;
                    foreach (var quotes in candidates) foreach (var quote in quotes) {
                        if (quote.Offer.Kind != DmExposureProductKind.Hardware) continue;
                        var offer = retail.Offers[quote.Offer.OfferId];
                        if (saturated && Math.Min(member.Layer.HardwareSavingsMinor, exact.Layer.HardwareSavingsMinor) >= ceiling) {
                            if (offer.UnitMinor > ceiling || TryDmRetailPayment(member.Layer, offer, out _) != TryDmRetailPayment(exact.Layer, offer, out _))
                                throw new InvalidOperationException("Saturated hardware payments diverged");
                            continue;
                        }
                        if (TryDmRetailPayment(member.Layer, offer, out _) || TryDmRetailPayment(exact.Layer, offer, out _))
                            throw new InvalidOperationException("Mixed savings crossed hardware threshold");
                    }
                }
#endif
                Action<DmExposureOffer, long, long> observeWalletBlock = !useOnly && !contentOnly && country?.Month == active.Month
                    ? (offer, start, count) => RecordDmUnitWalletBlock(active, matching, offer, start, count)
                    : null;
                long countInProfile = exact.Layer.Count;
                for (int i = 1; i < matching.Count; i++) countInProfile = checked(countInProfile + matching[i].Layer.Count);
#if DEBUG
                if (timing != null) timing.Households += countInProfile;
#endif
                var result = DecideDmRetailProfile(active, exact, DmExposurePools.Key(key.Id, id),
                    countInProfile, round, useOnly, contentOnly, candidates, reference ? null : preferences,
                    reference ? null : expectations, observeWalletBlock, reference ? null : productTrust
#if DEBUG
                    , timing, reference, checkPreference
#endif
                    );
#if DEBUG
                var commitStart = timing == null ? default : DmExposureDecision.RetailProfileTiming.Start();
#endif
                retail.RepresentativeDecisions++;
                if (!useOnly)
                    RecordDmRetailShelfSamples(active, exact.Group, exact.Layer, result);
                actions.Clear();
                foreach (var entry in result.Actions) if (entry.Count > 0) actions.Add(entry);
#if DEBUG
                if (measureDemand) foreach (var entry in actions)
                {
                    if (entry.Kind == DmExposureActionKind.Purchase) purchaseCount += entry.Count;
                    if (entry.Kind == DmExposureActionKind.Save) saveCount += entry.Count;
                    if (entry.Kind == DmExposureActionKind.Bundle) bundleCount += entry.Count;
                }
#endif
                int cursor = 0, used = 0;
                bool boundedProfile = bounded && exact.Group.PurposeId == "household";
                if (!boundedProfile && batch != null && actions.Count > 0)
                {
                    int length = checked(matching.Count + actions.Count);
                    if (length > sizes.Length) { sizes = new long[length]; cuts = new DmExposureDecision.Slice[length]; }
                    for (int j = 0; j < matching.Count; j++) sizes[j] = matching[j].Layer.Count;
                    for (int j = 0; j < actions.Count; j++) sizes[matching.Count+j] = actions[j].Count;
                    used = batch(ref sizes[0], matching.Count, actions.Count, ref cuts[0], cuts.Length);
                    if (used <= 0) throw new InvalidOperationException("Invalid native retail partition");
                    if (!DmExposureDecision.VerifySlices)
                    {
                        while (cursor < used)
                        {
                            int memberIndex = cuts[cursor].Member;
                            int first = cursor;
                            do { ++cursor; } while (cursor < used && cuts[cursor].Member == memberIndex);
#if DEBUG
                            if (timing != null) timing.AppliedSlices += cursor - first;
#endif
                            ApplyOrderedDmRetailActions(active, matching[memberIndex], null, round, reference ? null : layerIndices,
                                actions, cuts.AsSpan(first, cursor - first));
                        }
                    }
                }
                if (boundedProfile || batch == null || used == 0 || DmExposureDecision.VerifySlices)
                {
                    int memberOrdinal = -1;
                    int index = 0;
                    long left = actions.Count == 0 ? 0 : actions[0].Count;
                    // DecideWithCandidates supplies Kind/ordinal ID order. Allocation preserves that order.
                    foreach (var member in matching)
                    {
                        ++memberOrdinal;
                        long count = member.Layer.Count;
                        allocated.Clear();
                        while (count > 0 && index < actions.Count)
                        {
                            var action = actions[index];
                            long take = Math.Min(left, count);
                            if (!boundedProfile && batch != null && (cursor >= used || cuts[cursor].Member != memberOrdinal ||
                                cuts[cursor].Offset != member.Layer.Count - count || cuts[cursor].Remaining != count - take ||
                                cuts[cursor].Action != index || cuts[cursor++].Count != take))
                                throw new InvalidOperationException("Native retail partition mismatch");
                            allocated.Add((action, take));
                            left -= take;
                            count -= take;
                            if (left == 0 && ++index < actions.Count) left = actions[index].Count;
                        }
                        if (count != 0) throw new InvalidOperationException("Country retail actions do not cover the household layer");
#if DEBUG
                        if (timing != null) timing.AppliedSlices += allocated.Count;
#endif
                        if (boundedProfile) ApplyBoundedDmRetailActions(active, member, allocated, round, layerIndices, budget);
                        else ApplyOrderedDmRetailActions(active, member, allocated, round, reference ? null : layerIndices);
                    }
                    if (cursor != used) throw new InvalidOperationException("Excess native retail partitions");
                    if (index != actions.Count) throw new InvalidOperationException("Country retail allocated excess actions");
                }
                actions.Clear();
                allocated.Clear();
#if DEBUG
                timing?.Commit.Finish(commitStart);
                if (timing != null) groupStart = DmExposureDecision.RetailProfileTiming.Start();
#endif
            }
        }
#if DEBUG
        if (bands) Godot.GD.Print($"BANDS PASS month={active.Month} mixed={mixed}");
        if (saturated) Godot.GD.Print($"SATURATED month={active.Month} capped={capped}");
        if (checkPreference) Godot.GD.Print($"PREFERENCE CHECK month={active.Month} round={round} keys={preferences.Count}");
        if (measureDemand) Godot.GD.Print($"DEMAND month={active.Month} round={round} offers={seenOffers.Count} buy={purchaseCount} bundle={bundleCount} save={saveCount}");
        if (timing != null) {
            Godot.GD.Print($"RETAIL GC month={active.Month} round={round} pauseMs={(GC.GetTotalPauseDuration()-pauseBeforeRetail).TotalMilliseconds:F1}");
            if (timing.NativeCalls > 0) Godot.GD.Print($"NATIVE BENCH calls={timing.NativeCalls} emptyMs={timing.EmptyTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F1} sampleMs={timing.NativeTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency:F1}");
            timing.Group.Ticks -= timing.ProfileKeys.Ticks;
            timing.Group.Bytes -= timing.ProfileKeys.Bytes;
            QueueRetailTiming(active.Month, round, useOnly, contentOnly, reference, timing);
        }
#endif

        void Add(DmRetailLayer buyer, string market, string representative,
            DmCountryComputerAccess access = DmCountryComputerAccess.Unknown, long? unit = null)
        {
            var key = (market, representative, access, unit);
            if (!representatives.TryGetValue(key, out var members)) representatives.Add(key, members = new());
            members.Add(buyer);
        }
    }

#if DEBUG
    private void QueueRetailTiming(int month, int round, bool useOnly, bool contentOnly, bool reference,
        DmExposureDecision.RetailProfileTiming timing)
    {
        PublishAfterMonth(() => {
            if (Kernel.Month != month || Kernel.InFlight != null) return;
            var stages = new[] { timing.Prepare, timing.ProfileKeys, timing.Group, timing.Pull, timing.Observe, timing.Choose,
                timing.CandidateFilter, timing.DeviceMotivation, timing.PositiveSort, timing.ChoiceSeed, timing.Commit };
            Godot.GD.Print("DM_RETAIL_REPRESENTATIVE_TIMING " + JsonSerializer.Serialize(new {
                month, round, useOnly, contentOnly, reference,
                timing.BuyerLayers, timing.Representatives, timing.ProfileKeyCalls, timing.Profiles, timing.Candidates,
                candidateQuotes = timing.Quotes, timing.Intervals, timing.Choices, timing.MatchingLayers, timing.AppliedSlices, timing.Households,
                stages = stages.Select(stage => new { stage = stage.Name,
                    ms = stage.Ticks * (1000d / System.Diagnostics.Stopwatch.Frequency), allocatedBytes = stage.Bytes })
            }));
        });
    }
#endif

    private sealed class DmRetailActivityQuoteBlock
    {
        internal DmRetailOffer[] Offers { get; }
        private readonly Dictionary<DmUnitCashUse, long> _minimum = new();
        private readonly bool _hasHardware;

        internal DmRetailActivityQuoteBlock(DmRetailOffer[] offers)
        {
            Offers = offers;
            foreach (var offer in offers)
            {
                var use = DmRetailCashUse(offer);
                if (!_minimum.TryGetValue(use, out long min) || offer.UnitMinor < min) _minimum[use] = offer.UnitMinor;
                _hasHardware |= offer.Kind == DmExposureProductKind.Hardware;
            }
        }

        internal bool CanContainAction(DmCohortLayer layer, bool canSave)
        {
            if (canSave && _hasHardware) return true;
            foreach (var (use, price) in _minimum)
            {
                long savings = use == DmUnitCashUse.Hardware ? layer.HardwareSavingsMinor : 0;
                long cash = DmUnitCash.Available(layer, use);
                if (cash < 0 || savings < 0 || price < 0 || price - Math.Min(savings, price) <= cash) return true;
            }
            return false;
        }
    }

    private bool DmRetailCanAct(DmCoreMonth active, DmRetailLayer buyer, int round, DmRetailActivityQuoteBlock[] blocks,
        Dictionary<DmRetailOffer, DmExposureBlock> emptyRights)
    {
        var layer = buyer.Layer;
        if (layer.TimeMinutes >= DmRetailPlayMinutes && layer.HasEntitlements && layer.Entitlements.Values.Any(right =>
            DmRetailOwnedOffer(buyer.Group, right) is { ActualQuality: not null } offer && DmRetailCompatible(layer, offer) &&
            DmCohortService.HasLicense(layer, right.LicenseId, DmRetailSeat, active.Month) == DmCohortEligibility.Yes)) return true;
        if (blocks == null || layer.Attention <= 0 || buyer.Group.CurrencyId != DmRetailCurrency) return false;

        bool canSave = round == 0 && layer.HardwareSavingRoomMinor > 0;
        bool share = emptyRights != null && layer.RightsComplete && !layer.HasDevices && !layer.HasEntitlements &&
            !layer.HasUnverifiedLicenseIds && !layer.HasHistory && !layer.HasHistoryClusters;
        foreach (var block in blocks)
        {
#if DEBUG
            var diagnostics = active.Retail.Diagnostics;
            if (diagnostics != null) diagnostics.ActivityQuoteBlocks++;
#endif
            if (!block.CanContainAction(layer, canSave))
            {
#if DEBUG
                if (diagnostics != null) diagnostics.ActivityQuoteBlocksSkipped++;
#endif
                continue;
            }
            foreach (var offer in block.Offers)
            {
#if DEBUG
                if (diagnostics != null) diagnostics.ActivityQuoteRows++;
#endif
                if (active.Retail.ClosedGames.Contains(offer.ProductId)) continue;
                bool canSaveForOffer = canSave && offer.Kind == DmExposureProductKind.Hardware;
                if (!canSaveForOffer && !TryDmRetailPayment(layer, offer, out _)) continue;
                // Payment was checked for this layer, or the household may save toward the item.
                // Only cache non-financial restrictions for the same offer in this decision pass.
                DmExposureBlock blocked;
                if (!share) blocked = DmRetailEligibility(layer, offer, active.Month, paymentKnownAffordable: !canSaveForOffer).Block;
                else if (!emptyRights.TryGetValue(offer, out blocked)) {
                    blocked = DmRetailEligibility(layer, offer, active.Month, paymentKnownAffordable: true).Block;
                    emptyRights.Add(offer, blocked);
                }
                if (canSaveForOffer) blocked &= ~DmExposureBlock.Wallet;
                if (blocked == DmExposureBlock.None) return true;
            }
        }
        return false;
    }

    private static List<(long Start, long End)> MergeDmRetailViewRanges(List<(long Start, long End)> ranges)
    {
        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        var merged = new List<(long Start, long End)>();
        foreach (var range in ranges)
        {
            if (merged.Count > 0 && range.Start <= merged[^1].End)
                merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, range.End));
            else merged.Add(range);
        }
        return merged;
    }

    private static bool DmRetailViewCovers(List<(long Start, long End)> ranges, long unit)
    {
        int low = 0, high = ranges.Count;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            var range = ranges[middle];
            if (unit < range.Start) high = middle;
            else if (unit > range.End) low = middle + 1;
            else return true;
        }
        return false;
    }

    private static string WriteRetailProfileKey(DmRetailLayer buyer, System.Buffers.ArrayBufferWriter<byte> bytes, Utf8JsonWriter writer, long savings)
    {
        var (group, layer) = (buyer.Group, buyer.Layer);
        bytes.ResetWrittenCount();
        writer.Reset(bytes);
        writer.WriteStartObject();
        writer.WriteString("ClassId", group.ClassId);
        writer.WriteString("CurrencyId", group.CurrencyId);
        writer.WriteString("PurposeId", group.PurposeId);
        writer.WriteString("HardConstraintId", group.HardConstraintId);
        writer.WriteNumber("WalletMinor", layer.WalletMinor);
        writer.WriteNumber("LockedMinor", layer.LockedMinor);
        writer.WritePropertyName("CashByUse");
        JsonSerializer.Serialize(writer, layer.CashByUse);
        writer.WriteNumber("HardwareSavingsMinor", savings);
        writer.WriteNumber("HardwareSavingsPendingMinor", layer.HardwareSavingsPendingMinor);
        writer.WriteNumber("HardwareSavingRoomMinor", layer.HardwareSavingRoomMinor);
        writer.WriteNumber("TimeMinutes", layer.TimeMinutes);
        writer.WriteNumber("Attention", layer.Attention);
        writer.WriteBoolean("DevicesComplete", layer.DevicesComplete);
        writer.WriteBoolean("RightsComplete", layer.RightsComplete);
        writer.WriteStartArray("Devices");
        if (layer.HasDevices) foreach (var pair in layer.Devices.OrderBy(p => p.Key, DmRetailOrdinal)) JsonSerializer.Serialize(writer, pair);
        writer.WriteEndArray();
        writer.WriteStartArray("Entitlements");
        if (layer.HasEntitlements) foreach (var pair in layer.Entitlements.OrderBy(p => p.Key, DmRetailOrdinal)) JsonSerializer.Serialize(writer, pair);
        writer.WriteEndArray();
        writer.WriteStartArray("Unverified");
        if (layer.HasUnverifiedLicenseIds) foreach (string id in layer.UnverifiedLicenseIds.Order(DmRetailOrdinal)) writer.WriteStringValue(id);
        writer.WriteEndArray();
        writer.WriteStartArray("Historical");
        if (layer.HasHistory || layer.HasHistoryClusters)
            foreach (string id in layer.History.Keys.Concat(layer.HistoryClusters.SelectMany(c => c.Buckets.SelectMany(b => b.SkuIds)))
                .Distinct(DmRetailOrdinal).Order(DmRetailOrdinal)) writer.WriteStringValue(id);
        writer.WriteEndArray();
        writer.WriteStartArray("Fatigue");
        if (layer.HasCategories) foreach (var pair in layer.Categories.OrderBy(p => p.Key, DmRetailOrdinal))
        {
            writer.WriteStartObject();
            writer.WriteString("Key", pair.Key);
            writer.WriteNumber("Fatigue", pair.Value.Fatigue);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartArray("Products");
        if (layer.HasProducts) foreach (var pair in layer.Products.OrderBy(p => p.Key, DmRetailOrdinal))
        {
            writer.WriteStartObject();
            writer.WriteString("Key", pair.Key);
            writer.WriteNumber("LastUseMonth", pair.Value.LastUseMonth);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(bytes.WrittenSpan, digest);
        string key = Convert.ToHexString(digest);
#if DEBUG
        if (DmExposureDecision.VerifySlices && key != DmRetailProfileKey(buyer, savings)) throw new InvalidOperationException("Retail profile digest mismatch");
#endif
        return key;
    }

#if DEBUG
    private static string DmRetailProfileKey(DmRetailLayer buyer, long? savings = null)
    {
        var (group, layer) = (buyer.Group, buyer.Layer);
        var profile = JsonSerializer.SerializeToUtf8Bytes(new
        {
            group.ClassId, group.CurrencyId, group.PurposeId, group.HardConstraintId,
            layer.WalletMinor, layer.LockedMinor, layer.CashByUse, HardwareSavingsMinor = savings ?? layer.HardwareSavingsMinor, layer.HardwareSavingsPendingMinor,
            layer.HardwareSavingRoomMinor,
            layer.TimeMinutes, layer.Attention, layer.DevicesComplete, layer.RightsComplete,
            Devices = layer.Devices.OrderBy(row => row.Key, DmRetailOrdinal),
            Entitlements = layer.Entitlements.OrderBy(row => row.Key, DmRetailOrdinal),
            Unverified = layer.UnverifiedLicenseIds.OrderBy(id => id, DmRetailOrdinal),
            Historical = layer.History.Keys.Concat(layer.HistoryClusters.SelectMany(c => c.Buckets.SelectMany(b => b.SkuIds)))
                .Distinct(DmRetailOrdinal).OrderBy(id => id, DmRetailOrdinal),
            Fatigue = layer.Categories.OrderBy(row => row.Key, DmRetailOrdinal).Select(row => new { row.Key, row.Value.Fatigue }),
            Products = layer.Products.OrderBy(row => row.Key, DmRetailOrdinal).Select(row => new { row.Key, row.Value.LastUseMonth })
        });
        return Convert.ToHexString(SHA256.HashData(profile));
    }
#endif
}
