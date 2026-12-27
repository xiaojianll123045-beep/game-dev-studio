using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed record AdvisorGenreAccount(GameGenre Genre, int Titles, int UnrecoveredTitles,
        double Investment, double NetReceipts)
    {
        internal double Profit => NetReceipts - Investment;
        // Notification filters only. Neither producers nor lenders consume this view.
        internal bool ShowsRisk => Titles >= 2 && UnrecoveredTitles > Titles / 2 && Profit < 0;
        internal bool WarrantsAlert(double marketInvestment) => ShowsRisk &&
            -Profit >= .10 * Investment && -Profit >= .01 * marketInvestment;
    }

    // Player advisor only. Read the last completed close and return category totals, never individual firm accounts.
    private AdvisorGenreAccount[] ReadAdvisorMarketAccounts(int month)
    {
        if (!HasIndustryCampaign || Kernel.Month != month || GameMonth != month ||
            Kernel.InFlight.HasValue || Kernel.Interrupted || month < 6) return [];

        var names = new HashSet<string>(StringComparer.Ordinal);
        var books = new HashSet<GameSalesAccount>(ReferenceEqualityComparer.Instance);
        var totals = new Dictionary<GameGenre, AdvisorGenreAccount>();
        var registered = Industry.Intelligence?.GameReleases;

        void Add(string id, GameGenre genre, GameSalesAccount book, double investment, double netReceipts)
        {
            if (!Enum.IsDefined(genre) || FirstBookedRelease(book) is not int first || first < 0 ||
                first > month - 6 || book.LastMonth > month || book.Receipts[^1].Month > month ||
                (book.RegionalReceipts.LastOrDefault()?.Month ?? -1) > month ||
                !double.IsFinite(investment) || investment <= 0 || !double.IsFinite(netReceipts) || netReceipts < 0 ||
                string.IsNullOrWhiteSpace(id) || names.Contains(id) || !books.Add(book)) return;
            names.Add(id);
            var total = totals.GetValueOrDefault(genre) ?? new(genre, 0, 0, 0, 0);
            totals[genre] = new(genre, total.Titles + 1, total.UnrecoveredTitles + (netReceipts < investment ? 1 : 0),
                total.Investment + investment, total.NetReceipts + netReceipts);
        }

        if (_competitor != null)
            foreach (var studio in _competitor.Studios)
            {
                foreach (var game in studio.Releases)
                    if (game.ReleaseMonth <= month && game.MarketSales is { AwaitingMarketOpen: false } sales)
                        Add(CompetitorAI.GetRivalWorkId(studio, game), game.Genre, sales.Account,
                            game.ProductionCost ?? sales.DevelopmentCost, sales.Paid);
                foreach (var (serial, game) in studio.DelistedSales)
                {
                    string id = CompetitorAI.GetRivalWorkId(studio, new AIStudio.AIGameRelease { WorkSerial = serial });
                    if (id != null && registered?.GetValueOrDefault(id) is { } release &&
                        game.Month <= month && game.Sales is { AwaitingMarketOpen: false } delistedSales)
                        Add(id, release.Genre, delistedSales.Account, game.ProductionCost ?? delistedSales.DevelopmentCost, delistedSales.Paid);
                }
            }

        // Prefer a surviving ledger above when a studio and its historical sales entry refer to the same work.
        if (Population.StudioSales.Count > 0)
        {
            var historicalGenres = new Dictionary<string, GameGenre>(StringComparer.Ordinal);
            foreach (var company in Population.LegacyHistory.Values)
                foreach (var work in company.Works)
                    historicalGenres.TryAdd(work.Id, work.Genre);
            foreach (var (id, game) in Population.StudioSales)
                if (!names.Contains(id) && game.Terms is { AwaitingMarketOpen: false } sales)
                {
                    if (registered?.GetValueOrDefault(id) is { } release)
                        Add(id, release.Genre, sales.Account, sales.DevelopmentCost, sales.Paid);
                    else if (historicalGenres.TryGetValue(id, out var genre))
                        Add(id, genre, sales.Account, sales.DevelopmentCost, sales.Paid);
                }
        }

        if (_devMgr != null)
            foreach (var game in _devMgr.ReleasedGameSources())
                if (game.OriginalReleaseMonth <= month && game.Market?.Posted is { EarlierHistory: false })
                    Add(game.DesktopId, game.Genre, game.Market, game.DevelopmentCost, game.Revenue);

        foreach (var firm in OfficeLedger?.Firms.Values.AsEnumerable() ?? [])
            foreach (var game in firm.Projects?.Values.AsEnumerable() ?? [])
                if (game.Released is int released && released <= month && game.Market is { Legacy: false } ledger)
                    // The office wallet receives these net amounts as whole currency units at each sale.
                    Add(game.MarketId, game.Plan.Genre, ledger, game.Cost,
                        ledger.Receipts.Where(receipt => receipt.Month <= month).Sum(receipt => Math.Truncate(receipt.Net)));

        return totals.Values.Where(row => double.IsFinite(row.Investment) && double.IsFinite(row.NetReceipts))
            .OrderBy(row => row.Genre).ToArray();
    }
}
