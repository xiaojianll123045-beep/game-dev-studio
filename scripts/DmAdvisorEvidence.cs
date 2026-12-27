using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

public partial class GameManager
{
    private static string DmAdvisorOperationId(int month, int version, string company, string subject) =>
        FormattableString.Invariant($"advisor/{month}/{version}/") + Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(FormattableString.Invariant($"{company.Length}:{company}{subject}"))));

    // Same title, launch channel, market and known price. Each settled month is one equally weighted
    // replay scenario for a one-month continuation decision. Captured orders do not estimate total market demand.
    private IEnumerable<(DmAdvisor.Candidate Candidate, DmAdvisor.Evidence Evidence)> DmAdvisorOwnPilots(
        string company, int closed, int salesMonths)
    {
        if (company != PlayerTechCompany || salesMonths != 1 || closed < 1 || _devMgr == null) yield break;
        long cash = DmAdvisorCash(company), reserve = GetDmAdvisorPolicy(company).ReserveCents;
        foreach (var game in _devMgr.ReleasedGameSources().Where(g => OwnCatalogueTitle(g) && g.PriceModel == PriceModel.BuyToPlay &&
                     g.DevelopmentCost is > 0 and <= long.MaxValue / 100 && !string.IsNullOrEmpty(g.DesktopId)))
        {
            var months = game.Market?.Receipts.Where(r => r.Month == closed || r.Month == closed - 1).OrderBy(r => r.Month).ToArray();
            if (months is not { Length: 2 } || months[0].Month != closed - 1 || months[1].Month != closed ||
                months.Any(r => r.Trade == null || r.Trade.DealerPaid != 0 || r.Refunds != 0 || r.PreorderUnits != 0 || r.DeferredShare != 0)) continue;
            foreach (var region in months[1].Trade.Lines.Where(l => l.Route == GameTradeRoute.DirectDigital && l.Paid > 0)
                         .Select(l => l.Region).Distinct(StringComparer.Ordinal))
            {
                var rows = months.Select(m => m.Trade.Lines.Where(l => l.Region == region && l.Sku.Form == game.Platform &&
                    l.Route == GameTradeRoute.DirectDigital && l.ImportSource == null && l.Paid > 0).ToArray()).ToArray();
                if (rows.Any(lines => lines.Length != 1)) continue;
                var first = rows[0][0];
                var last = rows[1][0];
                if (first.Sku != last.Sku || first.Price != last.Price || first.Stockout != 0 || last.Stockout != 0 ||
                    first.ConsumerPaymentShortfall != 0 || last.ConsumerPaymentShortfall != 0 ||
                    !double.IsFinite(last.Price) || last.Price <= 0 || last.Price >= long.MaxValue / 100d ||
                    !double.IsFinite(first.Net) || !double.IsFinite(last.Net) || first.Net <= 0 || last.Net <= 0 ||
                    first.Net / first.Paid > last.Price || last.Net / last.Paid > last.Price) continue;
                long price = (long)Math.Round(last.Price * 100);
                long unitNet = (long)Math.Floor(Math.Min(first.Net / first.Paid, last.Net / last.Paid) * 100);
                var scope = new DmAdvisorScope(null, region, game.Platform.ToString(), "games");
                var id = "own-digital/" + game.DesktopId + "/" + region;
                var proof = new DmAdvisor.Evidence(new(id, "own-closed-direct-digital", closed, closed), scope, 1, null, null,
                    [new(.5m, new(first.Paid, first.Paid)), new(.5m, new(last.Paid, last.Paid))], null) { CandidateId = id };
                // Net is after the observed retail tax, channel and delivery charges. The prior development cost
                // is shown as the cost to recover for this case, with cash reserve assessed on future expenses only.
                var plan = new DmAdvisor.Plan(GameMonth, GameRegionAccess(PlayerGamePayee, region, GameMonth) &&
                    CanAdapt(game, PlayerGamePayee, region, GameMonth), 0,
                    Math.Min(first.Paid, last.Paid), cash, reserve, price, unitNet, 0, 0, 0, 0, 0, 0, 0, 0, .75m)
                    { PriorInvestmentCents = game.DevelopmentCost * 100 };
                yield return (new(id, scope, plan), proof);
            }
        }
    }

    private static readonly (HashSet<AiResearchLine> Positive, HashSet<AiResearchLine> Negative,
        ILookup<AiResearchLine, DmSurveyReportView> Evidence) NoRivalResearchSurveyEvidence =
        (new(), new(), Array.Empty<DmSurveyReportView>().ToLookup(_ => default(AiResearchLine)));

    private (HashSet<AiResearchLine> Positive, HashSet<AiResearchLine> Negative,
        ILookup<AiResearchLine, DmSurveyReportView> Evidence) DmAdvisorResearchDirections(AIStudio studio,
        Func<string, AIStudio> findSurveyStudio)
    {
        int closed = DynamicMarket.LastClosedMonth;
        if (closed < 0 || findSurveyStudio != null && (DmSurveyBook == null || DmSurveyBook.Reports.Count == 0))
            return NoRivalResearchSurveyEvidence;
        string company = TechParty(studio);
        string economy = findSurveyStudio == null || company == PlayerTechCompany ? DmAdvisorHome(company) :
            findSurveyStudio(company) is { } surveyStudio ? EconomicRegionCatalog.DefaultEconomy(F02StudioHome(surveyStudio)) : null;
        if (economy == null) return NoRivalResearchSurveyEvidence;
        var positive = new HashSet<AiResearchLine>();
        var negative = new HashSet<AiResearchLine>();
        List<(AiResearchLine Line, DmSurveyReportView Report)> evidence = [];
        foreach (var report in GetDmSurveyReportsFor(company, null, GameMonth).Where(r =>
                     r.ObserveThrough >= closed - 1 && r.ObserveThrough <= closed && r.ObserveFrom >= closed - 1 &&
                     r.Confidence == DmSurveyConfidence.Representative && !r.RespondentsOnly && r.Scope.Audience == null &&
                     r.Scope.Platform == null && r.Scope.Economies.Length == 1 && r.CoveredEconomies.Contains(economy) &&
                     r.Scope.Metric == DmAdvisorAutomation.Metric + "demand"))
        {
            var line = report.Scope.Category switch
            {
                "games" => AiResearchLine.Game, "hardware" => AiResearchLine.Hardware, "software" => AiResearchLine.Software,
                "os" => AiResearchLine.OperatingSystem, "language" => AiResearchLine.Language, _ => (AiResearchLine?)null
            };
            if (line == null) continue;
            if (report.Lower is > .5) { positive.Add(line.Value); evidence.Add((line.Value, report)); }
            if (report.Upper is < .5) { negative.Add(line.Value); evidence.Add((line.Value, report)); }
        }
        var conflicting = positive.Intersect(negative).ToHashSet();
        positive.ExceptWith(conflicting);
        negative.ExceptWith(conflicting);
        return (positive, negative, evidence.Where(e => !conflicting.Contains(e.Line)).ToLookup(x => x.Line, x => x.Report));
    }
}
