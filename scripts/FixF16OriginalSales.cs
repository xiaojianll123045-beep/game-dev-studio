using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

internal sealed record ArchivedOriginalSale(string Publisher, long Serial, StudioTitleSales Terms);

public partial class IndustryCampaignData
{
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal Dictionary<string, ArchivedOriginalSale> ArchivedOriginalSales { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, double> OriginalEstateProceeds { get; set; }
}

public partial class GameManager
{
    private OriginalProductOrder ReleasedOriginal(string publisher, long serial) => Industry.OriginalProductOrders?.Find(r =>
        r.Delivered && r.ReleasePublisher == publisher && r.WorkSerial == serial);

    internal bool IsOriginalContractWork(AIStudio publisher, AIStudio.AIGameRelease game) => HasIndustryCampaign &&
        ReleasedOriginal(publisher.Name, game.WorkSerial) != null;

    private bool IsArchivedOriginalWork(string publisher, string workId) => Industry.OriginalProductOrders?.Any(r => r.Delivered &&
        r.ReleasePublisher == publisher && MatchesReleasedOriginalId(r, workId)) == true;

    private static bool MatchesReleasedOriginalId(OriginalProductOrder order, string workId) => order.ReleasedWorkId != null ?
        order.ReleasedWorkId == workId : workId.EndsWith(FormattableString.Invariant($"/{order.WorkSerial}"), StringComparison.Ordinal);

    internal float? OriginalPortSourceScore(OriginalProductOrder order)
    {
        if (order.Agreement != OriginalProductAgreement.LicensedPort || FindOriginalProduct(order.SourceId) is not {} source) return null;
        string publisher = source.ReleasePublisher;
        var studio = RivalStudio(publisher);
        if (studio != null) {
            foreach (var release in studio.Releases)
                if (release.WorkSerial == source.WorkSerial) return release.Score;
        }
        var works = Population.LegacyHistory.GetValueOrDefault(publisher)?.Works ?? Population.Archive.Find(c => c.Name == publisher)?.Works;
        return works?.FirstOrDefault(w => MatchesReleasedOriginalId(source, w.Id))?.Score;
    }

    internal bool OriginalRequiresPortLicense(AIStudio publisher, AIStudio.AIGameRelease game) => HasIndustryCampaign &&
        game.Distribution is { PortMonth: < 0, Until: >= 0 } && ReleasedOriginal(publisher.Name, game.WorkSerial)?.Platform != null;

    internal bool StudioTitleSalesFinished(AIStudio owner, AIStudio.AIGameRelease game) =>
        game.MarketSales.Finished(OriginalRequiresPortLicense(owner, game) ? null : game.Distribution);

    private void PayOriginalShare(AIStudio publisher, string payee, double amount, string source)
    {
        if (amount <= 0 || publisher.Name == payee) return;
        decimal transfer = (decimal)amount;
        if (CreditOriginalRights(payee, (double)transfer, source))
            publisher.PostCash(-(double)transfer, StudioCashKind.Contract, source, exact: -transfer);
    }

    private bool CreditOriginalRights(string payee, double amount, string source, bool operating = true)
    {
        if (payee == RivalPlayer) ReceiveDivisionCash(amount, "publishing_royalty", 0, operating ? 1 : 0);
        else if (Population.LegacyHistory.TryGetValue(payee, out var receipt)) {
            Population.Sectors[receipt.Region].Cash += amount;
            AddRegionalEarnings(payee, amount);
        } else if (Population.Archive.Any(c => c.Name == payee)) CreditOriginalEstate(payee, amount);
        else if (RivalStudio(payee) is {} studio) {
            decimal transfer = (decimal)amount;
            studio.PostCash((double)transfer, operating ? StudioCashKind.Contract : StudioCashKind.Disposal, source, exact: transfer);
            RecordStudioGross(studio, amount, operating: operating);
        } else return false;
        return true;
    }

    private void CreditOriginalEstate(string publisher, double amount)
    {
        if (amount == 0) return;
        var estates = Industry.OriginalEstateProceeds ??= new(StringComparer.Ordinal);
        estates[publisher] = estates.GetValueOrDefault(publisher) + amount;
    }

    private void PreserveArchivedOriginalSales(AIStudio publisher)
    {
        foreach (var game in publisher.Releases) {
            if (game.MarketSales == null || !IsOriginalContractWork(publisher, game) || StudioTitleSalesFinished(publisher, game)) continue;
            var sales = Industry.ArchivedOriginalSales ??= new(StringComparer.Ordinal);
            sales.Add(CompetitorAI.GetRivalWorkId(publisher, game), new(publisher.Name, game.WorkSerial, game.MarketSales));
        }
    }

    private void CloseArchivedOriginalSales()
    {
        if (Industry.ArchivedOriginalSales is not {} sales) return;
        foreach (var (workId, sale) in sales.OrderBy(entry => entry.Key, StringComparer.Ordinal).ToArray()) {
            var publisher = Population.Archive.Find(c => c.Name == sale.Publisher);
            int index = Array.FindIndex(publisher.Works, w => w.Id == workId);
            var owner = CompetitorAI.HistoricalSalesOwner(publisher.Name, publisher.Founded, publisher.Staff, publisher.Works);
            var work = _competitor.AdvanceHistoricalStudioSale(owner, publisher.Works[index], index,
                sale.Serial, sale.Terms, GameMonth, out bool finished);
            publisher.Works[index] = work;
            CreditOriginalEstate(publisher.Name, owner.Money + (double)owner.CashRemainder);
            if (finished) sales.Remove(workId);
        }
    }
}
