using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private void B10ArchiveAcquisitionFinance(Dictionary<string, JsonElement> records)
    {
        // Equity holders were bought out in the tender. Keep their terms as part of the seller's closing book.
        B10ArchiveFinanceBook(Industry.F22EquityApplications, nameof(Industry.F22EquityApplications), records);
        B10ArchiveFinanceBook(Industry.F22EquityResults, nameof(Industry.F22EquityResults), records);
        B10ArchiveFinanceBook(Industry.F22InvestorAgreements, nameof(Industry.F22InvestorAgreements), records);
        B10ArchiveFinanceBook(Industry.F22AngelIntroductions, nameof(Industry.F22AngelIntroductions), records);
        B10ArchiveFinanceBook(Industry.F22CommercialProducts, nameof(Industry.F22CommercialProducts), records);
        records["B10EquityClosed"] = JsonSerializer.SerializeToElement(true);
    }

    private static void B10ArchiveFinanceBook<T>(Dictionary<int, T> book, string key, Dictionary<string, JsonElement> records)
    {
        if (book.Remove(0, out var previous)) records[key] = JsonSerializer.SerializeToElement(previous);
    }

    private static void B10ReadLegacyAcquisitionFinance(IndustryCampaignData state)
    {
        var sale = state.Acquisition?.History?.LastOrDefault();
        if (sale == null) return;
        var records = state.Acquisition.Subsidiaries?.Find(company => company?.Name == sale.Seller)?.CompanyRecords;
        if (records == null || records.ContainsKey("B10EquityClosed")) return;
        if (state.F22EquityApplications?.GetValueOrDefault(0) is { } application && application.SubmittedMonth < sale.Month)
            B10ArchiveFinanceBook(state.F22EquityApplications, nameof(state.F22EquityApplications), records);
        if (state.F22EquityResults?.GetValueOrDefault(0) is { } result && result.Month < sale.Month)
            B10ArchiveFinanceBook(state.F22EquityResults, nameof(state.F22EquityResults), records);
        if (state.F22InvestorAgreements?.GetValueOrDefault(0) is { } terms) {
            var prior = terms.Where(term => term != null && term.SignedMonth < sale.Month).ToArray();
            if (prior.Length != 0) {
                records[nameof(state.F22InvestorAgreements)] = JsonSerializer.SerializeToElement(prior);
                terms.RemoveAll(term => term != null && term.SignedMonth < sale.Month);
            }
        }
        if (state.F22AngelIntroductions?.ContainsKey(0) == true &&
            (state.CompanyFinance?.GetValueOrDefault(0)?.RaisedRounds & 1) != 1)
            B10ArchiveFinanceBook(state.F22AngelIntroductions, nameof(state.F22AngelIntroductions), records);
        records["B10EquityClosed"] = JsonSerializer.SerializeToElement(true);
    }

    private int B10PlayerFinanceStart => Acquisition.History.LastOrDefault()?.Month ?? -1;
}
