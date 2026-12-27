using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed record DmBusinessDevice(SoftwareSystemSupport System, long Seats,
        double Performance = double.PositiveInfinity, double MemoryMb = double.PositiveInfinity, string HardwareId = null);
    private sealed record DmBusinessBuyer(string Id, string Region, string Economy, MarketBuyer Kind, long Jobs,
        DmBusinessDevice[] Devices, AIStudio Studio = null);
    private sealed record DmBusinessOffer(SoftwareMarketProduct Listing, string Vendor, bool Player);

    internal void DmBusinessOpenMonth()
    {
        if (DynamicMarketMonth is not { } current) return;
        var state = DynamicMarket.Business;
        if (state.OpenMonth >= current.Month) return;
        foreach (var plan in state.PendingMandates) state.Mandates[plan.Key] = plan.Value;
        state.PendingMandates.Clear();
        state.OpenMonth = current.Month;
    }

    internal bool DmBusinessCloseMonth(IReadOnlyList<SoftwareMarketProduct> products)
    {
#if DEBUG

#endif
        if (DynamicMarketMonth is not { } current || current.Month != GameMonth) return false;
        var state = DynamicMarket.Business;
        int month = current.Month;
        if (state.ClosedMonth >= month) return true;
        if (state.OpenMonth != month) throw new InvalidOperationException("Procurement month is not open");

        var roster = _competitor.Studios.GroupBy(studio => RivalTechCompany(studio.Name), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var buyers = DmBusinessBuyers(state, roster, month).ToDictionary(buyer => buyer.Id, StringComparer.Ordinal);
#if DEBUG

#endif
        var player = _software.Library.ToHashSet();
        var vendorIdByRelease = _rivalProductResearch.SoftwareLibrary.GroupBy(row => row.Release)
            .ToDictionary(group => group.Key, group => group.First().CompanyId);
        var vendorIdByIndustry = roster.Values.Where(studio => studio.IsOperating)
            .GroupBy(CompetitorAI.IndustryStudioId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => RivalTechCompany(group.First().Name), StringComparer.Ordinal);
        var catalog = products.Select(listing => player.Contains(listing.Release)
            ? new DmBusinessOffer(listing, PlayerTechCompany, true)
            : vendorIdByRelease.TryGetValue(listing.Release, out var id) && vendorIdByIndustry.TryGetValue(id, out var vendor)
                ? new DmBusinessOffer(listing, vendor, false) : null).OfType<DmBusinessOffer>()
            .Where(offer => DmBusinessOperating(offer, month))
            .DistinctBy(offer => (offer.Vendor, offer.Listing.Release.Plan.DesktopId)).ToArray();
#if DEBUG

#endif
        var byId = catalog.ToDictionary(offer => (offer.Vendor, offer.Listing.Release.Plan.DesktopId));
        var byCategory = catalog.ToLookup(offer => (SoftwareCategory)offer.Listing.Release.Plan.Genre);
        var open = state.Licenses.Values.Where(row => row.End == DmBusinessEnd.None)
            .OrderBy(row => row.Id, StringComparer.Ordinal).ToArray();
        foreach (var row in open)
        {
            buyers.TryGetValue(row.BuyerId, out var buyer);
            byId.TryGetValue((row.Quote.VendorId, row.Quote.ProductId), out var offer);
            DmBusinessSettle(state, row, buyer, offer, roster, month);
        }
#if DEBUG

#endif

        var covered = open.Where(row => row.End == DmBusinessEnd.None)
            .ToLookup(row => (row.BuyerId, row.Quote.Category));
        var prior = state.Licenses.Values.ToLookup(row => (row.BuyerId, row.Quote.Category));
        foreach (var buyer in buyers.Values.OrderBy(b => b.Id, StringComparer.Ordinal))
        {
            var categories = buyer.Id == PlayerTechCompany ? state.Mandates.Values
                .Where(plan => plan.BuyerId == buyer.Id).Select(plan => Enum.Parse<SoftwareCategory>(plan.Category)).Distinct().Order() : DmBusinessNeeds(buyer);
            foreach (var category in categories)
            {
                var key = (buyer.Id, Category: category.ToString());
                var mandate = state.Mandates.GetValueOrDefault(DmBusinessKey(key.Id, key.Category));
                if (mandate is { Enabled: false } || covered[key].Any()) continue;
                var previous = prior[key].OrderByDescending(row => row.SignedMonth).FirstOrDefault();
                if (previous != null && (mandate is { Renew: false } ||
                    previous.LastProcessedMonth + (previous.End == DmBusinessEnd.Expired ? 0L : 2L) > month)) continue;
                DmBusinessTender(state, buyer, category, mandate, previous, byCategory[category], roster, month);
            }
        }
#if DEBUG

#endif
        state.ClosedMonth = month;
        return true;
    }

    private static string DmBusinessKey(string buyer, string category) => buyer + "|" + category;

    // These commands act as the player company. External interviews use an explicit buyer authorization.
    internal bool DmBusinessPlan(DmBusinessMandate plan)
    {
        if (!HasIndustryCampaign || _closingMonth || ModDecisionReadOnly || _gameOver || plan?.BuyerId != PlayerTechCompany ||
            !DmBusinessState.ValidMandate(plan)) return false;
        DynamicMarket.Business.PendingMandates[DmBusinessKey(plan.BuyerId, plan.Category)] = plan;
        return true;
    }

    internal IReadOnlyList<DmBusinessEntry> DmBusinessMyLedger() => !HasIndustryCampaign ? [] :
        DynamicMarket.Business.Ledger.Where(row => row.BuyerId == PlayerTechCompany || row.VendorId == PlayerTechCompany).ToArray();

    private IEnumerable<DmBusinessBuyer> DmBusinessBuyers(DmBusinessState state, IReadOnlyDictionary<string, AIStudio> roster, int month)
    {
        var publisherSystems = TechAvailability.AvailableSystemsByPublisher();
        var relevantIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ids in publisherSystems.Values) relevantIds.UnionWith(ids);
        foreach (var studioId in roster.Keys) relevantIds.UnionWith(TechAvailability.DeployedSystemsBy(studioId));
        relevantIds.UnionWith(TechAvailability.DeployedSystemsBy(PlayerTechCompany));
        var systems = relevantIds.OrderBy(id => id, StringComparer.Ordinal)
            .Select(id => new SoftwareSystemSupport(id, EngineSystemMajor(id)))
            .Where(s => s.MajorVersion >= 0 && MarketSystemForm(s.SystemId, MarketDeviceForm.Computer) == MarketDeviceForm.Computer).ToArray();
        var officeSystemCache = new Dictionary<string, SoftwareSystemSupport[]>(StringComparer.Ordinal);
        var systemsById = systems.ToDictionary(system => system.SystemId, StringComparer.OrdinalIgnoreCase);
        var stationed = HardwareDevelopment.HardwareSystemSales.Where(sale => sale.B06Workstation == true && sale.Month <= month)
            .Select(sale => B04TrackedSoftwareDevice(sale, month, true))
            .Where(device => device.B04System.SystemId != null && device.B04Form == MarketDeviceForm.Computer &&
                device.B04Active > 0 && RegionalMarket.Regions.Contains(device.B04Region))
            .ToLookup(device => device.B04Region, StringComparer.Ordinal);
        DmBusinessDevice[] OfficeDevices(string id, int staff)
        {
            if (!officeSystemCache.TryGetValue(id, out var available))
            {
                var deployed = TechAvailability.DeployedSystemsBy(id);
                var published = publisherSystems.GetValueOrDefault(id) ?? [];
                var ids = deployed.Concat(published).Distinct(StringComparer.OrdinalIgnoreCase);
                available = ids.Select(systemId => systemsById.GetValueOrDefault(systemId)).Where(system => system != null).ToArray();
                officeSystemCache.Add(id, available);
            }
            return available.Select(system => new DmBusinessDevice(system, staff)).ToArray();
        }

        if (!_gameOver && _empMgr.Employees.Count > 0 && RegionalMarket.Regions.Contains(HomeRegion))
        {
            int headcount = _empMgr.Employees.Count;
            var assets = _empMgr.Employees.Select(employee => CurrentComputer(ComputerSeatFor(employee.Id)))
                .Where(asset => Running(asset) && !asset.Disposed).DistinctBy(asset => asset.Id).ToArray();
            var devices = OfficeDevices(PlayerTechCompany, assets.Length).SelectMany(device => assets.Select(asset =>
                device with { Seats = 1, Performance = asset.Performance, MemoryMb = asset.Build.Model == "legacy"
                    ? IndustryTechnologyState.GenerationMemoryKB(1) / 1024 : HardwareEngineeringStack.MemoryKb(AssemblyBoard(asset.Build)) / 1024 })).ToArray();
            yield return new(PlayerTechCompany, HomeRegion, HomeEconomy, headcount >= 80 ? MarketBuyer.LargeBusiness : MarketBuyer.SmallBusiness,
                headcount, devices);
        }
        foreach (var (id, studio) in roster)
        {
            if (!studio.IsOperating || studio.EmployeeCount <= 0 || StudioOfficeRegion(studio) is not { } region ||
                !RegionalMarket.Regions.Contains(region)) continue;
            var kind = studio.EmployeeCount >= 80 ? MarketBuyer.LargeBusiness : MarketBuyer.SmallBusiness;
            int workstations = (int)Math.Min(studio.EmployeeCount, studio.OfficeSeats ?? studio.EmployeeCount);
            yield return new(id, region, EconomicRegionCatalog.DefaultEconomy(region), kind, studio.EmployeeCount,
                OfficeDevices(id, workstations), studio);
        }
        foreach (var region in stationed.OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            string economy = EconomicRegionCatalog.DefaultEconomy(region.Key);
            if (economy == null) continue;
            // Schools receive an explicit education share of the installed workstations. No household devices are used.
            var devices = region.GroupBy(d => (d.B04System, d.B04Performance, d.B04MemoryMb, d.B06HardwareId))
                .Select(g => new DmBusinessDevice(g.Key.B04System, (long)Math.Floor(g.Sum(d => d.B04Active) * .25),
                    g.Key.B04Performance, g.Key.B04MemoryMb, g.Key.B06HardwareId)).Where(d => d.Seats > 0).ToArray();
            long jobs = devices.Sum(d => d.Seats);
            if (jobs == 0) continue;
            string id = "education/" + economy;
            if (!state.Institutions.TryGetValue(id, out var budget)) state.Institutions.Add(id, budget = new());
            if (budget.LastBudgetMonth != month)
            {
                budget.LastBudgetMonth = month;
                var profile = FixF09SoftwareBusiness.Rules.Buyers[MarketBuyer.Institution];
                var regional = FixF09SoftwareBusiness.Rules.RegionBudget.GetValueOrDefault(EconomicRegionCatalog.LegacyId(region.Key), 1);
                decimal demand = (decimal)Math.Clamp(EconomyDemand(region.Key), 0, 2);
                // Budget accrues separately from hardware. Small grants can roll forward until the tender is affordable.
                long grant = checked((long)decimal.Floor(Math.Min(long.MaxValue - budget.AuthorizedCents,
                    jobs * profile.AnnualBudget * 100m / 12m * regional * demand)));
                budget.AuthorizedCents += grant;
                budget.BudgetCents = checked(budget.BudgetCents + grant);
            }
            yield return new(id, region.Key, economy, MarketBuyer.Institution, jobs, devices);
        }
    }

    private static IEnumerable<SoftwareCategory> DmBusinessNeeds(DmBusinessBuyer buyer)
    {
        yield return SoftwareCategory.Office;
        if (buyer.Kind != MarketBuyer.Institution) yield return SoftwareCategory.DeveloperTools;
        if (buyer.Kind == MarketBuyer.LargeBusiness) yield return SoftwareCategory.BusinessManagement;
    }

    private static bool DmBusinessOperating(DmBusinessOffer offer, int month) =>
        offer.Listing.Release is { ProductLine: { Retired: false }, F09ServiceEnded: false } release &&
        B07SoftwareDistributionAllowed(release, month);

    private static bool DmBusinessDeviceCompatible(DmBusinessOffer offer, DmBusinessDevice device)
    {
        var plan = offer.Listing.Release.Plan.ProductLine;
        return device.Performance >= plan.MinimumPerformance && device.MemoryMb >= plan.MinimumMemoryMb &&
            (offer.Listing.B06Runtime?.Invoke(device.System, device.HardwareId, device.Performance, device.MemoryMb).CanRun ??
                (device.HardwareId == null || offer.Listing.B06HardwareCompatibility?.Invoke(device.System, device.HardwareId) != false));
    }
}
