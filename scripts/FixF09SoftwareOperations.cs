using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record SoftwareHostingQuote(double Weight, int ReferenceUsers, SoftwareServiceForecast Service, string BlockKey)
{
    internal bool CanApply => BlockKey == null;
    internal string DisabledReason => BlockKey == null ? "" : Loc.Tr(BlockKey);
    internal long UpfrontCost => 0;
}
internal sealed record SoftwareOperatingRegionQuote(string Region, long Subscribers, double OldPrice, double NewPrice,
    double EstimatedCancellation, SoftwareServiceForecast Service);
internal sealed record SoftwareOperatingQuote(int EffectiveMonth, IReadOnlyList<SoftwareOperatingRegionQuote> Regions, string BlockKey)
{
    internal bool CanApply => BlockKey == null;
    internal string DisabledReason => BlockKey == null ? "" : Loc.Tr(BlockKey);
    internal long UpfrontCost => 0;
}
internal sealed record SoftwareContractSnapshot(string Id, string Region, MarketBuyer? Buyer, SoftwareContractPricing Pricing,
    long Seats, long Sites, int SeatsPerSite, int StartMonth, int EndMonth, decimal Total, decimal UnitPrice, decimal Discount,
    SoftwareSystemSupport System, string ExtensionLanguage, string RequiredFormat, bool RequiresCompliance,
    SoftwareSupportTier MinimumSupport, long BreachCharge, SoftwareContractStatus Status);
internal sealed record SoftwareMaintenanceStopQuote(long AtRiskSeats, decimal MaximumBreachCharge, double EstimatedServiceCost,
    string BlockKey)
{
    internal bool CanApply => BlockKey == null;
    internal string DisabledReason => BlockKey == null ? "" : Loc.Tr(BlockKey);
}

public partial class GameManager
{
    internal SoftwareHostingQuote PreviewF09Hosting(SoftwareProject project, SoftwareHostingModel model, int referenceUsers)
    {
        if (project == null || project.ProductLine == null || project.F09CustomOrder?.Status == SoftwareCustomStatus.InProgress ||
            (_software.Draft != project && !SoftwareCanConfigureRelease(project))) return new(0, 0, null, "fix.f09.unavailable");
        if (!Enum.IsDefined(model) || referenceUsers < 0 || model == SoftwareHostingModel.Managed &&
            project.Year < FixF09SoftwareBusiness.Rules.HostingStartYear) return new(0, 0, null, "fix.f09.invalid_terms");
        int days = _calendar.MonthLength(GameMonth);
        var release = new SoftwareRelease { Plan = project, Bugs = project.Bugs };
        return new(FixF09SoftwareBusiness.HostingWeight(project, model), referenceUsers,
            FixF09SoftwareBusiness.Service(release, SoftwareSupportTier.Standard, (double)referenceUsers * days,
                0, 0, 0, days, hostingModel: model), null);
    }

    internal bool TrySetF09Hosting(SoftwareProject project, SoftwareHostingModel model)
    {
        if (!PreviewF09Hosting(project, model, 0).CanApply) return false;
        project.F09Hosting = model;
        return true;
    }

    internal SoftwareOperatingTerms ReadF09OperatingTerms(SoftwareRelease release) => release.F09PendingOperatingChange?.Terms ??
        new(release.Plan.MonthlyPrice, release.F09Support, release.F09AcceptEnterprise, release.F09AcceptSites);

    internal SoftwareOperatingQuote PreviewF09OperatingChange(SoftwareRelease release, SoftwareOperatingTerms terms)
    {
        int month = GameMonth + 1;
        string block = release == null || !_software.Library.Contains(release) || release.F09ServiceEnded ||
            release.ProductLine?.Retired == true || IndustryServiceLifeSoftwareEnded(release.Plan.DesktopId) ? "fix.f09.unavailable" : null;
        if (block == null && (terms == null || !Enum.IsDefined(terms.Support) ||
            !ProductPricing.Valid((double)terms.MonthlyPrice) || release.Plan.Mode == SoftwareMode.Subscription && terms.MonthlyPrice == 0 ||
            release.Plan.Mode != SoftwareMode.Subscription && terms.MonthlyPrice != release.Plan.MonthlyPrice))
            block = "fix.f09.invalid_terms";
        if (block == null && release.ProductLine is { } line && line.Contracts.Any(c => c.Status == SoftwareContractStatus.Active &&
            c.EndMonth > month && c.Terms.MinimumSupport > terms.Support)) block = "fix.f09.contract_obligation";
        if (block != null) return new(month, Array.Empty<SoftwareOperatingRegionQuote>(), block);

        int days = _calendar.MonthLength(GameMonth);
        var accounts = release.ProductLine?.Regions;
        var activeRegions = accounts == null ? new[] { HomeRegion } : RegionalMarket.Regions;
        var regions = new List<SoftwareOperatingRegionQuote>();
        var competitors = release.ProductLine == null ? Array.Empty<SoftwareMarketProduct>() : SoftwareMarketCatalog()
            .Select(entry => WithSoftwareChannels(entry.OwnerId,
                entry.OwnerId == "0" || RivalSoftwareOwner(entry.Release) is not { } studio ? HomeRegion : StudioOfficeRegion(studio) ?? HomeRegion,
                month, new(entry.Release, 1, 0, 0, 0, 1, 1, 0, 0, 1, entry.Release.Plan.ProductLine.RegionalPrice,
                    CanSell: !entry.Release.F09ServiceEnded && (entry.OwnerId != "0" || IndustryServiceLifeAcceptsOrders(entry.Release.Plan.DesktopId)))))
            .ToArray();
        foreach (string region in activeRegions)
        {
            var account = accounts?.GetValueOrDefault(region);
            long subscribers = account?.Subscribers ?? release.RenewalBuckets?.Sum() ?? 0;
            double active = accounts == null ? release.Active : account?.Active ?? 0;
            double seats = release.ProductLine?.Contracts.Where(c => c.Status == SoftwareContractStatus.Active &&
                c.Terms.Region == region && c.EndMonth > month).Sum(c => (double)c.Terms.Seats) ?? 0;
            var tier = release.Plan.ProductLine?.RegionalPrice ?? RegionalPriceTier.Parity;
            bool subscription = release.Plan.Mode == SoftwareMode.Subscription;
            double oldPrice = subscription ? RegionalMarket.RegionalPrice(release.Plan.MonthlyPrice, tier) : 0;
            double newPrice = subscription ? RegionalMarket.RegionalPrice(terms.MonthlyPrice, tier) : 0;
            var service = FixF09SoftwareBusiness.Service(release, terms.Support, active * days, 0, seats, 0, days);
            double hike = oldPrice > 0 ? newPrice / oldPrice - 1 : 0;
            double gap = release.ProductLine == null ? 0 : FixF09SoftwareBusiness.TechnologyGap(release, competitors, region);
            double cancel = subscription ? FixF09SoftwareBusiness.CancelRate(release, SoftwareMarket.CustomerApproval(release),
                hike, service.SlaLoss, gap, false, 1) : 0;
            regions.Add(new(region, subscribers, oldPrice, newPrice, cancel, service));
        }
        return new(month, regions, null);
    }

    internal bool TryScheduleF09OperatingChange(SoftwareRelease release, SoftwareOperatingTerms terms)
    {
        var quote = PreviewF09OperatingChange(release, terms);
        if (!quote.CanApply) return false;
        release.F09PendingOperatingChange = new(terms, quote.EffectiveMonth);
        return true;
    }

    internal IReadOnlyList<SoftwareContractSnapshot> ReadF09SoftwareContracts(SoftwareRelease release) =>
        release?.ProductLine?.Contracts.OrderBy(c => c.Status).ThenBy(c => c.Terms.Region, StringComparer.Ordinal)
            .ThenBy(c => c.EndMonth).ThenBy(c => c.Terms.Id, StringComparer.Ordinal).Select(c =>
        {
            var terms = c.Terms;
            return new SoftwareContractSnapshot(terms.Id, terms.Region, terms.Buyer, terms.Pricing, terms.Seats, terms.Sites,
                terms.SeatsPerSite, c.StartMonth, c.EndMonth, FixF09SoftwareBusiness.ContractValue(terms), terms.ListUnitPrice,
                terms.Discount, terms.RequiredSystem, terms.ExtensionLanguage, terms.RequiredFormat, terms.RequiresCompliance,
                terms.MinimumSupport, terms.BreachCharge, c.Status);
        }).ToArray() ?? Array.Empty<SoftwareContractSnapshot>();

    internal SoftwareMaintenanceStopQuote PreviewF09StopSoftwareMaintenance(SoftwareRelease release)
    {
        if (release?.ProductLine is not { Retired: false } line || SoftwareUpdateReserved(release) || !_software.Library.Contains(release) ||
            release.F09ServiceEnded || IndustryServiceLifeSoftwareEnded(release.Plan.DesktopId))
            return new(0, 0, 0, "fix.f09.unavailable");
        var contracts = line.Contracts.Where(c => c.Status == SoftwareContractStatus.Active && c.EndMonth >= GameMonth + 1).ToArray();
        int days = _calendar.MonthLength(GameMonth);
        double costs = FixF09SoftwareBusiness.Service(release, release.F09Support, line.ActiveRetailUsers * days,
            0, 0, 0, days, retired: true).Total;
        return new(contracts.Sum(c => c.Terms.Seats), contracts.Sum(c => (decimal)c.Terms.BreachCharge), costs, null);
    }

    private void RestoreF09SoftwareLifecycle()
    {
        foreach (var release in _software.Library)
        {
            if (ServiceContract("software", release.Plan.DesktopId) is not { } contract) continue;
            contract.Bandwidth = FixF09SoftwareBusiness.LifecycleBandwidth(release.Plan);
            if (release.ProductLine != null)
            {
                long applied = release.F09AppliedLifecycleMigrations ?? 0;
                if (contract.Ended < 0 && applied < contract.Migrated)
                    FixF09SoftwareBusiness.ExportRegionalAccounts(release, contract.Migrated - applied, recordLoss: false);
                if (applied != contract.Migrated) release.F09AppliedLifecycleMigrations = contract.Migrated;
            }
            if (contract.Ended >= 0) FinishSoftwareService(release, recordLoss: false);
        }
    }

    private void FinishSoftwareService(SoftwareRelease release, bool recordLoss = true)
    {
        if (release.F09ServiceEnded) return;
        if (release.ProductLine != null)
            FixF09SoftwareBusiness.ExportRegionalAccounts(release, long.MaxValue, recordLoss);
        else
            ExportServiceLifeAccounts(release, long.MaxValue, BusinessDay);
        release.F09ServiceEnded = true;
        release.F09PendingOperatingChange = null;
    }
}
