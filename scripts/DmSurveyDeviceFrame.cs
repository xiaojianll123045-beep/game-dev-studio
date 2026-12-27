using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

internal static class DmSurveyDeviceSampling
{
    internal const string Metric = "dm.survey.metric.compatibility";
    internal sealed record Interval(long Count, DmCohortEligibility Eligibility);
    internal sealed record Stratum(string Id, string Economy, string Audience, Interval[] Intervals, DmSurveyDeviceChannel Channel);
    internal static string Key(params string[] parts) => string.Concat(parts.Select(part => FormattableString.Invariant($"{part?.Length ?? -1}:{part}")));

    // Floyd sampling costs O(draw count) in memory and in random draws, even for hundreds of millions of households.
    internal static long[] Indices(long size, int count, Random random)
    {
        var selected = new HashSet<long>();
        for (long i = size - count; i < size; i++)
        {
            long candidate = random.NextInt64(i + 1);
            if (!selected.Add(candidate)) selected.Add(i);
        }
        return selected.Order().ToArray();
    }

    internal static (DmSurveySample[] Samples, DmSurveyFrameAudit Audit) Draw(IEnumerable<Stratum> frame, string platform,
        string company, int month, ulong seed, int budget, string geographyVersion)
    {
        var strata = frame.OrderBy(s => s.Id, StringComparer.Ordinal).Select(s =>
        {
            long size = s.Intervals.Sum(x => x.Count);
            long contactable = s.Channel == null ? 0 : (long)decimal.Floor(size * (decimal)s.Channel.ContactCoverage);
            return (Stratum: s, Size: size, Contactable: contactable);
        }).Where(s => s.Size > 0).ToArray();
        long target = strata.Sum(s => s.Size), covered = strata.Sum(s => s.Contactable);
        int invites = (int)Math.Min(Math.Max(0, budget), covered);
        var waves = new List<DmSurveySample>(invites);
        var allocations = new int[strata.Length];
        for (int i = 0; i < strata.Length && invites > 0; i++)
            allocations[i] = strata[i].Contactable > 0 ? 1 : 0;
        if (allocations.Sum() > invites)
        {
            var order = new IndustryReplayState { Seed = seed }.Get(Key("survey-frame-strata", month.ToString(System.Globalization.CultureInfo.InvariantCulture), platform));
            var available = Enumerable.Range(0, strata.Length).Where(i => strata[i].Contactable > 0).ToArray();
            var selected = Indices(available.LongLength, invites, order).Select(value => available[(int)value]).ToHashSet();
            for (int i = 0; i < strata.Length; i++) if (!selected.Contains(i)) allocations[i] = 0;
        }
        int left = invites - allocations.Sum();
        long room = covered - allocations.Sum();
        var remainders = new decimal[strata.Length];
        int distributed = 0;
        if (left > 0 && room > 0)
        {
            for (int i = 0; i < strata.Length; i++)
            {
                decimal share = left * (decimal)(strata[i].Contactable - allocations[i]) / room;
                int whole = (int)decimal.Floor(share);
                allocations[i] += whole;
                distributed += whole;
                remainders[i] = share - whole;
            }
            foreach (int i in Enumerable.Range(0, strata.Length).Where(i => allocations[i] < strata[i].Contactable)
                .OrderByDescending(i => remainders[i]).Take(left - distributed)) allocations[i]++;
        }
        int refused = 0, unknown = 0, invited = 0, drawn = 0;
        for (int s = 0; s < strata.Length; s++)
        {
            int count = allocations[s];
            if (count == 0) continue;
            var (stratum, size, contactable) = strata[s];
            drawn++;
            invited += count;
            // The frame and invitation batch are shared by all suppliers at the same place and wave.
            // Sequential without-replacement draws preserve a common prefix across differing budgets.
            var lane = FormattableString.Invariant($"{month}/{stratum.Id}");
            var random = new IndustryReplayState { Seed = seed }.Get(Key("survey-frame-invite", lane));
            var consent = new IndustryReplayState { Seed = seed }.Get(Key("survey-frame-consent", lane, company));
            var indexes = new Dictionary<long, long>();
            var invitedIndices = new List<(long Index, bool Consented)>(count);
            for (int i = 0; i < count; i++)
            {
                long remaining = size - i;
                long slot = random.NextInt64(remaining);
                invitedIndices.Add((indexes.GetValueOrDefault(slot, slot), consent.NextDouble() < stratum.Channel.ConsentRate));
                long end = remaining - 1;
                indexes[slot] = indexes.GetValueOrDefault(end, end);
                indexes.Remove(end);
            }
            long boundary = 0;
            int interval = 0;
            foreach (var invitation in invitedIndices.OrderBy(x => x.Index))
            {
                if (!invitation.Consented) { refused++; continue; }
                while (invitation.Index >= boundary + stratum.Intervals[interval].Count)
                    boundary += stratum.Intervals[interval++].Count;
                var result = stratum.Intervals[interval].Eligibility;
                if (result == DmCohortEligibility.Unknown) { unknown++; continue; }
                string subject = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                    FormattableString.Invariant($"dm-survey-device/{seed}/{lane}/{invitation.Index}"))));
                waves.Add(new(subject, "dm.survey.channel.device_panel", null, stratum.Economy, Metric, month, month,
                    result == DmCohortEligibility.Yes, DmSurveyMethod.Probability, "dm.survey.frame.simulated_households",
                    "dm.survey.eligibility.household_platform", Category: null, Platform: platform, Audience: stratum.Audience,
                    AuthorizedCompany: company, RepresentativeFrame: false, Stratum: stratum.Id, PopulationWeight: size,
                    GeographyVersion: geographyVersion));
            }
        }
        bool representative = target > 0 && target == covered && drawn == strata.Length && waves.Count > 0 && refused == 0 && unknown == 0 &&
            strata.All(s => s.Stratum.Intervals.All(i => i.Eligibility != DmCohortEligibility.Unknown));
        if (representative) for (int i = 0; i < waves.Count; i++) waves[i] = waves[i] with { RepresentativeFrame = true };
        return (waves.ToArray(), new(target, covered, strata.Length, drawn, invited, refused, unknown, waves.Count, representative));
    }
}

public partial class GameManager
{
    // A department may form an opt-in channel at its own registered presence only. Regional aggregate ownership is never queried.
    public bool ConfigureDmSurveyDeviceChannel(string company, string economy, int throughMonth, double coverage, double consentRate) =>
        CanRunDmSurveyCommandFor(company) && ConfigureDmSurveyDeviceChannelAt(company, economy, throughMonth, coverage, consentRate, GameMonth);

    internal bool ConfigureDmSurveyDeviceChannelAt(string company, string economy, int throughMonth, double coverage, double consentRate, int month)
    {
        if (DmSurveyDepartmentFor(company) is not { Suspended: false } department || !DmSurveyOperating(company) ||
            EconomicRegionCatalog.CanonicalEconomy(economy) != economy || economy == null ||
            !department.Plan.Economies.Contains(economy, StringComparer.Ordinal) || !department.Plan.Methods.Contains(DmSurveyMethod.Probability) ||
            !DmSurveySampling.Fraction(coverage) || !DmSurveySampling.Fraction(consentRate) ||
            throughMonth < month || throughMonth > month + 12L) return false;
        if (coverage == 0) return department.DeviceChannels.Remove(economy);
        string region = company == PlayerTechCompany ? HomeRegion : StudioOfficeRegion(DmSurveyStudio(company));
        if (!EconomicRegionCatalog.IsActive(region)) return false;
        string home = company == PlayerTechCompany ? HomeEconomy ?? EconomicRegionCatalog.DefaultEconomy(region) : EconomicRegionCatalog.DefaultEconomy(region);
        if (EconomicRegionCatalog.CanonicalEconomy(home) != economy) return false;
        department.DeviceChannels[economy] = new(economy, throughMonth, coverage, consentRate);
        return true;
    }

    private static bool IsDmSurveyDeviceQuestion(DmSurveyTerms terms) => terms.Method == DmSurveyMethod.Probability &&
        terms.Scope.Metric == DmSurveyDeviceSampling.Metric && terms.Scope.Category == null && DmSurveySampling.Text(terms.Scope.Platform);

    private static DmSurveyReportView DmSurveyWithFrame(DmSurveyReportView view, DmSurveyFrameAudit audit)
    {
        if (audit == null) return view;
        double coverage = audit.TargetPeople > 0 ? (double)audit.ContactablePeople / audit.TargetPeople : 0;
        return view with { FrameAudit = audit, Coverage = Math.Min(coverage, view.Coverage) };
    }

    private (DmSurveySample[] Samples, DmSurveyFrameAudit Audit) DmSurveyRunDeviceQuestion(string company, DmSurveyTerms terms, int month, ulong seed, int budget)
    {
        if (!IsDmSurveyDeviceQuestion(terms) || terms.ObserveFrom != month || terms.ObserveThrough != month) return ([], null);
        var channels = DmSurveyDepartmentFor(company)?.DeviceChannels;
        var scope = terms.Scope;
        var frame = DynamicMarket.Cohorts.Groups.Where(g => g.PurposeId == "household" && scope.Economies.Contains(g.EconomyId, StringComparer.Ordinal) &&
            EconomicRegionCatalog.CanonicalEconomy(g.EconomyId) == g.EconomyId && (scope.Audience == null || scope.Audience == g.ClassId))
            .GroupBy(g => (g.EconomyId, g.ClassId, g.PurposeId, g.ContactTierId)).Select(g =>
            {
                var k = g.Key;
                string id = DmSurveyDeviceSampling.Key(k.EconomyId, k.ClassId, k.PurposeId, k.ContactTierId);
                var permit = channels?.GetValueOrDefault(k.EconomyId);
                var intervals = g.SelectMany(group => group.Layers).Where(layer => layer.Count > 0).OrderBy(layer => layer.Id, StringComparer.Ordinal)
                    .Select(layer => new DmSurveyDeviceSampling.Interval(layer.Count, layer.Devices.Values.Any(d => d.PlatformId == scope.Platform)
                        ? DmCohortEligibility.Yes : layer.DevicesComplete ? DmCohortEligibility.No : DmCohortEligibility.Unknown)).ToArray();
                return new DmSurveyDeviceSampling.Stratum(id, k.EconomyId, k.ClassId, intervals, permit?.ValidThroughMonth >= month ? permit : null);
            }).ToArray();
        var result = DmSurveyDeviceSampling.Draw(frame, scope.Platform, company, month, seed, budget,
            FormattableString.Invariant($"economic-region-catalog/16/{CalendarYearAt(month)}"));
        var present = frame.Select(s => s.Economy).ToHashSet(StringComparer.Ordinal);
        if (scope.Economies.Any(e => !present.Contains(e)))
            return (result.Samples.Select(s => s with { RepresentativeFrame = false }).ToArray(), result.Audit with { CanRepresentTarget = false });
        return result;
    }
}
