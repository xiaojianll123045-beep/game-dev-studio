using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

internal sealed record WorldTechDefinition(string Id, string Domain, IReadOnlyList<string> Prerequisites,
    int? HistoricalYear, int? HistoricalMonth, string Source, string BenchmarkNote, string LocKey)
{
    internal bool DefaultStartChoice { get; init; }
}

internal sealed class WorldTechCatalog
{
    internal const string GameChoicesDomain = "game_genres_and_themes";
    private const string ResourcePath = "res://scripts/world_tech/catalog.json";
    private static readonly Lazy<WorldTechCatalog> DefaultCatalog = new(() => Read(Godot.FileAccess.GetFileAsString(ResourcePath), includeOffice:true));
    private static readonly HashSet<string> Domains = new(StringComparer.Ordinal)
    {
        "processor_architecture", "process_technology", "semiconductor_manufacturing_equipment",
        "packaging_and_integration", "memory_and_storage", "display_and_graphics", "audio",
        "wired_networking", "wireless_networking", "battery_and_power", "cooling", "input_devices",
        "compilers_and_development_tools", "operating_systems", "artificial_intelligence",
        "software_engineering_methods", "security", "cloud_and_virtualization", "building_transport", GameChoicesDomain
    };

    private sealed record CatalogRow(string Id, string Domain, string[] Prerequisites,
        int? HistoricalYear = null, int? HistoricalMonth = null, string Source = null,
        string BenchmarkNote = null, string LocKey = null, bool DefaultStartChoice = false);

    private readonly Dictionary<string, WorldTechDefinition> _definitions;

    private WorldTechCatalog(Dictionary<string, WorldTechDefinition> definitions) => _definitions = definitions;

    internal static WorldTechCatalog BuiltIn => DefaultCatalog.Value;
    internal IEnumerable<WorldTechDefinition> Definitions => _definitions.Values;
    internal WorldTechDefinition Find(string id) => id == null ? null : _definitions.GetValueOrDefault(id);

    internal static bool IsDefaultStartChoice(string id) => BuiltIn.Find(id)?.DefaultStartChoice == true;

    internal static string LanguageTechnologyId(string id) => id == null ? null : "language." + id.ToUpperInvariant();

    internal static IReadOnlyList<string> PrerequisitesFor(string id)
    {
        if (id == null) return null;
        if (BuiltIn.Find(id) is { } definition) return definition.Prerequisites;
        if (id.StartsWith("CUSTOM_LANG_", StringComparison.Ordinal) &&
            Guid.TryParseExact(id.AsSpan("CUSTOM_LANG_".Length), "N", out _)) return Array.Empty<string>();
        if (id.StartsWith("language.CUSTOM_LANG_", StringComparison.Ordinal) &&
            Guid.TryParseExact(id.AsSpan("language.CUSTOM_LANG_".Length), "N", out _)) return ["compiler"];
        return TechTreeData.ModPrerequisites(id);
    }

    internal static WorldTechCatalog Read(string json,bool includeOffice=false)
    {
        var rows = JsonSerializer.Deserialize<CatalogRow[]>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if (rows == null || rows.Length == 0) throw new InvalidDataException("Missing world technology catalog");

        if (includeOffice) rows=rows.Concat(OfficeComputerCatalog.Data.Entries.Select(e=>new CatalogRow(e.Tech,
            e is ComputerModel ? "processor_architecture" : e is ComputerPart { Group:"storage" or "ram" or "backup" } ? "memory_and_storage" :
            e is ComputerPart { Group:"audio" or "interface" } ? "audio" : e is ComputerPart { Group:"net" or "modem" } ? "wired_networking" :
            e is ComputerPart { Group:"monitor" or "video" } ? "display_and_graphics" : "input_devices",
            e.Requires.Select(id=>"computer."+id).ToArray(),e.Year,e.Month,string.Join(" ",e.Source),null,"tech."+e.Tech)))
            .Concat(TechHistoryCatalog.Current.Languages.Select(language => new CatalogRow(LanguageTechnologyId(language.Id),
                "compilers_and_development_tools", language.PersonYears.HasValue ? ["compiler"] : [], language.HistoricalYear,
                Source: "data/tech_history_languages.json", BenchmarkNote: "Historical reference; runtime quality comes from the completed project.",
                LocKey: language.NameKey))).ToArray();
        if (includeOffice)
            rows = rows.Concat(AppliedResearchCatalog.Definitions.Select(node => new CatalogRow(
                node.Id, node.Domain, node.Prerequisites.ToArray(), LocKey: "tech." + node.Id))).ToArray();
        var definitions = new Dictionary<string, WorldTechDefinition>(rows.Length, StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row == null || string.IsNullOrWhiteSpace(row.Id) || !Domains.Contains(row.Domain) ||
                row.Prerequisites == null || row.Prerequisites.Any(string.IsNullOrWhiteSpace) ||
                row.Prerequisites.Distinct(StringComparer.Ordinal).Count() != row.Prerequisites.Length ||
                row.DefaultStartChoice && row.Domain != GameChoicesDomain ||
                row.HistoricalYear is < 1 or > 9999 || row.HistoricalMonth is < 1 or > 12 ||
                row.HistoricalMonth.HasValue && !row.HistoricalYear.HasValue ||
                row.HistoricalYear.HasValue && string.IsNullOrWhiteSpace(row.Source))
                throw new InvalidDataException($"Invalid world technology catalog entry: {row?.Id}");

            var entry = new WorldTechDefinition(row.Id, row.Domain, Array.AsReadOnly(row.Prerequisites),
                row.HistoricalYear, row.HistoricalMonth, row.Source, row.BenchmarkNote, row.LocKey)
            {
                DefaultStartChoice = row.DefaultStartChoice
            };
            if (!definitions.TryAdd(entry.Id, entry))
                throw new InvalidDataException($"Duplicate world technology: {entry.Id}");
        }

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in definitions.Keys) ValidatePrerequisites(id);
        return new WorldTechCatalog(definitions);

        void ValidatePrerequisites(string id)
        {
            if (visited.Contains(id)) return;
            if (!definitions.TryGetValue(id, out var definition))
                throw new InvalidDataException($"Missing world technology prerequisite: {id}");
            if (!visiting.Add(id))
                throw new InvalidDataException($"Circular world technology prerequisite: {id}");
            foreach (var prerequisite in definition.Prerequisites) ValidatePrerequisites(prerequisite);
            visiting.Remove(id);
            visited.Add(id);
        }
    }
}
