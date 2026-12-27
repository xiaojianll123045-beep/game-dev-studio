using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public enum DmAdvisorPreset { PublicOnly, LowCost, Rivals, NewPlatform, Comprehensive, Custom }
public enum DmAdvisorAutomationAction { Buy, Renew, Amend, Commission }
public sealed record DmAdvisorTopic(string Metric, string EconomyId = null, string Category = null, string PlatformId = null,
    bool Required = true, int Priority = 0, long MaximumCents = long.MaxValue,
    DmSurveyConfidence MinimumConfidence = DmSurveyConfidence.Directional, int MinimumEffectiveSamples = 0);
public sealed record DmAdvisorPolicy
{
    public int Version { get; init; }
    public bool Enabled { get; init; }
    public DmAdvisorPreset Preset { get; init; } = DmAdvisorPreset.PublicOnly;
    public long BudgetCents { get; init; }
    public long ReserveCents { get; init; }
    public int IntervalMonths { get; init; } = 1;
    public DmAdvisorTopic[] Topics { get; init; } = [];
    public string[] RenewalSuppliers { get; init; } = [];
    public long MaximumRenewalCents { get; init; }
    public bool AllowAmendments { get; init; }
    public long MaximumAmendmentDeltaCents { get; init; }
    public bool AllowNarrowerScope { get; init; }
    public bool AllowRush { get; init; }
}
public sealed record DmAdvisorPolicyPreview(DmAdvisorPolicy Policy, DmAdvisorTopic[] Topics, long CommittedCents,
    long AvailableCents, long PlannedCents, string[] OfferIds, DmAdvisorTopic[] CoverageGaps, string[] Alerts);
public sealed record DmAdvisorActivity(int Month, int Version, DmAdvisorAutomationAction? Action, string Subject,
    long Cents, string Reason, bool Alert, string[] ReportIds);
public sealed record DmAdvisorRequest(string Company, int Version, DmAdvisorTopic Topic, long Cap);
public sealed class DmAdvisorState : IJsonOnDeserialized
{
    public int LastClosedMonth { get; set; } = -1;
    public Dictionary<string, DmAdvisorPolicy> Policies { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> LastRuns { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<DmAdvisorActivity>> Activity { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DmAdvisorRequest> Requests { get; set; } = new(StringComparer.Ordinal);
    void IJsonOnDeserialized.OnDeserialized()
    {
        if (LastClosedMonth < -1 || Policies == null || LastRuns == null || Activity == null || Requests == null ||
            Requests.Values.Any(r => r?.Topic == null || r.Cap <= 0 || r.Version <= 0) ||
            Policies.Any(p => !DmAdvisorAutomation.Valid(p.Value) || p.Value.Version < 1) ||
            LastRuns.Any(p => p.Value < 0 || p.Value > LastClosedMonth) || Activity.Values.Any(v => v == null))
            throw new JsonException("Invalid market advisor state");
    }
}

internal static class DmAdvisorAutomation
{
    internal const string Metric = "dm.survey.metric.";
    internal static bool Valid(DmAdvisorPolicy p) => p != null && Enum.IsDefined(p.Preset) && p.BudgetCents >= 0 &&
        p.ReserveCents >= 0 && p.IntervalMonths is >= 1 and <= 24 && p.Topics is { Length: <= 128 } &&
        p.Topics.All(t => t != null && !string.IsNullOrWhiteSpace(t.Metric) && t.MaximumCents >= 0 &&
            Enum.IsDefined(t.MinimumConfidence) && t.MinimumEffectiveSamples >= 0) &&
        p.RenewalSuppliers is { Length: <= 128 } && p.RenewalSuppliers.All(s => !string.IsNullOrWhiteSpace(s)) &&
        p.MaximumRenewalCents >= 0 && p.MaximumAmendmentDeltaCents >= 0;

    internal static DmAdvisorPolicy Copy(DmAdvisorPolicy p) => p with
    { Topics = p.Topics.ToArray(), RenewalSuppliers = p.RenewalSuppliers.ToArray() };

    internal static DmAdvisorTopic[] Topics(DmAdvisorPolicy p, string home) => (p.Preset switch
    {
        DmAdvisorPreset.PublicOnly => Array.Empty<DmAdvisorTopic>(),
        DmAdvisorPreset.LowCost => [new(Metric + "demand", home), new(Metric + "price", home, Required: false)],
        DmAdvisorPreset.Rivals => [new(Metric + "price", home), new(Metric + "availability", home), new(Metric + "service", home, Required: false)],
        DmAdvisorPreset.NewPlatform => [new(Metric + "demand", home, "hardware"), new(Metric + "compatibility", home),
            new(Metric + "availability", home, "games"), new(Metric + "availability", home, "hardware")],
        DmAdvisorPreset.Comprehensive => [new(Metric + "demand", home, "games"), new(Metric + "demand", home, "hardware"),
            new(Metric + "demand", home, "software"), new(Metric + "demand", home, "institutional")],
        _ => p.Topics
    }).Concat(p.Preset is DmAdvisorPreset.Custom or DmAdvisorPreset.PublicOnly ? [] : p.Topics).Distinct()
        .OrderByDescending(t => t.Required).ThenByDescending(t => t.Priority).ThenBy(t => t.Metric, StringComparer.Ordinal)
        .ThenBy(t => t.EconomyId, StringComparer.Ordinal).ThenBy(t => t.Category, StringComparer.Ordinal)
        .ThenBy(t => t.PlatformId, StringComparer.Ordinal).ToArray();

    internal static bool Covers(DmSurveyReportView r, DmAdvisorTopic t, int month) =>
        r?.Scope != null && r.ObserveThrough >= month - 1 && r.ObserveThrough <= month && r.PublishedMonth <= month &&
        r.Scope.Metric == t.Metric && (t.EconomyId == null || r.CoveredEconomies?.Contains(t.EconomyId) == true) &&
        (t.Category == null || t.Category == r.Scope.Category) && (t.PlatformId == null || t.PlatformId == r.Scope.Platform) &&
        (int)r.Confidence >= (int)t.MinimumConfidence && (t.MinimumEffectiveSamples == 0 || r.EffectiveSamples >= t.MinimumEffectiveSamples);

    // Include unpaid contractual obligations only. Existing escrow has already left spendable cash.
    internal static long Room(DmAdvisorPolicy policy, long cash, long committed, long spent = 0) =>
        (long)Math.Clamp(Math.Min((decimal)policy.BudgetCents - committed - spent,
            (decimal)cash - policy.ReserveCents - committed), 0m, long.MaxValue);

    internal static DmAdvisorPolicyPreview Preview(DmAdvisorPolicy p, string home, int month, long cash, long committed,
        IEnumerable<DmSurveyReportView> reports, IEnumerable<DmSurveyOfferView> offers)
    {
        var topics = Topics(p, home);
        var known = reports.ToList();
        var planned = new List<string>();
        var alerts = new HashSet<string>(StringComparer.Ordinal);
        if (committed > p.BudgetCents || (decimal)cash - committed < p.ReserveCents) alerts.Add("reserve");
        long room = Room(p, cash, committed), remaining = room;
        var sorted = offers.Where(o => o != null && o.Price > 0).OrderBy(o => o.Price).ThenBy(o => o.Id, StringComparer.Ordinal).ToArray();
        var gaps = new List<DmAdvisorTopic>();
        foreach (var topic in topics)
        {
            if (known.Any(report => Covers(report, topic, month))) continue;
            var offer = p.Enabled && p.Preset != DmAdvisorPreset.PublicOnly ? sorted.FirstOrDefault(o =>
                o.Price <= remaining && o.Price <= topic.MaximumCents && Covers(o.Preview, topic, month)) : null;
            if (offer == null)
            {
                if (topic.Required) gaps.Add(topic);
                if (sorted.Any(o => Covers(o.Preview, topic, month)))
                    alerts.Add(sorted.Any(o => o.Price <= topic.MaximumCents && Covers(o.Preview, topic, month)) ? "budget" : "authority");
                continue;
            }
            if (planned.Contains(offer.Id)) continue;
            planned.Add(offer.Id);
            known.Add(offer.Preview);
            remaining -= offer.Price;
        }
        if (gaps.Count > 0) alerts.Add("coverage-gap");
        return new(Copy(p), topics, committed, room, room - remaining, planned.ToArray(), gaps.ToArray(),
            alerts.OrderBy(a => a, StringComparer.Ordinal).ToArray());
    }

    internal static bool TryAuthorize(DmAdvisorPolicy p, DmAdvisorAutomationAction action, string supplier,
        long charge, long room, long priceDelta = 0, bool narrows = false, bool rush = false,
        bool bothPartiesAuthorized = false) => Valid(p) && p.Version > 0 && p.Enabled && p.Preset != DmAdvisorPreset.PublicOnly &&
        charge >= 0 && charge <= room && (!rush || p.Preset is DmAdvisorPreset.NewPlatform or DmAdvisorPreset.Custom && p.AllowRush) &&
        (action switch
        {
            DmAdvisorAutomationAction.Buy or DmAdvisorAutomationAction.Commission => charge > 0,
            DmAdvisorAutomationAction.Renew => p.RenewalSuppliers.Contains(supplier, StringComparer.Ordinal) &&
                charge <= p.MaximumRenewalCents,
            DmAdvisorAutomationAction.Amend => p.AllowAmendments && bothPartiesAuthorized &&
                Math.Abs((decimal)priceDelta) <= p.MaximumAmendmentDeltaCents && (!narrows || p.AllowNarrowerScope),
            _ => false
        });
}
