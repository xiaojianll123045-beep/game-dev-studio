using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class CompetitorAI
{
    internal sealed record ScheduledRivalGame(string Studio, string Title, GameGenre Genre, GameTheme Theme,
        float Score, int Sales, int Remaining, int EngineSlot = -1, float RoyaltyRate = 0,
        int ModuleMask = 0, IndustryInfluenceCredit Credit = null, long WorkSerial = 0, IndustryStudioDistribution Distribution = null,
        double? ProductionCost = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        SortedDictionary<string, double> SoftwareImplementations = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GameTradeInventory TradeBeforeRelease = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] F04RivalLaunch F04Launch = null,
        F07EngineDeal ExternalEngine = null, int SignedEngineGeneration = 0, string MiddlewareId = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double F19DeliveryCredit = 0,
        int? F05PlannedRelease = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string Franchise = null)
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public RivalGameProduction Production { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public EngineExport B02DesktopBuild { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int CommandReleaseNotBefore { get; init; }
    }

    // A release normally has serial = row + 1. Overlapping productions can ship out of order;
    // only those exceptions need extra identity metadata on the game's existing release rows.
    private sealed record StudioWorkIds(long Last, Dictionary<int, long> Exceptions, AIStrategy Strategy,
        Dictionary<int, IndustryRivalCultureReceipt> CultureReceipts = null, Dictionary<int, IndustryStudioDistribution> Platforms = null, Dictionary<long, StudioTitleSales> Sales = null, int? Fans = null, Dictionary<long, DelistedStudioTitle> Delisted = null);

    private static StudioWorkIds SaveWorkIds(AIStudio studio) => new(Math.Max(studio.LastWorkSerial, studio.Releases.Count),
        studio.Releases.Select((r, i) => (r.WorkSerial, i)).Where(row => row.WorkSerial > 0 && row.WorkSerial != row.i + 1L)
            .ToDictionary(row => row.i, row => row.WorkSerial), studio.Strategy,
        studio.Releases.Select((r, i) => (r.CultureMarketReceipt, i)).Where(row => row.CultureMarketReceipt != null)
            .ToDictionary(row => row.i, row => row.CultureMarketReceipt),
        studio.Releases.Select((r,i) => (r.Distribution,i)).Where(row => row.Distribution != null).ToDictionary(row => row.i,row => row.Distribution),
        studio.Releases.Where(r => r.MarketSales != null).ToDictionary(r => r.WorkSerial, r => r.MarketSales), studio.Fans, studio.DelistedSales);

    private static void RestoreWorkIds(AIStudio studio, JsonElement identities)
    {
        StudioWorkIds saved = null;
        if (identities.ValueKind == JsonValueKind.Object && identities.TryGetProperty(IndustryStudioId(studio), out var item))
        {
            try { saved = item.Deserialize<StudioWorkIds>(); }
            catch (JsonException) { }
        }
        studio.LastWorkSerial = Math.Max(studio.Releases.Count, saved?.Last is > 0 and <= uint.MaxValue ? saved.Last : 0);
        studio.DelistedSales = saved?.Delisted ?? new();
        if (saved?.Fans is >= 0) studio.Fans = saved.Fans.Value;
        if (saved != null && Enum.IsDefined(saved.Strategy)) studio.Strategy = saved.Strategy;
        for (int i = 0; i < studio.Releases.Count; i++)
        {
            var game = studio.Releases[i];
            long serial = saved?.Exceptions?.GetValueOrDefault(i) ?? 0;
            game.WorkSerial = serial > 0 && serial <= studio.LastWorkSerial ? serial : i + 1L;
            game.CultureMarketReceipt = saved?.CultureReceipts?.GetValueOrDefault(i);
            game.MarketSales = saved?.Sales?.GetValueOrDefault(game.WorkSerial);
            game.Distribution = RestoreStudioDistribution(saved?.Platforms?.GetValueOrDefault(i),
                game.Sales - (game.MarketSales?.Account.RegionalReceipts.Sum(row => row.Units) ?? 0), game.MarketSales != null);
            if (game.MarketSales is {} terms) { game.EngineSlot = terms.EngineSlot; game.RoyaltyRate = terms.RoyaltyRate; game.ExternalEngine = terms.ExternalEngine;
                game.SignedEngineGeneration = terms.SignedEngineGeneration; game.MiddlewareId = terms.MiddlewareId; }
            studio.Releases[i] = game;
        }
    }

    internal void EnsureScheduledWorkIds()
    {
        for (int i = 0; i < UpcomingReleases.Count; i++)
        {
            var item = UpcomingReleases[i];
            if (item.game.WorkSerial > 0) continue;
            item.game.WorkSerial = ReserveWorkSerial(item.studio);
            UpcomingReleases[i] = item;
        }
    }

    internal static ScheduledRivalGame CaptureScheduledGame((AIStudio studio, AIStudio.AIGameRelease game, int monthsUntil) item) =>
        new ScheduledRivalGame(item.studio.Name, item.game.Name,
                item.game.Genre, item.game.Theme, item.game.Score, item.game.Sales, item.monthsUntil,
                item.game.EngineSlot, item.game.RoyaltyRate, item.game.ModuleMask, item.game.InfluenceCredit, item.game.WorkSerial, item.game.Distribution, item.game.ProductionCost, item.game.SoftwareImplementations, item.game.TradeBeforeRelease, item.game.F04Launch,
                item.game.ExternalEngine, item.game.SignedEngineGeneration, item.game.MiddlewareId, item.game.F19DeliveryCredit,
                item.monthsUntil == 0 || item.game.Distribution?.F05SupportThrough >= 0 ? item.game.ReleaseMonth : null, item.game.Franchise)
                { Production = item.game.Production, B02DesktopBuild = item.game.B02DesktopBuild,
                    CommandReleaseNotBefore = item.game.CommandReleaseNotBefore };

    private static SortedDictionary<string, double> RestoreSoftwareImplementations(ScheduledRivalGame saved)
    {
        if (saved.SoftwareImplementations == null) return null;
        var implementations = new SortedDictionary<string, double>(StringComparer.Ordinal);
        foreach (var (id, grade) in saved.SoftwareImplementations)
            if (!string.IsNullOrWhiteSpace(id) && grade is > 0 and <= 1)
                implementations.Add(id, grade);
        return implementations;
    }

    internal string SerializePipeline()
    {
        EnsureScheduledWorkIds();
        return JsonSerializer.Serialize(new
        {
            Version = 2, Seed = IndustrySeed, Markets = _industry.Markets,
            WorkIds = Studios.GroupBy(IndustryStudioId).ToDictionary(group => group.Key, group => SaveWorkIds(group.First())),
            Games = UpcomingReleases.Select(CaptureScheduledGame),
            _industry.Releases, _industry.Events, _industry.Culture
        });
    }

    private static IEnumerable<T> ReadHistory<T>(JsonElement data, string key, int limit) where T : class
    {
        if (!data.TryGetProperty(key, out var rows) || rows.ValueKind != JsonValueKind.Array) yield break;
        foreach (var item in rows.EnumerateArray().Skip(Math.Max(0, rows.GetArrayLength() - limit)))
        {
            T row;
            try { row = item.Deserialize<T>(); }
            catch (JsonException) { continue; }
            if (row != null) yield return row;
        }
    }

    internal void RestorePipeline(JsonElement root, int month)
    {
        _gameMonth = month;
        _gm.RestoreTierOneBooks();
        _industrySeed = null;
        UpcomingReleases.Clear();
        root.TryGetProperty("rivalPipeline", out var data);
        JsonElement identities = default;
        if (data.ValueKind == JsonValueKind.Object) data.TryGetProperty("WorkIds", out identities);
        foreach (var studio in Studios) RestoreWorkIds(studio, identities);
        if (data.ValueKind != JsonValueKind.Object)
            _industry.Restore([], [], []);
        else
        {
            _industry.Restore(ReadHistory<IndustryInfluenceRelease>(data, "Releases", IndustryInfluence.ReleaseLimit).Where(r => r.Work?.ReleaseMonth <= month),
                ReadHistory<IndustryInfluenceEvent>(data, "Events", IndustryInfluence.EventLimit).Where(e => e.Month <= month),
                ReadHistory<IndustryInfluenceEvent>(data, "Culture", IndustryInfluence.CultureLimit).Where(e => e.Month <= month),
                data.TryGetProperty("Markets", out var markets) && markets.ValueKind == JsonValueKind.Array
                    ? ReadHistory<IndustryCultureMarket>(data, "Markets", int.MaxValue).Where(m => m.RecognizedMonth <= month) : null);
            if (data.TryGetProperty("Seed", out var seed) && seed.ValueKind == JsonValueKind.Number && seed.TryGetUInt64(out var value))
                _industrySeed = value;
            if (!data.TryGetProperty("Games", out data)) return;
        }
        // Older saves stored the queue itself here, including saves with no blueprint data at all.
        if (data.ValueKind != JsonValueKind.Array) return;
        var owners = Studios.Where(s => s.IsOperating).ToLookup(s => s.Name, StringComparer.Ordinal);
        foreach (var item in data.EnumerateArray())
        {
            ScheduledRivalGame saved;
            try { saved = item.Deserialize<ScheduledRivalGame>(); }
            catch (JsonException) { continue; }
            // Zero months is a completed build that remains in the queue until publication succeeds.
            if (saved == null || string.IsNullOrWhiteSpace(saved.Title) || saved.Remaining < 0 || saved.Remaining > 24 + F05PlatformEconomics.MaximumEngineeringMonths ||
                !Enum.IsDefined(saved.Genre) || !Enum.IsDefined(saved.Theme) || !float.IsFinite(saved.Score) ||
                owners[saved.Studio].FirstOrDefault() is not { } studio) continue;
            var game = new AIStudio.AIGameRelease { Name = saved.Title, Franchise = saved.Franchise, Genre = saved.Genre, Theme = saved.Theme,
                Score = Math.Clamp(saved.Score, 0, 100), Sales = Math.Max(0, saved.Sales), EngineSlot = saved.EngineSlot, ExternalEngine = saved.ExternalEngine,
                SignedEngineGeneration = saved.SignedEngineGeneration, MiddlewareId = saved.MiddlewareId,
                RoyaltyRate = Math.Clamp(saved.RoyaltyRate, 0, 1), ReleaseMonth = saved.Distribution?.F05Launch?.AgreedMonth ?? saved.F05PlannedRelease ?? month + saved.Remaining,
                ModuleMask = saved.ModuleMask & IndustryInfluence.AllModules, Distribution = RestoreStudioDistribution(saved.Distribution, 0),
                ProductionCost = saved.ProductionCost is >= 0 ? saved.ProductionCost : null,
                TradeBeforeRelease = saved.TradeBeforeRelease, B02DesktopBuild = saved.B02DesktopBuild,
                F04Launch = saved.F04Launch,
                SoftwareImplementations = RestoreSoftwareImplementations(saved),
                F19DeliveryCredit = saved.F19DeliveryCredit is >= 0 and < 1 ? saved.F19DeliveryCredit : 0,
                CommandReleaseNotBefore = Math.Max(0, saved.CommandReleaseNotBefore),
                Production = saved.Production is { } production && production.Valid(month) ? production : null,
                WorkSerial = saved.WorkSerial is > 0 and <= uint.MaxValue ? saved.WorkSerial : ReserveWorkSerial(studio) };
            game.ReleaseMonth = Math.Max(game.ReleaseMonth, game.CommandReleaseNotBefore);
            studio.LastWorkSerial = Math.Max(studio.LastWorkSerial, game.WorkSerial);
            if (IndustryInfluence.ValidCredit(saved.Credit, IndustryStudioId(studio), game.ModuleMask, month))
                game.InfluenceCredit = saved.Credit;
            UpcomingReleases.Add((studio, game, saved.Remaining));
        }
    }
}
