using System;
using System.Collections.Generic;
using System.Linq;

internal sealed record HardwareEntryClaim(string Region, int Units, int Limit, long Cents, long Budget);

internal sealed record HardwareEntryAnalysis(string Region, int Month, int ObservedStockoutUnits, int ReachableEstimate,
    int UnstressedOpportunity, long AlternativeSupply, int Capacity, int Founders, decimal MonthlyCost, decimal UnitContribution,
    decimal Upfront, int LeadMonths, decimal BatchCash, decimal PaybackHeadroom, decimal StartupCash, decimal Capital, decimal MonthlySurplus, bool Viable,
    int StaffedCapacity, int AssemblyCapacity, int FoundryCapacity, int WaferCapacity, int PackagingCapacity, int BatchUnits,
    string Supplier, decimal BatchInvoice, decimal BatchDuty, decimal BatchFreight, decimal BatchVat, int FoundryArrivalLead,
    int RequestedServiceClose, int? PublishedServiceClose, double OnsiteMultiplier)
{
    public IndustryDevice Device { get; init; }
    public HardwareEntryClaim[] Claims { get; init; } = [];
    public string FirstModel { get; init; }
    public decimal BatchPreloadCharge { get; init; }
    public HardwareEntryPreloadClaim[] PreloadClaims { get; init; } = [];
    public bool NoExecutablePreload { get; init; }
    public decimal PreparationCash { get; init; }
    public string PreparationSystem { get; init; }
    public int? PreparationMajor { get; init; }
    public string PreparationBlocker { get; init; }
    public bool SupplyGap => AlternativeSupply == 0 && ReachableEstimate > 0;
}

internal sealed record HardwareEntryPreloadClaim(string Region, string System, int Major, string Channel,
    int Units, decimal Invoice, int FirstSaleMonth);

internal static class HardwareEntryEconomics
{
    internal static int StressDemand(double trialOpportunity) => (int)Math.Floor(Math.Max(0, trialOpportunity) * .75);

    internal static int BatchUnits(int reachable, long alternatives, int staffed, int supplied) =>
        (int)Math.Min(Math.Max(0, reachable - alternatives), Math.Min(staffed, supplied));

    internal static (decimal Surplus, decimal Cash, bool Viable) Assess(int units, decimal batchContribution,
        decimal monthly, decimal upfront, decimal batchCash, int lead, decimal capital)
    {
        if (units <= 0) return (0, 0, false);
        decimal surplus = batchContribution - monthly;
        decimal cash = upfront + (lead + 1) * (monthly + batchCash);
        // Require a positive steady-state spread and payback within two years after first delivery.
        return (surplus, cash, cash <= capital && surplus > 0 && 24 * surplus >= upfront + lead * monthly);
    }
}

public partial class GameManager
{
    private const string HardwareTrialSku = "venture/hardware/trial";
    private sealed record HardwareVentureCandidate(HardwareEntryAnalysis Analysis, TalentApplicant[] People,
        StudioOfficeOrder Office, IndustryHardwareBlueprint Design, double Performance, double Knowledge, string Maker,
        HardwarePreparationQuote Preparation = null);
    private sealed record HardwareEntryPreload(IndustryHardwarePreload Image, OsChannelQuote Quote, PressureMarketKey Market);

    private string NextHardwareVentureMaker()
    {
        string name = $"{EmpireKind.Hardware} Works {Population.Serial + 1}";
        while (Industry.CompanyRegister.Find(IndustryReplay.StudioKey(name)) >= 0 ||
            _competitor.Studios.Exists(s => s.Name == name) || Population.Archive.Any(c => c.Name == name)) name += " II";
        return name;
    }

    private HardwareEntryPreload QuoteHardwareEntryPreload(IndustryHardwareBlueprint board, string owner,
        string hardware, string region, int admissionMonth, int firstSaleMonth, decimal capital, double margin)
    {
        var market = new PressureMarketKey(region, MarketForm(board.Form).ToString(), "system");
        var target = OsTargetFromBlueprint(hardware, board);
        var placement = F24ShipmentPreload(owner, hardware, market, board.Preload);
        var routes = from system in OsProjects.Products
                     from version in system.Versions
                     where (version.SupportEndedMonth ?? int.MaxValue) > firstSaleMonth &&
                           (version.ScheduledSupportEndMonth ?? int.MaxValue) > firstSaleMonth &&
                           FindSdkListing(SystemSdkTarget(system.Id, version.Major)) is { SalesEnded: false }
                     from channel in OsBuyerChannels(MarketBuyer.Manufacturer)
                     where channel is OsDistributionChannel.FirstPartyPreinstall or OsDistributionChannel.Oem
                     where placement == null || placement.HardwareTargetId == hardware && placement.SystemId == system.Id &&
                           placement.MajorVersion == version.Major && placement.Channel == channel
                     let quote = channel == OsDistributionChannel.Oem
                         ? QuoteOsOemAgreement(system.Id, version.Major, hardware, owner, market, admissionMonth, board)
                         : QuoteOsChannel(system, version.Major, hardware, owner, channel, market, admissionMonth, board)
                     where quote != null && (quote.Contract?.EndMonth ?? quote.EndsMonth ?? int.MaxValue) > firstSaleMonth
                     where channel != OsDistributionChannel.Oem || quote.Contract != null || quote.SpecialAccess ||
                           firstSaleMonth - admissionMonth < FixF12OsRules.Balance.OemAgreementMonths
                     let invoice = RivalShipmentPreloadInvoice(target, system, quote, channel, market, capital, margin)
                     where invoice.HasValue
                     orderby invoice, system.Id, version.Major descending, channel
                     select new HardwareEntryPreload(new(system.Id, version.Major, hardware, channel), quote, market);
        return routes.FirstOrDefault();
    }

    internal IReadOnlyList<HardwareEntryAnalysis> ReadHardwareEntryAnalysis(string region = null, double trialMarketing = 0) =>
        HardwareVentureCandidates(GameMonth, region, Math.Clamp(double.IsFinite(trialMarketing) ? trialMarketing : 0, 0, PopRules.SeedCash))
            .Select(c => c.Analysis).ToArray();

    private static IndustryHardwareQuote ApplyHardwareEntryOpeningSupply(IndustryHardwareQuote quote, OpeningRegion opening) =>
        opening is { ChipCostFactor: > 1 } ? quote with {
            OutsourcedBom = quote.OutsourcedBom * opening.ChipCostFactor,
            FoundryInvoice = quote.FoundryInvoice * opening.ChipCostFactor
        } : quote;

    private (decimal Invoice, decimal Duty, decimal Freight, decimal Vat, decimal PortFee, int ArrivalLead) QuoteHardwareEntryBatch(
        IndustryHardwareProduct product, RegionalFoundry supplier, IndustryHardwareQuote regionalQuote,
        string region, OpeningRegion opening, int units)
    {
        decimal spot = SiliconSpotPrice(product, supplier, (decimal)(regionalQuote.FoundryInvoice * supplier.PriceFactor));
        decimal unit = F21FoundryUnit(supplier.Region, spot, F21SpotForeignUnit(supplier.Region, region, spot, GameMonth), GameMonth);
        decimal invoice = units * unit;
        var (duty, freight) = FoundryLanding(region, supplier.Region, invoice, product.Blueprint, true);
        var (portFee, portLead) = FoundryPort(product, supplier, GameMonth);
        int arrivalLead = supplier.LeadMonths + FoundryEmbargoDelay + (opening?.ExtraChipMonths ?? 0) + portLead;
        return (invoice, duty, freight, F21InputVat(region, supplier.Region, invoice, duty), portFee, arrivalLead);
    }

    private IEnumerable<HardwareVentureCandidate> HardwareVentureCandidates(int observed, string region = null,
        double trialMarketing = 0, Action<string, string> skipped = null, decimal? committedCapital = null, bool allDevices = false, long[] founderIds = null,
        bool requireFirstModelPreload = true, int? admissionMonth = null)
    {
        // A signed roster must be rechecked in full, even if the local ranking has changed.
        string maker = requireFirstModelPreload ? NextHardwareVentureMaker() : null;
        int launch = admissionMonth ?? (observed < GameMonth ? GameMonth : GameMonth + 1);
        var home = HardwareFormCandidates(false, observed, region, trialMarketing, skipped, committedCapital, allDevices, founderIds, maker, launch);
        var pc = HardwareFormCandidates(true, observed, region, trialMarketing, null, committedCapital, allDevices, founderIds, maker, launch);
        if (allDevices) return home.Concat(pc);
        return home.Concat(pc).GroupBy(c => c.Analysis.Region, StringComparer.Ordinal)
            .Select(g => g.OrderByDescending(c => c.Analysis.Viable).ThenByDescending(c => c.Analysis.SupplyGap)
                .ThenByDescending(c => c.Analysis.MonthlySurplus).ThenBy(c => c.Analysis.StartupCash).First());
    }

    private IEnumerable<HardwareVentureCandidate> HardwareFormCandidates(bool desktop, int observed, string region,
        double trialMarketing, Action<string, string> skipped, decimal? committedCapital, bool allDevices, long[] founderIds,
        string maker, int admissionMonth)
    {
        var device = desktop ? IndustryDevice.Desktop : IndustryDevice.Home;
#if DEBUG
        bool trace = allDevices && Godot.OS.GetEnvironment("GDT_HARDWARE_ENTRY_MONTHLY_TRACE") == "1";
        void Log(string area, string stage, object facts = null)
        {
            if (trace) Godot.GD.Print("HARDWARE_ENTRY_MONTHLY " + System.Text.Json.JsonSerializer.Serialize(new {
                Month = GameMonth, Observed = observed, Seed = ReplayStreams?.Seed, Region = area,
                Device = device.ToString(), Stage = stage, SignedRoster = founderIds != null, Facts = facts
            }));
        }
#endif
        if (!HasIndustryCampaign || observed < 1 || MarketPeriodAt(observed) is not {} period) {
            skipped?.Invoke(null, "market_period_unavailable");
#if DEBUG
            Log(region, "market_period_unavailable");
#endif
            yield break;
        }
        if (desktop && !WorldTechnology.IsAvailable("computer.business")) {
#if DEBUG
            Log(region, "desktop_technology_unavailable");
#endif
            yield break;
        }
        var prototype = new IndustryRivalFirm { Name = HardwareTrialSku, Type = "silicon", Asset = "hardware", ModelQuarter = RivalQuarter,
            Sdk = .65, EntrantKey = desktop ? 4 : 2, Price = IndustryHardwareDesign.Envelope(device).Price };
        var board = RivalReferenceBlueprint(prototype, WorldTechnology.IsAvailable, desktop) with {
            Asic = false, Chiplet = false, Binning = false, Price = prototype.Price };
        if (desktop) {
            if (!OfficeComputerCatalog.Data.Valid(board.OfficeBuild, WorldTechnology.IsAvailable)) {
#if DEBUG
                Log(region, "reference_desktop_build_unavailable");
#endif
                yield break;
            }
            board = QualifyGeneralPurposeRivalModel(prototype, board);
            if (board == null || !RivalCatalogMaskReady(prototype, board)) {
#if DEBUG
                Log(region, "reference_desktop_mask_unavailable");
#endif
                yield break;
            }
        }
        if (!RivalProductReady(board)) {
            skipped?.Invoke(null, "reference_product_not_ready");
#if DEBUG
            Log(region, "reference_product_not_ready");
#endif
            yield break;
        }
        if (!MaskFits(board)) {
            skipped?.Invoke(null, "reference_mask_unfit");
#if DEBUG
            Log(region, "reference_mask_unfit");
#endif
            yield break;
        }
        if (HardwareSegment(board) != 0) {
            skipped?.Invoke(null, "reference_not_console_segment");
#if DEBUG
            Log(region, "reference_not_console_segment");
#endif
            yield break;
        }
        var quote = RivalBoardQuote(prototype, board);
        if (quote.ThermalBlocked || quote.VolumeBlocked || quote.Foundry is not { GoodPerWafer: > 0 }) {
            string reason = quote.ThermalBlocked ? "reference_thermal_block" : quote.VolumeBlocked
                ? "reference_volume_block" : "reference_foundry_unavailable";
            skipped?.Invoke(null, reason);
#if DEBUG
            Log(region, reason);
#endif
            yield break;
        }
        var baseOffer = HardwareConsumerOffer(HardwareTrialSku, board, quote, RivalBoardLimits(prototype, board), 0, 0);
        string firstModel = maker == null ? null : RivalMarketModelId(maker, admissionMonth / 3);
        string ownerId = maker == null ? HardwareTrialSku : RivalTechCompany(maker);
        bool requirePreload = firstModel != null && ConsoleDevice(board.Form);
        bool allowPreparation = requirePreload && allDevices && HardwarePreparationEnabled;
        double preloadMargin = board.Price * (1 - CompetitorConfig.Value.SafeMargin) - RivalProductionInvoice(prototype, board);
        var prototypeProduct = new IndustryHardwareProduct { Blueprint = board };
        double load = B08FoundryLoad(quote.Foundry);
        var supplier = SpotFoundry(board, GameMonth, b08Load: load);
        int form = DistributionForm(board.Form);
        var rivals = MarketRivals.Firms.Where(RivalRetailVendor).Where(f => f.Manufacturing != null).ToArray();
        bool SameForm(IndustryHardwareProduct p) => p.Blueprint != null && HardwareSegment(p.Blueprint) == 0 && DistributionForm(p.Blueprint.Form) == form;
        var playerModels = Hardware.Products.Where(SameForm).ToArray();
        var applicants = Recruitment.ActiveJobseekers(GameMonth).Where(p =>
            (p.Domain == TalentMarketDomain.Hardware || allowPreparation && p.Domain == TalentMarketDomain.Systems) &&
            !MarketRivals.Scientists.Any(s => s.MarketPersonId == p.Id) &&
            (ApplicantCovenant(p, GameMonth) is not {} term || term.Until >= 0 && term.Until <= GameMonth)).ToLookup(CareerApplicantRegion);
        decimal capital = committedCapital ?? Math.Min(PopRules.SeedCash, Math.Max(0, F22PoolRemaining(CompanyEquityRound.Venture, observed)));
        foreach (var area in OpeningRegionalRules.Regions.Where(r => region == null || r.Id == region).OrderBy(r => r.Id, StringComparer.Ordinal)) {
            if (!Empire.Markets.TryGetValue(area.Id, out var market) || market.Books.LastOrDefault()?.Month != observed) {
                skipped?.Invoke(area.Id, "regional_household_book_unavailable");
#if DEBUG
                Log(area.Id, "regional_household_book_unavailable");
#endif
                continue;
            }
            var ranked = applicants[area.Id].OrderByDescending(p => p.Career?.Knowledge ?? 0).ThenBy(p => p.Id).DistinctBy(p => p.Id)
                .Select(p => p with { Salary = Math.Max(p.Salary, MarketWage(p, area.Id)) }).ToArray();
            var hardwareApplicants = ranked.Where(p => p.Domain == TalentMarketDomain.Hardware).ToArray();
            IEnumerable<TalentApplicant[]> teams;
            if (founderIds != null) {
                var local = ranked.ToDictionary(p => p.Id);
                if (founderIds.Length != PopRules.Founders || founderIds.Distinct().Count() != founderIds.Length ||
                    founderIds.Any(id => !local.ContainsKey(id))) {
#if DEBUG
                    if (trace) Log(area.Id, "signed_founders_unavailable", new { Requested = founderIds, Available = ranked.Length });
#endif
                    continue;
                }
                teams = [founderIds.Select(id => local[id]).ToArray()];
            } else if (allDevices) {
                teams = hardwareApplicants.Chunk(PopRules.Founders).Where(team => team.Length == PopRules.Founders);
                var systems = ranked.Where(p => p.Domain == TalentMarketDomain.Systems).ToArray();
                int seats = Math.Min(systems.Length, PopRules.Founders / 2);
                if (allowPreparation && seats > 0 && hardwareApplicants.Length >= PopRules.Founders - seats)
                    teams = teams.Append(hardwareApplicants.Take(PopRules.Founders - seats).Concat(systems.Take(seats)).ToArray());
#if DEBUG
                if (trace && !teams.Any()) Log(area.Id, "insufficient_founders", new { Available = ranked.Length, Required = PopRules.Founders });
#endif
            } else teams = [hardwareApplicants.Take(PopRules.Founders).ToArray()];
            foreach (var people in teams) {
            // Full performance specialist: hardware is the first of two divisions; no owned fab is assumed.
            int hardwareSeats = Math.Min((people.Length + 1) / 2, people.Count(p => p.Domain == TalentMarketDomain.Hardware));
            int staff = (int)Math.Floor(EmpireExploration.SplitStaff(hardwareSeats, PopRules.ExplorationQuota).Delivery *
                period.Rules.RivalMonthlyUnitsPerWorker * LegacyWaferCapacityFactor);
            var office = new AIStudio().QuoteOffice(area.Id, people.Length, GameMonth);
            decimal administration = CompanyOperatingRules.AdministrativeCosts(people.Length,
                CurrentRegionalWageIndex(area.Id), listed: false, restructuringMonths: 0);
            decimal monthly = (decimal)(office.AdditionalRent + trialMarketing) + administration +
                people.Sum(p => (decimal)p.Salary + (decimal)F19SocialInsurance(p.Salary, area.Id, GameMonth));
            // Counterfactual offer goes through the existing reach, catalogue, price and wait model.
            // Optional marketing is cash-priced sensitivity, never used as a free admission assumption.
            var listing = baseOffer with { ChannelSpend = trialMarketing, Value = baseOffer.Value + Math.Log(1 + trialMarketing / 500d) };
            int year = CalendarYearAt(observed);
            double onsite = OnsiteDemandMultiplier(area.Id, GameMonth - 1);
            double trialOpportunity = 0;
            var opening = OpeningSnapshot?.Area(area.Id);
            var regionalQuote = ApplyHardwareEntryOpeningSupply(quote, opening);
            int firstDeliveryLead = supplier == null ? 1 : 1 + QuoteHardwareEntryBatch(prototypeProduct, supplier, regionalQuote, area.Id, opening, 0).ArrivalLead;
            var destinations = new List<(string Region, int Units, F24SafetyQuote Safety, long Budget, HardwareEntryPreload Preload)>();
            var claims = new List<HardwareEntryClaim>();
            var preloadClaims = new List<HardwareEntryPreloadClaim>();
            bool blockedByPreload = false;
            HardwarePreparationQuote preparation = null;
#if DEBUG
            var safetyBlocked = trace ? new Dictionary<string, decimal>(StringComparer.Ordinal) : null;
#endif
            foreach (var dest in Empire.Markets.OrderBy(x => x.Key, StringComparer.Ordinal)) {
                string id = dest.Key;
                if (dest.Value.Books.LastOrDefault()?.Month != observed) continue;
                var permission = QuoteHardwareSafety(ownerId, prototypeProduct, id, []);
                if (!permission.Available && !permission.Approved) {
#if DEBUG
                    safetyBlocked?.Add(id, permission.Fee);
#endif
                    continue;
                }
                double access = EconomyHardware.MarketFactor(id, EconomyData.Default(area.Id), year, listing.PriceRatio);
                if (access <= 0) continue;
                int firstSaleMonth = Math.Max(admissionMonth + firstDeliveryLead, permission.ReadyMonth);
                var local = listing with { Value = listing.Value + Math.Log(access) };
                var allocation = IndustryHardwareMarkets.Allocate([local], year, observed, period, IsRegionalConsoleCrash(id, form), id);
                int perfPool = (int)(allocation.PerformancePool * IndustryCrisisDemandFactor);
                int expPool = (int)(allocation.ExperiencePool * IndustryCrisisDemandFactor);
                double reach = RegionalHardwareNewBuyerReach(perfPool, expPool);
                double opportunity = Math.Min(dest.Value.Available(form), dest.Value.NewDemand(form) * reach * OnsiteDemandMultiplier(id, GameMonth - 1));
                int perf = (int)Math.Floor(opportunity * perfPool / Math.Max(1d, (double)perfPool + expPool));
                var shares = allocation.Shares[HardwareTrialSku];
                long wallet = Industry.HouseholdBook?.Regions.GetValueOrDefault(id)?.Available(HouseholdUse.Hardware) ?? 0;
                int count = (int)Math.Min(wallet / Math.Max(1L, DeviceUnitCents(quote.Retail)),
                    Math.Floor(perf * shares.Performance + (Math.Floor(opportunity) - perf) * shares.Experience));
                if (count <= 0) continue;
                var preload = requirePreload ? QuoteHardwareEntryPreload(board, ownerId, firstModel, id,
                    admissionMonth, firstSaleMonth, capital, preloadMargin) : null;
                if (allowPreparation && preload == null && id == area.Id &&
                    QuoteHardwarePreparation(board, ownerId, firstModel, id, admissionMonth, firstSaleMonth, people, capital, preloadMargin) is {} pending) {
                    preparation = pending;
                    preload = pending.Route;
                }
                if (requirePreload && preload == null) {
                    blockedByPreload = true;
                    continue;
                }
                trialOpportunity += count;
                destinations.Add((id, count, permission, wallet, preload));
            }
            // A development agreement covers only its quoted market and version.
            if (preparation != null) {
                destinations.RemoveAll(d => d.Region != area.Id);
                trialOpportunity = destinations.Sum(d => d.Units);
            }
            if (preparation == null && people.Any(p => p.Domain == TalentMarketDomain.Systems)) continue;
            // Lender stress haircut, not a second reach multiplier or a real consumer order.
            int reachable = HardwareEntryEconomics.StressDemand(trialOpportunity);
            int stockout = market.StockoutBuyers[form];
            // Count the local legal outlet's stock. Direct stock and paid lots can also serve an
            // approved direct outlet, limited to the candidate's service horizon. No speculative
            // gray transfers, future starts or unallocated factories are treated as local stock.
            long Accessible(IndustryHardwareProduct product, IndustryDistributionState dealers,
                string owner, IReadOnlyList<IndustryHardwareProduct> models, bool direct, double price)
            {
                if (product.LaunchMonth > observed || product.RespinDue > 0 || price > quote.Retail ||
                    !QuoteHardwareSafety(owner, product, area.Id, models).Approved || product.F13Service.Incident != null)
                    return 0;
                long shelf = dealers.Shelves.Where(s => s.Device == product.Id && s.Region == area.Id).Sum(s => (long)s.Units);
                return shelf + (direct && !product.Retired ? (long)product.Inventory +
                    product.InTransit.Where(lot => lot.DueMonth <= observed + 1 && lot.ClearedRegion == area.Id &&
                        (lot.OwnLine || lot.FoundryPurchase is { Invoice: > 0 })).Sum(lot => (long)lot.Units) : 0);
            }
            long alternatives = playerModels.Sum(p => Accessible(p, Channels, PlayerTechCompany, Hardware.Products, true,
                p.Blueprint.Price * RegionPrice(area.Id)));
            foreach (var rival in rivals) {
                var book = rival.Manufacturing;
                alternatives += book.Models.Where(SameForm).Sum(p => Accessible(p, book.Dealers, rival.Name,
                    book.Models, true, ShelfPrice(rival, p)));
            }
            decimal filing = 0;
            double memoryShock = Math.Max(EngineeringMemoryPrice, EconomyQuote(area.Id, WorldEconomy.Product.Chips));
            double mediaShock = EconomyQuote(area.Id, WorldEconomy.Product.Devices);
            double Fill(double index) => Math.Clamp(1 - Math.Max(0, index - 1) * HardwareEngineeringBalance.Get("f13ComponentScarcity"), 0, 1);
            double disruption = (double)ModelIncidentImpact(area.Id, WorldEconomy.EconomyIncidentKind.FactoryFire);
            int assembly = (int)Math.Floor(staff * (1 - disruption) * Math.Min(Fill(memoryShock),
                board.Medium == IndustryMedium.Digital ? 1 : Fill(mediaShock)));
            int supplied = 0, waferCapacity = 0, packagingCapacity = 0, lead = 1, units = 0;
            decimal contribution = 0, batchCash = 0, preloadCharge = 0;
            (decimal Invoice, decimal Duty, decimal Freight, decimal Vat, decimal PortFee, int ArrivalLead) batch = default;
            if (supplier != null) {
                var balance = B08SpotBalance(supplier, GameMonth, FoundryProcess(board));
                waferCapacity = B08FoundryUnits(balance.Load, load);
                packagingCapacity = balance.Packages;
                supplied = Math.Min(waferCapacity, packagingCapacity);
                units = HardwareEntryEconomics.BatchUnits(reachable, alternatives, assembly, supplied);
                batch = QuoteHardwareEntryBatch(prototypeProduct, supplier, regionalQuote, area.Id, opening, units);
                // Allow one month to order components before the formal foundry delivery window.
                lead = 1 + batch.ArrivalLead;
                var deliveries = AllocateCompetitorStock(destinations.Select(d => d.Units).ToArray(), units, observed);
                decimal taxes = 0;
                for (int i = 0; i < deliveries.Length; i++) {
                    if (deliveries[i] <= 0) continue;
                    var d = destinations[i];
                    claims.Add(new(d.Region, deliveries[i], d.Units, checked(deliveries[i] * DeviceUnitCents(quote.Retail)), d.Budget));
                    filing += d.Safety.Fee;
                    lead = Math.Max(lead, d.Safety.ReadyMonth - GameMonth);
                    taxes += F21RetailTax(d.Region, GameMonth, deliveries[i] * quote.Retail);
                    if (d.Preload is {} route) {
                        int firstSaleMonth = Math.Max(admissionMonth + firstDeliveryLead, d.Safety.ReadyMonth) + (preparation?.Months ?? 0);
                        decimal invoice = QuoteOsBatch(route.Quote, route.Market, firstSaleMonth, deliveries[i], route.Quote.UnitFee, out _, out _);
                        preloadCharge += invoice;
                        preloadClaims.Add(new(d.Region, route.Image.SystemId, route.Image.MajorVersion,
                            route.Image.Channel.ToString(), deliveries[i], invoice, firstSaleMonth));
                    }
                }
                decimal landed = batch.Invoice + batch.Duty + batch.Freight;
                batchCash = landed + batch.Vat + preloadCharge;
                double gross = units * quote.Retail;
                contribution = (decimal)gross - taxes - landed - preloadCharge -
                    (decimal)WarrantyFailureRate(quote) * landed;
            }
            // Safety filing is a one-time outlay; expected warranty cost is reserved in batch contribution.
            decimal preparationCash = preparation == null ? 0 : preparation.Months * monthly + preparation.ResearchAndCertification;
            decimal upfront = (decimal)(quote.Nre + office.MoveCost) + batch.PortFee + filing + preparationCash;
            var feasibility = HardwareEntryEconomics.Assess(units, contribution, monthly, upfront, batchCash, lead, capital);
            bool viable = people.Length == PopRules.Founders && feasibility.Viable;
            decimal paybackHeadroom = 24 * feasibility.Surplus - upfront - lead * monthly;
            var analysis = new HardwareEntryAnalysis(area.Id, observed, stockout, reachable, (int)Math.Floor(trialOpportunity), alternatives, Math.Min(assembly, supplied),
                people.Length, monthly, units == 0 ? 0 : contribution / units, upfront, lead, batchCash, paybackHeadroom, feasibility.Cash, capital, feasibility.Surplus, viable,
                staff, assembly, supplied, waferCapacity, packagingCapacity, units, supplier?.Id,
                batch.Invoice, batch.Duty, batch.Freight, batch.Vat, batch.ArrivalLead,
                GameMonth - 1, Industry.Economy?.Published?.Next.Closed, onsite) {
                Device = board.Form, Claims = claims.ToArray(), FirstModel = firstModel, BatchPreloadCharge = preloadCharge,
                PreloadClaims = preloadClaims.ToArray(), NoExecutablePreload = blockedByPreload && destinations.Count == 0,
                PreparationCash = preparationCash, PreparationSystem = preparation?.Route.Image.SystemId,
                PreparationMajor = preparation?.Route.Image.MajorVersion,
                PreparationBlocker = blockedByPreload && preparation == null ?
                    (OsProjects.Products.Any(p => TechAvailability.IsSystemAvailable(p.Id) &&
                        p.Versions.Any(v => v.OnSale && v.ReleasedMonth <= admissionMonth))
                        ? "no_feasible_first_model_adaptation" : "no_published_system_supplier") : null
            };
#if DEBUG
            if (trace) Log(area.Id, viable ? "viable_appraisal" : "rejected_appraisal", new {
                Analysis = analysis, Reasons = HardwareAppraisalRejections(analysis), SafetyBlocked = safetyBlocked,
                FounderIds = people.Select(p => p.Id).ToArray()
            });
#endif
            // Rejected regions still produce an appraisal row; only viable teams inherit knowledge.
            double knowledge = viable && people.Length > 0
                ? CareerMobility.StartupKnowledge(people.Select(p => p.Career ?? CareerExperience.Empty), PopRules.InheritMin)
                : 0;
            yield return new(analysis, people, office, board, quote.Performance, knowledge, maker, preparation);
            }
        }
    }

    private void TryAdmitHardwareVenture(CompetitorVentureOrder order, int capital)
    {
        var terms = HardwareVentureCandidates(order.SignedMonth, order.HardwareRegion,
            committedCapital: capital, admissionMonth: GameMonth).FirstOrDefault();
#if DEBUG
        if (Godot.OS.GetEnvironment("GDT_HARDWARE_ENTRY_TRACE") == "1")
            Godot.GD.Print("HARDWARE_ENTRY_RECHECK " + System.Text.Json.JsonSerializer.Serialize(new {
                Month = GameMonth, order.SignedMonth, order.HardwareRegion, SignedCapital = capital,
                Appraisal = terms?.Analysis, FounderIds = terms?.People.Select(p => p.Id).ToArray(),
                FounderWages = terms?.People.Select(p => new { p.Id, p.Salary }).ToArray()
            }));
#endif
        AdmitQuotedHardwareVenture(order, capital, terms);
    }

    private bool AdmitQuotedHardwareVenture(CompetitorVentureOrder order, int capital, HardwareVentureCandidate terms, AIStudio sponsor = null)
    {
        if (terms is not { Analysis.Viable: true } || terms.Analysis.StartupCash > capital ||
            terms.People.Length != PopRules.Founders || !CanHireVentureFounders(terms.People) ||
            terms.Maker != NextHardwareVentureMaker() || terms.Analysis.FirstModel != RivalMarketModelId(terms.Maker, RivalQuarter)) return false;
        var studio = FundPopulationStartup(EmpireKind.Hardware, null, terms.Maker, 0, sponsor,
            externalCapital: sponsor == null ? capital : 0, officeRegion: order.HardwareRegion, hardware: terms,
            sponsorCapital: sponsor == null ? 0 : capital, monthlyOrder: order.MonthlyFunding ? order : null);
        if (studio == null) return false;
        HireVentureFounders(studio, terms.Office, terms.People);
        if (terms.Preparation != null) StartHardwareVenturePreparation(studio, terms);
        if (!order.MonthlyFunding && sponsor == null)
            RecordF22Startup(CompanyEquityRound.Venture, capital, CompetitorCompanyId(studio.Name));
#if DEBUG
        if (Godot.OS.GetEnvironment("GDT_HARDWARE_ENTRY_TRACE") == "1")
            Godot.GD.Print("HARDWARE_ENTRY_ADMITTED " + System.Text.Json.JsonSerializer.Serialize(new {
                Month = GameMonth, order.SignedMonth, order.HardwareRegion, SignedCapital = capital,
                Company = PopulationCompany(studio.Name)?.Id, VentureSpent = Industry.F22EquityPoolSpent[(int)CompanyEquityRound.Venture]
            }));
#endif
        Population.HighMarginQuarters[1] = 0;
        return true;
    }

#if DEBUG
    private IEnumerable<string> HardwareAppraisalRejections(HardwareEntryAnalysis quote)
    {
        if (quote.Founders < PopRules.Founders) yield return "insufficient_founders";
        if (quote.NoExecutablePreload) yield return "no_executable_first_model_preload";
        if (quote.PreparationBlocker != null) yield return quote.PreparationBlocker;
        if (quote.ReachableEstimate <= quote.AlternativeSupply) yield return "no_demand_after_alternatives";
        if (quote.Supplier == null) yield return "no_spot_foundry";
        if (quote.AssemblyCapacity <= 0) yield return "no_assembly_capacity";
        if (quote.Supplier != null && quote.WaferCapacity <= 0) yield return "no_wafer_capacity";
        if (quote.Supplier != null && quote.PackagingCapacity <= 0) yield return "no_packaging_capacity";
        if (quote.BatchUnits <= 0) yield break;
        if (quote.MonthlySurplus <= 0) yield return "nonpositive_monthly_surplus";
        else if (quote.PaybackHeadroom < 0) yield return "payback_over_24_months";
        if (quote.StartupCash > quote.Capital) yield return "capital_limit";
    }

    private sealed class HardwareEntryTrace
    {
        internal string GlobalSkip;
        internal readonly Dictionary<string, string> RegionalSkips = new(StringComparer.Ordinal);
        internal readonly HashSet<string> Cooldowns = new(StringComparer.Ordinal);

        internal void Skip(string region, string reason)
        {
            if (region == null) GlobalSkip = reason;
            else RegionalSkips.Add(region, reason);
        }
    }

    private void PrintHardwareEntryTrace(string evidence, IReadOnlyList<HardwareVentureCandidate> candidates,
        HardwareEntryTrace trace, HardwareVentureCandidate selected = null)
    {
        var byRegion = candidates.ToDictionary(c => c.Analysis.Region, StringComparer.Ordinal);
        foreach (var area in OpeningRegionalRules.Regions) {
            var candidate = byRegion.GetValueOrDefault(area.Id);
            var quote = candidate?.Analysis;
            var reasons = new List<string>();
            decimal? recoveryBase = null;
            decimal? paybackMonths = null;
            bool? passesPayback = null;
            if (quote == null) {
                reasons.Add(trace.GlobalSkip ?? trace.RegionalSkips.GetValueOrDefault(area.Id) ?? "no_appraisal");
            } else {
                reasons.AddRange(HardwareAppraisalRejections(quote));
                if (quote.BatchUnits > 0) {
                    recoveryBase = quote.Upfront + quote.LeadMonths * quote.MonthlyCost;
                    passesPayback = quote.MonthlySurplus > 0 && quote.PaybackHeadroom >= 0;
                    if (quote.MonthlySurplus > 0) paybackMonths = recoveryBase.Value / quote.MonthlySurplus;
                }
                if (trace.Cooldowns.Contains(area.Id)) reasons.Add("pending_launch_cooldown");
                else if (selected != null && candidate != selected && quote.Viable)
                    reasons.Add("another_region_selected");
            }
            string outcome = candidate != null && candidate == selected ? "selected_for_signing"
                : quote == null ? "not_appraised"
                : evidence == "native_signing_decision" ? "not_selected"
                : quote.Viable ? "boundary_quote_viable" : "boundary_quote_not_viable";
            Godot.GD.Print("HARDWARE_ENTRY_REGION_DECISION " + System.Text.Json.JsonSerializer.Serialize(new {
                Evidence = evidence, Month = GameMonth, Seed = ReplayStreams?.Seed, Region = area.Id, Sku = HardwareTrialSku,
                Outcome = outcome, Reasons = reasons, SelectedRegion = selected?.Analysis.Region,
                RecoveryBase = recoveryBase, PaybackMonthsAfterFirstDelivery = paybackMonths,
                PaybackLimitMonths = 24, PassesPayback = passesPayback,
                Appraisal = quote, FounderIds = candidate?.People.Select(p => p.Id).ToArray(),
                FounderWages = candidate?.People.Select(p => new { p.Id, p.Salary }).ToArray()
            }));
        }
    }

    internal void PrintHardwareEntryBoundary()
    {
        var trace = new HardwareEntryTrace();
        var candidates = HardwareVentureCandidates(GameMonth, skipped: trace.Skip).ToArray();
        PrintHardwareEntryTrace("post_month_reload_recomputed", candidates, trace);
    }
#endif

    private bool HasUnlaunchedHardwareVenture(string region) => Population.Active.Any(c => c.Id > 0 && c.Funding is {} funding &&
        funding.Month >= GameMonth - 6 && c.RegisteredOffice?.Region == region &&
        c.Divisions.Any(d => d.Kind == EmpireKind.Hardware) && RivalStudio(c.Name) is { IsOperating: true, EmployeeCount: > 0 } &&
        !CourtFrozen(c.Id) && FindRivalFirm(c.Name) is { } firm && !firm.ShippedModels.Values.Any(s => s.TotalShipped > 0));
}
