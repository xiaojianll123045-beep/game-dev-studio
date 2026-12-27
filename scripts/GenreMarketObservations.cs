using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

internal sealed record GenreMarketObservation(string Genre, int Month, int RecentReleases, int SampledReleases,
    double AverageLaunchUnits, string LeadingTitle, int LeadingReleaseMonth, long LeadingLaunchUnits,
    int LeadingPreviousMonth, long? LeadingPreviousUnits, int LeadingCurrentMonth, long? LeadingCurrentUnits,
    int ComparableTitles, long? PreviousSampleUnits, long? CurrentSampleUnits);

public partial class IndustryCampaignData
{
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal GenreMarketObservation[] GenreObservations { get; set; }
}

public partial class GameManager
{
    private const int GenrePublicationWindow = 6;
    internal const int GenreLaunchSalesWindow = 3;

    internal GenreMarketObservation[] ReadGenreObservations() => Industry.GenreObservations?.ToArray() ?? [];

    private void PublishGenreObservations()
    {
        int month = GameMonth;
        if (Industry.GenreObservations is [var previous, ..] && previous.Month >= month) return;
        int salesMonth = month - GameReleaseDisclosureDelay;
        var releases = ObserveCompetitorGameReleases(month)
            .Where(release => month - release.Available < GenrePublicationWindow)
            .ToDictionary(release => release.WorkId, StringComparer.Ordinal);
        var accounts = ReadGenreSalesAccounts(releases);
        Industry.GenreObservations = releases.Values.GroupBy(release => release.Genre).OrderBy(group => group.Key)
            .Select(group => ObserveGenre(group, accounts, month, salesMonth)).ToArray();
    }

    private Dictionary<string, GameSalesAccount> ReadGenreSalesAccounts(Dictionary<string, CompetitorGameReleaseReport> releases)
    {
        var accounts = new Dictionary<string, GameSalesAccount>(StringComparer.Ordinal);
        void Add(string id, GameSalesAccount account)
        {
            if (id != null && releases.ContainsKey(id) && account is { Legacy: false }) accounts.TryAdd(id, account);
        }
        if (_devMgr != null)
            foreach (var game in _devMgr.ReleasedGameSources())
                if (GameDevManager.UsesFullProduction(game)) Add(game.DesktopId, game.Market);
        if (_competitor != null)
            foreach (var studio in _competitor.Studios)
                foreach (var game in studio.Releases)
                    if (game.MarketSales?.Account != null)
                        Add(CompetitorAI.GetRivalWorkId(studio, game), game.MarketSales.Account);
        foreach (string id in releases.Keys)
            Add(id, Population.StudioSales.GetValueOrDefault(id)?.Terms?.Account);
        return accounts;
    }

    private static GenreMarketObservation ObserveGenre(IGrouping<GameGenre, CompetitorGameReleaseReport> releases,
        Dictionary<string, GameSalesAccount> accounts, int month, int salesMonth)
    {
        var chart = releases.Select(release => (Release: release, Account: accounts.GetValueOrDefault(release.WorkId)))
            .Select(row => (row.Release, row.Account,
                LaunchUnits: GenreLaunchUnits(row.Account, row.Release.MarketMonth, salesMonth)))
            .Where(row => row.LaunchUnits.HasValue)
            .OrderByDescending(row => row.LaunchUnits.Value)
            .ThenBy(row => row.Release.WorkId, StringComparer.Ordinal).ToArray();
        var leader = chart.FirstOrDefault();
        long? latest = GenreMonthlyUnits(leader.Account, salesMonth);
        long? previous = GenreMonthlyUnits(leader.Account, salesMonth - 1);
        bool comparable = latest.HasValue && previous.HasValue;
        var comparisons = chart.Where(row => row.Release.MarketMonth < salesMonth - 1)
            .Select(row => (Previous: GenreMonthlyUnits(row.Account, salesMonth - 1),
                Current: GenreMonthlyUnits(row.Account, salesMonth)))
            .Where(row => row.Previous.HasValue && row.Current.HasValue).ToArray();
        return new(releases.Key.ToString(), month, releases.Count(), chart.Length,
            chart.Length == 0 ? 0 : chart.Average(row => row.LaunchUnits.Value),
            leader.Release?.Title, leader.Release?.ReleaseMonth ?? -1, leader.LaunchUnits ?? 0,
            salesMonth - 1, comparable ? previous : null, salesMonth, comparable ? latest : null,
            comparisons.Length, comparisons.Length == 0 ? null : comparisons.Sum(row => row.Previous.Value),
            comparisons.Length == 0 ? null : comparisons.Sum(row => row.Current.Value));
    }

    internal static long? GenreLaunchUnits(GameSalesAccount account, int launchMonth, int through)
    {
        if (account is not { Legacy: false } || through - launchMonth < GenreLaunchSalesWindow - 1) return null;
        long sum = 0;
        for (int age = 0; age < GenreLaunchSalesWindow; age++)
        {
            if (GenreMonthlyUnits(account, launchMonth + age) is not long units) return null;
            sum += units;
        }
        return sum;
    }

    private static long? GenreMonthlyUnits(GameSalesAccount account, int month)
    {
        if (account?.Receipts.Find(receipt => receipt.Month == month) is not { } main) return null;
        long regional = account.RegionalReceipts.Where(receipt => receipt.Month == month).Sum(receipt => (long)receipt.Units);
        return Math.Max(0, main.Units + regional);
    }
}
