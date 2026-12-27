using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameDevManager
{
    private sealed record MarketSaveRow(int Index, string Name, Platform Platform, int ReleaseMonth, GameSalesAccount Market,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string[] Markets = null);

    private bool _legacyProjectLoadPending;

    private static void RegisterGameSalesSave()
    {
        ModAPI.RegisterSaveHandler("core.gameSales.v1", () => Services.GameDevManager.SaveGameMarkets(),
            json => Services.GameDevManager.RestoreGameMarkets(json));
        ModAPI.RegisterActionHook(ModAPI.GameHook.OnLoadGame, ScheduleLegacyProjectLoad);
        ModAPI.RegisterActionHook(ModAPI.GameHook.BeforeMonthEnd, FlushLegacyBeforeAdvance);
    }

    private string SaveGameMarkets() => JsonSerializer.Serialize(Projects.Select((p, i) =>
        new MarketSaveRow(i, p.Name, p.Platform, p.OriginalReleaseMonth, p.Market, p.IsReleased ? null : p.AtlasMarkets))
        .Where(row => row.Market != null || row.Markets != null));

    private void RestoreGameMarkets(string json)
    {
        foreach (var row in JsonSerializer.Deserialize<MarketSaveRow[]>(json) ?? Array.Empty<MarketSaveRow>())
        {
            if (row == null || (uint)row.Index >= Projects.Count) continue;
            var p = Projects[row.Index];
            if (row.Name != p.Name || row.Platform != p.Platform || row.ReleaseMonth != p.OriginalReleaseMonth) continue;
            if (p.IsReleased && row.Market != null) p.Market = row.Market;
            else if (!p.IsReleased && row.Markets != null) p.AtlasMarkets = AtlasSales.Selection(row.Markets);
        }
    }

    // The stock load hook fires before Projects are populated. Run after the base loader and
    // all per-slot extensions, including the same-snapshot parent and completed index links.
    private static void ScheduleLegacyProjectLoad()
    {
        var dev = Services.GameDevManager;
        dev._legacyProjectLoadPending = true;
        Callable.From(FlushLegacyBeforeAdvance).CallDeferred();
    }

    private static void FlushLegacyBeforeAdvance()
    {
        var dev = Services.GameDevManager;
        if (GodotObject.IsInstanceValid(dev)) dev.FinishLegacyProjectLoad();
    }

    private void FinishLegacyProjectLoad()
    {
        if (!_legacyProjectLoadPending) return;
        _legacyProjectLoadPending = false;
        RebindLegacyProjectTeams();
        foreach (var p in Projects.Concat(CompletedProjects).Distinct())
            if (p.IsReleased && p.MonthsOnMarket > 0 && IsMarketEdition(p)) EnsureLegacyMarket(p, _gm.GameMonth);
    }

    // Called after the project and catalogue rows, before studio totals or any player actions.
    internal void RestoreLegacyProjectLinks(bool migrateCounts)
    {
        // Pre-link saves have a separately deserialized catalogue. Recover only unambiguous
        // identities. A title name alone cannot distinguish different editions or re-releases.
        for (int i = 0; i < CompletedProjects.Count; i++)
        {
            var copy = CompletedProjects[i];
            if (Projects.Contains(copy)) continue;
            var matches = Projects.Where(p => p.IsReleased && p.Name == copy.Name && p.Platform == copy.Platform &&
                p.OriginalReleaseMonth == copy.OriginalReleaseMonth && p.PostRelease == copy.PostRelease &&
                p.Genre == copy.Genre && p.Theme == copy.Theme && p.ReleaseReviewScore == copy.ReleaseReviewScore &&
                !CompletedProjects.Contains(p)).Take(2).ToArray();
            if (matches.Length != 1) continue;
            CompletedProjects[i] = matches[0];
            foreach (var child in Projects.Where(p => p.BaseProject == copy)) child.BaseProject = matches[0];
        }
        foreach (var child in Projects.Where(p => p.PostRelease is not (PostReleaseType.None or PostReleaseType.ConsoleHardware) && p.BaseProject == null))
        {
            // The original writer persisted the source title in the creation log, in the then-active
            // language. Require corroborating project metadata. Same-name matches stay unresolved.
            var candidates = CompletedProjects.Where(source => source != child && source.IsReleased &&
                source.Theme == child.Theme && (child.PostRelease == PostReleaseType.Sequel || source.Genre == child.Genre) &&
                (child.PostRelease == PostReleaseType.Port || source.Platform == child.Platform) &&
                HasLegacySource(child, source.Name)).Take(2).ToArray();
            if (candidates.Length == 1) child.BaseProject = candidates[0];
        }

        if (!migrateCounts) return;
        // Old builds counted a workbench order at creation, and non-market content again at delivery.
        // Only replace a stored total explained exactly by those linked projects. Keep unknown history.
        foreach (var group in Projects.Where(p => p.BaseProject != null).GroupBy(p => p.BaseProject))
        {
            int oldCount = group.Count(p => HasLegacySource(p, group.Key.Name)) + group.Count(p => p.IsReleased && !IsMarketEdition(p));
            if (group.Key.PostReleaseCount == oldCount) group.Key.PostReleaseCount = group.Count(p => p.IsReleased);
        }
    }

    private static bool HasLegacySource(GameProject child, string source)
    {
        if (string.IsNullOrEmpty(source) || child.Name == null) return false;
        int type = (int)child.PostRelease;
        bool Logged(string prefix, string ending) => child.DevLog.Any(line => line != null &&
            line.StartsWith(prefix, StringComparison.Ordinal) && line.EndsWith(ending, StringComparison.Ordinal));
        return child.Name.StartsWith($"《{source}》", StringComparison.Ordinal) && Logged($"[后续内容/{type}]", $" 基于《{source}》立项") ||
            child.Name.StartsWith($"{source} — ", StringComparison.Ordinal) && Logged($"[Post-release/{type}]", $" for {source}");
    }

    private static void EnsureLegacyMarket(GameProject p, int lastMonth)
    {
        if (p.Market != null) return;
        // Old saves stored a unit forecast, a gross forecast and cumulative net. Preserve
        // every historical cash entry. Only historical unit/gross displays are reconstructed.
        double unit = p.PriceModel == PriceModel.Free ? .30 + 2.70 * Math.Clamp(Math.Max(.2, p.AdIntensity), 0, 1) : Math.Max(0, p.OriginalListPrice);
        double gross = Math.Max(0, p.Revenue) / StoreShare(p.Platform);
        var a = new GameSalesAccount { Legacy = true, LastMonth = lastMonth, Gross = gross, UnitValue = unit,
            ReferencePrice = FairPrice(p, p.ReleaseReviewScore), Demand = unit > 0 && p.TotalLifetimeSales > 0 ? p.TotalLifetimeSales / unit : p.Sales };
        p.SetBookedUnits(unit > 0 ? (int)Math.Clamp(Math.Round(gross / unit), 0, int.MaxValue) : 0);
        p.Market = a;
    }
}
