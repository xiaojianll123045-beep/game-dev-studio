using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

// A recognition is permanent. These two shipped witnesses let a later planner borrow the
// actual module even when the source release has rolled out of the browsing history.
public sealed record IndustryCultureMarket(IndustryInfluenceWork Origin, int ModuleId, int RecognizedMonth,
    IndustryInfluenceWork Witness, IndustryInfluenceWork Alternate);
public sealed record IndustryCultureSource(string WorkId, string Title, GameGenre Genre, int ModuleId, int RecognizedMonth);
public sealed record IndustryCultureQuote(double Factor, ImmutableArray<IndustryCultureSource> Sources)
{
    internal static readonly IndustryCultureQuote Neutral = new(1, []);
}
public sealed record IndustryRivalCultureReceipt(int ModuleMask, int BaseUnits, int ExpandedUnits, IndustryCultureQuote Market);

internal sealed partial class IndustryInfluence
{
    internal const int AdoptionMonths = 48;
    private readonly Dictionary<(string, int), IndustryCultureMarket> _traditions = new();
    private readonly Dictionary<(GameGenre, int), IndustryCultureMarket> _segments = new();
    internal IEnumerable<IndustryCultureMarket> Markets => _traditions.Values.OrderBy(m => m.RecognizedMonth)
        .ThenBy(m => m.Origin.WorkId, StringComparer.Ordinal).ThenBy(m => m.ModuleId);

    private void Establish(IndustryInfluenceEvent entry)
    {
        var witness = entry.VariationWork;
        var alternate = entry.SupportingWorks.First(w => w.StudioId != witness.StudioId);
        Register(new(entry.Origin, entry.ModuleId, entry.Month, witness, alternate));
    }

    private void Register(IndustryCultureMarket market)
    {
        if (!_traditions.TryAdd((market.Origin.WorkId, market.ModuleId), market)) return;
        // Each distinct genre/module audience opens once, even if several lineages develop it.
        var key = (market.Origin.Genre, market.ModuleId);
        if (!_segments.TryGetValue(key, out var first) || market.RecognizedMonth < first.RecognizedMonth ||
            (market.RecognizedMonth == first.RecognizedMonth && string.CompareOrdinal(market.Origin.WorkId, first.Origin.WorkId) < 0))
            _segments[key] = market;
    }

    private static bool ValidMarket(IndustryCultureMarket m) => m != null && ValidWork(m.Origin) &&
        ValidWork(m.Witness) && ValidWork(m.Alternate) && m.Witness.StudioId != m.Alternate.StudioId &&
        ValidCredit(new(m.Origin, m.Origin, m.ModuleId), m.Witness.StudioId, m.Witness.ModuleMask, m.Witness.ReleaseMonth) &&
        ValidCredit(new(m.Origin, m.Origin, m.ModuleId), m.Alternate.StudioId, m.Alternate.ModuleMask, m.Alternate.ReleaseMonth) &&
        m.Witness.ReleaseMonth <= m.RecognizedMonth && m.Alternate.ReleaseMonth <= m.RecognizedMonth;

    private void RestoreMarkets(IEnumerable<IndustryCultureMarket> markets)
    {
        _traditions.Clear();
        _segments.Clear();
        if (markets != null)
            foreach (var market in markets.Where(ValidMarket)) Register(market);
        // Version 1 stored only the recognition cards. Rebuild all evidence that save retained.
        foreach (var entry in _culture) Establish(entry);
        if (markets != null) return;
        // V1 rival recognition can be replayed from shipped credits after card eviction.
        // A player market needs sales and retention evidence or a saved recognition.
        var evidence = new IndustryInfluence();
        foreach (var e in _events) evidence.Record(e.Adopter, new(e.Origin, e.Source, e.ModuleId), null);
        foreach (var market in evidence.Markets) Register(market);
    }

    internal IndustryCultureQuote Quote(GameGenre genre, int mask, int month, EngineeringAxes position = null)
    {
        if (mask == 0 || _segments.Count == 0) return IndustryCultureQuote.Neutral;
        var sources = ImmutableArray.CreateBuilder<IndustryCultureSource>();
        double support = 0;
        foreach (int module in Modules)
            if ((module & mask) != 0 && _segments.TryGetValue((genre, module), out var m) && month > m.RecognizedMonth)
            {
                sources.Add(new(m.Origin.WorkId, m.Origin.Title, genre, module, m.RecognizedMonth));
                support += position?.Affinity(m.Origin.Position) ?? 1;
            }
        return sources.Count == 0 ? IndustryCultureQuote.Neutral : new(1 + .2 * support, sources.ToImmutable());
    }

    // Distinct independent studios that copied a lineage recognised within the last `months`.
    internal IEnumerable<IndustryInfluenceEvent> RecognitionFollowers(int month, int months) => _events
        .Where(e => e.Origin.StudioId == PlayerStudioId && e.Adopter.StudioId != PlayerStudioId &&
            month - (long)e.Month is >= 0 and <= 48 &&
            _traditions.Values.Any(m => m.Origin.WorkId == e.Origin.WorkId && m.ModuleId == e.ModuleId &&
                e.Month > m.RecognizedMonth && month - (long)m.RecognizedMonth <= months));

    internal int FollowersOfRecognitions(int month, int months) => RecognitionFollowers(month, months)
        .Select(e => e.Adopter.StudioId).Distinct().Count();

    internal IndustryCultureMarket[] PromotedMarkets(int month) => Markets
        .Where(m => (long)month - m.RecognizedMonth is >= 1 and <= AdoptionMonths).ToArray();
}

public partial class CompetitorAI
{
    internal int EngineeringCrowding(GameProject project, int month)
    {
        var rules = DesignBlueprint.Rules;
        int mask = project.Blueprint.ModuleMask;
        // Query the bounded archive once at release. Same-month peers count, the title itself never does.
        double density = 0;
        foreach (var release in RivalDesignSources(month).Concat(ReleasedPlayerDesigns(month)))
        {
            var work = release.Work;
            int age = month - work.ReleaseMonth;
            if (work.WorkId == project.DesktopId || work.Genre != project.Genre || age < 0 || age >= rules.MarketWindow) continue;
            int shared = System.Numerics.BitOperations.PopCount((uint)(mask & work.ModuleMask));
            int combined = System.Numerics.BitOperations.PopCount((uint)(mask | work.ModuleMask));
            if (shared > 0) density += (1 - age / (double)rules.MarketWindow) * shared / combined *
                project.Blueprint.Engineering.Affinity(work.Position);
        }
        return (int)Math.Min(rules.MaxFatigue, Math.Round(density * rules.FatiguePerTitle));
    }

    public IReadOnlyList<IndustryCultureMarket> GetCultureMarkets() => _industry.Markets.ToArray();
    // Distinct independent studios that copied a lineage recognised within the last `months`.
    internal int CultureFollowerCount(int month, int months = 36) =>
        _industry.FollowersOfRecognitions(month, months);
    internal string[] CultureFollowerArchiveIds(int month, int months) => _industry.RecognitionFollowers(month, months)
        .Select(e => FormattableString.Invariant($"event/genre:{e.Origin.WorkId}:{e.ModuleId}")).Distinct(StringComparer.Ordinal).ToArray();
    public IndustryCultureQuote QuoteCultureMarket(GameGenre genre, int moduleMask, int month) => _industry.Quote(genre, moduleMask, month);
    internal IndustryCultureQuote QuoteCultureMarket(GameGenre genre, int mask, int month, EngineeringAxes position) => _industry.Quote(genre, mask, month, position);
}
