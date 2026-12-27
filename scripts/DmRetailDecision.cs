using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

public partial class GameManager
{
    private const string DmRetailSeat = "primary";
    private const int DmRetailPlayMinutes = 30;
    private static readonly StringComparer DmRetailOrdinal = StringComparer.Ordinal;

    partial void CollectDmRetailSoftwareOffers(List<DmRetailOffer> offers);

    internal void FreezeDmRetail()
    {
        if (DynamicMarketMonth is not { Retail: null } active) return;
        var groups = DynamicMarket.Cohorts.Groups.OrderBy(g => g.Id, DmRetailOrdinal).ToArray();
        var offers = new List<DmRetailOffer>();
#if DEBUG
        using (new RivalCloseMeasurement("MarketPool.Retail.GameOffers", active.Month))
#endif
        _devMgr.CollectDmRetailGameOffers(offers, active.Month);
#if DEBUG
        using (new RivalCloseMeasurement("MarketPool.Retail.HardwareOffers", active.Month))
#endif
        CollectDmRetailHardwareOffers(offers);
#if DEBUG
        using (new RivalCloseMeasurement("MarketPool.Retail.SoftwareOffers", active.Month))
#endif
        CollectDmRetailSoftwareOffers(offers);
        var catalog = offers.Where(o => o.UnitMinor >= 0 && double.IsFinite(o.Coverage) && o.Coverage > 0)
            .DistinctBy(o => o.Key).OrderBy(o => o.Key, DmRetailOrdinal).ToArray();
        var byRegion = catalog.ToLookup(o => o.Region, DmRetailOrdinal);
        var audiences = groups.GroupBy(g => (g.EconomyId, g.ClassId)).Select(g =>
            new DmGenreAudience(g.Key.EconomyId, g.Key.ClassId, g.Sum(x => x.Count))).ToArray();
        var byEconomy = groups.GroupBy(g => (Economy: g.EconomyId, Region: DmCohortGroupRegion(g)))
            .Where(g => g.Key.Region != null).ToArray();
        var contacts = new List<DmGenreContact>();
        var supply = new List<DmGenreSupply>();
        var signals = new List<DmTrustSignal>();
        var contentByRegion = new Dictionary<string, (string Category, DmRetailOffer[] Titles, int OnSale)[]>(DmRetailOrdinal);
#if DEBUG
        using (new RivalCloseMeasurement("MarketPool.Retail.CollectTrustAndGenre", active.Month))
#endif
        foreach (var economy in byEconomy)
        {
            string region = economy.Key.Region;
            if (!contentByRegion.TryGetValue(region, out var contentByCategory))
            {
                contentByCategory = byRegion[region].Where(o => o.Kind == DmExposureProductKind.Content)
                    .GroupBy(o => o.CategoryId).Select(products =>
                    {
                        var titles = products.DistinctBy(o => o.ProductId).ToArray();
                        return (Category: products.Key, Titles: titles, OnSale: titles.Count(o => o.OnSale));
                    }).ToArray();
                contentByRegion.Add(region, contentByCategory);
            }
            foreach (var audience in economy.GroupBy(g => g.ClassId).Select(g =>
                new DmGenreAudience(economy.Key.Economy, g.Key, g.Sum(x => x.Count))))
            foreach (var (category, titles, onSale) in contentByCategory)
            {
                foreach (var offer in titles)
                {
                    string source = DmExposurePools.Key("shelf", region, offer.ProductId);
                    string id = DmExposurePools.Key(source, economy.Key.Economy, audience.CohortId);
                    if (offer.PublicShelf)
                        contacts.Add(new(id, source, economy.Key.Economy, audience.CohortId, offer.CategoryId,
                            DmGenreContactKind.Viewing, Math.Clamp(offer.Coverage, 0, 1), offer.PublicReview ?? .5, offer.ProductId));
                    if (offer.PublicReview is double review)
                    {
                        signals.Add(new(id, new(audience.CohortId, economy.Key.Economy, offer.CategoryId), offer.ProductId,
                            DmTrustSignalKind.PublishedReview, active.Month, review, SourceId: offer.ProductId));
                        active.PermittedSurveySamples.Add(new(offer.ProductId, "published-release-review", offer.ProductId,
                            economy.Key.Economy, "dm.survey.metric.experience", active.Month, active.Month, review >= .6,
                            DmSurveyMethod.PublicFeedback, "published-release-reviews", "public-review", Category: offer.CategoryId,
                            Platform: offer.PlatformId, Audience: audience.CohortId, MayPublish: true));
                    }
                }
                supply.Add(new(economy.Key.Economy, audience.CohortId, category, onSale,
                    null, null, null));
            }
        }
#if DEBUG
        if (System.Environment.GetEnvironmentVariable("GDT_VERIFY_ELIGIBILITY") == "1")
            Godot.GD.Print($"MARKET LISTS offers={offers.Count}/{offers.Capacity} contacts={contacts.Count}/{contacts.Capacity} supply={supply.Count}/{supply.Capacity} signals={signals.Count}/{signals.Capacity}");
        using (new RivalCloseMeasurement("MarketPool.Retail.FreezeTrust", active.Month))
#endif
        active.Trust = DmTrust.Freeze(DynamicMarket.Trust, active.Month, signals: signals);
#if DEBUG
        using (new RivalCloseMeasurement("MarketPool.Retail.FreezeGenre", active.Month))
#endif
        FreezeDmGenre(audiences, contacts, supply);
        var listings = byEconomy.SelectMany(economy =>
        {
            string market = DmRetailPoolEconomy(economy.Key.Economy, economy.Key.Region);
            return byRegion[economy.Key.Region].SelectMany(offer => DmRetailListings(offer, market));
        });
        DmRetailMonth retail;
#if DEBUG
        using (new RivalCloseMeasurement("MarketPool.Retail.FreezeExposurePools", active.Month))
#endif
        retail = new DmRetailMonth
        {
#if DEBUG
            Diagnostics = DmRetailDiagnosticsEnabled ? new DmRetailDiagnostics() : null,
#endif
            Offers = catalog.ToDictionary(o => o.Key, DmRetailOrdinal),
            Pools = DmExposurePools.Freeze(active.Seed, active.Month, listings)
        };
        active.Retail = retail;
        var groupsByRegion = groups.ToLookup(DmCohortGroupRegion, DmRetailOrdinal);
#if DEBUG
        using (new RivalCloseMeasurement("MarketPool.Retail.IndexListings", active.Month))
#endif
        foreach (var offer in catalog)
        {
            if (offer.PublicShelf) retail.PublicListings.TryAdd((offer.Region, offer.ProductId), offer);
            if (offer.HouseholdRetail && (offer.Kind is DmExposureProductKind.Hardware or DmExposureProductKind.Content ||
                groupsByRegion[offer.Region].Any(group => group.Layers.Any(layer => DmRetailCompatible(layer, offer)))))
                retail.Managed.Add((offer.Region, offer.ProductId));
            if (offer.Kind == DmExposureProductKind.Content && offer.PlatformId != null)
                DmRetailLegacyGameUnits(offer.Region, offer.PlatformId, offer.SystemId, offer.RequiredDeviceId, offer.SystemMajor);
        }
#if DEBUG
        _savingCuts = _purchaseCuts = 0;
        _roundedLayers = 0;
        _savingResiduals.Clear();
        _partialSavers = _roundedSavers = 0;
        _savingLimit = SteamManager.QaIsolationActive && int.TryParse(Environment.GetEnvironmentVariable("GDT_SAVING_LIMIT"), out int limit) && limit > 0 ? limit : 0;
        using (new RivalCloseMeasurement("MarketPool.Retail.DecideRepresentatives", active.Month))
#endif
        DecideDmRetailRepresentatives(active, DmRetailWorkLayers(groups).Select(row => new DmRetailLayer(row.Group, row.Layer)),
            0, useOnly: false);
#if DEBUG
        if (_savingLimit > 0) Godot.GD.Print($"SAVING_CUTS month={active.Month} limit={_savingLimit} split={_savingCuts} purchases={_purchaseCuts} rounded={_roundedLayers} planned={_partialSavers} applied={_roundedSavers}");
#endif
    }
#if DEBUG
    private int _savingCuts, _purchaseCuts;
    private int _savingLimit, _roundedLayers;
    private long _partialSavers, _roundedSavers;
    private readonly Dictionary<string, (long Planned, long Error)> _savingResiduals = new(StringComparer.Ordinal);
    private static bool WholeSavingLayer(long wanted, long count, ref long residual)
    {
        Int128 adjusted = (Int128)wanted + residual;
        bool take = adjusted * 2 >= count;
        residual = checked((long)(adjusted - (take ? count : 0)));
        return take;
    }
    private static long LimitedSavingCount(Dictionary<string, (long Planned, long Error)> totals, string product, long wanted, long count)
    {
        var (total, previous) = totals.GetValueOrDefault(product);
        total = checked(total + wanted);
        long residual = previous;
        bool take = WholeSavingLayer(wanted, count, ref residual);
        if (Math.Abs(residual) > total / 200)
        {
            totals[product] = (total, previous);
            return wanted;
        }
        totals[product] = (total, residual);
        return take ? count : 0;
    }
    internal static void CheckSavingResiduals()
    {
        var totals = new Dictionary<string, (long Planned, long Error)>(StringComparer.Ordinal);
        string[] products = ["a", "b", "c", "d"];
        int exact = 0, whole = 0, skipped = 0;
        for (int month = 0; month < 12; month++)
        {
            totals.Clear();
            long[] wantedByProduct = new long[4], appliedByProduct = new long[4];
            for (int i = 0; i < 4096; i++)
            {
                int index = i % 4;
                long size = 2 + (i * 7919L + month) % 100003;
                long request = 1 + i * 2371L % (size - 1);
                long result = LimitedSavingCount(totals, products[index], request, size);
                if (result == request) exact++; else if (result == size) whole++; else if (result == 0) skipped++;
                else throw new InvalidOperationException("Unexpected saving count");
                wantedByProduct[index] += request; appliedByProduct[index] += result;
                long error = wantedByProduct[index] - appliedByProduct[index];
                if (Math.Abs(error) > wantedByProduct[index] / 200 || totals[products[index]] != (wantedByProduct[index], error))
                    throw new InvalidOperationException("Product saving limit exceeded");
            }
        }
        if (exact == 0 || whole == 0 || skipped == 0) throw new InvalidOperationException("Missing saving branch");
        Godot.GD.Print($"SAVING LIMIT PASS months=12 products=4 exact={exact} whole={whole} skipped={skipped}");
        long residual = 0, largest = 0, planned = 0, applied = 0;
        for (int i = 1; i <= 100000; i++)
        {
            long count = 2 + i * 7919L % 100003;
            long wanted = 1 + i * 2371L % (count - 1);
            largest = Math.Max(largest, count);
            planned += wanted;
            if (WholeSavingLayer(wanted, count, ref residual)) applied += count;
            if (planned - applied != residual || Math.Abs(residual) * 2 > largest)
                throw new InvalidOperationException("Saving residual out of bounds");
        }
        long extreme = long.MaxValue / 2;
        if (!WholeSavingLayer(long.MaxValue - 1, long.MaxValue, ref extreme) || extreme != long.MaxValue / 2 - 1)
            throw new InvalidOperationException("Saving residual overflow");
        Godot.GD.Print($"SAVING RESIDUAL PASS cases=100000 planned={planned} applied={applied} residual={residual} largest={largest}");
    }
#endif

    private static IEnumerable<(DmCohortGroup Group, DmCohortLayer Layer)> DmRetailWorkLayers(IEnumerable<DmCohortGroup> groups)
    {
        // Retail consumes the flattened sequence. Snapshot references before settlement mutates the live lists.
        foreach (var partition in groups.GroupBy(g => g.EconomyId).OrderBy(g => g.Key, DmRetailOrdinal))
        {
            int capacity = partition.Sum(g => g.Layers.Count);
            var pool = ArrayPool<(DmCohortGroup Group, DmCohortLayer Layer)>.Shared;
            // A large economy gets a short-lived snapshot so it cannot grow the shared pool.
            bool pooled = capacity <= 16 * 1024;
            var rows = pooled ? pool.Rent(capacity) : new (DmCohortGroup Group, DmCohortLayer Layer)[capacity];
            try
            {
                int count = 0;
                foreach (var group in partition)
                {
                    if (group.SavingsBuckets != null) throw new InvalidOperationException("Cohort work batches require an open working set");
                    foreach (var layer in group.Layers) rows[count++] = (group, layer);
                }
                Array.Sort(rows, 0, count, RetailWorkOrder);
                for (int i = 0; i < count; i++)
                    if (rows[i].Layer.Id == null || i > 0 && rows[i-1].Layer.Id == rows[i].Layer.Id)
                        throw new InvalidOperationException("Invalid retail layer ID");
                for (int i = 0; i < count; i++) yield return rows[i];
            }
            finally { if (pooled) pool.Return(rows, clearArray: true); }
        }
    }

    private static readonly IComparer<(DmCohortGroup Group, DmCohortLayer Layer)> RetailWorkOrder =
        Comparer<(DmCohortGroup Group, DmCohortLayer Layer)>.Create(static (a, b) => string.CompareOrdinal(a.Layer.Id, b.Layer.Id));
#if DEBUG
    internal static void CheckRetailWorkOrder()
    {
        var state = new DmCohortState();
        for (int i = 127; i >= 0; i--)
        {
            var group = new DmCohortGroup { Id = $"g{i}", EconomyId = $"e{i % 8}" };
            for (int j = 0; j < 128; j++) group.Layers.Add(new() { Id = $"l{j}-{i}", Count = 1 });
            state.Groups.Add(group);
        }
        IEnumerable<(DmCohortGroup, DmCohortLayer)> Reference()
        {
            foreach (var partition in state.Groups.GroupBy(g => g.EconomyId).OrderBy(g => g.Key, DmRetailOrdinal))
            {
                var owners = partition.SelectMany(g => g.Layers.Select(layer => (Layer: layer, Group: g)))
                    .ToDictionary(row => row.Layer.Id, row => row.Group, DmRetailOrdinal);
                foreach (var batch in DmCohortService.WorkBatches(state, partition.Key, new(32, 128, 8)))
                foreach (var layer in batch.Layers)
                    yield return (owners[layer.Id], layer);
            }
        }
        long start = GC.GetAllocatedBytesForCurrentThread();
        var expected = Reference().ToArray();
        long middle = GC.GetAllocatedBytesForCurrentThread();
        var actual = DmRetailWorkLayers(state.Groups).ToArray();
        long end = GC.GetAllocatedBytesForCurrentThread();
        if (!actual.SequenceEqual(expected)) throw new InvalidOperationException("Retail order mismatch");
        var first = state.Groups[0];
        first.Layers.Add(first.Layers[0]);
        try { _ = DmRetailWorkLayers(state.Groups).Count(); throw new Exception("Duplicate accepted"); }
        catch (InvalidOperationException ex) when (ex.Message == "Invalid retail layer ID") { }
        Godot.GD.Print($"RETAIL ORDER PASS layers={actual.Length} referenceBytes={middle-start} optimizedBytes={end-middle}");
    }
#endif

    private static string DmRetailPoolEconomy(string economy, string region) => DmExposurePools.Key(economy, region);

    private static IEnumerable<DmExposureListing> DmRetailListings(DmRetailOffer offer, string economy)
    {
        var quote = new DmExposureOffer(offer.Key, offer.ProductId, offer.License, offer.CategoryId, offer.UnitMinor, offer.Kind)
        {
            PlatformId = offer.PlatformId, SystemId = offer.SystemId ?? offer.InstalledSystemId,
            HardwareId = offer.RequiredDeviceId ?? offer.DeviceId, SystemMajor = Math.Max(offer.SystemMajor, offer.InstalledSystemMajor),
            SeriesId = offer.SeriesId, OnSale = offer.OnSale && offer.HouseholdRetail,
            BlocksDuplicate = offer.Kind != DmExposureProductKind.Renewal, ReachAppeal = .85,
            ExpectedValue = .5
        };
        double coverage = Math.Clamp(offer.Coverage, 0, 1);
        if (offer.PublicShelf) yield return new(quote, economy, DmExposureSource.PhysicalShelf) { Coverage = coverage };
        if (offer.PlatformShelf && !string.IsNullOrEmpty(offer.PlatformId))
            yield return new(quote, economy, DmExposureSource.PlatformStore, offer.PlatformId) { Coverage = coverage };
    }

    private static DmTrustIdentity[] DmRetailIdentities(DmRetailOffer offer)
    {
        var identities = new List<DmTrustIdentity> { new(DmTrustSubjectKind.Work, offer.ProductId),
            new(DmTrustSubjectKind.Category, offer.CategoryId) };
        if (!string.IsNullOrEmpty(offer.VendorId)) identities.Add(new(DmTrustSubjectKind.Company, offer.VendorId));
        if (!string.IsNullOrEmpty(offer.StudioId)) identities.Add(new(DmTrustSubjectKind.Studio, offer.StudioId));
        if (!string.IsNullOrEmpty(offer.SeriesId)) identities.Add(new(DmTrustSubjectKind.Series, offer.SeriesId));
        return identities.ToArray();
    }

    private bool DmRetailCompatible(DmCohortLayer layer, DmRetailOffer offer, bool reference = false)
    {
        if (offer.Kind == DmExposureProductKind.Hardware ||
            string.IsNullOrEmpty(offer.PlatformId) && offer.SystemId == null && offer.RequiredDeviceId == null) return true;
        if (reference) return layer.Devices.Values.Any(device => Matches(device));
        if (!layer.HasDevices) return false;
        foreach (var device in layer.Devices.Values)
            if (Matches(device)) return true;
        return false;

        bool Matches(DmCohortDevice device) => DmRetailDeviceMatches(device, offer) &&
            (offer.Game == null || Enum.TryParse<Platform>(device.PlatformId, out var form) &&
                GameRunsInCohort(offer.Game, offer.GameTarget, form, DmRetailGameCohort(device, GameMonth), GameMonth));
    }

    private static GameDeviceCohort DmRetailGameCohort(DmCohortDevice device, int month) => new(
        string.IsNullOrEmpty(device.HardwareId) ? null : device.HardwareId,
        string.IsNullOrEmpty(device.SystemId) ? null : device.SystemId, device.SystemMajor, 1, month)
    {
        BallyBasicReady = device.BallyBasicReady,
        B04PurchaseMonth = device.OpeningPurchaseMonth
    };

    private static bool DmRetailDeviceMatches(DmCohortDevice device, DmRetailOffer offer) =>
        (string.IsNullOrEmpty(offer.PlatformId) || offer.PlatformId == device.PlatformId) &&
        (offer.SystemId == null || offer.SystemId == (device.SystemId ?? "")) &&
        (offer.RequiredDeviceId == null || offer.RequiredDeviceId == (device.HardwareId ?? "")) &&
        (offer.SystemMajor <= 0 || offer.SystemMajor == device.SystemMajor);

    private static DmCohortEntitlement DmRetailRenewable(DmCohortLayer layer, string license, int month,
        Func<string, DmCohortEligibility> hasLicense = null, bool reference = false)
    {
        if (reference) return layer.Entitlements.Values.Where(right => Matches(right))
            .OrderByDescending(right => right.EndMonthExclusive).ThenBy(right => right.Id, DmRetailOrdinal).FirstOrDefault();

        DmCohortEntitlement best = null;
        foreach (var right in layer.Entitlements.Values)
        {
            if (!Matches(right)) continue;
            if (best == null || right.EndMonthExclusive > best.EndMonthExclusive ||
                right.EndMonthExclusive == best.EndMonthExclusive && DmRetailOrdinal.Compare(right.Id, best.Id) < 0)
                best = right;
        }
        return best;

        bool Matches(DmCohortEntitlement right) => right.LicenseId == license && right.SeatId == DmRetailSeat &&
            right.StartMonth <= month && right.EndMonthExclusive is int end && end <= (long)month + 1 && right.RevokedMonth == null &&
            (string.IsNullOrEmpty(right.BoundDeviceId) || layer.Devices.ContainsKey(right.BoundDeviceId)) &&
            (string.IsNullOrEmpty(right.BaseLicenseId) ||
                (hasLicense?.Invoke(right.BaseLicenseId) ?? DmCohortService.HasLicense(layer, right.BaseLicenseId, DmRetailSeat, month)) == DmCohortEligibility.Yes);
    }

    private DmExposureEligibility DmRetailEligibility(DmCohortLayer layer, DmRetailOffer offer, int month, bool paymentKnownAffordable = false,
        Func<string, DmCohortEligibility> hasLicense = null, bool reference = false)
    {
        var blocked = DmExposureBlock.None;
        if (!offer.OnSale || !offer.HouseholdRetail) blocked |= DmExposureBlock.NotForSale;
        if (!DmRetailCompatible(layer, offer, reference)) blocked |= DmExposureBlock.Incompatible;
        if (!paymentKnownAffordable)
        {
            bool affordable = reference ? TryDmRetailPayment(layer, offer, out _) :
                DmUnitCash.TryQuote(DmUnitCash.Available(layer, DmRetailCashUse(offer)),
                    offer.Kind == DmExposureProductKind.Hardware ? layer.HardwareSavingsMinor : 0, offer.UnitMinor, out _);
            if (!affordable) blocked |= DmExposureBlock.Wallet;
        }
        if (offer.Kind == DmExposureProductKind.Renewal)
        {
            if (offer.TermMonths <= 0 || DmRetailRenewable(layer, offer.License, month, hasLicense, reference) == null)
                blocked |= DmExposureBlock.Prerequisite;
        }
        else if (License(offer.License) != DmCohortEligibility.No) blocked |= DmExposureBlock.AlreadyOwned;
        if (!string.IsNullOrEmpty(offer.BaseLicenseId) && License(offer.BaseLicenseId) != DmCohortEligibility.Yes)
            blocked |= DmExposureBlock.Prerequisite;
        return new(blocked);

        DmCohortEligibility License(string id) =>
            hasLicense?.Invoke(id) ?? DmCohortService.HasLicense(layer, id, DmRetailSeat, month);
    }

    private static readonly DmExposureAlternative[] EmptyLicenseActivities =
        { new("other-entertainment", DmExposureActionKind.OtherActivity, .35) };

    private DmExposureResult DecideDmRetailProfile(DmCoreMonth active, DmRetailLayer buyer, string profileId, long count,
        int round, bool useOnly, bool contentOnly, DmExposureListing[][] sharedCandidates,
        Dictionary<(string Economy, string Class, string Category), double> preferences = null,
        Dictionary<(string Economy, string Class, string Offer), DmTrustExpectation> expectations = null,
        Action<DmExposureOffer, long, long> observeWalletBlock = null,
        Dictionary<string, DmTrustExpectation> productTrust = null
#if DEBUG
        , DmExposureDecision.RetailProfileTiming timing = null, bool reference = false, bool checkPreference = false
#endif
        )
    {
#if !DEBUG
        const bool reference = false;
#endif
        var layer = buyer.Layer;
        var group = buyer.Group;
        var retail = active.Retail;
        IEnumerable<DmExposureAlternative> alternatives = EmptyLicenseActivities;
        Dictionary<string, DmCohortEligibility> licenseResults = null;
        DmCohortEligibility License(string id)
        {
            if (reference || id == null) return DmCohortService.HasLicense(layer, id, DmRetailSeat, active.Month);
            if (!layer.HasEntitlements && !layer.HasHistoryClusters)
                return !layer.RightsComplete || (layer.HasUnverifiedLicenseIds && layer.UnverifiedLicenseIds.Contains(id)) ||
                    (layer.HasHistory && layer.History.GetValueOrDefault(id) > 0)
                    ? DmCohortEligibility.Unknown : DmCohortEligibility.No;
            var results = licenseResults ??= new(DmRetailOrdinal);
            if (!results.TryGetValue(id, out var result))
            {
                result = DmCohortService.HasLicense(layer, id, DmRetailSeat, active.Month);
                results.Add(id, result);
            }
            return result;
        }
        Func<string, DmCohortEligibility> hasLicense = reference ? null : License;
        if (reference || layer.HasEntitlements)
        {
            var options = new List<DmExposureAlternative> { EmptyLicenseActivities[0] };
            alternatives = options;
            var owned = new HashSet<string>(DmRetailOrdinal);
            foreach (var right in layer.Entitlements.Values.OrderByDescending(x => layer.Products.GetValueOrDefault(x.LicenseId)?.LastUseMonth ?? -1)
                .ThenBy(x => x.LicenseId, DmRetailOrdinal).ThenBy(x => x.Id, DmRetailOrdinal))
            {
                if (owned.Count == 5) break;
                var offer = DmRetailOwnedOffer(group, right);
                if (offer == null || !DmRetailCompatible(layer, offer, reference) || License(right.LicenseId) != DmCohortEligibility.Yes ||
                    !owned.Add(right.LicenseId)) continue;
                double fatigue = layer.Categories.GetValueOrDefault(offer.CategoryId)?.Fatigue ?? 0;
                options.Add(new(right.LicenseId, DmExposureActionKind.Use, .7 - .5 * fatigue, DmRetailPlayMinutes,
                    OwnedOffer: new(offer.Key, offer.ProductId, offer.License, offer.CategoryId, 0)));
            }
        }
        // Reuse capacity only. First quote per product is local to the current profile.
        var trust = productTrust ?? new Dictionary<string, DmTrustExpectation>(DmRetailOrdinal);
        trust.Clear();
        double Fit(DmExposureOffer candidate)
        {
            var offer = retail.Offers[candidate.OfferId];
            if (!trust.TryGetValue(offer.ProductId, out var expected))
            {
                // The trust snapshot and offer identifiers are fixed for one representative pass.
                var key = (group.EconomyId, group.ClassId, candidate.OfferId);
                if (expectations == null || !expectations.TryGetValue(key, out expected))
                {
                    expected = active.Trust.Expect(new(group.ClassId, group.EconomyId, offer.CategoryId),
                        DmRetailIdentities(offer), workId: offer.ProductId);
                    expectations?.Add(key, expected);
                }
                trust.Add(offer.ProductId, expected);
            }
            var preferenceKey = (group.EconomyId, group.ClassId, offer.CategoryId);
            if (preferences == null || !preferences.TryGetValue(preferenceKey, out double preference))
            {
                preference = ReadDmGenreDemand(group.EconomyId, group.ClassId, offer.CategoryId)?.Preference ?? .5;
                preferences?.Add(preferenceKey, preference);
            }
#if DEBUG
            else if (checkPreference && BitConverter.DoubleToInt64Bits(preference) !=
                BitConverter.DoubleToInt64Bits(ReadDmGenreDemand(group.EconomyId, group.ClassId, offer.CategoryId)?.Preference ?? .5))
                throw new InvalidOperationException("Frozen retail preference mismatch");
#endif
            return Math.Clamp((.15 + .35 * preference + .25 * expected.ExpectedQuality) * expected.DecisionMultiplier, 0, 1);
        }
        string region = DmCohortGroupRegion(group);
        var result = DmExposureDecision.DecideWithCandidates(retail.Pools,
            new(profileId, DmRetailPoolEconomy(group.EconomyId, region), count, layer.AvailableMinor, layer.TimeMinutes)
        {
            HardwareSavingsMinor = layer.HardwareSavingsMinor,
            Attention = Math.Clamp(layer.Attention / 15d, 0, 1),
            Owns = target => License(target.ScopeId) == DmCohortEligibility.Yes,
            CanRenew = target => DmRetailRenewable(layer, target.ScopeId, active.Month, hasLicense, reference) != null,
            HasUsableDevice = platform =>
            {
                if (reference) return layer.Devices.Values.Any(d => d.PlatformId == platform);
                if (!layer.HasDevices) return false;
                foreach (var device in layer.Devices.Values)
                    if (device.PlatformId == platform) return true;
                return false;
            },
            HasCompatibleDevice = candidate => DmRetailCompatible(layer, retail.Offers[candidate.OfferId], reference),
            Fit = Fit, KnowsProduct = layer.Products.ContainsKey,
            Fatigue = candidate => layer.Categories.GetValueOrDefault(candidate.CategoryId)?.Fatigue ?? 0
        }, round, candidate =>
        {
            var quote = retail.Offers[candidate.OfferId];
            return useOnly || group.CurrencyId != DmRetailCurrency || contentOnly && quote.Kind != DmExposureProductKind.Content || retail.ClosedGames.Contains(quote.ProductId) ||
                !retail.Managed.Contains((quote.Region, quote.ProductId))
                ? new(DmExposureBlock.Unavailable) : DmRetailEligibility(layer, quote, active.Month, hasLicense: hasLicense, reference: reference);
        }, alternatives, null, sharedCandidates, observeWalletBlock
#if DEBUG
            , timing, reference
#endif
            );
#if DEBUG
        if (!useOnly) ObserveDmRetailDecisions(retail, result, region);
#endif
        return result;
    }

    private void ApplyDmRetailActions(DmCoreMonth active, DmRetailLayer buyer, IEnumerable<DmExposureAction> actions, int round) =>
        ApplyOrderedDmRetailActions(active, buyer, actions.Where(action => action.Count > 0)
            .OrderBy(action => action.Kind).ThenBy(action => action.Id, DmRetailOrdinal).Select(a => (a, a.Count)).ToList(), round);

    private void ApplyOrderedDmRetailActions(DmCoreMonth active, DmRetailLayer buyer, List<(DmExposureAction Action, long Count)> orderedSlices, int round,
        DmRetailLayerIndices layerIndices = null, List<DmExposureAction> actions = null,
        ReadOnlySpan<DmExposureDecision.Slice> cuts = default)
    {
        var group = buyer.Group;
        var retail = active.Retail;
        var initialLayer = buyer.Layer;
        int length = actions == null ? orderedSlices.Count : cuts.Length;
        for (int i = 0; i < length; i++)
        {
            var cut = actions == null ? default : cuts[i];
            var (action, sliceCount) = actions == null ? orderedSlices[i] : (actions[cut.Action], cut.Count);
            // A skipped action leaves its households in the live layer. Use only aligned native cuts.
            long planned = actions != null && initialLayer.Count - buyer.Layer.Count == cut.Offset ? cut.Remaining : -1;
            if (action.Kind == DmExposureActionKind.Use)
            {
                var played = DmRetailPlayableOffer(group, buyer.Layer, action);
                if (played != null) UseDmRetailProduct(active, buyer, played, sliceCount, round, action.Id, layerIndices);
            }
            if (round == 0 && action.Kind == DmExposureActionKind.Save && buyer.Layer is { HardwareSavingRoomMinor: > 0 } remaining &&
                action.SaveTargetOfferId != null && retail.Offers.TryGetValue(action.SaveTargetOfferId, out var target) &&
                target.Kind == DmExposureProductKind.Hardware && target.OnSale && target.HouseholdRetail)
            {
#if DEBUG
                // Actions are ordered by kind. Only idle households follow the final Save.
                if (_savingLimit > 0 && group.Layers.Count >= _savingLimit && sliceCount < remaining.Count &&
                    (i + 1 == length || (actions == null ? orderedSlices[i+1].Action : actions[cuts[i+1].Action]).Kind == DmExposureActionKind.NoConsumption))
                {
                    _partialSavers = checked(_partialSavers + sliceCount);
                    long adjusted = LimitedSavingCount(_savingResiduals, target.ProductId, sliceCount, remaining.Count);
                    if (adjusted != sliceCount)
                    {
                        _roundedLayers++;
                        if (adjusted == 0) continue;
                        sliceCount = adjusted;
                        planned = -1;
                    }
                    _roundedSavers = checked(_roundedSavers + sliceCount);
                }
#endif
                var (saving, rest) = DmCohortService.SplitRetailRemainder(remaining, sliceCount, unchecked((uint)active.Seed),
                    active.Month, "hardware-saving", round, action.Id, layerIndices != null && remaining != initialLayer, planned);
                int savingSlot = ReplaceDmRetailLayer(buyer, saving, rest, layerIndices);
#if DEBUG
                if (rest != null) _savingCuts++;
#endif
                RecordDmHardwareSavingsIntent(group, saving, saving.Count, target.ProductId, round, savingSlot);
#if DEBUG
                if (_savingLimit > 0 && rest == null) break;
#endif
            }
            if (action.Kind != DmExposureActionKind.Purchase || action.Options.Count == 0) continue;
            var offer = retail.Offers[action.Options[0].Offer.OfferId];
            var key = (offer.Region, offer.ProductId);
            if (!retail.Intents.TryGetValue(key, out var intents)) retail.Intents.Add(key, intents = new());
            if (sliceCount == buyer.Layer.Count)
            {
                intents.Add(new(new(group, buyer.Layer), offer, sliceCount, round));
                break; // All remaining slots belong to this purchase intent.
            }
            var (selected, unselected) = DmCohortService.SplitRetailRemainder(buyer.Layer, sliceCount, unchecked((uint)active.Seed),
                active.Month, "retail-intent", round, offer.Key, layerIndices != null && buyer.Layer != initialLayer, planned);
            ReplaceDmRetailLayer(buyer, selected, unselected, layerIndices);
#if DEBUG
            if (unselected != null) _purchaseCuts++;
#endif
            intents.Add(new(new(group, selected), offer, selected.Count, round));
        }
    }


    private DmRetailOffer DmRetailPlayableOffer(DmCohortGroup group, DmCohortLayer layer, DmExposureAction action)
    {
        DmRetailOffer played = null;
        string bestId = null;
        foreach (var right in layer.Entitlements.Values)
        {
            if (right.LicenseId != action.Alternative.Id ||
                (played != null && DmRetailOrdinal.Compare(right.Id, bestId) >= 0)) continue;
            var candidate = DmRetailOwnedOffer(group, right);
            if (candidate == null || candidate.Key != action.Alternative.OwnedOffer.OfferId) continue;
            bestId = right.Id;
            played = candidate;
        }
        return played;
    }

    private DmRetailOffer DmRetailOwnedOffer(DmCohortGroup group, DmCohortEntitlement right)
    {
        string region = DmCohortGroupRegion(group);
        if (DynamicMarket.Retail.Receipts.GetValueOrDefault(right.OrderId)?.UseProfile is not { } use) return null;
        return new(region, use.ProductId, use.CategoryId, DmExposureProductKind.Content, 0)
        {
            LicenseId = use.LicenseId, SeriesId = use.SeriesId, VendorId = use.VendorId, StudioId = use.StudioId,
            PlatformId = use.PlatformId, SystemId = use.SystemId, SystemMajor = use.SystemMajor,
            RequiredDeviceId = use.RequiredDeviceId, ActualQuality = use.ActualQuality
        };
    }

    private static void RecordDmRetailShelfSamples(DmCoreMonth active, DmCohortGroup group, DmCohortLayer layer, DmExposureResult result)
    {
        var retail = active.Retail;
        string region = DmCohortGroupRegion(group);
        foreach (var observation in result.Observations)
        {
            if (!observation.PublicReach || observation.Reached <= 0) continue;
            if (!retail.PublicListings.TryGetValue((region, observation.ProductId), out var offer)) continue;
            string root = layer.RootId ?? layer.Id;
            if (!retail.ShelfSamples.Add((group.EconomyId, group.ClassId, root, offer.ProductId))) continue;
            string key = DmExposurePools.Key(group.EconomyId, group.ClassId, root, offer.ProductId);
            string pseudonym = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                DmExposurePools.Key(DmExposurePools.Number(active.Seed), key))));
            active.PermittedSurveySamples.Add(new(pseudonym, "observed-retail-shelf", offer.ProductId, group.EconomyId,
                "dm.survey.metric.availability", active.Month, active.Month, offer.OnSale, DmSurveyMethod.Convenience,
                "public-shelf-contacts", "observed-listed-product", Category: offer.CategoryId,
                Platform: offer.PlatformId, Audience: group.ClassId, MayPublish: true));
        }
    }
}
