using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class DmGenreMarket
{
    internal static void CloseMonth(DmGenreState state, int month, IEnumerable<DmGenreExperience> experiences = null,
        IEnumerable<DmGenreRoute> routes = null, IEnumerable<DmGenreTrade> trades = null)
    {
        if (state.ClosedMonth >= month) return;
        if (state.FrozenMonth != month) throw new InvalidOperationException("Genre demand must freeze before close.");
        var played = ById(Items(experiences).Where(e => HasId(e.ExperienceId) && HasId(e.GenreId) && e.Players > 0
            && double.IsFinite(e.HoursPerPlayer) && e.HoursPerPlayer > 0
            && state.FrozenAudiences.ContainsKey(Key(e.EconomyId, e.CohortId))), e => e.ExperienceId);
        var tradeSlices = ById(Items(trades).Where(t => HasId(t.ReceiptId) && HasId(t.EconomyId) && HasId(t.GenreId)
            && t.Delivered >= 0 && t.Refunded >= 0), t => t.ReceiptId)
            .ToLookup(t => Key(t.EconomyId, t.GenreId), StringComparer.Ordinal);
        var routeMap = ById(Items(routes).Where(r => HasId(r.RouteId) && HasId(r.OriginEconomyId)
            && HasId(r.DestinationEconomyId) && HasId(r.DestinationCohortId) && HasId(r.ChannelId)
            && r.OriginEconomyId != r.DestinationEconomyId), r => r.RouteId)
            .Select(r => (Route: r, Factor: RouteFactor(r)))
            .Where(x => x.Factor > 0)
            .GroupBy(x => x.Route.OriginEconomyId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Factor)
                .ThenBy(x => x.Route.RouteId, StringComparer.Ordinal).Take(Math.Max(0, state.Rules.MaxRoutesPerEconomy)).ToArray(),
                StringComparer.Ordinal);

        var memory = new Dictionary<string, DmGenreMemory>(state.Memory, StringComparer.Ordinal);
        foreach (var group in played.GroupBy(e => Slice(e.EconomyId, e.CohortId, e.GenreId), StringComparer.Ordinal))
        {
            var first = group.First();
            var audience = state.FrozenAudiences[Key(first.EconomyId, first.CohortId)];
            var old = Remember(state, month, first.EconomyId, first.CohortId, first.GenreId);
            double experienced = 0, playWeight = 0, satisfaction = 0, hours = 0;
            foreach (var experience in group)
            {
                double share = Fraction(experience.Players, audience.People);
                experienced = Union(experienced, share);
                playWeight += share;
                satisfaction += share * Unit(experience.Satisfaction);
                hours += share * Math.Min(100, experience.HoursPerPlayer);
            }
            double quality = Unit(satisfaction / playWeight);
            double awareness = Union(old.Awareness, experienced);
            double affinity = Math.Min(awareness, Unit(old.Affinity + experienced * (.44 * quality * (1 - old.Affinity)
                - .32 * (1 - quality) * old.Affinity)));
            double fatigue = Union(old.Fatigue, 1 - Math.Exp(-hours / 8));
            double interest = Math.Min(awareness, Union(old.Interest * (1 - .45 * experienced * (1 - quality)),
                experienced * .62 * quality * (1 - .75 * fatigue)));
            memory[group.Key] = old with { LastActiveMonth = month, UpdatedMonth = month, Awareness = awareness,
                Affinity = affinity, Fatigue = fatigue, Interest = interest, PeakInterest = Math.Max(old.PeakInterest, interest),
                Recommendation = Unit(affinity * interest * (1 - fatigue)) };
        }

        IEnumerable<DmGenreContact> OriginSignals()
        {
            if (state.Contacts.TryGetValue(month, out var local))
                foreach (var c in local)
                    if (c.Kind is DmGenreContactKind.Media or DmGenreContactKind.Viewing or DmGenreContactKind.Demo
                        or DmGenreContactKind.Loan or DmGenreContactKind.Recommendation)
                        yield return c with { Reach = c.Reach * .40 };
            foreach (var e in played)
            {
                var audience = state.FrozenAudiences[Key(e.EconomyId, e.CohortId)];
                yield return new(Key("experience", e.ExperienceId), Key("experience", e.ExperienceId), e.EconomyId,
                    e.CohortId, e.GenreId, DmGenreContactKind.Recommendation, Fraction(e.Players, audience.People),
                    Unit(e.Satisfaction), e.ProductId);
            }
        }

        var propagated = new List<DmGenrePropagation>();
        var signals = OriginSignals().Where(s => Unit(s.Reach) > 0 && Unit(s.Appeal) >= .45)
            .GroupBy(s => Key(s.EconomyId, s.GenreId), StringComparer.Ordinal)
            .SelectMany(group => group.GroupBy(s => HasId(s.SourceId) ? s.SourceId : s.EventId, StringComparer.Ordinal)
                .Select(source => source.OrderByDescending(s => Unit(s.Reach) * Unit(s.Appeal))
                    .ThenBy(s => s.EventId, StringComparer.Ordinal).First())
                .OrderByDescending(s => Unit(s.Reach) * Unit(s.Appeal)).ThenBy(s => s.EventId, StringComparer.Ordinal)
                .Take(Math.Max(0, state.Rules.MaxPropagationSourcesPerGenre)));
        foreach (var signal in signals)
        {
            if (!routeMap.TryGetValue(signal.EconomyId, out var from)) continue;
            foreach (var (route, factor) in from)
            {
                int arrives = checked(month + Math.Max(1, route.DelayMonths));
                string source = Key(month.ToString(System.Globalization.CultureInfo.InvariantCulture), signal.EconomyId,
                    HasId(signal.SourceId) ? signal.SourceId : signal.EventId);
                double reach = Math.Min(Unit(state.Rules.MonthlySpilloverCap), Unit(signal.Reach) * factor);
                if (reach > 0) propagated.Add(new(Key(source, signal.EventId, route.RouteId), source, month, arrives,
                    signal.EconomyId, signal.CohortId, route.DestinationEconomyId, route.DestinationCohortId,
                    route.ChannelId, signal.GenreId, signal.ProductId, Unit(route.AudienceOverlap), reach, Unit(signal.Appeal),
                    signal.EventId));
            }
        }
        var deliveries = propagated.GroupBy(e => Key(e.SourceId, e.DestinationEconomyId, e.DestinationCohortId, e.GenreId))
            .Select(g => g.OrderBy(e => e.ArrivalMonth).ThenByDescending(e => e.Reach * e.Appeal)
                .ThenBy(e => e.EventId, StringComparer.Ordinal).First())
            .OrderBy(e => e.ArrivalMonth).ThenBy(e => e.EventId, StringComparer.Ordinal).ToArray();
        var rows = MonthRows(state, month, tradeSlices).ToArray();

        foreach (var group in deliveries.GroupBy(e => e.ArrivalMonth))
        {
            if (!state.Pending.TryGetValue(group.Key, out var queue)) state.Pending.Add(group.Key, queue = new());
            queue.AddRange(group);
        }
        foreach (var row in rows)
        {
            string key = Key(row.EconomyId, row.GenreId);
            if (!state.History.TryGetValue(key, out var history)) state.History.Add(key, history = new());
            history.Add(row);
        }
        long earliest = (long)month - Math.Max(3, state.Rules.HistoryMonths) + 1;
        foreach (string key in state.History.Keys.ToArray())
        {
            state.History[key].RemoveAll(row => row.Month < earliest);
            if (state.History[key].Count == 0) state.History.Remove(key);
        }
        state.Arrivals.RemoveBefore(earliest);
        foreach (int expired in state.Contacts.Keys.TakeWhile(m => m < earliest).ToArray()) state.Contacts.Remove(expired);
        state.Memory = memory;
        state.ClosedMonth = month;
    }

    private static double RouteFactor(DmGenreRoute route) => Unit(route.AudienceOverlap) * Unit(route.Language)
        * Unit(route.Transport) * Unit(route.Media) * Unit(route.Social) * Unit(route.DeviceAccess);

    private static IEnumerable<DmGenreMonth> MonthRows(DmGenreState state, int month, ILookup<string, DmGenreTrade> trades)
    {
        var slices = state.Frozen.Values.ToLookup(d => Key(d.EconomyId, d.GenreId), StringComparer.Ordinal);
        var audiences = state.FrozenAudiences.Values.ToLookup(a => a.EconomyId, StringComparer.Ordinal);
        foreach (string key in slices.Select(g => g.Key).Concat(trades.Select(g => g.Key)).Distinct(StringComparer.Ordinal)
            .OrderBy(k => k, StringComparer.Ordinal))
        {
            var demands = slices[key].ToArray();
            var transactions = trades[key].ToArray();
            string economy = demands.FirstOrDefault()?.EconomyId ?? transactions[0].EconomyId;
            string genre = demands.FirstOrDefault()?.GenreId ?? transactions[0].GenreId;
            // Every registered audience in this economy was covered by the freeze. Missing
            // sparse slices for this genre are zero demand, not a missing denominator.
            long people = audiences[economy].Sum(a => a.People);
            long reached = demands.Sum(d => d.Reached), aware = demands.Sum(d => d.Aware);
            long interested = demands.Sum(d => d.Interested), seeking = demands.Sum(d => d.Seeking);
            double Mean(Func<DmGenreDemand, double> value) => people > 0 ? demands.Sum(d => value(d) * d.People) / people : 0;
            long? Known(Func<DmGenreDemand, long?> value) => people == 0 || demands.Any(d => value(d) == null)
                ? null : demands.Sum(d => value(d).GetValueOrDefault());
            state.History.TryGetValue(key, out var history);
            var prior = (history ?? new()).TakeLast(3).Where(r => (long)month - r.Month <= 3 && r.CoveredPeople > 0).ToArray();
            double interest = Fraction(interested, people);
            double smooth = prior.TakeLast(2).Where(r => (long)month - r.Month <= 2)
                .Select(r => Fraction(r.Interested, r.CoveredPeople)).Append(interest).Average();
            double recommendation = Mean(d => d.Recommendation), fatigue = Mean(d => d.Fatigue);
            double attention = Mean(d => d.AttentionPerOffer);
            double peak = people > 0 ? demands.Sum(d => Remember(state, month, d.EconomyId, d.CohortId, d.GenreId)
                .PeakInterest * d.People) / people : 0;
            var trend = Classify(state.Rules, prior, people, aware, interest, smooth, recommendation, fatigue, attention, peak);
            yield return new(economy, genre, month, people, reached, aware, interested, seeking, Known(d => d.Payable),
                Known(d => d.Serviceable), transactions.Length == 0 ? null : transactions.Sum(t => t.Delivered),
                transactions.Length == 0 ? null : transactions.Sum(t => t.Refunded), recommendation, fatigue, attention, smooth, trend);
        }
    }

    private static DmGenreTrend Classify(DmGenreRules rules, DmGenreMonth[] prior, long people, long aware,
        double interest, double smooth, double recommendation, double fatigue, double attention, double peak)
    {
        if (people < Math.Max(1, rules.MinimumTrendPeople)) return DmGenreTrend.Insufficient;
        if (aware == 0) return DmGenreTrend.Unformed;
        if (prior.Length == 0 || prior.All(r => r.Aware == 0)) return DmGenreTrend.Emerging;
        var last = prior[^1];
        double delta = smooth - last.SmoothedInterest;
        double jump = interest - Fraction(last.Interested, last.CoveredPeople);
        double awarenessGain = Fraction(aware, people) - Fraction(last.Aware, last.CoveredPeople);
        if (peak >= .08 && last.SmoothedInterest < peak * .72 && jump >= .02 && delta >= .006
            && last.Trend is DmGenreTrend.Dormant or DmGenreTrend.Declining or DmGenreTrend.Saturated or DmGenreTrend.Steady)
            return DmGenreTrend.Reviving;
        if (interest < .025) return DmGenreTrend.Dormant;
        if (delta < -.009 && (fatigue >= .24 || jump < -.02)) return DmGenreTrend.Declining;
        if (delta >= .009 && (awarenessGain >= .015 || recommendation > last.Recommendation)) return DmGenreTrend.Expanding;
        if (prior.Length >= 2 && Fraction(aware, people) >= .35 && awarenessGain < .015 && delta <= .008
            && (fatigue > .24 || attention < interest * .72)) return DmGenreTrend.Saturated;
        return DmGenreTrend.Steady;
    }

    // Privileged simulation sources. Present them only through the authorized evidence layer.
    internal static IReadOnlyList<DmGenreMonth> ReadHistory(DmGenreState state, string economyId, string genreId,
        int firstMonth, int lastMonth) => state.History.TryGetValue(Key(economyId, genreId), out var rows)
        ? rows.Where(row => row.Month >= firstMonth && row.Month <= lastMonth).ToArray() : Array.Empty<DmGenreMonth>();

    internal static IReadOnlyList<DmGenrePropagation> ReadArrivals(DmGenreState state, int month) =>
        state.ClosedMonth >= month ? state.Arrivals.ReadRows(month).ToArray() : Array.Empty<DmGenrePropagation>();

    internal static IReadOnlyList<DmGenreContact> ReadContacts(DmGenreState state, int month) =>
        state.ClosedMonth >= month && state.Contacts.TryGetValue(month, out var rows) ? rows.ToArray() : Array.Empty<DmGenreContact>();
}
