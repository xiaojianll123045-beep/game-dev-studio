using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;

internal static partial class WorldAnnualEngine
{
    internal const int FirstYear = 1960;
    internal const string LegacyRulesVersion = "annual-world/1";
    internal const string PreviousRulesVersion = "annual-world/2";
    internal const string NativeCatalogRulesVersion = "annual-world/3";
    internal const string FictionalLanguageRulesVersion = "annual-world/4";
    internal const string RulesVersion = "annual-world/5";
    internal const string PooledRulesVersion = "annual-world/6";
    internal const int PooledOpeningFirstYear = 1981;
    internal const string ClassificationVersion = "annual-game-classification/1";
    private const string MacroMethod = "economy-atlas/population+lagged-household-income/v1";
    private const string AdoptionMethod = "annual-world/resident-access-cohorts/v1";
    private static string AnnualInstructionSet(string company, bool risc) => "annual-isa/" + company + (risc ? "/risc" : "/original");
    private static readonly Lazy<(WorldAnnualInputs Inputs, string Fingerprint)> Prepared = new(() => ReadInputs(RulesVersion));
    private static readonly Lazy<(WorldAnnualInputs Inputs, string Fingerprint)> FictionalLanguagePrepared = new(() => ReadInputs(FictionalLanguageRulesVersion));
    private static readonly Lazy<(WorldAnnualInputs Inputs, string Fingerprint)> NativeCatalogPrepared = new(() => ReadInputs(NativeCatalogRulesVersion));
    private static readonly Lazy<(WorldAnnualInputs Inputs, string Fingerprint)> PreviousPrepared = new(() => ReadInputs(PreviousRulesVersion));
    private static (WorldAnnualInputs Inputs, string Fingerprint) InputsFor(string version) =>
        (version switch { RulesVersion or PooledRulesVersion => Prepared, FictionalLanguageRulesVersion => FictionalLanguagePrepared,
            NativeCatalogRulesVersion => NativeCatalogPrepared, _ => PreviousPrepared }).Value;
    private static readonly Lazy<(ImmutableArray<GameGenre> Genres, ImmutableArray<GameTheme> Themes)> GameChoices = new(ReadGameChoices);
    private static readonly string[] Regions = EconomicRegionCatalog.ActiveIds.Order(StringComparer.Ordinal).ToArray();
    private static readonly string[] ResearchTargets = ["hardware_design", "console_os", "sdk", "compiler", "net_v1", "net_v2",
        "net_v3", "network.fixed_broadband", "2d_v3", "3d_v2", "ai_v2", "audio_v2", "media.Digital", "os.Graphics",
        "os.Paging", "os.Wide", "industry.wall.address", "device.Desktop", "computer.terminal", "computer.cpu",
        "computer.ram", "computer.board", "computer.psu", "computer.case", "computer.keys"];

    internal static WorldAnnualRequest PrepareCareerOpening(int startYear, ulong worldSeed, string modFingerprint = "none",
        bool hasScenarioMods = false) => Prepare(startYear, worldSeed, modFingerprint,
            startYear >= PooledOpeningFirstYear && modFingerprint == "none" && !hasScenarioMods
                ? PooledRulesVersion : RulesVersion);

    // Capture Godot-backed source files on the caller thread. GenerateOpening only consumes immutable inputs.
    internal static WorldAnnualRequest Prepare(int startYear, ulong worldSeed, string modFingerprint = "none", string rulesVersion = RulesVersion)
    {
        if (!WorldOpening.Years.Contains(startYear)) throw new ArgumentOutOfRangeException(nameof(startYear));
        if (!SupportedRules(rulesVersion)) throw new ArgumentOutOfRangeException(nameof(rulesVersion));
        if (string.IsNullOrWhiteSpace(modFingerprint)) throw new ArgumentException("World annual Mod fingerprint is missing.", nameof(modFingerprint));
        var (inputs, fingerprint) = InputsFor(rulesVersion);
        _ = GameChoices.Value; // Freeze the catalog choices before dispatch to the worker.
        if (UsesFictionalLanguages(rulesVersion)) _ = FixF11Balance.Current.B06Quality;
        var registration = rulesVersion == LegacyRulesVersion ? null : WorldAnnualRegistration.RequireLoaded();
        registration?.PrepareIndustryInputs();
        return new(startYear, worldSeed, rulesVersion, InputFingerprint(fingerprint, rulesVersion, registration), modFingerprint, inputs)
            { Registration = registration };
    }

    internal static WorldAnnualCandidate GenerateOpening(WorldAnnualRequest request, Action<WorldAnnualProgress> progress = null,
        CancellationToken cancel = default, bool useCache = false)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!WorldOpening.Years.Contains(request.StartYear) || !SupportedRules(request.RulesVersion) || request.Inputs == null ||
            !IsHash(request.DataFingerprint) || string.IsNullOrWhiteSpace(request.ModFingerprint))
            throw new ArgumentException("Invalid world annual generation request.", nameof(request));
        cancel.ThrowIfCancellationRequested();
        var registration = request.RulesVersion == LegacyRulesVersion ? null : request.Registration;
        if (request.RulesVersion != LegacyRulesVersion && (registration == null || !registration.HasEvidence))
            throw Invalid("registration", "annual registration resource is missing or empty");
        // Identify the inputs actually consumed, including in-memory calibration variants.
        var prepared = InputsFor(request.RulesVersion);
        string baseFingerprint = ReferenceEquals(request.Inputs, prepared.Inputs) ? prepared.Fingerprint : Fingerprint(request.Inputs);
        string dataFingerprint = InputFingerprint(baseFingerprint, request.RulesVersion, registration);
        int total = request.StartYear - FirstYear;
        var years = new WorldAnnualYear[total];
        // Pooled openings can cache the finished candidate. Checkpoint resume needs separate cold/resume parity coverage.
        bool cache = useCache && total > 0 && UsesFictionalLanguages(request.RulesVersion) &&
            !UsesPooledOpening(request.RulesVersion) && dataFingerprint == request.DataFingerprint;
        int completedYears = 0;
        var simulation = cache ? TryResumeHistory(request, years, cancel, out completedYears) : null;
        simulation ??= new Simulation(request);
        // Each task owns a distinct year. Bound retained snapshots and drain before reading a checkpoint prefix.
        var pending = new Queue<System.Threading.Tasks.Task>(2);
        WorldAnnualSnapshot lastClosed = null;
        try
        {
        for (int i = completedYears; i < total; i++)
        {
            int year = FirstYear + i;
            try
            {
                Report(WorldAnnualStage.Environment, year, i);
                simulation.StartYear(year);
                Report(WorldAnnualStage.Decisions, year, i);
                simulation.Decide(year, cancel);
                Report(WorldAnnualStage.Settlement, year, i);
                simulation.Settle(new DateOnly(year, 12, 31), cancel);
                var annual = simulation.CloseYear(year);
#if DEBUG
                if (year >= 2000) Godot.GD.Print($"CLOSE {year} activeAI={annual.Firms.Count(f=>f.Active)} ms={Environment.TickCount64}");
#endif
                if (i == total - 1) lastClosed = annual;
                if (pending.Count == 2) pending.Dequeue().GetAwaiter().GetResult();
                int slot = i;
                var quarters = cache || year >= request.StartYear - 5 ? simulation.Quarters() : null;
                bool intermediate = cache && year + 1 < request.StartYear && WorldOpening.Years.Contains(year + 1);
                if (intermediate) Drain();
                var checkpoint = intermediate ? simulation.CaptureCheckpoint() : null;
                var opening = intermediate ? simulation.Opening(new DateOnly(year + 1, 1, 1), annual) : null;
                pending.Enqueue(System.Threading.Tasks.Task.Run(() =>
                {
                    cancel.ThrowIfCancellationRequested();
                    ValidateSnapshot(annual, new DateOnly(year + 1, 1, 1), request.RulesVersion, requireClassification: true);
                    var observation = new WorldAnnualYear(year, Fingerprint(annual), annual.Regions) { Quarters = quarters };
                    years[slot] = observation with { ObservationHash = ObservationHash(observation) };
                    if (checkpoint != null)
                        SaveCheckpoint(request, checkpoint, HistoryFor(years, year + 1), Fingerprint(opening), cancel);
                }));
                Report(WorldAnnualStage.Closed, year, i + 1);
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or OverflowException or InvalidDataException)
            {
                throw new InvalidDataException($"World annual history/{year}: {error.Message}", error);
            }
        }
        }
        finally { Drain(); }

        void Drain()
        {
            if (pending.Count == 0) return;
            var all = System.Threading.Tasks.Task.WhenAll(pending);
            pending.Clear();
            all.GetAwaiter().GetResult();
        }
        if (cache) years = HistoryFor(years, request.StartYear);
        Report(WorldAnnualStage.Validation, request.StartYear, total);
        var cutoff = new DateOnly(request.StartYear, 1, 1);
        var snapshot = simulation.Opening(cutoff, lastClosed);
#if DEBUG
        Godot.GD.Print($"OPENING {cutoff.Year} activeAI={snapshot.Firms.Count(f=>f.Active)} ms={Environment.TickCount64}");
#endif
        var candidate = new WorldAnnualCandidate(cutoff, snapshot, years, request.RulesVersion, dataFingerprint,
            request.ModFingerprint, request.WorldSeed, GenerationId(request.StartYear, request.WorldSeed, request.RulesVersion,
                dataFingerprint, request.ModFingerprint, snapshot.RegistrationFingerprint), Fingerprint(snapshot));
        Validate(candidate, baseFingerprint, registration);
        cancel.ThrowIfCancellationRequested();
        if (cache && completedYears < total) SaveHistory(request, simulation, years, candidate.SnapshotHash, cancel);
        return candidate;

        void Report(WorldAnnualStage stage, int year, int completed)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Invoke(new(stage, year, completed, total));
            cancel.ThrowIfCancellationRequested();
        }
    }

    internal static void ValidateWorkerOpening(WorldAnnualRequest request, WorldAnnualCandidate candidate)
    {
        if (candidate == null || candidate.Cutoff != new DateOnly(request.StartYear, 1, 1) ||
            candidate.WorldSeed != request.WorldSeed || candidate.RulesVersion != request.RulesVersion ||
            candidate.DataFingerprint != request.DataFingerprint || candidate.ModFingerprint != request.ModFingerprint ||
            request.Registration is not { HasEvidence: true } registry ||
            candidate.Snapshot?.RegistrationFingerprint != registry.Fingerprint)
            throw new InvalidDataException("Annual worker opening identity mismatch");
        Validate(candidate, InputsFor(request.RulesVersion).Fingerprint, registry);
    }

    private static (ImmutableArray<GameGenre>, ImmutableArray<GameTheme>) ReadGameChoices()
    {
        // Use the same public-choice predicate and ID mapping as the playable career.
        var publicChoices = new WorldTechState(WorldTechCatalog.PrerequisitesFor);
        foreach (var definition in WorldTechCatalog.BuiltIn.Definitions.Where(row => row.DefaultStartChoice)
            .OrderBy(row => row.Id, StringComparer.Ordinal))
        {
            if (definition.Prerequisites.Count != 0)
                throw Invalid($"catalog/{definition.Id}", "annual default choice requires an unconditional public option");
            publicChoices.Record(new(definition.Id, null, WorldTechEvidenceKind.Snapshot, "opening_snapshot", 0,
                $"opening/world/{definition.Id}"));
        }
        var genres = Enum.GetValues<GameGenre>().Where(genre => genre is not (GameGenre.MMO or GameGenre.MOBA) &&
            GameInitialUnlocks.IsGenreUnlocked(genre, publicChoices)).OrderBy(genre => genre.ToString(), StringComparer.Ordinal).ToImmutableArray();
        var themes = Enum.GetValues<GameTheme>().Where(theme => GameInitialUnlocks.IsThemeUnlocked(theme, publicChoices))
            .OrderBy(theme => theme.ToString(), StringComparer.Ordinal).ToImmutableArray();
        if (genres.IsEmpty || themes.IsEmpty) throw Invalid("catalog/gameChoices", "missing default game genres or themes");
        return (genres, themes);
    }

    private static (WorldAnnualInputs, string) ReadInputs(string version)
    {
        var baseline = WorldOpening.For(FirstYear);
        var catalog = WorldTechCatalog.BuiltIn;
        var rules = new Dictionary<string, WorldAnnualTechRule>(StringComparer.Ordinal);
        var baselineTech = new Dictionary<string, WorldAnnualBaselineTechnology>(StringComparer.Ordinal);

        foreach (var asset in baseline.Assets.Where(asset => catalog.Find(asset.Id) != null))
            AddBaseline(asset.Id, asset.Year, asset.Month, asset.Source);
        foreach (string id in baseline.Technology)
        {
            var definition = catalog.Find(id) ?? throw new InvalidDataException($"world_start/1960.json/Technology/{id}");
            AddBaseline(id, definition.HistoricalYear, definition.HistoricalMonth, definition.Source ?? baseline.Source);
        }
        foreach (string target in ResearchTargets) AddRule(target);
        if (version == NativeCatalogRulesVersion)
        {
            foreach (string language in WorldAnnualTechnologyIndex.NativeLanguages)
                AddRule(WorldTechCatalog.LanguageTechnologyId(language));
        }
        if (UsesGeneratedTechnology(version)) AddRule("risc");
        var environments = ImmutableArray.CreateBuilder<WorldAnnualEnvironment>();
        var routes = ImmutableArray.CreateBuilder<WorldAnnualRoute>();
        var members = Regions.ToDictionary(id => id, EconomicRegionCatalog.Economies, StringComparer.Ordinal);
        var representatives = Regions.ToDictionary(id => id, EconomicRegionCatalog.DefaultEconomy, StringComparer.Ordinal);
        for (int year = FirstYear; year < WorldOpening.Years[^1]; year++)
        {
            int evidenceYear = Math.Max(FirstYear, year - 1);
            foreach (string region in Regions)
            {
                var profile = baseline.Area(region);
                var area = EmpireRegionalEconomyData.Annual(region, year);
                var evidence = EmpireRegionalEconomyData.Annual(region, evidenceYear);
                var policy = EconomyTrade.Policy(representatives[region], year);
                decimal procurement = 0;
                foreach (var member in members[region])
                {
                    var evidenceRow = EconomyData.Get(member.Code, evidenceYear);
                    procurement += evidenceRow.Population * (decimal)evidenceRow.Institutional;
                }
                if (area.Population <= 0 || evidence.Population <= 0 || !double.IsFinite(evidence.IncomePerConsumer) ||
                    evidence.IncomePerConsumer <= 0 || procurement < 0 ||
                    !decimal.TryParse(profile.StandardCash, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal capital) || capital <= 0)
                    throw new InvalidDataException($"economy/source/02 and world_start/1960.json/{region}/{year}: invalid population, budgets or starting capital");
                environments.Add(new(year, region, evidence.Population, Round((decimal)evidence.IncomePerConsumer),
                    (decimal)policy.Startup / 100, (decimal)policy.Investment / 100, Round(procurement / evidence.Population),
                    Round((decimal)profile.LaborIndex), Round((decimal)profile.GridIndex), capital, area.Population));
            }
            foreach (string origin in Regions)
            foreach (string destination in Regions)
            foreach (var kind in Enum.GetValues<WorldAnnualProductKind>())
            {
                var route = EconomyTrade.Route(representatives[origin], representatives[destination], year, RouteScope(kind));
                routes.Add(new(year, origin, destination, kind, route.Blocked ? 0 : Round((decimal)route.Access),
                    Math.Max(1m, Round((decimal)route.TariffMultiplier * (decimal)route.ComplianceMultiplier))));
            }
        }
        var shocks = ReadShocks();
        var inputs = new WorldAnnualInputs(environments.ToImmutable(), routes.ToImmutable(),
            rules.Values.OrderBy(rule => rule.Id, StringComparer.Ordinal).ToImmutableArray(),
            baselineTech.Values.OrderBy(row => row.Date).ThenBy(row => row.Id, StringComparer.Ordinal).ToImmutableArray(), shocks);
        return (inputs, Fingerprint(inputs));

        void AddRule(string id)
        {
            if (rules.ContainsKey(id)) return;
            var definition = catalog.Find(id) ?? throw new InvalidDataException($"world_tech/catalog.json/{id}");
            if (WorldOpening.IsClimateTechnology(id)) throw new InvalidDataException($"world_tech/catalog.json/{id}: excluded research domain");
            foreach (string prerequisite in definition.Prerequisites) AddRule(prerequisite);
            int complexity = 1 + definition.Prerequisites.Sum(key => rules[key].Complexity);
            if (id is "network.fixed_broadband" or "media.Digital") complexity += 7;
            bool language = version == NativeCatalogRulesVersion && id.StartsWith("language.", StringComparison.Ordinal);
            if (language && TechHistoryCatalog.Current.FindLanguage(id["language.".Length..])?.PersonYears is decimal effort)
                complexity += (int)Math.Ceiling(effort / 8m);
            rules.Add(id, new(id, definition.Domain, definition.Prerequisites.Order(StringComparer.Ordinal).ToImmutableArray(), complexity)
                { EarliestResearchYear = language ? definition.HistoricalYear ?? FirstYear : 0 });
        }

        void AddBaseline(string id, int? year, int? month, string source)
        {
            if (baselineTech.ContainsKey(id)) return;
            AddRule(id);
            if (year >= FirstYear && (year > FirstYear || month != 1))
                throw new InvalidDataException($"world_start/1960.json/{id}: baseline fact postdates opening");
            var date = year is int observedYear ? new DateOnly(observedYear, month ?? 12, month.HasValue ? 1 : 31) : new(FirstYear, 1, 1);
            foreach (string prerequisite in rules[id].Requirements)
            {
                var definition = catalog.Find(prerequisite);
                AddBaseline(prerequisite, definition.HistoricalYear ?? year, definition.HistoricalMonth, definition.Source ?? source);
            }
            baselineTech.Add(id, new(id, date, source, year == null ? "Baseline" : month.HasValue ? "Month" : "Year"));
        }
    }

    private static ImmutableArray<WorldAnnualShock> ReadShocks()
    {
        using var document = JsonDocument.Parse(Godot.FileAccess.GetFileAsString("res://scripts/world_economy/history.json"));
        return document.RootElement.EnumerateArray().Select(row => GameManager.ReadEconomyEvent(row.GetRawText())).Select(row =>
            new WorldAnnualShock(row.Fact.Id, row.Fact.Effective, row.Fact.Effective.AddMonths(row.Fact.DurationMonths),
                row.Fact.Channel.ToString(), row.Fact.Impulse, Regions.Select(id =>
                row.Exposure.GetValueOrDefault(Enum.Parse<WorldEconomy.Area>(id),
                    row.Exposure.GetValueOrDefault(Enum.Parse<WorldEconomy.Area>(EconomicRegionCatalog.LegacyId(id))))).ToImmutableArray(),
                row.Source)).OrderBy(shock => shock.Effective).ThenBy(shock => shock.Id, StringComparer.Ordinal).ToImmutableArray();
    }

    private static string RouteScope(WorldAnnualProductKind kind) => kind switch
    {
        WorldAnnualProductKind.Computer => "hardware",
        WorldAnnualProductKind.Software => "os",
        _ => "game"
    };

    private static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.ToEven);
    private static long Whole(decimal value) => decimal.ToInt64(decimal.Floor(value));
    private static string Fingerprint<T>(T value)
    {
        if (value is not WorldAnnualSnapshot) return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
        using var hash = SHA256.Create();
        using var sink = new CryptoStream(System.IO.Stream.Null, hash, CryptoStreamMode.Write);
        JsonSerializer.Serialize(sink, value);
        sink.FlushFinalBlock();
        return Convert.ToHexString(hash.Hash);
    }
    private static string ObservationHash(WorldAnnualYear year) => Fingerprint(new { year.Year, year.Hash, year.Regions, year.Quarters });
    private static bool IsHash(string value) => value?.Length == 64 && value.All(Uri.IsHexDigit);
    private static bool SupportedRules(string version) => version is LegacyRulesVersion or PreviousRulesVersion || UsesGeneratedTechnology(version);
    internal static bool UsesGeneratedTechnology(string version) => version == NativeCatalogRulesVersion || UsesFictionalLanguages(version);
    internal static bool UsesFictionalLanguages(string version) => version == FictionalLanguageRulesVersion || UsesIndependentOs(version);
    internal static bool UsesIndependentOs(string version) => version == RulesVersion || UsesPooledOpening(version);
    internal static bool UsesPooledOpening(string version) => version == PooledRulesVersion;
    private static string InputFingerprint(string economy, string rules, WorldAnnualRegistration registration) => rules == LegacyRulesVersion
        ? economy : Fingerprint(new
        {
            schema = "annual-world-input/2", economy,
            registration = registration?.Fingerprint, industry = registration?.IndustryFingerprint
        });

    private static string GenerationId(int year, ulong seed, string rules, string data, string mods, string registration) =>
        rules == LegacyRulesVersion ? LegacyGenerationId(year, seed, rules, data, mods) :
            Fingerprint(new { year, seed, rules, data, mods, registration });

    private static string LegacyGenerationId(int year, ulong seed, string rules, string data, string mods) =>
        Fingerprint(new { year, seed, rules, data, mods });
}
