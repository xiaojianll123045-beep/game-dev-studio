using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.CompilerServices;

internal readonly record struct WorldAnnualOsInstallation(WorldAnnualProduct Hardware, string RegionId, bool Institutional,
    string SystemId, int Major, long Units, DateOnly? SupportEndsOn)
{
    internal string IsaId => Hardware.InstructionSetId;
    internal string TargetId => SystemId ?? WorldAnnualOsQueries.BareTargetId(IsaId);
    internal int TargetMajor => SystemId == null ? WorldAnnualOsQueries.BareTargetMajor : Major;
}

internal sealed record WorldAnnualOsPortView(string SystemId, int Major, string IsaId, DateOnly ReleasedOn, DateOnly CompletedOn,
    DateOnly SupportEndsOn, long OpeningHouseholdUnits, long OpeningInstitutionalUnits, ImmutableArray<string> CapabilityTechIds,
    ImmutableArray<string> LanguageIds, ImmutableArray<string> EngineVersionIds, ImmutableArray<string> ModelIds);

// Derived only from the validated cutoff. Monthly deliveries and runtime changes are read from their own ledgers.
internal sealed class WorldAnnualOsQueries
{
    private static readonly ConditionalWeakTable<WorldAnnualSnapshot, WorldAnnualOsQueries> Cache = new();
    private readonly FrozenDictionary<string, WorldAnnualProduct> _computers;
    private readonly FrozenDictionary<string, AnnualPlatformTarget> _preinstalledTargets;
    private readonly FrozenDictionary<string, AnnualIsa> _isas;
    private readonly FrozenDictionary<string, string> _languageNames;
    private readonly FrozenDictionary<string, string> _publisherNames;
    private readonly FrozenSet<string> _activeTargetIds;
    private readonly FrozenSet<string> _systemIds;
    private readonly FrozenDictionary<(string System, int Major), AnnualOsVersion> _versions;
    private readonly FrozenSet<(string System, int Major, string Isa)> _ports;
    private readonly FrozenSet<(string Language, string Isa)> _isaLanguages;
    private readonly ILookup<(string Region, bool Institutional), WorldAnnualOsInstallation> _regionalInstallations;
    private readonly ILookup<(string SystemId, int Major, string IsaId), WorldAnnualOsInstallation> _targetInstallations;
    private readonly FrozenDictionary<string, ImmutableArray<WorldAnnualOsPortView>> _portsBySystem;
    internal const double InstitutionalGameShare = .15;

    internal ImmutableArray<WorldAnnualOsInstallation> OpeningInstallations { get; }
    internal ImmutableArray<AnnualIsa> Isas { get; }
    internal const int BareTargetMajor = 1;
    private const string BareTargetPrefix = "annual-bare/";
    internal static string BareTargetId(string isaId) => BareTargetPrefix + isaId;
    internal static WorldAnnualOsQueries For(WorldAnnualSnapshot snapshot) => snapshot?.OperatingSystems == null ? null :
        Cache.GetValue(snapshot, static opening => new WorldAnnualOsQueries(opening));

    private WorldAnnualOsQueries(WorldAnnualSnapshot snapshot)
    {
        var os = snapshot.OperatingSystems;
        _computers = snapshot.Products.Where(p => p.Kind == WorldAnnualProductKind.Computer)
            .ToFrozenDictionary(p => p.Id, StringComparer.Ordinal);
        _preinstalledTargets = snapshot.Contracts.Where(order => order.PreinstalledTarget != null)
            .ToFrozenDictionary(order => order.Id, order => order.PreinstalledTarget, StringComparer.Ordinal);
        Isas = os.Isas.Where(isa => isa.AvailableOn <= snapshot.ClosedThrough).ToImmutableArray();
        _isas = Isas.ToFrozenDictionary(isa => isa.IsaId, StringComparer.Ordinal);
        _languageNames = (snapshot.Languages ?? []).ToFrozenDictionary(row => row.Id, row => row.Name,
            StringComparer.OrdinalIgnoreCase);
        _publisherNames = snapshot.Firms.ToFrozenDictionary(firm => firm.Id, firm => firm.Name, StringComparer.Ordinal);
        _systemIds = os.Families.Select(f => f.SystemId).ToFrozenSet(StringComparer.Ordinal);
        _versions = os.Versions.ToFrozenDictionary(v => (v.SystemId, v.Major));
        var ports = os.Versions.Where(v => v.ReleasedOn <= snapshot.ClosedThrough).SelectMany(v => v.Ports
            .Where(p => p.CompletedOn <= snapshot.ClosedThrough).Select(p => (Version: v, Port: p))).ToArray();
        _ports = ports.Select(row => (row.Version.SystemId, row.Version.Major, row.Port.IsaId)).ToFrozenSet();
        _isaLanguages = ports.Select(row => row.Port).SelectMany(p => p.LanguageIds
                .Select(language => (language.ToUpperInvariant(), p.IsaId))).ToFrozenSet();
        OpeningInstallations = os.Installations.Select(i => Installation(_computers[i.HardwareId], i.RegionId, i.Institutional,
            i.SystemId, i.Major, i.Units)).ToImmutableArray();
        _activeTargetIds = OpeningInstallations.Where(row => row.Units > 0).Select(row => row.TargetId)
            .ToFrozenSet(StringComparer.Ordinal);
        _regionalInstallations = OpeningInstallations.ToLookup(i => (i.RegionId, i.Institutional));
        _targetInstallations = OpeningInstallations.ToLookup(i => (i.SystemId, i.Major, i.IsaId));
        _portsBySystem = ports.GroupBy(row => row.Version.SystemId, StringComparer.Ordinal)
            .ToFrozenDictionary(group => group.Key, group => group.OrderBy(row => row.Version.Major)
                .ThenBy(row => row.Port.IsaId, StringComparer.Ordinal)
                .Select(row => PortView(row.Version, row.Port)).ToImmutableArray(), StringComparer.Ordinal);
    }

    internal WorldAnnualProduct FindComputer(string id) => id == null ? null : _computers.GetValueOrDefault(id);
    internal AnnualIsa FindIsa(string id) => id == null ? null : _isas.GetValueOrDefault(id);
    internal string FindLanguageName(string id) => id == null ? null : _languageNames.GetValueOrDefault(id);
    internal string FindPublisherName(string id) => id == null ? null : _publisherNames.GetValueOrDefault(id);
    internal bool HasOpeningInstallations(string targetId) => _activeTargetIds.Contains(targetId);
    internal AnnualOsVersion FindVersion(string system, int major) => _versions.GetValueOrDefault((system, major));
    internal IEnumerable<WorldAnnualOsInstallation> HouseholdInstallations(string region) => _regionalInstallations[(region, false)];
    internal IEnumerable<WorldAnnualOsInstallation> InstitutionalInstallations(string region) => _regionalInstallations[(region, true)];

    // Accept both the snapshot bare key (null, 0, ISA) and its runtime target ID.
    internal IEnumerable<WorldAnnualOsInstallation> ByTarget(string systemId, int major, string isaId) =>
        isaId != null && major == BareTargetMajor && systemId == BareTargetId(isaId)
            ? _targetInstallations[(null, 0, isaId)] : _targetInstallations[(systemId, major, isaId)];

    internal ImmutableArray<WorldAnnualOsPortView> GetOsPorts(string systemId) =>
        systemId != null && _portsBySystem.TryGetValue(systemId, out var ports) ? ports : [];

    private WorldAnnualOsPortView PortView(AnnualOsVersion version, AnnualOsPort port)
    {
        long household = 0, institutional = 0;
        var models = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in ByTarget(version.SystemId, version.Major, port.IsaId))
        {
            if (row.Institutional) institutional = checked(institutional + row.Units);
            else household = checked(household + row.Units);
            models.Add(row.Hardware.Id);
        }
        return new(version.SystemId, version.Major, port.IsaId, version.ReleasedOn, port.CompletedOn, version.SupportEndsOn,
            household, institutional, port.CapabilityTechIds.ToImmutableArray(), port.LanguageIds.ToImmutableArray(),
            port.EngineVersionIds.ToImmutableArray(), models.Order(StringComparer.Ordinal).ToImmutableArray());
    }

    internal bool IsAnnualTarget(string system) => system != null &&
        (_systemIds.Contains(system) || system.StartsWith(BareTargetPrefix, StringComparison.Ordinal));
    internal bool SupportsIsa(string system, int major, string isa) => _ports.Contains((system, major, isa)) ||
        major == BareTargetMajor && isa != null && system == BareTargetId(isa);
    internal bool IsaLanguageReady(string language, string isa) => FindIsa(isa) != null &&
        (string.Equals(language, "ASM", StringComparison.OrdinalIgnoreCase) ||
            language != null && _isaLanguages.Contains((language.ToUpperInvariant(), isa)));

    internal static double HouseholdSurvival(int month) => Math.Pow(.985, month);
    internal static long HouseholdUnits(long units, double survival) => (long)Math.Floor(units * survival);
    internal static long ActiveDeliveryUnits(WorldAnnualDeliveryReceipt receipt, int month) => receipt.Institutional ? receipt.Units :
        HouseholdUnits(receipt.Units, MarketDeviceLife.Retention(MarketDeviceForm.Computer, 0, month - receipt.CloseMonth));

    internal WorldAnnualOsInstallation? DeliveryInstallation(string receiptId, WorldAnnualDeliveryReceipt receipt)
    {
        if (FindComputer(receipt.ProductId) is not { } computer) return null;
        // Split household deliveries keep their original order ID. Bulk receipts use the order ID as their key.
        var target = _preinstalledTargets.GetValueOrDefault(receipt.ContractId ?? receiptId);
        return Installation(computer, receipt.RegionId, receipt.Institutional, target?.SystemId, target?.Major ?? 0, receipt.Units);
    }

    private WorldAnnualOsInstallation Installation(WorldAnnualProduct hardware, string region, bool institutional,
        string system, int major, long units) => new(hardware, region, institutional, system, major, units,
            system == null ? null : FindVersion(system, major)?.SupportEndsOn);
}
