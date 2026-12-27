using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public partial class GameManager
{
    private sealed record TechMarketModel(string Manufacturer, string Isa, bool Workstation, string EmbeddedSystem = null, int EmbeddedMajor = 0);
    private readonly record struct TechMarketPhysical(string Region, string Device, MarketDeviceForm Form, double Units, int Launch);
    private readonly record struct TechMarketInstall(string System, int Major, double Units);
    private readonly record struct TechMarketCohort(string Region, string Device, MarketDeviceForm Form, string System, int Major,
        string Isa, string Manufacturer, bool Bare, bool Institutional, int? EndSupport, int Launch);
    private sealed record TechMarketAnnualComputer(WorldAnnualProduct Product, string System, int Major, string Isa, bool Bare);
    private static readonly ConditionalWeakTable<WorldAnnualSnapshot, Dictionary<string, TechMarketAnnualComputer>> TechMarketAnnualComputers = new();
    private static readonly ConditionalWeakTable<WorldAnnualHistoryState, Dictionary<TechMarketCohort, double>> TechMarketOpeningCohorts = new();
    private static readonly ConditionalWeakTable<Dictionary<TechMarketCohort, double>, TechMarketSnapshot> TechMarketOpeningAudience = new();
    private static readonly ConditionalWeakTable<Dictionary<TechMarketCohort, double>, Dictionary<string, double>> TechMarketOpeningSystemTotals = new();
    private static readonly object TechMarketSnapshotKey = new();
    private static readonly object TechMarketAudienceKey = new();
    private static readonly object TechMarketCohortsKey = new();
    private static readonly object TechMarketSystemTotalsKey = new();

    internal TechMarketSnapshot ReadTechMarket() =>
        GameWizardPreview?.Get(TechMarketSnapshotKey, CaptureTechMarket) ?? CaptureTechMarket();

    internal TechMarketSnapshot ReadTechMarketAudience() =>
        GameWizardPreview?.Get(TechMarketAudienceKey, CaptureTechMarketAudience) ?? CaptureTechMarketAudience();

    private TechMarketSnapshot CaptureTechMarketAudience()
    {
        int month = GameMonth;
        if (!HasIndustryCampaign) return BuildTechMarketAudience(month, []);
        var cohorts = ReadTechMarketCohorts(month);
        return IsFrozenOpeningMarket(month, cohorts)
            ? TechMarketOpeningAudience.GetValue(cohorts, static rows => BuildTechMarketAudience(0, rows))
            : BuildTechMarketAudience(month, cohorts);
    }

    private static TechMarketSnapshot BuildTechMarketAudience(int month, IEnumerable<KeyValuePair<TechMarketCohort, double>> cohorts)
    {
        var devices = cohorts.Select(row =>
        {
            var c = row.Key;
            return new TechMarketDevice(c.Region, c.Device, c.Form, c.System, c.Major, c.Isa, c.Manufacturer, row.Value, 1, 0, c.EndSupport)
            { AudienceUnits = TechMarketAudienceUnits(c, row.Value), IsBareMetal = c.Bare };
        });
        return new(month, devices, [], [], EmptyTechMarketDevelopers, audienceOnly: true);
    }

    private static readonly IReadOnlyDictionary<string, double> EmptyTechMarketDevelopers =
        new ReadOnlyDictionary<string, double>(new Dictionary<string, double>(StringComparer.Ordinal));

    private static double TechMarketAudienceUnits(TechMarketCohort cohort, double units) =>
        cohort.Form is MarketDeviceForm.Computer or MarketDeviceForm.Console or MarketDeviceForm.Handheld or MarketDeviceForm.Mobile
            ? units * (cohort.Institutional ? WorldAnnualOsQueries.InstitutionalGameShare : 1) : 0;

    internal Func<string, double> CreateTechMarketSystemUnitsReader()
    {
        var totals = new Lazy<Dictionary<string, double>>(ReadTechMarketSystemTotals);
        return id => string.IsNullOrWhiteSpace(id) ? 0 : totals.Value.GetValueOrDefault(id);
    }

    private Dictionary<string, double> ReadTechMarketSystemTotals() =>
        GameWizardPreview?.Get(TechMarketSystemTotalsKey, BuildTechMarketSystemTotals) ?? BuildTechMarketSystemTotals();

    internal double ReadTechMarketSystemUnits(string id)
    {
        if (!HasIndustryCampaign || string.IsNullOrWhiteSpace(id)) return 0;
        if (GameWizardPreview != null) return ReadTechMarketSystemTotals().GetValueOrDefault(id);

        double total = 0;
        bool modelAlias = id.StartsWith("isa-model/", StringComparison.Ordinal);
        foreach (var (cohort, units) in ReadTechMarketCohorts(GameMonth))
            if (double.IsFinite(units) && (cohort.System == id || modelAlias && TechMarketSnapshot.ModelAlias(cohort.Device) == id))
                total += units;
        return total;
    }

    private Dictionary<string, double> BuildTechMarketSystemTotals()
    {
        if (!HasIndustryCampaign) return new(StringComparer.Ordinal);
        int month = GameMonth;
        var cohorts = ReadTechMarketCohorts(month);
        return IsFrozenOpeningMarket(month, cohorts) ? TechMarketOpeningSystemTotals.GetValue(cohorts, CountTechMarketSystems)
            : CountTechMarketSystems(cohorts);
    }

    private bool IsFrozenOpeningMarket(int month, Dictionary<TechMarketCohort, double> cohorts) =>
        month == 0 && AnnualHistory is { } annual && TechMarketOpeningCohorts.TryGetValue(annual, out var opening) &&
            ReferenceEquals(cohorts, opening);

    private static Dictionary<string, double> CountTechMarketSystems(Dictionary<TechMarketCohort, double> cohorts)
    {
        var totals = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (cohort, units) in cohorts)
        {
            if (!double.IsFinite(units)) continue;
            if (cohort.System != null) totals[cohort.System] = totals.GetValueOrDefault(cohort.System) + units;
            if (TechMarketSnapshot.ModelAlias(cohort.Device) is { } alias && alias != cohort.System)
                totals[alias] = totals.GetValueOrDefault(alias) + units;
        }
        return totals;
    }

    internal double ReadTechMarketIsaUnits(string id)
    {
        if (!HasIndustryCampaign || string.IsNullOrWhiteSpace(id)) return 0;
        double total = 0;
        foreach (var (cohort, units) in ReadTechMarketCohorts(GameMonth))
            if (cohort.Isa == id && double.IsFinite(units)) total += units;
        return total;
    }

    private TechMarketSnapshot CaptureTechMarket()
    {
        int month = GameMonth;
        var developers = new ReadOnlyDictionary<string, double>(HasIndustryCampaign
            ? Population.Regions.ToDictionary(row => row.Region, row => row.Developers, StringComparer.Ordinal)
            : new Dictionary<string, double>(StringComparer.Ordinal));
        if (!HasIndustryCampaign) return new(month, [], [], [], developers);

        var cohorts = ReadTechMarketCohorts(month);
        var power = RegionalMarket.Regions.ToDictionary(region => region, RegionalPurchasingPower, StringComparer.Ordinal);
        int gameCompetition = 0;
        if (Intel.GameReleases is { } reports)
            foreach (var report in reports.Values)
                if (report.Available <= month && report.CompanyId != 0 && month - report.MarketMonth is >= 0 and <= 12)
                    gameCompetition++;
        var softwareCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var software in RivalSoftwareReleases())
            if (software.Release.ProductLine is { Retired: false } line)
                foreach (var system in line.SupportedSystems.Select(row => row.SystemId).Distinct(StringComparer.Ordinal))
                    if (system != null) softwareCounts[system] = softwareCounts.GetValueOrDefault(system) + 1;
        int year = CalendarYearAt(month);
        var devices = cohorts.Select(row =>
        {
            var c = row.Key;
            var pool = c.Form switch
            {
                MarketDeviceForm.Computer => RegionalMarketPool.ComputerGame,
                MarketDeviceForm.Console or MarketDeviceForm.Handheld => RegionalMarketPool.ConsoleGame,
                MarketDeviceForm.Mobile => RegionalMarketPool.Mobile,
                _ => (RegionalMarketPool?)null
            };
            double audience = TechMarketAudienceUnits(c, row.Value);
            int launchYear = CalendarYearAt(c.Launch);
            int launchMonth = ((c.Launch % 12 + 12) % 12) + 1;
            return new TechMarketDevice(c.Region, c.Device, c.Form, c.System, c.Major, c.Isa, c.Manufacturer, row.Value,
                power.GetValueOrDefault(c.Region, 1), gameCompetition, c.EndSupport)
            {
                AudienceUnits = audience, IsBareMetal = c.Bare,
                SoftwareCompetitors = c.System == null ? 0 : softwareCounts.GetValueOrDefault(c.System),
                MonthlyGameDemand = pool is { } market ? FixF04MarketRules.GameMonthlyPurchases(market, c.Region, year, month % 12 + 1,
                    audience, launchYear, launchMonth) : 0
            };
        });
        return new(month, devices, TechMarketLanguages(month), ReadTechMarketTrends(month), developers);
    }

    private Dictionary<TechMarketCohort, double> ReadTechMarketCohorts(int month) =>
        GameWizardPreview?.Get(TechMarketCohortsKey, () => CaptureTechMarketCohorts(month)) ?? CaptureTechMarketCohorts(month);

    private Dictionary<TechMarketCohort, double> CaptureTechMarketCohorts(int month)
    {
        var cohorts = new Dictionary<TechMarketCohort, double>();
        Dictionary<string, TechMarketModel> models = null;
        Dictionary<(string, int), int?> systemSupport = null;
        var physical = Empire.Markets.SelectMany(area => area.Value.Books.LastOrDefault() is not { } last ? Enumerable.Empty<TechMarketPhysical>() :
            area.Value.Models.Where(row => row.Value.Owned > 0 && row.Value.Vintages.Count > 0)
                .Select(row => new TechMarketPhysical(area.Key, row.Key, row.Value.DeviceForm,
                    MarketModelAt(row.Value, last.Month, month), row.Value.Vintages.Keys.Min())))
            .Where(row => row.Units > 0).ToLookup(row => (row.Region, Root: FixF10HardwareRoot(row.Device), row.Form));
        var retail = new Dictionary<(string Region, string Device, MarketDeviceForm Form), Dictionary<(string System, int Major), double>>();
        var retention = new Dictionary<(MarketDeviceForm Form, int Month), double>();
        var hardwareRoots = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var sale in HardwareDevelopment.HardwareSystemSales)
        {
            if (sale.Month > month || sale.Units <= 0 || string.IsNullOrEmpty(sale.HardwareId) || sale.Region == null) continue;
            var form = MarketForm(sale.Form);
            double units = sale.Units * Retention(form, sale.Month);
            if (units <= 0) continue;
            string system = sale.SystemId;
            int major = sale.MajorVersion;
            if ((sale.OsInstallMonth ?? sale.Month) > month)
            {
                var history = sale.InstallAt(month);
                system = history.SystemId;
                major = history.MajorVersion;
            }
            if (sale.B06Workstation != false)
            {
                string root = HardwareRoot(sale.HardwareId);
                var model = (models ??= TechMarketModels()).GetValueOrDefault(root);
                if (sale.B06Workstation == true || model?.Workstation == true && !physical.Contains((sale.Region, root, form)))
                {
                    Add(sale.Region, sale.HardwareId, form, system, major, model?.Isa,
                        sale.HardwareOwner ?? model?.Manufacturer, units, sale.Month, system == null, true);
                    continue;
                }
            }
            var key = (sale.Region, sale.HardwareId, form);
            AddInstall(key, (system, major), units);
        }
        // Use the bundled-install ledger only for legacy SKU families without physical install receipts.
        var trackedFamilies = retail.Keys.Select(row => (row.Region, Device: HardwareRoot(row.Device), row.Form)).ToHashSet();
        foreach (var exposure in Industry.F24BundleExposure)
        {
            if (exposure.Month > month || exposure.Hardware == null || exposure.Product == null ||
                !Enum.TryParse<MarketDeviceForm>(exposure.Market.DeviceForm, out var form) ||
                trackedFamilies.Contains((exposure.Market.RegionId, HardwareRoot(exposure.Hardware), form))) continue;
            double units = exposure.Units * Retention(form, exposure.Month);
            AddInstall((exposure.Market.RegionId, exposure.Hardware, form), (exposure.Product, 0), units);
        }

        foreach (var family in physical)
        {
            var (region, root, form) = family.Key;
            var model = (models ??= TechMarketModels()).GetValueOrDefault(root);
            var rootInstall = ReadInstall(region, root, form);
            string cut = EngineeringCutId(root);
            var cutInstall = ReadInstall(region, cut, form);
            double cutReport = cutInstall.Sum(x => x.Units);
            double cutAssigned = Math.Min(cutReport, family.Where(x => x.Device == cut).Sum(x => x.Units));
            double remaining = family.Sum(x => x.Units) - cutAssigned;
            double rootReport = rootInstall.Sum(x => x.Units);
            foreach (var row in family)
            {
                double separate = row.Device == cut ? cutAssigned : 0;
                double available = Math.Max(0, row.Units - separate);
                double shared = remaining > 0 ? Math.Min(available, rootReport * (available / remaining)) : 0;
                Allocate(separate, cutReport, cutInstall);
                Allocate(shared, rootReport, rootInstall);
                Add(region, row.Device, form, model?.EmbeddedSystem, model?.EmbeddedMajor ?? 0, model?.Isa,
                    model?.Manufacturer, available - shared, row.Launch, model?.EmbeddedSystem == null);

                void Allocate(double assigned, double reported, TechMarketInstall[] installs)
                {
                    if (assigned <= 0) return;
                    foreach (var install in installs)
                        Add(region, row.Device, form, install.System, install.Major, model?.Isa, model?.Manufacturer,
                            assigned * install.Units / reported, row.Launch, install.System == null);
                }
            }
        }

        if (AnnualHistory is { Snapshot: { } opening } annual && WorldAnnualOsQueries.For(opening) is { } os)
        {
            if (month == 0 && cohorts.Count == 0 && (Industry.AnnualHandoff?.Deliveries.Count ?? 0) == 0)
                return TechMarketOpeningCohorts.GetValue(annual, static history => BuildAnnualOpeningMarketCohorts(history, 0));
            AddAnnualOsOpeningMarketCohorts(cohorts, os, annual.StartYear, month);
            if (Industry.AnnualHandoff is { } handoff)
                foreach (var (receiptId, receipt) in handoff.Deliveries)
                {
                    if (receipt.CloseMonth > month || os.DeliveryInstallation(receiptId, receipt) is not { } install) continue;
                    AddAnnualOsMarketCohort(cohorts, install, WorldAnnualOsQueries.ActiveDeliveryUnits(receipt, month), annual.StartYear);
                }
        }
        else if (AnnualHistory is { Snapshot: { } legacyOpening } legacyAnnual)
        {
            var products = AnnualTechMarketComputers(legacyOpening);
            if (month == 0 && cohorts.Count == 0 && (Industry.AnnualHandoff?.Deliveries.Count ?? 0) == 0)
            {
                // A live delta can overlap the opening keys. Use the original accumulation order then.
                return TechMarketOpeningCohorts.GetValue(legacyAnnual, static history => BuildAnnualOpeningMarketCohorts(history, 0));
            }
            AddAnnualOpeningMarketCohorts(cohorts, products, legacyAnnual.StartYear, month);
            if (Industry.AnnualHandoff is { } handoff)
                foreach (var receipt in handoff.Deliveries.Values)
                {
                    if (receipt.CloseMonth > month || !products.TryGetValue(receipt.ProductId, out var product)) continue;
                    double units = receipt.Institutional ? receipt.Units : Math.Floor(receipt.Units * Retention(
                        MarketDeviceForm.Computer, receipt.CloseMonth));
                    AddAnnualMarketCohort(cohorts, product, receipt.RegionId, units, receipt.Institutional, legacyAnnual.StartYear);
                }
        }
        else
            foreach (string region in RegionalMarket.Regions)
            foreach (var platform in new[] { Platform.PC, Platform.Console, Platform.Mobile })
            foreach (var row in B04OpeningGameDevices(region, platform, month))
                Add(region, row.Hardware, GameDeviceForm(platform), row.System, row.Major, HistoricalSystemIsa(row.System),
                    null, row.Units, row.LaunchMonth, row.System == null);

        return cohorts;

        string HardwareRoot(string id)
        {
            ref var root = ref CollectionsMarshal.GetValueRefOrAddDefault(hardwareRoots, id, out bool found);
            if (!found) root = FixF10HardwareRoot(id);
            return root;
        }
        double Retention(MarketDeviceForm form, int sold)
        {
            ref double value = ref CollectionsMarshal.GetValueRefOrAddDefault(retention, (form, sold), out bool found);
            if (!found) value = MarketDeviceLife.Retention(form, 0, month - sold);
            return value;
        }
        TechMarketInstall[] ReadInstall(string region, string device, MarketDeviceForm form) =>
            retail.TryGetValue((region, device, form), out var installs) ? installs.Select(row => new TechMarketInstall(
                row.Key.System, row.Key.Major, row.Value)).ToArray() : [];
        void AddInstall((string Region, string Device, MarketDeviceForm Form) key, (string System, int Major) install, double units)
        {
            if (!(units > 0)) return;
            ref var shares = ref CollectionsMarshal.GetValueRefOrAddDefault(retail, key, out bool found);
            if (!found) shares = new();
            CollectionsMarshal.GetValueRefOrAddDefault(shares, install, out _) += units;
        }
        void Add(string region, string device, MarketDeviceForm form, string system, int major, string isa, string maker,
            double units, int launch, bool bare, bool institutional = false, int? supportEnd = null)
        {
            if (!(units > 0) || region == null) return;
            systemSupport ??= OsProjects.Products.SelectMany(product => product.Versions.Select(version =>
                (Key: (product.Id, version.Major), End: version.SupportEndedMonth))).ToDictionary(row => row.Key, row => row.End);
            var key = new TechMarketCohort(region, device, form, system, major, isa, maker, bare, institutional,
                supportEnd ?? systemSupport.GetValueOrDefault((system, major)), launch);
            CollectionsMarshal.GetValueRefOrAddDefault(cohorts, key, out _) += units;
        }
    }

    private static Dictionary<TechMarketCohort, double> BuildAnnualOpeningMarketCohorts(WorldAnnualHistoryState history, int month)
    {
        var rows = new Dictionary<TechMarketCohort, double>();
        if (WorldAnnualOsQueries.For(history.Snapshot) is { } os)
            AddAnnualOsOpeningMarketCohorts(rows, os, history.StartYear, month);
        else
            AddAnnualOpeningMarketCohorts(rows, AnnualTechMarketComputers(history.Snapshot), history.StartYear, month);
        return rows;
    }

    private static void AddAnnualOsOpeningMarketCohorts(Dictionary<TechMarketCohort, double> cohorts,
        WorldAnnualOsQueries os, int year, int month)
    {
        double survival = WorldAnnualOsQueries.HouseholdSurvival(month);
        foreach (var install in os.OpeningInstallations)
            AddAnnualOsMarketCohort(cohorts, install, install.Institutional ? install.Units :
                WorldAnnualOsQueries.HouseholdUnits(install.Units, survival), year);
    }

    private static void AddAnnualOsMarketCohort(Dictionary<TechMarketCohort, double> cohorts,
        WorldAnnualOsInstallation install, double units, int year)
    {
        if (!(units > 0)) return;
        var hardware = install.Hardware;
        var key = new TechMarketCohort(install.RegionId, hardware.Id, MarketDeviceForm.Computer, install.TargetId,
            install.TargetMajor, install.IsaId, hardware.CompanyId, install.SystemId == null, install.Institutional,
            install.SupportEndsOn is { } end ? AnnualHandoffMonth(year, end) : null, AnnualHandoffMonth(year, hardware.ReleasedOn));
        CollectionsMarshal.GetValueRefOrAddDefault(cohorts, key, out _) += units;
    }

    private static void AddAnnualOpeningMarketCohorts(Dictionary<TechMarketCohort, double> cohorts,
        Dictionary<string, TechMarketAnnualComputer> products, int year, int month)
    {
        double survival = Math.Pow(.985, month);
        foreach (var computer in products.Values)
            foreach (var stock in computer.Product.Stocks)
            {
                AddAnnualMarketCohort(cohorts, computer, stock.RegionId, Math.Floor(stock.ActiveUnits * survival), false, year);
                AddAnnualMarketCohort(cohorts, computer, stock.RegionId, stock.InstitutionalUnits, true, year);
            }
    }

    private static void AddAnnualMarketCohort(Dictionary<TechMarketCohort, double> cohorts, TechMarketAnnualComputer computer,
        string region, double units, bool institutional, int year)
    {
        if (!(units > 0) || region == null) return;
        var product = computer.Product;
        var key = new TechMarketCohort(region, product.Id, MarketDeviceForm.Computer, computer.System, computer.Major, computer.Isa,
            product.CompanyId, computer.Bare, institutional, AnnualHandoffMonth(year, product.SupportEndsOn),
            AnnualHandoffMonth(year, product.ReleasedOn));
        CollectionsMarshal.GetValueRefOrAddDefault(cohorts, key, out _) += units;
    }

    private static Dictionary<string, TechMarketAnnualComputer> AnnualTechMarketComputers(WorldAnnualSnapshot opening) =>
        TechMarketAnnualComputers.GetValue(opening, static snapshot =>
        {
            var platforms = WorldAnnualTechnologyIndex.For(snapshot).Hardware;
            var computers = new Dictionary<string, TechMarketAnnualComputer>(StringComparer.Ordinal);
            foreach (var product in snapshot.Products)
            {
                if (product.Kind != WorldAnnualProductKind.Computer) continue;
                var platform = platforms.GetValueOrDefault(product.Id);
                computers.Add(product.Id, new(product, platform?.Id ?? AnnualOpeningSystemId(product),
                    platform?.Major ?? AnnualOpeningSystemMajor, platform?.IsaId, platform?.BareMetal == true));
            }
            return computers;
        });

    private IEnumerable<TechMarketTrend> ReadTechMarketTrends(int month)
    {
        var annualShipments = new Dictionary<(string Region, int Month), double>();
        if (AnnualHistory?.Snapshot is { } opening && Industry.AnnualHandoff is { } handoff)
        {
            var os = WorldAnnualOsQueries.For(opening);
            var products = os == null ? AnnualTechMarketComputers(opening) : null;
            foreach (var receipt in handoff.Deliveries.Values)
            {
                if (receipt.CloseMonth > month || !(products?.ContainsKey(receipt.ProductId) ??
                        (os.FindComputer(receipt.ProductId) != null))) continue;
                var key = (receipt.RegionId, receipt.CloseMonth);
                annualShipments[key] = annualShipments.GetValueOrDefault(key) + receipt.Units;
            }
        }
        var trends = new List<TechMarketTrend>();
        foreach (var area in Empire.Markets)
            foreach (var book in area.Value.Books)
            {
                var key = (area.Key, book.Month);
                var inherited = annualShipments.GetValueOrDefault(key);
                annualShipments.Remove(key);
                trends.Add(new(area.Key, book.Month, book.Sales[0], book.Sales[1] + inherited, book.Sales[2]));
            }
        foreach (var row in annualShipments) trends.Add(new(row.Key.Region, row.Key.Month, 0, row.Value, 0));
        return trends.OrderBy(x => x.Month).ThenBy(x => x.RegionId, StringComparer.Ordinal);
    }

    private Dictionary<string, TechMarketModel> TechMarketModels()
    {
        var models = new Dictionary<string, TechMarketModel>(StringComparer.Ordinal);
        var chips = HardwareDevelopment.Chips.ToDictionary(row => row.Id, row => row.Spec.InstructionSet.Id, StringComparer.Ordinal);
        string Isa(IndustryHardwareBlueprint board) => board?.ChipId is { } chip ? chips.GetValueOrDefault(chip) : IsaForBlueprint(board);
        foreach (var row in Hardware.Products)
        {
            bool embedded = OsProduct.EmbeddedRevisions.TryGetValue(row.Id, out int major);
            models.TryAdd(RivalHardwareId(row), new(PlayerTechCompany, Isa(row.Blueprint), row.Blueprint.Workstation,
                embedded ? "industry-embedded" : null, major));
        }
        foreach (var firm in MarketRivals.Firms)
        {
            string owner = RivalTechCompany(firm.Name);
            if (firm.Manufacturing is { } manufacturing)
                foreach (var row in manufacturing.Models)
                    models.TryAdd(RivalRegionalModel(firm, row), new(owner, Isa(row.Blueprint), row.Blueprint.Workstation));
            foreach (var quarter in firm.ShippedModels.Keys)
            {
                string modelId = RivalMarketModelId(firm.Name, quarter);
                if (models.ContainsKey(modelId)) continue;
                // Only retained design evidence establishes an ISA for pre-ledger shipments.
                var board = firm.ModelBlueprints.GetValueOrDefault(quarter);
                models.Add(modelId, new(owner, Isa(board), board?.Workstation == true));
            }
        }
        return models;
    }

    private IEnumerable<TechMarketLanguageUsage> TechMarketLanguages(int month)
    {
        var own = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var game in _devMgr.Projects.Where(row => !row.IsReleased && row.WizardPlan != null))
        {
            var plan = game.WizardPlan;
            Count(plan.TargetLanguages is { Count: > 0 } ? plan.TargetLanguages.Values : new[] { plan.LanguageId });
        }
        if (_software.Current?.ProductLine is { } line)
            Count(line.Targets.Select(target => target.DevelopmentLanguageId ?? line.LanguageId).DefaultIfEmpty(line.LanguageId));
        foreach (var project in LanguageResearch.Projects.Where(row => row.CompanyId == ProductResearchCompany && row.IsActive))
            Count([project.LanguageId]);
        // Aggregate published observations are segmented by region and form. Summing them is not a unique global project count.
        var published = MarketLifecycle.Languages;
        var sampled = published != null && published.Month >= 0 && published.Month < month
            ? published.Languages.GroupBy(row => row.LanguageId, StringComparer.Ordinal).ToDictionary(group => group.Key,
                group => group.Sum(row => row.Projects), StringComparer.Ordinal) : null;
        foreach (string id in own.Keys.Concat(sampled?.Keys.AsEnumerable() ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            yield return new(id, own.GetValueOrDefault(id), sampled?.GetValueOrDefault(id), sampled == null ? null : published.Month);

        void Count(IEnumerable<string> ids)
        {
            foreach (string id in ids.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal))
                own[id] = own.GetValueOrDefault(id) + 1;
        }
    }
}
