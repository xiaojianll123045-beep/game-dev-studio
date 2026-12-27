using System;
using System.Collections.Generic;
using System.Linq;

internal readonly record struct DmTrustAxisView(double? Score, double EffectiveWeight, int LastEvidenceMonth,
    int Samples, bool Sufficient, double Uncertainty);

internal sealed record DmTrustImpression(DmTrustAxisView Q, DmTrustAxisView V, DmTrustAxisView T,
    DmTrustAxisView S, DmTrustAxisView A, double Familiarity);

internal sealed record DmTrustExpectation(double ExpectedQuality, double DecisionMultiplier,
    DmTrustImpression Impression, double? OfficialTarget, int SignalCount, int? AnnouncedReleaseMonth = null)
{
    internal double Disappointment(double experience) => Math.Max(0, ExpectedQuality - DmTrust.Unit(experience));
}

// Sales only. The UI/report layer must project from authorized observations and
// must not expose these internal point estimates or historical source lists directly.
internal sealed class DmTrustSnapshot
{
    private sealed record Portion(string EventId, string WorkId, string PromiseId, int Month,
        double Score, double Weight, double Acceleration, bool Neutral);

    private readonly record struct Subject(DmTrustSubjectKind Kind, string Id);
    private readonly record struct SubjectAxis(Subject Subject, DmTrustAxis Axis);
    private sealed class Audience
    {
        internal readonly Dictionary<SubjectAxis, List<Portion>> Axes = new();
        internal readonly Dictionary<Subject, Dictionary<string, double>> Reach = new();
    }
    private readonly Dictionary<DmTrustContext, Audience> _audiences = new();
    private readonly Dictionary<(DmTrustContext Context, string WorkId), DmTrustSignal[]> _signals;
    private readonly Dictionary<(DmTrustContext Context, string WorkId), int> _releaseDates = new();
    private readonly DmTrustRules _rules;
    internal int Month { get; }

    internal DmTrustSnapshot(DmTrustState state, int month, DmTrustRules rules)
    {
        Month = month;
        _rules = rules;
        _signals = state.FrozenSignals.GroupBy(x => (x.Context, x.WorkId)).ToDictionary(g => g.Key, g => g.ToArray());
        foreach (var promise in state.FrozenReleaseDates)
            foreach (var route in promise.Routes)
                _releaseDates[(route.Target, promise.WorkId)] = promise.DueMonth;
        foreach (var saved in state.Audiences.Values)
        {
            var audience = new Audience();
            foreach (var observation in saved.Observations.Values.OrderBy(x => x.Evidence.Id, StringComparer.Ordinal))
                Index(audience, observation);
            if (audience.Reach.Count > 0) _audiences.Add(saved.Context, audience);
        }
    }

    private void Index(Audience audience, DmTrustObservation observation)
    {
        var evidence = observation.Evidence;
        foreach (var attribution in evidence.Attributions)
        {
            var subject = new Subject(attribution.Kind, attribution.Id);
            var key = new SubjectAxis(subject, attribution.Axis);
            double qualityFactor = attribution.Axis == DmTrustAxis.Q ? evidence.Representativeness : 1;
            var reading = Value(evidence, attribution.Axis);
            double decayedReach = 0;
            foreach (var increment in observation.Increments)
            {
                if (!InWindow(attribution.Kind, Month - increment.Month)) continue;
                if (!audience.Axes.TryGetValue(key, out var axis)) audience.Axes.Add(key, axis = new());
                axis.Add(new(evidence.Id, evidence.WorkId, reading.PromiseId, increment.Month, reading.Score,
                    increment.Fraction * evidence.Weight * attribution.Weight * qualityFactor,
                    reading.Acceleration, reading.Neutral));
                decayedReach += increment.Fraction * Decay(attribution.Kind, Month - increment.Month);
            }
            if (decayedReach <= 0) continue;
            if (!audience.Reach.TryGetValue(subject, out var eventReach))
                audience.Reach.Add(subject, eventReach = new(StringComparer.Ordinal));
            eventReach[evidence.Id] = decayedReach;
        }
    }

    private (double Score, double Acceleration, string PromiseId, bool Neutral) Value(DmTrustEvidence e, DmTrustAxis axis)
    {
        if (axis == DmTrustAxis.Q) return (e.Quality.Value, 1, null, false);
        if (axis == DmTrustAxis.S) return (e.Service.Value, 1, null, false);
        if (axis == DmTrustAxis.A) return (e.Affinity.Value, 1, null, false);
        var promise = e.Promise;
        double gap = Math.Max(0, promise.Target - promise.Delivered - _rules.PromiseTolerance);
        string promiseId = DmTrust.Join(e.WorkId, promise.Id);
        if (gap > 0) return (DmTrust.Unit(0.5 - gap), 1 + _rules.BreachAcceleration * gap, promiseId, false);
        double materiality = Math.Min(promise.Target, promise.Materiality);
        if (materiality >= _rules.RecoveryMateriality && promise.VerificationCoverage >= _rules.RecoveryCoverage &&
            _rules.RecoveryScore > 0.5) return (_rules.RecoveryScore, 1, promiseId, false);
        return (0.5, 1, promiseId, true);
    }

    internal DmTrustImpression Impression(DmTrustContext context, DmTrustIdentity identity) =>
        Read(context, identity == null ? Array.Empty<DmTrustIdentity>() : new[] { identity }, false, out _);

    internal DmTrustExpectation Expect(DmTrustContext context, IReadOnlyList<DmTrustIdentity> identities,
        IReadOnlyList<DmTrustSignal> signals = null, string workId = null)
    {
        var targets = (identities ?? Array.Empty<DmTrustIdentity>()).Where(x => x != null).ToArray();
        if (!DmTrust.HasId(workId))
        {
            var workIds = targets.Where(x => x.Kind == DmTrustSubjectKind.Work).Select(x => x.Id)
                .Concat((signals ?? Array.Empty<DmTrustSignal>()).Where(x => x != null).Select(x => x.WorkId))
                .Where(DmTrust.HasId).Distinct(StringComparer.Ordinal).Take(2).ToArray();
            if (workIds.Length == 1) workId = workIds[0];
        }
        if (DmTrust.HasId(workId) && !targets.Any(x => x.Kind == DmTrustSubjectKind.Work && x.Id == workId))
            targets = targets.Append(new(DmTrustSubjectKind.Work, workId)).ToArray();

        var impression = Read(context, targets, true, out var usedEvidence);
        double baseline = Estimate(impression.Q);
        double totalWeight = 1;
        double totalQuality = baseline;
        double officialSum = 0, officialWeight = 0;
        int signalCount = 0;
        double promiseTrust = Estimate(impression.T);
        if (DmTrust.IsContext(context) && DmTrust.HasId(workId) &&
            _signals.TryGetValue((DmTrust.Normalize(context), workId), out var frozen))
        {
            var allowed = signals?.Where(x => x != null && DmTrust.HasId(x.Id)).Select(x => x.Id)
                .ToHashSet(StringComparer.Ordinal);
            var unique = frozen.Where(x => (allowed == null || allowed.Contains(x.Id)) &&
                    (x.Kind != DmTrustSignalKind.PublishedReview ||
                     (!usedEvidence.Contains(x.Id) && !usedEvidence.Contains(x.SourceId))))
                .GroupBy(x => DmTrust.HasId(x.SourceId) ? x.SourceId : x.Id, StringComparer.Ordinal)
                .OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(g => g.OrderByDescending(x => SignalStrength(x.Kind)).ThenByDescending(x => x.VisibleMonth)
                    .ThenByDescending(x => x.Weight).ThenBy(x => x.Id, StringComparer.Ordinal).First());
            foreach (var signal in unique)
            {
                double weight = signal.Weight * SignalStrength(signal.Kind);
                if (signal.Kind == DmTrustSignalKind.OfficialPromise)
                {
                    officialSum += signal.Weight * signal.Value;
                    officialWeight += signal.Weight;
                    weight *= promiseTrust;
                }
                totalQuality += signal.Value * weight;
                totalWeight += weight;
                signalCount++;
            }
        }
        double expectedQuality = totalQuality / totalWeight;
        // Price/compatibility/alternatives stay in purchase utility. This is just
        // the multiplier for quality expectations and the other impression axes.
        double effect = _rules.QualityInfluence * (expectedQuality - _rules.Prior) +
            _rules.StabilityInfluence * Center(impression.V) + _rules.PromiseInfluence * Center(impression.T) +
            _rules.ServiceInfluence * Center(impression.S) + _rules.AffinityInfluence * Center(impression.A);
        int? dueMonth = DmTrust.IsContext(context) && DmTrust.HasId(workId) &&
            _releaseDates.TryGetValue((DmTrust.Normalize(context), workId), out int due) ? due : null;
        return new(expectedQuality, Math.Exp(Math.Clamp(effect, -2, 2)), impression,
            officialWeight > 0 ? officialSum / officialWeight : null, signalCount, dueMonth);
    }

    private DmTrustImpression Read(DmTrustContext context, IReadOnlyList<DmTrustIdentity> identities,
        bool applyCategoryPrior, out HashSet<string> qualityEvents)
    {
        qualityEvents = new(StringComparer.Ordinal);
        var unknown = View(null, 0, -1, 0);
        if (!DmTrust.IsContext(context) || !_audiences.TryGetValue(DmTrust.Normalize(context), out var audience))
            return new(unknown, unknown, unknown, unknown, unknown, 0);
        var subjects = identities.Where(x => x != null && DmTrust.HasId(x.Id) && DmTrust.Unit(x.Weight) > 0)
            .GroupBy(x => new Subject(x.Kind, x.Id))
            .OrderBy(g => g.Key.Kind).ThenBy(g => g.Key.Id, StringComparer.Ordinal)
            .Select(g => (Subject: g.Key, Weight: g.Max(x => DmTrust.Unit(x.Weight)) *
                (applyCategoryPrior && g.Key.Kind == DmTrustSubjectKind.Category ? _rules.CategoryTransfer : 1)))
            .ToArray();

        var reach = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (subject, weight) in subjects)
            if (audience.Reach.TryGetValue(subject, out var known))
                foreach (var p in known)
                    reach[p.Key] = Math.Max(reach.GetValueOrDefault(p.Key), p.Value * weight);
        double untouched = 1;
        foreach (var p in reach.OrderBy(x => x.Key, StringComparer.Ordinal)) untouched *= 1 - DmTrust.Unit(p.Value);

        var q = Collect(audience, subjects, DmTrustAxis.Q);
        foreach (var p in q) qualityEvents.Add(p.EventId);
        return new(Aggregate(q), Stability(q), Aggregate(Collect(audience, subjects, DmTrustAxis.T)),
            Aggregate(Collect(audience, subjects, DmTrustAxis.S)), Aggregate(Collect(audience, subjects, DmTrustAxis.A)),
            1 - untouched);
    }

    private Portion[] Collect(Audience audience, (Subject Subject, double Weight)[] subjects, DmTrustAxis axis)
    {
        var results = new List<Portion>();
        foreach (var (subject, relevance) in subjects)
        {
            if (relevance <= 0 || !audience.Axes.TryGetValue(new(subject, axis), out var portions)) continue;
            results.AddRange(portions.Select(p => p with
            {
                Weight = p.Weight * relevance * Decay(subject.Kind, Month - p.Month),
            }));
        }
        // Allocation across related names may increase the event share, but
        // never increases the independent evidence count or exceeds its budget.
        var events = results.GroupBy(x => (x.Month, x.EventId)).Select(g =>
            g.First() with { Weight = g.Sum(x => x.Weight) });
        if (axis == DmTrustAxis.T)
        {
            // Accounts of one promise outcome are one fact. Choose the first
            // material verdict and retain only the coverage of its event.
            events = events.GroupBy(x => x.PromiseId, StringComparer.Ordinal).SelectMany(g =>
            {
                var selected = g.OrderBy(x => x.Neutral).ThenBy(x => x.Month)
                    .ThenBy(x => x.Score).ThenBy(x => x.EventId, StringComparer.Ordinal).First();
                return g.Where(x => x.EventId == selected.EventId);
            });
        }
        else if (axis == DmTrustAxis.Q)
        {
            events = events.GroupBy(x => (x.Month, x.WorkId)).SelectMany(g =>
            {
                double total = g.Sum(x => x.Weight);
                double factor = total > _rules.MonthlyQualityWeightPerWork ? _rules.MonthlyQualityWeightPerWork / total : 1;
                return g.Select(x => x with { Weight = x.Weight * factor });
            }).GroupBy(x => x.WorkId, StringComparer.Ordinal).SelectMany(g =>
            {
                double total = g.Sum(x => x.Weight);
                double factor = total > _rules.WindowQualityWeightPerWork ? _rules.WindowQualityWeightPerWork / total : 1;
                return g.Select(x => x with { Weight = x.Weight * factor });
            });
        }
        return events.Where(x => x.Weight > 0).OrderBy(x => x.Month).ThenBy(x => x.EventId, StringComparer.Ordinal).ToArray();
    }

    private DmTrustAxisView Aggregate(Portion[] evidence)
    {
        double score = _rules.Prior, weight = 0;
        int last = -1;
        foreach (var batch in evidence.GroupBy(x => x.Month))
        {
            double total = 0, weightedScore = 0;
            foreach (var e in batch)
            {
                last = Math.Max(last, e.Month);
                double influence = e.Neutral ? 0 : e.Weight * e.Acceleration;
                total += influence;
                weightedScore += influence * e.Score;
                weight += e.Weight;
            }
            if (total > 0)
            {
                double alpha = Math.Min(_rules.MonthlyAlphaLimit, _rules.AlphaPerWeight * total);
                score = DmTrust.Unit(score + alpha * (weightedScore / total - score));
            }
        }
        return View(last < 0 ? null : score, weight, last, evidence.Select(x => x.EventId).Distinct(StringComparer.Ordinal).Count());
    }

    private DmTrustAxisView Stability(Portion[] evidence)
    {
        var works = evidence.GroupBy(x => x.WorkId, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                double weight = g.Sum(x => x.Weight);
                return (Value: g.Sum(x => x.Score * x.Weight) / weight, Weight: Math.Min(weight, _rules.StabilityWeightPerWork),
                    Last: g.Max(x => x.Month));
            }).Where(x => x.Weight >= _rules.MinWorkEvidenceWeight).ToArray();
        double total = works.Sum(x => x.Weight);
        int last = works.Length == 0 ? -1 : works.Max(x => x.Last);
        if (works.Length < _rules.MinComparableWorks) return View(null, total, last, works.Length);
        double center = works.Sum(x => x.Value * x.Weight) / total;
        double deviation = works.Sum(x => x.Weight * Math.Abs(x.Value - center)) / total;
        return View(DmTrust.Unit(1 - deviation / _rules.StabilityScale), total, last, works.Length);
    }

    private DmTrustAxisView View(double? score, double weight, int last, int samples) =>
        new(score, weight, last, samples, score.HasValue && weight >= _rules.SufficientWeight,
            score.HasValue ? 0.5 * Math.Sqrt(_rules.SufficientWeight / (_rules.SufficientWeight + weight)) : 0.5);

    private double Estimate(DmTrustAxisView axis) => _rules.Prior + Center(axis);
    private double Center(DmTrustAxisView axis) => axis.Score.HasValue
        ? (axis.Score.Value - _rules.Prior) * axis.EffectiveWeight / (axis.EffectiveWeight + _rules.PriorWeight)
        : 0;
    private bool InWindow(DmTrustSubjectKind kind, int age) => age >= 0 && age <
        (kind == DmTrustSubjectKind.Work ? _rules.WorkWindowMonths : _rules.BrandWindowMonths);
    private double Decay(DmTrustSubjectKind kind, int age) => Math.Pow(0.5, age /
        (kind == DmTrustSubjectKind.Work ? _rules.WorkHalfLifeMonths : _rules.BrandHalfLifeMonths));
    private static double SignalStrength(DmTrustSignalKind kind) => kind switch
    {
        DmTrustSignalKind.PublishedReview => 1.2,
        DmTrustSignalKind.Preview => 0.8,
        DmTrustSignalKind.OfficialPromise => 0.5,
        _ => 0.25,
    };
}
