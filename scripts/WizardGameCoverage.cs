using System;
using System.Collections.Generic;
using System.Linq;

// One world/engine view and one market snapshot per operation. Failed routes are
// cached too, so the visible candidate and its eventual assignment agree on eligibility.
internal sealed class WizardGameCoverage
{
    private readonly Func<string, string, WizardTechnology.Option> read;
    private readonly Func<string, double> units;
    private readonly Dictionary<(string Language, string Target), WizardTechnology.Option> rows = new();

    internal WizardGameCoverage(GameManager game, WizardTechnology technology, string engineId)
    {
        read = technology.BuildSystemReader(engineId);
        units = game != null ? game.CreateTechMarketSystemUnitsReader() : _ => 0;
    }

    internal WizardTechnology.Option Row(string language, string target)
    {
        var key = (language, target);
        if (!rows.TryGetValue(key, out var row)) rows.Add(key, row = read(language, target));
        return row;
    }

    internal double Units(string target) => units(target);

    internal Dictionary<string, string> Assign(string primary, IEnumerable<string> reserves, IEnumerable<string> systems) =>
        TechCoverage.Assign(primary, reserves, systems, (language, target) => Row(language, target) is { Enabled: true } row &&
            string.Equals(row.Id, target, StringComparison.Ordinal), units);

    internal static Dictionary<string, string> Assign(GameManager game, string primaryLanguageId,
        IEnumerable<string> reserves, string engineId, IEnumerable<string> systems,
        IReadOnlyDictionary<string, string[]> selections = null, IReadOnlyDictionary<string, int> majors = null,
        bool engineLicensed = true)
    {
        var technology = new WizardTechnology(game);
        var coverage = new WizardGameCoverage(game, technology, engineId);
        if (selections == null) return coverage.Assign(primaryLanguageId, reserves, systems);
        var reader = technology.BuildIsaRouteReader(engineId, technicalOnly: false);
        return TechCoverage.Assign(primaryLanguageId, reserves, systems, (language, system) =>
        {
            if (!engineLicensed && language != "ASM") return false;
            if (!selections.TryGetValue(system, out var isas) || isas is not { Length: > 0 }) return false;
            int? major = majors != null && majors.TryGetValue(system, out int value) ? value : null;
            var eligible = reader(language, system, major).Isas;
            return isas.All(isa => eligible.Contains(isa, StringComparer.Ordinal));
        }, coverage.Units);
    }
}
