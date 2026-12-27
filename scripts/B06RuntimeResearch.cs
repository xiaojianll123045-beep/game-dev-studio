using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed partial class OsFollowUpProject
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public OsRuntimeMode? RuntimeMode { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public OsRuntimeQualification[] RuntimeQualifications { get; init; }
}

public sealed partial class OsProjectState
{
    internal bool CanStartRuntimeResearch(string company, string os, int major, string workId,
        string target, int targetMajor, OsRuntimeMode mode, int month)
    {
        if (!OsRuntimeProfile.IsResearchMode(mode) || !ValidId(target) || targetMajor < 0 || os == target || !CanAddWork(workId) ||
            FindProduct(os) is not { } product || product.CompanyId != company ||
            product.FindVersion(major) is not { SupportEndedMonth: null } version || version.ReleasedMonth > month ||
            version.Design?.SystemApi == OsSystemApi.None) return false;
        int legacyMajor = FindProduct(target) == null ? 0 : 1;
        return !product.AbiVersions(major).Any(source => source.CompatibilityLayers.Any(layer =>
                layer.TargetOsId == target && (layer.TargetMajorVersion ?? legacyMajor) == targetMajor &&
                (layer.Mode ?? OsRuntimeMode.CompatibilityLayer) == mode)) &&
            !FollowUps.Any(work => work.Kind == OsWorkKind.CompatibilityLayer && work.ProductId == os &&
                work.BaseMajorVersion == major && work.CompatibilityTargetId == target &&
                (work.CompatibilityTargetMajor ?? legacyMajor) == targetMajor &&
                (work.RuntimeMode ?? OsRuntimeMode.CompatibilityLayer) == mode);
    }

    internal bool TryStartRuntimeResearch(string company, OsRuntimeResearchOption option, string workId,
        OsHardwareTarget[] guests, int month, double years, double cost)
    {
        if (!ValidBudget(years, cost) || guests.Length == 0 || !CanStartRuntimeResearch(company,
            option.HostSystemId, option.HostMajor, workId, option.TargetSystemId, option.TargetMajor, option.Mode, month)) return false;
        var product = FindProduct(option.HostSystemId);
        var qualifications = (from host in product.FindVersion(option.HostMajor).Hardware
            where product.SupportsHardwareTarget(host, option.HostMajor)
            from guest in guests
            where B06CanUseRuntimeMode(option.Mode, host, guest)
            select new OsRuntimeQualification(host.Kind, host.CpuFamily, guest)).Distinct().ToArray();
        if (qualifications.Length == 0) return false;
        FollowUps.Add(new OsFollowUpProject
        {
            Id = workId, CompanyId = company, ProductId = option.HostSystemId, BaseMajorVersion = option.HostMajor,
            Kind = OsWorkKind.CompatibilityLayer, CompatibilityTargetId = option.TargetSystemId,
            CompatibilityTargetMajor = option.TargetMajor, RuntimeMode = option.Mode, RuntimeQualifications = qualifications,
            RequiredPersonYears = years, CostPerPersonYear = cost
        });
        return true;
    }

    internal static bool B06CanUseRuntimeMode(OsRuntimeMode mode, OsHardwareTarget host, OsHardwareTarget guest)
    {
        if (host?.Valid != true || guest?.Valid != true) return false;
        bool knownFamilies = !string.IsNullOrWhiteSpace(host.CpuFamily) && !string.IsNullOrWhiteSpace(guest.CpuFamily);
        bool sameIsa = OsRuntimeProfile.SameIsa(host, guest);
        bool valid = mode switch
        {
            OsRuntimeMode.CompatibilityLayer => sameIsa && host.Kind == guest.Kind,
            OsRuntimeMode.InstructionTranslation => knownFamilies && !sameIsa && host.Kind == guest.Kind,
            OsRuntimeMode.Emulator => knownFamilies,
            _ => false
        };
        return valid && OsRuntimeProfile.For(mode, guest).Fits(host);
    }
}

public partial class GameManager
{
    private static readonly OsRuntimeMode[] B06ResearchModes =
        { OsRuntimeMode.CompatibilityLayer, OsRuntimeMode.InstructionTranslation, OsRuntimeMode.Emulator };

    private static string B06RuntimeWorkId(OsRuntimeResearchOption option) => option.Mode == OsRuntimeMode.CompatibilityLayer
        ? CompatibilityWorkId(option.HostSystemId, option.HostMajor, option.TargetSystemId, option.TargetMajor)
        : FormattableString.Invariant($"os-runtime/{option.HostSystemId}/{option.HostMajor}/{option.TargetSystemId}/{option.TargetMajor}/{option.Mode}");

    private OsHardwareTarget[] B06RuntimeGuestHardware(string target, int major, int month, ILookup<(string, int), string> installed = null)
    {
        var product = OsProjects.FindProduct(target);
        if (product != null)
            return product.FindVersion(major) is { } version && version.ReleasedMonth <= month && version.Design?.SystemApi != OsSystemApi.None
                ? version.Hardware.Where(hardware => product.SupportsHardwareTarget(hardware, major)).ToArray() : Array.Empty<OsHardwareTarget>();
        var annual = FindAnnualPlatform(target);
        if (!TechAvailability.IsSystemAvailable(target) || major != (annual?.Major ?? AnnualOpeningSystemVersion(target) ?? 0))
            return Array.Empty<OsHardwareTarget>();
        var ids = (installed ?? B06InstalledHardware(month))[(target, major)];
        if (!string.IsNullOrEmpty(annual?.HardwareId)) ids = ids.Append(annual.HardwareId);
        var boards = ids.Distinct(StringComparer.Ordinal)
            .Select(id => OsTargetFromBlueprint(id, OsHardwareBlueprint(id))).Where(board => board != null);
        return boards.Concat(HistoricalOsReferenceTarget(target) is { } historical ? new[] { historical } : Array.Empty<OsHardwareTarget>())
            .DistinctBy(board => (board.Kind, board.CpuFamily, board.AddressBits, board.AddressableRamBytes, board.HasMmu)).ToArray();
    }

    private ILookup<(string, int), string> B06InstalledHardware(int month) => HardwareDevelopment.HardwareSystemSales
        .Where(batch => batch.Month <= month && batch.Units > 0 && !string.IsNullOrEmpty(batch.HardwareId))
        .Select(batch => (Batch: batch, Install: batch.InstallAt(month)))
        .ToLookup(row => (row.Install.SystemId, row.Install.MajorVersion), row => FixF10HardwareRoot(row.Batch.HardwareId));

    private OsRuntimeResearchQuote B06QuoteRuntimeResearch(OsRuntimeResearchOption option, OsHardwareTarget[] guests)
    {
        if (!CanStartPlayerProductResearch || !OsProjects.CanStartRuntimeResearch(ProductResearchCompany, option.HostSystemId,
            option.HostMajor, B06RuntimeWorkId(option), option.TargetSystemId, option.TargetMajor, option.Mode, GameMonth))
            return new("fix.f12.unavailable");
        var product = OsProjects.FindProduct(option.HostSystemId);
        var hostVersion = product.FindVersion(option.HostMajor);
        var qualified = (from host in hostVersion.Hardware
            where product.SupportsHardwareTarget(host, option.HostMajor)
            from guest in guests
            where OsProjectState.B06CanUseRuntimeMode(option.Mode, host, guest)
            let profile = OsRuntimeProfile.For(option.Mode, guest)
            select (Host: host, Guest: guest, Profile: profile)).ToArray();
        if (qualified.Length == 0) return new("fix.f12.hardware");
        var minimum = qualified.OrderBy(row => row.Profile.RamBytes).ThenBy(row => row.Profile.AddressBits).First().Profile;
        var guestProduct = OsProjects.FindProduct(option.TargetSystemId);
        double complexity = guestProduct != null ? PlayerOsFirstReleaseEffort(guestProduct) :
            (double)(TechHistoryCatalog.Current.FindSystem(option.TargetSystemId)?.PersonYears ?? 0m);
        int configurations = qualified.Select(row => (row.Host.Kind, row.Host.CpuFamily, row.Guest.CpuFamily)).Distinct().Count();
        double validation = 1 + .25 * (configurations - 1);
        double baseEffort = FixF12OsRules.MajorEffort(PlayerOsFirstReleaseEffort(product)) * FixF12OsRules.Balance.CompatibilityEffort;
        double years = Math.Max(.25, baseEffort + .05 * complexity) * minimum.EffortMultiplier * validation;
        double fee = years * OsProjectRules.CostPerPersonYear((double)PlayerResearchWage());
        return OsProjectRules.IsPositive(fee) ? new(null, fee, years, minimum.AddressBits, minimum.RamBytes, minimum.RequiresMmu,
            qualified.Average(row => row.Profile.Run(option.Mode, row.Host).Performance), minimum.FeatureCoverage) : new("fix.f12.unavailable");
    }

    public IReadOnlyList<OsRuntimeResearchOption> GetPlayerOsRuntimeResearchOptions()
    {
        if (!CanStartPlayerProductResearch) return Array.Empty<OsRuntimeResearchOption>();
        var hosts = OsProjects.Products.Where(product => product.CompanyId == ProductResearchCompany)
            .SelectMany(product => product.Versions.Where(version => !version.SupportEndedMonth.HasValue && version.ReleasedMonth <= GameMonth)
                .Select(version => (product.Id, version.Major))).ToArray();
        if (hosts.Length == 0) return Array.Empty<OsRuntimeResearchOption>();
        var installed = B06InstalledHardware(GameMonth);
        var targets = TechAvailability.AvailableSystemIds.OrderBy(id => id, StringComparer.Ordinal)
            .SelectMany(id => EcosystemDevelopmentRoutes(id, GameMonth))
            .Select(route => (Route: route, Boards: B06RuntimeGuestHardware(route.SystemId, route.MajorVersion, GameMonth, installed)))
            .Where(target => target.Boards.Length > 0).ToArray();
        return (from host in hosts
            from target in targets
            where host.Id != target.Route.SystemId
            from mode in B06ResearchModes
            let option = new OsRuntimeResearchOption(host.Id, host.Major, target.Route.SystemId, target.Route.MajorVersion, mode)
            where B06QuoteRuntimeResearch(option, target.Boards).Available
            select option).ToArray();
    }

    public OsRuntimeResearchQuote PreviewPlayerOsRuntimeResearch(string os, int major, string target, int targetMajor, OsRuntimeMode mode) =>
        string.IsNullOrWhiteSpace(target) || !CanStartPlayerProductResearch ? new("fix.f12.unavailable") :
            B06QuoteRuntimeResearch(new(os, major, target, targetMajor, mode), B06RuntimeGuestHardware(target, targetMajor, GameMonth));

    public bool TryStartPlayerOsRuntimeResearch(string os, int major, string target, int targetMajor, OsRuntimeMode mode)
    {
        if (string.IsNullOrWhiteSpace(target) || !CanStartPlayerProductResearch) return false;
        var option = new OsRuntimeResearchOption(os, major, target, targetMajor, mode);
        var guests = B06RuntimeGuestHardware(target, targetMajor, GameMonth);
        var quote = B06QuoteRuntimeResearch(option, guests);
        return quote.Available && OsProjects.TryStartRuntimeResearch(ProductResearchCompany, option, B06RuntimeWorkId(option),
            guests, GameMonth, quote.PersonYears, quote.Fee / quote.PersonYears);
    }
}
