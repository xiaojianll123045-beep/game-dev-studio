// Standalone host enum required by the linked exposure wallet callback.
internal enum Platform { PC }

internal static partial class Program
{
    private static DmExposureOffer Game(string offer, string scope, string platform, long price = 100) =>
        new(offer, "work", scope, "game", price) { PlatformId = platform, ExpectedValue = 1, ReachAppeal = 1 };
    private static DmExposureListing List(DmExposureOffer offer, DmExposureSource source = DmExposureSource.Advertisement) =>
        new(offer, "US", source) { Explore = false };
    private static DmExposureBuyer Buyer(long wallet) => new("households", "US", 1000, wallet, 180)
        { KnowsProduct = _ => true, Fit = _ => 1 };
    private static DmExposureEligibility Allow(DmExposureOffer _) => DmExposureEligibility.Allowed;

    private static void ExposureBounds()
    {
        var shared = Game("repeated", "shared", null);
        var listings = new List<DmExposureListing> { List(shared), List(shared, DmExposureSource.Media),
            List(shared, DmExposureSource.Social), List(Game("cold", "cold", null), DmExposureSource.Exploration) };
        var historical = Enumerable.Range(0, 2000).Select(i => List(Game($"old-{i}", $"old-{i}", null) with { OnSale = false }) with { VisibleThroughMonth = 8 }).ToArray();
        listings.AddRange(historical);
        listings.AddRange(Enumerable.Range(0, 40).Select(i => List(Game($"shelf-{i}", $"shelf-{i}", null), DmExposureSource.PhysicalShelf)));
        var settings = new DmExposureSettings { PoolCapacity = 6, AttentionSlots = 15, MaxExtraPulls = 3, RoundLimit = 2 };
        var pools = DmExposurePools.Freeze(451, 9, listings, settings);
        var reverse = DmExposurePools.Freeze(451, 9, listings.AsEnumerable().Reverse(), settings);
        var buyer = Buyer(30_000);
        Equal(6, pools.Get("US", null, DmExposureSource.PhysicalShelf).Length, "source capacity");
        for (int round = 0; round < settings.RoundLimit; round++)
        {
            var result = CompareExposure(pools, buyer, round, Allow);
            Equal(Hash(result), Hash(CompareExposure(reverse, buyer, round, Allow)), "input order does not perturb replay");
            Check(result.Observations.Count <= settings.AttentionSlots, "bounded candidates");
            var counted = result.Observations.Single(x => x.Target.ScopeId == "shared");
            Equal(buyer.Count, counted.Denominator, "cross-pool denominator counted once");
            Check(result.Observations.Any(x => x.Target.ScopeId == "cold"), "cold exploration retained");
            Check(result.Observations.All(x => !x.Target.ScopeId.StartsWith("old-")), "expired archive excluded");
            Equal(buyer.Count, result.Actions.Sum(x => x.Count), "one action per member");
            Near(1, result.Actions.Sum(x => x.Probability), "probabilities conserved");
            Check(result.Observations.All(x => x.Selected <= x.Eligible && x.Eligible <= x.Considered && x.Considered <= x.Aware && x.Aware <= x.Reached && x.Reached <= x.Denominator), "exposure funnel conserved");
        }
        Reject<ArgumentOutOfRangeException>(() => DmExposureDecision.Decide(pools, buyer, 2, Allow), "round bound");
#if DEBUG
        foreach (bool reference in new[] { true, false })
            Reject<ArgumentOutOfRangeException>(() => DmExposureDecision.DecideWithCandidates(
                pools, buyer, 2, Allow, null, null, null, reference: reference), $"round bound: reference={reference}");
#endif
        var saturated = Enumerable.Repeat(List(shared), 30).Concat([List(shared, DmExposureSource.Media)]);
        var sparse = CompareExposure(DmExposurePools.Freeze(451, 9, saturated, settings), buyer, 0, Allow);
        Equal(1, sparse.Observations.Count, "bounded refill may leave unused slots");
#if DEBUG
        CompareIntervalAndWeightEdges();
        CompareQuoteSelection();
        CompareChoiceDomains();
#endif
    }

    private static void HardwareAndGame()
    {
        const int month = 5;
        var machine = new DmExposureOffer("machine", "machine", "device-sale", "hardware", 200_000, DmExposureProductKind.Hardware)
            { PlatformId = "new", ReachAppeal = 1, ExpectedValue = 1 };
        var game = Game("exclusive", "exclusive", "new", 20_000) with { UseMinutes = 60 };
        var pools = DmExposurePools.Freeze(1234, month, [List(machine), List(game, DmExposureSource.Media)]);
        var low = Buyer(150_000); var high = Buyer(250_000);
        DmExposureEligibility Live(DmExposureOffer offer) => offer == machine ? DmExposureEligibility.Allowed : new(DmExposureBlock.Incompatible);
        var failed = CompareExposure(pools, low, 0, Live, bundleCheck: _ => DmExposureEligibility.Allowed);
        Check(failed.Observations.Single(x => x.ProductId == "work").Aware > 0, "uninstalled audience can know exclusive");
        Check(failed.DeviceMotivation["new"] > 0, "exclusive motivates acquisition");
        Check(failed.Actions.All(x => x.Kind is not (DmExposureActionKind.Bundle or DmExposureActionKind.Purchase)), "1500 cannot purchase either route");
        var success = CompareExposure(pools, high, 0, Live, bundleCheck: _ => DmExposureEligibility.Allowed);
        var bundle = success.Actions.Single(x => x.Kind == DmExposureActionKind.Bundle);
        Check(bundle.Count > 0, "zero installed base can select bundle");
        Equal(220_000L, bundle.Options.Single().PriceMinor, "bundle price");
        var failedBundle = CompareExposure(pools, high, 0, Live, bundleCheck: _ => new(DmExposureBlock.Stock));
        Check(failedBundle.Actions.All(x => x.Kind != DmExposureActionKind.Bundle), "live stock check excludes whole bundle");
        Check(failedBundle.Actions.Any(x => x.Kind == DmExposureActionKind.Purchase && x.Count > 0), "standalone machine remains available");
        var household = Layer("checkout", 1, high.WalletMinor);
        var right = new DmCohortEntitlement("exclusive", "exclusive", Seat, "purchase", month, BoundDeviceId: "asset");
        var device = new DmCohortDevice("asset", "new");
        DmCohortFulfilment Deliver(DmCohortLayer input, DmCohortAction action, long stock) =>
            DmCohortService.PlanFulfilment(input, 1, stock, action, 18, month, "checkout", 0, "offer");
        var bundled = Deliver(household, new(220_000, 60, RequiredPlatformId: "new", Grant: right, AddDevice: device), 1);
        Equal(30_000L, bundled.Delivered.WalletMinor, "atomic proposal balance");
        Equal(DmCohortEligibility.Yes, DmCohortService.HasLicense(bundled.Delivered, "exclusive", Seat, month), "atomic proposal grants licence");
        var atomicBlocked = Deliver(household, new(220_000, 60, RequiredPlatformId: "new", Grant: right, AddDevice: device), 0);
        Equal(household.WalletMinor, atomicBlocked.Blocked.WalletMinor, "blocked proposal preserves wallet");
        Check(atomicBlocked.Blocked.Devices.Count + atomicBlocked.Blocked.Entitlements.Count == 0, "blocked proposal supplies neither asset nor right");
        var standalone = Deliver(household, new(200_000, 0, AddDevice: device), 1).Delivered;
        Equal(50_000L, standalone.WalletMinor, "standalone machine balance");
        var steppedBuyer = high with { WalletMinor = standalone.WalletMinor, HasUsableDevice = standalone.Devices.Values.Select(x => x.PlatformId).Contains };
        var stepped = CompareExposure(pools, steppedBuyer, 1, offer => offer == game ? Allow(offer) : new(DmExposureBlock.Stock));
        Check(stepped.Actions.Any(x => x.Options.Any(o => o.Offer == game) && x.Count > 0), "next round offers compatible game");
        var gameAction = new DmCohortAction(20_000, 60, RequiredPlatformId: "new", Grant: right);
        Equal(30_000L, Deliver(standalone, gameAction, 1).Delivered.WalletMinor, "step balances match bundle");
        var outOfStock = Deliver(standalone, gameAction, 0).Blocked;
        Check(outOfStock.Devices.ContainsKey("asset") && outOfStock.WalletMinor == 50_000 && outOfStock.Entitlements.Count == 0, "later game shortage preserves machine");
    }

    private static void LicenseScopes()
    {
        var layer = Layer("scopes", 1000, 50_000);
        Grant(layer, "edition-A"); Grant(layer, "shared");
        var buyer = Buyer(layer.WalletMinor) with { AccessiblePlatforms = ["A", "B"],
            Owns = target => DmCohortService.HasLicense(layer, target.ScopeId, target.SeatId, 1) == DmCohortEligibility.Yes };
        DmExposureListing Store(string platform, string scope) => new(Game("game-" + platform, scope, platform), "US", DmExposureSource.PlatformStore, platform) { Explore = false };
        DmExposureResult Decide(string first, string second, DmExposureBuyer b) =>
            CompareExposure(DmExposurePools.Freeze(19, 1, [Store("A", first), Store("B", second)]), b, 0, Allow);
        var independent = Decide("edition-A", "edition-B", buyer);
        Equal(2, independent.Observations.Count, "independent offers retain separate targets");
        Equal(DmExposureBlock.AlreadyOwned, independent.Observations.Single(x => x.Target.ScopeId == "edition-A").Block, "only A blocked");
        Check(independent.Actions.Any(x => x.Target?.ScopeId == "edition-B" && x.Count > 0), "B remains purchasable");
        var unowned = Decide("shared", "shared", buyer with { Owns = _ => false });
        Equal(1, unowned.Observations.Count, "shared offers have one observation");
        Equal(2, unowned.Actions.Single(x => x.Kind == DmExposureActionKind.Purchase).Options.Count, "shared target retains both delivery quotes");
        foreach (var platforms in new[] { new[] { "A" }, new[] { "B" }, new[] { "A", "B" } })
        {
            var owned = Decide("shared", "shared", buyer with { AccessiblePlatforms = platforms });
            Equal(DmExposureBlock.AlreadyOwned, owned.Observations.Single().Block, "shared scope blocked on every platform view");
            Check(owned.Actions.All(x => x.Kind != DmExposureActionKind.Purchase), "no repeated purchase");
        }
    }

    private static void Renewal()
    {
        var offer = Game("renewal", "sub", null, 1200) with { Kind = DmExposureProductKind.Renewal };
        var pools = DmExposurePools.Freeze(21, 4, [List(offer)]);
        var buyer = Buyer(1200) with { Owns = _ => true, CanRenew = x => x == new DmExposureTarget("sub", Seat) };
        DmExposureResult Decide(DmExposureBuyer b) => CompareExposure(pools, b, 0, Allow);
        Check(Decide(buyer).Actions.Any(a => a.Target?.ScopeId == "sub" && a.Count > 0), "eligible existing term can renew");
        Equal(DmExposureBlock.Prerequisite, Decide(buyer with { CanRenew = _ => false }).Observations.Single().Block, "ineligible term blocked");
        Equal(DmExposureBlock.Prerequisite, Decide(buyer with { SeatId = "different" }).Observations.Single().Block, "wrong seat blocked");
        Equal(DmExposureBlock.Wallet, Decide(buyer with { WalletMinor = 1199 }).Observations.Single().Block, "insufficient renewal wallet");
        var layer = Layer("subscriber", 10, 5000);
        var right = new DmCohortEntitlement("sub-right", "sub", Seat, "initial", 1, 7)
            { InitialEndMonthExclusive = 4, RenewalTerms = new() { ["renewal-receipt"] = 3 } };
        layer.Entitlements.Add(right.Id, right);
        var state = Reload(new DmCohortState { Groups = [Group("subscriber", layer)] });
        DmCohortService.Validate(state, 4);
        var restored = state.Groups.Single().Layers.Single();
        Check(DmCohortService.SameEntitlement(right, restored.Entitlements[right.Id]), "renewal journal survives serialization");
        Equal(DmCohortEligibility.Yes, DmCohortService.HasLicense(restored, "sub", Seat, 6), "renewed entitlement remains active");
        Equal(DmCohortEligibility.No, DmCohortService.HasLicense(restored, "sub", Seat, 7), "exclusive expiration");
        var split = DmCohortService.Split(restored, 4, 21, 4, "renew", 0, "branch");
        split.Selected.Entitlements[right.Id].RenewalTerms.Clear();
        Equal(3, split.Remainder.Entitlements[right.Id].RenewalTerms["renewal-receipt"], "renewal receipts deep copied across branches");
    }

#if DEBUG
    private static void CompareChoiceDomains()
    {
        var buyer = Buyer(20_000);
        (string Label, DmExposureBuyer Buyer, int Month, int Round, long Start, string Action)[] cases =
        [
            ("ordinary", buyer, 0, 0, 0, "purchase:pc"),
            ("empty action", buyer, 9, 0, 9, ""),
            ("null action", buyer, 9, 0, 9, null),
            ("empty identity fields", buyer with { EconomyId = "", StableId = "", SeatId = "" }, 10, 1, 10, "x"),
            ("null identity fields", buyer with { EconomyId = null, StableId = null, SeatId = null }, 10, 1, 10, "x"),
            ("Unicode UTF-16 frames", buyer with { EconomyId = "東京", StableId = "café🚀", SeatId = "席" },
                99, 2, 99, "购买:🎮"),
            ("isolated surrogate code units", buyer with { StableId = "a\uD800b", SeatId = "\uDC00" },
                100, 0, 100, "\uD800|\uDC00"),
            ("long IDs and decimal widths", buyer with { StableId = new string('界', 1024) },
                1000, 2, 1000, new string(':', 10000)),
            ("signed minimums", buyer, int.MaxValue, int.MinValue, long.MinValue, "edge"),
            ("signed maximums", buyer, int.MaxValue, int.MaxValue, long.MaxValue, "edge")
        ];
        var domains = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in cases)
        {
            var pools = DmExposurePools.Freeze(ulong.MaxValue, item.Month, []);
            var actual = DmExposureDecision.CompareChoiceSeed(pools, item.Buyer, item.Round, item.Start, item.Action);
            Check(string.Equals(actual.ReferenceDomain, actual.OptimizedDomain, StringComparison.Ordinal),
                $"Choice domain ordinal equality: {item.Label}");
            Equal(actual.ReferenceSeed, actual.OptimizedSeed, $"Choice seed equality: {item.Label}");
            var scoped = pools.WithDecisionSeedPrefixes(item.Buyer, item.Round);
            foreach (string stage in new[] { "reach", "awareness", "consider", "consider-position" })
                Equal(pools.Seed(stage, item.Buyer, item.Round, new[] { item.Action }),
                    scoped.Seed(stage, item.Buyer, item.Round, item.Action), $"{stage} seed equality: {item.Label}");
            Check(domains.Add(actual.OptimizedDomain), $"Choice domains remain distinct: {item.Label}");
        }
    }

    private static void CompareQuoteSelection()
    {
        var buyer = Buyer(20_000);
        var settings = new DmExposureSettings
        {
            DefaultWaitWeight = 0, DefaultSaveWeight = 0, DefaultNoConsumptionWeight = 0
        };
        var pools = DmExposurePools.Freeze(91, 3, [], settings);
        var tied = Game("same-key", "scope", null) with { ProductId = "first-product" };
        var twin = tied with { ProductId = "second-product" };
        var zero = Game("zero-quote", "zero-scope", null) with { TrustMultiplier = 0 };

        var single = CompareExposure(pools, buyer, 0, Allow, candidates: [[List(tied)], [List(zero)]]);
        Equal(tied.ProductId, single.Observations[0].ProductId, "single quote is its own exposure representative");
        var inactive = single.Observations.Single(x => x.Target.ScopeId == zero.LicenseScopeId);
        Check(inactive.Eligible > 0 && inactive.Selected == 0, "zero-weight purchase is eligible but never selected");

        foreach (var pair in new[] { new[] { tied, twin }, new[] { twin, tied } })
        {
            var rows = pair.Select(offer => List(offer)).ToArray();
            var result = CompareExposure(pools, buyer, 0, Allow, candidates: [rows]);
            Equal(pair[0].ProductId, result.Observations.Single().ProductId, "equal representative sort keys retain quote order");
            var options = result.Actions.Single(a => a.Kind == DmExposureActionKind.Purchase).Options;
            Check(options.Select(option => option.Offer.ProductId).SequenceEqual(pair.Select(offer => offer.ProductId)),
                "equal purchase sort keys retain option order");
        }

        var lowerCoverage = List(tied) with { Coverage = .25 };
        var publicQuote = List(twin);
        var privateQuote = List(tied with { OfferId = "first-sorted" }) with { ViewPlatformId = "alternate" };
        var multi = CompareExposure(pools, buyer, 0, Allow, candidates: [[privateQuote, lowerCoverage, publicQuote]]);
        var observation = multi.Observations.Single();
        Check(observation.PublicReach && observation.ProductId == twin.ProductId,
            "multiple quotes select the highest-coverage public representative before a private quote");
    }

    private static void CompareIntervalAndWeightEdges()
    {
        var settings = new DmExposureSettings
        {
            DefaultWaitWeight = 0, DefaultSaveWeight = 0, DefaultNoConsumptionWeight = 0
        };
        var empty = DmExposurePools.Freeze(7, 9, [], settings);
        var buyer = Buyer(30_000) with { Count = 16 };
        var fallback = CompareExposure(empty, buyer, 0, Allow).Actions.Single();
        Equal(DmExposureActionKind.NoConsumption, fallback.Kind, "empty zero-weight fallback kind");
        Equal(16L, fallback.Count, "empty zero-weight fallback count");
        Equal(1d, fallback.Probability, "empty zero-weight fallback probability");
        Equal(0L, CompareExposure(empty, buyer with { Count = 0 }, 0, Allow).Actions.Single().Count, "zero-member cohort");

        DmExposureAlternative[] weights =
        [
            new("heavy", DmExposureActionKind.OtherActivity, 1000),
            new("light-a", DmExposureActionKind.OtherActivity, 1e-13),
            new("light-b", DmExposureActionKind.OtherActivity, 1e-13),
            new("zero", DmExposureActionKind.OtherActivity, 0)
        ];
        var weighted = CompareExposure(empty, buyer, 0, Allow, weights);
        Equal(Hash(weighted), Hash(CompareExposure(empty, buyer, 0, Allow, weights.Reverse())), "reversed weight input");
        Check(weighted.Actions.Count(x => x.Kind == DmExposureActionKind.OtherActivity && x.Probability > 0) == 3,
            "extreme positive weights survive and zero choice is omitted");

        var first = Game("first", "first", null) with { ProductId = "first" };
        var second = Game("second", "second", null) with { ProductId = "second" };
        var pc = new DmExposureOffer("blocked-pc", "blocked-pc", "blocked-pc", "hardware", 40_000, DmExposureProductKind.Hardware)
            { PlatformId = nameof(Platform.PC), ExpectedValue = 1 };
        DmExposureListing[] rows = [List(first) with { Coverage = .75 }, List(second) with { Coverage = .75 }, List(pc)];
        DmExposureEligibility Live(DmExposureOffer offer) => offer == pc ? new(DmExposureBlock.Wallet) : Allow(offer);
        bool adjacent = false, wraps = false, walletWrap = false;
        for (int seed = 1; seed <= 128 && !(adjacent && wraps && walletWrap); seed++)
        {
            var pools = DmExposurePools.Freeze(seed, 9, rows, settings);
            var candidates = DmExposureDecision.PullShared(pools, buyer, 0);
            var pcPosition = new DmExposureRandom(pools.Seed("consider-position", buyer, 0, pc.LicenseScopeId));
            long pcStart = pcPosition.Below(buyer.Count);
            var expectedWalletRanges = pcStart == 0 ? new[] { (0L, buyer.Count) } :
                new[] { (pcStart, buyer.Count - pcStart), (0L, pcStart) };
            walletWrap |= pcStart != 0;
            var result = CompareExposure(pools, buyer, 0, Live, candidates: candidates, walletRanges: expectedWalletRanges);
            var reversed = CompareExposure(pools, buyer, 0, Live, candidates: candidates.Reverse().ToArray(), walletRanges: expectedWalletRanges);
            Check(reversed.Observations.SequenceEqual(result.Observations.Reverse()), "explicit candidates retain observation order");
            var bounds = result.Observations.Where(x => x.Target.ScopeId != pc.LicenseScopeId).Select(x =>
            {
                var random = new DmExposureRandom(pools.Seed("consider-position", buyer, 0, x.Target.ScopeId));
                long start = random.Below(buyer.Count);
                return (Start: start, Length: x.Considered);
            }).ToArray();
            Check(bounds.Length == 2, "both equal-weight purchase candidates reached the decision");
            if (bounds.All(x => x.Length > 0 && x.Length < buyer.Count))
            {
                wraps |= bounds.Any(x => x.Start + x.Length > buyer.Count);
                adjacent |= (bounds[0].Start + bounds[0].Length) % buyer.Count == bounds[1].Start ||
                    (bounds[1].Start + bounds[1].Length) % buyer.Count == bounds[0].Start;
            }
            foreach (var action in result.Actions.Where(x => x.Kind == DmExposureActionKind.Purchase))
                Equal(DmExposurePools.Key("purchase", action.Target.Value.ScopeId), action.Id, "purchase key stays tied to scope");
        }
        Check(wraps && adjacent && walletWrap, "fixture exercised wrapped intervals, wallet splits and adjacent equal-weight boundaries");
    }
#endif

    private static DmExposureResult CompareExposure(DmExposurePools pools, DmExposureBuyer buyer, int round,
        Func<DmExposureOffer, DmExposureEligibility> liveCheck, IEnumerable<DmExposureAlternative> alternatives = null,
        Func<DmExposureOrderOption, DmExposureEligibility> bundleCheck = null, DmExposureListing[][] candidates = null,
        (long Start, long Count)[] walletRanges = null)
    {
#if DEBUG
        var stableAlternatives = alternatives?.ToArray();
        var original = Run(reference: true);
        var optimized = Run(reference: false);
        Equal(Hash(original.Result), Hash(optimized.Result), "reference and optimized ordered decision results");
        Check(original.Trace.SequenceEqual(optimized.Trace), "reference and optimized callback sequence");
        if (walletRanges != null) {
            var wallet = original.Trace.Where(x => x.Kind == "wallet").ToArray();
            Check(wallet.All(x => x.Id == "blocked-pc") && wallet.Select(x => (x.Start, x.Count)).SequenceEqual(walletRanges),
                "wallet observation reports each exact PC range in callback order");
        }
        return optimized.Result;

        (DmExposureResult Result, List<(string Kind, string Id, string Included, long Start, long Count)> Trace) Run(bool reference)
        {
            var trace = new List<(string Kind, string Id, string Included, long Start, long Count)>();
            DmExposureEligibility Live(DmExposureOffer offer)
            {
                trace.Add(("live", offer.OfferId, offer.ProductId, 0, 0));
                return liveCheck(offer);
            }
            DmExposureEligibility Bundle(DmExposureOrderOption option)
            {
                trace.Add(("bundle", option.Offer.OfferId, option.IncludedOffer?.OfferId, 0, 0));
                return bundleCheck(option);
            }
            var observedBuyer = buyer with
            {
                Fit = offer =>
                {
                    trace.Add(("fit", offer.OfferId, offer.ProductId, 0, 0));
                    return buyer.Fit?.Invoke(offer) ?? 0.5;
                },
                KnowsProduct = product =>
                {
                    trace.Add(("knows", product, null, 0, 0));
                    return buyer.KnowsProduct?.Invoke(product) == true;
                }
            };
            var result = DmExposureDecision.DecideWithCandidates(pools, observedBuyer, round, Live, stableAlternatives,
                bundleCheck == null ? null : Bundle, candidates,
                (offer, start, count) => trace.Add(("wallet", offer.OfferId, null, start, count)), reference: reference);
            return (result, trace);
        }
#else
        return DmExposureDecision.Decide(pools, buyer, round, liveCheck, alternatives, bundleCheck);
#endif
    }
}
