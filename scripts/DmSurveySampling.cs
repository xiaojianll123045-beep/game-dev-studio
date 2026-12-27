using System;
using System.Collections.Generic;
using System.Linq;

internal static class DmSurveySampling
{
    internal static bool Text(string value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 180;
    internal static bool Fraction(double value) => value >= 0 && value <= 1;
    internal static bool Valid(DmSurveyScope scope) => scope != null && Text(scope.Metric) && scope.Economies is { Length: > 0 and <= 200 } &&
        scope.Economies.All(Text) && scope.Economies.Distinct(StringComparer.Ordinal).Count() == scope.Economies.Length &&
        (scope.Category == null || Text(scope.Category)) && (scope.Platform == null || Text(scope.Platform)) && (scope.Audience == null || Text(scope.Audience));
    internal static DmSurveyScope Copy(DmSurveyScope scope) => scope with { Economies = scope.Economies.Order(StringComparer.Ordinal).ToArray() };
    internal static bool Same(DmSurveyScope a, DmSurveyScope b) => SameQuestion(a, b) && a.Economies.Length == b.Economies.Length &&
        a.Economies.All(x => b.Economies.Contains(x, StringComparer.Ordinal));
    internal static bool SameQuestion(DmSurveyScope a, DmSurveyScope b) => a.Metric == b.Metric && a.Category == b.Category &&
        a.Platform == b.Platform && a.Audience == b.Audience;
    internal static bool Valid(DmSurveySample s) => s != null && Text(s.SubjectId) && Text(s.SourceId) && Text(s.EconomyId) && Text(s.Metric) &&
        Text(s.Frame) && Text(s.Eligibility) && s.ObservedMonth >= 0 && s.VisibleMonth >= s.ObservedMonth && Enum.IsDefined(s.Method) &&
        s.Weight is > 0 and <= 1e9 && Fraction(s.ClusterCorrelation) && s.PopulationWeight is >= 0 and <= 1e12;
    internal static bool Matches(DmSurveyTerms terms, DmSurveySample sample) => sample.Metric == terms.Scope.Metric &&
        terms.Scope.Economies.Contains(sample.EconomyId, StringComparer.Ordinal) && sample.ObservedMonth >= terms.ObserveFrom &&
        sample.ObservedMonth <= terms.ObserveThrough && sample.Method == terms.Method &&
        (terms.Scope.Category == null || sample.Category == terms.Scope.Category) &&
        (terms.Scope.Platform == null || sample.Platform == terms.Scope.Platform) &&
        (terms.Scope.Audience == null || sample.Audience == terms.Scope.Audience);
    internal static string[] Distinct(IEnumerable<string> items) => items.Where(Text).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    internal static DmSurveySample[] Draw(IEnumerable<DmSurveySample> input, IEnumerable<DmSurveySample> prior,
        DmSurveyTerms terms, string supplier, string batchId, int month, ulong seed, int limit, bool publish = false,
        string contractId = null)
    {
        if (limit <= 0) return [];
        var seen = prior.Select(s => s.SubjectId).ToHashSet(StringComparer.Ordinal);
        var stream = new IndustryReplayState { Seed = seed }.Get(FormattableString.Invariant($"dm-survey/{batchId}/{month}"));
        var sources = input.Where(s => s.VisibleMonth <= month && Matches(terms, s) && !seen.Contains(s.SubjectId) &&
                (s.AuthorizedCompany == null || s.AuthorizedCompany == supplier) &&
                (s.AuthorizedContract == null || s.AuthorizedContract == contractId && s.AuthorizedCompany == supplier) &&
                (!publish || s.MayPublish && s.AuthorizedCompany == null && s.AuthorizedContract == null))
            .OrderBy(s => s.SubjectId, StringComparer.Ordinal).ThenBy(s => s.ObservedMonth).ThenBy(s => s.SourceId, StringComparer.Ordinal)
            .ThenBy(s => s.Frame, StringComparer.Ordinal).ThenBy(s => s.Positive).DistinctBy(s => s.SubjectId)
            .Select(s => (Sample: s, Key: stream.Word())).ToArray();
        // Rotate through represented economy/stratum groups before consuming the remainder of any one group.
        return sources.GroupBy(x => (x.Sample.EconomyId, x.Sample.Stratum))
            .SelectMany(g => g.OrderBy(x => x.Key).Select((x, index) => (x.Sample, x.Key, Index: index)))
            .OrderBy(x => x.Index).ThenBy(x => x.Key).Take(limit).Select(x => x.Sample).ToArray();
    }

    internal static DmSurveyReportView Summarize(string id, DmSurveyTerms terms, IEnumerable<DmSurveySample> observations,
        int month, bool publish = false)
    {
        var samples = observations.Where(s => s.VisibleMonth <= month && Matches(terms, s)).DistinctBy(s => s.SubjectId).ToArray();
        var covered = Distinct(samples.Select(s => s.EconomyId));
        var missing = terms.Scope.Economies.Except(covered, StringComparer.Ordinal).ToArray();
        double coverage = (double)covered.Length / terms.Scope.Economies.Length;
        var frames = Distinct(samples.Select(s => s.Frame));
        var eligibility = Distinct(samples.Select(s => s.Eligibility));
        var versions = Distinct(samples.Select(s => s.GeographyVersion));
        bool probability = terms.Method == DmSurveyMethod.Probability;
        bool numeric = samples.Length > 0 && terms.Method != DmSurveyMethod.PublicFeedback;
        var groups = samples.GroupBy(s => (s.EconomyId, s.Stratum)).ToArray();
        bool calibrated = groups.Length > 1 && groups.All(g => g.First().PopulationWeight > 0 && g.All(s => s.PopulationWeight == g.First().PopulationWeight));
        bool representative = probability && samples.Length > 0 && (groups.Length == 1 || calibrated) && eligibility.Length == 1 &&
            samples.All(s => s.RepresentativeFrame && Text(s.GeographyVersion)) &&
            samples.GroupBy(s => s.EconomyId).All(g => g.Select(s => s.GeographyVersion).Distinct(StringComparer.Ordinal).Count() == 1);
        var weighted = groups.SelectMany(g =>
        {
            double factor = calibrated ? g.First().PopulationWeight / g.Sum(s => s.Weight) : 1;
            return g.Select(s => (Sample: s, Weight: factor * s.Weight));
        }).ToArray();
        double sum = weighted.Sum(x => x.Weight), positive = weighted.Where(x => x.Sample.Positive).Sum(x => x.Weight);
        double varianceWeight = weighted.Sum(x => x.Weight * x.Weight);
        // Cluster covariance belongs to the same economy and source; identical respondent keys were removed above.
        foreach (var cluster in weighted.Where(x => Text(x.Sample.ClusterId)).GroupBy(x => (x.Sample.EconomyId, x.Sample.SourceId, x.Sample.ClusterId)))
        {
            double total = cluster.Sum(x => x.Weight);
            varianceWeight += cluster.Max(x => x.Sample.ClusterCorrelation) * Math.Max(0, total * total - cluster.Sum(x => x.Weight * x.Weight));
        }
        double effective = varianceWeight > 0 ? Math.Min(samples.Length, sum * sum / varianceWeight) : 0;
        double estimate = sum > 0 ? positive / sum : 0;
        double? lower = null, upper = null, error = null;
        if (representative && effective >= 1)
        {
            const double z = 1.96;
            if (effective >= 30 && estimate * effective >= 5 && (1 - estimate) * effective >= 5)
            {
                error = z * Math.Sqrt(.25 / effective);
                lower = Math.Max(0, estimate - error.Value);
                upper = Math.Min(1, estimate + error.Value);
            }
            else
            {
                double denominator = 1 + z * z / effective;
                double center = (estimate + z * z / (2 * effective)) / denominator;
                double margin = z * Math.Sqrt(estimate * (1 - estimate) / effective + z * z / (4 * effective * effective)) / denominator;
                lower = Math.Clamp(center - margin, 0, 1);
                upper = Math.Clamp(center + margin, 0, 1);
                error = Math.Max(estimate - lower.Value, upper.Value - estimate);
            }
        }
        bool precise = representative && missing.Length == 0 && effective >= terms.TargetEffectiveSamples && error <= terms.MaximumError;
        string finding = samples.Length == 0 ? "no_sample" : !numeric ? "qualitative" : !representative ? "respondents" :
            missing.Length > 0 ? "partial" : "representative";
        return new(id, Copy(terms.Scope), terms.Method, terms.ObserveFrom, terms.ObserveThrough, month,
            precise ? DmSurveyConfidence.Representative : samples.Length == 0 ? DmSurveyConfidence.Unknown : DmSurveyConfidence.Directional,
            numeric ? samples.Length : null, numeric ? effective : null, numeric ? positive : null, numeric ? sum : null,
            numeric ? estimate : null, lower, upper, error, coverage, covered, missing, Distinct(samples.Select(DmUnitSurveyConsent.DisplaySource)),
            frames, eligibility, versions, calibrated ? "stratified" : samples.All(s => s.Weight == 1) ? "equal" : "weighted",
            "dm.survey.finding." + finding, false, numeric && !representative, publish);
    }
}
