using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorldAnnualHandoffLedger AnnualHandoff { get; set; }
}

// The annual snapshot is frozen. This ledger owns obligations and research after the cutoff.
public sealed class WorldAnnualHandoffLedger
{
    public string GenerationId { get; init; }
    public string SnapshotHash { get; init; }
    public int ClosedMonth { get; set; } = -1;
    public Dictionary<string, WorldAnnualCarryFirm> Firms { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> HardwareModels { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> ReservedInventory { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, Dictionary<string, WorldAnnualStockBalance>> GameAndSoftwareInventory { get; set; }
    public Dictionary<string, WorldAnnualDeliveryReceipt> Deliveries { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, WorldAnnualHouseholdInstallation> HouseholdInstallations { get; init; } = new(StringComparer.Ordinal);
    public WorldAnnualCustodiedStock[] ExitedHardwareInventory { get; set; }
    public HashSet<string> CompletedEvents { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, DateOnly> DeferredLoanDates { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, WorldAnnualCarryProject> Projects { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, decimal> ExternalCashChanges { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, decimal> ExternalPayableChanges { get; init; } = new(StringComparer.Ordinal);
}

public sealed class WorldAnnualCarryFirm
{
    public decimal ClosedCash { get; set; }
    public decimal RestrictedCash { get; set; }
    public decimal Receivables { get; set; }
    public decimal Payables { get; set; }
    public decimal Debt { get; set; }
    public decimal FixedAssets { get; init; }
    public decimal AccumulatedDepreciation { get; init; }
    public decimal PaidInCapital { get; init; }
    public decimal RetainedEarnings { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal SubsidiaryInvestment { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string FoundingSource { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string FoundingParentId { get; init; }
}

public sealed record WorldAnnualCarryProject(decimal Progress, decimal Invested, int Staff, DateOnly NextMilestoneOn);
public sealed record WorldAnnualDeliveryReceipt(DateOnly DeliveredOn, int CloseMonth, string ProductId, string RegionId,
    long Units, bool Institutional, bool RivalShipment)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string ContractId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasInstallationEvidence { get; init; }
}

public partial class GameManager
{
    internal static int AnnualHandoffMonth(int openingYear, DateOnly date) => checked((date.Year - openingYear) * 12 + date.Month - 1);

    internal string AnnualHandoffStudioKey(string name) => DmAnnualStudioIndex.Find(AnnualHistory?.Snapshot, name);

    // Enterprise begins its first playable month before freezing the firm units.
    private void ImportAnnualFirmCountries(int month)
    {
        if (month != 1 || AnnualHistory?.Snapshot is not { RegistrationVersion: not null, RegistrationFingerprint: not null } snapshot)
            return;
        if (DynamicMarket.Enterprise?.OpenMonth != month)
            throw new InvalidOperationException("Annual company countries require an open enterprise month");
        foreach (var firm in snapshot.Firms)
        {
            if (!firm.Active || firm.RegisteredEconomyId is not { } economy || string.IsNullOrWhiteSpace(firm.RegistrationSource))
                continue;
            int companyId = Industry.CompanyRegister.Find(firm.Id);
            RecordDmFirmCountry(companyId, firm.RegionId, economy, month);
        }
    }

    private const int AnnualOpeningSystemMajor = 1;
    private static string AnnualTechnologyCompany(string annualFirmId) => "studio/" + annualFirmId;
    private static string AnnualOpeningSystemId(WorldAnnualProduct product) => product.Id.ToUpperInvariant();

    private int? AnnualOpeningSystemVersion(string id) =>
        AnnualOpeningSystemVersion(AnnualHistory?.Snapshot, id, UseRivalToolPlanReference, RivalToolRouteTiming);

    private static int? AnnualOpeningSystemVersion(WorldAnnualSnapshot snapshot, string id, bool reference,
        RivalToolPlanTiming timing = null)
    {
        if (snapshot == null) return null;
        if (snapshot.OperatingSystems != null) return WorldAnnualTechnologyIndex.For(snapshot).PlatformVersion(id)?.Major;
        if (timing == null)
        {
            bool found = reference
                ? snapshot.Products.Any(product => product.Kind == WorldAnnualProductKind.Computer && AnnualOpeningSystemId(product) == id)
                : DmAnnualOpeningSystemIndex.Contains(snapshot, id);
            return found ? AnnualOpeningSystemMajor : null;
        }

        bool exists;
        using (new RivalToolPlanTimer(timing, reference ? "AnnualScan" : "AnnualIndex"))
        {
            if (!reference) exists = DmAnnualOpeningSystemIndex.Contains(snapshot, id);
            else
            {
                int visited = 0;
                exists = snapshot.Products.Any(product =>
                {
                    visited++;
                    return product.Kind == WorldAnnualProductKind.Computer && AnnualOpeningSystemId(product) == id;
                });
                timing.CountAnnualLookup("AnnualScanRows", visited);
            }
        }
        timing.CountAnnualLookup(reference
            ? (exists ? "AnnualScanHits" : "AnnualScanMisses")
            : (exists ? "AnnualIndexHits" : "AnnualIndexMisses"), 1);
        return exists ? AnnualOpeningSystemMajor : null;
    }

    private static bool AnnualHouseholdDesktop(WorldAnnualProduct product) =>
        product.Kind == WorldAnnualProductKind.Computer && product.TechId == "device.Desktop";

    // The mapping is complete before the ledger is published. A new career or reload owns a new ledger.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorldAnnualHandoffLedger, AnnualModelLookup> openingModels = new();

    private static AnnualModelLookup OpeningModels(IndustryCampaignData state)
    {
        if (state.AnnualHandoff is not { } ledger || state.AnnualHistory?.Snapshot == null) return null;
        if (openingModels.TryGetValue(ledger, out var lookup)) return lookup;
        return openingModels.GetValue(ledger, _ => new AnnualModelLookup(state));
    }

    private static WorldAnnualProduct AnnualHardwareProduct(IndustryCampaignData state, string owner, int model)
    {
        return owner == null ? null : OpeningModels(state)?.Find(owner, model);
    }

    // Preserve first-match semantics for historical names and model numbers.
    private sealed class AnnualModelLookup
    {
        private readonly Dictionary<string, string> companies = new(StringComparer.Ordinal);
        private readonly Dictionary<(string, int), WorldAnnualProduct> products = new();

        internal AnnualModelLookup(IndustryCampaignData state)
        {
            if (state.AnnualHistory?.Snapshot is not { } snapshot || state.AnnualHandoff?.HardwareModels is not { } models) return;
            foreach (var firm in snapshot.Firms) companies.TryAdd(firm.Name, firm.Id);
            foreach (var product in snapshot.Products)
                if (models.TryGetValue(product.Id, out int model)) products.TryAdd((product.CompanyId, model), product);
        }

        internal WorldAnnualProduct Find(string owner, int model) =>
            companies.TryGetValue(owner, out var id) ? products.GetValueOrDefault((id, model)) : null;
    }

    private static bool ValidAnnualOrLiveModel(IndustryCampaignData state, string owner, int model, IndustryRivalModel sale, int month, AnnualModelLookup lookup = null)
    {
        if (SavedMonth(model, month / 3) && SavedMonth(sale.FirstShipment, month) && sale.FirstShipment / 3 >= model) return true;
        var historical = lookup == null ? AnnualHardwareProduct(state, owner, model) : lookup.Find(owner, model);
        if (historical is not { Kind: WorldAnnualProductKind.Computer } product || sale.FirstShipment > month)
            return false;
        if (product.FirstDeliveredOn is { } first)
            return sale.FirstShipment == AnnualHandoffMonth(state.AnnualHistory.StartYear, first);
        return sale.FirstShipment >= 0;
    }

    private static bool AnnualCompanyClosure(IndustryCampaignData state, CompetitorClosure closure, ILookup<string, WorldAnnualFirm> byName = null) =>
        state.AnnualHistory is { } history && (byName?[closure.Name] ?? history.Snapshot.Firms).Any(firm => firm.Name == closure.Name &&
            firm.ExitedOn is { } exited && AnnualHandoffMonth(history.StartYear, exited) == closure.Closed &&
            AnnualHandoffMonth(history.StartYear, firm.FoundedOn) == closure.Founded &&
            (state.CompanyRegister.Find(firm.Id) == closure.Id || state.CompanyRegister.Find(firm.Name) == closure.Id));

    private static string AnnualHandoffAsset(string industry) => industry switch
    {
        "hardware" => "hardware",
        "games" => "studio",
        _ => "software"
    };

    internal static void ValidateAnnualIndustryHandoff(WorldAnnualHistoryState history)
    {
        var snapshot = history?.Snapshot ?? throw new JsonException("Missing annual industry snapshot");
        var cutoff = new DateOnly(history.StartYear, 1, 1);
        if (snapshot.Firms is null || snapshot.Products is null || snapshot.Technologies is null || snapshot.Projects is null ||
            snapshot.Contracts is null || snapshot.PendingEvents is null || snapshot.Loans is null || snapshot.ExternalAccounts is null ||
            snapshot.ClosedThrough != cutoff.AddDays(-1))
            throw new JsonException("Incomplete annual industry snapshot");
        var names = new HashSet<string>(StringComparer.Ordinal);
        var firms = new Dictionary<string, WorldAnnualFirm>(StringComparer.Ordinal);
        var brandCombinations = new HashSet<int>();
        foreach (var firm in snapshot.Firms)
        {
            if (firm == null || string.IsNullOrWhiteSpace(firm.Id) || string.IsNullOrWhiteSpace(firm.Name) ||
                firm.Name == RivalPlayer || !names.Add(firm.Name) || !firms.TryAdd(firm.Id, firm) ||
                firm.FoundedOn > cutoff || firm.ExitedOn is { } exit && (exit < firm.FoundedOn || exit >= cutoff) ||
                firm.Staff < 0 || firm.Reputation is < 0 or > 1 || !EconomicRegionCatalog.IsActive(firm.RegionId) ||
                firm.Cash < 0 || firm.RestrictedCash < 0 || firm.RestrictedCash > firm.Cash || firm.SubsidiaryInvestment < 0)
                throw new JsonException($"Invalid annual opening firm {firm?.Id}");
            if (firm.BinaryNameId is int brand)
            {
                int combination = BrandNameCodec.CombinationIndex(brand);
                if (combination < 0 || !brandCombinations.Add(combination))
                    throw new JsonException($"Invalid annual opening brand {firm.Id}");
            }
        }
        var products = new Dictionary<string, WorldAnnualProduct>(StringComparer.Ordinal);
        foreach (var product in snapshot.Products)
        {
            if (product == null || string.IsNullOrWhiteSpace(product.Id) || !SoftwareProject.ValidTitle(product.Name) ||
                !products.TryAdd(product.Id, product) || !firms.TryGetValue(product.CompanyId, out var owner) ||
                product.ReleasedOn < owner.FoundedOn || product.ReleasedOn >= cutoff || product.SupportEndsOn <= product.ReleasedOn ||
                product.Stocks == null || product.UnitCost < 0 || product.UnitPrice <= 0 ||
                product.Stocks.Any(stock => stock == null || !EconomicRegionCatalog.IsActive(stock.RegionId) ||
                    stock.OnHand is < 0 or > int.MaxValue || stock.Locked < 0 || stock.Locked > stock.OnHand ||
                    stock.InTransit is < 0 or > int.MaxValue || stock.ActiveUnits < 0 || stock.SoldToDate < 0))
                throw new JsonException($"Invalid annual opening product {product?.Id}");
        }
        foreach (var project in snapshot.Projects)
        {
            if (project == null || !firms.TryGetValue(project.CompanyId, out var owner) || !owner.Active ||
                WorldTechCatalog.PrerequisitesFor(project.TechId) == null || project.Progress is < 0 or >= 1 ||
                project.Invested < 0 || project.Staff < 0 || project.Staff > owner.Staff || project.NextMilestoneOn < cutoff)
                throw new JsonException($"Invalid annual opening research {project?.Id}");
        }
        var established = snapshot.Technologies.GroupBy(row => row.TechId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Min(row => row.AcquiredOn), StringComparer.Ordinal);
        foreach (var row in snapshot.Technologies)
        {
            var prerequisites = snapshot.Languages != null && row.CompanyId == null &&
                row.TechId.StartsWith("language.CUSTOM_LANG_", StringComparison.Ordinal)
                ? Array.Empty<string>() : WorldTechCatalog.PrerequisitesFor(row.TechId);
            if (row.AcquiredOn > cutoff || row.CompanyId != null && !firms.ContainsKey(row.CompanyId) || prerequisites == null ||
                !prerequisites.All(id => established.TryGetValue(id, out var date) && date <= row.AcquiredOn))
                throw new JsonException($"Invalid annual technology dependency {row.TechId}");
        }
    }

    internal void ApplyAnnualIndustryHandoff()
    {
        foreach (int _ in AnnualHandoffSteps()) { }
    }

    // Career boot owns a single enumeration and completes it before exposing the opening.
    internal IEnumerable<int> AnnualHandoffSteps()
    {
        if (AnnualHistory is not { } history || GameMonth != 0) yield break;
        if (Industry.AnnualHandoff is { } applied)
        {
            if (applied.GenerationId != history.GenerationId || applied.SnapshotHash != history.SnapshotHash)
                throw new InvalidOperationException("A different annual opening has already been applied");
            yield break;
        }
        const int firmsPerStep = 64;
        int step = 0;
        var snapshot = history.Snapshot;
        var cutoff = new DateOnly(history.StartYear, 1, 1);
        Industry.Replay ??= new() { Seed = history.WorldSeed };
        var handoff = new WorldAnnualHandoffLedger
        {
            GenerationId = history.GenerationId, SnapshotHash = history.SnapshotHash,
            GameAndSoftwareInventory = WorldAnnualStockHandoff.Open(snapshot.Products),
            ExitedHardwareInventory = OpeningExitedHardwareInventory(snapshot)
        };
        var works = snapshot.Products.ToLookup(product => product.CompanyId, StringComparer.Ordinal);
        var languagePublishers = (snapshot.Languages ?? []).Where(language => language.OriginCompanyId != null)
            .Select(language => language.OriginCompanyId).ToHashSet(StringComparer.Ordinal);
        var systemPublishers = (snapshot.OperatingSystems?.Families ?? []).Select(family => family.PublisherId)
            .ToHashSet(StringComparer.Ordinal);
        var inheritedObligations = AnnualObligationCompanies(snapshot);
        foreach (var product in snapshot.Products.Where(product => !WorldAnnualStockHandoff.Owns(product)))
        {
            long reserved = product.Stocks.Sum(row => row.Locked + row.InTransit);
            if (reserved > 0) handoff.ReservedInventory.Add(product.Id, reserved);
        }
        yield return ++step;

        MarketRivals.Seed = (int)(history.WorldSeed % (int.MaxValue - 1)) + 1;
        Population.ExchangeMigrated = true;
        Population.Regions = OpeningRegionalRules.Regions.Select(region => new CompetitorRegionalPool(region.Id,
            PopRules.OpeningDeveloperCount(region.Id, history.StartYear), 0, region.Piracy, region.Gray)).ToArray();
        var archivedIds = Population.Archive.Select(closed => closed.Id).ToHashSet();
        var openingFirms = new Dictionary<string, IndustryRivalFirm>(StringComparer.Ordinal);
        foreach (var rival in MarketRivals.Firms)
            if (rival.Name != null) openingFirms.TryAdd(rival.Name, rival);
        AdmitPopulationCompany(0, RivalPlayer, 0, CompetitorTier.Full, "studio", openingArchiveIds: archivedIds);
        int firmsInStep = 0;
        foreach (var firm in snapshot.Firms.OrderBy(firm => firm.FoundedOn).ThenBy(firm => firm.Id, StringComparer.Ordinal))
        {
            if (firmsInStep == firmsPerStep)
            {
                firmsInStep = 0;
                yield return ++step;
            }
            firmsInStep++;
            var products = works[firm.Id];
            Industry.Replay.StudioKeys.TryAdd(firm.Name, firm.Id);
            string key = firm.Id;
            Industry.CompanyRegister.Register(key);
            if (firm.BinaryNameId is int brand) Industry.CompanyRegister.RecordBrand(key, brand);
            int id = Industry.CompanyRegister.Find(key);
            int founded = AnnualHandoffMonth(history.StartYear, firm.FoundedOn);
            var office = new CompanyOffice(firm.RegionId, "entry-region-rule");
            string asset = AnnualHandoffAsset(firm.Industry);
            if (RequiresAnnualCarryFirm(firm, inheritedObligations))
                handoff.Firms.Add(firm.Id, new() { ClosedCash = firm.Active ? 0 : firm.Cash - firm.RestrictedCash,
                    RestrictedCash = firm.RestrictedCash, Receivables = firm.Receivables,
                    Payables = firm.Payables, Debt = firm.Debt, FixedAssets = firm.FixedAssets,
                    AccumulatedDepreciation = firm.AccumulatedDepreciation, PaidInCapital = firm.PaidInCapital,
                    RetainedEarnings = firm.RetainedEarnings, SubsidiaryInvestment = firm.SubsidiaryInvestment,
                    FoundingSource = firm.FoundingSource, FoundingParentId = firm.FoundingParentId });
            if (!firm.Active)
            {
                Population.Archive.Add(new(id, firm.Name, CompetitorTier.Specialist, founded,
                    AnnualHandoffMonth(history.StartYear, firm.ExitedOn.Value), firm.Staff, (double)firm.Debt, asset, -1, [])
                    {
                         RegisteredOffice = office,
                         Works = products.Where(row => row.Kind == WorldAnnualProductKind.Game).Select(row => new CompetitorLegacyWork(row.Id,
                             row.Name, AnnualHandoffMonth(history.StartYear, row.ReleasedOn),
                             (int)Math.Min(int.MaxValue, row.Stocks.Sum(stock => stock.SoldToDate)), 0,
                             row.Genre.GetValueOrDefault(), row.Theme.GetValueOrDefault(), null, null)).ToArray()
                    });
                archivedIds.Add(id);
                continue;
            }
            var wallet = new StudioWallet(0, 0).Post(0, StudioCashRounding.Nearest, firm.Cash - firm.RestrictedCash);
            var studio = new AIStudio { Name = firm.Name, FoundedMonth = founded, Money = wallet.Balance, CashRemainder = wallet.Remainder,
                EmployeeCount = firm.Staff, Reputation = (int)Math.Round(firm.Reputation * 100), SharesOutstanding = 0, SharePrice = 0 };
            _competitor.Studios.Add(studio);
            var computers = products.Where(product => product.Kind == WorldAnnualProductKind.Computer)
                .OrderBy(product => product.ReleasedOn).ThenBy(product => product.Id, StringComparer.Ordinal).ToArray();
            var departments = AnnualOperatingDepartments(firm, products, cutoff);
            if (languagePublishers.Contains(firm.Id)) departments.Add(EmpireKind.Compiler);
            if (systemPublishers.Contains(firm.Id)) departments.Add(EmpireKind.OS);
            bool manufacturer = departments.Contains(EmpireKind.Hardware);
            IndustryRivalFirm runtimeFirm = null;
            if (computers.Length > 0 || manufacturer)
            {
                runtimeFirm = new IndustryRivalFirm { Name = firm.Name, Asset = asset, Type = "silicon", Performance = RivalBasePerformance,
                    Price = computers.Length == 0 ? 0 : (double)computers[^1].UnitPrice };
                studio.Strategy = RivalStrategy(CompetitorSpeciesIdentity.FromLegacyProfile(runtimeFirm.Type, asset));
                MarketRivals.Firms.Add(runtimeFirm);
                openingFirms.TryAdd(runtimeFirm.Name, runtimeFirm);
                for (int i = 0; i < computers.Length; i++)
                    ImportAnnualHardware(runtimeFirm, computers[i], firm.RegionId, history.StartYear,
                        i == computers.Length - 1 ? 0 : 10_000 + i, handoff);
            }
            var company = AdmitPopulationCompany(id, firm.Name, founded,
                manufacturer ? CompetitorTier.Full : CompetitorTier.Specialist, asset, office, studio, runtimeFirm,
                archivedIds, openingFirms);
            company.Divisions.RemoveAll(division => !departments.Contains(division.Kind));
            foreach (var department in departments)
                if (!company.Divisions.Exists(division => division.Kind == department))
                    company.Divisions.Add(new() { Kind = department, Hub = firm.RegionId, Hubs = [firm.RegionId] });
            // No legacy compiler estate predates an annual admission. Keep the evidenced departments at the first organization close.
            company.CompilerEstateBound = true;
            SyncPopulationJobs(company, studio, runtimeFirm);
            foreach (var product in AnnualStudioGames(products))
                studio.Releases.Add(new() { Name = product.Name, ReleaseMonth = AnnualHandoffMonth(history.StartYear, product.ReleasedOn),
                    Sales = (int)Math.Min(int.MaxValue, product.Stocks.Sum(stock => stock.SoldToDate)), EngineSlot = -1,
                    Genre = product.Genre.GetValueOrDefault(), Theme = product.Theme.GetValueOrDefault(),
                    WorkSerial = ++studio.LastWorkSerial });
        }
        yield return ++step;

        ApplyAnnualFoundingOwnership(snapshot.Firms);
        yield return ++step;

        foreach (var row in snapshot.Technologies.OrderBy(row => row.AcquiredOn).ThenBy(row => row.EvidenceId, StringComparer.Ordinal))
            WorldTechnology.Record(new(row.TechId, row.CompanyId == null ? null : AnnualTechnologyCompany(row.CompanyId),
                WorldTechEvidenceKind.Snapshot, row.Source, null, row.EvidenceId,
                row.SourceCompanyId == null ? null : AnnualTechnologyCompany(row.SourceCompanyId)));
        ProjectDefaultStartChoices(WorldTechnology);
        foreach (var row in snapshot.Projects)
            handoff.Projects.Add(row.Id, new(row.Progress, row.Invested, row.Staff, row.NextMilestoneOn));
        Industry.AnnualHandoff = handoff;
        yield return ++step;

        InitializeAnnualCareerTechnology();
        yield return ++step;

        InitializeAnnualHouseholds();
        yield return ++step;

        Industry.Background = OpenBackgroundEconomy();
        Industry.Internet = InternetEvolution.Normalize(InternetPolicy.CreateOpening(WorldAnnualEngine.FirstYear));
        Industry.InternetMarket = new InternetEconomyState();
        yield return ++step;
    }

    private static List<EmpireKind> AnnualOperatingDepartments(WorldAnnualFirm firm, IEnumerable<WorldAnnualProduct> products, DateOnly cutoff)
    {
        var departments = new List<EmpireKind>();
        if (firm.Industry is "hardware" or "games" or "software")
            departments.Add(PopulationDepartment(AnnualHandoffAsset(firm.Industry)));
        foreach (var product in products.Where(product => product.SupportEndsOn > cutoff))
        {
            var department = product.Kind switch
            {
                WorldAnnualProductKind.Computer => EmpireKind.Hardware,
                WorldAnnualProductKind.Game => EmpireKind.Games,
                WorldAnnualProductKind.Software => EmpireKind.Software,
                _ => (EmpireKind?)null
            };
            if (department is { } kind && !departments.Contains(kind)) departments.Add(kind);
        }
        return departments;
    }

    private static void ImportAnnualHardware(IndustryRivalFirm firm, WorldAnnualProduct product, string home, int openingYear,
        int model, WorldAnnualHandoffLedger handoff)
    {
        var book = firm.Manufacturing ??= new();
        int release = AnnualHandoffMonth(openingYear, product.ReleasedOn);
        var blueprint = new IndustryHardwareBlueprint { Form = IndustryDevice.Desktop, Price = (double)product.UnitPrice,
            Workstation = !AnnualHouseholdDesktop(product) };
        long active = product.Stocks.Sum(row => row.ActiveUnits);
        long sold = product.Stocks.Sum(row => row.SoldToDate);
        var live = new IndustryHardwareProduct { Id = model + 1, Name = product.Name, Blueprint = blueprint, LaunchMonth = release,
            GenerationMonth = release, FirstShipmentBom = (double)product.UnitCost, ShippedUnits = sold, PlayerUnits = active,
            Runout = product.SupportEndsOn <= new DateOnly(openingYear, 1, 1) };
        foreach (var row in product.Stocks)
        {
            int free = checked((int)(row.OnHand - row.Locked));
            if (free == 0) continue;
            if (row.RegionId == home) live.ReceiveStock(free, (double)(free * product.UnitCost), home);
            else book.Dealers.Shelves.Add(new(live.Id, row.RegionId, free, (double)product.UnitPrice)
                { Origin = home, UnitBasis = (double)product.UnitCost });
        }
        // The engineering catalogue is indexed by playable quarters. Historical masks
        // live with their manufactured products, where StoredRivalBlueprint also looks.
        if (model == 0) firm.ModelBlueprints.Add(model, blueprint);
        book.Models.Add(live);
        handoff.HardwareModels.Add(product.Id, model);
        if (sold > 0 && product.FirstDeliveredOn is DateOnly shipped)
        {
            // The snapshot knows the date but not the size or finances of the first shipment.
            live.FirstSale = new() { Month = AnnualHandoffMonth(openingYear, shipped) };
            firm.ShippedModels.Add(model, new(AnnualHandoffMonth(openingYear, shipped), active, blueprint.Medium)
            {
                ShippedUnits = sold,
                FirstFlagshipInstall = product.FirstHouseholdDeliveryOn is DateOnly first ? AnnualHandoffMonth(openingYear, first) : null
            });
        }
    }

    private void InitializeAnnualHouseholds()
    {
        var state = DynamicMarket.Cohorts;
        var groups = AnnualHistory.OpeningRegions.SelectMany(row => AnnualHouseholdGroups(row, AnnualHistory.StartYear));
        var regions = EconomicRegionCatalog.ActiveIds;
        var sources = BuildAnnualOpeningHouseholdSources().ToLookup(source => source.Region, StringComparer.Ordinal);
        DmCohortService.SeedOpeningAssets(state, groups, DmCohortGroupRegion, regions.SelectMany(region => sources[region]), AnnualHistory.WorldSeed);
        DmCountryUnits.ExpandOpeningPopulation(state, AnnualHistory.StartYear);
        foreach (string region in regions)
            state.OpeningDeviceCoverage[region] = sources[region].Select(row =>
                new DmCohortDeviceCoverage(row.PlatformId, row.SystemId, row.HardwareId, row.SystemMajor, row.Units, false, row.Id)).ToList();
    }

    private IEnumerable<DmCohortOpeningSource> BuildAnnualOpeningHouseholdSources()
    {
        if (WorldAnnualOsQueries.For(AnnualHistory.Snapshot) is { } systems)
        {
            foreach (var row in systems.OpeningInstallations)
                if (!row.Institutional && AnnualHouseholdSource(row, 1) is { } source) yield return source;
            yield break;
        }
        var activeRegions = EconomicRegionCatalog.ActiveIds.ToHashSet(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var product in AnnualHistory.Snapshot.Products)
        {
            if (product.Kind != WorldAnnualProductKind.Computer) continue;
            seen.Clear();
            foreach (var stock in product.Stocks)
            {
                // The first stock row for each region supplies the opening count, even if it has no active units.
                if (!activeRegions.Contains(stock.RegionId) || !seen.Add(stock.RegionId) || stock.ActiveUnits <= 0) continue;
                if (AnnualHouseholdSource(product, stock, 1) is { } source) yield return source;
            }
        }
    }

    internal void InitializeAnnualCareerTechnology()
    {
        var history = AnnualHistory;
        var prior = TechAvailability;
        TechAvailability = NewAnnualTechnologyAvailability(history.StartYear, 0);
        TechAvailability.CopyDeploymentBindingsFrom(prior);
        RestoreAnnualTechnologyAvailability(TechAvailability, history);
        RestoreAnnualOpeningLanguagePortfolio(history);
        var names = history.Snapshot.Firms.ToDictionary(row => row.Id, row => row.Name, StringComparer.Ordinal);
        int startDay = new DateOnly(history.StartYear, 1, 1).DayNumber;
        var operatingByName = _competitor.Studios.Where(s => s.IsOperating).ToDictionary(s => s.Name, StringComparer.Ordinal);
        foreach (var product in history.Snapshot.Products.Where(row => row.Kind == WorldAnnualProductKind.Software))
        {
            if (!operatingByName.TryGetValue(names[product.CompanyId], out var studio) ||
                AnnualProductPlatform(product) is not { } platform) continue;
            var target = new SoftwareSystemSupport(platform.Id, platform.Major);
            if (product.PlatformTarget is { } build)
                target = target with { DevelopmentLanguageId = product.DevelopmentLanguageId ?? "ASM",
                    DevelopmentInstructionSets = [build.IsaId] };
            int launch = product.ReleasedOn.DayNumber - startDay;
            long users = product.Stocks.Sum(row => row.ActiveUnits + row.InstitutionalUnits);
            long orders = product.Stocks.Sum(row => row.SoldToDate);
            var plan = new SoftwareProject { Name = product.Name, DesktopId = product.Id, Year = product.ReleasedOn.Year, Progress = 100,
                Price = (int)Math.Clamp(Math.Round(product.UnitPrice), 1, int.MaxValue), LaunchDay = launch,
                ProductLine = new() { LanguageId = product.DevelopmentLanguageId ?? "ASM", Targets = [target] } };
            var release = new SoftwareRelease { Plan = plan, Users = users, Active = users, Orders = orders, Audience = users,
                F09ServiceEnded = product.SupportEndsOn.DayNumber <= startDay, LastCloseMonth = 0,
                ProductLine = new() { LaunchMonth = 0,
                    SupportedSystems = [target], RetailOrders = orders, ActiveRetailUsers = users } };
            foreach (var stock in product.Stocks)
                AddAnnualSoftwareCustomers(release, stock.RegionId, stock.ActiveUnits + stock.InstitutionalUnits, stock.SoldToDate, 0);
            _rivalProductResearch.SoftwareLibrary.Add(new(CompetitorAI.IndustryStudioId(studio), release));
            FixF10SoftwareAudience.InitializeCustomers(release, GameMonth);
        }
    }

    private static void AddAnnualSoftwareCustomers(SoftwareRelease release, string region, long active, long sold, int month)
    {
        if (sold <= 0 || release.ProductLine.SupportedSystems.FirstOrDefault() is not { } system) return;
        var line = release.ProductLine;
        if (!line.Regions.TryGetValue(region, out var account)) line.Regions.Add(region, account = new());
        var customers = account.SystemLedger(system, MarketDeviceForm.Computer);
        var licenses = FixF10SoftwareUpgrades.Licenses(account, line.MajorVersion);
        licenses[line.MajorVersion] = checked(licenses.GetValueOrDefault(line.MajorVersion) + sold);
        account.Orders = checked(account.Orders + sold);
        customers.Orders = checked(customers.Orders + sold);
        customers.Active = checked(customers.Active + active);
        customers.CustomerCohortsInitialized = true;
        if (active > 0) FixF10SoftwareAudience.AddUsers(customers, FixF10SoftwareAudience.SystemKey(system), active, month);
        account.SumBalances();
    }

    private static IEnumerable<DmCohortGroup> AnnualHouseholdGroups(WorldAnnualRegion region, int year)
    {
        var economies = EconomicRegionCatalog.Economies(region.RegionId).OrderBy(row => row.Code, StringComparer.Ordinal).ToArray();
        var census = economies.Select(row => EconomyData.Get(row.Code, year)).ToArray();
        long access = region.ComputerUsers + region.MobileOnlyUsers;
        long audience = Math.Min(region.Population, Math.Max(region.InstalledComputers, access + (region.Population - access) * 15 / 1000));
        var shares = DmCohortPartition(audience, census.Select(row => (decimal)row.Population).ToArray());
        for (int i = 0; i < economies.Length; i++)
        {
            var data = census[i];
            var tiers = DmCohortPartition(shares[i], [(decimal)data.LowShare, (decimal)data.MiddleShare, (decimal)data.HighShare]);
            for (int band = 0; band < tiers.Length; band++)
            {
                if (tiers[band] == 0) continue;
                string classId = band.ToString(CultureInfo.InvariantCulture);
                string id = $"dm.cohort.opening:{economies[i].Code}:{classId}";
                yield return new() { Id = id, EconomyId = economies[i].Code, ClassId = classId, PurposeId = "household",
                    CurrencyId = "legacy-market-cent", HardConstraintId = "opening-census", Layers = [new() { Id = id, Count = tiers[band] }] };
            }
        }
    }

    // The opening products are frozen and hash-validated. Live deliveries stay in the campaign ledger.
    private static readonly ConditionalWeakTable<WorldAnnualSnapshot,
        ILookup<string, (WorldAnnualProduct Product, WorldAnnualStock Stock)>> AnnualHouseholdStocks = new();

    internal IEnumerable<DmCohortOpeningSource> AnnualHandoffHouseholdSources(string region, int month)
    {
        // Physical retirement continues from the cutoff independently of vendor support.
        double survival = WorldAnnualOsQueries.HouseholdSurvival(month);
        if (WorldAnnualOsQueries.For(AnnualHistory.Snapshot) is { } systems)
        {
            foreach (var row in systems.HouseholdInstallations(region))
                if (AnnualHouseholdSource(row, survival) is { } source) yield return source;
            yield break;
        }
        var stocks = AnnualHouseholdStocks.GetValue(AnnualHistory.Snapshot, static snapshot => snapshot.Products
            .Where(product => product.Kind == WorldAnnualProductKind.Computer)
            .SelectMany(product => product.Stocks.DistinctBy(stock => stock.RegionId)
                .Where(stock => stock.ActiveUnits > 0).Select(stock => (Product: product, Stock: stock)))
            .ToLookup(row => row.Stock.RegionId, StringComparer.Ordinal));
        foreach (var (product, stock) in stocks[region])
            if (AnnualHouseholdSource(product, stock, survival) is { } source) yield return source;
    }

    private DmCohortOpeningSource AnnualHouseholdSource(WorldAnnualProduct product, WorldAnnualStock stock, double survival)
    {
        int released = AnnualHandoffMonth(AnnualHistory.StartYear, product.ReleasedOn);
        long units = (long)Math.Floor(stock.ActiveUnits * survival);
        return units > 0 ? new(stock.RegionId, Platform.PC.ToString(), AnnualOpeningSystemId(product), product.Id,
            AnnualOpeningSystemMajor, released, false, units) : null;
    }

    private DmCohortOpeningSource AnnualHouseholdSource(WorldAnnualOsInstallation row, double survival)
    {
        long units = WorldAnnualOsQueries.HouseholdUnits(row.Units, survival);
        int released = AnnualHandoffMonth(AnnualHistory.StartYear, row.Hardware.ReleasedOn);
        return units > 0 ? new(row.RegionId, Platform.PC.ToString(), row.TargetId, row.Hardware.Id,
            row.TargetMajor, released, false, units) : null;
    }

    private static (string System, int Major) AnnualCarryHardwareTarget(WorldAnnualSnapshot snapshot, WorldAnnualProduct product,
        WorldAnnualContract order)
    {
        if (snapshot.OperatingSystems == null) return (AnnualOpeningSystemId(product), AnnualOpeningSystemMajor);
        return order.PreinstalledTarget is { } target ? (target.SystemId, target.Major) :
            (WorldAnnualOsQueries.BareTargetId(product.InstructionSetId), WorldAnnualOsQueries.BareTargetMajor);
    }

    internal long AnnualInstitutionalComputers(string region, int month)
    {
        if (AnnualHistory is not { } history || Industry.AnnualHandoff is not { } ledger) return 0;
        var computers = history.Snapshot.Products.Where(product => product.Kind == WorldAnnualProductKind.Computer).ToArray();
        var productIds = computers.Select(product => product.Id).ToHashSet(StringComparer.Ordinal);
        long opening = computers.SelectMany(product => product.Stocks).Where(stock => stock.RegionId == region)
            .Sum(stock => stock.InstitutionalUnits);
        long carried = ledger.Deliveries.Values.Where(delivery => delivery.Institutional && delivery.RegionId == region &&
            delivery.CloseMonth <= month && productIds.Contains(delivery.ProductId)).Sum(delivery => delivery.Units);
        return checked(opening + carried);
    }
}
