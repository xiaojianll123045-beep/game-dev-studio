public sealed partial class TechAvailabilityState
{
    private static bool IsLanguageInOpening(TechHistoryLanguage language, int year) =>
        language.Id == AssemblyLanguageId && language.FirstYear <= year ||
        HistoricalOpening.Contains(year, language.HistoricalYear ?? language.FirstYear);

    private static bool IsSystemInOpening(TechHistorySystem system, int year) =>
        HistoricalOpening.Contains(year, system.HistoricalYear ?? system.FirstYear, system.RecordedFirstMonth);

    private static bool IsLanguageInOpening(string id, int year) =>
        TechHistoryCatalog.Current.FindLanguage(id.ToUpperInvariant()) is { } language && IsLanguageInOpening(language, year);

    private static bool IsSystemInOpening(string id, int year) =>
        TechHistoryCatalog.Current.FindSystem(id.ToUpperInvariant()) is { } system && IsSystemInOpening(system, year);

    private void AddOpeningEngineVersions(int year)
    {
        foreach (var engine in TechHistoryCatalog.Current.EngineVersions)
            if (HistoricalOpening.Contains(year, engine.FirstYear)) _openingEngineVersions.Add(engine.Id);
    }

    private void AddOpeningCatalog(int year)
    {
        var catalog = TechHistoryCatalog.Current;
        foreach (var language in catalog.Languages)
            if (IsLanguageInOpening(language, year)) _languages.TryAdd(language.Id, new(language.Id, null, Opening: true));
        foreach (var system in catalog.Systems)
            if (IsSystemInOpening(system, year)) _systems.TryAdd(system.Id, new(system.Id, null, Opening: true));
        AddOpeningEngineVersions(year);
    }
}
