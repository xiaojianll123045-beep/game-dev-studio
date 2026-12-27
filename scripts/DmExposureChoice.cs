using System;
using System.Collections.Generic;
using System.Linq;

public static partial class DmExposureDecision
{
    private static void Observe(DmExposurePools pools, DmExposureBuyer buyer, int round, Candidate item,
        Func<DmExposureOffer, DmExposureEligibility> liveCheck, Action<DmExposureOffer, long, long> observeWalletBlock,
        bool reference, ref DmExposureOrderOption[] eligibleScratch)
    {
        var exposure = reference ? item.PulledQuotes.OrderBy(row => row.ViewPlatformId != null).ThenByDescending(row => row.Coverage)
            .ThenBy(row => row.Offer.OfferId, StringComparer.Ordinal).First() : SelectExposure(item.Quotes);
        item.ExposureOffer = exposure.Offer;
        item.PublicReach = exposure.ViewPlatformId == null;
        double attention = Unit(buyer.Attention);
        item.Fit = Unit(buyer.Fit?.Invoke(exposure.Offer) ?? 0.5);
        item.Fatigue = Unit(buyer.Fatigue?.Invoke(exposure.Offer) ?? 0);
        double notice = buyer.KnowsProduct?.Invoke(exposure.Offer.ProductId) == true
            ? 1 : SourceNotice(exposure.Source) * exposure.Offer.ReachAppeal;
        var draw = pools.ObservationSeeds;
        bool native = !reference && ObserveNative != null && item.Scope != null;
        if (native)
        {
            draw.ReachChance = attention * exposure.Coverage;
            draw.NoticeChance = notice;
            draw.Fit = item.Fit; draw.Fatigue = item.Fatigue;
            draw.Value = exposure.Offer.ExpectedValue; draw.Trust = exposure.Offer.TrustMultiplier;
            var observe = round > 0 && ObserveFollowup != null ? ObserveFollowup : ObserveNative;
            if (observe(ref draw, buyer.Count, item.Scope, item.Scope.Length) != 1)
                throw new InvalidOperationException("Invalid native observation");
        }
        if (!native || VerifySlices)
        {
            item.Reached = Draw("reach", buyer.Count, attention * exposure.Coverage);
            item.Aware = Draw("awareness", item.Reached, notice);
            item.Considered = Draw("consider", item.Aware, Unit((0.1 + 0.45 * item.Fit + 0.45 * exposure.Offer.ExpectedValue)
                * (1 - 0.65 * item.Fatigue) * Math.Clamp(exposure.Offer.TrustMultiplier, 0.3, 1.4)));
            if (item.Reached != 0) item.Start = new DmExposureRandom(pools.Seed("consider-position", buyer, round, item.Scope)).Below(buyer.Count);
            if (native && (draw.Reached != item.Reached || draw.Aware != item.Aware || draw.Considered != item.Considered || draw.Start != item.Start))
                throw new InvalidOperationException("Native observation mismatch");
        }
        else
        {
            item.Reached = draw.Reached; item.Aware = draw.Aware;
            item.Considered = draw.Considered; item.Start = draw.Start;
        }
        if (item.Reached == 0) return;
        var eligible = reference ? new List<DmExposureOrderOption>() : null;
        int eligibleCount = 0;
        foreach (var quote in item.Quotes)
        {
            bool saveQuote = quote == exposure && quote.Offer.Kind == DmExposureProductKind.Hardware && quote.Offer.OnSale;
            if (item.Considered == 0 && !saveQuote) continue;
            var block = Precheck(quote.Offer, buyer);
            var liveBlock = liveCheck(quote.Offer).Block;
            block |= liveBlock;
            if (saveQuote && (block & ~(DmExposureBlock.Wallet | DmExposureBlock.Time | DmExposureBlock.Stock)) == DmExposureBlock.None)
                item.SaveTargetOfferId = quote.Offer.OfferId;
            if (item.Considered == 0) continue;
            if (observeWalletBlock != null && quote.Offer.Kind == DmExposureProductKind.Hardware &&
                quote.Offer.PlatformId == nameof(Platform.PC) && liveBlock == DmExposureBlock.Wallet && block == DmExposureBlock.Wallet)
            {
                long first = Math.Min(item.Considered, buyer.Count - item.Start);
                observeWalletBlock(quote.Offer, item.Start, first);
                if (first < item.Considered) observeWalletBlock(quote.Offer, 0, item.Considered - first);
            }
            if (block == DmExposureBlock.None)
            {
                var option = new DmExposureOrderOption(quote.Offer);
                if (reference) eligible.Add(option);
                else
                {
                    if (eligibleScratch == null || eligibleScratch.Length < item.Quotes.Length)
                        eligibleScratch = new DmExposureOrderOption[item.Quotes.Length];
                    int index = eligibleCount++;
                    // Insert after equal keys to match LINQ’s stable ordering.
                    while (index > 0 && CompareOptions(option, eligibleScratch[index - 1]) < 0)
                    {
                        eligibleScratch[index] = eligibleScratch[index - 1];
                        index--;
                    }
                    eligibleScratch[index] = option;
                }
            }
            else item.Block |= block;
        }
        if (reference) item.Options = SortOptions(eligible);
        else if (eligibleCount > 0) item.Options = eligibleScratch.AsSpan(0, eligibleCount).ToArray();
        if (item.Options.Length > 0) item.Block = DmExposureBlock.None;

        long Draw(string lane, long count, double p)
        {
            var random = new DmExposureRandom(pools.Seed(lane, buyer, round, item.Scope));
            return random.Binomial(count, p);
        }
    }

    private static DmExposureListing SelectExposure(ReadOnlySpan<DmExposureListing> quotes)
    {
        var best = quotes[0];
        foreach (var quote in quotes[1..])
        {
            int order = (quote.ViewPlatformId != null).CompareTo(best.ViewPlatformId != null);
            if (order == 0) order = best.Coverage.CompareTo(quote.Coverage);
            if (order == 0) order = StringComparer.Ordinal.Compare(quote.Offer.OfferId, best.Offer.OfferId);
            if (order < 0) best = quote;
        }
        return best;
    }

    private static int CompareOptions(DmExposureOrderOption left, DmExposureOrderOption right)
    {
        double leftValue = left.Offer.ExpectedValue * Math.Clamp(left.Offer.TrustMultiplier, 0, 4);
        double rightValue = right.Offer.ExpectedValue * Math.Clamp(right.Offer.TrustMultiplier, 0, 4);
        int order = rightValue.CompareTo(leftValue);
        if (order == 0) order = left.PriceMinor.CompareTo(right.PriceMinor);
        if (order == 0) order = StringComparer.Ordinal.Compare(left.Offer.OfferId, right.Offer.OfferId);
        return order;
    }

    private static DmExposureBlock Precheck(DmExposureOffer offer, DmExposureBuyer buyer, bool checkResources = true)
    {
        var block = offer.OnSale ? DmExposureBlock.None : DmExposureBlock.NotForSale;
        var target = new DmExposureTarget(offer.LicenseScopeId, buyer.SeatId);
        if (offer.Kind == DmExposureProductKind.Renewal)
        {
            if (buyer.CanRenew?.Invoke(target) != true) block |= DmExposureBlock.Prerequisite;
        }
        else if ((offer.BlocksDuplicate || offer.Kind is DmExposureProductKind.Content or DmExposureProductKind.Software or
            DmExposureProductKind.OperatingSystem or DmExposureProductKind.Expansion) && buyer.Owns?.Invoke(target) == true)
            block |= DmExposureBlock.AlreadyOwned;
        if (checkResources && WalletPrice(offer, buyer) > buyer.WalletMinor) block |= DmExposureBlock.Wallet;
        if (checkResources && offer.UseMinutes > buyer.Minutes) block |= DmExposureBlock.Time;
        return block;
    }

    private static long WalletPrice(DmExposureOffer offer, DmExposureBuyer buyer) =>
        offer.Kind == DmExposureProductKind.Hardware
            ? offer.PriceMinor - Math.Min(offer.PriceMinor, buyer.HardwareSavingsMinor)
            : offer.PriceMinor;

    private static ActionTotal[] BuildBundles(Candidate[] candidates, DmExposureBuyer buyer, DmExposureSettings settings,
        Func<DmExposureOrderOption, DmExposureEligibility> check)
    {
        if (check == null || settings.MaxBundles == 0) return Array.Empty<ActionTotal>();
        var hardware = candidates.Where(item => item.Considered > 0 && item.Offer.Kind == DmExposureProductKind.Hardware).ToArray();
        var content = candidates.Where(item => item.Considered > 0 && item.PublicReach && IsDeviceContent(item.Offer)).ToArray();
        var bundles = new List<ActionTotal>();
        foreach (var device in hardware)
        foreach (var title in content.OrderByDescending(Interest).ThenBy(item => item.Scope, StringComparer.Ordinal))
        {
            var options = new List<DmExposureOrderOption>();
            foreach (var deviceQuote in device.Quotes)
            foreach (var titleQuote in title.Quotes)
            {
                var machine = deviceQuote.Offer;
                var work = titleQuote.Offer;
                if (machine.Kind != DmExposureProductKind.Hardware || !IsDeviceContent(work) ||
                    titleQuote.ViewPlatformId != null || !DeviceMatches(machine, work) || HasDevice(buyer, work) ||
                    (Precheck(machine, buyer, checkResources: false) | Precheck(work, buyer, checkResources: false)) != DmExposureBlock.None ||
                    machine.PriceMinor > long.MaxValue - work.PriceMinor ||
                    WalletPrice(machine, buyer) > buyer.WalletMinor - work.PriceMinor || machine.UseMinutes > buyer.Minutes - work.UseMinutes) continue;
                var option = new DmExposureOrderOption(machine, work);
                if (check(option).Eligible) options.Add(option);
            }
            if (options.Count == 0) continue;
            bundles.Add(new(DmExposurePools.Key("bundle", device.Scope, title.Scope), DmExposureActionKind.Bundle,
                device, SortOptions(options, settings.QuoteAlternatives), included: title));
            if (bundles.Count == settings.MaxBundles) return bundles.ToArray();
        }
        return bundles.ToArray();
    }

    private static DmExposureOrderOption[] SortOptions(IEnumerable<DmExposureOrderOption> options, int limit = int.MaxValue) =>
        options.OrderByDescending(option => option.Offer.ExpectedValue * Math.Clamp(option.Offer.TrustMultiplier, 0, 4))
            .ThenBy(option => option.PriceMinor).ThenBy(option => option.Offer.OfferId, StringComparer.Ordinal)
            .ThenBy(option => option.IncludedOffer?.OfferId, StringComparer.Ordinal).Take(limit).ToArray();

    private static readonly Dictionary<string, double> NoDeviceMotivation = new(StringComparer.Ordinal);

    private static Dictionary<string, double> DeviceMotivation(DmExposureBuyer buyer, DmExposureSettings settings, Candidate[] active)
    {
        // No content can motivate a device purchase. Preserve custom DeviceNeed callback order.
        if (buyer.DeviceNeed == null && !Array.Exists(active, static item => item.PublicReach && IsDeviceContent(item.Offer)))
            return NoDeviceMotivation;
        var result = new Dictionary<string, double>(StringComparer.Ordinal);
        var works = active.Where(item => item.PublicReach && IsDeviceContent(item.Offer) && Interest(item) > 0)
            .SelectMany(item => item.PulledQuotes.Where(row => row.ViewPlatformId == null && IsDeviceContent(row.Offer))
                .Select(row => (Offer: row.Offer, Interest: Interest(item)))).ToArray();
        var devices = active.Where(item => item.Offer.Kind == DmExposureProductKind.Hardware)
            .SelectMany(item => item.PulledQuotes.Select(quote => quote.Offer))
            .Where(offer => !string.IsNullOrEmpty(offer.PlatformId)).DistinctBy(DeviceKey);
        foreach (var device in devices)
        {
            bool upgrade = Unit(buyer.DeviceNeed?.Invoke(device) ?? 0) > 0;
            var series = new HashSet<string>(StringComparer.Ordinal);
            var overlap = new HashSet<string>(StringComparer.Ordinal);
            double sum = 0, marginal = 1;
            foreach (var item in works.Where(item => DeviceMatches(device, item.Offer) && (upgrade || !HasDevice(buyer, item.Offer)))
                .OrderByDescending(item => item.Interest).ThenBy(item => item.Offer.OfferId, StringComparer.Ordinal))
            {
                string seriesKey = item.Offer.SeriesId ?? item.Offer.ProductId;
                string audienceKey = item.Offer.AudienceOverlapId;
                if (series.Contains(seriesKey) || (!string.IsNullOrEmpty(audienceKey) && overlap.Contains(audienceKey))) continue;
                series.Add(seriesKey);
                if (!string.IsNullOrEmpty(audienceKey)) overlap.Add(audienceKey);
                sum += marginal * item.Interest;
                marginal *= settings.DeviceInterestDecay;
                if (sum >= settings.DeviceInterestCap) break;
            }
            if (sum > 0) result.Add(DeviceKey(device), Math.Min(sum, settings.DeviceInterestCap));
        }
        return result;
    }

    private sealed class DeviceMotivationScratch
    {
        internal readonly Dictionary<string, double> Result = new(StringComparer.Ordinal);
        internal readonly List<(DmExposureOffer Offer, double Interest, int Index)> Works = new(), Matching = new();
        internal readonly HashSet<string> Devices = new(StringComparer.Ordinal), Series = new(StringComparer.Ordinal),
            Overlap = new(StringComparer.Ordinal);
        private Dictionary<DmExposureOffer, string> deviceKeys;

        internal string Key(DmExposureOffer offer)
        {
            if (!HasDeviceConstraint(offer)) return offer.PlatformId;
            var keys = deviceKeys ??= new(ReferenceEqualityComparer.Instance);
            if (!keys.TryGetValue(offer, out string key))
            {
                key = DeviceKey(offer);
                keys.Add(offer, key);
            }
            return key;
        }
    }

    private static readonly Comparison<(DmExposureOffer Offer, double Interest, int Index)> DeviceWorkOrder =
        static (left, right) =>
        {
            int interest = right.Interest.CompareTo(left.Interest);
            if (interest != 0) return interest;
            int id = StringComparer.Ordinal.Compare(left.Offer.OfferId, right.Offer.OfferId);
            return id != 0 ? id : left.Index.CompareTo(right.Index);
        };

    private static Dictionary<string, double> DeviceMotivationWithScratch(DmExposureBuyer buyer, DmExposureSettings settings,
        ReadOnlySpan<Candidate> active, ref DeviceMotivationScratch scratch)
    {
        if (buyer.DeviceNeed == null)
        {
            bool publicContent = false;
            foreach (var item in active)
                if (item.PublicReach && IsDeviceContent(item.Offer))
                {
                    publicContent = true;
                    break;
                }
            if (!publicContent) return NoDeviceMotivation;
        }

        var state = scratch ??= new();
        state.Result.Clear();
        state.Works.Clear();
        state.Devices.Clear();
        foreach (var item in active)
        {
            if (!item.PublicReach || !IsDeviceContent(item.Offer)) continue;
            double interest = Interest(item);
            if (interest <= 0) continue;
            foreach (var quote in item.Quotes)
                if (quote.ViewPlatformId == null && IsDeviceContent(quote.Offer))
                    state.Works.Add((quote.Offer, interest, state.Works.Count));
        }

        // Keep first-seen device order and evaluate callbacks before sorting, as in the reference.
        foreach (var item in active)
        {
            if (item.Offer.Kind != DmExposureProductKind.Hardware) continue;
            foreach (var quote in item.Quotes)
            {
                var device = quote.Offer;
                if (string.IsNullOrEmpty(device.PlatformId)) continue;
                string key = state.Key(device);
                if (!state.Devices.Add(key)) continue;
                bool upgrade = Unit(buyer.DeviceNeed?.Invoke(device) ?? 0) > 0;
                state.Matching.Clear();
                foreach (var work in state.Works)
                    if (DeviceMatches(device, work.Offer) && (upgrade || !HasDevice(buyer, work.Offer)))
                        state.Matching.Add(work);
                state.Matching.Sort(DeviceWorkOrder);

                state.Series.Clear();
                state.Overlap.Clear();
                double sum = 0, marginal = 1;
                foreach (var work in state.Matching)
                {
                    string series = work.Offer.SeriesId ?? work.Offer.ProductId;
                    string audience = work.Offer.AudienceOverlapId;
                    if (state.Series.Contains(series) || (!string.IsNullOrEmpty(audience) && state.Overlap.Contains(audience))) continue;
                    state.Series.Add(series);
                    if (!string.IsNullOrEmpty(audience)) state.Overlap.Add(audience);
                    sum += marginal * work.Interest;
                    marginal *= settings.DeviceInterestDecay;
                    if (sum >= settings.DeviceInterestCap) break;
                }
                if (sum > 0) state.Result.Add(key, Math.Min(sum, settings.DeviceInterestCap));
            }
        }
        return state.Result;
    }

    private static double DevicePull(DmExposureBuyer buyer, DmExposureOffer offer, Dictionary<string, double> motivation,
        DeviceMotivationScratch scratch) =>
        offer.Kind == DmExposureProductKind.Hardware && !string.IsNullOrEmpty(offer.PlatformId)
            ? (motivation.Count == 0 ? 0 : motivation.GetValueOrDefault(scratch == null ? DeviceKey(offer) : scratch.Key(offer)))
                + Unit(buyer.DeviceNeed?.Invoke(offer) ?? 0) : 0;

    // Output motivation uses the exact device identity. A category-only device keeps its plain platform key.
    public static string DeviceKey(DmExposureOffer offer) =>
        HasDeviceConstraint(offer) ? DmExposurePools.Key(offer.PlatformId, offer.HardwareId, offer.SystemId,
            DmExposurePools.Number(offer.SystemMajor)) : offer.PlatformId;

    private static bool HasDeviceConstraint(DmExposureOffer offer) =>
        !string.IsNullOrEmpty(offer.HardwareId) || !string.IsNullOrEmpty(offer.SystemId) || offer.SystemMajor > 0;

    private static bool HasDevice(DmExposureBuyer buyer, DmExposureOffer work) =>
        buyer.HasCompatibleDevice?.Invoke(work) ?? (!HasDeviceConstraint(work) && buyer.HasUsableDevice?.Invoke(work.PlatformId) == true);

    private static bool DeviceMatches(DmExposureOffer machine, DmExposureOffer work) =>
        !string.IsNullOrEmpty(machine.PlatformId) && machine.PlatformId == work.PlatformId &&
        (string.IsNullOrEmpty(work.HardwareId) || work.HardwareId == machine.HardwareId) &&
        (string.IsNullOrEmpty(work.SystemId) || work.SystemId == machine.SystemId) &&
        (work.SystemMajor == 0 || work.SystemMajor == machine.SystemMajor);

    private static bool IsDeviceContent(DmExposureOffer offer) => !string.IsNullOrEmpty(offer.PlatformId) &&
        offer.Kind is DmExposureProductKind.Content or DmExposureProductKind.Software;

    private static double Interest(Candidate item) =>
        Unit(item.Offer.ExpectedValue * (0.4 + 0.6 * item.Fit) * (1 - 0.7 * item.Fatigue) * item.Offer.TrustMultiplier);

    private static double PurchaseWeight(DmExposureBuyer buyer, Candidate candidate, DmExposureOrderOption order, double pull)
    {
        long ordinarySpend = WalletPrice(order.Offer, buyer) + (order.IncludedOffer?.PriceMinor ?? 0);
        double walletCost = ordinarySpend / (double)Math.Max(1, buyer.WalletMinor);
        double timeCost = order.Minutes / (double)Math.Max(1, buyer.Minutes);
        double trust = Math.Clamp(order.Offer.TrustMultiplier, 0, 4);
        if (trust == 0) return 0;
        if (Tendency != null) return Tendency(order.Offer.ExpectedValue, candidate.Fit, pull, candidate.Fatigue, walletCost, timeCost, trust);
        double utility = 2.1 * order.Offer.ExpectedValue + 1.0 * candidate.Fit + 1.8 * pull - 1.5
            - 1.4 * candidate.Fatigue - 1.8 * walletCost - 0.8 * timeCost;
        return trust * Math.Exp(Math.Clamp(utility, -8, 5));
    }

    private static IEnumerable<DmExposureAlternative> Alternatives(DmExposureBuyer buyer, DmExposureSettings settings,
        IEnumerable<DmExposureAlternative> alternatives)
    {
        var accepted = new HashSet<string>(StringComparer.Ordinal);
        var usedKinds = new HashSet<DmExposureActionKind>();
        foreach (var option in (alternatives ?? Array.Empty<DmExposureAlternative>()).Take(settings.MaxOtherActions))
        {
            if (option == null || string.IsNullOrWhiteSpace(option.Id) || option.Id.StartsWith("dm/default/", StringComparison.Ordinal) ||
                !DmExposurePools.ValidWeight(option.Weight) || option.Minutes < 0 || option.Minutes > buyer.Minutes ||
                option.PriceMinor < 0 || option.PriceMinor > buyer.WalletMinor) continue;
            if (option.Kind == DmExposureActionKind.Use)
            {
                if (option.PriceMinor != 0 || option.Minutes == 0 || !DmExposurePools.ValidOffer(option.OwnedOffer) ||
                    buyer.Owns?.Invoke(new(option.OwnedOffer.LicenseScopeId, buyer.SeatId)) != true ||
                    !string.IsNullOrEmpty(option.OwnedOffer.PlatformId) && !HasDevice(buyer, option.OwnedOffer)) continue;
            }
            else if (option.Kind is DmExposureActionKind.Wait or DmExposureActionKind.Save or DmExposureActionKind.NoConsumption)
            {
                if (option.Minutes != 0 || option.PriceMinor != 0) continue;
            }
            else if (option.Kind != DmExposureActionKind.OtherActivity) continue;
            if (!accepted.Add(option.Id)) continue;
            usedKinds.Add(option.Kind);
            yield return option;
        }
        if (!usedKinds.Contains(DmExposureActionKind.Wait)) yield return new("dm/default/wait", DmExposureActionKind.Wait, settings.DefaultWaitWeight);
        if (!usedKinds.Contains(DmExposureActionKind.Save)) yield return new("dm/default/save", DmExposureActionKind.Save, settings.DefaultSaveWeight);
        if (!usedKinds.Contains(DmExposureActionKind.NoConsumption))
            yield return new("dm/default/none", DmExposureActionKind.NoConsumption, settings.DefaultNoConsumptionWeight);
    }

    private static void Allocate(DmExposurePools pools, DmExposureBuyer buyer, int round, long start, long count, double share,
        List<(ActionTotal Action, double Weight)> choices)
    {
        foreach (var candidate in choices.Where(entry => entry.Action.Kind == DmExposureActionKind.Purchase)
            .Select(entry => entry.Action.Candidate)) candidate.Eligible += count;
        foreach (var candidate in choices.Where(entry => entry.Action.Kind == DmExposureActionKind.Bundle)
            .SelectMany(entry => new[] { entry.Action.Candidate, entry.Action.Included }).Where(item => item.Options.Length == 0).Distinct())
            candidate.Eligible += count;
        var positive = choices.Where(entry => entry.Weight > 0).OrderBy(entry => entry.Action.Kind)
            .ThenBy(entry => entry.Action.Id, StringComparer.Ordinal).ToArray();
        if (positive.Length == 0)
        {
            var fallback = choices.First(entry => entry.Action.Kind == DmExposureActionKind.NoConsumption).Action;
            fallback.Count += count;
            fallback.Probability += share;
            return;
        }
        // Suffix sums retain small trailing weights when a prior action is much more likely.
        var remainingWeights = new double[positive.Length];
        for (int i = positive.Length - 1; i >= 0; i--)
            remainingWeights[i] = positive[i].Weight + (i + 1 == positive.Length ? 0 : remainingWeights[i + 1]);
        long remaining = count;
        for (int i = 0; i < positive.Length; i++)
        {
            var (action, weight) = positive[i];
            var random = new DmExposureRandom(pools.Seed("choice", buyer, round, DmExposurePools.Number(start), action.Id));
            long take = i == positive.Length - 1 ? remaining : random.Binomial(remaining, Math.Min(1, weight / remainingWeights[i]));
            action.Count += take;
            action.Probability += share * (weight / remainingWeights[0]);
            remaining -= take;
            if (action.Kind == DmExposureActionKind.Bundle)
            {
                action.Candidate.BundleSelected += take;
                action.Included.BundleSelected += take;
            }
            if (action.Candidate != null) action.Candidate.Selected += take;
            if (action.Included != null) action.Included.Selected += take;
        }
    }

    private static double Unit(double value) => double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);

    private static double SourceNotice(DmExposureSource source) => source switch
    {
        DmExposureSource.Following => 1,
        DmExposureSource.Preference or DmExposureSource.Exhibition => 0.92,
        DmExposureSource.Social or DmExposureSource.PlatformRecommendation => 0.84,
        DmExposureSource.PhysicalShelf or DmExposureSource.PlatformStore => 0.76,
        DmExposureSource.Exploration => 0.62,
        _ => 0.70
    };
}
