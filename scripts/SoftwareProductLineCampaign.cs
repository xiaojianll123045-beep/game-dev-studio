using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal bool SoftwareCategoryReady(SoftwareCategory category) => Enum.IsDefined(category) &&
        (category != SoftwareCategory.Communications || WorldTechnology.IsAvailable("computer.modem") || EraOnline);

    internal bool TryStartSoftwareProduct(SoftwareProject plan,
        IReadOnlyList<SoftwareAdaptationTarget> routes, AdaptationProjectSize size)
    {
        if (plan == null || !SoftwareCategoryReady((SoftwareCategory)plan.Genre)) return false;
        if (SoftwareProductLine.ValidatePlan(plan, SoftwareYear) is { } block && block != "software.line.route_required") return false;
        if (plan.ProductLine == null || routes == null) return false;
        var quote = QuoteF10SoftwareRoutes(plan, routes, size);
        if (quote.BlockReason != null) return false;
        var line = plan.ProductLine;
        var oldTargets = line.Targets;
        var oldPorts = line.IndependentPorts;
        double oldMultiplier = line.MainProjectWorkMultiplier;
        string oldFormat = line.FormatId;
        bool hadHome = line.ComplianceRegions.Contains(HomeRegion);
        ApplyF10Route(plan, quote, size.BaseMonths);
        if (SoftwareStart(plan)) return true;
        line.Targets = oldTargets;
        line.IndependentPorts = oldPorts;
        line.MainProjectWorkMultiplier = oldMultiplier;
        line.FormatId = oldFormat;
        if (!hadHome) line.ComplianceRegions.Remove(HomeRegion);
        return false;
    }

    internal bool AdvanceSoftwareIndependentPort(SoftwareProject project, string systemId, double personMonths)
    {
        var release = _software.Library.Find(r => ReferenceEquals(r.Plan, project));
        if (release == null && _software.Current != project && !_side.Shelf.Contains(project) && !_side.Jobs.Any(j => j.ProductPlan == project)) return false;
        bool advanced = SoftwareProductLine.AdvanceIndependentPort(project, release, systemId, personMonths);
        if (advanced && release != null && project.ProductLine.IndependentPorts.All(port => port.System.SystemId != systemId) &&
            release.ProductLine.SupportedSystems.Find(system => system.SystemId == systemId) is { } completed)
            RecordTechnicalAssetSoftwarePort(release, completed);
        return advanced;
    }

    private static string SoftwareCategoryName(SoftwareProject product) => product.ProductLine == null
        ? SoftwareName(SoftwareGenres[product.Genre]) : Loc.Tr(SoftwareProductLine.CategoryKey((SoftwareCategory)product.Genre));

    private static string SoftwareUpdateName(SoftwareUpdate update) => (int)update < SoftwareUpdates.Length
        ? SoftwareName(SoftwareUpdates[(int)update]) : Loc.Tr("software.line.update." + update);

    private (AdaptationPostReleaseQuote Quote, int Days, long Cost, SoftwareSystemSupport Route) QuoteReleasedSoftwarePort(
        SoftwareRelease release, IAdaptationMatrix matrix, SoftwareAdaptationTarget target,
        AdaptationProjectSize size, decimal personMonthRate, AIStudio vendor = null)
    {
        if (release?.ProductLine is not { Retired: false } line || target == null || target.MajorVersion < 0 || personMonthRate < 0 ||
            vendor == null && (!_software.Library.Contains(release) || !CanScheduleTechSoftwareUpdate(release, SoftwareUpdate.AdaptSystem))) return default;
        var tech = release.Plan.ProductLine;
        string targetId = target.Target.SystemId;
        if (string.IsNullOrWhiteSpace(targetId) || !PlatformNetworkAllowsSoftwarePort(release, targetId, GameMonth)) return default;
        var route = new SoftwareSystemSupport(targetId, target.MajorVersion);
        string company = vendor == null ? ProductResearchCompany : RivalTechCompany(vendor.Name);
        if (SoftwareProductLine.PermissionBlockKey(release.Plan, target with { OpenPermission = FixF10OsPermission(route) }) != null) return default;
        if (vendor == null ? !HasSoftwarePlatformSdk(PlayerTechCompany, route) : !F05SoftwarePortSdkAvailable(vendor, route)) return default;
        if (vendor == null && !B05SoftwareSystemReady(PlayerTechCompany, targetId))
            return (new(null, 0, 0, 0, ["r2.b05.system_deployment"]), 0, 0, null);
        matrix = new WizardTechnology(this, company, previewDeployment: vendor != null).VersionedSoftwareMatrix(tech.EngineId, [route], tech.EngineVersionId);
        var assignments = AssignSoftwareDevelopment(tech, matrix, new Dictionary<string, SoftwareSystemSupport>(StringComparer.Ordinal) { [targetId] = route }, company, vendor);
        if (!assignments.TryGetValue(targetId, out string language))
            return (new(null, 0, 0, 0, [ProjectAdaptationRules.LanguageUnsupportedKey]), 0, 0, null);
        route = SignSoftwareDevelopment(route, language, company);
        // A newer major version needs its own port. For this quote only an exact version
        // match is a duplicate. Other system IDs still describe the existing release.
        var existing = line.SupportedSystems.Where(system => system.MajorVersion == target.MajorVersion ||
                !string.Equals(matrix.CanonicalSystemId(system.SystemId) ?? system.SystemId, targetId, StringComparison.OrdinalIgnoreCase))
            .Select(system => system.SystemId).Distinct(StringComparer.Ordinal).ToArray();
        var portability = ProjectAdaptationRules.Portability(this, company, new Dictionary<string, int> { [targetId] = target.MajorVersion });
        var implementations = line.SupportedSystems.Select(system =>
        {
            var profile = ProjectAdaptationRules.Portability(this, company, new Dictionary<string, int> { [system.SystemId] = system.MajorVersion }).Profile(system.SystemId);
            if (system.DevelopmentInstructionSets is { Length: > 0 } instructions) profile = new(profile?.Family, instructions);
            return new AdaptationReleasedImplementation(system.SystemId, SoftwareProductLine.DevelopmentLanguage(tech, system), profile);
        }).ToArray();
        var quote = ProjectAdaptationRules.QuotePostReleaseAdaptation(matrix, language,
            tech.EngineVersionId ?? tech.EngineId, targetId, existing,
            SoftwareAdaptationModules(release.Plan, size), personMonthRate, target.Target.IndependentTeamSize,
            portability: portability, signedImplementations: implementations);
        if (!quote.CanStart || quote.LaborCost > long.MaxValue) return (quote, 0, 0, null);
        int month = _calendar.MonthOf(BusinessDay);
        double days = Math.Ceiling(quote.Months * (_calendar.Start(month + 1) - _calendar.Start(month)));
        return double.IsFinite(days) && days > 0 && days <= int.MaxValue - BusinessDay
            ? (quote, (int)days, (long)decimal.Ceiling(quote.LaborCost), route) : (quote, 0, 0, null);
    }

    internal bool TryAdaptReleasedSoftware(SoftwareRelease release, IAdaptationMatrix matrix,
        SoftwareAdaptationTarget target, AdaptationProjectSize size, decimal personMonthRate)
    {
        if (release?.ProductLine is not { Retired: false } || !_software.Library.Contains(release) || SoftwareUpdateReserved(release) || personMonthRate < 0 ||
            IndustryServiceLifeSoftwareEnded(release.Plan.DesktopId)) return false;
        var port = QuoteReleasedSoftwarePort(release, matrix, target, size, personMonthRate);
        if (port.Days == 0) return false;
        var work = new SoftwareMaintenanceWork(System: port.Route);
        // Reserve first so a failed reservation can never charge the player.
        if (!ScheduleSoftwareMaintenance(release, SoftwareUpdate.AdaptSystem, port.Days, work)) return false;
        if (port.Cost == 0 || _res.SpendMoney(port.Cost, "software_production", release.Plan.Name, "software.line.adaptation_cost")) return true;
        release.ProductLine.Work = null;
        release.Maintenance = SoftwareUpdate.None;
        release.MaintenanceDue = 0;
        release.F06MaintenancePersonDays = null;
        return false;
    }

    internal bool TryUpdateReleasedSoftware(SoftwareRelease release, SoftwareUpdate kind, SoftwareMaintenanceWork work, int days)
    {
        if (release?.ProductLine is { Retired: false } && work?.System is { } system)
        {
            var language = SoftwareDevelopmentCoverage(release.Plan.ProductLine, [system]).GetValueOrDefault(system.SystemId);
            if (language == null) return false;
            work = work with { System = SignSoftwareDevelopment(system, language, ProductResearchCompany) };
        }
        return release?.ProductLine is { Retired: false } &&
            kind is (SoftwareUpdate.Compatibility or SoftwareUpdate.FormatCompatibility or SoftwareUpdate.HardwareOptimization) &&
            (work?.System == null || FixF10OsPermission(work.System) >= release.Plan.ProductLine.RequiredSystemPermission) &&
            !IndustryServiceLifeSoftwareEnded(release.Plan.DesktopId) && ScheduleSoftwareMaintenance(release, kind, days, work);
    }

    internal bool TryPublishSoftwareMajor(SoftwareRelease release, int upgradePrice, int contentThreshold, double recovery,
        int mediaRating, string newFormat = null)
    {
        if (release?.ProductLine is not { Retired: false } || SoftwareUpdateReserved(release) || !_software.Library.Contains(release) ||
            IndustryServiceLifeSoftwareEnded(release.Plan.DesktopId) || !CanScheduleTechSoftwareUpdate(release, SoftwareUpdate.Content) ||
            !SoftwareDevelopmentEntitled(release.Plan.ProductLine, release.ProductLine.SupportedSystems) || (upgradePrice != 0 && release.Plan.Mode != SoftwareMode.Buyout) ||
            !SoftwareProductLine.CanPublishMajorVersion(release, checked(GameMonth + 1), upgradePrice, contentThreshold, recovery, mediaRating) ||
            !FixF02PrepareSoftwareUpdate(release, major: true) ||
            !SoftwareProductLine.PublishMajorVersion(release, checked(GameMonth + 1), upgradePrice, contentThreshold, recovery, mediaRating, newFormat)) return false;
        // Numeric §5.3: use the shared studio reputation scale for media results.
        _devMgr.PlayerTrust = Math.Clamp(_devMgr.PlayerTrust + (release.Rating - 50) * .3f, 10, 100);
        return true;
    }

    internal bool TryStopSoftwareMaintenance(SoftwareRelease release, float reputationLoss)
    {
        if (!float.IsFinite(reputationLoss) || reputationLoss < 0 || !PreviewF09StopSoftwareMaintenance(release).CanApply ||
            !SoftwareProductLine.StopMaintenance(release, BusinessDay)) return false;
        _devMgr.PlayerTrust = Math.Max(10, _devMgr.PlayerTrust - reputationLoss);
        return true;
    }

    internal IEnumerable<(string OwnerId, SoftwareRelease Release)> SoftwareMarketCatalog() =>
        _software.Library.Where(r => r.ProductLine != null).Select(r => ("0", r)).Concat(
            RivalSoftwareReleases().Where(r => r.Release.ProductLine != null).Select(r => (r.CompanyId, r.Release)));

    internal SoftwareRegionalDemand ReadSoftwareDemand(SoftwareMarketSegment segment, int month, double adoption,
        double replacements, double organizations, int monthsSinceSupportEnded = 0, string incumbent = null, int monthsUsed = 0)
    {
        var hardware = ReadHardwareSystemMarket(segment.System.SystemId, segment.System.MajorVersion, segment.Region, month, segment.Form);
        return new(segment, hardware.ActiveUnits, hardware.NewUnits, adoption, replacements, organizations,
            hardware.MeanPerformance, monthsSinceSupportEnded, incumbent, monthsUsed);
    }

    internal SoftwareMarketProduct WithSoftwareChannels(string ownerId, string homeRegion, int month, SoftwareMarketProduct offer)
    {
        int salesMonth = Math.Max(0, month - 1);
        var cache = new Dictionary<(SoftwareSystemSupport, string, MarketDeviceForm?), IReadOnlyList<SoftwareChannel>>();
        return offer with
        {
            OpenRegions = RegionalMarket.Regions.Where(region =>
                MarketChannelOpen(ownerId, MarketChannelKind.Software, region, month, homeRegion)).ToHashSet(StringComparer.Ordinal),
            Channels = (system, region, form) =>
            {
                var key = (system, region, form);
                if (!cache.TryGetValue(key, out var channels))
                {
                    var prior = offer.Release.ProductLine.Regions.GetValueOrDefault(region)?.Systems
                        .Find(row => row.System == system && row.Form == form)?.Account.PreviousChannels.FirstOrDefault();
                    SoftwareChannelChoice? choice = offer.Release.Plan.Mode != SoftwareMode.Subscription ? null : prior?.Kind switch
                    {
                        SoftwareChannelKind.Store => SoftwareChannelChoice.Store,
                        SoftwareChannelKind.Direct => SoftwareChannelChoice.Direct,
                        _ => null
                    };
                    channels = SettlementSoftwareChannels(offer.Release, system, region, salesMonth, ownerId, form, choice);
                    var studio = ownerId == SoftwarePlayerOwner ? null : RivalSoftwareOwner(offer.Release);
                    channels = B03FilterSoftwareStoreChannels(offer.Release, channels, ownerId, studio, salesMonth);
                    cache.Add(key, channels);
                }
                return channels;
            },
            B06HardwareCompatibility = (system, hardware) => B06SoftwareCanRunOnHardware(offer.Release, system, hardware),
            B06Runtime = (system, hardware, performance, memory) => B06SoftwareRuntime(offer.Release, system, hardware, month, performance, memory),
            Deal = SoftwareRegionalDeal(offer.Release),
            FirstSalesDay = _calendar.Start(Math.Max(0, month - 1)) + 1,
            LastSalesDay = _calendar.Start(month)
        };
    }

    internal string GetSoftwareFormatStandard(SoftwareCategory category) =>
        _software.RegionalMarket.Standards.Find(x => x.Category == (int)category)?.FormatId;

    internal IEnumerable<string> SoftwareLanguageAdoptions() => SoftwareMarketCatalog()
        .Select(x => x.Release.Plan.ProductLine.LanguageId);

    internal IEnumerable<SoftwareRelease> SoftwareSystemApplications(string system, int majorVersion) => SoftwareMarketCatalog()
        .Select(x => x.Release).Where(r => !r.ProductLine.Retired && SoftwareCanRunOn(r, new(system, majorVersion)));

    internal bool TrySignSoftwareBatch(SoftwareRelease release, SoftwareBatchTerms terms, int month)
    {
        string format = _software.RegionalMarket.Standards.Find(x => x.Category == release.Plan.Genre)?.FormatId;
        return SoftwareBatchContracts.TrySign(release, terms, format, month, SoftwareCanRunOn);
    }

    // MarketDemand: one shared market including player and rival releases. The caller supplies the
    // installed-base cohorts, category adoption, regional channel availability and replacement demand.
    internal SoftwareMarketMonth CloseSoftwareProductLineMonth(int month, IEnumerable<SoftwareRegionalDemand> demand,
        IEnumerable<SoftwareMarketProduct> products, SoftwareRegionalSalesPolicy policy,
        Func<SoftwareRelease, SoftwareBatchTerms, SoftwareBatchTerms> renew)
    {
        var market = _software.RegionalMarket;
        if (month <= market.LastSettledMonth) return new(Array.Empty<SoftwareRetailReceipt>(), market.Standards, Array.Empty<SoftwareOrganizationInterest>());
        var available = products.ToArray();
        var cohorts = demand.ToArray();
        foreach (var product in available.Where(p => p.Release.ProductLine is { HardwareBaseline: <= 0 }))
        {
            var compatible = cohorts.Where(c => SoftwareRegionalSales.Eligible(product, c.Segment, SoftwareCanRunOn) && c.MainHardwarePerformance > 0).ToArray();
            double devices = compatible.Sum(c => c.InstalledDevices);
            if (devices > 0) product.Release.ProductLine.HardwareBaseline =
                compatible.Sum(c => c.InstalledDevices * c.MainHardwarePerformance) / devices;
        }
        var player = new HashSet<SoftwareRelease>(_software.Library);
        var closing = SoftwareMonthReleases(month, available);
        SettleSoftwareContracts(closing, month, renew);
        var procurementFormats = market.Standards.ToDictionary(x => x.Category, x => x.FormatId);
        var result = SoftwareRegionalSales.B04Close(market, CalendarYearAt(month), month % 12 + 1, month, cohorts, available,
            policy, SoftwareCanRunOn, updateStandards: false, householdManaged: DynamicMarketMonth is not { Retail: not null } active || active.Month != month ? null :
                (region, release) => DmRetailManaged(region, DmSoftwareSku(release)));
        result = result with { Retail = B04SoftwareAudience.B04CapOrders(DmSoftwareOrders(month, cohorts, available, result.Retail), closing) };
        var duplicates = B04SoftwareAudience.B04SettleMigrations(result.Retail.ToArray(), closing);
        foreach (var interest in result.Organizations.GroupBy(i => (i.Release, Segment: i.Segment with { Device = null, B04ClientLanguage = null }))
            .Select(g => g.First() with { Segment = g.Key.Segment, Seats = g.Sum(i => i.Seats) }))
        {
            long seats = (long)Math.Floor(interest.Seats);
            if (seats <= 0) continue;
            var cohort = interest.Segment;
            string id = FormattableString.Invariant($"regional/{month}/{cohort.Region}/{cohort.Category}/{cohort.Buyer}/{cohort.System.SystemId}/{cohort.System.MajorVersion}/{cohort.FeatureBreadth}/{cohort.PriceBand}/{cohort.Form}");
            var terms = FixF09SoftwareBusiness.Terms(interest.Release, interest.Request, interest.PriceTier, id, seats) with { Form = cohort.Form };
            SoftwareBatchContracts.TrySign(interest.Release, terms, procurementFormats.GetValueOrDefault((int)cohort.Category), month, SoftwareCanRunOn);
        }
        SettleSoftwareContracts(closing, month, renew);
        var retail = result.Retail.ToLookup(sale => (sale.Release, sale.Region));
        OsProjects.LastAppStoreReceipts.Clear();
        int days = _calendar.Start(month) - _calendar.Start(Math.Max(0, month - 1));
        int salesMonth = Math.Max(0, month - 1);
        foreach (var release in closing)
        {
            var line = release.ProductLine;
            var product = available.FirstOrDefault(offer => offer.Release == release);
            bool isPlayer = player.Contains(release);
            string owner = isPlayer ? SoftwarePlayerOwner : RivalSoftwareOwner(release) is { } seller ? B04SoftwareChannelOwner(seller) : null;
            var contract = product?.Deal ?? SoftwareRegionalDeal(release);
            bool firstClose = line.Regions.Values.All(account => account.LastMonth < 0);
            long receipts = firstClose && line.DistributionContract?.Terms is { Deal: SoftwareDeal.Guarantee, Partner.Length: > 0 } funded
                ? funded.Advance : 0;
            int age = Math.Max(0, _calendar.Start(Math.Max(0, month - 1)) + 1 - release.Plan.LaunchDay);
            int onSaleDays = Math.Max(1, Math.Min(days, _calendar.Start(month) - release.Plan.LaunchDay + 1));
            long qualified = 0;
            var feedback = new B04SoftwareFeedback();
            foreach (string region in RegionalMarket.Regions)
            {
                if (!line.Regions.TryGetValue(region, out var account)) line.Regions.Add(region, account = new());
                double price = RegionalMarket.RegionalPrice(release.Plan.MonthlyPrice, product?.PriceTier ?? RegionalPriceTier.Parity);
                receipts += account.B04CloseRegion(release, month, onSaleDays, age, region, retail[(release, region)],
                    (system, form) => product?.Channels?.Invoke(system, region, form) ?? SettlementSoftwareChannels(release, system, region, salesMonth, owner, form),
                    owner, contract, price, policy.RetiredDemandRetention,
                    (recipient, amount) => CreditSoftwareTradingCash(recipient, amount, "software_channel", release.Plan.Name), out long entrants,
                    (form, units) => form is MarketDeviceForm.Computer || release.Plan.Platform == 2 && form == MarketDeviceForm.Mobile
                        ? AllocateSoftwareHostedCopies(release, owner, month, units) : new(0, 0),
                    FixF09SoftwareBusiness.TechnologyGap(release, available, region),
                    (gross, platform) => {
                        var studio = isPlayer ? null : RivalSoftwareOwner(release);
                        decimal tax = Math.Round(F21RetailTax(region, month, gross));
                        if (isPlayer || studio != null) F21RecordRetail(studio, gross, tax, platform, month);
                        return (long)tax;
                    },
                    (system, posting) => RecordSoftwareStorePosting(release, region, system, posting), duplicates, feedback,
                    (SoftwareCategory)release.Plan.Genre == SoftwareCategory.DeveloperTools &&
                        !DmRetailManaged(region, DmSoftwareSku(release)) ? null : this);
                if (contract?.Region == region) qualified += entrants;
            }
            feedback.B04Publish(release);
            B05CollectSoftwareContracts(release, month, isPlayer);
            receipts += CloseSoftwareSponsorship(release, _calendar.Start(month), age, onSaleDays, qualified);
            release.Active = line.ActiveRetailUsers = line.Regions.Values.Sum(account => (double)account.Active);
            if (line.Retired) line.DemandRetention *= policy.RetiredDemandRetention;
            if (receipts > 0) RecordSoftwareLineCash(release, month, receipts, isPlayer, "cashbook.software.remittance",
                FormattableString.Invariant($"retail/{month}"));
            long upgrades = B07SoftwareDistributionAllowed(release, month)
                ? line.Regions.Sum(entry => FixF10SoftwareUpgrades.Close(release, entry.Key, entry.Value, month)) : 0;
            line.RemainingUpgradeSeats = line.Regions.Values.Sum(a => FixF10SoftwareUpgrades.Eligible(a, line.MajorVersion));
            if (upgrades > 0) RecordSoftwareLineCash(release, month, upgrades, isPlayer, "software.line.upgrade_receipt",
                FormattableString.Invariant($"upgrade/{month}"));
            if (line.UnpaidBreachCharges > 0 && (player.Contains(release)
                ? _res.SpendMoney(line.UnpaidBreachCharges, "software_breach", release.Plan.Name, "software.line.contract_breach")
                : TryChargeRivalSoftwareRelease(release, line.UnpaidBreachCharges)))
                line.UnpaidBreachCharges = 0;
        }
        // Clear service liabilities only after the month's remittances have been credited.
        foreach (var release in closing)
        {
            long due = release.ServiceCosts - release.ServicePaid;
            long payment = player.Contains(release) ? (long)_res.AvailableForBank(due) :
                RivalSoftwareOwner(release) is { } debtor ? (long)Math.Min(due, Math.Max(0m, RivalResearchAvailableCash(debtor))) : 0;
            bool paid = payment > 0 && (player.Contains(release)
                ? _res.PostExactCorporateCash(-payment, "software_service", release.Plan.Name)
                : RivalSoftwareOwner(release) is { } owner && TrySpendRivalResearch(owner, payment, "software-service/" + release.Plan.DesktopId));
            release.B05SettleServiceBill(paid ? payment : 0);
            release.LastClose = release.Period;
            release.Period = new();
            release.LastTradeDay = Math.Max(release.LastTradeDay, BusinessDay);
            release.LastCloseMonth = month;
        }
        market.Standards = FixF10SoftwareAudience.Standards(market, Array.Empty<SoftwareRetailReceipt>(), available, month);
        return result with { Standards = market.Standards };
    }

    private SoftwareRelease[] SoftwareMonthReleases(int month, IEnumerable<SoftwareMarketProduct> products) =>
        products.Select(p => p.Release).Concat(_software.Library).Distinct()
            .Where(r => r.ProductLine != null && r.Plan.LaunchDay <= _calendar.Start(month)).ToArray();

    private void SettleSoftwareContracts(IEnumerable<SoftwareRelease> releases, int month,
        Func<SoftwareRelease, SoftwareBatchTerms, SoftwareBatchTerms> renew)
    {
        foreach (var release in releases)
        {
            var line = release.ProductLine;
            string format = _software.RegionalMarket.Standards.FirstOrDefault(x => x.Category == release.Plan.Genre)?.FormatId;
            foreach (var entry in SoftwareBatchContracts.Close(release, month, format, terms => renew?.Invoke(release, terms), SoftwareCanRunOn))
                line.UnpaidBreachCharges += entry.BreachCharge;
        }
    }

    private void RecordSoftwareLineCash(SoftwareRelease release, int month, long amount, bool player, string reason,
        string receipt, SoftwarePeriod target = null)
    {
        if (player) CreditSoftwareLine(release, month, amount, reason, target);
        else
        {
            amount -= PaySoftwareEngineRoyalty(release.Plan.ProductLine?.F07EngineDeal, amount, release.Plan.Name);
            CreditRivalSoftwareRelease(release, amount, receipt);
            (target ?? release.Period).Receipts += amount;
            release.Paid += amount;
        }
    }

    private void CreditSoftwareLine(SoftwareRelease release, int month, long amount, string reason, SoftwarePeriod target = null)
    {
        amount -= PaySoftwareEngineRoyalty(release.Plan.ProductLine?.F07EngineDeal, amount, release.Plan.Name);
        _res.EarnMoney(amount, "software", release.Plan.Name, reason, enjoinableShare: 1);
        _devMgr.TotalRevenue += amount;
        _devMgr.MonthlyRevenueLog.Add((month, release.Plan.Name, amount));
        (target ?? release.Period).Receipts += amount;
        release.Paid += amount;
    }
}
