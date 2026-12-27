using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public partial class IndustryCampaignData
{
    public List<F24PressureRevenue> PressureRevenue { get; set; } = new();
    public List<F24BundleExposure> F24BundleExposure { get; set; } = new();
    public List<F24ChipDelivery> F24ChipDeliveries { get; set; } = new();
}

public sealed record F24ChipDelivery(int Month, PressureMarketKey Market, string Owner, int Delivered);
public sealed record F24PressureRevenue(int Month, string Company, PressureMarketKey Market, decimal Gross);
public sealed record F24BundleExposure(int Month, PressureMarketKey Market, string Buyer, long Units, double BundledUnits,
    string Owner = "player", string Product = null, string Hardware = null);

public partial class GameManager
{
    private readonly record struct WizardPressureStudioKey(string Id);

    private AIStudio PressureStudio(string id) => GameWizardPreview is { } preview
        ? preview.Get(new WizardPressureStudioKey(id), () => ReadPressureStudio(id)) : ReadPressureStudio(id);

    private AIStudio ReadPressureStudio(string id)
    {
        if (_competitor == null) return null;
        if (!TechReferencePath && id != null && HasIndustryCampaign)
        {
            var register = Industry.CompanyRegister;
            var studios = _competitor.Studios;
            // Preserve the original lazy registration path while names are still being admitted.
            if (KernelPhase == IndustryKernelPhase.Rivals || ReferenceEquals(_registeredCompanies, register) &&
                studios.Count == _registeredCompanyCount && (studios.Count == 0 || ReferenceEquals(studios[^1], _lastRegisteredCompany)))
                return FindLivePressureStudio(id, register);
        }
        return ScanPressureStudio(id);
    }

    private AIStudio ScanPressureStudio(string id) => _competitor.OperatingStudios.FirstOrDefault(studio =>
        id == CompetitorAI.IndustryStudioId(studio) || id == RivalTechCompany(studio.Name) || id == MarketOwner(studio.Name) || id == studio.Name);

    private static bool PlayerPressureId(string id) => id is PlayerTechCompany or "0" or RivalPlayer;
    private string PressureLegalId(string id) => PlayerPressureId(id) ? "0" : PressureStudio(id) is { } studio ? MarketOwner(studio.Name) : id;

    private string PressureRecipient(string id, PressureProductKind kind) => id == null ? null : PressureProductOwner(id, kind);

    private string PressureProductOwner(string legalId, PressureProductKind kind)
    {
        if (PlayerPressureId(legalId)) return PlayerTechCompany;
        return PressureStudio(legalId) is not { } studio ? legalId : kind == PressureProductKind.Hardware
            ? RivalTechCompany(studio.Name) : CompetitorAI.IndustryStudioId(studio);
    }

    private void BookPressureRevenue(string owner, PressureMarketKey market, double amount)
    {
        if (!HasIndustryCampaign || !double.IsFinite(amount) || amount <= 0 || amount >= (double)decimal.MaxValue) return;
        owner = PressureLegalId(owner);
        int index = Industry.PressureRevenue.FindIndex(r => r.Month == GameMonth && r.Company == owner && r.Market == market);
        if (index < 0) Industry.PressureRevenue.Add(new(GameMonth, owner, market, (decimal)amount));
        else {
            var previous = Industry.PressureRevenue[index];
            Industry.PressureRevenue[index] = previous with { Gross = previous.Gross + (decimal)amount };
        }
    }

    private void RecordF24OsExposure(string product, string owner, PressureMarketKey market, string buyer, long units, int coverage, string hardware = null)
    {
        if (!HasIndustryCampaign || market == null || units <= 0) return;
        if (PlayerPressureId(buyer)) buyer = PlayerTechCompany;
        else if (PressureStudio(buyer) is { } studio) buyer = CompetitorAI.IndustryStudioId(studio);
        Industry.F24BundleExposure.Add(new(GameMonth, market, buyer, units, units * (coverage / 100d), owner, product, hardware));
    }

    private IEnumerable<PressureMarketSnapshot> CurrentPressureMarkets()
    {
        var rows = new List<PressureMarketSnapshot>();
        foreach (var row in LifecyclePressureMarkets(GameMonth)) {
            var kind = row.Market.ProductClass == "system" ? PressureProductKind.System : PressureProductKind.Language;
            rows.Add(row with { OwnerId = PressureProductOwner(row.OwnerId, kind) });
        }
        var devices = HardwareDevelopment.HardwareSystemSales.Where(s => s.Month == GameMonth && s.Units > 0)
            .GroupBy(s => new PressureMarketKey(s.Region, MarketForm(s.Form).ToString(), "hardware"));
        foreach (var market in devices) {
            double total = market.Sum(s => (double)s.Units);
            foreach (var company in market.Where(s => s.HardwareOwner != null).GroupBy(s => s.HardwareOwner))
                rows.Add(new(company.Key, market.Key, company.Sum(s => (double)s.Units) / total, 0));
        }
        foreach (var market in Industry.F24ChipDeliveries.Where(r => r.Month == GameMonth && r.Delivered > 0).GroupBy(r => r.Market)) {
            double total = market.Sum(r => (double)r.Delivered);
            foreach (var supplier in market.GroupBy(r => r.Owner))
                rows.Add(new(supplier.Key, market.Key, supplier.Sum(r => (double)r.Delivered) / total, 0));
        }
        foreach (var market in _competitor.OperatingStudios.Where(s => s.IsOperating && s.License != null)
                     .GroupBy(s => StudioOfficeRegion(s) ?? HomeRegion)) {
            int total = _competitor.OperatingStudios.Count(s => s.IsOperating && (StudioOfficeRegion(s) ?? HomeRegion) == market.Key);
            if (total > 0) rows.Add(new(PlayerTechCompany, new(market.Key, MarketDeviceForm.Computer.ToString(), "engine"), market.Count() / (double)total, 0));
        }
        // A competitor's booked activity establishes a real market observation for an owner who has exited.
        var observed = rows.Select(row => row.Market).ToHashSet();
        var present = rows.Select(row => (row.OwnerId, row.Market)).ToHashSet();
        foreach (var pending in Pressure.Cases.Where(item => item.ReviewUntil == null && observed.Contains(item.Market)))
            if (present.Add((pending.OwnerId, pending.Market))) rows.Add(new(pending.OwnerId, pending.Market, 0, 0));
        foreach (var row in rows.GroupBy(r => (r.OwnerId, r.Market)).Select(g => g.OrderByDescending(r => r.Share).First())) {
            string owner = PressureLegalId(row.OwnerId);
            decimal revenue = Industry.PressureRevenue.Where(r => r.Month == GameMonth && r.Company == owner && r.Market == row.Market).Sum(r => r.Gross);
            var exposure = row.Market.ProductClass == "system"
                ? Industry.F24BundleExposure.Where(e => e.Market == row.Market && PressureLegalId(e.Owner ?? PlayerTechCompany) == owner &&
                    e.Month > GameMonth - FixF24Regulation.Rules.CleanMonths).ToArray() : Array.Empty<F24BundleExposure>();
            double baseUnits = exposure.Sum(e => (double)e.Units);
            double coverage = baseUnits > 0 ? exposure.Sum(e => e.BundledUnits) / baseUnits : 0;
            yield return B09BundleAttribution(row with { MonthlyRevenue = revenue, RestrictiveBundleCoverage = coverage,
                AffectedBuyers = exposure.Where(e => e.BundledUnits > 0).Select(e => e.Buyer).Distinct().ToArray(),
                BundleProducts = exposure.Where(e => e.BundledUnits > 0 && e.Product != null).Select(e => e.Product).Distinct().ToArray() }, exposure, baseUnits);
        }
    }

    private PressureCompany[] CareerPressureCompanies(PressureMarketKey market) => _competitor.OperatingStudios
        .Select(s => new PressureCompany(PressureProductOwner(MarketOwner(s.Name),
            market?.ProductClass is "hardware" or "chip" ? PressureProductKind.Hardware : PressureProductKind.System), false))
        .Where(c => c.Id != null).Append(new(PlayerTechCompany, true)).DistinctBy(c => c.Id).ToArray();

    private bool ApplyCareerPressureRemedy(PressureOrder order)
    {
        // The case owns the order. Access, terms and fee effects are read using the same market key.
        return order.Market != null;
    }

    private void CloseCareerRegulation()
    {
        if (!HasIndustryCampaign || _competitor == null || Industry.F24RegulationMonth >= GameMonth) return;
        NormalizeLegacyPressure();
        Industry.PressureRevenue.RemoveAll(row => row.Month < GameMonth);
        Industry.F24BundleExposure.RemoveAll(row => row.Hardware == null && row.Month <= GameMonth - FixF24Regulation.Rules.CleanMonths);
        Industry.F24ChipDeliveries.RemoveAll(row => row.Month < GameMonth);
        CloseF24LicenseGuarantees();
        var markets = CurrentPressureMarkets().ToArray();
        var actors = CareerPressureCompanies(null).Concat(CareerPressureCompanies(new("", "", "hardware")))
            .DistinctBy(c => c.Id).ToArray();
        ReviewPlatformPressure(markets, actors, ApplyCareerPressureRemedy);
        PlanF24PressureInvitations();
        RunCareerPressureDecisions(markets);
        CloseCareerLegalClaims();
        Industry.F24RegulationMonth = GameMonth;
    }

    private void NormalizeLegacyPressure()
    {
        if (Industry.Pressure == null) Industry.Pressure = new();
        Industry.F24Announcements ??= new();
        Industry.F24LegalClaims ??= new();
        Industry.F24LicenseAccounts ??= new();
        Industry.F24RegionalPreloads ??= new();
        Industry.F24OsOemSales ??= new();
        Industry.F24ChipDeliveries ??= new();
        Industry.F24CooperationInvitations ??= new();
        if (Industry.PressureRevenue == null) Industry.PressureRevenue = new();
        if (Industry.F24BundleExposure == null) Industry.F24BundleExposure = new();
        if (Industry.UnifiedPressureAntitrust) return;
        // Share-only orders have no related-market findings to transfer to a new case.
        Empire.AntitrustDeadline = -1;
        MarketRivals.PendingReview = null;
        MarketRivals.Complainant = "";
        MarketRivals.Coalition.Clear();
        EnableUnifiedPressureAntitrust();
    }

    internal void BookCareerEnginePressureRevenue(AIStudio buyer, double amount) => BookPressureRevenue(PlayerTechCompany,
        new(StudioOfficeRegion(buyer) ?? HomeRegion, MarketDeviceForm.Computer.ToString(), "engine"), amount);

    private PressureMarketKey CareerEngineMarket(AIStudio studio) => new(StudioOfficeRegion(studio) ?? HomeRegion,
        MarketDeviceForm.Computer.ToString(), "engine");

    internal bool CareerEngineMandatoryAccess(AIStudio studio, int slot) => HasIndustryCampaign && slot >= 0 && slot < Engines.Count &&
        CareerEnginePressure(studio, slot).MandatoryAccess;

    internal PressureEffects CareerEnginePressure(AIStudio studio, int slot)
    {
        var product = new PressureProduct(PlayerTechCompany, PressureProductKind.Engine, slot.ToString(CultureInfo.InvariantCulture),
            Engines[slot].BizModel == EngineBizModel.OpenSource);
        return B09LicenseEffects(product, CompetitorAI.IndustryStudioId(studio), GameMonth, CareerEngineMarket(studio));
    }
}
