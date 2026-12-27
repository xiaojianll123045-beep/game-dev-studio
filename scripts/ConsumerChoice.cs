using System;
using System.Collections.Generic;
using System.Linq;

public sealed class ConsumerChoiceState
{
    public int LastMonth { get; set; } = -1;
    public List<string> Catalog { get; set; } = new();
    public List<string> CheckedOut { get; set; } = new();
    public Dictionary<string, ConsumerRegionDemand> Regions { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, ConsumerGenreHoldings> Holdings { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, double> MonthlyModifiers { get; set; } = new(StringComparer.Ordinal);

    private ConsumerSettlementLedger settlement;
    internal ConsumerSettlementLedger Settlement => settlement;
    internal ConsumerSettlementLedger OpenSettlementMonth(int month)
    {
        // A legacy save can already have the current market frame without a settlement book.
        // The next real frame opening is the earliest point at which a pool may be funded.
        if (month <= LastMonth) return null;
        var next = settlement ?? new ConsumerSettlementLedger();
        next.SealThrough(month - 1);
        return settlement = next;
    }

    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    internal ConsumerSettlementSnapshot SettlementSnapshot
    {
        get => settlement?.Snapshot();
        private set => settlement = value == null ? null : ConsumerSettlementLedger.Restore(value);
    }

    public static bool Valid(ConsumerChoiceState state, int savedMonth)
    {
        if (state == null || state.LastMonth < -1 || state.LastMonth > savedMonth || state.Catalog == null ||
            state.CheckedOut == null || state.Regions == null || state.Holdings == null || state.MonthlyModifiers == null ||
            state.MonthlyModifiers.Any(entry => string.IsNullOrWhiteSpace(entry.Key) || !double.IsFinite(entry.Value) || entry.Value is < 0 or > 10) ||
            !ValidIds(state.Catalog) || !ValidIds(state.CheckedOut) ||
            state.Holdings.Any(pair => EconomicRegionCatalog.LegacyId(pair.Key) == null || pair.Value?.Valid(savedMonth) != true)) return false;
        if (state.LastMonth < 0) return state.settlement == null && state.Catalog.Count == 0 &&
            state.CheckedOut.Count == 0 && state.Regions.Count == 0;
        var catalog = state.Catalog.ToHashSet(StringComparer.Ordinal);
        return state.Regions.All(pair => EconomicRegionCatalog.LegacyId(pair.Key) != null && pair.Value?.Valid(catalog) == true) &&
            (state.settlement == null || state.settlement.ValidForFrame(state.LastMonth, state.Regions));
    }

    private static bool ValidIds(List<string> ids) => ids.All(id => !string.IsNullOrWhiteSpace(id)) &&
        ids.Distinct(StringComparer.Ordinal).Count() == ids.Count;
}

public sealed record ConsumerGenreHoldings(int Month, double[] Units)
{
    internal bool Valid(int month) => Month >= 0 && Month <= month && Units is { Length: ConsumerChoice.HoldingsLength } &&
        Units.All(value => double.IsFinite(value) && value >= 0);
}

public sealed class ConsumerRegionDemand
{
    // Cohort arrays use income band × taste. Money is nominal per purchasing opportunity.
    public double[] Population { get; init; } = [];
    public double[] Opening { get; init; } = [];
    public double[] Funds { get; init; } = [];
    public double[] Used { get; init; } = [];
    public double[] Returning { get; init; } = [];
    public double[] Waiting { get; init; } = [];
    public double[] CheckoutWaiting { get; init; } = [];
    public Dictionary<string, ConsumerAward> Awards { get; init; } = new(StringComparer.Ordinal);

    internal bool Valid(IReadOnlySet<string> catalog)
    {
        if (!ConsumerChoice.ValidUnits(Population) || !ConsumerChoice.ValidUnits(Opening) || !ConsumerChoice.ValidUnits(Funds) ||
            !ConsumerChoice.ValidUnits(Used) || !ConsumerChoice.ValidUnits(Returning) || !ConsumerChoice.ValidUnits(Waiting) ||
            !ConsumerChoice.ValidUnits(CheckoutWaiting) || Awards == null ||
            Awards.Any(entry => !catalog.Contains(entry.Key) || entry.Value == null || !ConsumerChoice.ValidUnits(entry.Value.Cohorts) ||
                entry.Value.OpeningCohorts != null && (!ConsumerChoice.ValidUnits(entry.Value.OpeningCohorts) ||
                    entry.Value.OpeningCohorts.Where((units, i) => units > entry.Value.Cohorts[i]).Any()) ||
                !double.IsFinite(entry.Value.Price) || entry.Value.Price < 0 || entry.Value.Routes == null ||
                entry.Value.Routes.Any(route => route == null || route.Form is not (Platform.PC or Platform.Console or Platform.Mobile) || route.Major < 0 || route.Units <= 0) ||
                entry.Value.Routes.Sum(route => (long)route.Units) > Math.Floor(entry.Value.Units))) return false;
        for (int i = 0; i < ConsumerChoice.CohortCount; i++)
        {
            if (Opening[i] > Population[i] || Returning[i] > Population[i] - Opening[i] + ConsumerChoice.Epsilon ||
                Used[i] + Waiting[i] + Awards.Values.Sum(a => a.Cohorts[i]) > Opening[i] + Returning[i] + ConsumerChoice.Epsilon ||
                CheckoutWaiting[i] > Used[i] + ConsumerChoice.Epsilon ||
                Awards.Values.Any(a => a.Cohorts[i] > 0 && a.Price > Funds[i])) return false;
        }
        return true;
    }
}

public sealed record ConsumerAward(double Price, double[] Cohorts)
{
    internal double Units => Cohorts.Sum();
    public double[] OpeningCohorts { get; init; }

    internal long OpeningAwardUnits(int band) => OpeningCohorts == null ? 0 :
        (long)Math.Floor(OpeningCohorts.Skip(band * ConsumerChoice.Tastes.Count).Take(ConsumerChoice.Tastes.Count).Sum());
    public ConsumerRouteShare[] Routes { get; set; } = [];
}

public sealed record ConsumerRouteShare(Platform Form, string Variant, string System, int Major, string Hardware, bool Generic, int Units);

internal sealed record ConsumerListing(string Id, string Company, GameGenre Genre, GameTheme Theme, double Price,
    double Ownership, RegionalMarketOffer[] TasteOffers, bool OmitPrice = false);

#if DEBUG
internal sealed class ConsumerAllocateBench
{
    private const int Workers = 4, Warmup = 4, Samples = 24;
    private sealed record Input(string Region, int Year, double Income, ConsumerRegionDemand Market,
        ConsumerListing[] Listings, double[] Holdings, int Routes);
    private sealed record AwardBits(string Id, long Price, long[] Cohorts, long[] OpeningCohorts);
    private sealed record Output(long[] Waiting, AwardBits[] Awards);
    private readonly Dictionary<string, Input> _inputs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Output> _originals = new(StringComparer.Ordinal);
    private double _freezeMs, _originalCaptureMs;
    private Exception _captureError;
    internal bool ShouldReport => _captureError != null || _inputs.Values.Any(input => input.Listings.Length != 0);

    private static long Timestamp() => System.Diagnostics.Stopwatch.GetTimestamp();
    private static double Elapsed(long start) => System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    private static long[] Bits(double[] values) => Array.ConvertAll(values, BitConverter.DoubleToInt64Bits);

    internal void CaptureInputs(string region, int year, double income, ConsumerRegionDemand market,
        List<ConsumerListing> listings, double[] holdings, Func<int> countRoutes)
    {
        if (_captureError != null) return;
        try
        {
            long start = Timestamp();
            // Offer records contain only immutable scalars and strings. Freeze their arrays, too.
            var offers = listings.Select(listing => listing with {
                TasteOffers = listing.TasteOffers.Select(offer => offer with { }).ToArray()
            }).ToArray();
            _inputs.Add(region, new(region, year, income, CopyMarket(market), offers, (double[])holdings.Clone(), countRoutes()));
            _freezeMs += Elapsed(start);
        }
        catch (Exception error) { _captureError = error; }
    }

    internal void CaptureOriginal(string region, ConsumerRegionDemand market)
    {
        if (_captureError != null) return;
        try
        {
            long start = Timestamp();
            _originals.Add(region, Capture(market));
            _originalCaptureMs += Elapsed(start);
        }
        catch (Exception error) { _captureError = error; }
    }

    private static ConsumerRegionDemand CopyMarket(ConsumerRegionDemand market) => new() {
        Population = (double[])market.Population.Clone(), Opening = (double[])market.Opening.Clone(),
        Returning = (double[])market.Returning.Clone(), Used = (double[])market.Used.Clone(),
        Funds = (double[])market.Funds.Clone(), Waiting = new double[ConsumerChoice.CohortCount]
    };

    private static Output Capture(ConsumerRegionDemand market) => new(Bits(market.Waiting),
        market.Awards.Select(row => new AwardBits(row.Key, BitConverter.DoubleToInt64Bits(row.Value.Price),
            Bits(row.Value.Cohorts), Bits(row.Value.OpeningCohorts))).ToArray());

    private static void Compare(string region, Output original, Output replay)
    {
        if (!original.Waiting.AsSpan().SequenceEqual(replay.Waiting) || original.Awards.Length != replay.Awards.Length)
            throw new InvalidOperationException($"{region}: Waiting or award count differs");
        for (int i = 0; i < original.Awards.Length; i++)
        {
            var a = original.Awards[i];
            var b = replay.Awards[i];
            if (a.Id != b.Id || a.Price != b.Price || !a.Cohorts.AsSpan().SequenceEqual(b.Cohorts) ||
                !a.OpeningCohorts.AsSpan().SequenceEqual(b.OpeningCohorts))
                throw new InvalidOperationException($"{region}: award {i} ({a.Id}) differs");
        }
    }

    private static object Stats(IEnumerable<double> times)
    {
        var values = times.Order().ToArray();
        return new { median = (values[(values.Length - 1) / 2] + values[values.Length / 2]) / 2,
            p95 = values[(int)Math.Ceiling(values.Length * .95) - 1] };
    }

    private sealed record Timing(double PrepareMs, double DispatchAndComputeMs, double MergeMs, double TotalMs);

    private static (Timing Timing, Output[] Outputs) Run(Input[] inputs, bool parallel)
    {
        long start = Timestamp();
        var markets = inputs.Select(input => CopyMarket(input.Market)).ToArray();
        double prep = Elapsed(start);
        long phase = Timestamp();
        void Work(int i)
        {
            var input = inputs[i];
            ConsumerChoice.Allocate(markets[i], input.Region, input.Year, input.Income, input.Listings, input.Holdings);
        }
        // Parallel.For joins its workers before returning or propagating a fault.
        if (parallel) System.Threading.Tasks.Parallel.For(0, inputs.Length,
            new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Workers }, Work);
        else for (int i = 0; i < inputs.Length; i++) Work(i);
        double compute = Elapsed(phase);
        phase = Timestamp();
        var outputs = markets.Select(Capture).ToArray(); // main-thread merge in fixed slot order
        double merge = Elapsed(phase);
        return (new(prep, compute, merge, Elapsed(start)), outputs);
    }

    internal void Report(GameManager game, int frameMonth)
    {
        try
        {
            if (_captureError != null) throw new InvalidOperationException("allocation sample capture failed", _captureError);
            var regions = RegionalMarket.Regions.ToArray();
            if (regions.Length != 5 || _inputs.Count != 5 || _originals.Count != 5)
                throw new InvalidOperationException("expected one complete five-region frame");
            var inputs = regions.Select(region => _inputs[region]).ToArray();
            var originals = regions.Select(region => _originals[region]).ToArray();
            var replay = game.ReplayStreams;
            var rng = replay.Positions.ToArray();
            int clock = game.GameMonth, kernel = game.Kernel.Month;
            var before = game.IndustryWorldHash();
            int[] collections = [GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2)];
            var serial = new Timing[Samples];
            var parallel = new Timing[Samples];
            for (int pair = 0; pair < Warmup + Samples; pair++)
            {
                bool parallelFirst = pair % 2 != 0;
                var first = Run(inputs, parallelFirst);
                var second = Run(inputs, !parallelFirst);
                for (int i = 0; i < inputs.Length; i++)
                {
                    Compare(regions[i], originals[i], first.Outputs[i]);
                    Compare(regions[i], originals[i], second.Outputs[i]);
                }
                if (pair < Warmup) continue;
                serial[pair - Warmup] = parallelFirst ? second.Timing : first.Timing;
                parallel[pair - Warmup] = parallelFirst ? first.Timing : second.Timing;
            }
            if (clock != game.GameMonth || kernel != game.Kernel.Month || !ReferenceEquals(replay, game.ReplayStreams) ||
                !rng.SequenceEqual(replay.Positions) || before != game.IndustryWorldHash())
                throw new InvalidOperationException("world, clocks or replay positions changed during allocation benchmark");

            static object Summarize(Timing[] rows) => new {
                prepareMs = Stats(rows.Select(row => row.PrepareMs)),
                dispatchAndComputeMs = Stats(rows.Select(row => row.DispatchAndComputeMs)),
                mergeMs = Stats(rows.Select(row => row.MergeMs)), totalMs = Stats(rows.Select(row => row.TotalMs))
            };
            static string Fingerprint<T>(T value) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(value, new System.Text.Json.JsonSerializerOptions {
                    NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
                })));
            string inputSha256 = Fingerprint(inputs), outputSha256 = Fingerprint(originals);
            Godot.GD.Print("CONSUMER_ALLOCATE_BENCH_PASS " + System.Text.Json.JsonSerializer.Serialize(new {
                frameMonth, clock, kernel, seed = replay.Seed, scope = "precomputed-quote/Allocate", worldHash = before,
                inputSha256, outputSha256, maxWorkers = Workers, warmupPairs = Warmup, measuredPairs = Samples,
                regions = inputs.Select(input => new { input.Region, listings = input.Listings.Length, routes = input.Routes }),
                freezeMs = _freezeMs, originalCaptureMs = _originalCaptureMs, serial = Summarize(serial), parallel = Summarize(parallel),
                processGcCollections = collections.Select((count, generation) => GC.CollectionCount(generation) - count)
            }));
        }
        catch (Exception error)
        {
            throw new InvalidOperationException($"CONSUMER_ALLOCATE_BENCH_FAIL month={frameMonth}", error);
        }
    }
}
#endif

internal static class ConsumerChoice
{
    internal const double Epsilon = .0001;
    private static readonly double[] Spend = [27, 58, 115];
    private static readonly double[] PriceSensitivity = [1.4, 1.0, .55];
    private static readonly double[] Patience = [.72, .56, .40];
    private static readonly double[] PurchaseFrequency = [.78, 1.0, 1.30];
    private static readonly double[] RecoveryMonths = [16, 10, 6];
    internal const int IncomeBands = 3;
    internal const int HoldingsLength = 22 * CohortCount;

    internal static (double[] Shares, double[] Ability) IncomeMix(string region, int year) => IncomeMix(region, year, null);

    internal static (double[] Shares, double[] Ability) IncomeMix(string region, int year, string economyCode)
    {
        IReadOnlyList<EconomyInfo> economies = economyCode == null ? EconomicRegionCatalog.Economies(region) : [];
        double[] shares = new double[3], ability = new double[3];
        if (economyCode != null || economies.Count == 0)
        {
            economyCode ??= EconomicRegionCatalog.DefaultEconomy(region) ?? EconomyData.Default(region);
            var data = EconomyData.Get(economyCode, year);
            shares = [data.LowShare, data.MiddleShare, data.HighShare];
            ability = [data.Low, data.Middle, data.High];
        }
        else
        {
            double totalComputers = economies.Sum(e => (double)Math.Max(0, EconomyData.Get(e.Code, year).Computers));
            double[] tierUsers = new double[3], tierAbility = new double[3];
            foreach (var e in economies)
            {
                var data = EconomyData.Get(e.Code, year);
                double computers = Math.Max(0, data.Computers);
                double[] tierShares = [data.LowShare, data.MiddleShare, data.HighShare];
                double[] tierValues = [data.Low, data.Middle, data.High];
                for (int i = 0; i < 3; i++)
                {
                    double users = computers * Math.Max(0, tierShares[i]);
                    tierUsers[i] += users;
                    tierAbility[i] += users * (double.IsFinite(tierValues[i]) ? tierValues[i] : 0);
                }
            }
            if (totalComputers > 0)
                for (int i = 0; i < 3; i++)
                {
                    shares[i] = tierUsers[i] / totalComputers;
                    ability[i] = tierUsers[i] > 0 ? tierAbility[i] / tierUsers[i] : 0;
                }
        }
        double total = shares.Sum();
        if (!double.IsFinite(total) || total <= 0)
            shares = economyCode == null ? [0, 0, 0] : [1d / 3, 1d / 3, 1d / 3];
        else for (int i = 0; i < shares.Length; i++) shares[i] = Math.Max(0, shares[i] / total);
        return (shares, ability);
    }

    internal static double[] RecoverHoldings(ConsumerGenreHoldings prior, int month)
    {
        var result = new double[HoldingsLength];
        if (prior == null) return result;
        for (int i = 0; i < result.Length; i++)
        {
            double recovery = RecoveryMonths[(i % CohortCount) / Tastes.Count];
            result[i] = prior.Units[i] * Math.Exp(-Math.Max(0, month - prior.Month) / recovery);
        }
        return result;
    }

    internal static int HoldingIndex(GameGenre genre, int cohort) => (int)genre * CohortCount + cohort;

    private static double Saturation(double holdings, double population, int income) =>
        1 / (1 + (4 - income) * holdings / Math.Max(1, population * .12));
    internal static IReadOnlyList<MarketBuyer> Tastes { get; } = [MarketBuyer.CorePlayer, MarketBuyer.CasualPlayer,
        MarketBuyer.NarrativePlayer, MarketBuyer.SocialPlayer];
    internal const int CohortCount = 12;

    // Fixed taste groups partition the geography once. Mobile skews casual/social. Regions
    // differ in the same four preferences without creating an extra audience for each genre.
    private static double[] TasteMix(string region, double mobileShare) => EconomicRegionCatalog.LegacyId(region) switch
    {
        "EA" => [.20 - .07 * mobileShare, .40, .22, .18 + .07 * mobileShare],
        "EM" => [.19 - .08 * mobileShare, .47, .12, .22 + .08 * mobileShare],
        _ => [.23 - .08 * mobileShare, .45, .18, .14 + .08 * mobileShare]
    };

    internal static bool ValidUnits(double[] values) => values is { Length: CohortCount } &&
        values.All(x => double.IsFinite(x) && x >= 0);

    // Every device contributes to opportunity, but a secondary device is not a second person.
    internal static double DistinctHouseholds(double pc, double console, double mobile)
    {
        double primary = Math.Max(pc, Math.Max(console, mobile));
        return primary + .35 * Math.Max(0, pc + console + mobile - primary);
    }

    internal static ConsumerRegionDemand OpenRegion(string region, int year, double households, double opportunities, double nominalIncome,
        double mobileShare, ConsumerRegionDemand previous, string economyCode = null)
    {
        var result = new ConsumerRegionDemand { Population = new double[CohortCount], Opening = new double[CohortCount],
            Funds = new double[CohortCount], Used = new double[CohortCount], Returning = new double[CohortCount],
            Waiting = new double[CohortCount], CheckoutWaiting = new double[CohortCount] };
        var tastes = TasteMix(region, Math.Clamp(mobileShare, 0, 1));
        var (incomes, ability) = IncomeMix(region, year, economyCode);
        double frequency = incomes.Select((share, income) => share * PurchaseFrequency[income]).Sum();
        if (frequency <= 0) return result;
        for (int i = 0; i < CohortCount; i++)
        {
            int income = i / Tastes.Count;
            double share = incomes[income] * tastes[i % Tastes.Count];
            result.Population[i] = households * share;
            result.Opening[i] = Math.Min(.92 * result.Population[i], opportunities * share * PurchaseFrequency[income] / frequency);
            // CSV ability already represents the income tier. Convert its index to currency once.
            result.Funds[i] = Math.Max(0, nominalIncome * Spend[1] * (double.IsFinite(ability[income]) ? ability[income] : 0));
            if (previous != null)
                result.Returning[i] = Math.Min(Patience[income] * (previous.Waiting[i] + previous.CheckoutWaiting[i]),
                    Math.Min(.30 * result.Opening[i], result.Population[i] - result.Opening[i]));
        }
        return result;
    }

    private static double Affinity(GameGenre genre, int taste) => (genre, taste) switch
    {
        (GameGenre.ACT or GameGenre.FPS or GameGenre.FTG or GameGenre.ROG or GameGenre.SUR or GameGenre.RTS or GameGenre.SLG, 0) => 1.65,
        (GameGenre.PZL or GameGenre.MUS or GameGenre.SIM or GameGenre.ETC or GameGenre.RAC or GameGenre.TOW, 1) => 1.55,
        (GameGenre.RPG or GameGenre.AVG or GameGenre.VIS or GameGenre.HOR or GameGenre.MOV, 2) => 1.80,
        (GameGenre.MOBA or GameGenre.MMO or GameGenre.SPO or GameGenre.SAN or GameGenre.ETC, 3) => 1.75,
        _ => .82
    };

    private static double ThemeAffinity(GameTheme theme, int taste) => (theme, taste) switch
    {
        (GameTheme.War or GameTheme.Cyberpunk or GameTheme.Ninja or GameTheme.Dungeon, 0) => 1.23,
        (GameTheme.Comedy or GameTheme.School or GameTheme.Workplace or GameTheme.Modern, 1) => 1.22,
        (GameTheme.Fantasy or GameTheme.Mystery or GameTheme.Romance or GameTheme.Historical or GameTheme.Myth, 2) => 1.28,
        (GameTheme.Space or GameTheme.Pirate or GameTheme.PostApoc or GameTheme.SciFi, 3) => 1.20,
        _ => .96
    };

    private static double Weight(ConsumerListing listing, int taste, int income, double funds, double fundsNormal, string region, int year)
    {
        if (!listing.OmitPrice && listing.Price > funds) return 0;
        var offer = listing.TasteOffers[taste];
        double visibility = Math.Clamp(offer.Reach * (2 - Math.Clamp(offer.AgeMonths / 12d, 0, 1)) * offer.FreeDiscovery *
            RegionalMarket.AdDiscovery(offer.AdBudget, offer.AdMonths, offer.AdMatch), 0, offer.ReachLimit);
        var (performance, price, reputation) = taste switch
        {
            0 => (1d, .80, 1.20), 1 => (.50, 1.30, 1.0), 2 => (.40, 1.0, 1.40), _ => (.50, 1.0, .80)
        };
        double ratio = listing.Price / Math.Max(1, offer.FairPrice * fundsNormal);
        double priceFit = listing.OmitPrice ? 0 : price * PriceSensitivity[income] * Math.Log(RegionalMarket.PriceCoefficient(ratio));
        double quality = performance * Math.Log(offer.PerformanceRatio) + priceFit + reputation *
            RegionalMarket.Reputation(offer.ExpertRating, offer.PlayerRating, offer.PeerRating, offer.AgeMonths, offer.Installed, 0);
        double trust = offer.HighAdTier && offer.PlayerRating < 60 ? .75 : 1;
        double utility = Math.Exp(Math.Clamp(quality / RegionalMarket.Temperature(region, year), -12, 8));
        return visibility * utility * trust * offer.Conversion * Affinity(listing.Genre, taste) *
            ThemeAffinity(listing.Theme, taste) * (1 - listing.Ownership);
    }

    internal static void Allocate(ConsumerRegionDemand region, string id, int year, double nominalIncome,
        IEnumerable<ConsumerListing> listings, double[] genreHoldings)
    {
        region.Awards.Clear();
        var rows = listings.OrderBy(offer => offer.Id, StringComparer.Ordinal).ToArray();
        var substitutes = rows.Select((offer, index) => (offer, index)).GroupBy(row =>
            (row.offer.Company, row.offer.Genre, row.offer.Theme)).Select(group => group.Select(row => row.index).ToArray()).ToArray();
        var weights = new double[rows.Length];
        for (int i = 0; i < CohortCount; i++)
        {
            int taste = i % Tastes.Count;
            double active = Math.Max(0, region.Opening[i] + region.Returning[i] - region.Used[i]);
            double fresh = Math.Max(0, region.Opening[i] - region.Used[i]);
            double funds = region.Funds[i];
            int income = i / Tastes.Count;
            double incomeFit = nominalIncome * Spend[income] / Spend[1];
            double inaccessible = 0;
            for (int j = 0; j < rows.Length; j++)
            {
                var offer = rows[j];
                weights[j] = Weight(offer, taste, income, funds, incomeFit, id, year) *
                    Saturation(genreHoldings[HoldingIndex(offer.Genre, i)], region.Population[i], income);
                if (funds < offer.Price && offer.Price <= funds * 1.65)
                    inaccessible += offer.TasteOffers[taste].Reach * (1 - offer.Ownership);
            }
            // Similar titles share discovery and marketing attention within a company.
            // The strongest appeal stays, while additional near-identical titles add 30% of theirs.
            foreach (var group in substitutes)
            {
                if (group.Length == 1) continue;
                double sum = 0, strongest = 0;
                foreach (int j in group) { sum += weights[j]; strongest = Math.Max(strongest, weights[j]); }
                if (sum <= 0) continue;
                double factor = .30 + .70 * strongest / sum;
                foreach (int j in group) weights[j] *= factor;
            }
            double total = weights.Sum();
            var (leave, wait) = OutsideOptions(taste, income, total, inaccessible);
            double denominator = total + leave + wait;
            for (int j = 0; j < rows.Length; j++)
            {
                if (weights[j] <= 0 || active <= 0) continue;
                var row = rows[j];
                if (!region.Awards.TryGetValue(row.Id, out var award))
                    region.Awards.Add(row.Id, award = new ConsumerAward(row.Price, new double[CohortCount]) { OpeningCohorts = new double[CohortCount] });
                award.Cohorts[i] = active * weights[j] / denominator;
                award.OpeningCohorts[i] = Math.Min(award.Cohorts[i], fresh * weights[j] / denominator);
            }
            // Only fresh non-buyers enter the queue. Returning cohorts buy or lapse this month.
            region.Waiting[i] = fresh * wait / denominator;
        }
    }

    private static (double Leave, double Wait) OutsideOptions(int taste, int income, double total, double inaccessible) =>
        ((taste == 1 ? 1.45 : 1.10) * (1.15 - .12 * income),
            Math.Min(.65, (.13 + .17 * Patience[income]) * total + .40 * inaccessible));

    internal static IReadOnlyList<ConsumerIncomeAppeal> Preview(string id, int year, double nominalIncome, double population,
        GameGenre genre, GameTheme theme, double? price, double? quality, IEnumerable<ConsumerListing> publicOffers,
        double knownPurchaseShare = 0)
    {
        const string candidateId = "preview";
        double value = Math.Clamp(quality ?? 50, 0, 100);
        double fair = 15 + 25 * Math.Clamp((value - 20) / 60, 0, 1) + 20;
        var candidate = PublicListing(candidateId, candidateId, genre, theme, price ?? 0, value, fair, 0) with { OmitPrice = price == null };
        var competitors = publicOffers.ToArray();
        var market = OpenRegion(id, year, Math.Max(population, 10), Math.Max(1, population / 10), nominalIncome, 0, null);
        var holdings = new double[HoldingsLength];
        for (int i = 0; i < CohortCount; i++) holdings[HoldingIndex(genre, i)] = knownPurchaseShare * market.Population[i];
        Allocate(market, id, year, nominalIncome, competitors.Append(candidate), holdings);
        var result = new ConsumerIncomeAppeal[IncomeBands];
        for (int band = 0; band < IncomeBands; band++)
        {
            int start = band * Tastes.Count;
            double openings = market.Opening.AsSpan(start, Tastes.Count).ToArray().Sum();
            double chance = market.Awards.TryGetValue(candidateId, out var award)
                ? award.Cohorts.AsSpan(start, Tastes.Count).ToArray().Sum() / openings : 0;
            double funds = market.Funds[start];
            string reason = price == null ? "price_unknown" : population <= 0 ? "no_market" : price > funds ? "over_budget" :
                quality == null ? "quality_unknown" : knownPurchaseShare >= .025 ? "ownership" :
                competitors.Any(offer => offer.Genre == genre && (offer.OmitPrice || offer.Price <= funds)) ? "competition" : "taste";
            result[band] = new(band, population <= 0 && price != null ? null : Math.Clamp(chance, 0, 1), reason);
        }
        return result;
    }

    internal static ConsumerListing PublicListing(string id, string company, GameGenre genre, GameTheme theme,
        double price, double quality, double fair, int age)
    {
        var offer = new RegionalMarketOffer(id, Math.Max(.01, quality / 50), price, fair, 0, quality, quality, quality, age)
        { Reach = .40, ReachLimit = .75 };
        return new(id, company, genre, theme, price, 0, Enumerable.Repeat(offer, Tastes.Count).ToArray());
    }

    internal static (double WalkUp, double Preordered) AcquiredCopies(GameTradeLine line)
    {
        // Preorders includes initial returns. Paid already reflects those refunds.
        return line.Preorders > 0 ? (0, line.Paid) : (line.Paid + (double)line.Used, 0);
    }

    internal static int ApplyPreorderOverlap(List<GameRegionOrder> orders, string preorderRegion, int preorders, double overlap)
    {
        var local = orders.Select((order, index) => (Order: order, Index: index))
            .Where(row => row.Order.Region == preorderRegion).ToArray();
        int original = (int)Math.Min(int.MaxValue, local.Sum(row => row.Order.Units));
        int distinct = (int)Math.Round(Math.Max(0, original - preorders * overlap));
        if (distinct == original) return 0;
        var pieces = GameTradeMath.Split(distinct, local.Select(row => row.Order.Units).ToArray());
        for (int i = local.Length - 1; i >= 0; i--)
        {
            var (order, index) = local[i];
            int units = pieces[i];
            if (units == 0) orders.RemoveAt(index);
            else
            {
                double share = units / order.Units;
                orders[index] = order with { Units = units, Gross = order.Gross * share, Imported = order.Imported * share };
            }
        }
        return original - distinct;
    }

    internal static void Checkout(ConsumerRegionDemand market, ConsumerAward award, double acquired, double[] holdings, GameGenre genre,
        int preorderOverlap = 0, GameTradeLine[] funded = null)
    {
        double awarded = award.Units;
        double quoted = award.Routes.Length > 0 ? award.Routes.Sum(route => (double)route.Units) : Math.Floor(awarded);
        var delivered = new double[CohortCount];
        var kept = new double[CohortCount];
        foreach (var line in funded ?? [])
        {
            var refunds = ConsumerSettlementLedger.RefundsBySlice(line);
            for (int i = 0; i < refunds.Length; i++)
            {
                var slice = line.ConsumerAuthorizations[i];
                int start = slice.Pool.IncomeBand * Tastes.Count;
                double opening = award.OpeningCohorts.Skip(start).Take(Tastes.Count).Sum();
                for (int taste = start; taste < start + Tastes.Count; taste++)
                {
                    double share = award.OpeningCohorts[taste] / opening;
                    delivered[taste] += slice.Units * share;
                    kept[taste] += (slice.Units - refunds[i]) * share;
                }
            }
        }
        double legacyAcquired = acquired - (funded?.Sum(line => (double)line.Paid) ?? 0);
        double deliveredUnits = funded?.Sum(line => (double)line.Paid + line.Refunds) ?? 0;
        double residualAward = Math.Max(0, awarded - deliveredUnits);
        double residualQuoted = Math.Max(0, quoted - deliveredUnits);
        double missed = residualQuoted > 0 ? Math.Clamp((residualQuoted - preorderOverlap - legacyAcquired) / residualQuoted, 0, 1) : quoted > 0 ? 0 : 1;
        for (int i = 0; i < CohortCount; i++)
        {
            double attempts = award.Cohorts[i];
            double residual = Math.Max(0, attempts - delivered[i]);
            double bought = residualAward > 0 ? legacyAcquired * residual / residualAward : 0;
            double active = market.Opening[i] + market.Returning[i];
            // Untouched channels keep their historical waiting model. Only funded deliveries consume
            // an explicitly attributed opening-buyer slice before waiting is allocated.
            double fresh = deliveredUnits > 0 ? award.OpeningCohorts[i]
                : active > 0 ? attempts * market.Opening[i] / active : 0;
            market.CheckoutWaiting[i] += .60 * missed * Math.Max(0, fresh - delivered[i]);
            market.Used[i] += attempts;
            holdings[HoldingIndex(genre, i)] += bought + kept[i];
        }
    }

    // Confirmed orders were placed previously, so their fulfilment updates possession only.
    // Legacy preorder receipts do not retain income, so use the affordable, genre-weighted household mix.
    internal static void RecordPreorderPossession(ConsumerRegionDemand market, GameGenre genre, double price,
        double acquired, double[] holdings)
    {
        var weights = new double[CohortCount];
        for (int i = 0; i < weights.Length; i++)
            if (market.Funds[i] >= price) weights[i] = market.Population[i] * Affinity(genre, i % Tastes.Count);
        double total = weights.Sum();
        if (total <= 0)
        {
            for (int i = 0; i < weights.Length; i++) weights[i] = market.Population[i];
            total = weights.Sum();
        }
        for (int i = 0; i < weights.Length; i++)
            holdings[HoldingIndex(genre, i)] += acquired * (total > 0 ? weights[i] / total : 1d / weights.Length);
    }
}

internal sealed record ConsumerMarketRegionSummary(string Region, int Month, double Purchases);
internal sealed record ConsumerIncomeAppeal(int IncomeBand, double? Attraction, string Reason);
internal sealed record ConsumerAppealEstimate(string Region, IReadOnlyList<ConsumerIncomeAppeal> Bands,
    double? LocalPrice = null, double? ComparableLocalPrice = null, int DisclosedRivalTitles = 0);

public partial class IndustryCampaignData
{
    public ConsumerChoiceState ConsumerChoice { get; set; } = new();
}

public partial class GameManager
{
    internal ConsumerChoiceState GameConsumers => Industry.ConsumerChoice;

    internal ConsumerAppealEstimate PreviewConsumerAppeal(string region, GameGenre genre, GameTheme theme, double? price,
        double? performance = null, bool isFree = false, string excludeProductId = null)
    {
        if (!RegionalMarket.Regions.Contains(region) || !Enum.IsDefined(genre) || !Enum.IsDefined(theme)) return new(region, []);
        using var scope = BeginGameWizardPreview();
        int month = GameMonth;
        int year = CalendarYearAt(month);
        double nominal = HasIndustryCampaign ? RegionalNominalPurchasingPower(region) : RegionalMarket.PurchasingPower(region);
        int observation = month - 1;
        var projects = _devMgr.CompletedProjects;
        var owned = excludeProductId == null ? null : projects.FirstOrDefault(game => game.ExistingDesktopId == excludeProductId);
        double? quote = isFree ? 0 : price is double sticker && double.IsFinite(sticker) && sticker > 0
            ? RegionalMarket.RegionalPrice(sticker, owned?.Market?.RegionPriceTiers.GetValueOrDefault(region) ?? RegionalPriceTier.Parity)
            : null;
        if (performance is double score && !double.IsFinite(score)) performance = null;
        var deviceCounts = new[] { Platform.PC, Platform.Console, Platform.Mobile }.Select(form =>
            WizardGameDeviceCohorts(region, form, month).Sum(cohort => cohort.Units)).ToArray();
        var listings = new List<ConsumerListing>();
        var ownCategory = projects.Where(game => game.IsReleased && game.Market != null && game.Genre == genre).ToArray();
        foreach (var game in ownCategory.Where(game => game.ExistingDesktopId != excludeProductId && game.MonthsOnMarket < game.SalesLifetimeMonths))
            Observe(game.ExistingDesktopId, "player", game.Theme, game.ReleaseReviewScore, game.OriginalReleaseMonth, game.Market, observation);
        // Use the read-only register directly. The legacy observation helper can rebuild its cache on demand.
        var evidence = HasIndustryCampaign ? AddPublishedConsumerReports(listings, Intel.ObserveRecentGameReleases(genre, month), genre, month) : default;
        double households = ConsumerChoice.DistinctHouseholds(deviceCounts[0], deviceCounts[1], deviceCounts[2]);
        double knownPurchases = ownCategory.SelectMany(game => game.Market.Receipts)
            .Where(receipt => receipt.Month <= observation && receipt.Month >= observation - 11)
            .Sum(receipt => (receipt.Trade?.Lines ?? []).Where(line => line.Region == region)
                .Sum(line => (double)line.Paid + line.Used) * Math.Exp((receipt.Month - month) / 10d));
        return new(region, ConsumerChoice.Preview(region, year, nominal, households, genre, theme, quote, performance, listings,
            Math.Clamp(knownPurchases / Math.Max(1, households), 0, 1)), quote, evidence.ComparablePrice, evidence.ReportCount);

        void Observe(string id, string company, GameTheme productTheme, double rating, int launch, GameSalesAccount account, int cutoff)
        {
            if (string.IsNullOrWhiteSpace(id)) return;
            var close = account.Receipts.LastOrDefault(receipt => receipt.Month <= cutoff && receipt.Month >= cutoff - 2 && receipt.Pricing != null &&
                receipt.Trade?.Lines.Any(line => line.Region == region && line.Paid > 0) == true);
            if (close == null) return;
            var local = close.Trade.Lines.Where(line => line.Region == region && line.Paid > 0);
            double observedPrice = close.Pricing.Model == PriceModel.Free ? 0 : local.Sum(line => line.Price * line.Paid) / local.Sum(line => (double)line.Paid);
            double fair = 35 + Math.Clamp(rating, 0, 100) * .25;
            listings.Add(ConsumerChoice.PublicListing(id, company, genre, productTheme, observedPrice, rating, fair, Math.Max(0, month - launch)));
        }
    }

    internal static (double? ComparablePrice, int ReportCount) AddPublishedConsumerReports(List<ConsumerListing> listings, IEnumerable<CompetitorGameReleaseReport> reports,
        GameGenre genre, int month)
    {
        var comparable = listings.Where(listing => listing.Price > 0).Select(listing => listing.Price).Order().ToArray();
        double? referenceTicket = comparable.Length == 0 ? null :
            (comparable[(comparable.Length - 1) / 2] + comparable[comparable.Length / 2]) / 2;
        int count = 0;
        foreach (var report in reports.Where(report => report.Available <= month && report.CompanyId != 0 &&
            report.Genre == genre && month - report.MarketMonth is >= 0 and <= 12))
        {
            // Release disclosures contain no rival price or quality. A local observed comparable can
            // stand in for price; otherwise use a price-neutral and quality-neutral competitor.
            double fair = referenceTicket ?? ProductPricing.GameRecommendation(.5f);
            listings.Add(ConsumerChoice.PublicListing(report.WorkId, report.StudioId, genre, report.Theme ?? GameTheme.Modern,
                referenceTicket ?? 0, 50, fair, month - report.MarketMonth) with { OmitPrice = referenceTicket == null });
            count++;
        }
        return (referenceTicket, count);
    }

    internal IReadOnlyList<ConsumerMarketRegionSummary> ConsumerMarketSummary()
    {
        int month = GameMonth - 1;
        if (month < 0) return [];
        var receipts = _devMgr.CompletedProjects.SelectMany(game => game.Market?.Receipts ?? [])
            .Where(receipt => receipt.Month >= Math.Max(0, month - 1) && receipt.Month <= month)
            .SelectMany(receipt => (receipt.Trade?.Lines ?? []).Select(line => (receipt.Month, Line: line)))
            .ToLookup(row => (row.Month, row.Line.Region));
        return Enumerable.Range(Math.Max(0, month - 1), Math.Min(2, month + 1)).SelectMany(closed =>
            RegionalMarket.Regions.Select(region => new ConsumerMarketRegionSummary(region, closed,
                receipts[(closed, region)].Sum(row => row.Line.Preorders == 0 ? (double)row.Line.Paid : 0)))).ToArray();
    }
}
