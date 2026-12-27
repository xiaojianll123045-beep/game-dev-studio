using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public sealed record PressureObservation(string TargetId, PressureProduct Product, double CumulativeLossPoints,
    int ConsecutiveLossMonths, bool ForecastLoss, int? ThresholdReachedMonth, bool IsPlayer = false,
    AiCompanyPersonality Personality = AiCompanyPersonality.Platform, bool ReliableIntelligence = true,
    PressureMarketKey Market = null);
public sealed record PressureResponse(PressureEntry Incident, AiTacticCandidate Action);
public sealed record PressureResponseReceipt(int TriggerId, AiTacticAction Action);

public sealed partial class PressureState
{
    public List<PressureResponseReceipt> Responses { get; set; } = new();

    // Numeric §8 is applied by IndustryAiBrain. The business layer quotes only currently legal actions.
    public IReadOnlyList<PressureResponse> GetAiResponses(int month, int level, int seed,
        IEnumerable<PressureObservation> observations, Func<PressureEntry, IReadOnlyList<string>, IEnumerable<AiTacticCandidate>> quote)
    {
        if (level <= 1) return Array.Empty<PressureResponse>();
        var incidents = observations.Where(o => !o.IsPlayer).Select(o => (Observation: o, Entry: IncidentFor(o, month)))
            .Where(pair => pair.Entry != null).DistinctBy(pair => pair.Entry.Id).ToArray();
        var result = new List<PressureResponse>();
        foreach (var (observation, entry) in incidents) {
            string[] partners = level < 4 ? Array.Empty<string>() : incidents.Where(other =>
                other.Entry.TargetId != entry.TargetId && other.Entry.Product.OwnerId == entry.Product.OwnerId &&
                other.Entry.Product.Kind == entry.Product.Kind)
                .Select(other => other.Entry.TargetId).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            var context = new AiTacticalContext(level, month, seed, observation.TargetId, observation.Personality, observation.ReliableIntelligence);
            var threat = new AiThreat(entry.Refusal ? AiThreatKind.LicenseRefusal : AiThreatKind.Pressure,
                entry.Product.OwnerId, entry.Month, observation.ForecastLoss, observation.CumulativeLossPoints,
                observation.ConsecutiveLossMonths, observation.ThresholdReachedMonth, 0) {
                Id = entry.Id.ToString(CultureInfo.InvariantCulture)
            };
            var candidates = quote(entry, partners).Where(c => !Responses.Exists(r => r.TriggerId == entry.Id &&
                ResponseGroup(r.Action) == ResponseGroup(c.Action)) && c.OtherAffectedAiCompanyIds.All(partners.Contains));
            result.AddRange(IndustryAiBrain.ChooseTactics(context, threat, candidates).Select(action => new PressureResponse(entry, action)));
        }
        return result;
    }

    // Advance notices can be evaluated before charges are posted. The provider owns notice identity and migration progress.
    public static IReadOnlyList<AiTacticCandidate> PlanAnnouncedPressure(AiTacticalContext context,
        AiThreat announced, IEnumerable<AiTacticCandidate> candidates) =>
        context.Level == 5 && announced.PressureAnnounced && announced.Kind == AiThreatKind.Pressure
            ? IndustryAiBrain.ChooseTactics(context, announced, candidates) : Array.Empty<AiTacticCandidate>();

    private PressureEntry IncidentFor(PressureObservation o, int month)
    {
        var relevant = Entries.Where(e => e.TargetId == o.TargetId && SameProduct(e.Product, o.Product) && e.Month <= month &&
            (e.Market == null || e.Market == o.Market));
        if (!GetEffects(o.Product, o.TargetId, month, o.Market).CanLicense)
            return relevant.LastOrDefault(e => e.Refusal);
        return relevant.LastOrDefault(e => !e.Refusal && Chargeable(e, month));
    }

    private static AiTacticAction ResponseGroup(AiTacticAction action) => action switch {
        AiTacticAction.SwitchPlatform or AiTacticAction.UseExistingAlternative or AiTacticAction.UseOpenSource or
            AiTacticAction.ShareAlternative or AiTacticAction.CollectiveSwitch => AiTacticAction.SwitchPlatform,
        AiTacticAction.StartReplacementResearch or AiTacticAction.JointResearch => AiTacticAction.StartReplacementResearch,
        _ => action
    };

    public void RecordResponse(PressureResponse response, int month)
    {
        var entry = response.Incident;
        if (!Entries.Contains(entry) || Responses.Exists(r => r.TriggerId == entry.Id &&
            ResponseGroup(r.Action) == ResponseGroup(response.Action.Action))) return;
        Responses.Add(new(entry.Id, response.Action.Action));
        Notice?.Invoke(new(PressureNoticeKind.Countered, month, entry.Product.OwnerId, entry.TargetId, entry.Product.ProductId));
    }
}
