using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

internal sealed record WorldAnnualPlatform(string Id, string Name, Platform Platform, string IsaId, bool BareMetal,
    bool SdkRequired, string HardwareId, string CompanyId, DateOnly ReleasedOn, string EvidenceId, int Major = 1)
{
    internal MarketDeviceForm DeviceForm => MarketDeviceForm.Computer;
    internal IReadOnlyList<string> PortIsaIds { get; init; }
}

internal sealed record WorldAnnualLanguageRoute(string LanguageId, string SystemId, string CompilerEvidenceId,
    string RuntimeEvidenceId, string LibraryEvidenceId, string SdkEvidenceId, bool Verified = false);

// Reconstruct only from the frozen, hash-validated snapshot. The index has no career or scene references.
internal sealed class WorldAnnualTechnologyIndex
{
    private static readonly ConditionalWeakTable<WorldAnnualSnapshot, WorldAnnualTechnologyIndex> Cache = new();
    internal static WorldAnnualTechnologyIndex For(WorldAnnualSnapshot snapshot) => snapshot == null ? null :
        Cache.GetValue(snapshot, static value => new WorldAnnualTechnologyIndex(value));

    internal Dictionary<string, WorldAnnualPlatform> Platforms { get; } = new(StringComparer.OrdinalIgnoreCase);
    private WorldAnnualPlatform[] orderedPlatforms;
    internal WorldAnnualPlatform[] OrderedPlatforms => orderedPlatforms ??=
        Platforms.Values.OrderBy(p => p.Id, StringComparer.Ordinal).ToArray();
    internal Dictionary<string, WorldAnnualPlatform> Hardware { get; } = new(StringComparer.Ordinal);
    private readonly Dictionary<(string System, int Major), WorldAnnualPlatform> versions = new();
    internal Dictionary<string, WorldAnnualTechnology> Languages { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal HashSet<(string Company, string Language)> LanguageDeployments { get; } = new();
    internal HashSet<(string Company, string System)> SystemDeployments { get; } = new();
    internal HashSet<string> EngineVersions { get; } = new(StringComparer.Ordinal);
    internal HashSet<string> OpeningToolchains { get; } = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Language, string System, int Major), WorldAnnualLanguageRoute> routes = new();
    private readonly HashSet<(string Language, string Isa)> isaRoutes = new();
    private readonly Dictionary<(string Version, string Language, string System, int Major), string> engineRoutes = new();
    private readonly Dictionary<string, string> researchCompanies = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> publisherNames = new(StringComparer.Ordinal);
    internal string ResearchCompany(string company) => company == null ? null : researchCompanies[company];
    internal string PublisherName(string publisher) => publisherNames.GetValueOrDefault(publisher);

    internal WorldAnnualPlatform PlatformVersion(string id, int? major = null)
    {
        if (id == null || !Platforms.TryGetValue(id, out var platform)) return null;
        return major == null || platform.Major == major ? platform : versions.GetValueOrDefault((platform.Id, major.Value));
    }

    internal WorldAnnualPlatform ProductPlatform(WorldAnnualProduct product) => product.PlatformTarget is { } target
        ? PlatformVersion(target.SystemId ?? WorldAnnualOsQueries.BareTargetId(target.IsaId),
            target.SystemId == null ? WorldAnnualOsQueries.BareTargetMajor : target.Major)
        : product.CompatibleProductId == null ? null : Hardware.GetValueOrDefault(product.CompatibleProductId);

    internal WorldAnnualLanguageRoute LanguageRoute(string language, string system, int? major = null) =>
        language != null && PlatformVersion(system, major) is { } platform ?
        routes.GetValueOrDefault((language.ToUpperInvariant(), platform.Id, platform.Major)) : null;
    internal bool IsaLanguageReady(string language, string isa) => language != null && isa != null &&
        isaRoutes.Contains((language.ToUpperInvariant(), isa));
    internal string EngineRoute(string version, string language, string system, int? major = null) =>
        PlatformVersion(system, major) is { } platform ? engineRoutes.GetValueOrDefault((version, language, platform.Id, platform.Major)) : null;

    private WorldAnnualTechnologyIndex(WorldAnnualSnapshot snapshot)
    {
        int openingYear = snapshot.ClosedThrough.Year + 1;
        foreach (var firm in snapshot.Firms)
        {
            // Match AIStudio.InfluenceStudioId before a live career has been attached.
            int founded = GameManager.AnnualHandoffMonth(openingYear, firm.FoundedOn);
            string input = founded.ToString(CultureInfo.InvariantCulture) + ":" + firm.Id;
            string company = "studio:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)).AsSpan(0, 16));
            researchCompanies.Add(firm.Id, company);
            publisherNames.Add(company, firm.Name);
        }
        var designs = snapshot.Languages?.ToDictionary(row => row.Id, StringComparer.Ordinal);
        var known = new Dictionary<(string Company, string Tech), WorldAnnualTechnology>();
        foreach (var row in snapshot.Technologies.OrderBy(row => row.AcquiredOn).ThenBy(row => row.EvidenceId, StringComparer.Ordinal))
        {
            if (row.AcquiredOn > snapshot.ClosedThrough) continue;
            known.TryAdd((row.CompanyId, row.TechId), row);
            if (!row.TechId.StartsWith("language.", StringComparison.Ordinal) || row.TechId == "language.ASM") continue;
            if (designs != null) continue;
            string language = row.TechId["language.".Length..];
            Languages.TryAdd(language, row);
            if (row.CompanyId != null) LanguageDeployments.Add((row.CompanyId, language));
        }
        if (designs != null)
            foreach (var language in snapshot.Languages)
            {
                Languages.Add(language.Id, known[(language.OriginCompanyId, "language." + language.Id)]);
                if (language.OriginCompanyId != null) LanguageDeployments.Add((language.OriginCompanyId, language.Id));
                foreach (string adopter in language.AdopterCompanyIds) LanguageDeployments.Add((adopter, language.Id));
            }

        WorldAnnualTechnology Knowledge(string owner, string tech, DateOnly by)
        {
            var publicEvidence = known.GetValueOrDefault((null, tech));
            if (publicEvidence?.AcquiredOn <= by) return publicEvidence;
            var ownEvidence = known.GetValueOrDefault((owner, tech));
            return ownEvidence?.AcquiredOn <= by ? ownEvidence : null;
        }

        void AddRoute(string language, WorldAnnualPlatform platform, string compiler, string runtime, string library, string sdk,
            bool supported = false, bool native = true)
        {
            routes.TryAdd((language.ToUpperInvariant(), platform.Id, platform.Major),
                new(language, platform.Id, compiler, runtime, library, sdk, supported));
            if (native) isaRoutes.Add((language, platform.IsaId));
            if (language != "ASM") OpeningToolchains.Add(language);
        }

        void AddShippedRoute(WorldAnnualProduct product, WorldAnnualPlatform platform)
        {
            DateOnly date = product.ReleasedOn;
            if (product.DevelopmentLanguageId is not { } language || language == "ASM" ||
                Knowledge(product.CompanyId, "compiler", date) is not { } compiler) return;
            string tech = "language." + language;
            var implementation = designs == null ? Knowledge(product.CompanyId, tech, date) : known.GetValueOrDefault((product.CompanyId, tech));
            if (implementation == null || implementation.AcquiredOn > date) return;
            var sdk = product.Kind == WorldAnnualProductKind.Game ? Knowledge(product.CompanyId, "sdk", date) : null;
            string library = designs == null || designs.GetValueOrDefault(language)?.StandardLibraryLevel > 0 ? implementation.EvidenceId : null;
            AddRoute(language, platform, compiler.EvidenceId, designs == null ? null : implementation.EvidenceId,
                library, sdk?.EvidenceId, supported: designs != null);
            if (product.DevelopmentEngineVersionId is { } engine && sdk != null &&
                Knowledge(product.CompanyId, "3d_v2", date) is { } graphics)
            {
                EngineVersions.Add(engine);
                engineRoutes.TryAdd((engine, language, platform.Id, platform.Major), graphics.EvidenceId);
            }
        }

        // A vendor can ship more compiler front ends for its established native backend
        // after the machine launches. Only use implementations held by that same vendor.
        void AddNativeTools(string company, WorldAnnualPlatform platform)
        {
            if (designs != null) return;
            var compiler = Knowledge(company, "compiler", snapshot.ClosedThrough);
            if (compiler == null) return;
            foreach (var id in NativeLanguages)
                if (Knowledge(company, "language." + id, snapshot.ClosedThrough) is { } implementation)
                    AddRoute(id, platform, compiler.EvidenceId, null, implementation.EvidenceId, null);
        }

        if (WorldAnnualOsQueries.For(snapshot) is { } operatingSystems)
        {
            var systems = snapshot.OperatingSystems;
            var computersByIsa = snapshot.Products.Where(row => row.Kind == WorldAnnualProductKind.Computer)
                .ToLookup(row => row.InstructionSetId, StringComparer.Ordinal);
            foreach (var isa in operatingSystems.Isas)
            {
                string id = WorldAnnualOsQueries.BareTargetId(isa.IsaId);
                var machines = computersByIsa[isa.IsaId];
                var reference = machines.FirstOrDefault();
                var evidence = reference == null ? null : Knowledge(reference.CompanyId, "hardware_design", reference.ReleasedOn);
                var platform = new WorldAnnualPlatform(id, isa.Name, Platform.PC, isa.IsaId, true, false, reference?.Id,
                    isa.PublicStandard ? null : isa.PublisherId, isa.AvailableOn, evidence?.EvidenceId, WorldAnnualOsQueries.BareTargetMajor);
                Platforms.Add(id, platform);
                // The dated ISA publication itself is enough for assembly, including a public ISA without a model.
                AddRoute("ASM", platform, evidence?.EvidenceId ?? isa.IsaId, null, null, null, supported: true);
                foreach (var machine in machines)
                {
                    Hardware.Add(machine.Id, platform);
                    SystemDeployments.Add((machine.CompanyId, id));
                }
            }

            var families = systems.Families.ToDictionary(row => row.SystemId, StringComparer.Ordinal);
            foreach (var version in systems.Versions.Where(row => row.ReleasedOn <= snapshot.ClosedThrough)
                .OrderBy(row => row.Major))
            {
                var family = families[version.SystemId];
                var ports = version.Ports.Where(port => port.CompletedOn <= snapshot.ClosedThrough).ToArray();
                var isas = ports.Select(port => port.IsaId).Order(StringComparer.Ordinal).ToArray();
                string referenceIsa = isas.Length == 1 ? isas[0] : null;
                string referenceHardware = isas.SelectMany(isa => computersByIsa[isa]).FirstOrDefault()?.Id;
                var evidence = Knowledge(family.PublisherId, "console_os", version.ReleasedOn);
                var platform = new WorldAnnualPlatform(family.SystemId, family.Name, Platform.PC, referenceIsa, false, false,
                    referenceHardware, family.PublisherId, version.ReleasedOn, evidence?.EvidenceId, version.Major) { PortIsaIds = isas };
                versions.Add((platform.Id, platform.Major), platform);
                Platforms[platform.Id] = platform;
                SystemDeployments.Add((family.PublisherId, platform.Id));
                foreach (var port in ports)
                {
                    var compiler = Knowledge(family.PublisherId, "compiler", port.CompletedOn);
                    var sdk = Knowledge(family.PublisherId, "sdk", port.CompletedOn);
                    var graphics = Knowledge(family.PublisherId, "3d_v2", port.CompletedOn);
                    foreach (string language in port.LanguageIds)
                    {
                        string receipt = FormattableString.Invariant($"{platform.Id}/{platform.Major}/{port.IsaId}/{language}");
                        var implementation = Knowledge(family.PublisherId, "language." + language, port.CompletedOn);
                        AddRoute(language, platform, compiler?.EvidenceId ?? receipt, implementation?.EvidenceId,
                            implementation?.EvidenceId, sdk?.EvidenceId, supported: true, native: false);
                        if (language == "ASM") continue;
                        foreach (string engine in port.EngineVersionIds)
                        {
                            EngineVersions.Add(engine);
                            engineRoutes.TryAdd((engine, language, platform.Id, platform.Major), graphics?.EvidenceId ?? receipt);
                        }
                    }
                }
            }

            foreach (var installation in operatingSystems.OpeningInstallations)
                if (installation.SystemId != null)
                    SystemDeployments.Add((installation.Hardware.CompanyId, installation.SystemId));
            foreach (var product in snapshot.Products)
                if (ProductPlatform(product) is { } platform)
                    SystemDeployments.Add((product.CompanyId, platform.Id));
            return;
        }

        foreach (var product in snapshot.Products)
        {
            if (product.Kind != WorldAnnualProductKind.Computer || product.ReleasedOn > snapshot.ClosedThrough) continue;
            var design = Knowledge(product.CompanyId, "hardware_design", product.ReleasedOn);
            if (design == null) continue;
            var os = product.PreinstalledOsEvidenceTechId == "console_os" ? Knowledge(product.CompanyId, "console_os", product.ReleasedOn) : null;
            var hal = os == null ? null : Knowledge(product.CompanyId, "os.Hal", product.ReleasedOn);
            bool matureOs = os != null && hal != null;
            // Older snapshots did not identify the CPU. Keep each unknown machine isolated rather than sharing a guessed ISA.
            string isa = product.InstructionSetId ?? "annual-isa/" + product.Id;
            string id = product.Id.ToUpperInvariant();
            var platform = new WorldAnnualPlatform(id, product.Name, Platform.PC, isa, !matureOs, false, product.Id,
                product.CompanyId, product.ReleasedOn, matureOs ? os.EvidenceId : design.EvidenceId);
            Platforms.Add(id, platform);
            Hardware.Add(product.Id, platform);
            SystemDeployments.Add((product.CompanyId, id));
            // Own hardware design proves its instruction encoding; no separate runtime, standard library or exclusive SDK.
            AddRoute("ASM", platform, design.EvidenceId, null, null, null);
            AddNativeTools(product.CompanyId, platform);
            AddShippedRoute(product, platform);
        }

        foreach (var product in snapshot.Products)
        {
            if (product.Kind == WorldAnnualProductKind.Computer || product.CompatibleProductId == null ||
                !Hardware.TryGetValue(product.CompatibleProductId, out var platform) || product.ReleasedOn > snapshot.ClosedThrough) continue;
            SystemDeployments.Add((product.CompanyId, platform.Id));
            AddNativeTools(product.CompanyId, platform);
            if (designs != null || NativeLanguages.Contains(product.DevelopmentLanguageId)) AddShippedRoute(product, platform);
        }

        if (designs != null)
        {
            // An actual adopter with a current platform and compiler can run its implementation there.
            // Limit inferred routes to one platform per adopter and do not use them as native ISA backends.
            var liveHardware = snapshot.Products.Where(p => p.Kind == WorldAnnualProductKind.Computer &&
                p.SupportEndsOn > snapshot.ClosedThrough).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            var systemsByAdopter = SystemDeployments.Where(row => liveHardware.Contains(Platforms[row.System].HardwareId))
                .GroupBy(row => row.Company, StringComparer.Ordinal).ToDictionary(group => group.Key,
                    group => group.Select(row => Platforms[row.System]).OrderByDescending(p => p.ReleasedOn)
                        .ThenBy(p => p.Id, StringComparer.Ordinal).First(), StringComparer.Ordinal);
            foreach (var language in snapshot.Languages)
                foreach (string adopter in language.AdopterCompanyIds)
                {
                    if (!systemsByAdopter.TryGetValue(adopter, out var platform) ||
                        Knowledge(adopter, "compiler", snapshot.ClosedThrough) is not { } compiler ||
                        !known.TryGetValue((adopter, "language." + language.Id), out var implementation)) continue;
                    AddRoute(language.Id, platform, compiler.EvidenceId, implementation.EvidenceId,
                        language.StandardLibraryLevel > 0 ? implementation.EvidenceId : null, null, supported: true, native: false);
                }
        }
    }

    internal static readonly string[] NativeLanguages = ["C", "CPP", "PASCAL", "FORTRAN", "COBOL"];
}

public partial class GameManager
{
    private WorldAnnualTechnologyIndex AnnualTechnology => WorldAnnualTechnologyIndex.For(AnnualHistory?.Snapshot);
    internal IEnumerable<WorldAnnualPlatform> AnnualPlatforms() => GetAnnualDevelopmentTargets();
    internal WorldAnnualPlatform FindAnnualPlatform(string id, int? major = null) => AnnualTechnology?.PlatformVersion(id, major);
    internal WorldAnnualPlatform AnnualHardwarePlatform(string hardwareId) => hardwareId == null ? null : AnnualTechnology?.Hardware.GetValueOrDefault(hardwareId);
    internal WorldAnnualPlatform AnnualProductPlatform(WorldAnnualProduct product) => AnnualTechnology?.ProductPlatform(product);
    internal WorldAnnualLanguageRoute AnnualLanguageRoute(string language, string system, int? major = null) =>
        AnnualTechnology?.LanguageRoute(language, system, major);
    internal string AnnualEngineRoute(string engineVersion, string language, string system, int? major = null) =>
        AnnualTechnology?.EngineRoute(engineVersion, language, system, major);
    internal bool AnnualIsaLanguageReady(string language, string isa) => WorldAnnualOsQueries.For(AnnualHistory?.Snapshot) is { } systems
        ? systems.IsaLanguageReady(language, isa) : AnnualTechnology?.IsaLanguageReady(language, isa) == true;

    private static TechAvailabilityState NewAnnualTechnologyAvailability(int year, int month) => TechAvailabilityState.FromSave(new()
    {
        Languages = [new("ASM", null, Opening: true)], Systems = [], OpeningEngineVersions = [],
        LanguageDeployments = [], SystemDeployments = []
    }, year, month);

    private static void RestoreAnnualTechnologyAvailability(TechAvailabilityState state, WorldAnnualHistoryState history)
    {
        if (WorldAnnualTechnologyIndex.For(history?.Snapshot) is not { } index) return;
        bool languageEcosystem = history.Snapshot.Languages != null;
        foreach (var platform in index.Platforms.Values) state.RecordAnnualSystem(index.ResearchCompany(platform.CompanyId), platform.Id);
        foreach (var (language, origin) in index.Languages)
        {
            if (origin.CompanyId != null) state.RecordAnnualLanguage(index.ResearchCompany(origin.CompanyId), language, languageEcosystem);
            else state.RecordAnnualPublicLanguage(language);
        }
        // Preserve published ownership and existing deployments in saves, including the old annual identity.
        foreach (var (company, language) in index.LanguageDeployments)
            if (state.GetLanguageReadyMonth(AnnualTechnologyCompany(company), language) == null)
                state.RecordAnnualLanguageDeployment(index.ResearchCompany(company), language);
        if (state.Month == 0 && !languageEcosystem)
            foreach (string language in index.OpeningToolchains)
                state.RecordAnnualLanguageDeployment(TechAvailabilityState.PlayerCompanyId, language);
        foreach (var (company, system) in index.SystemDeployments)
            if (!state.IsSystemDeployedBy(AnnualTechnologyCompany(company), system))
                state.RecordSystemDeployment(index.ResearchCompany(company), system);
        foreach (string version in index.EngineVersions) state.RecordAnnualEngineVersion(version);
        if (index.Platforms.Count > 0 && state.IsLanguageAvailable("ASM")) state.RecordAnnualEngineVersion("asm_direct");
    }
}

public sealed partial class TechAvailabilityState
{
    internal void RecordAnnualPublicLanguage(string language) => _languages.TryAdd(language, new(language, null, Opening: true));
    internal void RecordAnnualLanguage(string company, string language, bool opening) => _languages.TryAdd(language, new(language, company, 0, opening));
    internal void RecordAnnualSystem(string company, string id) => _systems.TryAdd(id,
        company == null ? new(id, null, Opening: true) : new(id, company, 0));
    internal void RecordAnnualEngineVersion(string version) => _openingEngineVersions.Add(version);
    internal void RecordAnnualLanguageDeployment(string company, string language, int readyMonth = 0)
    {
        if (IsLanguageAvailable(language) && GetLanguageReadyMonth(company, language) == null)
            AddLanguageDeployment(company, language, readyMonth);
    }
}
