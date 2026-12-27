using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal static partial class WorldAnnualEngine
{
    private static readonly IComparer<WorldAnnualEvent> EventOrder = Comparer<WorldAnnualEvent>.Create((left, right) =>
    {
        int date = left.DueOn.CompareTo(right.DueOn);
        if (date != 0) return date;
        int stage = left.Kind.CompareTo(right.Kind);
        if (stage != 0) return stage;
        int entity = StringComparer.Ordinal.Compare(left.EntityId, right.EntityId);
        return entity != 0 ? entity : StringComparer.Ordinal.Compare(left.Id, right.Id);
    });

    private sealed partial class Simulation
    {
        internal WorldAnnualQuarter[] Quarters() => Enumerable.Range(0, 4).Select(quarter =>
            new WorldAnnualQuarter(quarter + 1, Regions.Select(id =>
            {
                var budget = budgets[id];
                return new WorldAnnualQuarterRegion(id, budget.HardwareByQuarter[quarter], budget.GameReleasesByQuarter[quarter],
                    budget.GamesByQuarter[quarter]);
            }).ToArray())).ToArray();

        internal WorldAnnualSnapshot CloseYear(int year)
        {
            var end = new DateOnly(year, 12, 31);
            if (UsesIndependentOs(rulesVersion)) RetireCompletedOemAgreements(end);
            RetireClosedFirms();
            var firmTotals = FirmTotalsByRegion();
            var computerTotals = ComputersByRegion();
            int networkLevels = (GlobalKnown("net_v1", end) ? 1 : 0) + (GlobalKnown("net_v2", end) ? 1 : 0) +
                (GlobalKnown("network.fixed_broadband", end) ? 1 : 0);
            foreach (string id in Regions)
            {
                var budget = budgets[id];
                var prior = regionalState[id];
                long population = budget.Environment.ClosingPopulation;
                if (rulesVersion != LegacyRulesVersion && budget.WagesPaid > 0)
                {
                    // Charge the year's wage recipients their share of modeled household consumption.
                    decimal share = (decimal)Math.Min(budget.StaffPaid, population) / population;
                    decimal savings = Math.Max(0m, budget.WagesPaid - Round(budget.HouseholdSpent * share));
                    if (savings > 0)
                    {
                        PostExternal(External("labor", id), -savings);
                        PostExternal(External("team-savings", id), savings);
                    }
                }
                long flow = population - prior.Population;
                var (installed, institution) = computerTotals.GetValueOrDefault(id);
                long household = installed - institution;
                // Allocate disjoint resident cohorts. Institutional exposure only uses residents left after household access.
                long homeUsers = Math.Min(population, Whole(household * 1.55m));
                long workUsers = Math.Min(population - homeUsers, Whole(institution * (1.7m - (decimal)homeUsers / population)));
                long computerUsers = homeUsers + workUsers;
                decimal networkCoverage = Math.Clamp((prior.ComputerUsers / (decimal)population) * .3m +
                    networkLevels * .12m * budget.Environment.GridCapacity / (budget.Environment.GridCapacity + 650m), 0, .85m);
                long connected = Whole(computerUsers * networkCoverage);
                long mobile = 0; // No handset-only resident access enters the opening snapshot without a handset cohort.
                var (active, employed) = firmTotals.GetValueOrDefault(id);
                regionalState[id] = new(id, population, computerUsers - connected, connected, mobile, installed, budget.HardwareSales,
                    budget.GameReleases, budget.GameSales, active, institution, flow, population / 2, employed,
                    budget.Environment.IncomePerConsumer, budget.HouseholdSpent, budget.InstitutionSpent, MacroMethod, AdoptionMethod);
            }
            var closed = Snapshot(end, regionalState.Values);
            checkpointClosedYear = year;
            return closed;
        }

        internal WorldAnnualSnapshot Opening(DateOnly cutoff, WorldAnnualSnapshot closed = null)
        {
            var firmTotals = FirmTotalsByRegion();
            var openingRegions = regionalState.Values.Select(row =>
            {
                var (active, employed) = firmTotals.GetValueOrDefault(row.RegionId);
                return row with
                {
                    HardwareSales = 0, GameReleases = 0, GameSales = 0, HouseholdSpending = 0, InstitutionalSpending = 0, PopulationNetFlow = 0,
                    ActiveFirms = active, Employed = employed
                };
            });
            return closed == null ? Snapshot(cutoff.AddDays(-1), openingRegions) :
                closed with { Regions = openingRegions.OrderBy(row => row.RegionId, StringComparer.Ordinal).ToArray() };
        }

        private bool GlobalKnown(string techId, DateOnly on) => publicKnowledge.Contains(techId) ||
            technologies.Any(technology => technology.TechId == techId && technology.AcquiredOn <= on);

        private Dictionary<string, (int Active, long Employed)> FirmTotalsByRegion()
        {
            var totals = new Dictionary<string, (int Active, long Employed)>(Regions.Length, StringComparer.Ordinal);
            foreach (var firm in firms.Values)
            {
                var (active, employed) = totals.GetValueOrDefault(firm.RegionId);
                totals[firm.RegionId] = (active + (firm.Active ? 1 : 0), checked(employed + firm.Staff));
            }
            AddPoolEmployment(totals, servicePools.Values);
            return totals;
        }

        private Dictionary<string, (long Total, long Institutional)> ComputersByRegion()
        {
            var totals = new Dictionary<string, (long Total, long Institutional)>(Regions.Length, StringComparer.Ordinal);
            foreach (var product in products.Values)
            {
                if (product.Kind != WorldAnnualProductKind.Computer) continue;
                foreach (var stock in product.Stocks)
                {
                    var (total, institutional) = totals.GetValueOrDefault(stock.RegionId);
                    totals[stock.RegionId] = (total + (stock.ActiveUnits + stock.InstitutionalUnits), institutional + stock.InstitutionalUnits);
                }
            }
            return totals;
        }

        private WorldAnnualTechnology[] sortedEvidence;

        private static WorldAnnualProduct SnapshotProduct(WorldAnnualProduct product)
        {
            // All simulation writes replace the array. Already canonical arrays can be shared with readers.
            var stocks = product.Stocks;
            for (int i = 1; i < stocks.Length; i++)
                if (StringComparer.Ordinal.Compare(stocks[i - 1].RegionId, stocks[i].RegionId) > 0)
                    return product with { Stocks = stocks.OrderBy(stock => stock.RegionId, StringComparer.Ordinal).ToArray() };
            return product;
        }

        private WorldAnnualSnapshot Snapshot(DateOnly closed, IEnumerable<WorldAnnualRegion> regionRows) => new(closed,
            regionRows.OrderBy(row => row.RegionId, StringComparer.Ordinal).ToArray(),
            firms.Values.OrderBy(row => row.Id, StringComparer.Ordinal).ToArray(),
            products.Values.OrderBy(row => row.Id, StringComparer.Ordinal).Select(SnapshotProduct).ToArray(),
            sortedEvidence ?? technologies.OrderBy(row => row.AcquiredOn).ThenBy(row => row.EvidenceId, StringComparer.Ordinal).ToArray(),
            projects.Values.OrderBy(row => row.Id, StringComparer.Ordinal).ToArray(),
            contracts.Values.OrderBy(row => row.Id, StringComparer.Ordinal).ToArray(),
            events.UnorderedItems.Select(item => item.Element).Order(EventOrder).ToArray(),
            loans.Values.OrderBy(row => row.Id, StringComparer.Ordinal).ToArray(),
            accounts.Values.OrderBy(row => row.Id, StringComparer.Ordinal).ToArray())
        {
            RegistrationVersion = registration == null ? null : WorldAnnualRegistration.Version,
            RegistrationFingerprint = registration?.Fingerprint,
            ServicePools = CaptureServicePools(),
            Languages = CaptureLanguages(),
            LanguageStats = CaptureLanguageStats(),
            OperatingSystems = CaptureOperatingSystems(closed)
        };
    }

    internal static void Validate(WorldAnnualCandidate candidate) => Validate(candidate, null, null);

    private static void Validate(WorldAnnualCandidate candidate, string baseFingerprint, WorldAnnualRegistration frozenRegistration)
    {
        if (candidate == null || !WorldOpening.Years.Contains(candidate.Cutoff.Year) || candidate.Cutoff.Month != 1 ||
            candidate.Cutoff.Day != 1 || candidate.Years == null || candidate.Years.Length != candidate.Cutoff.Year - FirstYear ||
            !SupportedRules(candidate.RulesVersion) || !IsHash(candidate.DataFingerprint) || string.IsNullOrWhiteSpace(candidate.ModFingerprint))
            throw Invalid("opening", "invalid input version, identity, timeline or cutoff");
        for (int i = 0; i < candidate.Years.Length; i++)
        {
            var year = candidate.Years[i];
            if (year == null || year.Year != FirstYear + i || !IsHash(year.Hash)) throw Invalid($"timeline/{i}", "invalid year or hash");
            ValidateRegions(year.Regions, $"timeline/{year.Year}");
            if (year.ObservationHash != ObservationHash(year) || !ValidQuarters(year, year.Year >= candidate.Cutoff.Year - 5))
                throw Invalid($"timeline/{year.Year}/regions", "observation hash or quarter totals do not match");
            if (i == 0) continue;
            for (int j = 0; j < Regions.Length; j++)
                if (year.Regions[j].Population - candidate.Years[i - 1].Regions[j].Population != year.Regions[j].PopulationNetFlow)
                    throw Invalid($"timeline/{year.Year}/{Regions[j]}", "unbalanced population flow");
        }
        ValidateSnapshot(candidate.Snapshot, candidate.Cutoff, candidate.RulesVersion);
        if (candidate.SnapshotHash != Fingerprint(candidate.Snapshot)) throw Invalid("opening/snapshot", "hash mismatch");
        ValidateOpeningInputs(candidate, baseFingerprint, frozenRegistration);
        for (int i = 0; i < candidate.Snapshot.Regions.Length; i++)
        {
            var row = candidate.Snapshot.Regions[i];
            if (row.HardwareSales != 0 || row.GameReleases != 0 || row.GameSales != 0 || row.HouseholdSpending != 0 ||
                row.InstitutionalSpending != 0 || row.PopulationNetFlow != 0)
                throw Invalid($"opening/regions/{row.RegionId}", "opening point contains an annual flow");
            if (candidate.Years.Length == 0) continue;
            var prior = candidate.Years[^1].Regions[i];
            if (row.Population != prior.Population || row.OfflineComputerUsers != prior.OfflineComputerUsers ||
                row.ConnectedComputerUsers != prior.ConnectedComputerUsers || row.MobileOnlyUsers != prior.MobileOnlyUsers ||
                row.InstalledComputers != prior.InstalledComputers || row.InstitutionalComputers != prior.InstitutionalComputers ||
                row.ActiveFirms != prior.ActiveFirms || row.Employed != prior.Employed)
                throw Invalid($"opening/regions/{row.RegionId}", "opening stock differs from the final annual close");
        }
    }

    private static bool ValidQuarters(WorldAnnualYear year, bool recent)
    {
        if (!recent) return year.Quarters == null;
        if (year.Quarters?.Length != 4) return false;
        for (int q = 0; q < year.Quarters.Length; q++)
        {
            var quarter = year.Quarters[q];
            if (quarter == null || quarter.Quarter != q + 1 || quarter.Regions == null ||
                !quarter.Regions.Select(row => row?.RegionId).SequenceEqual(Regions) ||
                quarter.Regions.Any(row => row.HardwareSales < 0 || row.GameReleases < 0 || row.GameSales < 0)) return false;
        }
        for (int i = 0; i < Regions.Length; i++)
        {
            int region = i;
            if (year.Quarters.Sum(q => q.Regions[region].HardwareSales) != year.Regions[i].HardwareSales ||
                year.Quarters.Sum(q => q.Regions[region].GameReleases) != year.Regions[i].GameReleases ||
                year.Quarters.Sum(q => q.Regions[region].GameSales) != year.Regions[i].GameSales) return false;
        }
        return true;
    }

    private static void ValidateOpeningInputs(WorldAnnualCandidate candidate, string baseFingerprint, WorldAnnualRegistration frozenRegistry)
    {
        int year = candidate.Cutoff.Year;
        string rules = candidate.RulesVersion, data = candidate.DataFingerprint, mods = candidate.ModFingerprint;
        ulong seed = candidate.WorldSeed;
        string registryHash = candidate.Snapshot.RegistrationFingerprint;
        bool legacyIdentity = candidate.GenerationId == LegacyGenerationId(year, seed, rules, data, mods);
        if (rules == LegacyRulesVersion && registryHash == null && legacyIdentity) return;

        baseFingerprint ??= InputsFor(rules).Fingerprint;
        var registry = registryHash == null ? null : frozenRegistry ?? WorldAnnualRegistration.Loaded;
        if (registryHash != null && registry?.Fingerprint != registryHash)
            throw Invalid("snapshot/registration", "registration fingerprint cannot be verified against a trusted registry");
        if (registry != null)
        {
            foreach (var firm in candidate.Snapshot.Firms)
                if (firm.RegisteredEconomyId != null && !registry.Verifies(firm))
                    throw Invalid($"firms/{firm.Id}/registration", "registration source or founding date does not match the trusted registry");
        }
        else if (rules != LegacyRulesVersion && (!legacyIdentity || candidate.Snapshot.Firms.Length != 0 || candidate.Snapshot.Products.Length != 0))
            throw Invalid("snapshot/registration", "annual industry history requires verified registration inputs");

        // The original identity is accepted only with locally verifiable inputs and evidence.
        if (legacyIdentity && data == baseFingerprint) return;
        if (rules == LegacyRulesVersion) throw Invalid("opening", "invalid legacy input fingerprint or identity");
        registry?.PrepareIndustryInputs();
        if (data != InputFingerprint(baseFingerprint, rules, registry) ||
            candidate.GenerationId != GenerationId(year, seed, rules, data, mods, registryHash))
            throw Invalid("opening", "annual input fingerprint or generation identity does not match");
    }

    private static void ValidateSnapshot(WorldAnnualSnapshot snapshot, DateOnly cutoff, string rules, bool requireClassification = false)
     {
        bool fictionalLanguages = UsesFictionalLanguages(rules);
        bool independentOs = UsesIndependentOs(rules);
        if (snapshot == null || snapshot.ClosedThrough != cutoff.AddDays(-1) || snapshot.Firms == null || snapshot.Products == null ||
            snapshot.Technologies == null || snapshot.Projects == null || snapshot.Contracts == null || snapshot.PendingEvents == null ||
            snapshot.Loans == null || snapshot.ExternalAccounts == null)
            throw Invalid("snapshot", "invalid closed-through watermark or missing ledger");
        if (snapshot.RegistrationVersion == null ? snapshot.RegistrationFingerprint != null :
            snapshot.RegistrationVersion != WorldAnnualRegistration.Version || !IsHash(snapshot.RegistrationFingerprint))
            throw Invalid("snapshot/registration", "invalid registered economy version or fingerprint");
        int servicePoolYear = Math.Max(FirstYear, snapshot.ClosedThrough.Year);
        ValidateServicePools(snapshot.ServicePools, servicePoolYear, snapshot.RegistrationVersion != null, "snapshot/servicePools");
        ValidateRegions(snapshot.Regions, "snapshot");
        var firms = Unique(snapshot.Firms, row => row.Id, "firms");
        var products = Unique(snapshot.Products, row => row.Id, "products");
        var contracts = Unique(snapshot.Contracts, row => row.Id, "contracts");
        var loans = Unique(snapshot.Loans, row => row.Id, "loans");
        var accounts = Unique(snapshot.ExternalAccounts, row => row.Id, "externalAccounts");
        var receipts = Unique(snapshot.Technologies, row => row.EvidenceId, "technology/evidence");
        var events = Unique(snapshot.PendingEvents, row => row.Id, "pendingEvents");
        var projects = Unique(snapshot.Projects, row => row.CompanyId, "projects/company");
        var knowledge = new Dictionary<(string Tech, string Company), DateOnly>();
        foreach (var receipt in receipts.Values)
        {
            var key = (receipt.TechId, receipt.CompanyId);
            if (!knowledge.TryGetValue(key, out var first) || receipt.AcquiredOn < first)
                knowledge[key] = receipt.AcquiredOn;
        }
        bool Known(string tech, string company, DateOnly date) =>
            tech != null && (knowledge.TryGetValue((tech, null), out var common) && common <= date ||
                knowledge.TryGetValue((tech, company), out var acquired) && acquired <= date);
        var languages = ValidateLanguages(snapshot, cutoff, rules, firms, knowledge);
        ValidateOperatingSystems(snapshot, cutoff, independentOs, firms, products, languages, Known);
        var inventoryByFirm = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var product in products.Values)
        {
            if (product.CompanyId == null || product.Stocks == null) throw Invalid("products", "missing owner or stocks");
            long units = 0;
            foreach (var stock in product.Stocks)
            {
                if (stock == null) throw Invalid("products", "missing stock");
                units = checked(units + unchecked(stock.OnHand + stock.InTransit));
            }
            inventoryByFirm[product.CompanyId] = inventoryByFirm.GetValueOrDefault(product.CompanyId) + product.UnitCost * units;
        }
        var firmOrders = contracts.Values.ToLookup(row => row.SellerId, StringComparer.Ordinal);
        var buyerOrders = contracts.Values.ToLookup(row => row.BuyerId, StringComparer.Ordinal);
        var productOrders = contracts.Values.ToLookup(row => (row.ProductId, row.RegionId));
        var debtByFirm = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var loan in loans.Values)
            if (loan.CompanyId != null) debtByFirm[loan.CompanyId] = debtByFirm.GetValueOrDefault(loan.CompanyId) + loan.Principal;
        var capitalByParent = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var child in firms.Values)
            if (child.FoundingParentId is { } parentId)
                capitalByParent[parentId] = capitalByParent.GetValueOrDefault(parentId) + child.PaidInCapital;
        bool validEvents = true;
        var firmTotals = new Dictionary<string, (int Active, long Employed)>(Regions.Length, StringComparer.Ordinal);
        var computerTotals = new Dictionary<string, (long Installed, long Institutional)>(Regions.Length, StringComparer.Ordinal);
        foreach (var row in firms.Values)
        {
            if (row.RegisteredEconomyId == null ? row.RegistrationSource != null :
                snapshot.RegistrationVersion == null || !WorldAnnualRegistration.IsEconomyId(row.RegisteredEconomyId) ||
                EconomicRegionCatalog.ForEconomy(row.RegisteredEconomyId) != row.RegionId ||
                string.IsNullOrWhiteSpace(row.RegistrationSource))
                throw Invalid($"firms/{row.Id}/registration", "invalid registered economy or missing frozen source");
            bool validFounding = row.FoundingSource switch
            {
                null or "capital" or "team" => row.FoundingParentId == null,
                "subsidiary" => row.FoundingParentId != null && firms.TryGetValue(row.FoundingParentId, out var parent) &&
                    parent.FoundedOn < row.FoundedOn && (parent.ExitedOn == null || parent.ExitedOn >= row.FoundedOn),
                _ => false
            };
            if (!validFounding || row.SubsidiaryInvestment < 0 ||
                row.SubsidiaryInvestment != capitalByParent.GetValueOrDefault(row.Id))
                throw Invalid($"firms/{row.Id}/founding", "invalid funding source or subsidiary investment balance");
            decimal inventory = inventoryByFirm.GetValueOrDefault(row.Id);
            decimal receivable = 0m, serviceReserve = 0m;
            foreach (var order in firmOrders[row.Id])
            {
                if (order.Delivered > 0) receivable += order.Total - order.Paid;
                else if (order.Delivered == 0 && order.ProductId == null) serviceReserve += Round(order.Total * .22m);
            }
            if (string.IsNullOrWhiteSpace(row.Name) || !EconomicRegionCatalog.IsActive(row.RegionId) || row.FoundedOn > cutoff ||
                row.ExitedOn is DateOnly exit && (exit >= cutoff || exit < row.FoundedOn) || row.Cash < 0 || row.Staff < 0 ||
                row.Cash < row.RestrictedCash || row.RestrictedCash != serviceReserve || row.Receivables != receivable || row.Payables != 0 ||
                row.FixedAssets < 0 || row.AccumulatedDepreciation < 0 || row.PaidInCapital <= 0 || row.Reputation is < 0 or > 1 ||
                row.InventoryCost != inventory || row.Debt != debtByFirm.GetValueOrDefault(row.Id) ||
                row.Equity != row.PaidInCapital + row.RetainedEarnings ||
                row.Cash + row.FixedAssets + row.InventoryCost + row.Receivables + row.SubsidiaryInvestment
                    != row.Debt + row.Payables + row.Equity || (!row.Active && (row.Staff > 0 || projects.ContainsKey(row.Id))))
                throw Invalid($"firms/{row.Id}", "unbalanced balance sheet, reservation, staffing or dates");
            var (active, employed) = firmTotals.GetValueOrDefault(row.RegionId);
            firmTotals[row.RegionId] = (active + (row.Active ? 1 : 0), checked(employed + row.Staff));
        }
        var pools = snapshot.ServicePools ?? Array.Empty<WorldAnnualServicePool>();
        AddPoolEmployment(firmTotals, pools);
        foreach (var row in accounts.Values)
            if (!row.Id.StartsWith("external/", StringComparison.Ordinal) || row.Payables != buyerOrders[row.Id]
                .Where(order => order.Delivered > 0).Sum(order => order.Total - order.Paid) ||
                row.Id.StartsWith("external/team-savings/", StringComparison.Ordinal) && (row.NetCash < 0 || row.Payables != 0))
                throw Invalid($"externalAccounts/{row.Id}", "counterparty balance mismatch");
        if (firms.Values.Sum(row => row.Cash) + pools.Sum(row => row.Cash) + accounts.Values.Sum(row => row.NetCash) != 0)
            throw Invalid("cash", "unbalanced boundary cash movements");

        var stockRegions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in products.Values)
        {
            ValidateGameClassification(row, requireClassification);
            if (!firms.TryGetValue(row.CompanyId, out var firm) || row.ReleasedOn < firm.FoundedOn || row.ReleasedOn >= cutoff ||
                row.SupportEndsOn <= row.ReleasedOn || row.UnitCost <= 0 || row.UnitPrice < row.UnitCost ||
                row.FirstDeliveredOn is DateOnly first && (first < row.ReleasedOn || first >= cutoff) ||
                row.FirstHouseholdDeliveryOn is DateOnly home &&
                    (!row.FirstDeliveredOn.HasValue || home < row.FirstDeliveredOn.Value || home >= cutoff) ||
                row.Produced < 0 || row.Scrapped < 0 || !Known(row.TechId, row.CompanyId, row.ReleasedOn) ||
                !Enum.IsDefined(row.Kind) || !independentOs && row.Kind != WorldAnnualProductKind.Computer &&
                (row.CompatibleProductId == null || !products.TryGetValue(row.CompatibleProductId, out var platform) ||
                    platform.Kind != WorldAnnualProductKind.Computer || platform.ReleasedOn >= row.ReleasedOn))
                throw Invalid($"products/{row.Id}", "invalid owner, capability, compatibility, cost or release date");
            if (row.InstructionSetId != null && (row.Kind != WorldAnnualProductKind.Computer ||
                !row.InstructionSetId.StartsWith("annual-isa/", StringComparison.Ordinal) ||
                row.InstructionSetId.EndsWith("/risc", StringComparison.Ordinal) && !Known("risc", row.CompanyId, row.ReleasedOn)))
                throw Invalid($"products/{row.Id}/isa", "missing CPU architecture evidence at release");
            if (row.PreinstalledOsEvidenceTechId != null && (row.Kind != WorldAnnualProductKind.Computer ||
                row.TechId != "device.Desktop" || row.PreinstalledOsEvidenceTechId != "console_os" ||
                !Known("console_os", row.CompanyId, row.ReleasedOn) || !Known("os.Hal", row.CompanyId, row.ReleasedOn) ||
                row.ReleasedOn.Year < 1970))
                throw Invalid($"products/{row.Id}/preinstall", $"missing dated OS and hardware abstraction evidence owner={row.CompanyId} released={row.ReleasedOn:yyyy-MM-dd} tech={row.TechId} os={Known("console_os", row.CompanyId, row.ReleasedOn)} hal={Known("os.Hal", row.CompanyId, row.ReleasedOn)}");
            var language = row.DevelopmentLanguageId;
            bool OwnImplementation(string id) => knowledge.TryGetValue((WorldTechCatalog.LanguageTechnologyId(id), row.CompanyId),
                out var acquired) && acquired <= row.ReleasedOn;
            if (language != null && language != "ASM" &&
                (!Known("compiler", row.CompanyId, row.ReleasedOn) || (fictionalLanguages
                    ? !languages.TryGetValue(language, out var design) || LanguageFit(design, row.Kind) <= 0 || !OwnImplementation(language)
                    : !WorldAnnualTechnologyIndex.NativeLanguages.Contains(language) || !Known("language." + language, row.CompanyId, row.ReleasedOn))))
                throw Invalid($"products/{row.Id}/language", "missing language implementation at release");
            bool nativeEngine = fictionalLanguages ? language != null && SupportsAnnualNativeEngine(languages.GetValueOrDefault(language))
                : language is "C" or "CPP";
            if (row.DevelopmentEngineVersionId != null && (row.DevelopmentEngineVersionId != "commercial_native_1998" ||
                row.Kind != WorldAnnualProductKind.Game || row.ReleasedOn.Year < 1998 || !nativeEngine ||
                !Known("3d_v2", row.CompanyId, row.ReleasedOn) || !Known("sdk", row.CompanyId, row.ReleasedOn)))
                throw Invalid($"products/{row.Id}/engine", "missing dated graphics and SDK evidence");
            long accounted = row.Scrapped;
            bool delivered = false, deliveredToHousehold = false;
            stockRegions.Clear();
            foreach (var stock in row.Stocks)
            {
                if (string.IsNullOrWhiteSpace(stock.RegionId) || !stockRegions.Add(stock.RegionId))
                    throw Invalid($"products/{row.Id}/stocks", "missing or duplicate stable ID");
                long locked = 0, inTransit = 0;
                foreach (var order in productOrders[(row.Id, stock.RegionId)])
                {
                    if (order.Delivered != 0) continue;
                    if (order.OriginRegionId == order.RegionId) locked = checked(locked + order.Quantity);
                    else inTransit = checked(inTransit + order.Quantity);
                }
                if (!EconomicRegionCatalog.IsActive(stock.RegionId) || stock.Locked < 0 || stock.OnHand < stock.Locked ||
                    stock.InTransit < 0 || stock.ActiveUnits < 0 || stock.RetiredUnits < 0 || stock.InstitutionalUnits < 0 ||
                    stock.InstitutionalRetired < 0 || stock.SoldToDate != stock.ActiveUnits + stock.RetiredUnits +
                        stock.InstitutionalUnits + stock.InstitutionalRetired ||
                    stock.Locked != locked || stock.InTransit != inTransit)
                    throw Invalid($"products/{row.Id}/stocks/{stock.RegionId}", "unbalanced inventory or customer holdings");
                accounted += stock.OnHand + stock.InTransit + stock.SoldToDate;
                delivered |= stock.SoldToDate > 0;
                deliveredToHousehold |= stock.ActiveUnits + stock.RetiredUnits > 0;
                if (row.Kind == WorldAnnualProductKind.Computer)
                {
                    var (installed, institutional) = computerTotals.GetValueOrDefault(stock.RegionId);
                    long units = stock.ActiveUnits + stock.InstitutionalUnits;
                    computerTotals[stock.RegionId] = (checked(installed + units),
                        checked(institutional + stock.InstitutionalUnits));
                }
            }
            if (row.Produced != accounted) throw Invalid($"products/{row.Id}", "production does not balance against stock, sales and disposal");
            if ((row.FirstDeliveredOn != null && !delivered) || (row.FirstHouseholdDeliveryOn != null && !deliveredToHousehold))
                throw Invalid($"products/{row.Id}/delivery", "recorded delivery has no corresponding customer holdings");
        }

        foreach (var row in receipts.Values)
            if (string.IsNullOrWhiteSpace(row.Source) || string.IsNullOrWhiteSpace(row.Precision) || row.Prerequisites == null ||
                row.CompanyId != null && (!firms.TryGetValue(row.CompanyId, out var firm) || row.AcquiredOn < firm.FoundedOn || row.AcquiredOn >= cutoff) ||
                row.CompanyId == null && row.AcquiredOn > new DateOnly(FirstYear, 1, 1) &&
                    (!fictionalLanguages || !row.TechId.StartsWith("language.CUSTOM_LANG_", StringComparison.Ordinal) || row.AcquiredOn >= cutoff) ||
                row.SourceCompanyId != null && (row.SourceCompanyId == row.CompanyId || !firms.ContainsKey(row.SourceCompanyId) ||
                    !Known(row.TechId, row.SourceCompanyId, row.AcquiredOn.AddDays(-1))) ||
                row.Prerequisites.Any(id => id == row.TechId || !Known(id, row.CompanyId, row.AcquiredOn)))
                throw Invalid($"technology/{row.EvidenceId}", "invalid timing, holder or prerequisite");
        foreach (var row in projects.Values)
            if (!firms.TryGetValue(row.CompanyId, out var firm) || !firm.Active || row.NextMilestoneOn < cutoff ||
                row.Staff < 0 || row.Staff > firm.Staff || row.Progress is < 0 or >= 1 || row.Invested < 0 || string.IsNullOrWhiteSpace(row.TechId))
                throw Invalid($"projects/{row.Id}", "invalid assignment, investment or milestone");
        foreach (var row in contracts.Values)
        {
            if (!firms.TryGetValue(row.SellerId, out var firm) || row.OriginRegionId != firm.RegionId || !EconomicRegionCatalog.IsActive(row.RegionId) ||
                row.BuyerId == null || !row.BuyerId.StartsWith("external/", StringComparison.Ordinal) || row.Quantity <= 0 ||
                (row.Delivered != 0 && row.Delivered != row.Quantity) || row.Paid != 0 || row.Total <= 0 || row.PayOn < cutoff ||
                row.PayOn < row.DeliverOn || row.Delivered == 0 && row.DeliverOn < cutoff ||
                row.Delivered > 0 && (row.DeliverOn >= cutoff || !accounts.ContainsKey(row.BuyerId)) ||
                row.ProductId != null && (!products.TryGetValue(row.ProductId, out var product) || product.CompanyId != row.SellerId ||
                    !product.Stocks.Any(stock => stock.RegionId == row.RegionId)))
                throw Invalid($"contracts/{row.Id}", "invalid parties, timing, amount or inventory reference");
            if (row.Delivered == 0) Expect(row.Id, row.DeliverOn, WorldAnnualEventKind.Delivery, row.SellerId);
            Expect(row.Id, row.PayOn, WorldAnnualEventKind.Payment, row.SellerId);
        }
        foreach (var row in loans.Values)
        {
            if (!firms.ContainsKey(row.CompanyId) || !accounts.ContainsKey(row.LenderId) || row.Principal <= 0 || row.AnnualRate <= 0 || row.DueOn < cutoff)
                throw Invalid($"loans/{row.Id}", "invalid parties, principal, interest or due date");
            Expect(row.Id, row.DueOn, WorldAnnualEventKind.LoanPayment, row.CompanyId);
        }
        if (!validEvents || events.Count != 0)
            throw Invalid("pendingEvents", "posting order or due schedule does not match outstanding obligations");
        // Unique event IDs break all ties in EventOrder, so adjacent checks suffice.
        for (int i = 1; i < snapshot.PendingEvents.Length; i++)
            if (EventOrder.Compare(snapshot.PendingEvents[i - 1], snapshot.PendingEvents[i]) > 0)
                throw Invalid("pendingEvents", "posting order or due schedule does not match outstanding obligations");
        foreach (var region in snapshot.Regions)
        {
            var (active, employed) = firmTotals.GetValueOrDefault(region.RegionId);
            var (installed, institutional) = computerTotals.GetValueOrDefault(region.RegionId);
            if (region.ActiveFirms != active || region.Employed != employed ||
                region.InstitutionalComputers != institutional || region.InstalledComputers != installed)
                throw Invalid($"regions/{region.RegionId}", "business register or device counter does not match the underlying ledger");
        }

        void Expect(string id, DateOnly due, WorldAnnualEventKind kind, string company)
        {
            if (!events.Remove(id + "/" + kind, out var row) || row.DueOn != due || row.Kind != kind ||
                row.EntityId != company || row.ContractId != id)
                validEvents = false;
        }
    }

    private static void AddPoolEmployment(Dictionary<string, (int Active, long Employed)> totals,
        IEnumerable<WorldAnnualServicePool> pools)
    {
        foreach (var pool in pools)
        {
            var (active, employed) = totals.GetValueOrDefault(pool.RegionId);
            totals[pool.RegionId] = (active, checked(employed + pool.Staff));
        }
    }

    private static void ValidateServicePools(WorldAnnualServicePool[] pools, int closedYear, bool registered, string path)
    {
        if (pools == null) return;
        string previous = null;
        foreach (var pool in pools)
        {
            if (pool == null || !registered || !WorldAnnualRegistration.IsEconomyId(pool.EconomyId) ||
                StringComparer.Ordinal.Compare(previous, pool.EconomyId) >= 0 || !EconomicRegionCatalog.IsActive(pool.RegionId) ||
                EconomicRegionCatalog.ForEconomy(pool.EconomyId) != pool.RegionId || pool.Count <= 0 || pool.Staff < 0 ||
                pool.Cash < 0 || pool.Revenue < 0 || pool.FirstYear < FirstYear || pool.FirstYear > closedYear)
                throw Invalid(path, "invalid economy order, registration, founding year or balance");
            previous = pool.EconomyId;
        }
    }

    private static void ValidateGameClassification(WorldAnnualProduct product, bool requireClassification)
    {
        if (product.Genre == null && product.Theme == null && product.ClassificationVersion == null)
        {
            if (requireClassification && product.Kind == WorldAnnualProductKind.Game)
                throw Invalid($"products/{product.Id}/classification", "new game is missing classification");
            return;
        }
        if (product.Kind != WorldAnnualProductKind.Game || product.ClassificationVersion != ClassificationVersion ||
            product.Genre is not { } genre || product.Theme is not { } theme ||
            !GameChoices.Value.Genres.Contains(genre) || !GameChoices.Value.Themes.Contains(theme))
            throw Invalid($"products/{product.Id}/classification", "invalid genre, theme or classification version");
    }

    private static void ValidateRegions(WorldAnnualRegion[] rows, string path)
    {
        if (rows == null || !rows.Select(row => row?.RegionId).SequenceEqual(Regions))
            throw Invalid($"{path}/regions", "invalid economic region coverage or order");
        foreach (var row in rows)
            if (row.Population <= 0 || row.OfflineComputerUsers < 0 || row.ConnectedComputerUsers < 0 || row.MobileOnlyUsers < 0 ||
                row.OfflineComputerUsers + row.ConnectedComputerUsers + row.MobileOnlyUsers > row.Population || row.InstalledComputers < 0 ||
                row.InstitutionalComputers < 0 || row.InstitutionalComputers > row.InstalledComputers || row.HardwareSales < 0 ||
                row.GameReleases < 0 || row.GameSales < 0 || row.ActiveFirms < 0 || row.Employed < 0 || row.LaborPool < row.Employed ||
                row.LaborPool > row.Population || row.IncomePerConsumer <= 0 || row.HouseholdSpending < 0 || row.InstitutionalSpending < 0 ||
                string.IsNullOrWhiteSpace(row.MacroSource) || string.IsNullOrWhiteSpace(row.AdoptionMethod))
                throw Invalid($"{path}/regions/{row.RegionId}", "invalid population, adoption, business or spending counter");
    }

    private static Dictionary<string, T> Unique<T>(T[] rows, Func<T, string> key, string path) where T : class
    {
        if (rows == null) throw Invalid(path, "missing rows");
        var result = new Dictionary<string, T>(rows.Length, StringComparer.Ordinal);
        foreach (var row in rows)
        {
            string id = row == null ? null : key(row);
            if (string.IsNullOrWhiteSpace(id) || !result.TryAdd(id, row))
                throw Invalid(path, "missing or duplicate stable ID");
        }
        return result;
    }

    private static InvalidDataException Invalid(string path, string reason) => new($"World annual history/{path}: {reason}");
}
