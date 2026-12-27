using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameEngine
{
    // Assigned by the producer of a verified version; the display version is independent.
    private string _techHistoryVersionId;
    public string TechHistoryVersionId
    {
        get => _techHistoryVersionId;
        set
        {
            if (_techHistoryVersionId == value) return;
            _techHistoryVersionId = value;
            TechHistoryRewriteSystemIds = new();
        }
    }
    public List<string> TechHistoryRewriteSystemIds { get; set; } = new();
}

public sealed partial class WizardTechnology
{
    public sealed record Option(string Id, string Label, string Reason, bool Enabled,
        AdaptationTarget AdaptationTarget = default);

    private readonly string _companyId;
    private readonly bool _previewDeployment;
    internal const string DirectAssemblyId = "asm_direct";
    private const string Direct = DirectAssemblyId;
    internal static bool UsesProjectEngine(string engineId, IEnumerable<string> assignedLanguages) =>
        !string.IsNullOrEmpty(engineId) && engineId != Direct &&
        assignedLanguages?.Any(language => !string.IsNullOrWhiteSpace(language) && language != "ASM") == true;
    private readonly GameManager _gm;
    private TechAvailabilityState State => _gm.TechAvailability;
    private static TechHistoryCatalog Catalog => TechHistoryCatalog.Current;
    private int Year => State.CalendarYear;

    public WizardTechnology(GameManager gm) : this(gm, TechAvailabilityState.PlayerCompanyId, false) { }

    internal WizardTechnology(GameManager gm, string companyId, bool previewDeployment)
    {
        _gm = gm ?? throw new ArgumentNullException(nameof(gm));
        _companyId = companyId;
        _previewDeployment = previewDeployment;
    }

    private string LanguageLock(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || !State.IsLanguageAvailable(id)) return "newgame.tech.unpublished";
        if (_previewDeployment || _gm.F11LanguageEntitled(_companyId, id)) return null;
        if (State.IsLanguageDeployedBy(_companyId, id)) return "fix.f11.unavailable";
        return State.GetLanguageReadyMonth(_companyId, id).HasValue ? "newgame.tech.training" : "newgame.tech.undeployed";
    }

    private static Option Row(string id, string label, string lockKey, AdaptationTarget target = default,
        string language = null, string engine = null)
    {
        string reason = lockKey switch
        {
            null => null,
            ProjectAdaptationRules.LanguageUnsupportedKey => Loc.TrF(lockKey, language, label),
            ProjectAdaptationRules.EngineUnsupportedKey => Loc.TrF(lockKey, engine, label),
            ProjectAdaptationRules.EngineLanguageUnsupportedKey => Loc.TrF(lockKey, engine, language),
            "newgame.tech.isa_backend" => GameManager.IsaDriverText("此型号缺少所选语言的 ISA 后端，当前仅可用汇编。",
                "This model has no ISA backend for the selected language. Use assembly until one is completed.",
                "لا تتوفر واجهة خلفية للغة المختارة على هذا الطراز. استخدم لغة التجميع حتى يكتمل تطويرها."),
            _ => Loc.Tr(lockKey)
        };
        return new(id, label, reason, lockKey == null, target);
    }

    internal Option U04SoftwareRow(SoftwareLinePlan plan, string system, string label, string reason, string engineLabel) =>
        Row(system, label, reason, language: LanguageLabel(plan.LanguageId), engine: engineLabel);

    private string LanguageLabel(string id) => id == null ? null : Catalog.FindLanguage(id) is { } language
        ? Loc.Tr(language.NameKey) : _gm.LanguageResearch.Supplement.FindPublishedLanguage(id)?.Plan?.Name ?? id;

    public IReadOnlyList<Option> Languages()
    {
        var rows = Catalog.Languages.Where(l => State.IsLanguageAvailable(l.Id)).Select(l => Row(l.Id, LanguageLabel(l.Id), LanguageLock(l.Id))).ToList();
        foreach (var id in State.AvailableLanguageIds.Where(id => Catalog.FindLanguage(id) == null))
            rows.Add(Row(id, LanguageLabel(id), LanguageLock(id)));
        return rows;
    }

    // Slot order is persisted by GameManager's engine serializer. Include its version so
    // upgrading or replacing an engine invalidates a previous selection.
    private string InstanceId(int slot)
    {
        var e = _gm.Engines[slot];
        return FormattableString.Invariant($"engine/{slot}/{e.Generation}/{Uri.EscapeDataString(e.Name ?? "")}/{Uri.EscapeDataString(e.VersionTag ?? "")}/{Uri.EscapeDataString(e.TechHistoryVersionId ?? "")}");
    }

    public GameEngine ResolveEngine(string id)
    {
        if (id == null || id == Direct) return null;
        for (int slot = 0; slot < _gm.Engines.Count; slot++)
        {
            var engine = _gm.Engines[slot];
            if (engine.AvailableForNewProjects && InstanceId(slot) == id) return engine;
        }
        return null;
    }

    private string BindingLock(string languageId, string version, EngineTechnicalRelease technical = null)
    {
        if (version == Direct) return languageId == "ASM" ? null : ProjectAdaptationRules.EngineLanguageUnsupportedKey;
        if (technical != null)
            return technical.SupportsImplementation(languageId) || _gm.F11HasBinding(_companyId, languageId, version)
                ? null : ProjectAdaptationRules.EngineLanguageUnsupportedKey;
        if (string.IsNullOrEmpty(version) || !State.IsOpeningEngineVersionAvailable(version)) return "newgame.tech.unknown_version";
        if (_gm.F11HasBinding(_companyId, languageId, version)) return null;
        return Catalog.QueryRuntimeEngineLanguage(version, languageId) switch
        {
            TechSupportStatus.Supported => null,
            TechSupportStatus.Unverified => "newgame.tech.unverified",
            _ => ProjectAdaptationRules.EngineLanguageUnsupportedKey
        };
    }

    public IReadOnlyList<Option> Engines(string languageId)
    {
        string languageLock = LanguageLock(languageId);
        var rows = new List<Option> { Row(null, Loc.Tr("newgame.ui.noEngine"), languageLock) };
        var direct = Catalog.FindEngineVersion(Direct);
        if (direct != null && languageId == "ASM")
            rows.Add(Row(Direct, Loc.Tr(direct.NameKey), languageLock ?? BindingLock(languageId, Direct)));
        for (int slot = 0; slot < _gm.Engines.Count; slot++)
        {
            var e = _gm.Engines[slot];
            if (!e.AvailableForNewProjects) continue;
            string version = e.TechHistoryVersionId == Direct ? null : e.TechHistoryVersionId;
            string label = $"{e.Name} ({e.VersionTag})";
            rows.Add(Row(InstanceId(slot), label, languageLock ?? BindingLock(languageId, version, e.TechnicalRelease),
                language: LanguageLabel(languageId), engine: label));
        }
        foreach (var offer in _gm.ExternalEngineOffers())
        {
            string label = Catalog.FindEngineVersion(offer.Version) is { } entry ? Loc.Tr(entry.NameKey) : offer.Seller;
            if (offer.Benchmark is decimal score) label += $" · {Loc.Tr("world_dir.fact.performance")} {score:N1}";
            rows.Add(Row(offer.Id, label, languageLock ?? BindingLock(languageId, offer.Version, offer.Technical),
                language: LanguageLabel(languageId), engine: label));
        }
        return rows;
    }

    private IEnumerable<IndustryHardwareProduct> IsaModels() => _gm.DesignTargets.Where(model =>
        _gm.NewIsaForBlueprint(model.Blueprint) != null ||
        (model.Blueprint.ChipId == null && _companyId == TechAvailabilityState.PlayerCompanyId));

    private static string IsaModelId(IndustryHardwareProduct model) => FormattableString.Invariant($"isa-model/{model.Id}");

    private IndustryHardwareProduct IsaModel(string id)
    {
        if (id == null || !id.StartsWith("isa-model/", StringComparison.Ordinal)) return null;
        foreach (var model in IsaModels()) if (IsaModelId(model) == id) return model;
        return null;
    }

    internal IndustryPlatformTarget SignedModel(string id) => IsaModel(id) is { } model ? _gm.SignOwnTarget(model) : null;

    private string SystemLabel(string id) => IsaModel(id)?.Name ?? _gm.OsProjects.FindProduct(id)?.Name ?? _gm.FindAnnualPlatform(id)?.Name ??
        (Catalog.FindSystem(id) is { } historical ? Loc.Tr(historical.NameKey) : id);

    public Platform PlatformFor(string systemId) => PlatformFor(systemId, null);

    private Platform PlatformFor(string systemId, int? systemMajor)
    {
        if (IsaModel(systemId) is { } model) return GameManager.DevicePlatform(model.Blueprint.Form);
        var system = systemId == null ? null : Catalog.FindSystem(systemId);
        if (_gm.OsProjects.FindProduct(systemId)?.FindVersion(systemMajor)?.Hardware.FirstOrDefault() is { } target)
            return target.Kind switch { OsHardwareKind.Phone => Platform.Mobile, OsHardwareKind.Console or OsHardwareKind.Handheld => Platform.Console, _ => Platform.PC };
        if (_gm.FindAnnualPlatform(systemId, systemMajor) is { } annual) return annual.Platform;
        if (system == null) throw new ArgumentOutOfRangeException(nameof(systemId), systemId, "Unknown system platform");
        if (system.Id is "IOS" or "AND") return Platform.Mobile;
        return GameManager.HistoricalConsoleSdk(system) ? Platform.Console : Platform.PC;
    }

    internal IReadOnlyList<string> InstructionSetsFor(string systemId, int? systemMajor = null)
    {
        if (IsaModel(systemId) is { } model)
            return (systemMajor is null or 0) && _gm.WizardModelInstructionSet(systemId, model.Blueprint) is { } isa ? [isa] : [];
        var product = _gm.OsProjects.FindProduct(systemId);
        var version = product?.FindVersion(systemMajor);
        if (version != null)
            return WizardProjectPlan.NormalizeIsaIds(version.Hardware.Where(target => _gm.WizardReadyHardware(product, version, target))
                .Select(_gm.WizardInstalledInstructionSet));
        if (product != null) return [];
        if (_gm.FindAnnualPlatform(systemId, systemMajor) is { } annual)
            return WizardProjectPlan.NormalizeIsaIds(annual.PortIsaIds ?? [annual.IsaId]);
        var historical = Catalog.FindSystem(systemId);
        return historical == null || systemMajor is not (null or 0) ? [] : [_gm.WizardHistoricalInstructionSet(historical.Id)];
    }

    internal static string NormalizeInstructionSet(string isaId) => string.IsNullOrWhiteSpace(isaId) ? null : isaId.Trim();

    internal IReadOnlyList<string> EligibleInstructionSetsFor(string languageId, string engineId, string systemId,
        int? systemMajor = null, string historicalEngineVersion = null)
    {
        var matrix = new Matrix(this, engineId, historicalEngineVersion);
        var row = ReadSystem(languageId, engineId, systemId, matrix, systemMajor);
        return row.Enabled ? MatrixInstructionSets(languageId, matrix, row.Id, systemMajor) : [];
    }

    internal Func<string, string, int?, (Option Row, IReadOnlyList<string> Isas)> BuildIsaRouteReader(string engineId, bool technicalOnly)
    {
        var matrix = new Matrix(this, engineId, technicalOnly: technicalOnly) { LanguageLocks = new(StringComparer.Ordinal) };
        return (language, system, major) =>
        {
            var row = ReadSystem(language, engineId, system, matrix, major);
            return (row, row.Enabled && row.Id == system ? MatrixInstructionSets(language, matrix, system, major) : []);
        };
    }

    private IReadOnlyList<string> MatrixInstructionSets(string languageId, Matrix matrix, string id, int? systemMajor)
    {
        var isas = InstructionSetsFor(id, systemMajor);
        if (languageId == "ASM" || isas.Count == 0) return isas;
        if (_gm.OsProjects.FindProduct(id) != null)
            return isas.Where(isa => _gm.IsaLanguageReady(languageId, isa)).ToArray();
        if (IsaModel(id) != null) return isas; // The model route already checks its language backend.
        if (_gm.FindAnnualPlatform(id, systemMajor) is { PortIsaIds: not null } platform)
            return _gm.GetOsPorts(id).Where(port => port.Major == platform.Major &&
                AnnualPortSupportsLanguage(port, languageId) &&
                isas.Contains(port.IsaId) &&
                (matrix.Version == null || matrix.Technical != null || port.EngineVersionIds.Contains(matrix.Version)))
                .Select(port => port.IsaId).ToArray();
        return isas; // The catalog and older opening snapshots provide system-level language evidence.
    }

    private bool AnnualPortSupportsLanguage(WorldAnnualOsPortView port, string language) =>
        port.LanguageIds.Contains(language, StringComparer.OrdinalIgnoreCase) ||
        _gm.LanguageResearch.Supplement.HasCompletedSystemBackend(language, port.SystemId, Year) &&
        _gm.IsaLanguageReady(language, port.IsaId);

    internal IAdaptationMatrix SoftwareMatrix(string engineId)
    {
        return new Matrix(this, engineId);
    }

    internal IReadOnlyList<Option> SoftwareEngines(string languageId) => Engines(languageId);

    internal string EngineDisplayName(string id) => _gm.ResolveExternalEngine(id) is { } offer && Catalog.FindEngineVersion(offer.Version) is { } entry
        ? Loc.Tr(entry.NameKey) : _gm.ResolveExternalEngine(id)?.Seller;

    internal string SoftwareEngineVersion(string engineId) => ((Matrix)SoftwareMatrix(engineId)).Version;

    internal IAdaptationMatrix VersionedSoftwareMatrix(string engineId, IEnumerable<SoftwareSystemSupport> targets, string historicalVersion = null) =>
        new Matrix(this, engineId, historicalVersion, systemMajors: targets.GroupBy(target => target.SystemId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().MajorVersion, StringComparer.Ordinal));

    private sealed class Matrix : IAdaptationMatrix
    {
        private readonly WizardTechnology _owner;
        // A synchronous system batch can share language and platform eligibility across rows.
        internal Dictionary<string, string> LanguageLocks;
        private bool? _mobileEra;
        private static readonly object PreviewResearchIndexKey = new();
        private readonly Func<LanguageResearchSupplement.SystemResearchIndex> _buildResearchIndex;
        private readonly GameEngine _engine;
        private readonly IReadOnlyDictionary<string, int> _systemMajors;
        internal readonly bool TechnicalOnly;
        public readonly string Version;
        public EngineTechnicalRelease Technical { get; }
        public string EngineLabel { get; }

        public Matrix(WizardTechnology owner, string engineId, string historicalVersion = null,
            IReadOnlyDictionary<string, int> systemMajors = null, bool technicalOnly = false)
        {
            _owner = owner;
            TechnicalOnly = technicalOnly;
            _buildResearchIndex = BuildResearchIndex;
            _systemMajors = systemMajors;
            _engine = owner.ResolveEngine(engineId);
            var offer = owner._gm.ResolveExternalEngine(engineId);
            Version = historicalVersion ?? offer?.Version ?? (engineId == Direct ? Direct : _engine?.TechHistoryVersionId);
            Technical = _engine?.TechHistoryVersionId == Version ? _engine?.TechnicalRelease : null;
            if (Technical == null && offer?.Version == Version) Technical = offer?.Technical;
            if (Technical == null && historicalVersion?.StartsWith("f07/engine/", StringComparison.Ordinal) == true)
                Technical = owner._gm.Engines.SelectMany(engine => engine.PriorVersions.Append(engine.CapturePublishedVersion()))
                    .FirstOrDefault(release => release.VersionId == historicalVersion)?.Technical;
            if (engineId != Direct && Version == Direct) Version = null;
            EngineLabel = Version != null && Catalog.FindEngineVersion(Version) is { } historical ? Loc.Tr(historical.NameKey) : _engine?.Name ?? offer?.Seller;
        }

        public bool KnowsLanguage(string id) => !string.IsNullOrWhiteSpace(id) && _owner.LanguageLock(id) == null;
        public bool KnowsEngineVersion(string id) => id != null && id == Version &&
            (id == Direct || Technical != null || _owner.State.IsOpeningEngineVersionAvailable(id));
        public string CanonicalSystemId(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            if (Catalog.FindSystem(id) != null) return id;
            if (_owner._gm.OsProjects.FindProduct(id) != null) return id;
            if (_owner._gm.FindAnnualPlatform(id) is { } annual) return annual.Id;
            return Catalog.Systems.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase))?.Id ??
                _owner.State.AvailableSystemIds.FirstOrDefault(s => string.Equals(s, id, StringComparison.OrdinalIgnoreCase)) ??
                (_owner.IsaModel(id) is { } model ? IsaModelId(model) : null);
        }

        public AdaptationMatrixEdges Query(string languageId, string engineVersionId, string canonicalSystemId) =>
            engineVersionId != Version ? default : ReadEdges(languageId, engineVersionId, canonicalSystemId, out _,
                _systemMajors != null && _systemMajors.TryGetValue(canonicalSystemId, out int major) ? major : null);

        private bool EraPlatform(Platform platform)
        {
            if (LanguageLocks == null) return _owner._gm.EraPlatform(platform);
            if (platform is Platform.Mobile or Platform.All) return _mobileEra ??= _owner._gm.EraPlatform(platform);
            return _owner._gm.EraPlatform(platform);
        }

        private LanguageResearchSupplement.SystemResearchIndex BuildResearchIndex() =>
            _owner._gm.LanguageResearch.Supplement.BuildSystemResearchIndex();

        private TechSupportStatus SystemLanguageSupport(string language, string system, int year,
            string profile = null, WorldAnnualPlatform annual = null)
        {
            var supplement = _owner._gm.LanguageResearch.Supplement;
            if (LanguageLocks == null || _owner._gm.GameWizardPreview is not { } preview)
                return supplement.QueryLanguageSystem(language, system, year, profile);
            // FindResearchSystem resolves the annual ID first. A known annual row
            // provides that ID without allocating a TechHistorySystem on every lookup.
            string knownId = annual?.Id ?? supplement.FindSystem(system)?.Id;
            if (knownId == null || string.IsNullOrWhiteSpace(language)) return TechSupportStatus.Unsupported;
            return supplement.QueryKnownSystem(language, knownId, year, profile,
                preview.Get(PreviewResearchIndexKey, _buildResearchIndex));
        }

        private static AdaptationMatrixEdges DirectAssemblyEdges(string version) => version != null
            ? new(AdaptationSupport.Supported, AdaptationSupport.Supported, AdaptationSupport.Supported,
                AdaptationSupport.Supported)
            : new(AdaptationSupport.Supported);

        public AdaptationMatrixEdges ReadEdges(string languageId, string version, string id, out string lockKey, int? systemMajor = null)
        {
            int year = _owner.Year;
            if (TechnicalOnly) lockKey = !string.IsNullOrWhiteSpace(languageId) && _owner.State.IsLanguageAvailable(languageId)
                ? null : "newgame.tech.unpublished";
            else if (LanguageLocks == null || languageId == null) lockKey = _owner.LanguageLock(languageId);
            else if (!LanguageLocks.TryGetValue(languageId, out lockKey))
                LanguageLocks.Add(languageId, lockKey = _owner.LanguageLock(languageId));
            if (lockKey == null && !TechnicalOnly && !_owner._gm.IsLanguageTargetLicensed(_owner._companyId, languageId, id))
                lockKey = "fix.f11.unavailable";
            bool assembly = languageId == "ASM";
            if (version == Direct && !assembly)
            {
                lockKey ??= ProjectAdaptationRules.EngineLanguageUnsupportedKey;
                return default;
            }
            if (_owner.IsaModel(id) is { } model)
            {
                if (systemMajor is not (null or 0) || _owner._gm.WizardModelInstructionSet(id, model.Blueprint) == null)
                {
                    lockKey ??= "newgame.tech.unverified";
                    return default;
                }
                bool consoleModel = GameManager.DevicePlatform(model.Blueprint.Form) == Platform.Console &&
                    IndustryHardwareDesign.IsPlatform(model.Blueprint.Form);
                var consoleSdk = consoleModel ? _owner._gm.ConsoleModelSdkTarget(_owner._gm.SignOwnTarget(model)) : null;
                if (consoleModel && consoleSdk == null) lockKey ??= "development.console_kit.unsupported";
                else if (consoleModel && !TechnicalOnly && !_owner._previewDeployment && !_owner._gm.HasPlatformSdk(_owner._companyId, consoleSdk))
                    lockKey ??= GameManager.SdkRequired;
                if (!consoleModel && !TechnicalOnly && !_owner._previewDeployment && !_owner._gm.HasPlatformSdk(_owner._companyId,
                    new PlatformSdkTarget(PlatformSdkTargetKind.PlayerModel, "", model.Id))) lockKey ??= GameManager.SdkRequired;
                if (!assembly && (model.Blueprint.ChipId == null || !_owner._gm.NewIsaAllowsLanguage(model.Blueprint, languageId)))
                    lockKey ??= "newgame.tech.isa_backend";
                if (!EraPlatform(_owner.PlatformFor(id))) lockKey ??= "newgame.tech.platform";
                if (lockKey != null) return default;
                if (assembly) return DirectAssemblyEdges(version);
                if (Technical != null) return ReadEngineExport(languageId, id, AdaptationSupport.Supported, 0);
                return new(AdaptationSupport.Supported, RequiresRewrite: true);
            }
            var os = _owner._gm.OsProjects.FindProduct(id);
            var annual = os == null ? _owner._gm.FindAnnualPlatform(id, systemMajor) : null;
            if (os == null && annual == null && systemMajor == 0 && Catalog.FindSystem(id) != null)
                annual = _owner._gm.FindAnnualPlatform(id);
            if (os == null && id == GameManager.BallySystemId && !GameManager.AllowsBallyBuild(languageId, version))
            {
                lockKey ??= "development.console_kit.bally_limits";
                return default;
            }
            if (!_owner.State.IsSystemAvailable(id)) lockKey ??= "newgame.tech.unpublished";
            var osVersion = os?.FindVersion(systemMajor);
            if (osVersion?.ReleasedMonth > _owner._gm.GameMonth) lockKey ??= "newgame.tech.unpublished";
            if (osVersion?.SupportEndedMonth is int end && end <= _owner._gm.GameMonth) lockKey ??= "newgame.tech.unverified";
            else if (osVersion != null && !TechnicalOnly && !_owner._previewDeployment && !_owner._gm.HasPlatformSdk(_owner._companyId, _owner._gm.SystemSdkTarget(id, osVersion.Major)))
                lockKey ??= GameManager.SdkRequired;
            if (!assembly && osVersion?.Design?.SystemApi == OsSystemApi.None) lockKey ??= "newgame.tech.target_tools";
            if ((os != null || annual == null && Catalog.FindSystem(id) == null) && osVersion?.Hardware.Count is not > 0)
            {
                lockKey ??= "newgame.tech.unverified";
                return default;
            }
            if (osVersion?.Hardware.Count > 0)
            {
                if (!TechnicalOnly && !_owner._gm.EcosystemDevelopmentLicense(os, osVersion, _owner._companyId)) lockKey ??= "fix.f07.license_refused";
                if (!EraPlatform(_owner.PlatformFor(id, osVersion.Major))) lockKey ??= "newgame.tech.platform";
                if (lockKey != null) return default;
                if (!osVersion.Hardware.Any(target => _owner._gm.WizardReadyHardware(os, osVersion, target) &&
                    (!assembly || _owner._gm.WizardInstalledInstructionSet(target) != null)))
                {
                    lockKey = ProjectAdaptationRules.HardwareInsufficientKey;
                    return new(HardwareMeetsRequirements: false, Language: AdaptationSupport.Unsupported);
                }
                if (assembly) return DirectAssemblyEdges(version);
                var native = ToSupport(SystemLanguageSupport(languageId, id, year));
                if (version == null) return new(native);
                var technical = Technical == null ? default : ReadEngineExport(languageId, id, native, osVersion.Major);
                if (technical.Combination == AdaptationSupport.Supported) return technical;
                var binding = Technical == null ? ToSupport(Catalog.QueryRuntimeEngineLanguage(version, languageId)) : technical.EngineLanguage;
                var exports = os.AbiVersions(osVersion.Major).SelectMany(major => major.EngineExports);
                bool validated = exports.Contains(new(version, languageId));
                bool exportsToSystem = validated || exports.Any(export => export.EngineVersionId == version);
                if (Technical != null && !exportsToSystem) return technical;
                return new(native, validated ? AdaptationSupport.Supported : binding, exportsToSystem ? AdaptationSupport.Supported : default,
                    validated ? AdaptationSupport.Supported : default);
            }
            if (annual != null && systemMajor.HasValue && systemMajor != annual.Major &&
                !(systemMajor == 0 && Catalog.FindSystem(id) != null))
            {
                lockKey ??= "newgame.tech.unverified";
                return default;
            }
            if (annual == null && systemMajor is not (null or 0))
            {
                lockKey ??= "newgame.tech.unverified";
                return default;
            }
            if (annual is { PortIsaIds.Count: 0 })
            {
                lockKey ??= ProjectAdaptationRules.HardwareInsufficientKey;
                return default;
            }
            string profile = LanguageResearchSupplement.SystemProfile(languageId);
            var language = Catalog.FindLanguageSystemEdge(languageId, id, profile);
            string routeVersion = assembly ? Direct : version;
            var combo = routeVersion == null ? null : Catalog.FindCombination(languageId, routeVersion, id, profile);
            var export = routeVersion == null ? null : Catalog.FindEngineSystemEdge(routeVersion, id, profile);
            bool proprietary = annual?.SdkRequired == true || GameManager.HistoricalConsoleSdk(Catalog.FindSystem(id)) ||
                language?.Requirement == "licensed_sdk" || combo?.Requirement == "licensed_sdk" || export?.Requirement == "licensed_sdk";
            if (proprietary && !TechnicalOnly && !_owner._previewDeployment &&
                !_owner._gm.HasPlatformSdk(_owner._companyId, _owner._gm.SystemSdkTarget(id, annual?.Major ?? 0)))
                lockKey ??= GameManager.SdkRequired;
            if (!assembly && annual == null && !proprietary && !TechnicalOnly && !_owner._previewDeployment && combo?.ProvidesLanguageRuntime != true && language?.Requirement != null &&
                !_owner._gm.HasPlatformSdk(_owner._companyId, _owner._gm.SystemSdkTarget(id, 0)))
                lockKey ??= "newgame.tech.target_tools";
            // The verified target toolchain supplies native support without a generic cross-platform toolkit.
            if (annual == null && !EraPlatform(_owner.PlatformFor(id))) lockKey ??= "newgame.tech.platform";
            if (lockKey != null || string.IsNullOrEmpty(languageId)) return default;
            if (assembly) return DirectAssemblyEdges(version);
            if (annual?.PortIsaIds != null)
            {
                var ports = _owner._gm.GetOsPorts(id).Where(port => port.Major == annual.Major &&
                    _owner.AnnualPortSupportsLanguage(port, languageId));
                var native = ports.Any() ? AdaptationSupport.Supported : AdaptationSupport.Unsupported;
                if (Technical != null) return ReadEngineExport(languageId, id, native, annual.Major);
                if (version == null) return new(native);
                bool exported = ports.Any(port => port.EngineVersionIds.Contains(version));
                var support = exported ? AdaptationSupport.Supported : AdaptationSupport.Unsupported;
                return new(native, support, support, support);
            }
            var languageSupport = SystemLanguageSupport(languageId, id, year, profile, annual);
            if (Technical != null) return ReadEngineExport(languageId, id, ToSupport(languageSupport), annual?.Major);
            if (annual != null && version != null && _owner.State.IsOpeningEngineVersionAvailable(version) &&
                _owner._gm.AnnualEngineRoute(version, languageId, id, annual.Major) != null)
                return new(ToSupport(languageSupport), AdaptationSupport.Supported, AdaptationSupport.Supported, ToSupport(languageSupport));
            var exportSupport = export?.Status ?? TechSupportStatus.Unsupported;
            bool verified = languageSupport == TechSupportStatus.Supported && exportSupport == TechSupportStatus.Supported &&
                _owner._gm.F11HasBinding(_owner._companyId, languageId, version, id);
            return new(ToSupport(languageSupport),
                version == null ? default : ToSupport(verified ? TechSupportStatus.Supported : Catalog.QueryRuntimeEngineLanguage(version, languageId)),
                ToSupport(exportSupport),
                ToSupport(verified ? TechSupportStatus.Supported : combo?.Status ?? TechSupportStatus.Unsupported), combo?.ProvidesLanguageRuntime == true,
                RequiresRewrite: _engine?.TechHistoryRewriteSystemIds?.Contains(id) == true);
        }

        private AdaptationMatrixEdges ReadEngineExport(string languageId, string id, AdaptationSupport languageSupport, int? systemMajor = null)
        {
            int major = systemMajor ?? _owner._gm.EngineSystemMajor(id);
            var binding = languageId == _owner._gm.EngineExportImplementation(Technical, id, major) ||
                _owner._gm.F11HasBinding(_owner._companyId, languageId, Version, id)
                ? AdaptationSupport.Supported : AdaptationSupport.Unsupported;
            var export = _owner._gm.CanUseEngineExport(Technical, id, major) ? AdaptationSupport.Supported : AdaptationSupport.Unsupported;
            var combo = binding == AdaptationSupport.Supported && export == AdaptationSupport.Supported
                ? languageSupport : AdaptationSupport.Unsupported;
            return new(languageSupport, binding, export, combo,
                RequiresRewrite: _engine?.TechHistoryRewriteSystemIds.Contains(id) == true);
        }

        private static AdaptationSupport ToSupport(TechSupportStatus status) => status switch
        {
            TechSupportStatus.Supported => AdaptationSupport.Supported,
            TechSupportStatus.Unverified => AdaptationSupport.Unverified,
            _ => AdaptationSupport.Unsupported
        };
    }

    internal AdaptationTarget EcosystemSoftwareTarget(string languageId, string engineId, SoftwareSystemSupport system) =>
        EcosystemSoftwareTarget(languageId, engineId, system, (Matrix)SoftwareMatrix(engineId));

    internal Func<string, SoftwareSystemSupport, AdaptationTarget> BuildSoftwareTargetReader(string engineId)
    {
        var matrix = (Matrix)SoftwareMatrix(engineId);
        return (language, system) => EcosystemSoftwareTarget(language, engineId, system, matrix);
    }

    private AdaptationTarget EcosystemSoftwareTarget(string languageId, string engineId, SoftwareSystemSupport system, Matrix matrix)
    {
        return ReadSystem(languageId, engineId, system.SystemId, matrix, system.MajorVersion).AdaptationTarget;
    }

    public Option System(string languageId, string engineId, string systemId, int? systemMajor = null, string historicalEngineVersion = null) =>
        ReadSystem(languageId, engineId, systemId, new Matrix(this, engineId, historicalEngineVersion), systemMajor);

    internal Func<string, string, Option> BuildSystemReader(string engineId)
    {
        var matrix = new Matrix(this, engineId) { LanguageLocks = new(StringComparer.Ordinal) };
        return (language, system) => ReadSystem(language, engineId, system, matrix);
    }

    internal string MarketLabel(string id) => SystemLabel(id);

    private Option ReadSystem(string languageId, string engineId, string systemId, Matrix matrix, int? systemMajor = null,
        string languageLabel = null)
    {
        string id = matrix.CanonicalSystemId(systemId);
        if (id == null)
            return Row(systemId, systemId, "newgame.tech.unverified", new AdaptationTarget(systemId, false, false));
        var edges = matrix.ReadEdges(languageId, matrix.Version, id, out string reason, systemMajor);
        if (engineId != null && languageId != "ASM") reason ??= BindingLock(languageId, matrix.Version, matrix.Technical);
        bool runtime = engineId != null && edges.ProvidesLanguageRuntime && edges.Combination == AdaptationSupport.Supported &&
            edges.Language == AdaptationSupport.Unsupported;
        var target = new AdaptationTarget(id, edges.Language == AdaptationSupport.Supported || runtime,
            engineId == null || (edges.EngineExport == AdaptationSupport.Supported && edges.Combination == AdaptationSupport.Supported),
            EngineSupportsLanguage: engineId == null || edges.EngineLanguage == AdaptationSupport.Supported,
            HardwareMeetsRequirements: edges.HardwareMeetsRequirements, RequiresRewrite: edges.RequiresRewrite);
        if (reason == null && (edges.Language == AdaptationSupport.Unverified || edges.EngineLanguage == AdaptationSupport.Unverified ||
            edges.EngineExport == AdaptationSupport.Unverified || edges.Combination == AdaptationSupport.Unverified))
            reason = "newgame.tech.unverified";
        var classification = ProjectAdaptationRules.Classify(languageId, engineId, target);
        if (!classification.CanSelect) reason ??= classification.ReasonKeys[0];
        if (reason != null && classification.CanSelect) target = target with { LanguageSupports = false };
        return Row(id, SystemLabel(id), reason, target, languageLabel ?? LanguageLabel(languageId), matrix.EngineLabel);
    }

    public IReadOnlyList<Option> Systems(string languageId, string engineId)
    {
        using var preview = _gm.BeginGameWizardPreview();
        return Systems(languageId, engineId, (Matrix)SoftwareMatrix(engineId));
    }

    internal IReadOnlyList<Option> PortSystems(string languageId, string engineId, string[] candidates = null)
    {
        using var preview = _gm.BeginGameWizardPreview();
        var matrix = (Matrix)SoftwareMatrix(engineId);
        var enabled = candidates == null ? Systems(languageId, engineId, matrix, enabledOnly: true) :
            candidates.Select(id => ReadSystem(languageId, engineId, id, matrix)).Where(row => row.Enabled).ToArray();
#if DEBUG
        if (SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_CHECK_PORT_ROWS") == "1") {
            var reference = Systems(languageId, engineId);
            var expected = candidates == null ? reference.Where(row => row.Enabled) :
                candidates.Select(id => reference.First(row => row.Id == id)).Where(row => row.Enabled);
            if (!enabled.SequenceEqual(expected)) throw new InvalidOperationException("Port systems mismatch");
            Godot.GD.Print($"PORT ROWS PASS all={reference.Count} enabled={enabled.Count}");
        }
#endif
        return enabled;
    }

    internal IEnumerable<string> GameTargetIds() => Catalog.Systems.Where(system => State.IsSystemAvailable(system.Id)).Select(system => system.Id)
        .Concat(State.AvailableSystemIds.Where(id => Catalog.FindSystem(id) == null))
        .Concat(IsaModels().Select(IsaModelId));

    internal IEnumerable<string> GameTargetIds(HashSet<string> requested) => requested.Count == 0 ? Array.Empty<string>() :
        Catalog.Systems.Where(system => requested.Contains(system.Id) && State.IsSystemAvailable(system.Id)).Select(system => system.Id)
            .Concat(State.AvailableSystemIds.Where(id => requested.Contains(id) && Catalog.FindSystem(id) == null))
            .Concat(IsaModels().Select(IsaModelId).Where(requested.Contains));

    private IReadOnlyList<Option> Systems(string languageId, string engineId, Matrix matrix, bool enabledOnly = false)
    {
        matrix.LanguageLocks ??= new(StringComparer.Ordinal);
        string languageLabel = LanguageLabel(languageId);
        var rows = new List<Option>();
        foreach (string id in GameTargetIds())
        {
            var row = ReadSystem(languageId, engineId, id, matrix, languageLabel: languageLabel);
            if (!enabledOnly || row.Enabled) rows.Add(row);
        }
        return rows;
    }

    internal AdaptationEstimate EvaluateForCommit(NewGameDraft draft, AdaptationProjectSize size, IReadOnlyList<NewGameSystem> rows)
    {
        if (draft?.SystemIds == null || draft.SystemIds.Count == 0 || draft.RewriteIds == null || rows == null ||
            !double.IsFinite(size.BaseMonths) || size.BaseMonths <= 0 || size.TeamSize <= 0) return null;
        var selected = draft.SystemIds.ToHashSet(StringComparer.Ordinal);
        if (selected.Count != draft.SystemIds.Count || !draft.RewriteIds.IsSubsetOf(selected) || draft.RewriteIds.Contains(draft.SystemIds[0])) return null;
        var matrix = new Matrix(this, draft.EngineId);
        if (draft.EngineId != null && matrix.Version == null) return null;
        var selections = new List<AdaptationSelection>();
        var preview = new List<AdaptationTarget>();
        foreach (var row in rows)
        {
            if (row == null) return null;
            var target = row.Target;
            bool chosen = selected.Contains(target.SystemId);
            if (target.Selected != chosen) return null;
            if (!chosen) continue;
            if (row.LockedReason != null || target.IsMain != (target.SystemId == draft.SystemIds[0]) ||
                target.IndependentTeamSize != (draft.RewriteIds.Contains(target.SystemId) ? 1 : 0)) return null;
            selections.Add(new(target.SystemId, true, target.IndependentTeamSize, target.IsMain));
            preview.Add(target);
        }
        if (selections.Count != selected.Count || !ProjectAdaptationRules.TryEvaluateSubmission(matrix, draft.LanguageId,
            matrix.Version, selections, size, out var estimate, out _)) return null;
        for (int i = 0; i < preview.Count; i++)
        {
            var actual = estimate.Targets[i];
            var displayed = ProjectAdaptationRules.Classify(draft.LanguageId, draft.EngineId, preview[i]);
            if (!actual.Included || actual.Status != displayed.Status ||
                (preview[i].IndependentTeamSize > 0 && !actual.CanRewriteIndependently)) return null;
        }
        return estimate;
    }
}
