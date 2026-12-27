using System;
using System.Collections.Generic;
using System.Linq;

public enum OemActionKind { Adapt, FundDrivers, SignPreinstall }
public sealed record OemInstallShare(string SystemId, int MajorVersion, double Units, double Share, bool IsBare);
public sealed record OemEcosystemListing(string HardwareId, string HardwareName, string Region, string MakerId,
    MarketDeviceForm Form, double Units, OemInstallShare[] Installs);
public sealed record OemActionQuote(string BlockReason, double PersonYears, decimal Funding, double? UnitFee)
{
    public bool Available => string.IsNullOrEmpty(BlockReason);
}

public partial class GameManager
{
    private readonly record struct OemCohortKey(string HardwareId, string Region, MarketDeviceForm Form, string MakerId);

    public IReadOnlyList<OemEcosystemListing> ReadOemEcosystemListings()
    {
        if (!HasIndustryCampaign) return Array.Empty<OemEcosystemListing>();
        var boards = PublishedDriverModels().DistinctBy(board => board.Id).ToDictionary(board => board.Id, StringComparer.Ordinal);
        var makers = OemShipmentMakers();
        var cohorts = new Dictionary<OemCohortKey, Dictionary<SoftwareSystemSupport, double>>();
        foreach (var sale in HardwareDevelopment.HardwareSystemSales)
        {
            if (sale.Month > GameMonth || sale.Units <= 0 || string.IsNullOrEmpty(sale.HardwareId)) continue;
            var form = MarketForm(sale.Form);
            double active = sale.Units * MarketDeviceLife.Retention(form, 0, GameMonth - sale.Month);
            if (active <= 0) continue;
            string root = FixF10HardwareRoot(sale.HardwareId);
            string maker = makers.GetValueOrDefault(root) ?? sale.HardwareOwner ?? boards.GetValueOrDefault(root)?.OwnerId;
            var key = new OemCohortKey(sale.HardwareId, sale.Region, form, maker);
            if (!cohorts.TryGetValue(key, out var installs)) cohorts.Add(key, installs = new());
            var installation = sale.InstallAt(GameMonth);
            var system = new SoftwareSystemSupport(installation.SystemId, installation.MajorVersion);
            installs[system] = installs.GetValueOrDefault(system) + active;
        }
        foreach (var board in boards.Values)
        {
            string maker = makers.GetValueOrDefault(board.Id) ?? board.OwnerId;
            string region = maker == ProductResearchCompany ? HomeRegion : StudioOfficeRegion(PressureStudio(maker));
            if (region != null) cohorts.TryAdd(new(board.Id, region, MarketForm(board.Form), maker), new());
        }
        return cohorts.Select(row =>
        {
            var (key, installs) = row;
            string name = boards.GetValueOrDefault(FixF10HardwareRoot(key.HardwareId))?.Name ?? key.HardwareId;
            double units = installs.Values.Sum();
            var distribution = installs.OrderByDescending(item => item.Value).ThenBy(item => item.Key.SystemId, StringComparer.Ordinal)
                .ThenBy(item => item.Key.MajorVersion).Select(item => new OemInstallShare(item.Key.SystemId, item.Key.MajorVersion,
                    item.Value, item.Value / units, item.Key.SystemId == null)).ToArray();
            return new OemEcosystemListing(key.HardwareId, name, key.Region, key.MakerId, key.Form, units, distribution);
        }).OrderByDescending(row => row.Units).ThenBy(row => row.HardwareId, StringComparer.Ordinal)
            .ThenBy(row => row.Region, StringComparer.Ordinal).ThenBy(row => row.MakerId, StringComparer.Ordinal).ToArray();
    }

    private Dictionary<string, string> OemShipmentMakers() => MarketRivals.Firms
        .SelectMany(firm => (firm.Manufacturing?.Models.Select(model => RivalRegionalModel(firm, model)) ?? Enumerable.Empty<string>())
            .Concat(firm.ShippedModels.Keys.Select(quarter => RivalMarketModelId(firm.Name, quarter)))
            .Select(id => (Id: id, Maker: RivalTechCompany(firm.Name))))
        .Concat(Hardware.Products.Select(model => (Id: RivalHardwareId(model), Maker: ProductResearchCompany)))
        .DistinctBy(model => model.Id).ToDictionary(model => model.Id, model => model.Maker, StringComparer.Ordinal);

    public bool? ReadOemDriverDocumentation(string systemId, int major) => HasIndustryCampaign && systemId != null
        ? OsProjects.FindProduct(systemId)?.FindVersion(major)?.DriverDocumentationOpen : null;

    public bool TrySetOemDriverDocumentation(string systemId, int major, bool? open)
    {
        if (!CanStartPlayerProductResearch || systemId == null || OsProjects.FindProduct(systemId) is not { } product ||
            product.CompanyId != ProductResearchCompany || product.FindVersion(major) is not { SupportEndedMonth: null } version ||
            version.ReleasedMonth > GameMonth || open == false && product.OfferFor(version).OpenSource) return false;
        version.DriverDocumentationOpen = open;
        return true;
    }

    private static bool OemDriverDocumentationAvailable(OsProduct product, OsVersion version) =>
        product.OfferFor(version).OpenSource || version.DriverDocumentationOpen != false;

    internal OemActionQuote PreviewOemAction(string systemId, int major, string hardwareId, string region, OemActionKind action) =>
        QuoteOemAction(systemId, major, hardwareId, region, action, out _, out _, out _, out _, out _);

    private OemActionQuote QuoteOemAction(string systemId, int major, string hardwareId, string region, OemActionKind action,
        out DriverResearchOption driver, out AIStudio partner, out string shipmentMaker, out PressureMarketKey market, out OsDistributionChannel channel)
    {
        driver = null;
        partner = null;
        shipmentMaker = null;
        market = null;
        channel = default;
        var unavailable = new OemActionQuote(Loc.Tr("fix.f12.unavailable"), 0, 0, null);
        if (!CanStartPlayerProductResearch || string.IsNullOrWhiteSpace(systemId) || string.IsNullOrWhiteSpace(hardwareId) ||
            !RegionalMarket.Regions.Contains(region) || OsProjects.FindProduct(systemId) is not { } product ||
            product.FindVersion(major) is not { } version || version.ReleasedMonth > GameMonth) return unavailable;
        string root = FixF10HardwareRoot(hardwareId);
        var model = PublishedDriverModels().FirstOrDefault(board => board.Id == root);
        if (model == null) return unavailable;
        market = new(region, MarketForm(model.Form).ToString(), "system");
        bool ownSystem = product.CompanyId == ProductResearchCompany;
        bool ownHardware = model.OwnerId == ProductResearchCompany;
        if (!ownHardware && !ownSystem) return unavailable;

        if (action == OemActionKind.SignPreinstall)
        {
            shipmentMaker = OemShipmentMakers().GetValueOrDefault(root);
            if (shipmentMaker == null) return unavailable;
            if (!ownHardware && (PressureStudio(shipmentMaker) is not { IsOperating: true } maker ||
                !AcceptsCommercialAlliance(CompetitorCompanyId(maker.Name), GameMonth, "oem"))) return unavailable;
            foreach (var candidate in OsBuyerChannels(MarketBuyer.Manufacturer))
            {
                var quote = candidate == OsDistributionChannel.Oem
                    ? QuoteOsOemAgreement(systemId, major, root, shipmentMaker, market, GameMonth, model.Board)
                    : QuoteOsChannel(product, major, root, shipmentMaker, candidate, market, GameMonth, model.Board);
                if (quote == null) continue;
                var placement = F24ShipmentPreload(shipmentMaker, root, market, model.Board.Preload);
                if (placement?.SystemId == systemId && placement.MajorVersion == major && placement.Channel == candidate) return unavailable;
                if (quote.UnitFee >= (double)decimal.MaxValue / 4) return unavailable;
                decimal invoice = QuoteOsBatch(quote, market, GameMonth, 1, quote.UnitFee, out _, out _);
                if (invoice > 0 && F24AvailableCash(shipmentMaker, invoice) < invoice)
                    return new(Loc.Tr("fix.f12.funds"), 0, 0, (double)invoice);
                channel = candidate;
                return new(null, 0, 0, (double)invoice);
            }
            return unavailable;
        }

        if (action is not (OemActionKind.Adapt or OemActionKind.FundDrivers) || version.SupportEndedMonth.HasValue ||
            OsSupportsHardware(product, major, root, model.Board) ||
            !product.CanAdaptToHardware(OsTargetFromBlueprint(root, model.Board), major) ||
            version.Drivers.Any(existing => existing.HardwareId == root) ||
            OsProjects.FollowUps.Any(work => work.ProductId == systemId && work.BaseMajorVersion == major && work.Driver?.HardwareId == root))
            return unavailable;

        var source = ownSystem ? OsDriverSource.SystemAuthor : OsDriverSource.HardwareMaker;
        if (action == OemActionKind.FundDrivers)
        {
            if (ownSystem && ownHardware) return unavailable;
            source = ownHardware ? OsDriverSource.SystemAuthor : OsDriverSource.HardwareMaker;
            string provider = source == OsDriverSource.SystemAuthor ? product.CompanyId : model.OwnerId;
            partner = RivalResearchStudios().GetValueOrDefault(provider) ?? PressureStudio(provider);
            if (partner is not { IsOperating: true } || !AcceptsCommercialAlliance(CompetitorCompanyId(partner.Name), GameMonth, "oem"))
                return unavailable;
        }
        if (source == OsDriverSource.HardwareMaker && !OsDriverAuthorized(product, version, model, GameMonth))
            return OemDriverDocumentationAvailable(product, version) ? unavailable :
                new(IsaDriverText("系统方未开放驱动文档。", "The OS vendor has withheld driver documentation.",
                    "لم يتح موفّر نظام التشغيل وثائق برامج التشغيل."), 0, 0, null);
        double effort = DriverPersonYears(model.Form);
        double wage = partner == null ? (double)PlayerResearchWage() : RivalRegionalStartingPay(partner);
        decimal funding = (decimal)(effort * OsProjectRules.CostPerPersonYear(wage));
        driver = new(product, version, model, source, effort, 1);
        return partner != null && _res.AvailableForBank(funding) < funding
            ? new(Loc.Tr("fix.f12.funds"), effort, funding, null) : new(null, effort, funding, null);
    }

    internal bool TryOemAction(string systemId, int major, string hardwareId, string region, OemActionKind action)
    {
        var quote = QuoteOemAction(systemId, major, hardwareId, region, action, out var driver, out var partner,
            out string shipmentMaker, out var market, out var channel);
        if (!quote.Available) return false;
        string root = FixF10HardwareRoot(hardwareId);
        if (action == OemActionKind.SignPreinstall)
        {
            if (channel == OsDistributionChannel.Oem &&
                !SignOsOemAgreement(systemId, major, root, shipmentMaker, market, OsHardwareBlueprint(root))) return false;
            var placements = Industry.F24RegionalPreloads;
            placements.RemoveAll(row => row.Owner == shipmentMaker && row.Hardware == root && row.Market == market);
            placements.Add(new(shipmentMaker, root, market, new(systemId, major, root, channel)));
            return true;
        }
        if (partner == null) return StartDriverResearch(ProductResearchCompany, driver, (double)PlayerResearchWage()) != null;

        string provider = driver.Source == OsDriverSource.SystemAuthor ? driver.System.CompanyId : driver.Model.OwnerId;
        string workId = StartDriverResearch(provider, driver, RivalRegionalStartingPay(partner));
        if (workId == null) return false;
        if (!_res.PostExactCorporateCash(-quote.Funding, "research", detail: workId))
        {
            OsProjects.FollowUps.RemoveAll(work => work.Id == workId && work.CompanyId == provider);
            return false;
        }
        ReceiveStudioRevenue(partner, (float)quote.Funding, StudioCashKind.Royalty, workId, exact: quote.Funding);
        var project = new RivalProductResearchProject
        {
            Id = workId, CompanyId = provider, Kind = RivalProductKind.Driver, DirectionId = workId,
            StartedMonth = GameMonth, RequiredPersonMonths = (decimal)driver.PersonYears * 12m
        };
        _rivalProductResearch.Active.Add(project);
        RegisterRivalFundingProject(partner, project);
        return true;
    }
}
