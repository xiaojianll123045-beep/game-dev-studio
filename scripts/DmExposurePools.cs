using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public sealed class DmExposurePools
{
    private readonly record struct PoolKey(string Economy, string Platform, DmExposureSource Source, string Match);
    private readonly record struct Ranked(DmExposureListing Listing, double Rank);
    private readonly Dictionary<PoolKey, DmExposureListing[]> pools;
    private readonly IndustryReplayState randomDomain;
    public int Month { get; }
    public DmExposureSettings Settings { get; }

    private DmExposurePools(IndustryReplayState randomDomain, int month, DmExposureSettings settings,
        Dictionary<PoolKey, DmExposureListing[]> pools)
    {
        this.randomDomain = randomDomain;
        Month = month;
        Settings = settings;
        this.pools = pools;
    }

    public static DmExposurePools Freeze(int worldSeed, int month, IEnumerable<DmExposureListing> listings, DmExposureSettings settings = null) =>
        Freeze(unchecked((ulong)worldSeed), month, listings, settings);

    public static DmExposurePools Freeze(ulong worldSeed, int month, IEnumerable<DmExposureListing> listings, DmExposureSettings settings = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(month);
        ArgumentNullException.ThrowIfNull(listings);
        settings ??= new();
        if (settings.PoolCapacity is < 1 or > 50 || settings.RoundLimit is < 1 or > 3 ||
            settings.AttentionSlots is < 1 or > 15 || settings.MaxAccessiblePlatforms is < 0 or > 16 ||
            settings.MaxMatchKeys is < 0 or > 8 || settings.MaxExtraPulls is < 0 or > 30 ||
            settings.QuoteAlternatives is < 1 or > 4 || settings.MaxOtherActions is < 0 or > 16 ||
            settings.MaxBundles is < 0 or > 5 || !IsUnit(settings.DeviceInterestDecay) || !IsUnit(settings.DeviceInterestCap) ||
            !ValidWeight(settings.DefaultNoConsumptionWeight) || !ValidWeight(settings.DefaultWaitWeight) || !ValidWeight(settings.DefaultSaveWeight))
            throw new ArgumentException("Invalid exposure settings", nameof(settings));

        var domain = new IndustryReplayState { Seed = worldSeed };
        var buckets = new Dictionary<PoolKey, List<Ranked>>();
        foreach (var row in listings)
        {
            if (row == null || !row.LegalToExpose || row.Coverage <= 0 || month < row.VisibleFromMonth || month > row.VisibleThroughMonth) continue;
            if (!ValidOffer(row.Offer) || string.IsNullOrWhiteSpace(row.EconomyId) || !Enum.IsDefined(row.Source) ||
                !IsUnit(row.Coverage) || !ValidWeight(row.Priority))
                throw new ArgumentException("Invalid exposure listing", nameof(listings));
            string platform = string.IsNullOrWhiteSpace(row.ViewPlatformId) ? null : row.ViewPlatformId;
            bool platformOnly = row.Source is DmExposureSource.PlatformStore or DmExposureSource.PlatformChart or DmExposureSource.PlatformRecommendation;
            if (platformOnly && platform == null) throw new ArgumentException("Platform exposure requires a platform view", nameof(listings));
            if (row.Source == DmExposureSource.PhysicalShelf && platform != null)
                throw new ArgumentException("Physical shelf exposure belongs to a public view", nameof(listings));
            string match = row.Source is DmExposureSource.Following or DmExposureSource.Preference ? row.MatchKey : null;
            if (row.Source is not DmExposureSource.Following || !string.IsNullOrEmpty(match))
                Add(row with { ViewPlatformId = platform, MatchKey = match });
            if (row.Explore && row.Source != DmExposureSource.Exploration && row.Source != DmExposureSource.Following)
                Add(row with { Source = DmExposureSource.Exploration, ViewPlatformId = platform, MatchKey = null, Priority = 1 });
        }
        return new(domain, month, settings, buckets.ToDictionary(pair => pair.Key, pair => pair.Value.Select(entry => entry.Listing).ToArray()));

        void Add(DmExposureListing row)
        {
            var key = new PoolKey(row.EconomyId, row.ViewPlatformId, row.Source, row.MatchKey);
            if (!buckets.TryGetValue(key, out var bucket)) buckets[key] = bucket = new();
            double uniform = Unit(domain.DomainSeed(Key("dm-exposure", "pool", Number(month), row.EconomyId,
                row.ViewPlatformId, Number((int)row.Source), row.MatchKey, row.Offer.OfferId)));
            // Fixed-size weighted reservoir. Exploration always uses neutral priority.
            double priority = row.Source == DmExposureSource.Exploration ? 1 : Math.Clamp(row.Priority, 0.05, 20);
            var ranked = new Ranked(row, -Math.Log(Math.Max(uniform, 1.0 / (1UL << 53))) / priority);
            int duplicate = bucket.FindIndex(item => item.Listing.Offer.OfferId == row.Offer.OfferId);
            if (duplicate >= 0)
            {
                if (bucket[duplicate].Listing.Offer != row.Offer)
                    throw new ArgumentException("Conflicting exposure offer within one pool", nameof(listings));
                if (Compare(bucket[duplicate], ranked) <= 0) return;
                bucket.RemoveAt(duplicate);
            }
            int index = bucket.BinarySearch(ranked, Comparer<Ranked>.Create(Compare));
            if (index < 0) index = ~index;
            if (index >= settings.PoolCapacity) return;
            bucket.Insert(index, ranked);
            if (bucket.Count > settings.PoolCapacity) bucket.RemoveAt(settings.PoolCapacity);
        }
    }

    private static int Compare(Ranked a, Ranked b)
    {
        int rank = a.Rank.CompareTo(b.Rank);
        if (rank != 0) return rank;
        int id = StringComparer.Ordinal.Compare(a.Listing.Offer.OfferId, b.Listing.Offer.OfferId);
        return id != 0 ? id : b.Listing.Coverage.CompareTo(a.Listing.Coverage);
    }

    internal DmExposureListing[] Get(string economy, string platform, DmExposureSource source, string match = null) =>
        pools.TryGetValue(new(economy, platform, source, match), out var pool) ? pool : Array.Empty<DmExposureListing>();

    internal ulong Seed(string stage, DmExposureBuyer buyer, int round, params string[] parts) =>
        randomDomain.DomainSeed(Key("dm-exposure", stage, Number(Month), buyer.EconomyId, buyer.StableId, buyer.SeatId, Number(round), Key(parts)));

    private DmExposureBuyer seedBuyer;
    private int seedRound;
    private ulong reachPrefix, awarenessPrefix, considerPrefix, positionPrefix, choicePrefix;

    internal DmExposurePools WithDecisionSeedPrefixes(DmExposureBuyer buyer, int round)
    {
        var scoped = new DmExposurePools(randomDomain, Month, Settings, pools) { seedBuyer = buyer, seedRound = round };
        scoped.reachPrefix = scoped.SeedPrefix("reach", buyer, round);
        scoped.awarenessPrefix = scoped.SeedPrefix("awareness", buyer, round);
        scoped.considerPrefix = scoped.SeedPrefix("consider", buyer, round);
        scoped.positionPrefix = scoped.SeedPrefix("consider-position", buyer, round);
        scoped.choicePrefix = scoped.SeedPrefix("choice", buyer, round);
        return scoped;
    }

    internal ulong Seed(string stage, DmExposureBuyer buyer, int round, string scope)
    {
        if (!ReferenceEquals(seedBuyer, buyer) || seedRound != round || seedBuyer == null)
            return Seed(stage, buyer, round, new[] { scope });
        ulong prefix;
        switch (stage)
        {
            case "reach": prefix = reachPrefix; break;
            case "awareness": prefix = awarenessPrefix; break;
            case "consider": prefix = considerPrefix; break;
            case "consider-position": prefix = positionPrefix; break;
            default: return Seed(stage, buyer, round, new[] { scope });
        }
        HashLength(ref prefix, FrameLength(scope));
        HashFrame(ref prefix, scope);
        return IndustryReplayState.Mix(prefix ^ randomDomain.Seed);
    }

    internal DmExposureDecision.ObservationDraw ObservationSeeds => new()
    {
        Reach = reachPrefix, Awareness = awarenessPrefix, Consider = considerPrefix,
        Position = positionPrefix, Domain = randomDomain.Seed
    };
    internal ulong ChoicePrefix => choicePrefix;
    internal ulong ChoiceDomain => randomDomain.Seed;
    internal ulong SeedChoice(long start, string actionId)
    {
        ulong key = choicePrefix;
        Span<char> number = stackalloc char[20];
        start.TryFormat(number, out int written, provider: CultureInfo.InvariantCulture);
        HashLength(ref key, FrameLength(written) + FrameLength(actionId));
        HashLength(ref key, written);
        HashUtf8(ref key, number[..written]);
        HashFrame(ref key, actionId);
        return IndustryReplayState.Mix(key ^ randomDomain.Seed);
    }

    private ulong SeedPrefix(string stage, DmExposureBuyer buyer, int round)
    {
        ulong key = 14695981039346656037UL;
        HashFrame(ref key, "dm-exposure");
        HashFrame(ref key, stage);
        HashNumberFrame(ref key, Month);
        HashFrame(ref key, buyer.EconomyId);
        HashFrame(ref key, buyer.StableId);
        HashFrame(ref key, buyer.SeatId);
        HashNumberFrame(ref key, round);
        return key;
    }

    // All adjacent frame payloads are separated by ASCII length headers. Encoding each
    // payload independently therefore cannot split a valid UTF-16 surrogate pair.
    private static void HashFrame(ref ulong key, string value)
    {
        if (value == null) { HashUtf8(ref key, "-:"); return; }
        HashLength(ref key, value.Length);
        HashUtf8(ref key, value);
    }

    private static long FrameLength(string value) => value == null ? 2 : FrameLength(value.Length);

    private static long FrameLength(int length)
    {
        int digits = 1;
        for (int n = length; n >= 10; n /= 10) digits++;
        return (long)length + digits + 1;
    }

    private static void HashNumberFrame(ref ulong key, int value)
    {
        Span<char> number = stackalloc char[11];
        value.TryFormat(number, out int written, provider: CultureInfo.InvariantCulture);
        HashLength(ref key, written);
        HashUtf8(ref key, number[..written]);
    }

    private static void HashLength(ref ulong key, long length)
    {
        Span<char> number = stackalloc char[20];
        length.TryFormat(number, out int written, provider: CultureInfo.InvariantCulture);
        HashUtf8(ref key, number[..written]);
        HashUtf8Byte(ref key, (byte)':');
    }

    private static void HashUtf8(ref ulong key, ReadOnlySpan<char> value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            char ch = value[i];
            if (ch < 0x80) { HashUtf8Byte(ref key, (byte)ch); continue; }
            if (ch < 0x800)
            {
                HashUtf8Byte(ref key, (byte)(0xC0 | (ch >> 6)));
                HashUtf8Byte(ref key, (byte)(0x80 | (ch & 0x3F)));
                continue;
            }
            if (char.IsHighSurrogate(ch) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                int scalar = char.ConvertToUtf32(ch, value[++i]);
                HashUtf8Byte(ref key, (byte)(0xF0 | (scalar >> 18)));
                HashUtf8Byte(ref key, (byte)(0x80 | ((scalar >> 12) & 0x3F)));
                HashUtf8Byte(ref key, (byte)(0x80 | ((scalar >> 6) & 0x3F)));
                HashUtf8Byte(ref key, (byte)(0x80 | (scalar & 0x3F)));
                continue;
            }
            // Encoding.UTF8 replaces each isolated surrogate with U+FFFD.
            if (char.IsSurrogate(ch)) ch = (char)0xFFFD;
            HashUtf8Byte(ref key, (byte)(0xE0 | (ch >> 12)));
            HashUtf8Byte(ref key, (byte)(0x80 | ((ch >> 6) & 0x3F)));
            HashUtf8Byte(ref key, (byte)(0x80 | (ch & 0x3F)));
        }
    }

    private static void HashUtf8Byte(ref ulong key, byte value) =>
        key = unchecked((key ^ value) * 1099511628211UL);

    internal static string Key(params string[] parts) =>
        string.Concat(parts.Select(value => value == null ? "-:" : Number(value.Length) + ":" + value));

    internal static string Key(string first, string second) =>
        string.Create(checked((int)(FrameLength(first) + FrameLength(second))), (first, second), static (span, parts) =>
        {
            WriteFrame(ref span, parts.first);
            WriteFrame(ref span, parts.second);
        });

    internal static string Key(string first, string second, string third) =>
        string.Create(checked((int)(FrameLength(first) + FrameLength(second) + FrameLength(third))),
            (first, second, third), static (span, parts) =>
            {
                WriteFrame(ref span, parts.first);
                WriteFrame(ref span, parts.second);
                WriteFrame(ref span, parts.third);
            });

    private static void WriteFrame(ref Span<char> span, string value)
    {
        if (value == null)
        {
            "-:".AsSpan().CopyTo(span);
            span = span[2..];
            return;
        }
        value.Length.TryFormat(span, out int written, provider: CultureInfo.InvariantCulture);
        span[written] = ':';
        value.AsSpan().CopyTo(span[(written + 1)..]);
        span = span[(written + 1 + value.Length)..];
    }

    internal static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
    internal static double Unit(ulong bits) => (bits >> 11) * (1.0 / (1UL << 53));
    internal static bool ValidWeight(double value) => double.IsFinite(value) && value >= 0;
    private static bool IsUnit(double value) => ValidWeight(value) && value <= 1;
    internal static bool ValidOffer(DmExposureOffer offer) => offer != null &&
        !string.IsNullOrWhiteSpace(offer.OfferId) && !string.IsNullOrWhiteSpace(offer.ProductId) &&
        !string.IsNullOrWhiteSpace(offer.LicenseScopeId) && !string.IsNullOrWhiteSpace(offer.CategoryId) &&
        offer.PriceMinor >= 0 && offer.UseMinutes >= 0 && offer.SystemMajor >= 0 && Enum.IsDefined(offer.Kind) &&
        IsUnit(offer.ExpectedValue) && IsUnit(offer.ReachAppeal) && ValidWeight(offer.TrustMultiplier);
}
