using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed partial class IndustryCompetitorIntelligence
{
    private const int PlayerCompanyId = 0;
    private const int TrustSurveyChannel = 9;
    internal const double NeutralTrust = 50;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CompetitorSignal> PlayerTrustSurveys { get; set; }

    internal void RecordPlayerTrustSurvey(int month, double trust, CompetitorIntelRules rules)
    {
        if (!double.IsFinite(trust) || month % rules.QuarterMonths != 0) return;
        var surveys = PlayerTrustSurveys ??= [];
        if (surveys.Count > 0 && surveys[^1].Month >= month) return;

        int delay = Math.Max(1, rules.DisclosureDelay);
        surveys.Add(new("trust", "market-survey", month, month + delay, Math.Clamp(trust, 0, 100)));
        int released = surveys.FindLastIndex(survey => survey.Available <= month);
        if (released > 0) surveys.RemoveRange(0, released);
    }

    internal double ObservePlayerTrust(int observer, int month, int seed, CompetitorIntelRules rules)
    {
        var survey = PlayerTrustSurveys?.FindLast(sample => sample.Available <= month);
        if (survey == null) return NeutralTrust;

        // Apply the existing market estimate band to the survey. Repeated reads use the same sample.
        double error = Draw(seed, observer, PlayerCompanyId, survey.Month, TrustSurveyChannel) < .5
            ? -rules.SalesBand : rules.SalesBand;
        return Math.Clamp(survey.Value * (1 + error), 0, 100);
    }
}

public partial class GameManager
{
    private void RecordRivalReviewTrustSurvey() =>
        Intel.RecordPlayerTrustSurvey(GameMonth, _devMgr.PlayerTrust, IntelConfig.Value);

    internal double ObserveRivalReviewTrust(string observer) =>
        Intel.ObservePlayerTrust(CompetitorCompanyId(observer), GameMonth, IntelSeed, IntelConfig.Value);

    private static string MarketCatalogKey(IndustryRivalFirm firm) =>
        FormattableString.Invariant($"{firm.Name}/{firm.ModelQuarter}");

    private void RecordPlayerMarketObservations(CompetitorIntelRules rules)
    {
        int available = GameMonth + Math.Max(1, rules.DisclosureDelay);
        Intel.Record(0, new("trust", "publisher", GameMonth, available, _devMgr.PlayerTrust));
        var catalog = _devMgr.ReleasedGameSources().Where(game => game.PlatformTarget is { Own: false })
            .ToLookup(game => (game.PlatformTarget.Maker, game.PlatformTarget.ModelQuarter));
        foreach (var firm in MarketRivals.Firms)
        {
            double value = catalog[(firm.Name, firm.ModelQuarter)].Sum(CatalogContribution);
            if (value > 0 || Intel.Find(0).Signals.Any(s => s.Channel == "catalog" && s.Subject == MarketCatalogKey(firm)))
                Intel.Record(0, new("catalog", MarketCatalogKey(firm), GameMonth, available, value));
        }
        foreach (var evidence in WorldTechnology.ToSave().Evidence.Where(row => row.CompanyId == PlayerTechCompany &&
            row.Month == GameMonth && WorldTechOpenSource.HasTitle(row)))
            Intel.Record(0, new("tech", evidence.TechId, GameMonth, available));
    }

    private double ObservedPlayerMarketValue(string observer, string channel, string subject, double fallback, int drawChannel)
    {
        int id = CompetitorCompanyId(observer);
        if (id <= 0 || Intel.Find(0)?.Signals.FindLast(s => s.Channel == channel && s.Subject == subject &&
            s.Available <= GameMonth) is not {} signal) return fallback;
        double error = 2 * IndustryCompetitorIntelligence.Draw(IntelSeed, id, 0, signal.Month, drawChannel) - 1;
        return Math.Max(0, signal.Value * (1 + error * IntelConfig.Value.SalesBand));
    }
}
