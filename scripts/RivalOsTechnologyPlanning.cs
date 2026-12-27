using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

public partial class GameManager
{
    private static readonly string[] RivalSystemsLanguages = ["C", "CPP", "RUST", "PASCAL", "MODULA2", "ADA", "ASM"];

    private IEnumerable<OsProjectProposal> RivalDesignedOsProposals(string companyId, double wage, string id,
        OsHardwareTarget target, OsArchitecture baseline, string name, OsLicensePolicy policy)
    {
        if (!VerifiedOsTarget(target) || FixF12OsRules.HardwareShortfall(baseline, false, target) != 0) yield break;

        // Prefer a native systems language with a published backend. Assembly remains a valid
        // choice for early hardware and a reserve for other documented ISAs.
        var entitled = RivalSystemsLanguages.Where(language => TechAvailability.IsLanguageAvailable(language) &&
            F11LanguageAllowed(companyId, language)).OrderByDescending(language =>
                ReadLanguageFit(language, CalendarYearAt(GameMonth)).Score(SoftwareCategory.SystemTools)).ToArray();
        string primary = entitled.FirstOrDefault(language => IsaLanguageReady(language, target.CpuFamily));
        if (primary == null) yield break;
        var reserves = entitled.Where(language => language != primary).ToArray();
        foreach (var design in RivalOsDesigns(target.Kind, baseline).Where(design => design.SupportsHardware(target)))
            yield return new OsProjectProposal
            {
                Id = id, Name = name, TargetHardware = target, Architecture = design.LegacyArchitecture,
                Design = design, PrimaryLanguageId = primary, ReserveLanguageIds = reserves,
                GraphicalInterface = design.Interface == OsInterface.Graphical, Scale = OsProjectScale.Small,
                CostPerPersonYear = OsProjectRules.CostPerPersonYear(wage), Quality = new(50, 50, 50, 50, 50),
                License = FixF12RivalOsPrices.LaunchLicense(policy, target.Kind)
            };
    }

    private static IEnumerable<OsSystemDesign> RivalOsDesigns(OsHardwareKind kind, OsArchitecture baseline)
    {
        var monitor = new OsSystemDesign(OsKernel.Monitor, OsScheduler.SingleTask, OsUserModel.SingleUser,
            OsMemoryModel.Flat, OsInterface.None, OsSystemApi.None, OsSecurityModel.None);
        // Keep the market role of the legacy selection even when the hardware can support richer designs.
        if (baseline == OsArchitecture.Monitor)
        {
            yield return monitor;
            yield break;
        }

        var desktop = new OsSystemDesign(OsKernel.Monolithic, OsScheduler.Cooperative, OsUserModel.SingleUser,
            OsMemoryModel.Flat, OsInterface.CommandLine, OsSystemApi.Native, OsSecurityModel.None);
        switch (kind)
        {
            case OsHardwareKind.ServerWorkstation:
                var server = new OsSystemDesign(OsKernel.Monolithic, OsScheduler.TimeSharing, OsUserModel.MultiUser,
                    OsMemoryModel.Protected, OsInterface.CommandLine, OsSystemApi.Posix, OsSecurityModel.Permissions);
                yield return server with { Kernel = OsKernel.Hybrid, Memory = OsMemoryModel.Virtual, Security = OsSecurityModel.Isolation };
                yield return server with { Memory = OsMemoryModel.Virtual, Security = OsSecurityModel.Isolation };
                yield return server;
                break;
            case OsHardwareKind.HomeComputer:
                yield return desktop with { Kernel = OsKernel.Microkernel, Scheduler = OsScheduler.Preemptive, Memory = OsMemoryModel.Protected,
                    Interface = OsInterface.Graphical, Security = OsSecurityModel.Isolation };
                yield return desktop with { Scheduler = OsScheduler.Preemptive, Memory = OsMemoryModel.Protected,
                    Interface = OsInterface.Graphical, Security = OsSecurityModel.Permissions };
                yield return desktop;
                yield return monitor with { Scheduler = OsScheduler.Cooperative, Interface = OsInterface.CommandLine,
                    SystemApi = OsSystemApi.Native };
                break;
            case OsHardwareKind.Phone:
                yield return desktop with { Scheduler = OsScheduler.Preemptive, Memory = OsMemoryModel.Protected,
                    Interface = OsInterface.Graphical, Security = OsSecurityModel.Isolation };
                yield return desktop with { Scheduler = OsScheduler.Preemptive, Interface = OsInterface.Graphical };
                break;
            default:
                yield return desktop with { Scheduler = OsScheduler.Preemptive, Memory = OsMemoryModel.Protected,
                    Interface = OsInterface.None, Security = OsSecurityModel.Permissions };
                yield return desktop with { Scheduler = OsScheduler.Preemptive, Interface = OsInterface.None };
                break;
        }
    }

    private sealed class RivalOsDemand(GameManager game, int month)
    {
        private readonly Dictionary<(string System, int Major), double> _installed = new();
        private readonly HashSet<string> _observedSystems = new(StringComparer.Ordinal);
        private readonly Dictionary<string, double> _devices = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, double>> _bare = new(StringComparer.Ordinal);

        internal RivalOsDemand Capture()
        {
            var retention = new Dictionary<(MarketDeviceForm Form, int Age), double>();
            foreach (var sale in game.HardwareDevelopment.HardwareSystemSales)
            {
                if (sale.Month > month || sale.Units <= 0 || string.IsNullOrWhiteSpace(sale.HardwareId)) continue;
                var form = MarketForm(sale.Form);
                var key = (form, month - sale.Month);
                if (!retention.TryGetValue(key, out double retained))
                    retention.Add(key, retained = MarketDeviceLife.Retention(form, 0, key.Item2));
                double units = retained * sale.Units;
                if (units <= 0) continue;

                string hardware = FixF10HardwareRoot(sale.HardwareId);
                _devices[hardware] = _devices.GetValueOrDefault(hardware) + units;
                var install = sale.InstallAt(month);
                foreach (var prior in sale.PriorInstallations)
                    if (prior.SystemId != null) _observedSystems.Add(prior.SystemId);
                if (install.SystemId != null)
                {
                    _observedSystems.Add(install.SystemId);
                    var version = (install.SystemId, install.MajorVersion);
                    _installed[version] = _installed.GetValueOrDefault(version) + units;
                }
                else if (sale.Region != null && sale.Form == IndustryDevice.Desktop && BareOsStock(sale, month).HasValue)
                {
                    if (!_bare.TryGetValue(hardware, out var regions))
                        _bare.Add(hardware, regions = new(StringComparer.Ordinal));
                    regions[sale.Region] = regions.GetValueOrDefault(sale.Region) + units;
                }
            }
            return this;
        }

        internal double Installed(string product, int major) => _installed.GetValueOrDefault((product, major));
        internal bool HasObservedInstalls(string product) => _observedSystems.Contains(product);
        internal double Devices(string hardware) => _devices.GetValueOrDefault(FixF10HardwareRoot(hardware));
        internal IEnumerable<KeyValuePair<string, Dictionary<string, double>>> BareHardware => _bare;
    }

    private readonly ConditionalWeakTable<RivalResearchInstalledMarket, RivalOsDemand> _rivalOsDemand = new();

    private RivalOsDemand ReadRivalOsDemand(RivalResearchInstalledMarket planningMarket) => planningMarket == null
        ? new RivalOsDemand(this, GameMonth).Capture()
        : _rivalOsDemand.GetValue(planningMarket, _ => new RivalOsDemand(this, GameMonth).Capture());

    private bool RivalOsDriverLanguageReady(string companyId, DriverResearchOption driver) =>
        IsaForBlueprint(driver.Model.Board) is { } isa && driver.Version.IsaLanguages is { } languages &&
        languages.TryGetValue(isa, out string language) && OsLanguageSupportsIsa(companyId, language, isa);

    private static decimal RivalOsSupportReserve(IEnumerable<OsProduct> products, int month, int horizon) =>
        products.SelectMany(product => product.Versions).Where(version => !version.SupportEndedMonth.HasValue && version.Maintenance != null)
            .Sum(version => (decimal)(version.Maintenance.MonthlyPersonYears * version.Maintenance.CostPerPersonYear) *
                Math.Clamp((version.ScheduledSupportEndMonth ?? int.MaxValue) - month - 1, 0, horizon));

    private static double RivalOsMaintenanceWork(IEnumerable<OsProduct> products, int month) =>
        products.SelectMany(product => product.Versions).Where(version => !version.SupportEndedMonth.HasValue &&
            (version.ScheduledSupportEndMonth is not int end || end > month))
            .Sum(version => version.Maintenance?.MonthlyPersonYears ?? 0);

    private static decimal RivalNewOsMaintenanceReserve(OsDevelopmentProject project)
    {
        var terms = project.Maintenance ?? OsProjectState.DefaultPlayerMaintenance(project.RequiredPersonYears, project.CostPerPersonYear);
        return (decimal)(terms.MonthlyPersonYears * terms.CostPerPersonYear) * FixF12OsRules.Balance.RivalFundingMonths;
    }

    private readonly record struct RivalOsMajorQuote(OsVersionProposal Proposal, decimal Work, decimal Reserve, double Opportunity);

    private RivalOsMajorQuote? QuoteRivalOsMajor(AIStudio studio, string companyId, IndustryRivalFirm firm,
        OsProduct product, OsVersion current, string direction, int year, decimal cash, decimal wage,
        TalentApplicant[] roster, decimal supportReserve, RivalOsDemand demand)
    {
        var balance = FixF12OsRules.Balance;
        if (current.Maintenance is not { } terms || current.SupportEndedMonth.HasValue || current.ScheduledSupportEndMonth.HasValue ||
            cash <= supportReserve || wage <= 0 || !RivalResearchCanContribute(RivalProductKind.OsMajor, roster)) return null;

        int age = GameMonth - current.ReleasedMonth;
        double installed = demand.Installed(product.Id, current.Major);
        if (current.Major == 1 && !demand.HasObservedInstalls(product.Id)) // Older saves may have only cumulative installs.
            installed = product.InstallsByHardware.Values.Sum(units => (double)units) *
                MarketDeviceLife.Retention(RivalOsDeviceForm(current.Hardware.FirstOrDefault()?.Kind), 0, age);
        decimal reserve = supportReserve + (decimal)(terms.MonthlyPersonYears * terms.CostPerPersonYear) * balance.RivalFundingMonths;
        if (cash <= reserve) return null;

        RivalOsMajorQuote? best = null;
        double bestValue = 0;
        var quality = current.Quality;
        if (installed >= 1 && age >= Math.Max(24, balance.RivalUpgradeAgeMonths))
        {
            Consider(OsVersionFocus.BugFixes, null, installed, Math.Max(100 - quality.Stability, 100 - quality.Security));
            Consider(OsVersionFocus.Performance, null, installed, 100 - quality.Performance);
            Consider(OsVersionFocus.Features, null, installed, 100 - quality.Usability);
        }

        // An already covered ISA uses the ordinary driver project, with its own staffing and cost.
        // A new ISA needs a major version to add the backend mapping and the first driver together.
        if (current.Design is { } design && current.IsaLanguages is { } backends)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var flagship = firm is { AcquiredPlayerHardware: false }
                ? firm.Manufacturing?.Models.Find(model => model.Id == firm.ModelQuarter + 1 && !model.Retired && !model.Runout) : null;
            if (flagship != null)
            {
                string id = RivalRegionalModel(firm, flagship);
                Port(id, flagship.Blueprint, demand.Devices(id));
            }
            if (product.OfferFor(current).RetailFee.HasValue && B04SoftwareChannelOwner(studio) is { } outlet)
            {
                string home = StudioOfficeRegion(studio) ?? HomeRegion;
                var reachable = new Dictionary<string, bool>(StringComparer.Ordinal);
                foreach (var (hardware, regions) in demand.BareHardware.OrderBy(entry => entry.Key, StringComparer.Ordinal))
                {
                    if (seen.Contains(hardware)) continue;
                    var board = OsHardwareBlueprint(hardware);
                    if (board == null || board.FirmwareLock || board.Workstation || board.Form != IndustryDevice.Desktop) continue;
                    double units = 0;
                    foreach (var (region, bare) in regions)
                    {
                        if (!reachable.TryGetValue(region, out bool open))
                            reachable.Add(region, open = MarketChannelOpen(outlet, MarketChannelKind.Software, region, GameMonth, home));
                        if (open) units += bare;
                    }
                    Port(hardware, board, units);
                }
            }

            void Port(string id, IndustryHardwareBlueprint board, double units)
            {
                if (units < 1 || !seen.Add(id) || product.SupportsHardware(id, current.Major) ||
                    OsTargetFromBlueprint(id, board) is not { CpuFamily: { Length: > 0 } } target ||
                    backends.ContainsKey(target.CpuFamily) || !design.SupportsHardware(target)) return;
                // A newly compatible fleet receives the full system capability from the port.
                Consider(OsVersionFocus.HardwareSupport, target, units, 100);
            }
        }
        return best;

        void Consider(OsVersionFocus focus, OsHardwareTarget hardware, double units, double gain)
        {
            if (gain <= 0) return;
            var proposal = CreateOsMajorProposal(product, focus, hardware, year, wage, breaksAbi: false);
            if (!OsProjects.CanStartMajorVersion(companyId, product.Id, direction, proposal, out double effort,
                (language, isa) => OsLanguageSupportsIsa(companyId, language, isa))) return;
            decimal work = (decimal)effort * 12m;
            if (cash < reserve + Math.Max(work * LanguageResearchNumbers.PersonMonthCost(wage), (decimal)(effort * proposal.CostPerPersonYear))) return;
            double value = units * gain / effort;
            if (value <= bestValue) return;
            bestValue = value;
            best = new(proposal, work, reserve, 1 + Math.Log10(1 + value / 100));
        }
    }

    private static MarketDeviceForm RivalOsDeviceForm(OsHardwareKind? kind) => kind switch
    {
        OsHardwareKind.Console => MarketDeviceForm.Console,
        OsHardwareKind.Handheld => MarketDeviceForm.Handheld,
        OsHardwareKind.Phone => MarketDeviceForm.Mobile,
        OsHardwareKind.Embedded => MarketDeviceForm.BaseStation,
        _ => MarketDeviceForm.Computer
    };
}
