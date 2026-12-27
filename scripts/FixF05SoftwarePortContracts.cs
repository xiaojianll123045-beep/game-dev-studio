using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public sealed record F05SoftwarePortContract(string Sponsor, string Vendor, string Work, string System, int Major,
    int DueDay, long Cost, long Deposit);

public partial class IndustryCampaignData
{
    public List<F05SoftwarePortContract> F05SoftwarePorts { get; set; } = new();

    internal static void ValidateF05SoftwarePorts(IndustryCampaignData state)
    {
        if (state.F05SoftwarePorts == null || state.F05SoftwarePorts.Any(o => o == null ||
            string.IsNullOrWhiteSpace(o.Sponsor) || string.IsNullOrWhiteSpace(o.Vendor) || o.Sponsor == o.Vendor ||
            string.IsNullOrWhiteSpace(o.Work) || string.IsNullOrWhiteSpace(o.System) || o.Major < 0 || o.DueDay <= 0 ||
            o.Deposit < 0 || o.Cost <= 0 || o.Deposit > o.Cost) ||
            state.F05SoftwarePorts.Select(o => o.Vendor).Distinct(StringComparer.Ordinal).Count() != state.F05SoftwarePorts.Count)
            throw new JsonException("Invalid sponsored software port contracts");
    }
}

public partial class GameManager
{
    internal sealed record F05SoftwarePortQuote(F05SoftwarePortContract Contract, double PersonMonths, string ReasonKey)
    {
        internal SoftwareSystemSupport SignedRoute { get; init; }
        internal bool CanSign => ReasonKey == null && Contract != null;
        internal string DisabledReason => ReasonKey == null ? null : Loc.Tr(ReasonKey);
    }

    internal IReadOnlyList<F05SoftwarePortContract> F05ActiveSoftwarePorts => Industry.F05SoftwarePorts.AsReadOnly();
    internal IEnumerable<SoftwareRelease> F05SoftwarePortCandidates() => RivalSoftwareReleases().Select(row => row.Release)
        .Where(release => release.ProductLine is { Retired: false });

    private Dictionary<string, double> F05SoftwareLaunchAudience(OsProduct system, int major)
    {
        var audience = new Dictionary<string, double>(StringComparer.Ordinal);
        if (!HasIndustryCampaign || system?.FindVersion(major) is not { SupportEndedMonth: null } version ||
            version.ReleasedMonth > GameMonth) return audience;

        void AddHardware(IndustryHardwareProduct model, IndustryRivalFirm firm)
        {
            if (!F05LaunchReady(model) || !IndustryHardwareDesign.IsPlatform(model.Blueprint.Form)) return;
            string owner = firm == null ? PlayerTechCompany : RivalTechCompany(firm.Name);
            string hardware = firm == null ? RivalHardwareId(model) : RivalRegionalModel(firm, model);
            var regions = RegionalMarket.Regions.Where(region => F05HardwareLaunchRegion(model, region, firm, GameMonth)).ToArray();
            if (regions.Length == 0) return;
            double units = F05LaunchForecast(model, GameMonth) / (double)regions.Length;
            double delay = Math.Max(0, model.LaunchMonth - GameMonth);
            foreach (string region in regions) {
                var market = new PressureMarketKey(region, MarketForm(model.Blueprint.Form).ToString(), "system");
                var preload = F24ShipmentPreload(owner, hardware, market, model.Blueprint.Preload);
                if (preload?.SystemId != system.Id || preload.MajorVersion != major || preload.HardwareTargetId != hardware ||
                    !OsBuyerChannels(MarketBuyer.Manufacturer).Contains(preload.Channel) ||
                    !CanShipWithOs(system.Id, major, hardware, owner, preload.Channel, market, model.Blueprint)) continue;
                double promotion = Math.Min(.25, Math.Log(1 + F05PaidHardwarePromotion(model, region, GameMonth) / 500d) / 16);
                audience[region] = audience.GetValueOrDefault(region) + units * (.75 + promotion) / (1 + delay / PlatformEcologyRules.LaunchGraceMonths);
            }
        }

        foreach (var model in Hardware.Products) AddHardware(model, null);
        foreach (var firm in MarketRivals.Firms.Where(RivalRetailVendor))
            if (firm.Manufacturing is { } factory)
                foreach (var model in factory.Models) AddHardware(model, firm);
        return audience;
    }

    private bool F05PaidSoftwareLaunchPort(OsProduct system, int major, string company) => HasIndustryCampaign &&
        Industry.F05SoftwarePorts.Any(order => order.System == system.Id && order.Major == major && order.Sponsor == system.CompanyId &&
            order.Vendor != company && order.Deposit > 0 && order.DueDay >= BusinessDay);

    internal F05SoftwarePortQuote PreviewF05SoftwarePort(string systemId, int major, string workId) =>
        PreviewF05SoftwarePort(ProductResearchCompany, systemId, major, workId);

    private F05SoftwarePortQuote PreviewF05SoftwarePort(string sponsor, string systemId, int major, string workId)
    {
        F05SoftwarePortQuote Disabled(string key) => new(null, 0, key);
        if (!HasIndustryCampaign || string.IsNullOrWhiteSpace(systemId) || string.IsNullOrWhiteSpace(workId) ||
            OsProjects.FindProduct(systemId) is not { } system || system.CompanyId != sponsor ||
            system.FindVersion(major) is not { SupportEndedMonth: null } version || version.ReleasedMonth > GameMonth)
            return Disabled("fix.f05.target");
        var row = _rivalProductResearch.SoftwareLibrary.Find(entry => entry.Release.Plan.DesktopId == workId);
        var release = row?.Release;
        var vendor = RivalSoftwareOwner(release);
        if (release?.ProductLine is not { Retired: false } line || vendor == null || CourtFrozen(vendor.Name) ||
            (row.CompanyId == sponsor || RivalTechCompany(vendor.Name) == sponsor) ||
            IndustryServiceLifeSoftwareEnded(workId) || line.Supports(systemId, major))
            return Disabled("fix.f05.target");
        if (_rivalProductResearch.Active.Any(project => project.CompanyId == row.CompanyId && project.Kind == RivalProductKind.Software) ||
            Industry.F05SoftwarePorts.Any(order => order.Vendor == row.CompanyId) ||
            _rivalProductResearch.SoftwareLibrary.Any(entry => entry.CompanyId == row.CompanyId && entry.Release.MaintenanceDue > 0))
            return Disabled("fix.f05.busy");
        string company = RivalTechCompany(vendor.Name);
        var route = new SoftwareSystemSupport(systemId, major);
        var target = new SoftwareAdaptationTarget(new(systemId, true, true), major, 0);
        double trust = DipPair(vendor.Name, RivalSoftwarePublisherName(sponsor))?.Trust ?? 0;
        if (trust < -.5 ||
            SoftwareProductLine.PermissionBlockKey(release.Plan, target with { OpenPermission = FixF10OsPermission(new(systemId, major)) }) != null)
            return Disabled("fix.f05.access");
        var roster = RivalResearchRoster(vendor, TalentMarketDomain.Software);
        if (roster.Length == 0) return Disabled("fix.f05.busy");
        decimal wage = LanguageResearchNumbers.PersonMonthCost((decimal)roster.Average(worker => worker.Salary));
        var size = new AdaptationProjectSize(Math.Max(1, release.Plan.Scope + 1), roster.Length, AdaptationProductKind.Software);
        var port = QuoteReleasedSoftwarePort(release, null, target, size, wage, vendor);
        if (port.Days <= 0) return Disabled("fix.f05.sdk");
        decimal vendorCash = RivalResearchAvailableCash(vendor);
        var deployment = PreviewSystemDeployment(row.CompanyId, systemId, SoftwareTrainingPayroll(vendor), vendorCash);
        if (!deployment.CanDeploy) return Disabled(deployment.DisabledReasonKey);
        var sdk = SoftwareSdkQuote(company, route, vendor);
        if (!sdk.HasAccess && !sdk.CanBuy) return Disabled(sdk.BlockKey ?? GameManager.SdkRequired);
        if (sdk.Due + deployment.Cost > vendorCash) return Disabled("fix.f05.funds");
        decimal vendorCost = port.Cost + decimal.Ceiling(deployment.Cost) + sdk.Due;
        if (vendorCost > long.MaxValue || !F05PlatformEconomics.TryOsPortTerms(PlatformEcologyRules, (long)vendorCost, out long cost, out long deposit))
            return Disabled("fix.f05.funds");
        var quote = new F05SoftwarePortContract(sponsor, row.CompanyId, workId, systemId, major, BusinessDay + port.Days, cost, deposit);
        bool affordable = sponsor == ProductResearchCompany ? _res.AvailableForBank(cost) >= cost : F05SponsorBudget(sponsor) >= cost;
        return new(quote, port.Quote.PersonMonths, affordable ? null : "fix.f05.funds") { SignedRoute = port.Route };
    }

    internal bool TrySignF05SoftwarePort(string system, int major, string work, F05SoftwarePortContract quoted) =>
        TrySignF05SoftwarePort(ProductResearchCompany, system, major, work, quoted);

    private bool TrySignF05SoftwarePort(string sponsor, string system, int major, string work, F05SoftwarePortContract quoted)
    {
        var preview = PreviewF05SoftwarePort(sponsor, system, major, work);
        if (!preview.CanSign || preview.Contract != quoted) return false;
        var vendor = _rivalProductResearch.SoftwareLibrary.Find(row => row.CompanyId == quoted.Vendor && row.Release.Plan.DesktopId == work);
        var owner = RivalSoftwareOwner(vendor.Release);
        var sdk = SoftwareSdkQuote(RivalTechCompany(owner.Name), new(system, major), owner);
        if (!sdk.HasAccess && (!sdk.CanBuy || sdk.Due > RivalResearchAvailableCash(owner) || !TryBuyPlatformSdk(sdk, owner))) return false;
        string company = vendor.CompanyId;
        var deployment = PreviewSystemDeployment(company, system, SoftwareTrainingPayroll(owner), RivalResearchAvailableCash(owner));
        if (!DeploySoftwareSystem(company, system, deployment, fee => TrySpendRivalResearch(owner, fee, "system-deployment/" + system))) return false;
        var reserved = new SoftwareState { Library = new() { vendor.Release } };
        var port = new SoftwareMaintenanceWork(System: preview.SignedRoute);
        if (!SoftwareProductLine.TrySchedule(reserved, vendor.Release, SoftwareUpdate.AdaptSystem, BusinessDay,
            quoted.DueDay - BusinessDay, port, false)) return false;
        bool paid = sponsor == ProductResearchCompany
            ? _res.PostExactCorporateCash(-quoted.Cost, "software_production", "fix.f05.os_port")
            : F05SoftwareSponsor(sponsor) is { } buyer && TrySpendRivalResearch(buyer, quoted.Cost, "software-port/" + work);
        if (!paid) {
            F05ClearPort(vendor.Release);
            return false;
        }
        Industry.F05SoftwarePorts.Add(quoted);
        ReceiveStudioRevenue(owner, quoted.Deposit, StudioCashKind.Contract, work, exact: quoted.Deposit);
        return true;
    }

    private bool F05SoftwarePortSdkAvailable(AIStudio vendor, SoftwareSystemSupport route)
    {
        string company = RivalTechCompany(vendor.Name);
        if (HasSoftwarePlatformSdk(company, route)) return true;
        var sdk = SoftwareSdkQuote(company, route, vendor);
        return sdk.CanBuy && sdk.Due <= RivalResearchAvailableCash(vendor);
    }

    private static void F05ClearPort(SoftwareRelease release)
    {
        release.ProductLine.Work = null;
        release.Maintenance = SoftwareUpdate.None;
        release.MaintenanceDue = 0;
    }

    private AIStudio F05SoftwareSponsor(string company) => _competitor?.Studios.Find(studio =>
        CompetitorAI.IndustryStudioId(studio) == company || RivalTechCompany(studio.Name) == company);

    private double F05SponsorBudget(string sponsor) => F05SoftwareSponsor(sponsor) is { IsOperating: true } buyer && !CourtFrozen(buyer.Name)
        ? (double)RivalResearchAvailableCash(buyer) : 0;

    private void SettleF05SoftwarePorts()
    {
        if (!HasIndustryCampaign || Industry.F05SoftwarePorts.Count == 0) return;
        foreach (var order in Industry.F05SoftwarePorts.Where(order => BusinessDay >= order.DueDay).ToArray()) {
            var release = _rivalProductResearch.SoftwareLibrary.Find(row => row.CompanyId == order.Vendor && row.Release.Plan.DesktopId == order.Work)?.Release;
            var vendor = RivalSoftwareOwner(release);
            bool reserved = release?.Maintenance == SoftwareUpdate.AdaptSystem && release.MaintenanceDue == order.DueDay &&
                release.ProductLine?.Work?.System == new SoftwareSystemSupport(order.System, order.Major);
            var system = OsProjects.FindProduct(order.System);
            long balance = order.Cost - order.Deposit;
            if (reserved && vendor != null && !CourtFrozen(vendor.Name) && release.ProductLine.Retired == false && !IndustryServiceLifeSoftwareEnded(order.Work) &&
                system?.CompanyId == order.Sponsor && system.FindVersion(order.Major) is { SupportEndedMonth: null } &&
                B06SoftwareCanUse(RivalTechCompany(vendor.Name), order.System,
                    SoftwareProductLine.DevelopmentLanguage(release.Plan.ProductLine, release.ProductLine.Work.System), order.Major) &&
                SoftwareProductLine.PermissionBlockKey(release.Plan, new(new(order.System, true, true), order.Major,
                    FixF10OsPermission(new(order.System, order.Major)))) == null) {
                var route = new SoftwareSystemSupport(order.System, order.Major);
                var sdk = SoftwareSdkQuote(RivalTechCompany(vendor.Name), route, vendor);
                if (sdk.HasAccess || sdk.CanBuy && sdk.Due <= RivalResearchAvailableCash(vendor) && TryBuyPlatformSdk(sdk, vendor)) {
                    if (!B03PrepareSoftwareUpdate(release, major: false, vendor)) continue;
                    SoftwareProductLine.CompleteUpdate(release, BusinessDay, false);
                    ReceiveStudioRevenue(vendor, balance, StudioCashKind.Contract, order.Work, exact: balance);
                    Industry.F05SoftwarePorts.Remove(order);
                    continue;
                }
            }
            if (reserved) F05ClearPort(release);
            if (order.Sponsor == ProductResearchCompany) _res.PostExactCorporateCash(balance, "software_production", "fix.f05.os_port");
            else F05SoftwareSponsor(order.Sponsor)?.PostCash(balance, StudioCashKind.Contract, order.Work, exact: balance);
            Industry.F05SoftwarePorts.Remove(order);
        }
    }

    private void PlanF05SoftwarePorts()
    {
        if (!HasIndustryCampaign || GameMonth % 3 != 0) return;
        var candidates = F05SoftwarePortCandidates().OrderByDescending(release => release.Rating).ToArray();
        if (candidates.Length == 0) return;
        foreach (var group in OsProjects.Products.Where(system => system.CompanyId != ProductResearchCompany &&
            system.LatestVersion is { SupportEndedMonth: null }).GroupBy(system => system.CompanyId)) {
            if (Industry.F05SoftwarePorts.Any(order => order.Sponsor == group.Key)) continue;
            double budget = F05SponsorBudget(group.Key) * PlatformEcologyRules.OsSponsorBudgetShare;
            if (budget <= 0) continue;
            var best = group.SelectMany(system => candidates.Where(release => release.ProductLine.Supports(system.Id, system.LatestVersion.Major) == false)
                .Select(release => PreviewF05SoftwarePort(group.Key, system.Id, system.LatestVersion.Major, release.Plan.DesktopId)))
                .FirstOrDefault(quote => quote.CanSign && quote.Contract.Cost <= budget)?.Contract;
            if (best != null) TrySignF05SoftwarePort(group.Key, best.System, best.Major, best.Work, best);
        }
    }
}
