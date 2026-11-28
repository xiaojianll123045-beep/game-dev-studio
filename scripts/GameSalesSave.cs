using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameDevManager
{
    private sealed record MarketSaveRow(int Index, string Name, Platform Platform, int ReleaseMonth, GameSalesAccount Market);

    private bool _legacyMarketsPending;

    private static void RegisterGameSalesSave()
    {
        ModAPI.RegisterSaveHandler("core.gameSales.v1", () => Services.GameDevManager.SaveGameMarkets(),
            json => Services.GameDevManager.RestoreGameMarkets(json));
        ModAPI.RegisterActionHook(ModAPI.GameHook.OnLoadGame, ScheduleLegacyMarkets);
        ModAPI.RegisterActionHook(ModAPI.GameHook.BeforeMonthEnd, FlushLegacyBeforeAdvance);
    }

    private string SaveGameMarkets() => JsonSerializer.Serialize(Projects.Select((p, i) =>
        new MarketSaveRow(i, p.Name, p.Platform, p.OriginalReleaseMonth, p.Market)).Where(row => row.Market != null));

    private void RestoreGameMarkets(string json)
    {
        foreach (var row in JsonSerializer.Deserialize<MarketSaveRow[]>(json) ?? Array.Empty<MarketSaveRow>())
        {
            if (row?.Market == null || (uint)row.Index >= Projects.Count) continue;
            var p = Projects[row.Index];
            if (p.IsReleased && row.Name == p.Name && row.Platform == p.Platform && row.ReleaseMonth == p.OriginalReleaseMonth)
                p.Market = row.Market;
        }
    }

    // The stock load hook fires before Projects are populated. Run after the base loader and
    // all per-slot extensions, including the same-snapshot parent and completed index links.
    private static void ScheduleLegacyMarkets()
    {
        var dev = Services.GameDevManager;
        dev._legacyMarketsPending = true;
        Callable.From(FlushLegacyBeforeAdvance).CallDeferred();
    }

    private static void FlushLegacyBeforeAdvance()
    {
        var dev = Services.GameDevManager;
        if (GodotObject.IsInstanceValid(dev)) dev.RestoreLegacyMarkets();
    }

    private void RestoreLegacyMarkets()
    {
        if (!_legacyMarketsPending) return;
        _legacyMarketsPending = false;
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
            if (matches.Length == 1) CompletedProjects[i] = matches[0];
        }
        foreach (var p in Projects.Concat(CompletedProjects).Distinct())
            if (p.IsReleased && p.MonthsOnMarket > 0 && IsMarketEdition(p)) EnsureLegacyMarket(p, _gm.GameMonth);
    }

    private static void EnsureLegacyMarket(GameProject p, int lastMonth)
    {
        if (p.Market != null) return;
        // Old saves stored a unit forecast, a gross forecast and cumulative net. Preserve
        // every historical cash entry. Only historical unit/gross displays are reconstructed.
        double unit = p.PriceModel == PriceModel.Free ? .3 + 2.7*Math.Max(.2, p.AdIntensity) : Math.Max(0, p.SuggestedPrice);
        double gross = Math.Max(0, p.Revenue) / StoreShare(p.Platform);
        var a = new GameSalesAccount { Legacy = true, LastMonth = lastMonth, Gross = gross, UnitValue = unit,
            ReferencePrice = FairPrice(p, p.ReleaseReviewScore), Demand = unit > 0 && p.TotalLifetimeSales > 0 ? p.TotalLifetimeSales / unit : p.Sales };
        p.SetBookedUnits(unit > 0 ? (int)Math.Clamp(Math.Round(gross / unit), 0, int.MaxValue) : 0);
        p.Market = a;
    }
}
