using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class IndustryCampaignData
{
    // Missing in existing slots, including beta careers already founded in 1980.
    public bool MarketGrowthEnabled { get; set; }
}

public partial class GameManager
{
    private static readonly Lazy<IndustryMarketGrowth> GrowthRules = new(() => {
        var rules = JsonSerializer.Deserialize<IndustryMarketGrowth>(Godot.FileAccess.GetFileAsString("res://scripts/industry_market_growth.json"));
        rules.Validate();
        return rules;
    });
    internal static IndustryMarketGrowth ScenarioMarketGrowth { private get; set; }
    private bool UsesMarketGrowth => HasIndustryCampaign && Industry.MarketGrowthEnabled;
    internal IndustryMarketPeriod? MarketPeriodAt(int month)
    {
        if (!UsesMarketGrowth) return null;
        var rules = ScenarioMarketGrowth ?? GrowthRules.Value;
        var opening = rules.At(_calendar.HistoryMonth(0), prehistory: _opening != null);
        var economy = Industry.Economy;
        var prior = economy?.Published?.Next;
        if (prior == null || prior.Closed > month || economy.Founding == null) return opening;
        long openingJobs = economy.Founding.Regions.Sum(region => region.Employed);
        long observedJobs = prior.Regions.Sum(region => region.Employed);
        return opening with { Potential = ObservedMarketPotential(opening.Potential, rules.CeilingScale, openingJobs, observedJobs) };
    }

    // Employment is a spending-capacity proxy, not a second device or audience count.
    // The founding buyer pool is retained when this economy has no comparable census.
    internal static double ObservedMarketPotential(double opening, double ceiling, long openingJobs, long observedJobs) =>
        openingJobs > 0 ? Math.Clamp(opening * observedJobs / openingJobs, Math.Min(1, opening), ceiling) : opening;
    internal double MarketPriceAt(int month) => UsesMarketGrowth ? 1 : StudioAudience.MarketPrice(month);

    private SoftwareRelease ForecastSoftwareMarket(SoftwareProject project, int day)
    {
        int month = _calendar.MonthOf(day);
        var period = MarketPeriodAt(month);
        double payroll = period.HasValue ? SoftwareAvailableStaff().Sum(e => (double)IndustryPayrollCost(e) * SoftwareFreeShare(e.Id)) : 0;
        return SoftwareMarket.Forecast(project.LaunchPreview(day), period.HasValue ? CalendarYearAt(month) : SoftwareYear,
            _fanMgr.TotalFans, period, payroll);
    }

    private SoftwareMarket.MarketDay SoftwareMarketDay(int day) => new(day, _software.Library, _calendar, MarketPeriodAt(_calendar.MonthOf(day)));

    private IndustryHardwareOffer PlayerHardwareOffer(string id, IndustryHardwareBlueprint blueprint, IndustryHardwareQuote quote,
        IndustryHardwareLimits limits, double fatigue, double catalog)
    {
        var offer = HardwareConsumerOffer(id, blueprint, quote, limits, fatigue, catalog);
        IndustryHardwareProduct model = null;
        if (HasIndustryCampaign && offer.RequiresCatalog) {
            model = Hardware.Products.Find(p => RivalHardwareId(p) == id);
            if (model == null && id == "draft") model = new IndustryHardwareProduct {
                Id = Hardware.NextProductId, Blueprint = blueprint, PredecessorId = PreviousHardware(blueprint)?.Id ?? 0
            };
            if (model != null) offer = HardwareCatalogOffer(offer, model, null, HomeRegion);
        }
        if (IndustryHardwareDesign.IsPlatform(blueprint.Form) && !IndustryCommercialEdition(blueprint)) {
            double valueAppeal = model == null ? 0 : BlueOceanAppeal(model, quote, ChannelFlagship(model, _devMgr.ReleasedGameSources()));
            offer = offer with { Value = offer.Value + valueAppeal + (_devMgr.PlayerTrust - 50) / 100d, AnnouncedWait = CompetitorWait(RivalPlayer) };
        }
        return UsesMarketGrowth ? offer with {
            Following = Hardware.Products.Sum(p => (double)p.PlayerUnits) + (_fanMgr?.TotalFans ?? 0)
        } : offer;
    }
}

public partial class CompetitorAI
{
    internal sealed record StudioShelfEntry(AIStudio Owner, long Serial, int Month, GameGenre Genre, float Score);

    private ILookup<GameGenre, StudioShelfEntry> FreezeStudioSalesShelf(int month)
    {
        var shelf = new List<StudioShelfEntry>();
        foreach (var studio in OperatingStudios)
            foreach (var game in studio.Releases)
                if (game.ReleaseMonth <= month && game.ReleaseMonth > month - 12)
                    shelf.Add(new(studio, game.WorkSerial, game.ReleaseMonth, game.Genre, game.Score));
        var legacy = _gm.HasIndustryCampaign ? _gm.LegacyProductionContracts : null;
        foreach (var (owner, game, remaining) in UpcomingReleases)
            if (remaining <= 1 && owner.IsOperating && Studios.Contains(owner) &&
                (_gm.PopulationPublishesGames(owner.Name) || legacy?.Contains(GetRivalWorkId(owner, game)) == true))
                shelf.Add(new(owner, game.WorkSerial, month, game.Genre, game.Score));
        return shelf.ToLookup(entry => entry.Genre);
    }
    internal static double RivalVisibility(double score) => .06 + .0007 * score;
}
