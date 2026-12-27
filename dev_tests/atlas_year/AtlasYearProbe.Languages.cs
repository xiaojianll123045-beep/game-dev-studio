using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;

public partial class AtlasYearProbe
{
    private const string AnnualV4 = "annual-world/4";
    private const string AnnualV3 = "annual-world/3";

    private async Task CheckFreeLanguages(int year, ulong seed)
    {
        Require(year is 1980 or 2010, "expected the 1980 or 2010 language sample cutoff");
        var candidate = Generate(year, seed, rulesVersion: AnnualV4);
        var snapshot = candidate.Snapshot;
        var languages = snapshot.Languages;
        var stats = snapshot.LanguageStats;
        Require(languages != null && stats != null, "V4 includes the opening language cohort and aggregate history");
        var (minCreated, maxCreated, minSurvivors, maxSurvivors) = year == 2010 ? (350, 900, 30, 55) : (80, 220, 10, 22);
        GD.Print($"ATLAS_LANG FREE year={year} seed={seed} created={stats.TotalCreated} retired={stats.RetiredCount} " +
            $"experimental={stats.ExperimentalCount} survivors={languages.Length} snapshot={candidate.SnapshotHash}");
        Require(stats.TotalCreated >= minCreated && stats.TotalCreated <= maxCreated &&
            languages.Length >= minSurvivors && languages.Length <= maxSurvivors, "opening language counts are in the expected ranges");
        Require(stats.TotalCreated == stats.RetiredCount + stats.ExperimentalCount + languages.Length &&
            stats.RetiredCount > languages.Length && stats.ExperimentalCount >= 0, "detailed opening rows exclude retired and incubating languages");
        var orientations = Enum.GetValues<LanguageOrientation>();
        Require(stats.ByOrientationCreated.Values.Sum() == stats.TotalCreated, "orientation totals reconcile to creations");
        foreach (var orientation in orientations)
        {
            int survivors = languages.Count(language => language.Primary == orientation);
            int created = stats.ByOrientationCreated.GetValueOrDefault(orientation);
            Require(created >= survivors, $"orientation {orientation} has valid counts");
            GD.Print($"ATLAS_LANG ORIENTATION year={year} seed={seed} orientation={orientation} created={created} survivors={survivors}");
        }
        Require(orientations.Where(orientation => year != 1980 || orientation != LanguageOrientation.MemorySafe)
            .All(orientation => languages.Any(language => language.Primary == orientation)),
            "each language orientation available by the cutoff has a surviving publication");
        Require(languages.Select(language => language.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == languages.Length &&
            languages.Select(language => language.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == languages.Length &&
            languages.All(language => language.FoundedYear < year && !FictionalLanguageNames.IsCatalogName(language.Id) &&
                !FictionalLanguageNames.IsCatalogName(language.Name)), "opening rows are dated, unique and fictional");
        var historicalReceipts = TechHistoryCatalog.Current.Languages.Where(language => language.Id != "ASM")
            .Select(language => WorldTechCatalog.LanguageTechnologyId(language.Id)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Require(snapshot.Technologies.All(technology => !historicalReceipts.Contains(technology.TechId)),
            "free simulation issues no historical catalog language receipts");
        using (var annualRows = JsonDocument.Parse(JsonSerializer.SerializeToUtf8Bytes(candidate.Years)))
            Require(annualRows.RootElement.EnumerateArray().All(row => !row.TryGetProperty("Languages", out _)),
                "closed annual history does not retain detailed language records");

        var (game, _, _) = await BootCareer(year, seed, 1, candidate, injectOpening: true);
        Require(game.OpeningLanguageStats?.TotalCreated == stats.TotalCreated, "live stats match the frozen opening aggregate");
        var ids = languages.Select(language => language.Id).Append("ASM").ToHashSet(StringComparer.OrdinalIgnoreCase);
        Require(ids.SetEquals(game.TechAvailability.AvailableLanguageIds), "opening availability contains exactly survivors and ASM");
        Require(game.GetLanguageDesign("ASM") == null, "ASM remains a baseline without a design project");
        var platforms = game.AnnualPlatforms().ToArray();
        var routes = languages.SelectMany(language => platforms.Select(platform => game.AnnualLanguageRoute(language.Id, platform.Id)))
            .Where(route => route != null).ToArray();
        var route = routes.FirstOrDefault();
        Require(route != null, "at least one fictional language has a platform route");
        GD.Print($"ATLAS_LANG ROUTE year={year} seed={seed} language={route.LanguageId} system={route.SystemId} compiler={route.CompilerEvidenceId}");
        int routed = routes.Select(route => route.LanguageId).Distinct(StringComparer.Ordinal).Count();
        int deployed = languages.Count(language => game.TechAvailability.IsLanguageDeployedBy(TechAvailabilityState.PlayerCompanyId, language.Id));
        int customProducts = snapshot.Products.Count(product => product.DevelopmentLanguageId?.StartsWith("CUSTOM_LANG_", StringComparison.Ordinal) == true);
        int engineProducts = snapshot.Products.Count(product => product.DevelopmentEngineVersionId != null);
        string licenseMix = string.Join(",", Enum.GetValues<FixF11License>().Select(license => $"{license}:{languages.Count(language => language.License == license)}"));
        GD.Print($"ATLAS_LANG USE year={year} seed={seed} routed={routed} playerDeployed={deployed} customProducts={customProducts} " +
            $"engineProducts={engineProducts} licenses={licenseMix}");
        var rows = languages.Select(language => ReadLanguage(game, language.Id)).ToArray();
        foreach (var (language, row) in languages.Zip(rows))
        {
            Require(row.Name == language.Name && row.FoundedYear == language.FoundedYear && row.Primary == language.Primary &&
                row.Secondary == language.Secondary && row.Quality == language.Quality, $"{row.Id} retains its annual design");
            Require(row.Ecosystem.Versions.Count == language.Versions.Length, $"{row.Id} retains its annual versions");
        }
        PrintLanguageRows("free", year, seed, rows.OrderByDescending(row => row.Ecosystem.AdoptingCompanies)
            .ThenBy(row => row.Id, StringComparer.Ordinal).Take(15));
        CheckLanguageScoreSpread(rows, $"free/{year}/{seed}");
        if (year == 1980)
            await CheckLanguageSave(game, "free-v4", rows, expectedSnapshot: candidate.SnapshotHash);
    }

    private async Task CheckHistoricalLanguages()
    {
        const int year = 2010;
        var (game, _, _) = await BootCareer(year, Seed, 1, null, historical: true);
        string[] majorIds = ["FORTRAN", "COBOL", "BASIC", "PASCAL", "C", "CPP", "OBJC", "PYTHON", "LUA", "JS", "JAVA", "CS"];
        var catalogIds = TechHistoryCatalog.Current.Languages.Where(language => language.Id == "ASM" ||
            HistoricalOpening.Contains(year, language.HistoricalYear ?? language.FirstYear)).Select(language => language.Id);
        Require(catalogIds.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(game.TechAvailability.AvailableLanguageIds) &&
            game.OpeningLanguageStats == null, "historical opening has the dated real-language catalog and no simulated stats");
        Require(game.GetLanguageDesign("ASM") == null, "ASM remains a baseline without a design project");
        var rows = majorIds.Select(id => ReadLanguage(game, id)).ToArray();
        PrintLanguageRows("historical", year, Seed, rows);
        CheckLanguageScoreSpread(rows, "historical/2010");
        await CheckLanguageSave(game, "historical", rows);
    }

    private async Task CheckLegacyLanguages()
    {
        const int year = 1980;
        var candidate = Generate(year, Seed, rulesVersion: AnnualV3);
        Require(candidate.Snapshot.Languages == null && candidate.Snapshot.LanguageStats == null,
            "V3 retains the pre-fictional snapshot shape");
        var (game, _, _) = await BootCareer(year, Seed, 1, candidate, injectOpening: true);
        const string slot = "user://atlas-language-v3.json";
        const string resaved = "user://atlas-language-v3-resaved.json";
        var ids = game.TechAvailability.AvailableLanguageIds.Order(StringComparer.Ordinal).ToArray();
        Require(ids.Contains("ASM") && game.OpeningLanguageStats == null, "V3 boots with legacy language availability");
        Require(game.ApplySaveSlot(slot, true) && game.ApplySaveSlot(slot, false), "production save and load of a V3 career");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        CheckIdentity(game, candidate);
        Require(game.OpeningLanguageStats == null && game.TechAvailability.AvailableLanguageIds.Order(StringComparer.Ordinal).SequenceEqual(ids),
            "legacy free opening retains availability and keeps V4-only stats absent");
        Require(game.ApplySaveSlot(resaved, true), "production resave of a V3 career");
        using var doc = SaveFileIO.Read(resaved);
        var history = doc.RootElement.GetProperty("industryCampaign").GetProperty("AnnualHistory");
        var snapshot = history.GetProperty("Snapshot");
        Require(history.GetProperty("SnapshotHash").GetString() == candidate.SnapshotHash &&
            !snapshot.TryGetProperty(nameof(WorldAnnualSnapshot.Languages), out _) &&
            !snapshot.TryGetProperty(nameof(WorldAnnualSnapshot.LanguageStats), out _), "legacy serialized snapshot and hash survive resave");
        GD.Print($"ATLAS_LANG SAVE fixture=annual-v3 rules={candidate.RulesVersion} snapshot={candidate.SnapshotHash} languages={ids.Length} readWrite=true");
    }

    private async Task CheckLanguageSave(GameManager game, string fixture, LanguageProbeRow[] expected, string expectedSnapshot = null)
    {
        string slot = $"user://atlas-language-{fixture}.json";
        string stripped = $"user://atlas-language-{fixture}-stripped.json";
        string resaved = $"user://atlas-language-{fixture}-resaved.json";
        Require(game.ApplySaveSlot(slot, true), $"{fixture} physical opening save");
        Require(game.ApplySaveSlot(slot, false), $"{fixture} current opening reload");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        CheckRows("current reload");

        // Older archives lacked the seeded opening portfolio and commerce records.
        using (var doc = SaveFileIO.Read(slot))
        {
            var root = JsonNode.Parse(doc.RootElement.GetRawText()).AsObject();
            Require(root.Remove("languageResearch"), $"{fixture} current save has a language portfolio");
            root[TechAvailabilitySave.Key].AsObject().Remove(nameof(TechAvailabilitySave.LanguageCommerce));
            SaveFileIO.WriteAtomic(stripped, root.ToJsonString());
        }
        Require(game.ApplySaveSlot(stripped, false), $"{fixture} reload without portfolio or commerce");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (expectedSnapshot == null)
        {
            CheckLegacyHistoricalRows();
            Require(game.ApplySaveSlot(resaved, true) && game.ApplySaveSlot(resaved, false), "legacy historical opening resaves and reloads");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            CheckLegacyHistoricalRows();
            GD.Print($"ATLAS_LANG SAVE fixture={fixture} checkedLanguages={expected.Length} currentReload=true legacyResave=true legacyDesignsPreservedAbsent=true");
            return;
        }
        CheckRows("opening-state fallback");
        Require(game.ApplySaveSlot(resaved, true) && game.ApplySaveSlot(resaved, false), $"{fixture} resaves initialized opening state");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        CheckRows("fallback resave");
        GD.Print($"ATLAS_LANG SAVE fixture={fixture} checkedLanguages={expected.Length} currentReload=true fallback=true resave=true");

        void CheckLegacyHistoricalRows()
        {
            Require(game.GameMonth == 0 && game.IsHistoricalOpening && game.AnnualHistory == null, "legacy historical opening preserves mode and date");
            Require(expected.All(row => game.TechAvailability.IsLanguageAvailable(row.Id) && game.GetLanguageDesign(row.Id) == null),
                "legacy historical opening keeps the original catalog and absent design records");
        }

        void CheckRows(string stage)
        {
            Require(game.GameMonth == 0 && game.AnnualHistory?.SnapshotHash == expectedSnapshot &&
                game.IsHistoricalOpening == (expectedSnapshot == null), $"{fixture} {stage} preserves the opening mode and identity");
            foreach (var row in expected)
                Require(JsonSerializer.Serialize(ReadLanguage(game, row.Id)) == JsonSerializer.Serialize(row),
                    $"{fixture} {stage} preserves design, benchmark and ecosystem for {row.Id}");
        }
    }

    private sealed record LanguageProbeRow(string Id, string Name, int FoundedYear, LanguageOrientation Primary,
        LanguageOrientation? Secondary, decimal Runtime, LanguageResearchQuality Quality, LanguageEcosystemSnapshot Ecosystem);

    private static LanguageProbeRow ReadLanguage(GameManager game, string id)
    {
        var project = game.GetLanguageDesign(id);
        var plan = project?.Plan;
        var score = game.LanguageRuntimeBenchmark(id);
        Require(game.TechAvailability.IsLanguageAvailable(id) && plan?.Quality != null && score is > 0m,
            $"{id} has an available design, four quality axes and a runtime benchmark");
        var quality = plan.Quality;
        Require(new[] { quality.Performance, quality.EaseOfUse, quality.Reliability, quality.Tooling }.All(axis => axis > 0m && axis <= 100m),
            $"{id} has valid design quality");
        var ecosystem = game.GetLanguageEcosystem(id);
        Require(ecosystem.Versions.Count > 0, $"{id} has a published version");
        return new(id, plan.Name, project.CompletedYear, plan.Primary, plan.Secondary, score.Value, quality, ecosystem);
    }

    private static void CheckLanguageScoreSpread(LanguageProbeRow[] rows, string sample)
    {
        int runtime = rows.Select(row => row.Runtime).Distinct().Count();
        int design = rows.Select(row => row.Quality).Distinct().Count();
        int ecosystem = rows.Select(row => (row.Ecosystem.Compiler, row.Ecosystem.StandardLibrary, row.Ecosystem.ThirdPartyLibraries,
            row.Ecosystem.DeveloperTools, row.Ecosystem.Documentation, row.Ecosystem.Community)).Distinct().Count();
        Require(runtime > 1 && design > 1 && ecosystem > 1, $"{sample} differentiates runtime, design and ecosystem scores");
        GD.Print($"ATLAS_LANG SPREAD sample={sample} runtime={runtime} design={design} ecosystem={ecosystem}");
    }

    private static void PrintLanguageRows(string mode, int year, ulong seed, IEnumerable<LanguageProbeRow> rows)
    {
        foreach (var row in rows)
        {
            var q = row.Quality;
            var e = row.Ecosystem;
            GD.Print($"ATLAS_LANG SAMPLE mode={mode} year={year} seed={seed} " + JsonSerializer.Serialize(new
            {
                row.Id, row.Name, row.FoundedYear, Primary = row.Primary.ToString(), Secondary = row.Secondary?.ToString(), row.Runtime,
                Quality = q, Ecosystem = new { e.Compiler, e.StandardLibrary, e.ThirdPartyLibraries, e.DeveloperTools, e.Documentation, e.Community },
                Version = $"{e.Major}.{e.Minor}", VersionCount = e.Versions.Count, Adopters = e.AdoptingCompanies
            }));
        }
    }

    private static void CheckLanguageNames()
    {
        const string key = "atlas-test";
        const int year = 1980;
        const LanguageOrientation orientation = LanguageOrientation.Teaching;
        var original = new HashSet<string>(StringComparer.Ordinal);
        string first = FictionalLanguageNames.Create(Seed, key, year, orientation, original);
        Require(original.SetEquals([first]) && first == FictionalLanguageNames.Create(Seed, key, year, orientation,
            new HashSet<string>(StringComparer.Ordinal)), "a fictional name is deterministic and reserved");
        var used = new HashSet<string>(StringComparer.Ordinal) { first.ToUpperInvariant() };
        string next = FictionalLanguageNames.Create(Seed, key, year, orientation, used);
        Require(!StringComparer.OrdinalIgnoreCase.Equals(first, next) && used.SetEquals([first.ToUpperInvariant(), next]),
            "case-insensitive collisions are avoided even with an ordinal reservation set");
        Require(new[] { " Assembly ", "C++", "objective-c", "JavaScript", "C#" }.All(FictionalLanguageNames.IsCatalogName) &&
            !FictionalLanguageNames.IsCatalogName(first) && !FictionalLanguageNames.IsCatalogName(next), "catalog aliases are reserved");
        GD.Print($"ATLAS_LANG NAMING first={first} collisionFallback={next}");
    }
}
