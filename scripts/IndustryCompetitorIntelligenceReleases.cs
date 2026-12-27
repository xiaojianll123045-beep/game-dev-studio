using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record CompetitorGameReleaseReport(int CompanyId, string WorkId, string Title, string StudioId,
    string StudioName, int ReleaseMonth, int MarketMonth, int Available, GameGenre Genre, GameTheme? Theme, int Modules)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? OpenWorldAvailable { get; init; }

    internal IndustryInfluenceWork ObservedDesign() => Theme is {} theme && Modules != 0
        ? new(WorkId, Title, StudioId, StudioName, Genre, theme, ReleaseMonth, Modules) : null;
}

public sealed partial class IndustryCompetitorIntelligence
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, CompetitorGameReleaseReport> GameReleases { get; set; }

    partial void ValidateGameReleases(int month)
    {
        if (GameReleases == null) return; // Saves before the release register.
        foreach (var (id, report) in GameReleases)
            if (report == null || id != report.WorkId || !ValidRelease(report) ||
                report.MarketMonth > month || report.Available <= report.MarketMonth ||
                report.Theme == null && report.Modules != 0 ||
                report.OpenWorldAvailable is int openWorld && (openWorld < report.Available ||
                    (report.Modules & DesignBlueprint.LargeMaps) == 0))
                throw new JsonException("Invalid public game release report");
    }

    private static bool ValidRelease(CompetitorGameReleaseReport report) => report.CompanyId >= 0 &&
        !string.IsNullOrWhiteSpace(report.WorkId) && !string.IsNullOrWhiteSpace(report.Title) &&
        !string.IsNullOrWhiteSpace(report.StudioId) && report.StudioName != null &&
        (report.CompanyId == 0) == (report.StudioId == IndustryInfluence.PlayerStudioId) &&
        Enum.IsDefined(report.Genre) && (report.Theme == null || Enum.IsDefined(report.Theme.Value)) &&
        report.MarketMonth >= report.ReleaseMonth && (report.Modules & ~IndustryInfluence.AllModules) == 0;

    internal void RecordGameRelease(CompetitorGameReleaseReport evidence, int seed, CompetitorIntelRules rules)
    {
        if (!ValidRelease(evidence) || evidence.MarketMonth > int.MaxValue - rules.GameReleaseDelay ||
            GameReleases?.ContainsKey(evidence.WorkId) == true) return;
        // Classification belongs to the public report. Reloading or changing observers cannot reroll it.
        int workKey = 0;
        foreach (char c in evidence.WorkId) workKey = unchecked(workKey * 31 + c);
        bool classified = evidence.Theme.HasValue && Draw(seed, workKey, evidence.CompanyId, evidence.MarketMonth, 8) < rules.GameThemeAccuracy;
        (GameReleases ??= new(StringComparer.Ordinal)).Add(evidence.WorkId, evidence with {
            Available = evidence.MarketMonth + rules.GameReleaseDelay,
            Theme = classified ? evidence.Theme : null,
            Modules = classified ? evidence.Modules : 0,
            OpenWorldAvailable = null
        });
    }

    internal void RecordOpenWorldGameSale(int issuer, string workId, int releaseMonth, int marketMonth, int saleMonth,
        CompetitorIntelRules rules)
    {
        if (GameReleases?.GetValueOrDefault(workId) is not { Theme: not null, OpenWorldAvailable: null } report ||
            report.CompanyId != issuer || report.ReleaseMonth != releaseMonth || report.MarketMonth != marketMonth ||
            (report.Modules & DesignBlueprint.LargeMaps) == 0 ||
            saleMonth < report.MarketMonth || saleMonth > int.MaxValue - rules.GameReleaseDelay) return;
        GameReleases[workId] = report with { OpenWorldAvailable = Math.Max(report.Available, saleMonth + rules.GameReleaseDelay) };
    }

    internal IEnumerable<CompetitorGameReleaseReport> ObserveGameReleases(int month, int? issuer = null) =>
        GameReleases == null ? [] : GameReleases.Values.Where(report => report.Available <= month &&
            (!issuer.HasValue || report.CompanyId == issuer.Value)).Select(report => VisibleGameRelease(report, month));

    internal IEnumerable<CompetitorGameReleaseReport> ObserveRecentGameReleases(GameGenre genre, int month) =>
        GameReleases == null ? [] : GameReleases.Values.Where(report => report.Available <= month && report.CompanyId != 0 &&
            report.Genre == genre && month - report.MarketMonth is >= 0 and <= 12).Select(report => VisibleGameRelease(report, month));

    private static CompetitorGameReleaseReport VisibleGameRelease(CompetitorGameReleaseReport report, int month) =>
        report.OpenWorldAvailable > month ? report with { OpenWorldAvailable = null } : report;
}

public partial class GameManager
{
    internal IEnumerable<CompetitorGameReleaseReport> ObserveCompetitorGameReleases(int month, int? issuer = null)
    {
        int cutoff = Math.Min(GameMonth, month);
        // The legacy scenario has no financial intelligence close. Rebuild the same release
        // register from saved market evidence as its calendar advances, including after load.
        if (!HasIndustryCampaign && _devMgr != null && Intel.Month < GameMonth) {
            CollectCompetitorGameReleases(IntelConfig.Value);
            Intel.Month = GameMonth;
        }
        return Intel.ObserveGameReleases(cutoff, issuer);
    }

    internal int GameReleaseDisclosureDelay => IntelConfig.Value.GameReleaseDelay;

    private void CollectCompetitorGameReleases(CompetitorIntelRules rules)
    {
        int seed = IntelSeed;
        foreach (var project in _devMgr.ReleasedGameSources()) {
            string id = project.DesktopId;
            if (string.IsNullOrWhiteSpace(id)) continue;
            var existing = Intel.GameReleases?.GetValueOrDefault(id);
            bool mayConfirmOpenWorld = MayConfirmOpenWorld(existing) &&
                GameDevManager.UsesFullProduction(project) && BlackSwanManager.IsOpenWorld(project);
            if (existing != null && !mayConfirmOpenWorld) continue;

            var archive = Industry.Archive.Games.GetValueOrDefault(id);
            var archivedReceipt = archive != null && archive.Month == project.OriginalReleaseMonth &&
                archive.Name == project.Name && archive.Genre == project.Genre ? archive.Receipt : null;
            int? market = FirstBookedRelease(project.Market) ?? archivedReceipt?.Month;
            if (market is not int month || month > GameMonth) continue;
            if (existing == null)
                Intel.RecordGameRelease(new(0, id, project.Name, IndustryInfluence.PlayerStudioId, Founder?.CompanyName ?? "",
                    project.OriginalReleaseMonth, month, 0, project.Genre, project.Theme,
                    (project.Blueprint?.ModuleMask ?? 0) & IndustryInfluence.AllModules), seed, rules);
            if (mayConfirmOpenWorld && (archivedReceipt is { Units: > 0 } ? archivedReceipt.Month :
                FirstBookedGameSale(project.Market, GameMonth)) is int saleMonth && saleMonth <= GameMonth)
                Intel.RecordOpenWorldGameSale(0, id, project.OriginalReleaseMonth, month, saleMonth, rules);
        }
        _competitor?.CollectRivalGameReleaseEvidence(Intel, seed, GameMonth, rules);
    }

    internal static bool MayConfirmOpenWorld(CompetitorGameReleaseReport report) =>
        report == null || (!report.OpenWorldAvailable.HasValue && (report.Modules & DesignBlueprint.LargeMaps) != 0);

    internal static int? FirstBookedGameSale(GameSalesAccount account, int close) => account is { Legacy: false }
        ? account.Receipts.FirstOrDefault(receipt => receipt.Units > 0 && receipt.Month <= close)?.Month : null;

    internal static int? FirstBookedRelease(GameSalesAccount account) => account is { Legacy: false, Receipts: [{ Age: 0 } first, ..] }
        ? first.Month : null;
}

public partial class CompetitorAI
{
    internal void CollectRivalGameReleaseEvidence(IndustryCompetitorIntelligence intel, int seed, int close, CompetitorIntelRules rules)
    {
        foreach (var studio in Studios) {
            int companyId = _gm.CompetitorCompanyId(studio.Name);
            if (companyId <= 0) continue;
            foreach (var game in studio.Releases) {
                var terms = game.MarketSales;
                if (terms is not { AwaitingMarketOpen: false } || GameManager.FirstBookedRelease(terms.Account) is not int market || market > close)
                    continue;
                string id = GetRivalWorkId(studio, game);
                if (id == null) continue;
                var existing = intel.GameReleases?.GetValueOrDefault(id);
                if (existing == null)
                    intel.RecordGameRelease(new(companyId, id, game.Name, IndustryStudioId(studio), studio.Name,
                        game.ReleaseMonth, market, 0, game.Genre, game.Theme, terms.Modules & IndustryInfluence.AllModules), seed, rules);
                if (terms.OpenWorld && GameManager.MayConfirmOpenWorld(existing) &&
                    GameManager.FirstBookedGameSale(terms.Account, close) is int saleMonth)
                    intel.RecordOpenWorldGameSale(companyId, id, game.ReleaseMonth, market, saleMonth, rules);
            }
        }
    }
}
