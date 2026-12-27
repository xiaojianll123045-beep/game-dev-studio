using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private void SettleRegionalSoftwareMarket()
    {
        var market = _software.RegionalMarket;
        if (GameMonth <= market.LastSettledMonth) return;
#if DEBUG

#endif
        CloseSoftwareShelfAuctions(GameMonth);
        OpenRivalSoftwareStores(GameMonth);
        var released = SoftwareMarketCatalog().Where(entry => entry.Release.Plan.LaunchDay <= _calendar.Start(GameMonth)).ToArray();
#if DEBUG

#endif
        SettleSoftwarePreinstalls(released, GameMonth);
        RunRivalSoftwareImporters(released);
        var products = released.Select(entry =>
        {
            var release = entry.Release;
            FixF09SoftwareBusiness.ApplyOperatingChange(release, GameMonth);
            var studio = entry.OwnerId == "0" ? null : RivalSoftwareOwner(release);
            string home = studio == null ? HomeRegion : StudioOfficeRegion(studio) ?? HomeRegion;
            if (studio != null && release.Plan.Genre == (int)SoftwareCategory.BusinessManagement)
                MaintainRivalSoftwareCompliance(release, entry.OwnerId, home, GameMonth);
            double reputation = Math.Clamp(studio?.Reputation ?? _devMgr.PlayerTrust, 0, 100);
            double fairPrice = 44 * F11SuiteValue(release); // Shared expected-spend benchmark, not a monthly invoice.
            bool engineActive = B07EnsureSoftwareEngine(release.Plan, GameMonth, 1, studio);
            var listing = new SoftwareMarketProduct(release, fairPrice, 0, 100 * SoftwareMarket.CustomerApproval(release), reputation,
                studio == null || studio.IsOperating ? 1 : 0, release.ProductLine.Retired ? 0 : 1 + .25 * (int)release.F09Support,
                0, 0, 1, release.Plan.ProductLine.RegionalPrice, CanSell: engineActive && (entry.OwnerId != "0" || IndustryServiceLifeAcceptsOrders(release.Plan.DesktopId)));
            return WithSoftwareChannels(entry.OwnerId, home, GameMonth, listing);
        }).ToArray();
#if DEBUG

#endif
        int year = CalendarYearAt(GameMonth);
        int monthOfYear = GameMonth % 12 + 1;
        var ratings = market.CategoryRatings;
        SoftwareBatchTerms Renew(SoftwareRelease release, SoftwareBatchTerms terms)
        {
            var listing = products.FirstOrDefault(p => p.Release == release && p.CanSell && p.VendorSurvival > 0 &&
                p.OpenRegions.Contains(terms.Region));
            if (listing == null) return null;
            string format = market.Standards.FirstOrDefault(x => x.Category == release.Plan.Genre)?.FormatId;
            return B05SoftwareContracts.B05RenewalQuote(listing, terms, year, GameMonth, format);
        }
        var closing = SoftwareMonthReleases(GameMonth, products);
        SettleSoftwareContracts(closing, GameMonth, Renew);
        bool settledBusiness = DynamicMarketMonth != null && DmBusinessCloseMonth(products);
        foreach (var category in products.GroupBy(offer => offer.Release.Plan.Genre))
        {
            double score = category.Average(offer => offer.Release.Rating);
            ratings[category.Key] = .90 * ratings.GetValueOrDefault(category.Key, 50) + .10 * score;
        }
        var catalog = products.Select(p => p.Release).ToArray();
        foreach (var release in catalog) FixF10SoftwareAudience.InitializeCustomers(release, GameMonth);
#if DEBUG

#endif
        bool readMemory = catalog.Any(release => release.Plan.ProductLine.MinimumMemoryMb > 0);
        var shipments = RegionalMarket.Regions.SelectMany(region => B04RegionalSoftwareDevices(region, GameMonth, readMemory))
            .Where(device => device.B04System.SystemId != null && device.B04Active > 0)
            .ToLookup(device => (device.B04Region, device.B04System));
#if DEBUG

#endif
        var offersByRelease = products.ToDictionary(product => product.Release);
        var introductions = catalog.GroupBy(release => (SoftwareCategory)release.Plan.Genre)
            .ToDictionary(group => group.Key, group => group.Min(release => _calendar.MonthOf(release.Plan.LaunchDay)));
        var connectedByRegion = RegionalMarket.Regions.ToDictionary(region => region, region => FixF10ConnectedShare(region, GameMonth));
        var balance = FixF10SoftwareBalance.Current;
        var demands = new List<SoftwareRegionalDemand>();
        foreach (var group in catalog.SelectMany(r => SoftwareRuntimeTargets(r).Select(s => (Release: r, System: s)))
            .GroupBy(e => (Category: (SoftwareCategory)e.Release.Plan.Genre, e.System)))
        {
            var releases = group.Select(e => e.Release).ToArray();
            bool b06CheckDeviceCompatibility = OsProjects.FindProduct(group.Key.System.SystemId) != null &&
                releases.Any(release => !release.ProductLine.SupportedSystems.Contains(group.Key.System));
            var offers = releases.Select(release => offersByRelease[release]).ToArray();
            int ended = OsProjects.FindProduct(group.Key.System.SystemId)?.FindVersion(group.Key.System.MajorVersion)?.SupportEndedMonth ?? GameMonth;
            foreach (string region in RegionalMarket.Regions)
            foreach (var devicesOfForm in shipments[(region, group.Key.System)].GroupBy(device => device.B04Form))
            {
                double adoption = B04SoftwareAdoption(group.Key.Category, region, GameMonth, ratings[(int)group.Key.Category], introductions[group.Key.Category]);
                double connected = group.Key.Category == SoftwareCategory.Communications ? connectedByRegion[region] : 1;
                var form = devicesOfForm.Key;
                var batches = devicesOfForm.GroupBy(device => new FixF10DeviceSpecs(device.B04Performance, device.B04MemoryMb)
                    { B06HardwareId = b06CheckDeviceCompatibility ? device.B06HardwareId : null })
                    .Select(g => (Specs: g.Key, Active: connected * g.Sum(device => device.B04Active),
                        New: connected * g.Sum(device => Math.Min(device.B04New, device.B04Active)))).Where(d => d.Active > 0).ToArray();
                if (batches.Length == 0) continue;
                double active = batches.Sum(d => d.Active);
                double newDevices = batches.Sum(d => d.New);
                double preinstalled = releases.SelectMany(r => r.ProductLine.PreinstallContracts).Where(c => c.LastMonth == GameMonth &&
                    c.Terms.Region == region && c.Terms.System == group.Key.System).Sum(c =>
                        (c.LastCoveredByForm.Count == 0 && form == MarketSystemForm(c.Terms.System.SystemId, MarketDeviceForm.Computer)
                            ? c.LastCovered : c.LastCoveredByForm.GetValueOrDefault(form)) * connected);
                double newRetailShare = newDevices > 0 ? Math.Clamp(1 - preinstalled / newDevices, 0, 1) : 0;
                double orgAdoption = adoption > 0 && SoftwareProductLine.InstitutionalCategory(group.Key.Category)
                    ? Math.Max(adoption, balance.InstitutionalAdoption) : adoption;
                var customers = releases.Select(r => (Release: r, Users: r.ProductLine.Regions.GetValueOrDefault(region)?.CustomerGroup(group.Key.System, form)))
                    .Where(row => row.Users is { Active: > 0 }).ToArray();
                (MarketBuyer Buyer, double Share)[] buyers = group.Key.Category switch
                {
                    SoftwareCategory.DeveloperTools => [(MarketBuyer.Developer, .8), (MarketBuyer.SmallBusiness, .2)],
                    SoftwareCategory.Office or SoftwareCategory.BusinessManagement => [(MarketBuyer.SoftwarePersonal, .25), (MarketBuyer.SmallBusiness, .35), (MarketBuyer.LargeBusiness, .25), (MarketBuyer.Institution, .15)],
                    _ => [(MarketBuyer.SoftwarePersonal, .85), (MarketBuyer.SmallBusiness, .10), (MarketBuyer.Institution, .05)]
                };
                int unsupported = Math.Max(0, GameMonth - ended);
                (B04ToolLanguage Language, double Share)[] languageMix = group.Key.Category == SoftwareCategory.DeveloperTools
                    ? B04DeveloperLanguages(region, group.Key.System.SystemId, year) : [(null, 1)];
                foreach (var (buyer, buyerShare) in buyers)
                foreach (var (language, languageShare) in languageMix)
                {
                    double share = buyerShare * languageShare;
                    var compatibleCustomers = customers.Where(customer => B04SoftwareTools.B04Supports(customer.Release.Plan.ProductLine, language))
                        .Select(customer => (customer.Release, customer.Users, InLanguage: customer.Users.Active *
                            B04CustomerLanguageShare(customer.Release, language, languageShare, languageMix))).ToArray();
                    double userCount = compatibleCustomers.Sum(row => row.InLanguage);
                    if (FixF09SoftwareBusiness.Rules.Buyers.TryGetValue(buyer, out var profile))
                    {
                        // Existing B05 contracts and OEM installs remain on their own books.
                        if (settledBusiness) continue;
                        double procurement = FixF09SoftwareBusiness.UncoveredSeats(active * orgAdoption, buyerShare,
                            buyer, region, group.Key.System, releases.SelectMany(r => r.ProductLine.Contracts), GameMonth, form,
                            active / shipments[(region, group.Key.System)].Sum(device => connected * device.B04Active)) *
                            Math.Clamp(EconomyDemand(region), 0, 2) / FixF09SoftwareBusiness.Rules.EnterpriseReplacementMonths;
                        foreach (var batch in batches)
                            demands.Add(new(new SoftwareMarketSegment(region, group.Key.Category, buyer, group.Key.System,
                                profile.FeatureBreadth, profile.PriceBand, form) { Device = batch.Specs, B04ClientLanguage = language },
                                0, 0, orgAdoption, 0, procurement * languageShare * (batch.Active / active), batch.Specs.Performance, unsupported)
                            { UsesObservedAdoption = true });
                        continue;
                    }
                    foreach (var batch in batches)
                    {
                        var template = new SoftwareMarketSegment(region, group.Key.Category, buyer, group.Key.System, 0, 0, form)
                        { Device = batch.Specs, B04ClientLanguage = language };
                        var positions = B04SoftwareDemand.B04Positions(offers, template, SoftwareCanRunOn);
                        if (positions.Length == 0) continue;
                        double quota = share / positions.Length;
                        foreach (var (breadth, priceBand) in positions)
                        {
                            double previous = Math.Min(batch.Active, userCount / languageShare * (batch.Active / active));
                            var segment = template with { FeatureBreadth = breadth, PriceBand = priceBand };
                            demands.Add(new(segment, Math.Max(0, batch.Active - batch.New - previous) * quota / balance.ReplacementMonths,
                                batch.New * quota * adoption * newRetailShare, adoption, 0, 0, batch.Specs.Performance, unsupported)
                            { UsesObservedAdoption = true });
                            if (adoption <= 0 || userCount <= 0) continue;
                            foreach (var customer in compatibleCustomers)
                            {
                                string previousId = customer.Release.Plan.DesktopId;
                                double replacements = Math.Min(previous, batch.Active * adoption) * (customer.InLanguage / userCount) * quota / balance.ReplacementMonths;
                                demands.Add(new(segment with { PreviousProduct = previousId }, 0, 0, adoption, replacements, 0,
                                    batch.Specs.Performance, unsupported, previousId, customer.Users.MonthsUsed(GameMonth))
                                { PreviousFormat = customer.Release.Plan.ProductLine.FormatId, UsesObservedAdoption = true });
                            }
                        }
                    }
                }
            }
        }
        CloseSoftwareProductLineMonth(GameMonth, demands, products, new(50, .90, 10), Renew);
#if DEBUG

#endif
        PlanRivalSoftwareShelfBids(GameMonth);
    }

    internal double B04SoftwareAdoption(SoftwareCategory category, string region, int month, double rating, int? firstMarketMonth = null) =>
        RegionalMarket.Regions.Contains(region) && SoftwareCategoryReady(category)
            ? SoftwareProductLine.AdoptionSince(category, month - (firstMarketMonth ?? month), rating) : 0;

    private Dictionary<(string Region, int Form), double> QuoteRegionalOsDemand() => Empire.Markets
        .SelectMany(area => area.Value.ReplacementDemand.Select((units, form) => (Region: area.Key, Form: form, Units: units)))
        .Where(row => row.Units > 0).ToDictionary(row => (row.Region, row.Form), row => row.Units);

    private void SettleRegionalOsMarket(Dictionary<(string Region, int Form), double> quotas = null)
    {
        quotas ??= QuoteRegionalOsDemand();
        if (DynamicMarketMonth != null && TryCloseDmRetailOs(GameMonth, quotas)) return;
        SettleF12OsDemand(quotas);
    }
}
