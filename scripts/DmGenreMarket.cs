using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal static partial class DmGenreMarket
{
    private static string Key(params string[] ids) => string.Concat(ids.Select(id =>
        (id?.Length ?? -1).ToString(CultureInfo.InvariantCulture) + ":" + id));
    private static string Slice(string economy, string cohort, string genre) => Key(economy, cohort, genre);
    private static bool HasId(string id) => !string.IsNullOrWhiteSpace(id);
    private static double Unit(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
    private static double Union(double previous, double increment) => previous + (1 - previous) * Unit(increment);
    private static long PeopleAt(long people, double share) => checked((long)decimal.Round(
        people * (decimal)Unit(share), 0, MidpointRounding.AwayFromZero));
    private static double Fraction(long people, long total) => total > 0 ? Unit(people / (double)total) : 0;
    private static IEnumerable<T> Items<T>(IEnumerable<T> input) where T : class =>
        (input ?? Enumerable.Empty<T>()).Where(item => item != null);

    private static T[] ById<T>(IEnumerable<T> source, Func<T, string> id) where T : class => Items(source)
        .GroupBy(id, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => g.Distinct().Single()).ToArray();

    internal static void BeginMonth(DmGenreState state, int month, IEnumerable<DmGenreAudience> audiences,
        IEnumerable<DmGenreContact> contacts = null, IEnumerable<DmGenreSupply> supply = null)
    {
        if (state.FrozenMonth >= month) return;
        if (state.FrozenMonth != state.ClosedMonth) throw new InvalidOperationException("Previous genre month is open.");
        var audienceMap = ById(Items(audiences).Where(a => a.People > 0 && HasId(a.EconomyId) && HasId(a.CohortId)),
            a => Key(a.EconomyId, a.CohortId)).ToDictionary(a => Key(a.EconomyId, a.CohortId), StringComparer.Ordinal);
        bool Included(string economy, string cohort) => audienceMap.ContainsKey(Key(economy, cohort));
        var local = ById(Items(contacts).Where(c => HasId(c.EventId) && HasId(c.GenreId) && Enum.IsDefined(c.Kind)
            && Unit(c.Reach) > 0 && Included(c.EconomyId, c.CohortId)),
            c => Key(c.EconomyId, c.CohortId, c.EventId));
        var offers = ById(Items(supply).Where(o => HasId(o.GenreId) && o.LegalOffers >= 0 && Included(o.EconomyId, o.CohortId)),
            o => Slice(o.EconomyId, o.CohortId, o.GenreId)).ToDictionary(o => Slice(o.EconomyId, o.CohortId, o.GenreId), StringComparer.Ordinal);
        var arrivedMonths = state.Pending.Keys.TakeWhile(m => m <= month).ToArray();
        var arrivals = arrivedMonths.SelectMany(m => state.Pending[m])
            .Where(e => Included(e.DestinationEconomyId, e.DestinationCohortId)).ToArray();
        var contactGroups = local.Concat(arrivals.Select(e => new DmGenreContact(e.EventId, e.SourceId,
            e.DestinationEconomyId, e.DestinationCohortId, e.GenreId, DmGenreContactKind.Recommendation, e.Reach, e.Appeal, e.ProductId)))
            .ToLookup(c => Slice(c.EconomyId, c.CohortId, c.GenreId), StringComparer.Ordinal);
        var slices = state.Memory.Values.Select(m => (m.EconomyId, m.CohortId, m.GenreId))
            .Concat(offers.Values.Select(o => (o.EconomyId, o.CohortId, o.GenreId)))
            .Concat(contactGroups.Select(g => g.First()).Select(c => (c.EconomyId, c.CohortId, c.GenreId)))
            .Distinct().OrderBy(s => s.EconomyId, StringComparer.Ordinal).ThenBy(s => s.CohortId, StringComparer.Ordinal)
            .ThenBy(s => s.GenreId, StringComparer.Ordinal);
        var memory = new Dictionary<string, DmGenreMemory>(StringComparer.Ordinal);
        var frozen = new Dictionary<string, DmGenreDemand>(StringComparer.Ordinal);
        foreach (var (economy, cohort, genre) in slices)
        {
            string key = Slice(economy, cohort, genre);
            var previous = Remember(state, month, economy, cohort, genre);
            if (!audienceMap.TryGetValue(Key(economy, cohort), out var audience))
            {
                if (previous.Awareness > 0) memory.Add(key, previous);
                continue;
            }
            var contact = Combine(contactGroups[key]);
            var next = ApplyContact(state.Rules, month, previous, audience, contact);
            offers.TryGetValue(key, out var offer);
            var demand = ToDemand(audience, next, offer, contact.Reach);
            next = next with { WaitMonths = demand.WaitMonths };
            if (next.Awareness > 0) memory.Add(key, next);
            frozen.Add(key, demand);
        }

        var recordedContacts = local.Length > 0 ? local.ToList() : null;
        if (recordedContacts != null && state.Contacts.ContainsKey(month))
            throw new InvalidOperationException("Genre contacts already recorded for this month.");
        // Validate and seal the applied archive before consuming the queued signals.
        if (arrivals.Length > 0) state.Arrivals.Add(month, arrivals);
        foreach (int arrivedMonth in arrivedMonths) state.Pending.Remove(arrivedMonth);
        if (recordedContacts != null) state.Contacts.Add(month, recordedContacts);
        state.Memory = memory;
        state.FrozenAudiences = audienceMap;
        state.Frozen = frozen;
        state.FrozenMonth = month;
    }

    private static DmGenreMemory Remember(DmGenreState state, int month, string economy, string cohort, string genre)
    {
        if (state.Memory.TryGetValue(Slice(economy, cohort, genre), out var previous)
            && (long)month - previous.LastActiveMonth <= Math.Max(1, state.Rules.InactiveMonths))
            return previous;
        return new(economy, cohort, genre, month, month, 0, 0, 0, 0, 0, 0);
    }

    private sealed record ContactEffect(double Reach, double Notice, double Interest, double Affinity, double Refresh);

    private static (double Notice, double Interest, double Affinity, double Refresh) ContactRates(DmGenreContactKind kind) => kind switch
    {
        DmGenreContactKind.Announcement => (.45, .22, 0, 0),
        DmGenreContactKind.Media => (.62, .36, .04, 0),
        DmGenreContactKind.Viewing => (.75, .48, .10, 0),
        DmGenreContactKind.Demo => (.96, .75, .55, .30),
        DmGenreContactKind.Loan => (1, .85, .70, .25),
        DmGenreContactKind.Recommendation => (.85, .65, .12, 0),
        DmGenreContactKind.Nostalgia => (.70, .54, .20, .75),
        DmGenreContactKind.NewPlatform => (.82, .60, .12, .65),
        _ => (0, 0, 0, 0)
    };

    private static ContactEffect Effect(DmGenreContact contact)
    {
        var (notice, interest, affinity, refresh) = ContactRates(contact.Kind);
        double reach = Unit(contact.Reach), appeal = Unit(contact.Appeal);
        return new(reach, reach * notice, reach * notice * interest * appeal,
            reach * affinity * appeal, reach * refresh * appeal);
    }

    private static ContactEffect Combine(IEnumerable<DmGenreContact> contacts)
    {
        var result = new ContactEffect(0, 0, 0, 0, 0);
        foreach (var source in contacts.GroupBy(c => HasId(c.SourceId) ? c.SourceId : c.EventId, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var sameSource = source.Select(Effect).ToArray();
            result = new(Union(result.Reach, sameSource.Max(e => e.Reach)), Union(result.Notice, sameSource.Max(e => e.Notice)),
                Union(result.Interest, sameSource.Max(e => e.Interest)), Union(result.Affinity, sameSource.Max(e => e.Affinity)),
                Union(result.Refresh, sameSource.Max(e => e.Refresh)));
        }
        return result;
    }

    private static DmGenreMemory ApplyContact(DmGenreRules rules, int month, DmGenreMemory old,
        DmGenreAudience audience, ContactEffect contact)
    {
        long elapsed = Math.Max(0, (long)month - old.UpdatedMonth);
        double awareness = Union(old.Awareness * Math.Pow(Unit(rules.AwarenessRetention), elapsed), contact.Notice);
        double affinity = Math.Min(awareness, Union(old.Affinity * Math.Pow(Unit(rules.AffinityRetention), elapsed), contact.Affinity));
        double fatigue = Unit(old.Fatigue * Math.Pow(Unit(rules.RestRetention), elapsed) * (1 - contact.Refresh));
        double pressure = (1 - .38 * Unit(audience.BudgetPressure)) * (1 - .55 * Unit(audience.Alternatives));
        double organic = affinity * Unit(rules.FamiliarityToInterest) * (1 - .85 * fatigue);
        double interest = Math.Min(awareness, Union(Union(old.Interest * Math.Pow(Unit(rules.InterestRetention), elapsed),
            organic), contact.Interest) * pressure);
        double recommend = Unit(Math.Max(old.Recommendation * Math.Pow(.60, elapsed), affinity * interest * (1 - fatigue)));
        return old with { LastActiveMonth = contact.Reach > 0 ? month : old.LastActiveMonth, UpdatedMonth = month,
            Awareness = awareness, Affinity = affinity, Fatigue = fatigue, Interest = interest, Recommendation = recommend,
            PeakInterest = Math.Max(old.PeakInterest, interest) };
    }

    private static DmGenreDemand ToDemand(DmGenreAudience audience, DmGenreMemory state, DmGenreSupply supply, double reach)
    {
        long interested = PeopleAt(audience.People, state.Interest);
        long seeking = PeopleAt(audience.People, state.Interest * (.28 + .52 * state.Affinity) * (1 - .65 * state.Fatigue));
        long? payable = seeking == 0 ? 0L : (supply?.Affordable switch
        {
            true => seeking, false => 0L, _ => null
        });
        var barrier = seeking == 0 ? DmGenreBarrier.None : supply switch
        {
            null => DmGenreBarrier.SupplyUnknown,
            { LegalOffers: 0 } => DmGenreBarrier.NoLegalSupply,
            { Compatible: false } => DmGenreBarrier.Incompatible,
            { Affordable: false } => DmGenreBarrier.Unaffordable,
            { Available: false } => DmGenreBarrier.Unavailable,
            { Compatible: null } or { Affordable: null } or { Available: null } => DmGenreBarrier.SupplyUnknown,
            _ => DmGenreBarrier.None
        };
        long? serviceable = barrier == DmGenreBarrier.SupplyUnknown ? null : barrier == DmGenreBarrier.None ? seeking : 0L;
        int wait = barrier is DmGenreBarrier.None or DmGenreBarrier.SupplyUnknown ? 0 :
            state.WaitMonths == int.MaxValue ? int.MaxValue : state.WaitMonths + 1;
        double attention = state.Interest / Math.Max(1, supply?.LegalOffers ?? 0);
        return new(state.EconomyId, state.CohortId, state.GenreId, audience.People, PeopleAt(audience.People, reach),
            PeopleAt(audience.People, state.Awareness), interested, seeking, payable, serviceable, state.Awareness,
            state.Affinity, state.Fatigue, state.Interest, state.Recommendation,
            Unit(attention * (1 - .75 * state.Fatigue)), attention, wait, barrier);
    }

    internal static DmGenreDemand ReadDemand(DmGenreState state, int month, string economyId, string cohortId, string genreId)
    {
        if (state?.FrozenMonth != month || !HasId(genreId)) return null;
        if (state.Frozen.TryGetValue(Slice(economyId, cohortId, genreId), out var demand)) return demand;
        return state.FrozenAudiences.TryGetValue(Key(economyId, cohortId), out var audience)
            ? ToDemand(audience, new(economyId, cohortId, genreId, month, month, 0, 0, 0, 0, 0, 0), null, 0)
            : null;
    }
}
