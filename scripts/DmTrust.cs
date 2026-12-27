using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal static class DmTrust
{
    // Feed pre-launch claims and actual, publicly available previews here before
    // stage 2. A publication after the cutoff cannot alter that freeze.
    internal static bool PublishSignal(DmTrustState state, DmTrustSignal signal)
    {
        if (state == null || !IsSignal(signal) || state.LastFrozenMonth == int.MaxValue) return false;
        int visible = Math.Max(signal.VisibleMonth, state.LastFrozenMonth + 1);
        if (signal.ValidThroughMonth is int expiry && expiry < visible) return false;
        signal = signal with { Context = Normalize(signal.Context), VisibleMonth = visible };
        if (state.PublicSignals.Any(x => x.Context == signal.Context && x.WorkId == signal.WorkId && x.Id == signal.Id))
            return false;
        state.PublicSignals.Add(signal);
        return true;
    }

    private static bool IsSignal(DmTrustSignal x) => x != null && HasId(x.Id) && HasId(x.WorkId) &&
        IsContext(x.Context) && Enum.IsDefined(x.Kind) && x.VisibleMonth >= 0 && x.ObservedCount >= 0 &&
        double.IsFinite(x.Value) && Unit(x.Weight) > 0;

    internal static bool Enqueue(DmTrustState state, DmTrustEvidence evidence, IEnumerable<DmTrustRoute> routes)
    {
        if (state == null || evidence == null || routes == null || !HasId(evidence.Id) ||
            !HasId(evidence.WorkId) || !HasId(evidence.SourceEconomyId) || evidence.ObservedMonth < 0 ||
            Unit(evidence.Weight) == 0 || state.RegisteredEvidenceIds.Contains(evidence.Id)) return false;

        // Normalize once across all axes and responsibilities, before splitting routes.
        var allocations = (evidence.Attributions ?? Array.Empty<DmTrustAttribution>())
            .Where(x => x != null && HasId(x.Id) && Enum.IsDefined(x.Kind) && Unit(x.Weight) > 0 &&
                HasInput(evidence, x.Axis))
            .GroupBy(x => (x.Axis, x.Kind, x.Id))
            .Select(g => new DmTrustAttribution(g.Key.Kind, g.Key.Id, g.Key.Axis, g.Max(x => Unit(x.Weight))))
            .OrderBy(x => x.Axis).ThenBy(x => x.Kind).ThenBy(x => x.Id, StringComparer.Ordinal).ToArray();
        if (allocations.Length == 0) return false;
        double budget = Math.Max(1, allocations.Sum(x => x.Weight));
        evidence = evidence with
        {
            Attributions = Array.AsReadOnly(allocations.Select(x => x with { Weight = x.Weight / budget }).ToArray()),
            Weight = Unit(evidence.Weight),
            Representativeness = Unit(evidence.Representativeness),
        };

        var arrivals = new List<DmTrustArrival>();
        foreach (var route in routes)
        {
            if (route == null || !IsContext(route.Target) || !HasId(route.Channel) || !HasId(route.SourceId) ||
                Unit(route.Reach) == 0) continue;
            long arrivalMonth = Math.Max((long)evidence.ObservedMonth + Math.Max(1, route.DelayMonths),
                (long)state.LastFrozenMonth + 1);
            if (arrivalMonth > int.MaxValue) continue;
            arrivals.Add(new(evidence, route with { Target = Normalize(route.Target), Reach = Unit(route.Reach) },
                (int)arrivalMonth));
        }
        if (arrivals.Count == 0) return false;
        state.RegisteredEvidenceIds.Add(evidence.Id);
        foreach (var arrival in arrivals.OrderBy(x => x.Month).ThenBy(x => ContextKey(x.Route.Target), StringComparer.Ordinal)
            .ThenBy(x => x.Route.SourceId, StringComparer.Ordinal).ThenBy(x => x.Route.Channel, StringComparer.Ordinal)
            .ThenByDescending(x => x.Route.Reach))
        {
            if (!state.Pending.TryGetValue(arrival.Month, out var batch))
                state.Pending.Add(arrival.Month, batch = new());
            batch.Add(arrival);
        }
        return true;
    }

    // Stage 2 only. Re-freezing the same month reconstructs the same snapshot on load.
    internal static DmTrustSnapshot Freeze(DmTrustState state, int month, DmTrustRules rules = null,
        IEnumerable<DmTrustSignal> signals = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (month < 0 || month < state.LastFrozenMonth) throw new ArgumentOutOfRangeException(nameof(month));
        if (month != state.LastFrozenMonth)
        {
            var config = Sanitize(rules ?? state.FrozenRules ?? new DmTrustRules());
            ResolveReleaseDates(state, month);
            bool Expired(DmTrustSignal x) => x.ValidThroughMonth is int expiry
                ? expiry < month : month - x.VisibleMonth >= config.SignalWindowMonths;
            var visible = state.PublicSignals.Concat(signals ?? Array.Empty<DmTrustSignal>())
                .Where(x => IsSignal(x) && x.VisibleMonth <= month && !Expired(x))
                .Select(x => x with { Context = Normalize(x.Context), Value = Unit(x.Value), Weight = Unit(x.Weight) })
                .OrderBy(x => ContextKey(x.Context), StringComparer.Ordinal).ThenBy(x => x.WorkId, StringComparer.Ordinal)
                .ThenBy(x => x.Id, StringComparer.Ordinal).ThenBy(x => x.Kind).ThenByDescending(x => x.VisibleMonth)
                .ThenByDescending(x => x.Weight).ThenBy(x => x.Value).ThenBy(x => x.SourceId, StringComparer.Ordinal)
                .ToList();
            Deliver(state, month);
            Trim(state, month, config);
            state.PublicSignals.RemoveAll(x => !IsSignal(x) || Expired(x));
            state.FrozenRules = config;
            state.FrozenSignals = visible;
            state.FrozenReleaseDates = state.ReleaseDates.Values.Where(x => x.VisibleMonth <= month)
                .OrderBy(x => x.VisibleMonth).ThenBy(x => x.DueMonth).ThenBy(x => x.Id, StringComparer.Ordinal).ToList();
            state.LastFrozenMonth = month;
        }
        return new DmTrustSnapshot(state, month, state.FrozenRules ?? Sanitize(new DmTrustRules()));
    }

    private static void Deliver(DmTrustState state, int month)
    {
        foreach (int due in state.Pending.Keys.TakeWhile(x => x <= month).ToArray())
        {
            var targets = state.Pending[due].GroupBy(x => ContextKey(x.Route.Target))
                .OrderBy(x => x.Key, StringComparer.Ordinal);
            foreach (var target in targets)
            {
                if (!state.Audiences.TryGetValue(target.Key, out var audience))
                    state.Audiences.Add(target.Key, audience = new() { Context = target.First().Route.Target });
                foreach (var eventRoutes in target.GroupBy(x => x.Evidence.Id).OrderBy(x => x.Key, StringComparer.Ordinal))
                {
                    if (!audience.Observations.TryGetValue(eventRoutes.Key, out var observation))
                        audience.Observations.Add(eventRoutes.Key, observation = new() { Evidence = eventRoutes.First().Evidence });
                    double previous = Reach(observation.Routes);
                    observation.Routes.AddRange(eventRoutes.OrderBy(x => x.Route.SourceId, StringComparer.Ordinal)
                        .ThenBy(x => x.Route.Channel, StringComparer.Ordinal).ThenByDescending(x => x.Route.Reach));
                    double increment = Reach(observation.Routes) - previous;
                    if (increment > 0) observation.Increments.Add(new(due, increment));
                }
            }
            state.Pending.Remove(due);
        }
    }

    internal static void ResolveReleaseDates(DmTrustState state, int month, string releasedWork = null)
    {
        var promises = state.ReleaseDates.Values.Where(x => x.DueMonth < month || x.WorkId == releasedWork)
            .OrderBy(x => x.Id, StringComparer.Ordinal).ToArray();
        foreach (var promise in promises)
        {
            // If the release already took place when this announcement first became visible,
            // it cannot establish a prior obligation in that audience.
            if (promise.VisibleMonth < month || (promise.VisibleMonth == month && state.LastFrozenMonth == month))
            {
                bool kept = promise.WorkId == releasedWork && month <= promise.DueMonth;
                int observed = kept ? month : Math.Max(promise.DueMonth, promise.VisibleMonth);
                Enqueue(state, new()
                {
                    Id = Join("release-date-verdict", promise.Id), WorkId = promise.WorkId,
                    SourceEconomyId = promise.Routes[0].Target.EconomyId, ObservedMonth = observed,
                    Promise = new(promise.Id, 1, kept ? 1 : 0, Materiality: 0.7, VerificationCoverage: 1),
                    Attributions = new DmTrustAttribution[]
                    {
                        new(DmTrustSubjectKind.Company, promise.CompanyId, DmTrustAxis.T, 0.7),
                        new(DmTrustSubjectKind.Work, promise.WorkId, DmTrustAxis.T, 0.3),
                    },
                }, promise.Routes);
            }
            state.ReleaseDates.Remove(promise.Id);
        }
    }

    private static double Reach(IEnumerable<DmTrustArrival> arrivals)
    {
        double untouched = 1;
        foreach (var source in arrivals.GroupBy(x => x.Route.SourceId).OrderBy(x => x.Key, StringComparer.Ordinal))
            untouched *= 1 - source.Max(x => x.Route.Reach);
        return 1 - untouched;
    }

    private static void Trim(DmTrustState state, int month, DmTrustRules rules)
    {
        // Preserve the route trail of any still-pending evidence, including overlapping routes.
        var pendingIds = state.Pending.Values.SelectMany(x => x).Select(x => x.Evidence.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var pair in state.Audiences.ToArray())
        {
            var observations = pair.Value.Observations;
            var expired = observations.Where(x => !pendingIds.Contains(x.Key) &&
                x.Value.Increments.All(i => month - i.Month >= rules.BrandWindowMonths)).Select(x => x.Key).ToArray();
            foreach (string id in expired) observations.Remove(id);
            if (observations.Count == 0) state.Audiences.Remove(pair.Key);
        }
    }

    private static bool HasInput(DmTrustEvidence evidence, DmTrustAxis axis) => axis switch
    {
        DmTrustAxis.Q => IsValue(evidence.Quality) && Unit(evidence.Representativeness) > 0,
        DmTrustAxis.T => evidence.Promise is { Official: true, AudienceReached: true, Verified: true } promise &&
            HasId(promise.Id) && IsValue(promise.Target) && IsValue(promise.Delivered) &&
            IsValue(promise.Materiality) && IsValue(promise.VerificationCoverage),
        DmTrustAxis.S => IsValue(evidence.Service),
        DmTrustAxis.A => IsValue(evidence.Affinity),
        _ => false,
    };

    internal static bool HasId(string value) => !string.IsNullOrWhiteSpace(value);
    private static bool IsValue(double? value) => value is double x && double.IsFinite(x) && x >= 0 && x <= 1;
    internal static double Unit(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
    internal static bool IsContext(DmTrustContext context) => context != null && HasId(context.AudienceId) &&
        HasId(context.EconomyId) && HasId(context.CategoryId);
    internal static DmTrustContext Normalize(DmTrustContext context) => context with { UseId = context.UseId ?? "" };
    internal static string ContextKey(DmTrustContext context) => Join(context.AudienceId, context.EconomyId,
        context.CategoryId, context.UseId ?? "");
    internal static string Join(params string[] ids) => string.Concat(ids.Select(x =>
        x.Length.ToString(CultureInfo.InvariantCulture) + ":" + x));

    private static DmTrustRules Sanitize(DmTrustRules r) => r with
    {
        Prior = Unit(r.Prior), PriorWeight = Unit(r.PriorWeight), AlphaPerWeight = Unit(r.AlphaPerWeight),
        MonthlyAlphaLimit = Unit(r.MonthlyAlphaLimit), MonthlyQualityWeightPerWork = Positive(r.MonthlyQualityWeightPerWork, 0.8),
        WindowQualityWeightPerWork = Positive(r.WindowQualityWeightPerWork, 2.4),
        StabilityWeightPerWork = Positive(r.StabilityWeightPerWork, 1), StabilityScale = Positive(r.StabilityScale, 0.5),
        MinComparableWorks = Math.Max(2, r.MinComparableWorks), MinWorkEvidenceWeight = Positive(r.MinWorkEvidenceWeight, 0.10),
        SufficientWeight = Positive(r.SufficientWeight, 1), BrandWindowMonths = Math.Max(1, r.BrandWindowMonths),
        WorkWindowMonths = Math.Clamp(r.WorkWindowMonths, 1, Math.Max(1, r.BrandWindowMonths)),
        BrandHalfLifeMonths = Positive(r.BrandHalfLifeMonths, 48), WorkHalfLifeMonths = Positive(r.WorkHalfLifeMonths, 6),
        PromiseTolerance = Unit(r.PromiseTolerance), BreachAcceleration = Influence(r.BreachAcceleration),
        RecoveryMateriality = Unit(r.RecoveryMateriality), RecoveryCoverage = Unit(r.RecoveryCoverage),
        RecoveryScore = Math.Clamp(Unit(r.RecoveryScore), 0.5, 1), CategoryTransfer = Unit(r.CategoryTransfer),
        QualityInfluence = Influence(r.QualityInfluence), StabilityInfluence = Influence(r.StabilityInfluence),
        PromiseInfluence = Influence(r.PromiseInfluence), ServiceInfluence = Influence(r.ServiceInfluence),
        AffinityInfluence = Influence(r.AffinityInfluence), SignalWindowMonths = Math.Max(1, r.SignalWindowMonths),
    };

    private static double Positive(double value, double fallback) =>
        double.IsFinite(value) && value > 0 ? Math.Clamp(value, 1e-6, 1e6) : fallback;
    private static double Influence(double value) => double.IsFinite(value) ? Math.Clamp(value, 0, 8) : 0;
}
