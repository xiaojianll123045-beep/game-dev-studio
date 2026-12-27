using System;
using System.Linq;

public partial class GameManager
{
    internal string[] ObserveMarketCompanies() => !HasIndustryCampaign || _competitor == null ? [] :
        _competitor.OperatingStudios.Select(studio => studio.Name).Where(name => CompetitorCompanyId(name) > 0)
            .Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToArray();

    internal CompetitorDatedRange? ObservePublicPlatformShare(string maker, int month) => HasIndustryCampaign ?
        Intel.PublicPlatformShare(CompetitorCompanyId(maker), Math.Min(month, GameMonth), IntelConfig.Value) : null;

    internal CompetitorMarketResearchQuote QueryPlayerMarketResearch(string maker) =>
        !HasIndustryCampaign || _gameOver || _closingMonth || ModDecisionReadOnly || PlayerFinanceFrozen || RivalStudio(maker) is not { IsOperating: true } ? new("unavailable", 0, null) :
        Intel.MarketResearchQuote(0, CompetitorCompanyId(maker), GameMonth, GovernanceCash, IntelConfig.Value);

    internal CompetitorMarketResearchQuote OrderPlayerMarketResearch(string maker, int expectedMonth)
    {
        if (expectedMonth != GameMonth) return new("stale", 0, null);
        var quote = QueryPlayerMarketResearch(maker);
        return quote.Status != "available" ? quote :
            Intel.OrderMarketResearch(0, CompetitorCompanyId(maker), GameMonth, GovernanceCash,
                IntelConfig.Value, cost => _res.SpendMoney(cost, "research", maker));
    }
}
