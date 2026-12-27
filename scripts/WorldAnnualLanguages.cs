using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

public sealed record WorldAnnualLanguageStats(int TotalCreated, int RetiredCount, int ExperimentalCount,
    Dictionary<LanguageOrientation, int> ByOrientationCreated);

public sealed record WorldAnnualLanguagePromotion(FixF11Promotion Kind, int AgeMonths);

public sealed record WorldAnnualLanguage(string Id, string Name, int FoundedYear, string OriginCompanyId,
    LanguageResearchTier Tier, LanguageOrientation Primary, LanguageOrientation? Secondary, LanguageResearchQuality Quality,
    int OptimizerLevel, int StandardLibraryLevel, int DebuggerLevel, string[] ThirdPartyLibraryCompanyIds,
    string[] AdopterCompanyIds, FixF11License License, LanguageBusinessOptions Options,
    WorldAnnualLanguagePromotion[] Promotions, LanguageEcosystemVersion[] Versions, bool Funded);

internal static partial class WorldAnnualEngine
{
    internal sealed record LanguageTrial(int Serial, int Started, int DecisionYear, LanguageOrientation Primary,
        string Sponsor, decimal Investment, decimal Potential);

    internal sealed record LanguageCheckpoint(WorldAnnualLanguageStats Stats, WorldAnnualLanguage[] Languages, LanguageTrial[] Trials);

    private static LanguageOrientation[] AvailableOrientations(int year) => Enum.GetValues<LanguageOrientation>()
        .Where(direction => year >= LanguageOrientationStart(direction)).ToArray();

    private static int LanguageOrientationStart(LanguageOrientation direction) => direction switch
    {
        LanguageOrientation.Scripting or LanguageOrientation.Functional => 1970,
        LanguageOrientation.ObjectOriented => 1978,
        LanguageOrientation.MemorySafe => 1995,
        _ => FirstYear
    };

    private static int LanguageFit(WorldAnnualLanguage language, WorldAnnualProductKind product)
    {
        int Fit(LanguageOrientation direction) => (product, direction) switch
        {
            (WorldAnnualProductKind.Computer, LanguageOrientation.System or LanguageOrientation.MemorySafe) => 4,
            (WorldAnnualProductKind.Software, LanguageOrientation.Business or LanguageOrientation.ObjectOriented or LanguageOrientation.Functional) => 4,
            (WorldAnnualProductKind.Game, LanguageOrientation.System or LanguageOrientation.ObjectOriented or LanguageOrientation.Scripting) => 4,
            (WorldAnnualProductKind.Software, LanguageOrientation.Scripting or LanguageOrientation.MemorySafe) => 2,
            (WorldAnnualProductKind.Game, LanguageOrientation.MemorySafe) => 2,
            _ => 0
        };
        return Math.Max(Fit(language.Primary), language.Secondary is { } second ? Fit(second) / 2 : 0);
    }

    internal static bool SupportsAnnualNativeEngine(WorldAnnualLanguage language) =>
        language?.Primary is LanguageOrientation.System or LanguageOrientation.ObjectOriented or LanguageOrientation.MemorySafe &&
        language.Quality.Performance >= 65;

    private static bool IsFictionalLanguageId(string id) => id != null && id.StartsWith("CUSTOM_LANG_", StringComparison.Ordinal) &&
        id.Length == 44 && id.AsSpan(12).IndexOfAnyExcept("0123456789ABCDEF") == -1;

    private static Dictionary<string, WorldAnnualLanguage> ValidateLanguages(WorldAnnualSnapshot snapshot, DateOnly cutoff,
        string rules, Dictionary<string, WorldAnnualFirm> firms, Dictionary<(string Tech, string Company), DateOnly> knowledge)
    {
        if (!UsesFictionalLanguages(rules))
        {
            if (snapshot.Languages != null || snapshot.LanguageStats != null) throw Invalid("languages", "unexpected language evolution data");
            return null;
        }
        var languages = Unique(snapshot.Languages, language => language.Id, "languages");
        var stats = snapshot.LanguageStats;
        if (stats?.ByOrientationCreated == null || stats.RetiredCount < 0 || stats.ExperimentalCount < 0 ||
            (long)stats.TotalCreated != (long)stats.RetiredCount + stats.ExperimentalCount + languages.Count ||
            stats.TotalCreated != stats.ByOrientationCreated.Values.Sum(value => (long)value) ||
            stats.ByOrientationCreated.Any(row => !Enum.IsDefined(row.Key) || row.Value <= 0 || LanguageOrientationStart(row.Key) >= cutoff.Year))
            throw Invalid("languages/stats", "unbalanced language totals or invalid orientation");

        foreach (var group in languages.Values.GroupBy(language => language.Primary))
            if (group.Count() > stats.ByOrientationCreated.GetValueOrDefault(group.Key))
                throw Invalid("languages/stats", "more published designs than trials in an orientation");

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var firstCompiler = snapshot.Technologies.Where(row => row.TechId == "compiler")
            .Select(row => row.AcquiredOn).DefaultIfEmpty(DateOnly.MaxValue).Min();
        foreach (var language in languages.Values)
        {
            string tech = WorldTechCatalog.LanguageTechnologyId(language.Id);
            if (!IsFictionalLanguageId(language.Id) || string.IsNullOrWhiteSpace(language.Name) || !names.Add(language.Name) ||
                !Enum.IsDefined(language.Primary) || !Enum.IsDefined(language.Tier) || !Enum.IsDefined(language.License) ||
                language.FoundedYear < LanguageOrientationStart(language.Primary) || language.FoundedYear >= cutoff.Year ||
                language.Secondary is { } other && (!Enum.IsDefined(other) || other == language.Primary ||
                    LanguageOrientationStart(other) > language.FoundedYear) ||
                language.Quality is not { Performance: >= 0 and <= 100, EaseOfUse: >= 0 and <= 100,
                    Reliability: >= 0 and <= 100, Tooling: >= 0 and <= 100 } ||
                language.OriginCompanyId != null && !firms.ContainsKey(language.OriginCompanyId) ||
                !knowledge.TryGetValue((tech, language.OriginCompanyId), out var publication) || publication.Year != language.FoundedYear ||
                firstCompiler > publication ||
                language.OriginCompanyId == null && language.License != FixF11License.Open)
                throw Invalid($"languages/{language.Id}", "invalid design, publisher or release");

            if (language.OptimizerLevel is < 0 or > 2 || language.StandardLibraryLevel is < 0 or > 2 || language.DebuggerLevel is < 0 or > 2 ||
                language.Options == null || language.Options.OpenSourceCompiler && !language.Options.OpenSpecification ||
                language.Options.IntegratedEnvironment && language.DebuggerLevel == 0 || language.Options.ExclusiveSystemId != null ||
                !language.Funded && (language.Options.CommercialCompiler || language.Options.IntegratedEnvironment ||
                    language.Options.EnterpriseSupport || language.Options.RuntimeLicense) ||
                language.Funded && (language.OriginCompanyId == null || !firms[language.OriginCompanyId].Active) ||
                language.Promotions == null || language.Promotions.Any(row => row == null || !Enum.IsDefined(row.Kind) ||
                    row.AgeMonths is < 0 or >= 60) || language.Promotions.Select(row => row.Kind).Distinct().Count() != language.Promotions.Length ||
                language.Versions is not { Length: > 0 } || language.Versions.Where((row, index) =>
                    row == null || row.Major != index + 1 || row.Minor < 0 || row.SupportUntil != null).Any())
                throw Invalid($"languages/{language.Id}/ecosystem", "invalid tools, operations, promotions or versions");

            if (language.AdopterCompanyIds == null || language.ThirdPartyLibraryCompanyIds is not { Length: <= 6 } ||
                language.AdopterCompanyIds.Distinct(StringComparer.Ordinal).Count() != language.AdopterCompanyIds.Length ||
                language.ThirdPartyLibraryCompanyIds.Distinct(StringComparer.Ordinal).Count() != language.ThirdPartyLibraryCompanyIds.Length ||
                language.AdopterCompanyIds.Any(id => id == null || !firms.TryGetValue(id, out var firm) || !firm.Active ||
                    !knowledge.TryGetValue((tech, id), out var adopted) || adopted < publication || adopted >= cutoff) ||
                language.ThirdPartyLibraryCompanyIds.Any(id => id == language.OriginCompanyId || !language.AdopterCompanyIds.Contains(id)))
                throw Invalid($"languages/{language.Id}/adopters", "missing active development or library contributor evidence");
        }

        const string prefix = "language.";
        foreach (var receipt in snapshot.Technologies)
        {
            if (receipt.TechId == null || !receipt.TechId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || receipt.TechId == "language.ASM") continue;
            if (!languages.TryGetValue(receipt.TechId[prefix.Length..], out var design) ||
                (receipt.CompanyId == design.OriginCompanyId ? receipt.Source != rules : receipt.Source != "annual-world/language-adoption") ||
                receipt.Prerequisites == null || receipt.CompanyId != null && !receipt.Prerequisites.Contains("compiler"))
                throw Invalid($"technology/{receipt.EvidenceId}", "missing fictional language design or development evidence");
        }
        if (snapshot.Projects.Any(project => project.TechId?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true))
            throw Invalid("projects/languages", "catalog language research is unavailable under fictional rules");
        return languages;
    }

    private sealed partial class Simulation
    {
        private const string LanguageAdoptionSource = "annual-world/language-adoption";
        private readonly Dictionary<string, WorldAnnualLanguage> industrialLanguages = new(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> languagesByCompany = new(StringComparer.Ordinal);
        private readonly HashSet<string> industrialLanguageNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<LanguageOrientation, int> languageBirths = new();
        private readonly List<LanguageTrial> languageTrials = new();
        private int languageSerial;
        private int retiredLanguages;

        private WorldAnnualLanguage[] CaptureLanguages() => UsesFictionalLanguages(rulesVersion)
            ? industrialLanguages.Values.OrderBy(row => row.Id, StringComparer.Ordinal).ToArray() : null;

        private WorldAnnualLanguageStats CaptureLanguageStats() => UsesFictionalLanguages(rulesVersion)
            ? new(languageSerial, retiredLanguages, languageTrials.Count, languageBirths.OrderBy(row => row.Key)
                .ToDictionary(row => row.Key, row => row.Value)) : null;

        private LanguageCheckpoint CaptureLanguageCheckpoint() => UsesFictionalLanguages(rulesVersion)
            ? new(CaptureLanguageStats(), CaptureLanguages(), languageTrials.ToArray()) : null;

        private void RestoreLanguages(LanguageCheckpoint state)
        {
            if (!UsesFictionalLanguages(rulesVersion)) return;
            if (state?.Stats == null || state.Languages == null || state.Trials == null ||
                state.Stats.ExperimentalCount != state.Trials.Length ||
                state.Stats.TotalCreated != state.Stats.RetiredCount + state.Trials.Length + state.Languages.Length)
                throw Invalid("checkpoint/languages", "unbalanced language cohorts");
            languageSerial = state.Stats.TotalCreated;
            retiredLanguages = state.Stats.RetiredCount;
            foreach (var (orientation, count) in state.Stats.ByOrientationCreated) languageBirths.Add(orientation, count);
            languageTrials.AddRange(state.Trials);
            foreach (var language in state.Languages)
            {
                industrialLanguages.Add(language.Id, language);
                industrialLanguageNames.Add(language.Name);
                foreach (string company in language.AdopterCompanyIds) IndexLanguage(company, language.Id);
            }
        }

        private void IndexLanguage(string company, string id)
        {
            if (!languagesByCompany.TryGetValue(company, out var ids)) languagesByCompany.Add(company, ids = []);
            ids.Add(id);
        }

        private WorldAnnualLanguage DevelopmentLanguage(string company, WorldAnnualProductKind kind, DateOnly date)
        {
            if (!HasKnowledge(company, "compiler", date) || !languagesByCompany.TryGetValue(company, out var languages)) return null;
            WorldAnnualLanguage best = null;
            decimal bestScore = -1;
            foreach (string id in languages)
            {
                var language = industrialLanguages[id];
                int fit = LanguageFit(language, kind);
                if (fit == 0 || !HasKnowledge(company, WorldTechCatalog.LanguageTechnologyId(id), date)) continue;
                decimal score = fit * 20 + language.Quality.Performance * (kind == WorldAnnualProductKind.Software ? .12m : .25m) +
                    language.Quality.EaseOfUse * .13m + language.OptimizerLevel * 3 + language.StandardLibraryLevel * 4;
                if (score > bestScore || score == bestScore && StringComparer.Ordinal.Compare(id, best?.Id) < 0)
                {
                    best = language;
                    bestScore = score;
                }
            }
            return best;
        }

        private void AdvanceLanguages(DateOnly on)
        {
            // Only compiler firms participate once present. Count all eligible firms for the trial budget.
            int activeCount = 0;
            var labsById = new List<WorldAnnualFirm>();
            bool hasCompiler = false;
            foreach (var firm in firms.Values)
            {
                if (!firm.Active || firm.Industry is not ("hardware" or "software" or "services" or "games")) continue;
                activeCount++;
                bool compiler = HasKnowledge(firm.Id, "compiler", on);
                if (compiler && !hasCompiler) { labsById.Clear(); hasCompiler = true; }
                if (compiler || !hasCompiler) labsById.Add(firm);
            }
            labsById.Sort(static (a, b) => StringComparer.Ordinal.Compare(a.Id, b.Id));
            var labs = labsById.ToArray();
            WorldAnnualFirm[] compilerFirms = hasCompiler ? labs : [];
            bool worldCompiler = compilerFirms.Length > 0 || GlobalKnown("compiler", on);
            var orientations = AvailableOrientations(on.Year);
            var counts = industrialLanguages.Values.GroupBy(row => row.Primary).ToDictionary(group => group.Key, group => group.Count());
            var emerging = orientations.Where(direction => counts.GetValueOrDefault(direction) == 0).ToArray();
            int elapsed = on.Year - FirstYear;
            decimal grid = budgets.Values.Average(row => row.Environment.GridCapacity);
            int attempts = 3 + elapsed / 6 + Math.Max(0, elapsed - 35) / 5 +
                (int)Math.Clamp(Math.Log10(Math.Max(1, activeCount)) + (double)Math.Clamp(grid / 1700, 0, 2), 0, 5) +
                (int)(LanguageDraw(on.Year, 0, "output") * 4);
            for (int i = 0; i < attempts; i++)
            {
                int serial = ++languageSerial;
                // Unserved areas attract research consortia alongside ordinary experiments.
                bool consortium = worldCompiler && i < emerging.Length;
                var primary = consortium ? emerging[i] : orientations[(int)(LanguageDraw(on.Year, serial, "primary") * orientations.Length)];
                languageBirths[primary] = languageBirths.GetValueOrDefault(primary) + 1;
                var firm = labs.Length == 0 ? null : labs[(int)(LanguageDraw(on.Year, serial, "lab") * labs.Length)];
                if (consortium || LanguageDraw(on.Year, serial, "community") < .14m) firm = null;
                decimal capacity = firm == null ? .44m : Math.Clamp(.27m + firm.Reputation * .36m + firm.Staff / 160m, .3m, .88m);
                decimal investment = Math.Clamp(capacity * (.65m + LanguageDraw(on.Year, serial, "investment") * .65m), 0, 1);
                decimal potential = LanguageDraw(on.Year, serial, "demand") * .58m + investment * .30m +
                    Math.Min(.12m, grid / 15_000m);
                if (consortium) potential = Math.Max(.43m, potential);
                int decision = on.Year + (consortium ? 1 : 1 + (int)(LanguageDraw(on.Year, serial, "incubation") * 3));
                languageTrials.Add(new(serial, on.Year, decision, primary, firm?.Id, investment, potential));
            }

            var ready = languageTrials.Where(row => row.DecisionYear <= on.Year).ToArray();
            int marketCapacity = 2 + (int)(elapsed * .76m);
            var competing = ready.Where(row => worldCompiler && row.Potential >= .39m &&
                (row.Sponsor == null || firms.TryGetValue(row.Sponsor, out var firm) && firm.Active && HasKnowledge(firm.Id, "compiler", on)))
                .OrderByDescending(row => row.Potential + (counts.GetValueOrDefault(row.Primary) == 0 ? .35m : 0m))
                .ThenBy(row => row.Serial);
            int published = 0;
            foreach (var trial in competing)
            {
                int sameDirection = counts.GetValueOrDefault(trial.Primary);
                if (sameDirection >= Math.Max(2, marketCapacity / orientations.Length + 2)) continue;
                if (sameDirection > 0 && (industrialLanguages.Count >= marketCapacity || published >= 2)) continue;
                PublishLanguage(trial, on, orientations);
                counts[trial.Primary] = sameDirection + 1;
                published++;
            }
            retiredLanguages += ready.Length - published;
            languageTrials.RemoveAll(row => row.DecisionYear <= on.Year);

            foreach (var language in industrialLanguages.Values.ToArray())
                EvolveLanguage(language, compilerFirms, on);
        }

        private void PublishLanguage(LanguageTrial trial, DateOnly on, LanguageOrientation[] orientations)
        {
            var key = FormattableString.Invariant($"annual-fictional-language/{random.Seed}/{trial.Serial}");
            string id = "CUSTOM_LANG_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16));
            string name = FictionalLanguageNames.Create(random.Seed, id, on.Year, trial.Primary, industrialLanguageNames);
            var orientation = orientations.Where(x => x != trial.Primary).ToArray();
            LanguageOrientation? secondary = LanguageDraw(trial.Started, trial.Serial, "hybrid") < .40m
                ? orientation[(int)(LanguageDraw(trial.Started, trial.Serial, "secondary") * orientation.Length)] : null;
            var rules = FixF11Balance.Current.B06Quality;
            var main = rules.Orientations[trial.Primary];
            var extra = secondary is { } further ? rules.Orientations[further] : main;
            decimal Axis(decimal baseline, decimal other, string axis) => decimal.Round(Math.Clamp(
                baseline + (other - baseline) * rules.SecondaryWeight + (trial.Investment - .52m) * 24m +
                (LanguageDraw(trial.Started, trial.Serial, axis) - .50m) * 30m, 0, 100), 2);
            var quality = new LanguageResearchQuality(Axis(main.Performance, extra.Performance, "speed"),
                Axis(main.EaseOfUse, extra.EaseOfUse, "ease"), Axis(main.Reliability, extra.Reliability, "safety"),
                Axis(main.Tooling, extra.Tooling, "tooling"));
            var tier = trial.Investment > .68m ? LanguageResearchTier.Complete : trial.Investment > .43m
                ? LanguageResearchTier.Standard : LanguageResearchTier.Lightweight;
            decimal licensing = LanguageDraw(trial.Started, trial.Serial, "license");
            var license = trial.Sponsor == null || licensing < .61m ? FixF11License.Open : licensing < .94m
                ? FixF11License.Paid : FixF11License.Proprietary;
            string technology = WorldTechCatalog.LanguageTechnologyId(id);
            technologies.Add(new(technology, trial.Sponsor, on, $"annual/language/{id}/publication",
                trial.Sponsor == null ? [] : ["compiler"], rulesVersion, "Day"));
            if (trial.Sponsor != null)
            {
                knowledgeDates.Add((trial.Sponsor, technology), on);
                IndexLanguage(trial.Sponsor, id);
            }
            industrialLanguages.Add(id, new(id, name, on.Year, trial.Sponsor, tier, trial.Primary, secondary, quality,
                0, 0, 0, [], trial.Sponsor == null ? [] : [trial.Sponsor], license, new(), [], [new(1, 0, null)], false));
        }

        private void EvolveLanguage(WorldAnnualLanguage language, WorldAnnualFirm[] compilerFirms, DateOnly on)
        {
            var adopters = language.AdopterCompanyIds.Where(id => firms.TryGetValue(id, out var firm) && firm.Active)
                .ToHashSet(StringComparer.Ordinal);
            int age = on.Year - language.FoundedYear;
            decimal Trait(string trait) => Draw(language.FoundedYear, "world", "language-profile", language.Id, trait);
            decimal Pulse(string pulse) => Draw(on.Year, "world", "language-ecology", language.Id, pulse);
            bool publisherActive = language.OriginCompanyId != null && adopters.Contains(language.OriginCompanyId);
            bool open = language.License == FixF11License.Open;
            decimal reach = Trait("reach");
            int adoptionLimit = 2 + (int)(reach * reach * (open ? 32 : 17));
            if (language.License == FixF11License.Proprietary && !publisherActive) adoptionLimit = adopters.Count;
            if (language.License == FixF11License.Proprietary) adoptionLimit = Math.Min(adoptionLimit, 4);
            int proposals = Math.Min(compilerFirms.Length, 3 + (int)(reach * 12));
            int first = (int)(Pulse("first-buyer") * compilerFirms.Length);
            for (int i = 0; i < proposals && adopters.Count < adoptionLimit; i++)
            {
                var firm = compilerFirms[(first + i) % compilerFirms.Length];
                if (adopters.Contains(firm.Id) || language.License == FixF11License.Proprietary && firm.Industry != "hardware") continue;
                var product = firm.Industry == "games" ? WorldAnnualProductKind.Game : firm.Industry == "hardware"
                    ? WorldAnnualProductKind.Computer : WorldAnnualProductKind.Software;
                decimal interest = .08m + reach * .25m + (LanguageFit(language, product) > 0 ? .27m : 0m) +
                    (open ? .12m : .0m) + (language.StandardLibraryLevel > 0 ? .09m : 0m);
                if (Draw(on.Year, firm.RegionId, "language-adoption", firm.Id, language.Id) >= interest) continue;
                adopters.Add(firm.Id);
                IndexLanguage(firm.Id, language.Id);
                string tech = WorldTechCatalog.LanguageTechnologyId(language.Id);
                knowledgeDates.Add((firm.Id, tech), on);
                technologies.Add(new(tech, firm.Id, on, $"annual/language/{language.Id}/adopt/{firm.Id}",
                    ["compiler"], LanguageAdoptionSource, "Day"));
            }

            bool communityMaintenance = open && adopters.Count >= 2;
            bool funded = publisherActive && (adopters.Count >= 2 || age < 6 || reach > .55m);
            bool maintained = funded || communityMaintenance;
            int Level(int former, string tool, decimal design, int firstYear, int secondYear)
            {
                if (!maintained) return former;
                decimal effort = reach * 30m + design * .30m + Math.Min(adopters.Count, 15) * 1.7m + Math.Min(age, 18);
                decimal difficulty = Trait(tool) * 30m;
                int level = age >= secondYear && effort >= 44 + difficulty ? 2 : age >= firstYear && effort >= 23 + difficulty ? 1 : 0;
                return Math.Max(former, level);
            }
            int optimizer = Level(language.OptimizerLevel, "optimizer", language.Quality.Performance, 1, 6);
            int library = Level(language.StandardLibraryLevel, "library", language.Quality.EaseOfUse, 0, 4);
            int debugger = Level(language.DebuggerLevel, "debugger", language.Quality.Tooling, 1, 7);
            bool specification = open || Trait("specification") > .58m;
            bool commercial = funded && age >= 1 && (!open || Trait("paid-tools") > .77m);
            var options = new LanguageBusinessOptions(specification, specification && open && (communityMaintenance || reach > .55m),
                commercial, funded && debugger > 0 && (commercial || reach > .63m), funded && age >= 4 && commercial && reach > .40m,
                commercial && language.License != FixF11License.Open && age >= 2 && Trait("runtime-license") > .66m);
            var versions = language.Versions;
            var latest = versions[^1];
            int majorCadence = 5 + (int)(Trait("major-cadence") * 9);
            if (age > 0 && maintained && age % majorCadence == 0 && Pulse("breaking") < .85m)
                versions = [.. versions, new(latest.Major + 1, 0, null)];
            else if (age > 0 && maintained && Pulse("minor") < .23m + reach * .61m)
                versions = [.. versions[..^1], latest with { Minor = latest.Minor + 1 }];
            var promotion = language.Promotions.ToDictionary(row => row.Kind, row => row.AgeMonths + 12);
            foreach (var kind in Enum.GetValues<FixF11Promotion>())
            {
                decimal frequency = kind == FixF11Promotion.Documentation ? .44m : kind == FixF11Promotion.Education ? .23m : .19m;
                if ((maintained || age == 0) && Pulse(kind.ToString()) < frequency * (.48m + reach) + (age == 0 ? .21m : 0))
                    promotion[kind] = (int)(Pulse(kind + "/date") * 12);
            }
            int thirdParty = age < 2 ? 0 : (int)Math.Clamp((adopters.Count - 1) / 2m + (open ? 1 : 0) - Trait("libraries") * 2, 0, 6);
            industrialLanguages[language.Id] = language with
            {
                AdopterCompanyIds = adopters.Order(StringComparer.Ordinal).ToArray(),
                ThirdPartyLibraryCompanyIds = adopters.Where(id => id != language.OriginCompanyId)
                    .OrderBy(id => random.DomainSeed($"annual-library/{language.Id}/{id}")).ThenBy(id => id, StringComparer.Ordinal)
                    .Take(thirdParty).ToArray(),
                OptimizerLevel = optimizer, StandardLibraryLevel = library, DebuggerLevel = debugger,
                Options = options, Versions = versions, Funded = funded,
                Promotions = promotion.Where(row => row.Value < 60).OrderBy(row => row.Key)
                    .Select(row => new WorldAnnualLanguagePromotion(row.Key, row.Value)).ToArray()
            };
        }

        private void DropExitedLanguageAdopters()
        {
            foreach (var id in languagesByCompany.Keys.Where(id => !firms.TryGetValue(id, out var firm) || !firm.Active).ToArray())
                languagesByCompany.Remove(id);
            foreach (var language in industrialLanguages.Values.ToArray())
            {
                bool funded = language.Funded && language.OriginCompanyId != null && languagesByCompany.ContainsKey(language.OriginCompanyId);
                var options = funded ? language.Options : language.Options with
                { CommercialCompiler = false, IntegratedEnvironment = false, EnterpriseSupport = false, RuntimeLicense = false };
                industrialLanguages[language.Id] = language with
                {
                    AdopterCompanyIds = language.AdopterCompanyIds.Where(languagesByCompany.ContainsKey).ToArray(),
                    ThirdPartyLibraryCompanyIds = language.ThirdPartyLibraryCompanyIds.Where(languagesByCompany.ContainsKey).ToArray(),
                    Funded = funded, Options = options
                };
            }
        }

        private decimal LanguageDraw(int year, int serial, string field) =>
            Draw(year, "world", "language-incubation", serial.ToString(CultureInfo.InvariantCulture), field);
    }
}
