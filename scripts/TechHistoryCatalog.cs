#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using GodotFile = Godot.FileAccess;

public enum TechSupportStatus
{
    Unsupported,
    Supported,
    Unverified
}

public sealed record TechHistoryLanguage(string Id, string NameKey, int FirstYear, int? HistoricalYear,
    string Orientation, string? PersonYearBand, decimal? MinPersonYears, decimal? MaxPersonYears, decimal? PersonYears)
{
    public bool B06OpeningTitle { get; init; }
}

public sealed record TechHistorySystem(string Id, string NameKey, int FirstYear, int? HistoricalYear,
    string Kind, string Architecture, string? PersonYearBand, decimal? MinPersonYears, decimal? MaxPersonYears, decimal? PersonYears,
    [property: JsonPropertyName("firstMonth")] int? RecordedFirstMonth = null)
{
    public bool B06OpeningTitle { get; init; }
    public string? DefaultLicensePolicy { get; init; }

    [JsonIgnore] public int FirstMonth => RecordedFirstMonth ?? 1;

    public bool InCalendar(int year, int careerMonth) => year > FirstYear || year == FirstYear && careerMonth % 12 + 1 >= FirstMonth;
}

public sealed record TechHistoryEngineVersion(string Id, string NameKey, int FirstYear);
public sealed record TechHistoryAssemblerEffort(decimal MinPersonYears, decimal MaxPersonYears, string PersonYearBand);
public sealed record TechHistorySnapshot(int Year, IReadOnlyList<string> LanguageIds, IReadOnlyList<string> SystemIds);

public sealed record TechHistoryLanguageSystemEdge(string LanguageId, string SystemId, int EarliestYear,
    TechSupportStatus Status, string Source, string? TargetProfile, string? Requirement);

public sealed record TechHistoryEngineSystemEdge(string EngineVersionId, string SystemId, int EarliestYear,
    TechSupportStatus Status, string Source, string? TargetProfile, string? Requirement);

public sealed record TechHistoryEngineLanguageEdge(string EngineVersionId, string LanguageId, int EarliestYear,
    TechSupportStatus Status, string Source);

public sealed record TechHistoryCombination(string LanguageId, string EngineVersionId, string SystemId, int EarliestYear,
    TechSupportStatus Status, string Source, string? TargetProfile, string? Requirement, bool ProvidesLanguageRuntime);

/// <summary>Historical reference and compatibility evidence. World release, deployment and SDK entitlement are checked by callers.</summary>
public sealed class TechHistoryCatalog
{
    public const string NativeProfile = "native";
    public const string WebProfile = "web";
    public const string HostedProfile = "hosted";

    private const string ResourcePrefix = "res://data/tech_history_";
    private static readonly Lazy<TechHistoryCatalog> Bundled = new(() => Load(ReadResource));
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    private readonly Dictionary<string, TechHistoryLanguage> _languages;
    private readonly Dictionary<string, TechHistorySystem> _systems;
    private readonly Dictionary<string, TechHistoryEngineVersion> _engineVersions;
    private readonly Dictionary<int, TechHistorySnapshot> _snapshots;
    private readonly Dictionary<(string, string, string), TechHistoryLanguageSystemEdge> _languageSystems;
    private readonly Dictionary<(string, string, string), TechHistoryEngineSystemEdge> _engineSystems;
    private readonly Dictionary<(string, string), TechHistoryEngineLanguageEdge> _engineLanguages;
    private readonly Dictionary<(string, string, string, string), TechHistoryCombination> _combinations;

    public static TechHistoryCatalog Current => Bundled.Value;
    public IReadOnlyList<TechHistoryLanguage> Languages { get; }
    public IReadOnlyList<TechHistorySystem> Systems { get; }
    public IReadOnlyList<TechHistoryEngineVersion> EngineVersions { get; }
    public IReadOnlyList<TechHistorySnapshot> Snapshots { get; }
    public TechHistoryAssemblerEffort NewTargetAssembler { get; }
    public IReadOnlyList<TechHistoryLanguageSystemEdge> LanguageSystemEdges { get; }
    public IReadOnlyList<TechHistoryEngineSystemEdge> EngineSystemEdges { get; }
    public IReadOnlyList<TechHistoryEngineLanguageEdge> EngineLanguageEdges { get; }
    public IReadOnlyList<TechHistoryCombination> Combinations { get; }

    private TechHistoryCatalog(LanguageTable languages, SystemTable systems, MatrixTable matrix, SnapshotTable snapshots)
    {
        Languages = Array.AsReadOnly(languages.Languages);
        Systems = Array.AsReadOnly(systems.Systems);
        EngineVersions = Array.AsReadOnly(matrix.EngineVersions);
        NewTargetAssembler = languages.NewTargetAssembler;
        Snapshots = Array.AsReadOnly(snapshots.Snapshots.Select(row => new TechHistorySnapshot(
            row.Year, Array.AsReadOnly(row.LanguageIds), Array.AsReadOnly(row.SystemIds))).ToArray());
        LanguageSystemEdges = Array.AsReadOnly(matrix.LanguageSystems);
        EngineSystemEdges = Array.AsReadOnly(matrix.EngineSystems);
        EngineLanguageEdges = Array.AsReadOnly(matrix.EngineLanguages);
        Combinations = Array.AsReadOnly(matrix.Combinations);

        _languages = Languages.ToDictionary(row => row.Id, StringComparer.Ordinal);
        _systems = Systems.ToDictionary(row => row.Id, StringComparer.Ordinal);
        _engineVersions = EngineVersions.ToDictionary(row => row.Id, StringComparer.Ordinal);
        _snapshots = Snapshots.ToDictionary(row => row.Year);
        _languageSystems = LanguageSystemEdges.ToDictionary(row => (row.LanguageId, row.SystemId, Profile(row.TargetProfile)));
        _engineSystems = EngineSystemEdges.ToDictionary(row => (row.EngineVersionId, row.SystemId, Profile(row.TargetProfile)));
        _engineLanguages = EngineLanguageEdges.ToDictionary(row => (row.EngineVersionId, row.LanguageId));
        _combinations = Combinations.ToDictionary(row => (row.LanguageId, row.EngineVersionId, row.SystemId, Profile(row.TargetProfile)));
        ValidateReferences();
    }

    /// <summary>Takes a UTF-8 JSON reader for the four resource paths, allowing tests without a Godot scene.</summary>
    public static TechHistoryCatalog Load(Func<string, string> readText)
    {
        ArgumentNullException.ThrowIfNull(readText);
        return new TechHistoryCatalog(Read<LanguageTable>(readText, "languages"), Read<SystemTable>(readText, "systems"),
            Read<MatrixTable>(readText, "matrix"), Read<SnapshotTable>(readText, "snapshots"));
    }

    public IReadOnlyList<TechHistoryLanguage> LanguagesByYear(int year) =>
        Array.AsReadOnly(Languages.Where(row => row.FirstYear <= year).ToArray());

    public IReadOnlyList<TechHistorySystem> SystemsByYear(int year) =>
        Array.AsReadOnly(Systems.Where(row => row.FirstYear <= year).ToArray());

    public IReadOnlyList<TechHistoryEngineVersion> EngineVersionsByYear(int year) =>
        Array.AsReadOnly(EngineVersions.Where(row => row.FirstYear <= year).ToArray());

    public TechHistoryLanguage? FindLanguage(string id) => _languages.GetValueOrDefault(id);
    public TechHistorySystem? FindSystem(string id) => _systems.GetValueOrDefault(id);
    public TechHistoryEngineVersion? FindEngineVersion(string id) => _engineVersions.GetValueOrDefault(id);
    public TechHistorySnapshot? FindSnapshot(int year) => _snapshots.GetValueOrDefault(year);

    public TechSupportStatus QueryLanguageSystem(string languageId, string systemId, int year, string? targetProfile = null)
    {
        if (!IsLanguageInYear(languageId, year) || !IsSystemInYear(systemId, year))
            return TechSupportStatus.Unsupported;
        return QueryRuntimeLanguageSystem(languageId, systemId, targetProfile, year);
    }

    public TechSupportStatus QueryEngineSystem(string engineVersionId, string systemId, int year, string? targetProfile = null)
    {
        if (!IsEngineInYear(engineVersionId, year) || !IsSystemInYear(systemId, year))
            return TechSupportStatus.Unsupported;
        return QueryRuntimeEngineSystem(engineVersionId, systemId, targetProfile, year);
    }

    public TechSupportStatus QueryEngineLanguage(string engineVersionId, string languageId, int year)
    {
        if (!IsEngineInYear(engineVersionId, year) || !IsLanguageInYear(languageId, year))
            return TechSupportStatus.Unsupported;
        return QueryRuntimeEngineLanguage(engineVersionId, languageId, year);
    }

    // Runtime queries use compatibility evidence only. Historical first-seen dates cannot
    // override a technology's actual publication, deployments or SDK rights in this career.
    public TechSupportStatus QueryRuntimeLanguageSystem(string languageId, string systemId, string? targetProfile = null) =>
        QueryRuntimeLanguageSystem(languageId, systemId, targetProfile, null);

    internal TechHistoryLanguageSystemEdge? FindLanguageSystemEdge(string languageId, string systemId, string? targetProfile) =>
        _languageSystems.GetValueOrDefault((languageId, systemId, Profile(targetProfile)));

    private TechSupportStatus QueryRuntimeLanguageSystem(string languageId, string systemId, string? targetProfile, int? year) =>
        FindLanguageSystemEdge(languageId, systemId, targetProfile) is { } edge &&
        (!year.HasValue || edge.EarliestYear <= year.Value) ? edge.Status : TechSupportStatus.Unsupported;

    public TechSupportStatus QueryRuntimeEngineSystem(string engineVersionId, string systemId, string? targetProfile = null) =>
        QueryRuntimeEngineSystem(engineVersionId, systemId, targetProfile, null);

    internal TechHistoryEngineSystemEdge? FindEngineSystemEdge(string engineVersionId, string systemId, string? targetProfile) =>
        _engineSystems.GetValueOrDefault((engineVersionId, systemId, Profile(targetProfile)));

    internal TechHistoryCombination? FindCombination(string languageId, string engineVersionId, string systemId, string? targetProfile) =>
        _combinations.GetValueOrDefault((languageId, engineVersionId, systemId, Profile(targetProfile)));

    private TechSupportStatus QueryRuntimeEngineSystem(string engineVersionId, string systemId, string? targetProfile, int? year) =>
        FindEngineSystemEdge(engineVersionId, systemId, targetProfile) is { } edge &&
        (!year.HasValue || edge.EarliestYear <= year.Value) ? edge.Status : TechSupportStatus.Unsupported;

    public TechSupportStatus QueryRuntimeEngineLanguage(string engineVersionId, string languageId) =>
        QueryRuntimeEngineLanguage(engineVersionId, languageId, null);

    private TechSupportStatus QueryRuntimeEngineLanguage(string engineVersionId, string languageId, int? year) =>
        _engineLanguages.GetValueOrDefault((engineVersionId, languageId)) is { } edge &&
        (!year.HasValue || edge.EarliestYear <= year.Value) ? edge.Status : TechSupportStatus.Unsupported;

    public TechSupportStatus QueryRuntimeSupport(string languageId, string? engineVersionId, string systemId,
        string? targetProfile = null) => QuerySupportCore(languageId, engineVersionId, systemId, null, targetProfile);

    /// <summary>Historical reference query. Null or empty engine ID denotes the no-engine route.</summary>
    public TechSupportStatus QuerySupport(string languageId, string? engineVersionId, string systemId,
        int year, string? targetProfile = null) => QuerySupportCore(languageId, engineVersionId, systemId, year, targetProfile);

    private TechSupportStatus QuerySupportCore(string languageId, string? engineVersionId, string systemId,
        int? year, string? targetProfile)
    {
        var languageStatus = year is int historicalYear ? QueryLanguageSystem(languageId, systemId, historicalYear, targetProfile)
            : QueryRuntimeLanguageSystem(languageId, systemId, targetProfile);
        if (string.IsNullOrEmpty(engineVersionId))
            return languageStatus;

        var binding = year is int bindingYear ? QueryEngineLanguage(engineVersionId, languageId, bindingYear)
            : QueryRuntimeEngineLanguage(engineVersionId, languageId);
        var export = year is int exportYear ? QueryEngineSystem(engineVersionId, systemId, exportYear, targetProfile)
            : QueryRuntimeEngineSystem(engineVersionId, systemId, targetProfile);
        var combination = FindCombination(languageId, engineVersionId, systemId, targetProfile);
        if (combination is null || year is int combinationYear && combination.EarliestYear > combinationYear)
            return TechSupportStatus.Unsupported;

        // A specific version can provide the runtime when no standalone target exists (lang-os §3.2.4).
        if (combination.ProvidesLanguageRuntime)
            languageStatus = combination.Status;

        if (binding == TechSupportStatus.Unsupported || export == TechSupportStatus.Unsupported ||
            languageStatus == TechSupportStatus.Unsupported || combination.Status == TechSupportStatus.Unsupported)
            return TechSupportStatus.Unsupported;

        return binding == TechSupportStatus.Unverified || export == TechSupportStatus.Unverified ||
            languageStatus == TechSupportStatus.Unverified || combination.Status == TechSupportStatus.Unverified
            ? TechSupportStatus.Unverified : TechSupportStatus.Supported;
    }

    private bool IsLanguageInYear(string id, int year) => FindLanguage(id) is { } row && row.FirstYear <= year;
    private bool IsSystemInYear(string id, int year) => FindSystem(id) is { } row && row.FirstYear <= year;
    private bool IsEngineInYear(string id, int year) => FindEngineVersion(id) is { } row && row.FirstYear <= year;
    private static string Profile(string? value) => value ?? NativeProfile;

    private void ValidateReferences()
    {
        foreach (var edge in LanguageSystemEdges)
            Require(_languages.ContainsKey(edge.LanguageId) && _systems.ContainsKey(edge.SystemId),
                $"language/system {edge.LanguageId}/{edge.SystemId}");
        foreach (var edge in EngineSystemEdges)
            Require(_engineVersions.ContainsKey(edge.EngineVersionId) && _systems.ContainsKey(edge.SystemId),
                $"engine/system {edge.EngineVersionId}/{edge.SystemId}");
        foreach (var edge in EngineLanguageEdges)
            Require(_engineVersions.ContainsKey(edge.EngineVersionId) && _languages.ContainsKey(edge.LanguageId),
                $"engine/language {edge.EngineVersionId}/{edge.LanguageId}");
        foreach (var row in Combinations)
            Require(_engineLanguages.ContainsKey((row.EngineVersionId, row.LanguageId)) &&
                _engineSystems.ContainsKey((row.EngineVersionId, row.SystemId, Profile(row.TargetProfile))),
                $"combination {row.LanguageId}/{row.EngineVersionId}/{row.SystemId}");
        foreach (var row in Snapshots)
            Require(row.LanguageIds.All(id => IsLanguageInYear(id, row.Year)) && row.SystemIds.All(id => IsSystemInYear(id, row.Year)),
                $"snapshot {row.Year}");
    }

    private static void Require(bool condition, string row)
    {
        if (!condition)
            throw new InvalidDataException($"Invalid historical technology reference: {row}.");
    }

    private static T Read<T>(Func<string, string> readText, string table) where T : class
    {
        string path = ResourcePrefix + table + ".json";
        try
        {
            return JsonSerializer.Deserialize<T>(readText(path), JsonOptions)
                ?? throw new InvalidDataException($"Missing historical technology table: {path}");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"Invalid historical technology table: {path}", error);
        }
    }

    private static string ReadResource(string path)
    {
        using var file = GodotFile.Open(path, GodotFile.ModeFlags.Read);
        if (file is null)
            throw new IOException($"Cannot open {path}: {GodotFile.GetOpenError()}");
        return file.GetAsText();
    }

    private sealed record LanguageTable(TechHistoryAssemblerEffort NewTargetAssembler, TechHistoryLanguage[] Languages);
    private sealed record SystemTable(TechHistorySystem[] Systems);
    private sealed record MatrixTable(TechHistoryEngineVersion[] EngineVersions, TechHistoryLanguageSystemEdge[] LanguageSystems,
        TechHistoryEngineSystemEdge[] EngineSystems, TechHistoryEngineLanguageEdge[] EngineLanguages, TechHistoryCombination[] Combinations);
    private sealed record SnapshotTable(SnapshotRow[] Snapshots);
    private sealed record SnapshotRow(int Year, string[] LanguageIds, string[] SystemIds);
}
