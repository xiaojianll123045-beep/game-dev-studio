using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal readonly record struct WorldAnnualGameClassification(GameGenre? Genre, GameTheme? Theme, string AnnualProductId)
{
    internal bool IsAnnual => AnnualProductId != null;
}

public partial class GameManager
{
    private WorldAnnualHistoryState _annualGameSource;
    private Dictionary<(string Studio, string WorkId), WorldAnnualProduct> _annualGamesByWork;

    // Preserve the opening import order: stable OrderBy on the snapshot assigned the legacy serials.
    private static IEnumerable<WorldAnnualProduct> AnnualStudioGames(IEnumerable<WorldAnnualProduct> products) =>
        products.Where(product => product.Kind == WorldAnnualProductKind.Game).OrderBy(product => product.ReleasedOn);

    private WorldAnnualProduct AnnualGameSource(string studio, string workId, string title, int month)
    {
        if (workId == null || month >= 0 || AnnualHistory is not { } history) return null;
        if (!ReferenceEquals(_annualGameSource, history))
        {
            var index = new Dictionary<(string Studio, string WorkId), WorldAnnualProduct>();
            var games = history.Snapshot.Products.ToLookup(product => product.CompanyId, StringComparer.Ordinal);
            foreach (var firm in history.Snapshot.Firms)
            {
                string owner = firm.Active ? new AIStudio { Name = firm.Name,
                    FoundedMonth = AnnualHandoffMonth(history.StartYear, firm.FoundedOn) }.InfluenceStudioId() : null;
                long serial = 0;
                foreach (var product in AnnualStudioGames(games[firm.Id]))
                {
                    // Pre-opening closures use the annual product ID; live studios retain their work ID on later closure.
                    string id = owner == null ? product.Id : owner + "/" + (++serial).ToString(CultureInfo.InvariantCulture);
                    index.Add((firm.Name, id), product);
                }
            }
            _annualGamesByWork = index;
            _annualGameSource = history;
        }
        return _annualGamesByWork.TryGetValue((studio, workId), out var source) && source.Name == title &&
            AnnualHandoffMonth(history.StartYear, source.ReleasedOn) == month ? source : null;
    }

    internal WorldAnnualGameClassification ResolveGameClassification(AIStudio studio, AIStudio.AIGameRelease work) =>
        ClassificationFrom(AnnualGameSource(studio.Name, CompetitorAI.GetRivalWorkId(studio, work), work.Name, work.ReleaseMonth),
            work.Genre, work.Theme);

    internal WorldAnnualGameClassification ResolveGameClassification(string studioName, CompetitorLegacyWork work) =>
        ClassificationFrom(AnnualGameSource(studioName, work.Id, work.Title, work.Month), work.Genre, work.Theme);

    private void AddAnnualGameSales(string studioName, AIStudio studio, string productId, long quantity)
    {
        int index = studio?.Releases.FindIndex(work => ResolveGameClassification(studio, work).AnnualProductId == productId) ?? -1;
        if (index >= 0)
        {
            var work = studio.Releases[index];
            work.Sales = (int)Math.Min(int.MaxValue, work.Sales + quantity);
            studio.Releases[index] = work;
            return;
        }
        var archived = Population.Archive.FirstOrDefault(closure => closure.Name == studioName)?.Works;
        if (archived == null) return;
        int slot = Array.FindIndex(archived, work => ResolveGameClassification(studioName, work).AnnualProductId == productId);
        if (slot >= 0)
            archived[slot] = archived[slot] with { Sales = (int)Math.Min(int.MaxValue, archived[slot].Sales + quantity) };
    }

    private static WorldAnnualGameClassification ClassificationFrom(WorldAnnualProduct source, GameGenre genre, GameTheme theme) =>
        source == null ? new(genre, theme, null) : new(source.Genre, source.Theme, source.Id);
}
