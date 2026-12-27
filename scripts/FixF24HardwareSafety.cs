using System;
using System.Collections.Generic;
using System.Linq;

public sealed record F24SafetyAssessment(string Region, int FiledMonth, int ReadyMonth, decimal Cost, int StandardYear);
public sealed record F24SafetyQuote(string Region, IndustryDevice Category, bool Available, string Reason,
    decimal Fee, int ReadyMonth, bool Approved, bool Reused);

public partial class GameManager
{
    public F24SafetyQuote PreviewHardwareSafety(int productId, string region)
    {
        var product = HasIndustryCampaign ? Hardware.Products.Find(p => p.Id == productId && !p.Retired) : null;
        return product == null ? new(region, default, false, Loc.Tr("world_economy.pressure.Invalid"), 0, GameMonth, false, false)
            : QuoteHardwareSafety(PlayerTechCompany, product, region, Hardware.Products);
    }

    public bool TryFileHardwareSafety(int productId, string region)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || Hardware.Products.Find(p => p.Id == productId && !p.Retired) is not { } product) return false;
        return FileHardwareSafety(PlayerTechCompany, product, region, Hardware.Products);
    }

    private static FixF24Regulation.SafetyMarket HardwareSafetyRules(string region)
    {
        if (!EconomicRegionCatalog.IsActive(region)) return null;
        var markets = FixF24Regulation.Rules.SafetyMarkets;
        return markets.TryGetValue(region, out var market) ? market :
            markets.GetValueOrDefault(EconomicRegionCatalog.LegacyId(region));
    }

    private F24SafetyQuote QuoteHardwareSafety(string owner, IndustryHardwareProduct product, string region,
        IReadOnlyList<IndustryHardwareProduct> models)
    {
        IndustryDevice category = product.Blueprint.Form;
        if (HardwareSafetyRules(region) is not { } market)
            return new(region, category, false, Loc.Tr("world_economy.pressure.Invalid"), 0, GameMonth, false, false);
        if (IndustryYear < market.From || !FixF24Regulation.Rules.SafetyCategories.TryGetValue(category.ToString(), out var rule))
            return new(region, category, true, "", 0, GameMonth, true, false);
        if (product.F24Safety?.Find(a => a.Region == region && a.StandardYear == market.From) is { } assessment)
            return new(region, category, false, assessment.ReadyMonth <= GameMonth ? "" : Loc.Tr("fix.f24.safety.pending"),
                0, assessment.ReadyMonth, assessment.ReadyMonth <= GameMonth, false);
        if (LegacyHardwareSafety(owner, product, region, market.From))
            return new(region, category, true, "", 0, GameMonth, true, false);
        bool reuse = product.Blueprint.Slim && models.Any(p => p.Id == product.PredecessorId &&
            p.Blueprint.Form == category && p.Blueprint.SameCore(product.Blueprint) &&
            (p.F24Safety?.Any(a => a.Region == region && a.StandardYear == market.From && a.ReadyMonth <= GameMonth) == true ||
                LegacyHardwareSafety(owner, p, region, market.From)));
        decimal fee = decimal.Ceiling(rule.Cost * market.CostScale * (reuse ? FixF24Regulation.Rules.SafetyReuseCostFactor : 1));
        int ready = GameMonth + Math.Max(1, rule.Months + market.ReviewMonths - (reuse ? 1 : 0));
        bool funded = F24AvailableCash(owner, fee) >= fee;
        return new(region, category, funded, funded ? "" : Loc.Tr("fix.f24.unfunded"), fee, ready, false, reuse);
    }

    private bool LegacyHardwareSafety(string owner, IndustryHardwareProduct product, string region, int standardYear)
    {
        if (product.F24Safety != null || product.ShippedUnits <= 0 || product.FirstSale == null ||
            CalendarYearAt(product.FirstSale.Month) < standardYear) return false;
        string home = PlayerPressureId(owner) ? HomeRegion : StudioOfficeRegion(PressureStudio(owner)) ?? HomeRegion;
        if (region == home) return true;
        return PlayerPressureId(owner) && HardwareDevelopment.HardwareSystemSales.Any(s => s.HardwareId == RivalHardwareId(product) &&
            s.Region == region && CalendarYearAt(s.Month) >= standardYear);
    }

    private bool FileHardwareSafety(string owner, IndustryHardwareProduct product, string region, IReadOnlyList<IndustryHardwareProduct> models)
    {
        var quote = QuoteHardwareSafety(owner, product, region, models);
        if (!quote.Available || quote.Approved || HardwareSafetyRules(region) is not { } market ||
            !PayF24CorporateCost(owner, quote.Fee, "hardware_safety")) return false;
        bool oldModel = product.F24Safety == null && product.ShippedUnits > 0;
        if (oldModel) {
            var grandfathered = new List<F24SafetyAssessment>();
            foreach (string priorRegion in EconomicRegionCatalog.ActiveIds)
                if (HardwareSafetyRules(priorRegion) is { } priorMarket && LegacyHardwareSafety(owner, product, priorRegion, priorMarket.From))
                    grandfathered.Add(new(priorRegion, GameMonth, GameMonth, 0, priorMarket.From));
            product.F24Safety = grandfathered;
        }
        product.F24Safety ??= new();
        product.F24Safety.Add(new(region, GameMonth, quote.ReadyMonth, quote.Fee, market.From));
        return true;
    }

    private bool HardwareSafetyMarketOpen(IndustryHardwareProduct product, string region, IndustryRivalFirm firm = null)
    {
        if (product == null) return true;
        string owner = firm == null ? PlayerTechCompany : firm.Name;
        IReadOnlyList<IndustryHardwareProduct> models = firm == null ? Hardware.Products : firm.Manufacturing.Models;
        var quote = QuoteHardwareSafety(owner, product, region, models);
        if (quote.Approved) return true;
        if (quote.Available && (firm != null || Industry.F24AutoHardwareSafety)) FileHardwareSafety(owner, product, region, models);
        return false;
    }

    public bool SetAutomaticHardwareSafety(bool enabled)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly) return false;
        Industry.F24AutoHardwareSafety = enabled;
        return true;
    }

    private decimal F24AvailableCash(string owner, decimal cap) => PlayerPressureId(owner) ? _res.AvailableForBank(cap) :
        Math.Min(cap, Math.Max(0, PressureStudio(owner)?.Wallet.Available ?? 0));
}

public partial class IndustryCampaignData
{
    public bool F24AutoHardwareSafety { get; set; } = true;
}
