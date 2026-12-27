using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public sealed class ConsoleShipmentHistory
{
    public int FirstGeneration { get; set; }
    public Dictionary<int, int> ReplacementMonths { get; set; } = new();
    public int LastObservedMonth { get; set; } = -1;
    public int ObservationGeneration { get; set; }
    public int ObservationSuccessor { get; set; }
    public double PreviousCurrentUnits { get; set; }
    public double PreviousNextUnits { get; set; }
    public int? ForecastMonth { get; set; }
}

public partial class IndustryCampaignData
{
    public ConsoleShipmentHistory ConsoleShipments { get; set; } = new();
}

public partial class GameProject
{
    internal int ConsoleDesignedGeneration { get; set; }
}

public partial class GameManager
{
    private static bool ConsoleDevice(IndustryDevice form) => form is IndustryDevice.Home or IndustryDevice.Handheld;

    private SortedDictionary<int, double> ConsoleShipmentTotals()
    {
        var totals = new SortedDictionary<int, double>();
        if (!HasIndustryCampaign) return totals;
        void Add(IndustryHardwareBlueprint blueprint, long units)
        {
            if (blueprint == null || !ConsoleDevice(blueprint.Form) || blueprint.Architecture <= 0 || units <= 0) return;
            totals[blueprint.Architecture] = totals.GetValueOrDefault(blueprint.Architecture) + units;
        }
        foreach (var device in Hardware.Products) Add(device.Blueprint, device.ShippedUnits);
        foreach (var firm in MarketRivals.Firms)
            foreach (var (model, receipt) in firm.ShippedModels)
                if (receipt.FirstShipment <= GameMonth)
                    Add(StoredRivalBlueprint(firm, model), receipt.TotalShipped);
        return totals;
    }

    internal static bool ConsoleSuccessorCrossed(double previous, double next) => previous > 0 &&
        next > previous * ProjectReleaseRules.Settings.ConsoleSuccessorShipmentShare;

    private void UpdateConsoleShipmentCycle()
    {
        if (!HasIndustryCampaign) return;
        var current = ConsoleShipmentTotals();
        if (current.Count == 0) return;
        var history = Industry.ConsoleShipments ??= new();
        if (history.FirstGeneration <= 0)
        {
            history.FirstGeneration = current.First().Key;
            _currentConsoleGen = history.FirstGeneration;
            _nextConsoleGen = _currentConsoleGen + 1;
            ConsoleSwitchMonth = 0;
        }
        double oldUnits = current.GetValueOrDefault(_currentConsoleGen);
        int candidate = current.Keys.FirstOrDefault(generation => generation > _currentConsoleGen);
        double nextUnits = current.GetValueOrDefault(candidate);
        var rules = ProjectReleaseRules.Settings;
        if (candidate > 0 && ConsoleSuccessorCrossed(oldUnits, nextUnits) &&
            HardwareRetailInBothMonths(b => ConsoleDevice(b.Form) && b.Architecture == candidate, GameMonth - 2, GameMonth - 1))
        {
            history.ReplacementMonths[_currentConsoleGen] = GameMonth;
            _hasDevKitCurrent = candidate == _nextConsoleGen && _hasDevKitNext;
            _hasDevKitNext = false;
            _currentConsoleGen = candidate;
            _nextConsoleGen = candidate + 1;
            ConsoleSwitchMonth = GameMonth;
            history.ForecastMonth = null;
            _monthsUntilNextConsole = 0;
            _consoleKitCost = ConsoleGenerationKitQuote(_currentConsoleGen);
            ShowReplayNotice(new("comp.console_gen_title", "comp.console_gen_body", Numbers: [_currentConsoleGen, _consoleKitCost]),
                new Color(.2f, .7f, 1f));
        }
        else if (history.ObservationGeneration == _currentConsoleGen && history.ObservationSuccessor == candidate &&
            candidate > 0 && history.LastObservedMonth >= 0 && GameMonth > history.LastObservedMonth)
        {
            double closing = (nextUnits - history.PreviousNextUnits - rules.ConsoleSuccessorShipmentShare *
                (oldUnits - history.PreviousCurrentUnits)) / (GameMonth - history.LastObservedMonth);
            double gap = oldUnits * rules.ConsoleSuccessorShipmentShare - nextUnits;
            history.ForecastMonth = closing > 0 && gap / closing < int.MaxValue - GameMonth - 1
                ? GameMonth + (int)Math.Floor(Math.Max(0, gap) / closing) + 1 : null;
            _monthsUntilNextConsole = history.ForecastMonth is int projected ? projected - GameMonth : 0;
        }
        else history.ForecastMonth = null;
        history.ObservationGeneration = _currentConsoleGen;
        history.ObservationSuccessor = candidate;
        history.PreviousCurrentUnits = oldUnits;
        history.PreviousNextUnits = nextUnits;
        history.LastObservedMonth = GameMonth;
    }

    private bool HardwareRetailInBothMonths(Func<IndustryHardwareBlueprint, bool> matches, int first, int second)
    {
        bool Sold(int month) => month >= 0 && (Hardware.Products.Any(p => matches(p.Blueprint) &&
            p.F13Service.Retail.Any(r => r.Month == month && r.Units > 0)) || MarketRivals.Firms.Any(f =>
            f.Manufacturing is { } book && book.RecentRetail.Any(r => r.Month == month && r.Products.Any(p =>
                (p.Units > 0 || p.CutUnits > 0) &&
                (book.Models.FirstOrDefault(m => m.Id == p.Model)?.Blueprint ?? StoredRivalBlueprint(f, p.Model - 1)) is { } board && matches(board)))));
        return Sold(first) && Sold(second);
    }

    internal bool HasRetailGenerationTurnover => HasIndustryCampaign && Industry.ConsoleShipments.ReplacementMonths.Any(row =>
        row.Value <= GameMonth && ShippedConsumerModels().Any(m => ConsoleDevice(m.Board.Form) &&
            m.Board.Architecture == row.Key && row.Value - m.FirstMonth >= 24));

    private int ConsoleGenerationKitQuote(int generation)
    {
        var rules = ProjectReleaseRules.Settings;
        double units = ConsoleShipmentTotals().GetValueOrDefault(generation);
        return (int)Math.Round(rules.ConsoleKitBaseCost * (1 - rules.ConsoleKitVolumeDiscount * units / (units + rules.ConsoleKitMarketScale)));
    }

    internal bool HasNextConsoleKit => HasPlatformSdk(PlayerTechCompany, ConsoleSdkTarget(next: true));
    internal int NextConsoleGeneration => _nextConsoleGen;
    internal int? ConsoleGenerationForecast => HasIndustryCampaign ? Industry.ConsoleShipments?.ForecastMonth : null;
    internal int CurrentConsoleKitQuote => ConsoleGenerationKitQuote(_currentConsoleGen);
    internal bool BuyCurrentConsoleKit()
    {
        var quote = PreviewPlatformSdk(PlayerTechCompany, ConsoleSdkTarget());
        return quote.HasAccess || TryBuyPlatformSdk(quote);
    }

    internal double ConsoleCatalogueDemand(GameProject project, int month)
    {
        if (project.PlatformTarget != null || project.Platform is not (Platform.Console or Platform.All) || !HasIndustryCampaign ||
            Industry.ConsoleShipments is not { FirstGeneration: > 0 } history) return 1;
        int generation = project.ConsoleDesignedGeneration;
        if (generation <= 0)
            generation = history.ReplacementMonths.Where(s => s.Value > project.OriginalReleaseMonth)
                .OrderBy(s => s.Value).Select(s => s.Key).DefaultIfEmpty(_currentConsoleGen).First();
        if (!history.ReplacementMonths.TryGetValue(generation, out int replacement) || month < replacement) return 1;
        var models = Hardware.Products.Concat(AcquiredHardware).Where(p => ConsoleDevice(p.Blueprint.Form) && p.Blueprint.Architecture == generation)
            .Select(RivalHardwareId).Concat(MarketRivals.Firms.SelectMany(firm => firm.ShippedModels.Keys
                .Where(model => StoredRivalBlueprint(firm, model) is {} board && ConsoleDevice(board.Form) && board.Architecture == generation)
                .Select(model => RivalMarketModelId(firm.Name, model)))).ToHashSet(StringComparer.Ordinal);
        models.UnionWith(models.Select(EngineeringCutId).ToArray());
        double gross = 0, surviving = 0;
        foreach (var area in Empire.Markets.Values) {
            if (area.Books.LastOrDefault() is not {} last) continue;
            foreach (var (id, model) in area.Models) {
                if (!models.Contains(id)) continue;
                gross += model.LifetimeSales;
                surviving += MarketModelAt(model, last.Month, month);
            }
        }
        double retention = gross > 0 ? Math.Clamp(surviving / gross, 0, 1) : 1;
        if (project.Platform == Platform.Console) return retention;
        var regions = OpeningRegionalRules.Regions;
        double combined = regions.Sum(region => EmpireState.Tam(region, CalendarYearAt(month)));
        double console = regions.Sum(region => region.Console * EmpireState.Tam(region, CalendarYearAt(month)));
        return combined > 0 ? 1 - (1 - retention) * console / combined : 1;
    }
}
