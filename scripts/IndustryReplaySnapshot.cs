using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

// These monthly inputs were absent from older slots. The regular slot remains the owner of
// balances, projects, the rival production queue and all other already-persisted state.
internal sealed record IndustryReplayRival(int Fans, bool Acquired, CEOArchetype Personality, string Executive,
    int Rivalry, Dictionary<string,int> Portfolio,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string,bool> Technology = null);
internal sealed record IndustryReplayMarket(float Sentiment, float Base, int Phase, Dictionary<string,int> Defections,
    List<IndustryReplayRival> Firms);
internal sealed record IndustryReplayTrends(int UntilTrend, int HypeTick, List<MarketTrend> Trends,
    List<MarketHypeCycle> Hypes, List<string> History);
internal sealed record IndustryReplayEconomy(float Reputation, float MaxReputation, float Potential, int Breakthroughs,
    float Heat, float Costs, List<MarketInvestment> Investments, List<PhysicalVenue> Venues);
internal sealed record IndustryReplayOrganization(CompanyMission Mission, EconomyPhase Phase, int Months, OrgStage Stage,
    FounderLife Founder, List<OkrGoal> Goals, int GoalYear, float Brand, List<LongTermSystemEx.MuseumSnapshot> Museum);
internal sealed record IndustryReplaySnapshot(IndustryReplayMarket Market, IndustryReplayTrends Trends,
    IndustryReplayEconomy Economy, IndustryReplayOrganization Organization, int NextEmployee, List<OutsourceContract> Contracts,
    List<StoryEvents.InspirationFragment> Fragments, IndustryReplaySwan[] Swans = null);

public partial class CompetitorAI
{
    internal IndustryReplayMarket CaptureReplay() => new(MarketSentiment, _sentimentBase, _sentimentPhase, _defectedLegends,
        Studios.Select(s => new IndustryReplayRival(s.Fans, s.IsAcquired, s.CEOArchetype, s.CEOName, s.RivalryWithPlayer, s.Portfolio)).ToList());
    internal void RestoreReplay(IndustryReplayMarket market)
    {
        (MarketSentiment, _sentimentBase, _sentimentPhase, _defectedLegends) = (market.Sentiment, market.Base, market.Phase, market.Defections);
        for (int i = 0; i < Studios.Count; i++) {
            var s = Studios[i]; var data = market.Firms[i];
            (s.Fans, s.IsAcquired, s.CEOArchetype, s.CEOName, s.RivalryWithPlayer, s.Portfolio) =
                (data.Fans, data.Acquired, data.Personality, data.Executive, data.Rivalry, data.Portfolio);
        }
    }
}
public partial class MarketTrendManager
{
    internal IndustryReplayTrends CaptureReplay() => new(MonthsUntilNextTrend, _hypeCycleCounter, ActiveTrends, HypeCycles, TrendHistory);
    internal void RestoreReplay(IndustryReplayTrends data) => (MonthsUntilNextTrend, _hypeCycleCounter, ActiveTrends, HypeCycles, TrendHistory) =
        (data.UntilTrend, data.HypeTick, data.Trends, data.Hypes, data.History);
}
public partial class EmployeeManager
{
    internal int ReplayNextEmployee { get => _nextId; set => _nextId = value; }
}
public partial class GameManager
{
    private static readonly JsonSerializerOptions ReplayJson = new() { IncludeFields = true, IgnoreReadOnlyProperties = true, RespectRequiredConstructorParameters = true };
    private string SaveReplaySnapshot()
    {
        var e = _economySys; var o = _longTermSys;
        var state = new IndustryReplaySnapshot(_competitor.CaptureReplay(), _trendMgr.CaptureReplay(),
            new(e.IndustryReputation, e.MaxIndustryReputation, e.CreativePotential, e.CreativeBreakthroughCount, e.MarketHeatMultiplier, e.CostIndex, e.Investments, e.Venues),
            new(o.Mission, o.CurrentPhase, o.PhaseMonths, o.OrgStage, o.FounderLife, o.CurrentOKRs, o.LastOKRYear, o.EmployerBrand, o.MuseumData),
            _empMgr.ReplayNextEmployee, _teamMgr.AvailableContracts, GetNode<StoryEvents>("StoryEvents").Fragments, BlackSwanManager.CaptureReplay());
        return JsonSerializer.Serialize(state, ReplayJson);
    }
    private static IndustryReplaySnapshot ReadReplaySnapshot(JsonElement root)
    {
        if (!root.TryGetProperty("replaySimulation", out var node)) return null;
        var s = node.Deserialize<IndustryReplaySnapshot>(ReplayJson);
        if (s?.Market?.Firms == null || s.Market.Defections == null || s.Market.Firms.Count != root.GetProperty("competitors").GetArrayLength() ||
            s.Market.Firms.Any(f => f?.Portfolio == null || !root.TryGetProperty("worldTech", out _) && f.Technology == null) || s.Trends?.Hypes == null || s.Trends.Trends == null || s.Trends.History == null ||
            s.Trends.Hypes.Contains(null) || s.Trends.Trends.Any(t => t?.BoostedGenres == null || t.BoostedThemes == null || t.PenalizedGenres == null || t.PenalizedThemes == null) ||
            s.Economy?.Investments == null || s.Economy.Venues == null || s.Economy.Venues.Contains(null) || s.Economy.Investments.Contains(null) ||
            s.Organization?.Founder == null || s.Organization.Goals == null || s.Organization.Goals.Contains(null) || s.Organization.Museum == null ||
            s.Contracts == null || s.NextEmployee < 2 || s.Fragments == null) throw new JsonException("Invalid replay simulation snapshot");
        if (s.Swans?.Any(row => row?.Id == null || row.Modifiers == null || row.Remaining < 0) == true) throw new JsonException("Invalid black swan replay state");
        return s;
    }
    private void RestoreReplaySnapshot(IndustryReplaySnapshot s)
    {
        if (s == null) {
            // Old slots never saved these offers. Regenerate them in the slot's detached migration stream,
            // independent of the title screen RNG or the scene from which the player chose Load.
            if (ReplayStreams != null) _teamMgr.RefreshContracts();
            return;
        }
        _competitor.RestoreReplay(s.Market); _trendMgr.RestoreReplay(s.Trends);
        _empMgr.ReplayNextEmployee = s.NextEmployee;
        _teamMgr.AvailableContracts.Clear(); _teamMgr.AvailableContracts.AddRange(s.Contracts);
        var fragments = GetNode<StoryEvents>("StoryEvents").Fragments;
        fragments.Clear(); fragments.AddRange(s.Fragments);
        var e = _economySys; var d = s.Economy;
        (e.IndustryReputation, e.MaxIndustryReputation, e.CreativePotential, e.CreativeBreakthroughCount, e.MarketHeatMultiplier, e.CostIndex, e.Investments, e.Venues) =
            (d.Reputation, d.MaxReputation, d.Potential, d.Breakthroughs, d.Heat, d.Costs, d.Investments, d.Venues);
        var o = _longTermSys; var g = s.Organization;
        (o.Mission, o.CurrentPhase, o.PhaseMonths, o.OrgStage, o.FounderLife, o.CurrentOKRs, o.LastOKRYear, o.EmployerBrand, o.MuseumData) =
            (g.Mission, g.Phase, g.Months, g.Stage, g.Founder, g.Goals, g.GoalYear, g.Brand, g.Museum);
    }
}
public partial class IndustryCampaignData
{
    [JsonIgnore] internal IndustryReplaySnapshot LoadedSimulation { get; set; }
}
