using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Godot;

public partial class AtlasYearProbe : Node
{
    private const ulong Seed = 197601;
    private const ulong OtherSeed = 200001;
    private const string AnnualV2 = "annual-world/2";
    private static readonly int[] Years = [1960, 1970, 1980, 1990, 2000, 2010, 2020, 2030];

    // Run twice in the same dedicated QA profile, first record then compare.
    private static void MeasureAnnualCurve(bool compare)
    {
        Require(SteamManager.QaIsolationActive, "requires isolated QA profile");
        foreach (var (version, year, seed) in new (int, int, ulong)[]
                 { (4, 2010, 197601), (4, 2010, 200001), (4, 1980, 197601), (4, 1980, 200001),
                   (1, 1980, 197601), (2, 1980, 197601), (3, 1980, 197601) })
        {
            var request = WorldAnnualEngine.Prepare(year, seed, rulesVersion: $"annual-world/{version}");
            string key = $"v{version}-{year}-{seed}";
            var stages = new double[3];
            var decades = new double[(year - 1960) / 10];
            double last = 0, start = 0;
            long allocated = GC.GetTotalAllocatedBytes(true);
            var timer = Stopwatch.StartNew();
            var result = WorldAnnualEngine.GenerateOpening(request, p =>
            {
                double now = timer.Elapsed.TotalMilliseconds;
                if (p.Stage == WorldAnnualStage.Environment) start = now;
                if (p.Stage is WorldAnnualStage.Decisions or WorldAnnualStage.Settlement or WorldAnnualStage.Closed)
                    stages[(int)p.Stage - 1] += now - last;
                if (p.Stage == WorldAnnualStage.Closed) decades[(p.Year - 1960) / 10] += now - start;
                last = now;
            });
            timer.Stop();
            long bytes = GC.GetTotalAllocatedBytes(true) - allocated;
            var payload = JsonSerializer.SerializeToUtf8Bytes(result);
            string path = ProjectSettings.GlobalizePath($"user://{key}.json");
            if (compare) Require(File.ReadAllBytes(path).AsSpan().SequenceEqual(payload), $"candidate bytes {key}");
            else File.WriteAllBytes(path, payload);
            GD.Print($"CURVE {key} ms={timer.ElapsedMilliseconds} decades={string.Join(",", decades.Select(x => Math.Round(x)))} " +
                $"stages={string.Join(",", stages.Select(x => Math.Round(x)))} bytes={bytes} candidate={payload.Length} compare={compare} hash={result.SnapshotHash}");
            GD.Print($"YEARHASH {key} {string.Join(",", result.YearHashes)}");
        }
    }

    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            Require(args.Length > 0, "matrix | reference [SEED] | performance YEAR COUNT | career YEAR [SEED] [LANG] | year-end YEAR [SEED] [LANG] | public-rights YEAR [SEED] [LANG] | classification | registration | annual-v2 | studio-index | language-free YEAR SEED | language-historical | language-legacy | language-naming");
            var userPath = ProjectSettings.GlobalizePath("user://");
            var runPath = Path.GetFullPath(".godot/atlas-year-qa") + Path.DirectorySeparatorChar;
            Require(Path.GetFullPath(userPath).StartsWith(runPath, StringComparison.OrdinalIgnoreCase),
                $"user:// must be isolated under {runPath}. Got {userPath}");
            GD.Print($"ATLAS_YEAR PROFILE {userPath}");
            GlobalSettings.EnsureLoaded();
            Loc.Init();
            switch (args[0])
            {
                case "late-opening-pool": await CheckPooledOpening(); break;
                case "late-opening-v5-save": await CheckV5FixtureOnNewBuild(args[1]); break;
                case "annual-os-baseline": CheckAnnualOsBaselines(); break;
                case "annual-os-free":
                    Require(args.Length == 4 && args[3] is "sample" or "career", "annual-os-free YEAR SEED sample|career");
                    await CheckAnnualOsOpening(ParseInt(args[1]), ulong.Parse(args[2], CultureInfo.InvariantCulture), args[3] == "career"); break;
                case "annual-os-checkpoint": CheckAnnualOsCheckpoint(args.Length > 1 ? args[1] : null); break;
                case "annual-os-worker": await CheckAnnualOsWorker(); break;
                case "annual-os-legacy": await CheckAnnualOsLegacy(args.Length > 1 ? ParseInt(args[1]) : 4); break;
                case "annual-os-historical": await CheckAnnualOsHistorical(); break;
                case "annual-curve":
                    Require(args.Length == 2 && args[1] is "record" or "compare", "annual-curve record|compare");
                    MeasureAnnualCurve(args[1] == "compare"); break;
                case "studio-index": DmAnnualStudioIndexProbe.Run(); break;
                case "language-free": await CheckFreeLanguages(ParseInt(args[1]), ulong.Parse(args[2], CultureInfo.InvariantCulture)); break;
                case "language-historical": await CheckHistoricalLanguages(); break;
                case "language-legacy": await CheckLegacyLanguages(); break;
                case "language-naming": CheckLanguageNames(); break;
                case "legacy-v1-comparison": CheckLegacyV1Comparison(args[1]); break;
                case "matrix": CheckMatrix(); break;
                case "classification":
                    CheckHistoricalClassification();
                    await CheckCareer(1980, Seed, 1, checkClassificationHandoff: true, rulesVersion: WorldAnnualEngine.LegacyRulesVersion);
                    break;
                case "registration": CheckHistoricalRegistration(); break;
                case "annual-v2":
                    CheckAnnualV2();
                    await CheckCareer(2000, Seed, 1, rulesVersion: AnnualV2);
                    break;
                case "reference": CheckReference(args.Length > 1 ? ulong.Parse(args[1], CultureInfo.InvariantCulture) : Seed); break;
                case "performance": Measure(ParseInt(args[1]), ParseInt(args[2])); break;
                case "career": await CheckCareer(ParseInt(args[1]), args.Length > 2 ? ulong.Parse(args[2], CultureInfo.InvariantCulture) : Seed,
                    args.Length > 3 ? ParseInt(args[3]) : 1); break;
                case "year-end": await CheckCareer(ParseInt(args[1]), args.Length > 2 ? ulong.Parse(args[2], CultureInfo.InvariantCulture) : Seed,
                    args.Length > 3 ? ParseInt(args[3]) : 1, checkYearEnd: true); break;
                case "public-rights": await CheckCareer(ParseInt(args[1]), args.Length > 2 ? ulong.Parse(args[2], CultureInfo.InvariantCulture) : Seed,
                    args.Length > 3 ? ParseInt(args[3]) : 1, checkPublicRights: true); break;
                default: throw new ArgumentException("Unknown probe mode");
            }
            GD.Print($"ATLAS_YEAR PASS {string.Join(" ", args)}");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"ATLAS_YEAR FAIL {error}");
            GetTree().Quit(1);
        }
    }

    private static void CheckHistoricalClassification()
    {
        const string version = "annual-game-classification/1";
        Require(WorldAnnualEngine.ClassificationVersion == version, "expected game classification version");
        var first = Generate(1980, Seed, rulesVersion: WorldAnnualEngine.LegacyRulesVersion);
        var second = Generate(1990, Seed, rulesVersion: WorldAnnualEngine.LegacyRulesVersion);
        var replay = Generate(1980, Seed, parallel: true, rulesVersion: WorldAnnualEngine.LegacyRulesVersion);
        Require(first.SnapshotHash == replay.SnapshotHash && first.YearHashes.SequenceEqual(replay.YearHashes),
            "classified 1980 worker replay");
        Require(first.YearHashes.SequenceEqual(second.YearHashes.Take(first.Years.Length)), "classified cross-opening year prefix");

        var earlyGames = CheckProducts(first);
        var laterGames = CheckProducts(second).ToDictionary(game => game.Id, StringComparer.Ordinal);
        Require(earlyGames.Length > 0 && earlyGames.All(game => laterGames.TryGetValue(game.Id, out var later) &&
            (game.CompanyId, game.ReleasedOn, game.Genre, game.Theme, game.ClassificationVersion) ==
            (later.CompanyId, later.ReleasedOn, later.Genre, later.Theme, later.ClassificationVersion)),
            "matching 1980 game products keep identical classification in the 1990 opening");
        var replayGames = CheckProducts(replay).ToDictionary(game => game.Id, StringComparer.Ordinal);
        Require(replayGames.Count == earlyGames.Length && earlyGames.All(game => replayGames.TryGetValue(game.Id, out var replayed) &&
            (game.Genre, game.Theme, game.ClassificationVersion) == (replayed.Genre, replayed.Theme, replayed.ClassificationVersion)),
            "1980 worker replay preserves each game classification");
        GD.Print($"ATLAS_YEAR CLASSIFICATION seed={Seed} rules={version} matchingGames={earlyGames.Length} games1990={laterGames.Count}");

        var earlyBrands = ReadBrands(first);
        var laterBrands = ReadBrands(second);
        var replayBrands = ReadBrands(replay);
        Require(earlyBrands.Count == replayBrands.Count && earlyBrands.All(row =>
            replayBrands.TryGetValue(row.Key, out int workerBrand) && workerBrand == row.Value &&
            laterBrands.TryGetValue(row.Key, out int laterBrand) && laterBrand == row.Value),
            "brand IDs survive the 1980 worker replay and remain stable by company ID across opening years");
        GD.Print($"ATLAS_YEAR BRAND_REPLAY seed={Seed} firms1980={earlyBrands.Count} firms1990={laterBrands.Count}");

        CheckLegacyProjection(first, Legacy1980Hash);
        CheckLegacyProjection(second, Legacy1990Hash);

        static Dictionary<string, int> ReadBrands(WorldAnnualCandidate candidate)
        {
            var firms = candidate.Snapshot.Firms;
            Require(firms.Length > 0 && firms.All(firm => firm.BinaryNameId is int brand && BrandNameCodec.CombinationIndex(brand) >= 0),
                $"{candidate.Cutoff.Year} generated firms have valid brand IDs");
            var brands = firms.ToDictionary(firm => firm.Id, firm => firm.BinaryNameId.Value, StringComparer.Ordinal);
            Require(brands.Values.Select(BrandNameCodec.CombinationIndex).Distinct().Count() == firms.Length,
                $"{candidate.Cutoff.Year} generated brand combinations are unique");
            return brands;
        }

        static WorldAnnualProduct[] CheckProducts(WorldAnnualCandidate candidate)
        {
            var games = candidate.Snapshot.Products.Where(product => product.Kind == WorldAnnualProductKind.Game).ToArray();
            Require(games.All(game => game.Genre is GameGenre genre && Enum.IsDefined(genre) &&
                game.Theme is GameTheme theme && Enum.IsDefined(theme) && game.ClassificationVersion == version),
                $"{candidate.Cutoff.Year} games have defined genre and theme evidence");
            Require(candidate.Snapshot.Products.Where(product => product.Kind != WorldAnnualProductKind.Game).All(IsUnknown),
                $"{candidate.Cutoff.Year} non-game products have no classification evidence");
            return games;
        }

        static bool IsUnknown(WorldAnnualProduct product) =>
            product.Genre == null && product.Theme == null && product.ClassificationVersion == null;

        static void CheckLegacyProjection(WorldAnnualCandidate candidate, string legacySnapshotHash)
        {
            // Both prior hashes are from the preclassification engine receipt for seed 197601.
            // The full snapshot hash covers producer/consumer accounts, orders, stock buckets and regional sales.
            var projected = ProjectLegacyAnnualSnapshot(candidate.Snapshot);
            string withoutClassification = AnnualSnapshotHash(projected with { Firms = candidate.Snapshot.Firms });
            string withoutBrand = AnnualSnapshotHash(projected with { Products = candidate.Snapshot.Products });
            string actualHash = AnnualSnapshotHash(projected);
            GD.Print($"ATLAS_YEAR LEGACY_PROJECTION year={candidate.Cutoff.Year} withoutClassification={withoutClassification} " +
                $"withoutBrand={withoutBrand} projected={actualHash} expected={legacySnapshotHash}");
            Require(actualHash == legacySnapshotHash, $"{candidate.Cutoff.Year} snapshot differs after removing known metadata: {actualHash}");
            Require(actualHash != withoutClassification && actualHash != withoutBrand,
                $"{candidate.Cutoff.Year} brand and classification each contribute to snapshot identity");
            var legacy = candidate with { Snapshot = projected, SnapshotHash = legacySnapshotHash };
            var history = WorldAnnualHistoryState.From(legacy);
            byte[] save = JsonSerializer.SerializeToUtf8Bytes(history);
            using var document = JsonDocument.Parse(save);
            var legacySnapshot = document.RootElement.GetProperty("Snapshot");
            Require(legacySnapshot.GetProperty("Firms").EnumerateArray().All(firm =>
                !firm.TryGetProperty(nameof(WorldAnnualFirm.BinaryNameId), out _)), "old annual firm JSON omits brand ID");
            foreach (var product in legacySnapshot.GetProperty("Products").EnumerateArray())
                Require(!product.TryGetProperty(nameof(WorldAnnualProduct.Genre), out _) &&
                    !product.TryGetProperty(nameof(WorldAnnualProduct.Theme), out _) &&
                    !product.TryGetProperty(nameof(WorldAnnualProduct.ClassificationVersion), out _),
                    "old annual product JSON omits all three classification fields");
            var loaded = JsonSerializer.Deserialize<WorldAnnualHistoryState>(save);
            loaded.Validate(candidate.Cutoff.Year, 0);
            Require(loaded.SnapshotHash == legacySnapshotHash && loaded.Snapshot.Products.All(IsUnknown) &&
                loaded.Snapshot.Firms.All(firm => firm.BinaryNameId == null) &&
                JsonSerializer.SerializeToUtf8Bytes(loaded).SequenceEqual(save), "legacy annual history retains its hash and unknown classification on read and write");
            GD.Print($"ATLAS_YEAR CLASSIFICATION_CONTROL year={candidate.Cutoff.Year} legacyHash={legacySnapshotHash} products={loaded.Snapshot.Products.Length} " +
                $"contracts={loaded.Snapshot.Contracts.Length} gameSales={loaded.Years.Sum(year => year.Regions.Sum(region => region.GameSales))} oldRead=true");
        }
    }

    private static WorldAnnualSnapshot ProjectLegacyAnnualSnapshot(WorldAnnualSnapshot snapshot) => snapshot with
    {
        RegistrationVersion = null,
        RegistrationFingerprint = null,
        Firms = snapshot.Firms.Select(firm => firm with
            { BinaryNameId = null, RegisteredEconomyId = null, RegistrationSource = null }).ToArray(),
        Products = snapshot.Products.Select(product => product with
            { Genre = null, Theme = null, ClassificationVersion = null }).ToArray()
    };

    private static string AnnualSnapshotHash(WorldAnnualSnapshot snapshot) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(snapshot)));

    private static void CheckLegacyV1Comparison(string assemblyPath)
    {
        var context = new AssemblyLoadContext("legacy-v1-baseline", isCollectible: true);
        context.Resolving += (_, name) => AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(loaded =>
            AssemblyName.ReferenceMatchesDefinition(loaded.GetName(), name));
        try
        {
            var assembly = context.LoadFromAssemblyPath(Path.GetFullPath(assemblyPath));
            var original = assembly.GetType(nameof(WorldAnnualEngine), throwOnError: true);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            const string rules = WorldAnnualEngine.LegacyRulesVersion;
            Require((string)original.GetField("RulesVersion", flags).GetRawConstantValue() == AnnualV3,
                "comparison assembly predates V4");
            foreach (int year in new[] { 1980, 1990 })
            {
                var oldRequest = original.GetMethod("Prepare", flags).Invoke(null, [year, Seed, "none", rules]);
                var oldCandidate = original.GetMethod("GenerateOpening", flags).Invoke(null,
                    [oldRequest, null, default(CancellationToken), false]);
                var oldType = oldCandidate.GetType();
                var oldRaw = oldType.GetProperty("Snapshot").GetValue(oldCandidate);
                var oldBytes = JsonSerializer.SerializeToUtf8Bytes(oldRaw, oldRaw.GetType());
                var oldSnapshot = JsonSerializer.Deserialize<WorldAnnualSnapshot>(oldBytes);
                string before = AnnualSnapshotHash(ProjectLegacyAnnualSnapshot(oldSnapshot));
                var current = Generate(year, Seed, rulesVersion: rules);
                string after = AnnualSnapshotHash(ProjectLegacyAnnualSnapshot(current.Snapshot));
                string historical = year == 1980 ? Legacy1980Hash : Legacy1990Hash;
                string oldHash = (string)oldType.GetProperty("SnapshotHash").GetValue(oldCandidate);
                GD.Print($"ATLAS_YEAR LEGACY_V1 year={year} before={before} after={after} expected={historical} " +
                    $"previousSnapshot={oldHash} currentSnapshot={current.SnapshotHash}");
                Require(before == after && oldHash == current.SnapshotHash &&
                    oldBytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(current.Snapshot)),
                    $"{year} current V1 annual snapshot matches the pre-V4 release byte-for-byte");
            }
        }
        finally { context.Unload(); }
    }

    private const string Legacy1980Hash = "E8A28A0BCD25F9F90646FA2EE598F23234BA779297E56502ADBFF9A6F5BF89EF";
    private const string Legacy1990Hash = "97395200D366E058ED3FF6957DF4805FBF2F23FC09C30D97CB5698FA015DED62";

    private static (WorldAnnualCandidate First, WorldAnnualCandidate Middle, WorldAnnualCandidate Latest) CheckHistoricalRegistration(
        string rulesVersion = WorldAnnualEngine.RulesVersion)
    {
        var firstRequest = WorldAnnualEngine.Prepare(1980, Seed, rulesVersion: rulesVersion);
        var laterRequest = WorldAnnualEngine.Prepare(1990, Seed, rulesVersion: rulesVersion);
        var registry = firstRequest.Registration;
        Require(registry != null && laterRequest.Registration?.Fingerprint == registry.Fingerprint,
            "both opening requests freeze the same packaged registration evidence");
        using var roster = JsonDocument.Parse(Godot.FileAccess.GetFileAsString("res://data/annual_registry/annual_registration.json"));
        var publishedEntries = roster.RootElement.GetProperty("Entries").EnumerateArray().Select(row =>
        {
            var until = row.GetProperty("EffectiveUntil");
            return (EconomyId: row.GetProperty("EconomyId").GetString(), Source: row.GetProperty("SourceId").GetString(),
                From: row.GetProperty("EffectiveFrom").Deserialize<DateOnly>(),
                Until: until.ValueKind == JsonValueKind.Null ? (DateOnly?)null : until.Deserialize<DateOnly>());
        }).ToArray();
        var first = WorldAnnualEngine.GenerateOpening(firstRequest);
        var later = WorldAnnualEngine.GenerateOpening(laterRequest);
        var latest = Generate(2000, Seed, rulesVersion: rulesVersion);
        var replay = Task.Run(() => WorldAnnualEngine.GenerateOpening(firstRequest)).GetAwaiter().GetResult();
        Require(first.SnapshotHash == replay.SnapshotHash && first.YearHashes.SequenceEqual(replay.YearHashes),
            "registration replay preserves snapshot and annual hashes");
        Require(first.YearHashes.SequenceEqual(later.YearHashes.Take(first.Years.Length)),
            "registration keeps the common annual history across cutoff years");
        var laterCompanies = later.Snapshot.Firms.ToDictionary(firm => firm.Id, StringComparer.Ordinal);
        var latestCompanies = latest.Snapshot.Firms.ToDictionary(firm => firm.Id, StringComparer.Ordinal);
        var replayedCompanies = replay.Snapshot.Firms.ToDictionary(firm => firm.Id, StringComparer.Ordinal);
        int pruned = 0;
        Require(replayedCompanies.Count == first.Snapshot.Firms.Length, "same-year replay retains the same company set");
        foreach (var firm in first.Snapshot.Firms)
        {
            Require(replayedCompanies.TryGetValue(firm.Id, out var replayed) && Evidence(firm) == Evidence(replayed),
                $"company {firm.Id} keeps registration evidence in the same-year replay");
            if (laterCompanies.TryGetValue(firm.Id, out var laterFirm))
                Require(Evidence(firm) == Evidence(laterFirm), $"company {firm.Id} keeps registration evidence in 1990");
            else
            {
                pruned++;
                Require(!latestCompanies.ContainsKey(firm.Id), $"pruned company ID {firm.Id} does not reappear in 2000");
            }
        }
        Require(later.Snapshot.Firms.All(firm => !latestCompanies.TryGetValue(firm.Id, out var newest) || Evidence(firm) == Evidence(newest)),
            "1990 companies keep their original registration evidence at the 2000 cutoff");
        GD.Print($"ATLAS_YEAR REGISTRATION_PREFIX rules={rulesVersion} retained1980={first.Snapshot.Firms.Length - pruned} pruned1980={pruned}");
        foreach (var candidate in new[] { first, later, latest, replay })
        {
            var snapshot = candidate.Snapshot;
            Require(snapshot.RegistrationVersion == WorldAnnualRegistration.Version && snapshot.RegistrationFingerprint == registry.Fingerprint,
                $"{candidate.Cutoff.Year} saves the prepared registration version and fingerprint");
            Require(snapshot.Firms.Any(firm => firm.RegisteredEconomyId != null), "opening has at least one registered company");
            foreach (var firm in snapshot.Firms)
            {
                Require(WorldAnnualRegistration.IsEconomyId(firm.RegisteredEconomyId) && !string.IsNullOrWhiteSpace(firm.RegistrationSource) &&
                    EconomicRegionCatalog.ForEconomy(firm.RegisteredEconomyId) == firm.RegionId &&
                    publishedEntries.Any(row => row.EconomyId == firm.RegisteredEconomyId && row.Source == firm.RegistrationSource &&
                        row.From <= firm.FoundedOn && (row.Until == null || firm.FoundedOn < row.Until.Value)),
                    $"company {firm.Id} has a complete registration pair from published founding-date evidence");
            }
            RoundTrip(candidate, absent: false);
        }
        var witness = first.Snapshot.Firms.First(firm => firm.RegisteredEconomyId != null);
        Reject(first.Snapshot with { RegistrationVersion = null }, "snapshot/registration");
        Reject(first.Snapshot with { RegistrationFingerprint = null }, "snapshot/registration");
        RejectFirm(witness with { RegisteredEconomyId = null });
        RejectFirm(witness with { RegistrationSource = null });
        RejectFirm(witness with { RegisteredEconomyId = "bad-code" });

        CheckFallback(firstRequest, first);
        CheckFallback(laterRequest, later);
        var legacy = Generate(1980, Seed, rulesVersion: WorldAnnualEngine.LegacyRulesVersion);
        Require(AnnualSnapshotHash(ProjectLegacyAnnualSnapshot(legacy.Snapshot)) == Legacy1980Hash,
            "V1 without a registry preserves its original economic baseline");
        RoundTrip(legacy, absent: true);
        GD.Print($"ATLAS_YEAR REGISTRATION_LEGACY_NO_REGISTRY rules={legacy.RulesVersion} snapshot={legacy.SnapshotHash} readWrite=true");
        GD.Print($"ATLAS_YEAR REGISTRATION comparableFirms={first.Snapshot.Firms.Length} fingerprint={registry.Fingerprint} replay=true");
        return (first, later, latest);

        static (DateOnly Founded, string Economy, string Source) Evidence(WorldAnnualFirm firm) =>
            (firm.FoundedOn, firm.RegisteredEconomyId, firm.RegistrationSource);

        void RejectFirm(WorldAnnualFirm broken) => Reject(first.Snapshot with
        {
            Firms = first.Snapshot.Firms.Select(firm => firm.Id == witness.Id ? broken : firm).ToArray()
        }, $"firms/{witness.Id}/registration");

        void Reject(WorldAnnualSnapshot broken, string path)
        {
            try { WorldAnnualEngine.Validate(first with { Snapshot = broken, SnapshotHash = AnnualSnapshotHash(broken) }); }
            catch (InvalidDataException error) when (error.Message.Contains(path, StringComparison.Ordinal)) { return; }
            throw new InvalidOperationException($"invalid registration accepted at {path}");
        }

        static void CheckFallback(WorldAnnualRequest request, WorldAnnualCandidate current)
        {
            var parser = typeof(WorldAnnualRegistration).GetMethod("Parse", BindingFlags.Static | BindingFlags.NonPublic);
            string emptyRoster = JsonSerializer.Serialize(new { SchemaVersion = 1, Entries = Array.Empty<object>() });
            var empty = (WorldAnnualRegistration)parser.Invoke(null, [emptyRoster]);
            RejectRegistry(null, "missing");
            RejectRegistry(empty, "empty");

            void RejectRegistry(WorldAnnualRegistration registration, string label)
            {
                try { WorldAnnualEngine.GenerateOpening(request with { Registration = registration }); }
                catch (InvalidDataException error) when (error.Message.Contains("registration", StringComparison.OrdinalIgnoreCase))
                {
                    GD.Print($"ATLAS_YEAR REGISTRATION_REJECTED year={request.StartYear} registry={label} original={current.GenerationId}");
                    return;
                }
                throw new InvalidOperationException($"{request.StartYear} V2 accepted a {label} registry");
            }
        }

        static void RoundTrip(WorldAnnualCandidate candidate, bool absent)
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(WorldAnnualHistoryState.From(candidate));
            var loaded = JsonSerializer.Deserialize<WorldAnnualHistoryState>(bytes);
            loaded.Validate(candidate.Cutoff.Year, 0);
            Require(bytes.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(loaded)) && loaded.SnapshotHash == candidate.SnapshotHash &&
                loaded.RulesVersion == candidate.RulesVersion && loaded.GenerationId == candidate.GenerationId,
                $"{candidate.Cutoff.Year} registration save preserves its frozen data on read and write");
            if (!absent) return;
            using var document = JsonDocument.Parse(bytes);
            var snapshot = document.RootElement.GetProperty("Snapshot");
            Require(loaded.Snapshot.RegistrationVersion == null && loaded.Snapshot.RegistrationFingerprint == null &&
                loaded.Snapshot.Firms.All(firm => firm.RegisteredEconomyId == null && firm.RegistrationSource == null) &&
                !snapshot.TryGetProperty(nameof(WorldAnnualSnapshot.RegistrationVersion), out _) &&
                !snapshot.TryGetProperty(nameof(WorldAnnualSnapshot.RegistrationFingerprint), out _) &&
                snapshot.GetProperty("Firms").EnumerateArray().All(firm =>
                    !firm.TryGetProperty(nameof(WorldAnnualFirm.RegisteredEconomyId), out _) &&
                    !firm.TryGetProperty(nameof(WorldAnnualFirm.RegistrationSource), out _)),
                "V1 saves keep all registration fields absent and deserialize them as null");
        }
    }

    private static void CheckAnnualV2()
    {
        var (early, middle, latest) = CheckHistoricalRegistration(AnnualV2);
        CheckAnnualInputIdentity();
        var replay = Generate(2000, Seed, parallel: true, rulesVersion: AnnualV2);
        Require(latest.RulesVersion == AnnualV2 && latest.GenerationId == replay.GenerationId &&
            latest.SnapshotHash == replay.SnapshotHash && latest.YearHashes.SequenceEqual(replay.YearHashes) &&
            middle.YearHashes.SequenceEqual(latest.YearHashes.Take(middle.Years.Length)), "V2 replay and cutoff prefixes are stable");
        Require(middle.Snapshot.Firms.Length > early.Snapshot.Firms.Length && latest.Snapshot.Firms.Length > middle.Snapshot.Firms.Length &&
            latest.Snapshot.Firms.Any(firm => firm.Active && firm.FoundedOn.Year >= middle.Cutoff.Year) &&
            latest.Snapshot.Firms.Select(firm => firm.RegisteredEconomyId).Distinct().Count() > 1,
            "V2 admits new operating companies across cutoff years and country markets");
        foreach (var candidate in new[] { early, middle, latest })
        {
            var snapshot = candidate.Snapshot;
            var computers = snapshot.Products.Where(product => product.Kind == WorldAnnualProductKind.Computer).ToArray();
            long produced = computers.Sum(product => product.Produced);
            long sold = computers.Sum(product => product.Stocks.Sum(stock => stock.SoldToDate));
            long household = computers.Sum(product => product.Stocks.Sum(stock => stock.ActiveUnits + stock.RetiredUnits));
            long institutional = computers.Sum(product => product.Stocks.Sum(stock => stock.InstitutionalUnits + stock.InstitutionalRetired));
            Require(household + institutional == sold, $"V2 {candidate.Cutoff.Year} computer sales split reconciles");
            Require(snapshot.Regions.Sum(region => region.ActiveFirms) == snapshot.Firms.Count(firm => firm.Active) &&
                snapshot.Firms.Sum(firm => firm.Cash) + snapshot.ExternalAccounts.Sum(account => account.NetCash) == 0m,
                $"V2 {candidate.Cutoff.Year} operating firm count and boundary cash balance");
            decimal productionCost = snapshot.Products.Sum(product => product.UnitCost * product.Produced);
            Require(productionCost == snapshot.ExternalAccounts.Where(account => account.Id.StartsWith("external/materials/", StringComparison.Ordinal))
                .Sum(account => account.NetCash), $"V2 {candidate.Cutoff.Year} every produced unit is paid for in the materials ledger");
            var inventory = snapshot.Products.ToLookup(product => product.CompanyId, StringComparer.Ordinal);
            foreach (var firm in snapshot.Firms)
            {
                decimal stockCost = inventory[firm.Id].Sum(product => product.UnitCost * product.Stocks.Sum(stock => stock.OnHand + stock.InTransit));
                Require(firm.InventoryCost == stockCost && firm.Cash + firm.FixedAssets + firm.Receivables + stockCost == firm.Payables + firm.Debt + firm.Equity,
                    $"V2 {candidate.Cutoff.Year} inventory cost and balance sheet for {firm.Id}");
            }
            foreach (var product in snapshot.Products)
                Require(product.Produced == product.Scrapped + product.Stocks.Sum(stock => stock.OnHand + stock.InTransit + stock.SoldToDate) &&
                    product.Stocks.All(stock => stock.SoldToDate == stock.ActiveUnits + stock.RetiredUnits + stock.InstitutionalUnits + stock.InstitutionalRetired),
                    $"V2 {candidate.Cutoff.Year} production reconciles with sales, disposal and inventory for {product.Id}");
            Require(sold == candidate.Years.Sum(year => year.Regions.Sum(region => region.HardwareSales)),
                $"V2 {candidate.Cutoff.Year} lifetime computer sales reconcile to annual deliveries");
            GD.Print($"ATLAS_YEAR V2_LEDGER cutoff={candidate.Cutoff.Year} firms={snapshot.Firms.Length} " +
                $"active={snapshot.Firms.Count(firm => firm.Active)} computersProduced={produced} computersSold={sold} " +
                $"householdComputers={household} institutionalComputers={institutional} materials={productionCost} cashBalanced=true");
        }
        var householdWitness = latest.Snapshot.Products.Where(product => product.Kind == WorldAnnualProductKind.Computer &&
            product.FirstHouseholdDeliveryOn.HasValue && product.Stocks.Any(stock => stock.ActiveUnits + stock.RetiredUnits > 0))
            .OrderBy(product => product.FirstHouseholdDeliveryOn).ThenBy(product => product.Id, StringComparer.Ordinal).FirstOrDefault();
        if (householdWitness == null)
            GD.Print("ATLAS_YEAR V2_MISSING householdComputerDelivery: no computer has a household delivery date and positive household holdings");
        else
        {
            Require(householdWitness.Produced > 0 && householdWitness.FirstHouseholdDeliveryOn >= householdWitness.ReleasedOn &&
                householdWitness.FirstHouseholdDeliveryOn < latest.Cutoff, "first household computer delivery has valid production and dating");
            long units = householdWitness.Stocks.Sum(stock => stock.ActiveUnits + stock.RetiredUnits);
            GD.Print($"ATLAS_YEAR V2_HOUSEHOLD_FIRST product={householdWitness.Id} delivered={householdWitness.FirstHouseholdDeliveryOn:yyyy-MM-dd} householdUnitsToCutoff={units}");
        }
        bool paid = CheckV2ProcurementPayment(WorldAnnualEngine.Prepare(latest.Cutoff.Year, Seed, rulesVersion: AnnualV2), latest);
        Require(householdWitness != null && paid,
            $"V2 required evidence missing: householdComputerDelivery={householdWitness == null} institutionalComputerPayment={ !paid}");
    }

    private static void CheckAnnualInputIdentity()
    {
        var request = WorldAnnualEngine.Prepare(1980, Seed, rulesVersion: AnnualV2);
        var baseline = WorldAnnualEngine.GenerateOpening(request);
        const string rosterPath = "res://data/annual_registry/annual_registration.json";
        var roster = JsonNode.Parse(Godot.FileAccess.GetFileAsString(rosterPath)).AsObject();
        var entries = roster["Entries"].AsArray();
        var row = entries.First(entry => entry["EconomyId"].GetValue<string>() == "USA");
        row["SourceId"] = row["SourceId"].GetValue<string>() + "/atlas-variant";
        var parser = typeof(WorldAnnualRegistration).GetMethod("Parse", BindingFlags.Static | BindingFlags.NonPublic);
        var rosterVariant = (WorldAnnualRegistration)parser.Invoke(null, [roster.ToJsonString()]);
        rosterVariant.PrepareIndustryInputs();
        Require(rosterVariant.Fingerprint != request.Registration.Fingerprint &&
            rosterVariant.IndustryFingerprint == request.Registration.IndustryFingerprint, "roster-only variant isolates registration evidence");
        var capital = request.Registration.WithIndustryInputs((year, economy, investment, workforce) =>
            (year == WorldAnnualEngine.FirstYear && economy == "USA" ? investment == 0m ? .1m : 0m : investment, workforce));
        var labor = request.Registration.WithIndustryInputs((year, economy, investment, workforce) =>
            (investment, year == WorldAnnualEngine.FirstYear && economy == "USA" ? workforce + 1 : workforce));
        var ids = new HashSet<string>(StringComparer.Ordinal) { baseline.GenerationId };
        var inputs = new HashSet<string>(StringComparer.Ordinal) { baseline.DataFingerprint };
        foreach (var (name, registry) in new[] { ("roster", rosterVariant), ("investment", capital), ("workforce", labor) })
        {
            var changed = request with { Registration = registry };
            var result = WorldAnnualEngine.GenerateOpening(changed);
            var replay = Task.Run(() => WorldAnnualEngine.GenerateOpening(changed)).GetAwaiter().GetResult();
            Require(ids.Add(result.GenerationId) && inputs.Add(result.DataFingerprint) &&
                result.WorldSeed == baseline.WorldSeed && result.Cutoff == baseline.Cutoff && result.RulesVersion == baseline.RulesVersion &&
                result.GenerationId == replay.GenerationId && result.DataFingerprint == replay.DataFingerprint &&
                result.SnapshotHash == replay.SnapshotHash && result.YearHashes.SequenceEqual(replay.YearHashes),
                $"V2 {name} changes world identity and replays the actual variant inputs");
            GD.Print($"ATLAS_YEAR V2_INPUT_ID variant={name} baseline={baseline.GenerationId} generation={result.GenerationId} data={result.DataFingerprint}");
        }
        var legacyRequest = WorldAnnualEngine.Prepare(1980, Seed, rulesVersion: WorldAnnualEngine.LegacyRulesVersion);
        var legacy = WorldAnnualEngine.GenerateOpening(legacyRequest);
        var legacyReplay = WorldAnnualEngine.GenerateOpening(legacyRequest with { Registration = labor });
        Require(legacy.GenerationId == legacyReplay.GenerationId && legacy.DataFingerprint == legacyReplay.DataFingerprint &&
            legacy.SnapshotHash == legacyReplay.SnapshotHash && legacy.YearHashes.SequenceEqual(legacyReplay.YearHashes) &&
            AnnualSnapshotHash(ProjectLegacyAnnualSnapshot(legacy.Snapshot)) == Legacy1980Hash,
            "V1 ignores V2 registry inputs and preserves the frozen economic baseline");
    }

    private static bool CheckV2ProcurementPayment(WorldAnnualRequest request, WorldAnnualCandidate expected)
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(WorldAnnualEngine).GetNestedType("Simulation", BindingFlags.NonPublic);
        var simulation = type.GetConstructor(members, null, [typeof(WorldAnnualRequest)], null).Invoke([request]);
        var start = type.GetMethod("StartYear", members);
        var decide = type.GetMethod("Decide", members);
        var settle = type.GetMethod("Settle", members);
        var close = type.GetMethod("CloseYear", members);
        var queue = (PriorityQueue<WorldAnnualEvent, WorldAnnualEvent>)type.GetField("events", members).GetValue(simulation);
        var contracts = (Dictionary<string, WorldAnnualContract>)type.GetField("contracts", members).GetValue(simulation);
        var firms = (Dictionary<string, WorldAnnualFirm>)type.GetField("firms", members).GetValue(simulation);
        var products = (Dictionary<string, WorldAnnualProduct>)type.GetField("products", members).GetValue(simulation);
        var accounts = (Dictionary<string, WorldAnnualExternalAccount>)type.GetField("accounts", members).GetValue(simulation);
        var entryCapital = Ledger<Dictionary<string, decimal>>("committedEntryCapital");
        var entryDemand = Ledger<Dictionary<(string Economy, string Industry), decimal>>("committedEntryDemand");
        var service = Ledger<Dictionary<string, DateOnly>>("serviceDelivery");
        var work = Ledger<Dictionary<string, decimal>>("productionWork");
        var workUsed = Ledger<Dictionary<string, decimal>>("usedProductionWork");
        var skuOrders = Ledger<Dictionary<(string Product, string Region, bool Institutional), long>>("committedIndustryOrders");
        var institutionalOrders = Ledger<Dictionary<string, long>>("committedInstitutionHardware");
        var environments = request.Inputs.Environments.ToDictionary(row => (row.Year, row.RegionId));
        var januaryCapital = entryCapital.ToArray();
        var januaryDemand = entryDemand.ToArray();
        WorldAnnualContract[] carry = [];
        Dictionary<(string ProductId, string RegionId), long> carriedSales = new();
        int serviceWitnesses = 0, multiSkuWitnesses = 0, crossYearWitnesses = 0;
        bool observed = false;
        int sharedPaymentDates = 0;
        for (int year = WorldAnnualEngine.FirstYear; year < request.StartYear; year++)
        {
            start.Invoke(simulation, [year]);
            decide.Invoke(simulation, [year, CancellationToken.None]);
            if (year == WorldAnnualEngine.FirstYear)
            {
                var firstYear = firms.Values.Where(firm => firm.FoundedOn.Year == year).ToArray();
                Require(januaryCapital.All(row => entryCapital.GetValueOrDefault(row.Key) >= row.Value) &&
                    januaryDemand.All(row => entryDemand.GetValueOrDefault(row.Key) >= row.Value) &&
                    firstYear.GroupBy(firm => firm.RegisteredEconomyId).All(group =>
                        group.Sum(firm => firm.PaidInCapital) == entryCapital.GetValueOrDefault(group.Key)) &&
                    entryDemand.Values.Sum() == entryCapital.Values.Sum(),
                    "January and March entrant allocations share the first year capital and demand commitments");
                GD.Print($"ATLAS_YEAR V2_ENTRY year={year} januaryCapital={januaryCapital.Sum(row => row.Value)} marchIncrement={entryCapital.Values.Sum() - januaryCapital.Sum(row => row.Value)}");
            }
            var planning = new DateOnly(year, 3, 1);
            int productionDays = new DateOnly(year, 11, 1).DayNumber - planning.DayNumber;
            foreach (var (firmId, serviceEnd) in service)
            {
                int serviceDays = serviceEnd.DayNumber - planning.DayNumber;
                decimal capacity = Math.Max(0m, work.GetValueOrDefault(firmId) - (decimal)serviceDays / productionDays);
                Require(serviceDays > 0 && serviceDays <= productionDays && workUsed.GetValueOrDefault(firmId) <= capacity + .00000001m,
                    $"{year}/{firmId} factory labor excludes staff time reserved through service delivery");
                if (workUsed.GetValueOrDefault(firmId) > 0) serviceWitnesses++;
            }
            foreach (var (region, units) in institutionalOrders)
            {
                var market = environments[(year, region)];
                var hardware = skuOrders.Where(row => row.Key.Region == region && row.Key.Institutional &&
                    products[row.Key.Product].Kind == WorldAnnualProductKind.Computer).ToArray();
                long cap = (long)decimal.Floor(market.Population * Math.Clamp(market.InstitutionalCapacity, 1m, 400m) / 1_400_000m);
                Require(units == hardware.Sum(row => row.Value) && units <= cap,
                    $"{year}/{region} all institutional computer SKUs share one annual unit ceiling");
                if (hardware.Length > 1) multiSkuWitnesses++;
            }
            var end = new DateOnly(year, 12, 31);
            // Read the live production queue. A date with a single posting lets us attribute both cash movements to one contract.
            while (!observed && queue.TryPeek(out var item, out _) && item.DueOn <= end)
            {
                bool isolated = queue.UnorderedItems.Count(row => row.Element.DueOn == item.DueOn) == 1;
                if (!isolated && queue.UnorderedItems.Any(row => row.Element.DueOn == item.DueOn &&
                    row.Element.Kind == WorldAnnualEventKind.Payment &&
                    contracts.TryGetValue(row.Element.ContractId, out var candidate) && candidate.Institutional &&
                    candidate.ProductId != null && products[candidate.ProductId].Kind == WorldAnnualProductKind.Computer))
                    sharedPaymentDates++;
                if (!isolated || item.Kind != WorldAnnualEventKind.Payment || !contracts.TryGetValue(item.ContractId, out var order) ||
                    !order.Institutional || order.ProductId == null || products[order.ProductId].Kind != WorldAnnualProductKind.Computer)
                {
                    settle.Invoke(simulation, [item.DueOn, CancellationToken.None]);
                    continue;
                }
                var buyerBefore = accounts[order.BuyerId];
                var sellerBefore = firms[order.SellerId];
                string customs = $"external/customs/{order.RegionId}";
                decimal customsBefore = accounts.GetValueOrDefault(customs)?.NetCash ?? 0m;
                decimal levy = order.OriginRegionId == order.RegionId ? 0m : order.Total - order.Quantity * products[order.ProductId].UnitPrice;
                Require(order.Delivered == order.Quantity && order.Quantity > 0 && order.Paid == 0 && order.Total > levy &&
                    order.BuyerId == $"external/institutions/{order.RegionId}", $"unpaid delivered procurement {order.Id}");
                settle.Invoke(simulation, [item.DueOn, CancellationToken.None]);
                var buyerAfter = accounts[order.BuyerId];
                var sellerAfter = firms[order.SellerId];
                decimal cashOut = buyerBefore.NetCash - buyerAfter.NetCash;
                decimal cashIn = sellerAfter.Cash - sellerBefore.Cash;
                decimal customsIn = (accounts.GetValueOrDefault(customs)?.NetCash ?? 0m) - customsBefore;
                Require(!contracts.ContainsKey(order.Id) && cashOut == order.Total && cashIn == order.Total - levy &&
                    customsIn == levy && cashOut == cashIn + customsIn &&
                    buyerBefore.Payables - buyerAfter.Payables == order.Total && sellerBefore.Receivables - sellerAfter.Receivables == order.Total,
                    $"institutional procurement {order.Id} matches buyer payment, seller cash receipt, and payable/receivable discharge");
                GD.Print(FormattableString.Invariant($"ATLAS_YEAR V2_PROCUREMENT_PAID order={order.Id} buyer={order.BuyerId} seller={order.SellerId} units={order.Quantity} delivered={order.DeliverOn:yyyy-MM-dd} paid={item.DueOn:yyyy-MM-dd} buyerCashOut={cashOut} sellerCashIn={cashIn} customs={customsIn}"));
                observed = true;
            }
            settle.Invoke(simulation, [end, CancellationToken.None]);
            var snapshot = (WorldAnnualSnapshot)close.Invoke(simulation, [year]);
            foreach (var order in carry)
            {
                Require(!contracts.ContainsKey(order.Id) && !snapshot.PendingEvents.Any(item => item.ContractId == order.Id),
                    $"cross-year computer order {order.Id} completes delivery and payment by the following close");
                crossYearWitnesses++;
            }
            foreach (var group in carry.Where(order => order.Delivered == 0).GroupBy(order => (order.ProductId, order.RegionId)))
            {
                var stock = products[group.Key.ProductId].Stocks.Single(row => row.RegionId == group.Key.RegionId);
                Require(stock.SoldToDate - carriedSales[group.Key] >= group.Sum(order => order.Quantity),
                    $"{year}/{group.Key.ProductId} cross-year shipment reaches cumulative customer deliveries");
            }
            carry = snapshot.Contracts.Where(order => order.ProductId != null &&
                products[order.ProductId].Kind == WorldAnnualProductKind.Computer && order.PayOn.Year == year + 1).ToArray();
            carriedSales.Clear();
            foreach (var group in carry.GroupBy(order => (order.ProductId, order.RegionId)))
            {
                var stock = products[group.Key.ProductId].Stocks.Single(row => row.RegionId == group.Key.RegionId);
                carriedSales.Add(group.Key, stock.SoldToDate);
                Require(group.Where(order => order.Delivered == 0 && order.OriginRegionId == order.RegionId).Sum(order => order.Quantity) <= stock.Locked &&
                    group.Where(order => order.Delivered == 0 && order.OriginRegionId != order.RegionId).Sum(order => order.Quantity) <= stock.InTransit,
                    $"{year}/{group.Key.ProductId} undelivered cross-year units remain reserved at close");
            }
            foreach (var group in carry.Where(order => order.Delivered > 0).GroupBy(order => order.SellerId))
                Require(group.Sum(order => order.Total) <= firms[group.Key].Receivables, $"{year}/{group.Key} unpaid cross-year sales remain receivable");
            foreach (var group in carry.Where(order => order.Delivered > 0).GroupBy(order => order.BuyerId))
                Require(group.Sum(order => order.Total) <= accounts[group.Key].Payables, $"{year}/{group.Key} unpaid cross-year purchases remain payable");
            Require(AnnualSnapshotHash(snapshot) == expected.Years[year - WorldAnnualEngine.FirstYear].Hash,
                $"procurement observation replays the same V2 history for {year}");
        }
        if (!observed)
            GD.Print($"ATLAS_YEAR V2_MISSING institutionalComputerPayment: no isolated year-end procurement posting; sharedPaymentDates={sharedPaymentDates}");
        GD.Print($"ATLAS_YEAR V2_LEDGER_WITNESSES serviceAndProduction={serviceWitnesses} multiSkuInstitutional={multiSkuWitnesses} crossYearCompleted={crossYearWitnesses}");
        return observed;

        T Ledger<T>(string field) => (T)type.GetField(field, members).GetValue(simulation);
    }

    private static void CheckMatrix()
    {
        Require(WorldOpening.Years.SequenceEqual(Years), "eight supported opening years");
        try
        {
            WorldAnnualEngine.Prepare(1976, Seed);
            throw new InvalidOperationException("1976 unexpectedly accepted as a founding year");
        }
        catch (ArgumentOutOfRangeException error) when (error.ParamName == "startYear") { }

        var full = Generate(2030, Seed);
        foreach (int year in Years)
        {
            var candidate = year == 2030 ? full : Generate(year, Seed);
            Require(candidate.YearHashes.SequenceEqual(full.YearHashes.Take(year - 1960)), $"common annual prefix {year}");
            GD.Print($"ATLAS_YEAR MATRIX {year} steps={candidate.Years.Length} firms={candidate.Snapshot.Firms.Length} " +
                $"products={candidate.Snapshot.Products.Length} pending={candidate.Snapshot.PendingEvents.Length} " +
                $"hash={candidate.SnapshotHash}");
        }
        var replay = Generate(2030, Seed, parallel: true);
        Require(replay.GenerationId == full.GenerationId && replay.SnapshotHash == full.SnapshotHash &&
            replay.YearHashes.SequenceEqual(full.YearHashes), "worker replay identity");
        var other = Generate(2030, OtherSeed);
        Require(other.DataFingerprint == full.DataFingerprint && other.GenerationId != full.GenerationId &&
            other.SnapshotHash != full.SnapshotHash, "seed changes simulation but preserves external inputs");
        Require(full.Years.Zip(other.Years).All(pair => pair.First.Regions.Zip(pair.Second.Regions).All(r =>
            r.First.RegionId == r.Second.RegionId && r.First.Population == r.Second.Population &&
            r.First.IncomePerConsumer == r.Second.IncomePerConsumer)), "seed-independent macro population and income");
        Require(!full.Snapshot.Products.Select(p => (p.Id, p.ReleasedOn)).SequenceEqual(
            other.Snapshot.Products.Select(p => (p.Id, p.ReleasedOn))), "different seed produces different product routes");
        Require(!full.Snapshot.Technologies.Select(t => (t.TechId, t.CompanyId, t.AcquiredOn)).SequenceEqual(
            other.Snapshot.Technologies.Select(t => (t.TechId, t.CompanyId, t.AcquiredOn))), "different seed produces different technology routes");
        var sample = full.Years.Single(row => row.Year == 1976);
        Require(sample.Regions.Length == 16 && sample.Regions.All(row => row.Population > 0), "1976 annual observation");
        GD.Print($"ATLAS_YEAR YEAR 1976 regions={sample.Regions.Length} hash={sample.Hash} observation={sample.ObservationHash}");
        GD.Print($"ATLAS_YEAR SEEDS {Seed}={full.SnapshotHash} {OtherSeed}={other.SnapshotHash} sharedData={full.DataFingerprint}");

        using var cancellation = new CancellationTokenSource();
        var request = WorldAnnualEngine.Prepare(2000, Seed);
        try
        {
            WorldAnnualEngine.GenerateOpening(request, value =>
            {
                if (value.Stage == WorldAnnualStage.Closed && value.CompletedYears == 3) cancellation.Cancel();
            }, cancellation.Token);
            throw new InvalidOperationException("Canceled run returned a candidate");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        var retry = Generate(2000, Seed);
        Require(retry.YearHashes.SequenceEqual(full.YearHashes.Take(40)), "same-seed retry after cancellation");
        GD.Print($"ATLAS_YEAR RETRY canceledAfterYears=3 retryHash={retry.SnapshotHash}");
    }

    private static void CheckReference(ulong seed)
    {
        var full = Generate(2030, seed);
        int count = 0;
        GD.Print($"ATLAS_YEAR REFERENCE_INPUT seed={seed} data={full.DataFingerprint} snapshot={full.SnapshotHash}");
        GD.Print("ATLAS_YEAR REFERENCE_COLUMNS year,region,careerPopulation,referencePopulation,careerComputerUsers,referenceComputerUsers,careerPct,referencePct,installedUnits,institutionalUnits,computerUnitsProduced,hardwareUnitsSold,gameReleases,gameUnitsSold");
        foreach (var (year, before, after) in YearlyProductionSnapshots(WorldAnnualEngine.Prepare(2030, seed)))
        {
            var regions = full.Years.Single(row => row.Year == year).Regions;
            Require(regions.Length == 16 && regions.Select(region => region.RegionId).Distinct().Count() == 16,
                $"16 distinct regions {year}");
            Require(after.Regions.SequenceEqual(regions), $"production replay matches annual result {year}");
            var priorProduction = before.Products.ToDictionary(p => p.Id, p => p.Produced, StringComparer.Ordinal);
            var offices = after.Firms.ToDictionary(f => f.Id, f => f.RegionId, StringComparer.Ordinal);
            var production = after.Products.Where(p => p.Kind == WorldAnnualProductKind.Computer)
                .GroupBy(p => offices[p.CompanyId], StringComparer.Ordinal).ToDictionary(group => group.Key,
                    group => group.Sum(p => p.Produced - priorProduction.GetValueOrDefault(p.Id)), StringComparer.Ordinal);
            foreach (var region in regions)
            {
                var reference = WorldOpening.ReadRegionalUsers(year, region.RegionId);
                Require(reference?.Population?.Value > 0 && reference.ComputerUsers != null && region.Population > 0,
                    $"historical reference {year}/{region.RegionId}");
                Require(production.GetValueOrDefault(region.RegionId) >= 0, $"nonnegative annual production {year}/{region.RegionId}");
                double careerPct = 100.0 * region.ComputerUsers / region.Population;
                double referencePct = 100.0 * reference.ComputerUsers.Value / reference.Population.Value;
                GD.Print(FormattableString.Invariant($"ATLAS_YEAR REFERENCE {year},{region.RegionId},{region.Population},{reference.Population.Value:F0},{region.ComputerUsers},{reference.ComputerUsers.Value:F0},{careerPct:F6},{referencePct:F6},{region.InstalledComputers},{region.InstitutionalComputers},{production.GetValueOrDefault(region.RegionId)},{region.HardwareSales},{region.GameReleases},{region.GameSales}"));
                count++;
            }
        }
        Require(count == 48, "48 regional reference rows");
        GD.Print($"ATLAS_YEAR REFERENCE_COUNT {count}");
    }

    private static IEnumerable<(int Year, WorldAnnualSnapshot Before, WorldAnnualSnapshot After)> YearlyProductionSnapshots(WorldAnnualRequest request)
    {
        // Production counters are retained on products, outside the public annual regional rows.
        // Invoke the same production engine stages so this audit can read consecutive year-end counters.
        const BindingFlags methods = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(WorldAnnualEngine).GetNestedType("Simulation", BindingFlags.NonPublic);
        var simulation = type.GetConstructor(methods, null, [typeof(WorldAnnualRequest)], null).Invoke([request]);
        var start = type.GetMethod("StartYear", methods);
        var decide = type.GetMethod("Decide", methods);
        var settle = type.GetMethod("Settle", methods);
        var close = type.GetMethod("CloseYear", methods);
        WorldAnnualSnapshot prior = null;
        for (int year = 1960; year <= 2020; year++)
        {
            start.Invoke(simulation, [year]);
            decide.Invoke(simulation, [year, CancellationToken.None]);
            settle.Invoke(simulation, [new DateOnly(year, 12, 31), CancellationToken.None]);
            var current = (WorldAnnualSnapshot)close.Invoke(simulation, [year]);
            if (year is 1980 or 2000 or 2020) yield return (year, prior, current);
            prior = current;
        }
    }

    private static WorldAnnualCandidate Generate(int year, ulong seed, bool parallel = false, string rulesVersion = WorldAnnualEngine.RulesVersion)
    {
        var request = WorldAnnualEngine.Prepare(year, seed, rulesVersion: rulesVersion);
        var progress = new List<WorldAnnualProgress>();
        var result = parallel
            ? Task.Run(() => WorldAnnualEngine.GenerateOpening(request, progress.Add)).GetAwaiter().GetResult()
            : WorldAnnualEngine.GenerateOpening(request, progress.Add);
        int steps = year - 1960;
        Require(result.Cutoff == new DateOnly(year, 1, 1) && result.Snapshot.ClosedThrough == result.Cutoff.AddDays(-1),
            $"opening cutoff {year}");
        Require(result.Years.Select(r => r.Year).SequenceEqual(Enumerable.Range(1960, steps)), $"closed year range {year}");
        Require(progress.Count == 4 * steps + 1 && progress[^1] == new WorldAnnualProgress(WorldAnnualStage.Validation, year, steps, steps),
            $"progress validation {year}");
        var expectedStages = new[] { WorldAnnualStage.Environment, WorldAnnualStage.Decisions, WorldAnnualStage.Settlement, WorldAnnualStage.Closed };
        for (int i = 0; i < steps; i++)
            for (int stage = 0; stage < expectedStages.Length; stage++)
                Require(progress[4 * i + stage] == new WorldAnnualProgress(expectedStages[stage], 1960 + i,
                    stage == 3 ? i + 1 : i, steps), $"chronological stage {1960 + i}/{stage}");
        return result;
    }

    private static void Measure(int year, int count)
    {
        Require(count >= 1, "performance count must be positive");
        using var process = Process.GetCurrentProcess();
        var elapsed = Stopwatch.StartNew();
        var request = WorldAnnualEngine.Prepare(year, Seed);
        double prepare = elapsed.Elapsed.TotalMilliseconds;
        elapsed.Restart();
        var cold = WorldAnnualEngine.GenerateOpening(request);
        double coldMs = elapsed.Elapsed.TotalMilliseconds;
        var timings = new double[count];
        process.Refresh();
        long afterCold = process.WorkingSet64;
        for (int i = 0; i < count; i++)
        {
            elapsed.Restart();
            var warm = WorldAnnualEngine.GenerateOpening(request);
            timings[i] = elapsed.Elapsed.TotalMilliseconds;
            Require(warm.SnapshotHash == cold.SnapshotHash, $"perf replay {year}/{i}");
        }
        Array.Sort(timings);
        var series = JsonSerializer.SerializeToUtf8Bytes(cold.Years);
        using var compressed = new MemoryStream();
        using (var gzip = new GZipStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) gzip.Write(series);
        process.Refresh();
        GD.Print(FormattableString.Invariant($"ATLAS_YEAR PERF year={year} seed={Seed} coldPrepareMs={prepare:F1} coldGenerateMs={coldMs:F1} warmN={count} warmP50Ms={timings[(count - 1) / 2]:F1} warmP95Ms={timings[(int)Math.Ceiling(count * .95) - 1]:F1} peakProcessBytes={process.PeakWorkingSet64} afterColdProcessBytes={afterCold} annualRowsBytes={series.Length} annualRowsGzipBytes={compressed.Length} snapshotBytes={JsonSerializer.SerializeToUtf8Bytes(cold.Snapshot).Length}"));
    }

    private async Task CheckCareer(int year, ulong seed, int language, bool checkYearEnd = false, bool checkPublicRights = false,
        bool checkClassificationHandoff = false, string rulesVersion = WorldAnnualEngine.RulesVersion)
    {
        var expected = Generate(year, seed, rulesVersion: rulesVersion);
        var (game, economy, bootMs) = await BootCareer(year, seed, language, expected,
            injectOpening: rulesVersion != WorldAnnualEngine.RulesVersion);
        if (checkClassificationHandoff)
        {
            await CheckClassificationHandoff(game, expected);
            return;
        }
        if (checkPublicRights)
        {
            await CheckOpeningPublicRights(game, expected);
            return;
        }
        await CheckCareerReplay(game, expected, economy, bootMs, language, checkYearEnd);
    }

    private async Task<(GameManager Game, string Economy, double BootMs)> BootCareer(int year, ulong seed, int language,
        WorldAnnualCandidate expected, bool injectOpening = false, bool historical = false)
    {
        GlobalSettings.NewGame = true;
        GlobalSettings.LoadGame = false;
        GlobalSettings.IndustryCareerStarted = true;
        GlobalSettings.TutorialCompleted = true;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        Loc.SetLang(language);
        GD.Seed(seed);
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        GameManager.PendingHistoricalOpening = historical;
        if (injectOpening)
            typeof(GameManager).GetField("_preparedAnnualOpening", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(game, WorldAnnualHistoryState.From(expected));
        game.SetIndustryReplaySeed(seed);
        var opening = WorldOpening.For(year);
        string economy = language == 0 ? "JPN" : "USA";
        string region = EconomicRegionCatalog.ForEconomy(economy);
        game.SetCareerOpening(year, region, opening.Area(region).StandardCash, economy);
        game.Founder.HasCreated = true;
        game.Founder.CompanyName = "Atlas Year QA";
        game.Paused = true;

        var timer = Stopwatch.StartNew();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        for (int frame = 0; frame < 240 && (historical ? !game.IsHistoricalOpening : game.AnnualHistory == null); frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        double bootMs = timer.Elapsed.TotalMilliseconds;
        Require(game.HasStudioClock && game.GameMonth == 0 && game.HomeEconomy == economy, "normal production scene at month zero");
        Require(game.IsHistoricalOpening == historical, "expected opening mode");
        if (historical) Require(game.AnnualHistory == null, "historical career has no annual simulation archive");
        else CheckIdentity(game, expected);
        game.SetStudioClockPaused(true);
        game.SetProcess(false);
        game.CloseAll();
        return (game, economy, bootMs);
    }

    private async Task CheckCareerReplay(GameManager game, WorldAnnualCandidate expected, string economy, double bootMs,
        int language, bool checkYearEnd)
    {
        int year = expected.Cutoff.Year;
        ulong seed = expected.WorldSeed;
        var slot = "user://atlas-year-start.json";
        var end = "user://atlas-year-month1.json";
        var replay = "user://atlas-year-month1-replay.json";
        RecordInitialSaveDiagnostics(game, year, seed);
        Require(game.ApplySaveSlot(slot, true), "save initial career");
        var atStart = Manifest(slot, -1);
        Require(atStart.Events.Length == 0, "initial career has no replayed prior events");
        if (checkYearEnd) CheckCarryover(slot, expected, 0);
        CheckIdentity(game, expected);
        Require(game.GameMonth == 0 && game.HomeEconomy == economy, "untouched opening at month zero");

        var timer = Stopwatch.StartNew();
        game.CloseIndustryHeadlessMonth();
        double closeMs = timer.Elapsed.TotalMilliseconds;
        Require(game.GameMonth == 1 && game.ApplySaveSlot(end, true), "save first settled month");
        var afterClose = Manifest(end, 1);
        var directCountries = AtlasCountryReplay.Capture(game, end, "direct");
        if (checkYearEnd) CheckCarryover(end, expected, 1);
        var pendingIds = expected.Snapshot.PendingEvents.Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        Require(afterClose.Identity == atStart.Identity && afterClose.Events.All(pendingIds.Contains), "frozen history and proper carryover events after first month");
        Require(game.ApplySaveSlot(slot, false), "restore month zero for deterministic first close");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        CheckIdentity(game, expected);
        Require(game.GameMonth == 0 && game.HomeEconomy == economy, "restore starting date and economy");
        game.CloseIndustryHeadlessMonth();
        Require(game.GameMonth == 1 && game.ApplySaveSlot(replay, true), "save replayed first month");
        var replayed = Manifest(replay, 1);
        Require(replayed.Identity == atStart.Identity && replayed.Events.SequenceEqual(afterClose.Events) &&
            replayed.AnnualLedger == afterClose.AnnualLedger, "first close produced the same annual handoff ledger after reload");
        AtlasCountryReplay.Compare(directCountries, AtlasCountryReplay.Capture(game, replay, "loaded-m0"));
        Require(game.ApplySaveSlot(end, false), "reload post-close career");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        CheckIdentity(game, expected);
        Require(game.GameMonth == 1, "restore first settled month");
        GD.Print(FormattableString.Invariant($"ATLAS_YEAR CAREER year={year} seed={seed} lang={language} economy={economy} bootMs={bootMs:F1} firstCloseMs={closeMs:F1} month=1 closedEvents={afterClose.Events.Length} initialSaveBytes={atStart.Bytes} generation={expected.GenerationId} hash={expected.SnapshotHash}"));
        if (checkYearEnd) await CheckFirstYearEnd(game, expected);
    }

    private async Task CheckClassificationHandoff(GameManager game, WorldAnnualCandidate expected)
    {
        const string currentSlot = "user://atlas-year-classification-current.json";
        const string legacySlot = "user://atlas-year-classification-legacy.json";
        const string resavedSlot = "user://atlas-year-classification-legacy-resaved.json";
        Require(game.ApplySaveSlot(currentSlot, true), "save classified 1980 career");
        var newRank = ReadRank(known: true);

        // Reconstruct the old annual payload from the same career and verify its frozen snapshot hash.
        using var current = SaveFileIO.Read(currentSlot);
        var root = JsonNode.Parse(current.RootElement.GetRawText()).AsObject();
        var campaign = root["industryCampaign"].AsObject();
        var history = campaign["AnnualHistory"].AsObject();
        var priorSnapshot = ProjectLegacyAnnualSnapshot(history["Snapshot"].Deserialize<WorldAnnualSnapshot>());
        history["Snapshot"] = JsonSerializer.SerializeToNode(priorSnapshot);
        string legacyHash = AnnualSnapshotHash(priorSnapshot);
        Require(legacyHash == Legacy1980Hash, "preclassification 1980 snapshot identity");
        history["SnapshotHash"] = legacyHash;
        campaign["AnnualHandoff"]["SnapshotHash"] = legacyHash;
        SaveFileIO.WriteAtomic(legacySlot, root.ToJsonString());
        Require(game.ApplySaveSlot(legacySlot, false), "production read of legacy annual career");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Require(game.GameMonth == 0 && game.AnnualHistory.RulesVersion == WorldAnnualEngine.LegacyRulesVersion &&
            game.AnnualHistory.SnapshotHash == legacyHash, "legacy annual rules and identity survive career load");
        var oldRank = ReadRank(known: false);
        Require(newRank.SequenceEqual(oldRank), "production sales chart preserves ranked identities and sales with unknown annual classification");
        Require(game.ApplySaveSlot(resavedSlot, true), "production resave of legacy annual career");
        using var resaved = SaveFileIO.Read(resavedSlot);
        var legacyHistory = resaved.RootElement.GetProperty("industryCampaign").GetProperty("AnnualHistory");
        var legacySnapshot = legacyHistory.GetProperty("Snapshot");
        Require(legacyHistory.GetProperty("SnapshotHash").GetString() == legacyHash &&
            !legacySnapshot.TryGetProperty(nameof(WorldAnnualSnapshot.RegistrationVersion), out _) &&
            !legacySnapshot.TryGetProperty(nameof(WorldAnnualSnapshot.RegistrationFingerprint), out _) &&
            legacySnapshot.GetProperty("Firms").EnumerateArray().All(firm =>
                !firm.TryGetProperty(nameof(WorldAnnualFirm.BinaryNameId), out _) &&
                !firm.TryGetProperty(nameof(WorldAnnualFirm.RegisteredEconomyId), out _) &&
                !firm.TryGetProperty(nameof(WorldAnnualFirm.RegistrationSource), out _)) &&
            legacySnapshot.GetProperty("Products").EnumerateArray().All(product =>
                !product.TryGetProperty(nameof(WorldAnnualProduct.Genre), out _) &&
                !product.TryGetProperty(nameof(WorldAnnualProduct.Theme), out _) &&
                !product.TryGetProperty(nameof(WorldAnnualProduct.ClassificationVersion), out _)), "legacy career resave omits post-baseline metadata");
        GD.Print($"ATLAS_YEAR CLASSIFICATION_HANDOFF rows={newRank.Length} sales={newRank.Sum(row => row.Sales)} " +
            $"classifiedAndUnknownSameRank=true ordinaryRpgFantasy=true legacyReadAndResave=true hash={legacyHash}");

        (string Brand, string Title, long Sales, int Score, int Month)[] ReadRank(bool known)
        {
            const string archiveWitness = "annual/EU/firm/003/product/002";
            const string archiveOwner = "annual/EU/firm/003";
            const int archiveSales = 23;
            var gamesByOwner = expected.Snapshot.Products.Where(product => product.Kind == WorldAnnualProductKind.Game)
                .ToLookup(product => product.CompanyId, StringComparer.Ordinal);
            var roster = game.GetNode<CompetitorAI>("CompetitorAI").Studios;
            var archive = game.CompetitorPopulationArchive();
            var activeRows = new List<(AIStudio Studio, AIStudio.AIGameRelease Work)>();
            var archiveRows = new List<(CompetitorClosure Closure, CompetitorLegacyWork Work)>();
            foreach (var firm in expected.Snapshot.Firms)
            {
                var products = gamesByOwner[firm.Id].OrderBy(product => product.ReleasedOn).ToArray();
                if (products.Length == 0) continue;
                int founded = GameManager.AnnualHandoffMonth(expected.Cutoff.Year, firm.FoundedOn);
                if (firm.Active)
                {
                    var studio = roster.Single(row => row.Name == firm.Name && row.FoundedMonth == founded);
                    Require(game.AnnualHandoffStudioKey(studio.Name) == firm.Id, $"active company retains annual ID {firm.Id}");
                    for (int i = 0; i < products.Length; i++)
                    {
                        var product = products[i];
                        string workId = CompetitorAI.IndustryStudioId(studio) + "/" + (i + 1).ToString(CultureInfo.InvariantCulture);
                        var work = studio.Releases.Single(row => CompetitorAI.GetRivalWorkId(studio, row) == workId);
                        CheckWork(product, work.Name, work.ReleaseMonth, work.Sales);
                        CheckClassification(game.ResolveGameClassification(studio, work), product, known);
                        activeRows.Add((studio, work));
                    }
                    continue;
                }

                int closed = GameManager.AnnualHandoffMonth(expected.Cutoff.Year, firm.ExitedOn.Value);
                var closure = archive.Single(row => row.Name == firm.Name && row.Founded == founded && row.Closed == closed);
                Require(game.ReadCompanyOperations(closure.Id) is { Status: "archived" } company && company.RegisteredKey == firm.Id &&
                    roster.All(studio => studio.Name != firm.Name),
                    $"closed company {firm.Id} retains its registered identity in the archive");
                foreach (var product in products)
                {
                    var work = closure.Works.Single(row => row.Id == product.Id);
                    CheckWork(product, work.Title, work.Month, work.Sales);
                    CheckClassification(game.ResolveGameClassification(closure.Name, work), product, known);
                    archiveRows.Add((closure, work));
                }
            }
            Require(activeRows.Count == roster.Sum(studio => studio.Releases.Count(work => work.ReleaseMonth < 0)) &&
                archiveRows.Count == archive.Sum(closure => closure.Works.Length), "opening accounts for every inherited game by stable ID");
            var witness = archiveRows.Single(row => row.Work.Id == archiveWitness);
            Require(witness.Work.Sales == archiveSales && game.AnnualHandoffStudioKey(witness.Closure.Name) == archiveOwner,
                "1980 archive witness keeps its original owner and 23 lifetime sales");

            const string ordinaryTitle = "Atlas QA ordinary RPG";
            const string comparisonTitle = "Atlas QA chart comparison";
            var owner = roster.OrderBy(CompetitorAI.IndustryStudioId, StringComparer.Ordinal).First();
            var normal = new AIStudio.AIGameRelease { Name = ordinaryTitle, ReleaseMonth = 0, Sales = archiveSales,
                Score = 73, Genre = GameGenre.RPG, Theme = GameTheme.Fantasy, WorkSerial = owner.LastWorkSerial + 1 };
            var archivedNormal = new CompetitorLegacyWork("atlas-qa/ordinary", ordinaryTitle, 0, normal.Sales, normal.Score,
                GameGenre.RPG, GameTheme.Fantasy, null, null);
            var ordinary = new WorldAnnualGameClassification(GameGenre.RPG, GameTheme.Fantasy, null);
            Require(game.ResolveGameClassification(owner, normal) == ordinary &&
                game.ResolveGameClassification(owner.Name, archivedNormal) == ordinary, "ordinary RPG/Fantasy retains its actual classification");
            var comparison = normal;
            comparison.Name = comparisonTitle;
            comparison.WorkSerial++;
            comparison.Sales++;
            owner.Releases.Add(normal);
            owner.Releases.Add(comparison);
            try
            {
                var chart = game.CorporateChart().Select(row => (Brand: row["brand"].AsString(), Title: row["title"].AsString(),
                    Sales: row["sales"].AsInt64(), Score: row["score"].AsInt32(), Month: row["month"].AsInt32())).ToArray();
                int ordinaryRank = Array.FindIndex(chart, row => row.Brand == owner.Name && row.Title == ordinaryTitle && row.Sales == normal.Sales);
                int comparisonRank = Array.FindIndex(chart, row => row.Brand == owner.Name && row.Title == comparisonTitle && row.Sales == comparison.Sales);
                Require(comparisonRank >= 0 && ordinaryRank > comparisonRank &&
                    activeRows.All(pair => chart.Any(row => row.Brand == pair.Studio.Name && row.Title == pair.Work.Name &&
                        row.Month == pair.Work.ReleaseMonth && row.Sales == pair.Work.Sales)) &&
                    archiveRows.All(pair => chart.All(row => row.Brand != pair.Closure.Name || row.Title != pair.Work.Title)),
                    "actual chart ranks active releases by sales and excludes pre-opening archived games");
                GD.Print($"ATLAS_YEAR CLASSIFICATION_RANK known={known} annualActive={activeRows.Count} annualArchived={archiveRows.Count} " +
                    $"archiveId={witness.Work.Id} archiveSales={witness.Work.Sales} ordinaryRank={ordinaryRank + 1}");
                return chart;
            }
            finally { owner.Releases.RemoveRange(owner.Releases.Count - 2, 2); }
        }

        void CheckWork(WorldAnnualProduct product, string title, int month, int sales) =>
            Require(title == product.Name && month == GameManager.AnnualHandoffMonth(expected.Cutoff.Year, product.ReleasedOn) &&
                sales == Math.Min(int.MaxValue, product.Stocks.Sum(stock => stock.SoldToDate)),
                $"title, release month and inherited sales for {product.Id}");

        static void CheckClassification(WorldAnnualGameClassification actual, WorldAnnualProduct product, bool known) =>
            Require(actual.AnnualProductId == product.Id && actual.Genre == (known ? product.Genre : null) && actual.Theme == (known ? product.Theme : null),
                $"annual classification evidence for {product.Id} known={known}");
    }

    private static void CheckIdentity(GameManager game, WorldAnnualCandidate expected)
    {
        var history = game.AnnualHistory;
        Require(history != null && history.RulesVersion == expected.RulesVersion && history.WorldSeed == expected.WorldSeed && history.GenerationId == expected.GenerationId &&
            history.SnapshotHash == expected.SnapshotHash && history.Years.Select(row => row.Hash).SequenceEqual(expected.YearHashes),
            "production career matches generated history");
        Require(history.MapArchive?.OpeningYear == expected.Cutoff.Year && history.MapArchive.ClosedYears.Count == 0,
            "archive opening and closed year watermark");
    }

    private async Task CheckOpeningPublicRights(GameManager game, WorldAnnualCandidate expected)
    {
        int year = expected.Cutoff.Year;
        var genres = new[] { GameGenre.RPG, GameGenre.ACT, GameGenre.AVG, GameGenre.SLG, GameGenre.FPS,
            GameGenre.RAC, GameGenre.SIM, GameGenre.SPO, GameGenre.MUS, GameGenre.PZL };
        var themes = new[] { GameTheme.Fantasy, GameTheme.SciFi, GameTheme.Modern, GameTheme.Historical,
            GameTheme.PostApoc, GameTheme.Horror, GameTheme.Comedy, GameTheme.Romance, GameTheme.War,
            GameTheme.Mystery, GameTheme.School };
        string[] genreIds = ["genre_rpg", "genre_act", "genre_avg", "genre_slg", "genre_fps", "genre_rac",
            "genre_sim", "genre_spo", "genre_mus", "genre_pzl"];
        string[] themeIds = ["theme_fantasy", "theme_scifi", "theme_modern", "theme_historical", "theme_postapoc",
            "theme_horror", "theme_comedy", "theme_romance", "theme_war", "theme_mystery", "theme_school"];
        var ids = genreIds.Concat(themeIds).ToHashSet(StringComparer.Ordinal);
        var catalog = WorldTechCatalog.BuiltIn;
        var annotated = catalog.Definitions.Where(row => row.DefaultStartChoice).ToArray();
        Require(annotated.Length == 21 && ids.SetEquals(annotated.Select(row => row.Id)) &&
            annotated.All(row => row.Domain == WorldTechCatalog.GameChoicesDomain && row.Prerequisites.Count == 0),
            "catalog contains exactly the documented 10 default genre and 11 default theme IDs");

        var initial = CheckLive("opening");
        CheckGateTransitions();
        const string slot = "user://atlas-year-public-rights.json";
        Require(game.ApplySaveSlot(slot, true), "save public opening rights");
        Require(ReadSavedRights(slot).SequenceEqual(initial), "first physical save has the same public receipts as the live career");
        Require(game.ApplySaveSlot(slot, false), "reload public opening rights");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        CheckIdentity(game, expected);
        Require(game.GameMonth == 0 && CheckLive("reloaded").SequenceEqual(initial), "reload preserves opening public receipts");
        const string resaved = "user://atlas-year-public-rights-replayed.json";
        Require(game.ApplySaveSlot(resaved, true) && ReadSavedRights(resaved).SequenceEqual(initial),
            "resave preserves exact IDs and count with no duplicate receipts");
        GD.Print($"ATLAS_YEAR PUBLIC_RIGHTS year={year} genres={genreIds.Length} themes={themeIds.Length} saved=21 reloaded=21 resaved=21");
        GD.Print($"ATLAS_YEAR PUBLIC_GENRES {string.Join(",", genreIds)}");
        GD.Print($"ATLAS_YEAR PUBLIC_THEMES {string.Join(",", themeIds)}");

        WorldTechEvidence[] CheckLive(string phase)
        {
            var world = game.WorldTechnology;
            var tech = game.GetNode<TechManager>("TechManager");
            Require(genres.ToHashSet().SetEquals(Enum.GetValues<GameGenre>().Where(genre => GameInitialUnlocks.IsGenreUnlocked(genre, world))) &&
                themes.ToHashSet().SetEquals(Enum.GetValues<GameTheme>().Where(theme => GameInitialUnlocks.IsThemeUnlocked(theme, world))),
                $"{year} {phase}: production project picker eligibility matches exact default choices");
            Require(genres.All(genre => GameInitialUnlocks.GenreResearchId(genre) == null) &&
                themes.All(theme => GameInitialUnlocks.ThemeResearchId(theme) == null) &&
                ids.All(id => world.IsAvailable(id) && !world.HasAcquired(GameManager.PlayerTechCompany, id) &&
                    !tech.IsResearched(id) && !tech.ResearchPrerequisitesAvailable(id)),
                $"{year} {phase}: default choices have public availability without private acquisition or research projects");
            foreach (var (genre, id, prerequisite) in new[] { (GameGenre.MOBA, "genre_moba", "net_v1"),
                (GameGenre.MMO, "genre_mmo", "net_v2"), (GameGenre.RTS, "genre_rts", "ai_v1"),
                (GameGenre.SAN, "genre_san", "memory_v2"), (GameGenre.ROG, "genre_rog", "pathfinding") })
            {
                Require(GameInitialUnlocks.GenreResearchId(genre) == id &&
                    catalog.Find(id).Prerequisites.SequenceEqual(new[] { prerequisite }) &&
                    !GameInitialUnlocks.IsGenreUnlocked(genre, world) &&
                    tech.ResearchPrerequisitesAvailable(id) == world.IsAvailable(prerequisite),
                    $"{year} {phase}: {id} requires {prerequisite} and remains locked without its own origin");
                GD.Print($"ATLAS_YEAR RIGHTS_GATE year={year} phase={phase} id={id} prerequisite={prerequisite} " +
                    $"prerequisiteAvailable={world.IsAvailable(prerequisite)} unlocked=false");
            }
            Require(!GameInitialUnlocks.IsGenreUnlocked(GameGenre.FTG, world) &&
                !GameInitialUnlocks.IsThemeUnlocked(GameTheme.Cyberpunk, world) &&
                !GameInitialUnlocks.IsThemeUnlocked(GameTheme.Steampunk, world),
                $"{year} {phase}: non-default fighting, cyberpunk and steampunk remain locked");
            return CheckReceipts(world.Snapshot(), phase);
        }

        WorldTechEvidence[] ReadSavedRights(string path)
        {
            using var doc = SaveFileIO.Read(path);
            var saved = doc.RootElement.GetProperty("worldTech").Deserialize<WorldTechSave>();
            return CheckReceipts(saved.Evidence, path);
        }

        WorldTechEvidence[] CheckReceipts(IEnumerable<WorldTechEvidence> evidence, string phase)
        {
            var choices = evidence.Where(row => catalog.Find(row.TechId)?.Domain == WorldTechCatalog.GameChoicesDomain)
                .OrderBy(row => row.TechId, StringComparer.Ordinal).ToArray();
            Require(choices.Length == 21 && ids.SetEquals(choices.Select(row => row.TechId)) &&
                choices.All(row => row.CompanyId == null && row.Kind == WorldTechEvidenceKind.Snapshot && row.Month == 0 &&
                    row.Source == "opening_snapshot" && row.EvidenceId == $"opening/world/{row.TechId}"),
                $"{year} {phase}: exactly one public month-zero receipt per default ID");
            return choices;
        }

        void CheckGateTransitions()
        {
            // Detached state exercises the same ledger and picker without changing the real career.
            var state = new WorldTechState(WorldTechCatalog.PrerequisitesFor);
            Require(state.Record(new("net_v1", null, WorldTechEvidenceKind.Snapshot, "qa_gate", 0, "qa/net1")) &&
                !GameInitialUnlocks.IsGenreUnlocked(GameGenre.MOBA, state), "network capability alone does not unlock MOBA");
            bool rejected = false;
            try
            {
                state.Record(new("genre_mmo", GameManager.PlayerTechCompany, WorldTechEvidenceKind.Actual, "qa_gate", 0, "qa/mmo"));
            }
            catch (InvalidOperationException error) when (error.Message.Contains("Missing prerequisite 'net_v2'", StringComparison.Ordinal))
            {
                rejected = true;
            }
            Require(rejected && !GameInitialUnlocks.IsGenreUnlocked(GameGenre.MMO, state), "net_v1 cannot satisfy MMO research");
            Require(state.Record(new("genre_moba", GameManager.PlayerTechCompany, WorldTechEvidenceKind.Actual, "qa_gate", 0, "qa/moba")) &&
                GameInitialUnlocks.IsGenreUnlocked(GameGenre.MOBA, state), "MOBA research succeeds with net_v1");
            Require(state.Record(new("net_v2", null, WorldTechEvidenceKind.Snapshot, "qa_gate", 0, "qa/net2")) &&
                !GameInitialUnlocks.IsGenreUnlocked(GameGenre.MMO, state) &&
                state.Record(new("genre_mmo", GameManager.PlayerTechCompany, WorldTechEvidenceKind.Actual, "qa_gate", 0, "qa/mmo")) &&
                GameInitialUnlocks.IsGenreUnlocked(GameGenre.MMO, state), "MMO research succeeds after net_v2 is available");
        }
    }

    private static void CheckCarryover(string slot, WorldAnnualCandidate expected, int month)
    {
        using var save = SaveFileIO.Read(slot);
        var data = CampusPersistence.ReadCampaign(save.RootElement.GetProperty("industryCampaign"));
        var ledger = data.AnnualHandoff;
        var snapshot = expected.Snapshot;
        var cutoff = expected.Cutoff.AddMonths(month);
        var due = snapshot.PendingEvents.Where(e => e.DueOn < cutoff && e.Kind != WorldAnnualEventKind.LoanPayment).ToArray();
        var completedNonLoan = snapshot.PendingEvents.Where(e => e.Kind != WorldAnnualEventKind.LoanPayment &&
            ledger.CompletedEvents.Contains(e.Id)).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
        Require(completedNonLoan.SetEquals(due.Select(e => e.Id)), $"M{month} exact delivery/payment cutoff");
        var delivered = due.Where(e => e.Kind == WorldAnnualEventKind.Delivery).Select(e => e.ContractId).ToHashSet(StringComparer.Ordinal);
        var paid = due.Where(e => e.Kind == WorldAnnualEventKind.Payment).Select(e => e.ContractId).ToHashSet(StringComparer.Ordinal);
        var products = snapshot.Products.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var deliveries = snapshot.Contracts.Where(o => o.ProductId != null && delivered.Contains(o.Id)).ToArray();
        Require(ledger.Deliveries.Count == deliveries.Length && deliveries.All(o => ledger.Deliveries.TryGetValue(o.Id, out var receipt) &&
            receipt.DeliveredOn == o.DeliverOn && receipt.CloseMonth == GameManager.AnnualHandoffMonth(expected.Cutoff.Year, o.DeliverOn) + 1 &&
            receipt.ProductId == o.ProductId && receipt.RegionId == o.RegionId && receipt.Units == o.Quantity &&
            receipt.Institutional == o.Institutional), $"M{month} exact asset delivery receipts");

        var owned = snapshot.Products.Where(p => p.Kind is WorldAnnualProductKind.Game or WorldAnnualProductKind.Software).ToArray();
        Require(ledger.GameAndSoftwareInventory.Count == owned.Length, $"M{month} game/software inventory product count");
        foreach (var product in owned)
        {
            var balances = ledger.GameAndSoftwareInventory[product.Id];
            Require(balances.Count == product.Stocks.Length, $"M{month} {product.Id} inventory region count");
            foreach (var stock in product.Stocks)
            {
                var orders = deliveries.Where(o => o.ProductId == product.Id && o.RegionId == stock.RegionId).ToArray();
                long local = orders.Where(o => o.OriginRegionId == o.RegionId).Sum(o => o.Quantity);
                long import = orders.Where(o => o.OriginRegionId != o.RegionId).Sum(o => o.Quantity);
                Require(balances[stock.RegionId] == new WorldAnnualStockBalance(stock.OnHand - stock.Locked,
                    stock.Locked - local, stock.InTransit - import, product.UnitCost), $"M{month} {product.Id}/{stock.RegionId} inventory buckets");
            }
        }
        var hardwareReserve = snapshot.Contracts.Where(o => o.ProductId != null && o.Delivered == 0 &&
                !delivered.Contains(o.Id) && products[o.ProductId].Kind == WorldAnnualProductKind.Computer)
            .GroupBy(o => o.ProductId).ToDictionary(group => group.Key, group => group.Sum(o => o.Quantity), StringComparer.Ordinal);
        Require(hardwareReserve.All(row => ledger.ReservedInventory.GetValueOrDefault(row.Key) == row.Value) &&
            ledger.ReservedInventory.All(row => row.Value == hardwareReserve.GetValueOrDefault(row.Key)), $"M{month} hardware reserves");
        var buyerPayables = snapshot.Contracts.GroupBy(o => o.BuyerId).ToDictionary(group => group.Key,
            group => group.Sum(o => (delivered.Contains(o.Id) ? o.Total : 0) - (paid.Contains(o.Id) ? o.Total : 0)), StringComparer.Ordinal);
        var sellerReceivables = snapshot.Contracts.Where(o => (o.Delivered == o.Quantity || delivered.Contains(o.Id)) && !paid.Contains(o.Id))
            .GroupBy(o => o.SellerId).ToDictionary(group => group.Key, group => group.Sum(o => o.Total - o.Paid), StringComparer.Ordinal);
        Require(buyerPayables.All(row => ledger.ExternalPayableChanges.GetValueOrDefault(row.Key) == row.Value) &&
            ledger.ExternalPayableChanges.Keys.All(buyerPayables.ContainsKey) &&
            ledger.Firms.All(row => row.Value.Receivables == sellerReceivables.GetValueOrDefault(row.Key)), $"M{month} buyer and seller payment balances");
        GD.Print($"ATLAS_YEAR CARRYOVER month={month} completedDeliveries={delivered.Count} completedPayments={paid.Count} " +
            $"assetReceipts={deliveries.Length} gameSoftwareProducts={owned.Length} hardwareReserved={hardwareReserve.Values.Sum()}");
    }

    private async Task CheckFirstYearEnd(GameManager game, WorldAnnualCandidate expected)
    {
        int year = expected.Cutoff.Year;
        while (game.GameMonth < 11) game.CloseIndustryHeadlessMonth();
        var period = WorldMapPeriod.YearEnd(year);
        var query = new WorldMapQuery(period, WorldMapMetricId.InstalledComputers);
        var before = game.ReadWorldMap(query);
        Require(game.GameMonth == 11 && game.AnnualHistory.MapArchive.ClosedYears.Count == 0 &&
            !before.AvailablePeriods.Contains(period) && before.Rows.All(row => row.Value == null), "year end withheld at M11");
        game.CloseIndustryHeadlessMonth();
        Require(game.GameMonth == 12, "twelfth close completed");
        var archive = game.AnnualHistory.MapArchive;
        Require(archive.ClosedYears.Count == 1 && archive.ClosedYears[0].Period == period &&
            archive.Opening.Period == WorldMapPeriod.Opening(year) && archive.GeneratedYears.Count == year - 1960 &&
            (year == 1960 || archive.GeneratedYears[^1].Period == WorldMapPeriod.YearEnd(year - 1)),
            "twelfth close archived December of the founding year");
        var frame = game.ReadWorldMap(query);
        var slot = "user://atlas-year-month12.json";
        Require(frame.AsOf == new DateOnly(year + 1, 1, 1) && frame.AvailablePeriods.Contains(period) &&
            frame.Rows.Count == 16 && game.ApplySaveSlot(slot, true), "M12 save with next January clock and December map");
        CheckCarryover(slot, expected, 12);
        CheckInstalledAtYearEnd(game, slot, frame, expected);
        var serializedArchive = JsonSerializer.Serialize(archive);
        Require(game.ApplySaveSlot(slot, false), "reload M12");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Require(game.GameMonth == 12 && game.AnnualHistory.SnapshotHash == expected.SnapshotHash &&
            JsonSerializer.Serialize(game.AnnualHistory.MapArchive) == serializedArchive &&
            JsonSerializer.Serialize(game.ReadWorldMap(query)) == JsonSerializer.Serialize(frame), "M12 archive and public frame survive reload");
        GD.Print($"ATLAS_YEAR YEAR_END period={period.Date:yyyy-MM-dd} activeDate={frame.AsOf:yyyy-MM-dd} rows={frame.Rows.Count} " +
            $"installedRows={frame.Rows.Count(row => row.Value.HasValue)} archived={archive.ClosedYears.Count} reload=true");
    }

    private static void CheckInstalledAtYearEnd(GameManager game, string path, MapFrame frame, WorldAnnualCandidate expected)
    {
        const int month = 12;
        using var save = SaveFileIO.Read(path);
        var data = CampusPersistence.ReadCampaign(save.RootElement.GetProperty("industryCampaign"));
        var computers = expected.Snapshot.Products.Where(p => p.Kind == WorldAnnualProductKind.Computer).ToArray();
        var computerIds = computers.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var row in frame.Rows)
        {
            string region = row.RegionId;
            var receipts = data.AnnualHandoff.Deliveries.Values.Where(receipt => receipt.RegionId == region &&
                receipt.CloseMonth <= month && computerIds.Contains(receipt.ProductId)).ToArray();
            var stocks = computers.SelectMany(p => p.Stocks).Where(stock => stock.RegionId == region).ToArray();
            long openingInstitutions = stocks.Sum(stock => stock.InstitutionalUnits);
            long deliveredInstitutions = receipts.Where(r => r.Institutional).Sum(r => r.Units);
            var baseline = expected.Snapshot.Regions.Single(r => r.RegionId == region);
            Require(baseline.InstitutionalComputers == openingInstitutions &&
                baseline.InstalledComputers == stocks.Sum(stock => stock.ActiveUnits + stock.InstitutionalUnits),
                $"M0 {region} regional opening stock matches frozen device ledger");
            Require(game.AnnualInstitutionalComputers(region, 0) == openingInstitutions &&
                game.AnnualInstitutionalComputers(region, month) == openingInstitutions + deliveredInstitutions,
                $"M12 {region} institutional opening and delivered devices retained separately");
            var workstations = data.Hardware.Development.HardwareSystemSales.Where(sale => sale.Month <= month &&
                sale.Form == IndustryDevice.Desktop && sale.B06Workstation != false && sale.Region == region).ToArray();
            bool covered = data.Empire.Markets.TryGetValue(region, out var market) && market.Books.LastOrDefault()?.Month == month &&
                workstations.All(sale => sale.B06Workstation.HasValue);
            Require(row.Value.HasValue == covered, $"M12 {region} complete evidence gate");
            if (!covered) continue;
            double retainedOpeningHouseholds = stocks.Sum(stock => Math.Floor(stock.ActiveUnits * Math.Pow(.985, month)));
            double retainedDeliveredHouseholds = receipts.Where(r => !r.Institutional).Sum(r =>
                Math.Floor(r.Units * MarketDeviceLife.Retention(MarketDeviceForm.Computer, 0, month - r.CloseMonth)));
            double retainedWorkstations = workstations.Sum(sale => sale.Units *
                MarketDeviceLife.Retention(MarketDeviceForm.Computer, 0, month - sale.Month));
            double expectedTotal = market.Installed[1] + retainedOpeningHouseholds + retainedDeliveredHouseholds +
                openingInstitutions + deliveredInstitutions + retainedWorkstations;
            Require(Math.Abs(row.Value.Value - expectedTotal) < 1e-6, $"M12 {region} installed devices, counted once");
            GD.Print(FormattableString.Invariant($"ATLAS_YEAR M12_INSTALLED region={region} map={row.Value:F3} openingInstitutions={openingInstitutions} deliveredInstitutions={deliveredInstitutions} workstations={retainedWorkstations:F3}"));
        }
        Require(frame.Rows.Any(row => row.Value.HasValue), "M12 witness has measured installed devices");
    }

    private static void RecordInitialSaveDiagnostics(GameManager game, int year, ulong seed)
    {
        // Inspect the actual save payload in memory before ApplySaveSlot can reject it.
        var build = typeof(GameManager).GetMethod("BuildSaveJson", BindingFlags.Instance | BindingFlags.NonPublic);
        string json = (string)build.Invoke(game, null);
        using var document = JsonDocument.Parse(json);
        var campaign = CampusPersistence.ReadCampaign(document.RootElement.GetProperty("industryCampaign"));
        var rivals = campaign.Rivals;
        int month = game.GameMonth;
        int maxQuarter = month / 3;
        int violations = 0;
        GD.Print($"ATLAS_YEAR PRE_SAVE year={year} seed={seed} month={month} maxQuarter={maxQuarter} firms={rivals.Firms.Count}");

        foreach (var firm in rivals.Firms)
        {
            string path = $"industryCampaign.Rivals.Firms[{firm.Name}]";
            Check(firm.EntrantKey is >= 0 and <= 4, path + ".EntrantKey", firm.EntrantKey, "0..4");
            Check(firm.EnterpriseAccounts >= 0, path + ".EnterpriseAccounts", firm.EnterpriseAccounts, ">= 0");
            Check(firm.EntrantRetailMonth >= -1 && firm.EntrantRetailMonth <= month, path + ".EntrantRetailMonth", firm.EntrantRetailMonth, $"-1..{month}");
            Check(Nonnegative(firm.EntrantRetailGross), path + ".EntrantRetailGross", firm.EntrantRetailGross, "finite and >= 0");
            Check(Nonnegative(firm.EntrantRetailCost), path + ".EntrantRetailCost", firm.EntrantRetailCost, "finite and >= 0");
            if (firm.OperatingClose is { } close)
            {
                Check(ValidQuarter(close.Quarter), path + ".OperatingClose.Quarter", close.Quarter, $"0..{maxQuarter}");
                Check(double.IsFinite(close.WorkingCapital), path + ".OperatingClose.WorkingCapital", close.WorkingCapital, "finite");
                Check(double.IsFinite(close.Change), path + ".OperatingClose.Change", close.Change, "finite");
            }
            Check(firm.ProcessDensity != null, path + ".ProcessDensity", null, "present dictionary");
            if (firm.ProcessDensity != null)
                foreach (var (node, density) in firm.ProcessDensity)
                {
                    string densityPath = $"{path}.ProcessDensity[{node}]";
                    Check(ValidTier(node), densityPath + ".key", node, "1..8");
                    Check(Positive(density), densityPath, density, "finite and > 0");
                }

            Check(firm.ModelBlueprints != null, path + ".ModelBlueprints", null, "present dictionary");
            if (firm.ModelBlueprints != null)
                foreach (var (model, blueprint) in firm.ModelBlueprints)
                {
                    string modelPath = $"{path}.ModelBlueprints[{model}]";
                    var imported = FindImportedHardware(firm.Name, model);
                    string origin = imported == null ? "annualProduct=none" :
                        $"annualProduct={imported.Id} released={imported.ReleasedOn:yyyy-MM-dd} firstDelivery={imported.FirstDeliveredOn:yyyy-MM-dd}";
                    Check(ValidQuarter(model), modelPath + ".key", model, $"0..{maxQuarter}", origin);
                    Check(blueprint != null, modelPath, null, "present blueprint", origin);
                    if (blueprint != null)
                    {
                        Check(ValidTier(blueprint.Architecture), modelPath + ".Architecture", blueprint.Architecture, "1..8", origin);
                        Check(ValidTier(blueprint.Process), modelPath + ".Process", blueprint.Process, "1..8", origin);
                        Check(ValidTier(blueprint.Memory), modelPath + ".Memory", blueprint.Memory, "1..8", origin);
                    }
                }

            for (int i = 0; i < firm.Diffusion.Count; i++)
            {
                var copy = firm.Diffusion[i];
                if (copy.DueMonth < 0) continue;
                string copyPath = $"{path}.Diffusion[{i}]";
                string timing = $"source={copy.Source} firstShipment={copy.FirstShipment} dueMonth={copy.DueMonth} dueQuarter={copy.Due}";
                Check(!string.IsNullOrWhiteSpace(copy.Source), copyPath + ".Source", copy.Source, "nonblank", timing);
                Check(copy.FirstShipment >= 0 && copy.FirstShipment <= month, copyPath + ".FirstShipment", copy.FirstShipment, $"0..{month}", timing);
                int lead = copy.DueMonth - copy.FirstShipment;
                Check(lead is >= 24 and <= 36, copyPath + ".DueMonth-FirstShipment", lead, "24..36", timing);
                Check(copy.Due == copy.DueMonth / 3, copyPath + ".Due", copy.Due, $"DueMonth / 3 = {copy.DueMonth / 3}", timing);
            }
        }

        Check(rivals.ProcessStaff != null, "industryCampaign.Rivals.ProcessStaff", null, "present dictionary");
        if (rivals.ProcessStaff != null)
            foreach (var (key, staff) in rivals.ProcessStaff)
            {
                string path = $"industryCampaign.Rivals.ProcessStaff[{key}]";
                Check(key > 0, path + ".key", key, "> 0");
                Check(staff != null, path, null, "present staff receipt");
                if (staff != null)
                {
                    Check(staff.Buyer != null, path + ".Buyer", staff.Buyer, "non-null");
                    Check(ValidTier(staff.Node), path + ".Node", staff.Node, "1..8");
                    Check(staff.Headcount >= 1, path + ".Headcount", staff.Headcount, ">= 1");
                }
            }
        Check(rivals.ObservedOwnStarts != null, "industryCampaign.Rivals.ObservedOwnStarts", null, "present dictionary");
        if (rivals.ObservedOwnStarts != null)
            foreach (var (node, starts) in rivals.ObservedOwnStarts)
            {
                string path = $"industryCampaign.Rivals.ObservedOwnStarts[{node}]";
                Check(ValidTier(node), path + ".key", node, "1..8");
                Check(Nonnegative(starts), path, starts, "finite and >= 0");
            }

        string validation = "accepted";
        try { SaveFileIO.ValidateForWrite(json); }
        catch (Exception error) { validation = $"{error.GetType().Name}: {error.Message}"; }
        GD.Print($"ATLAS_YEAR PRE_SAVE_SUMMARY engineeringChecksFailed={violations} productionValidation={JsonSerializer.Serialize(validation)}");

        bool ValidQuarter(int value) => value >= 0 && value <= maxQuarter;
        static bool ValidTier(int value) => value is >= 1 and <= 8;
        static bool Nonnegative(double value) => double.IsFinite(value) && value >= 0;
        static bool Positive(double value) => double.IsFinite(value) && value > 0;

        WorldAnnualProduct FindImportedHardware(string name, int model)
        {
            var snapshot = campaign.AnnualHistory?.Snapshot;
            var office = snapshot?.Firms.FirstOrDefault(f => f.Name == name);
            var models = campaign.AnnualHandoff?.HardwareModels;
            return office == null || models == null ? null : snapshot.Products.FirstOrDefault(p => p.CompanyId == office.Id &&
                models.TryGetValue(p.Id, out int key) && key == model);
        }

        void Check(bool valid, string path, object value, string rule, string context = "")
        {
            if (valid) return;
            violations++;
            string observed = value == null ? "null" : Convert.ToString(value, CultureInfo.InvariantCulture);
            GD.Print($"ATLAS_YEAR PRE_SAVE_FIELD field={JsonSerializer.Serialize(path)} value={JsonSerializer.Serialize(observed)} " +
                $"rule={JsonSerializer.Serialize(rule)} {context}");
        }
    }

    private static (string Identity, string[] Events, string AnnualLedger, long Bytes) Manifest(string path, int watermark)
    {
        using var document = SaveFileIO.Read(path);
        var campaign = document.RootElement.GetProperty("industryCampaign");
        var history = campaign.GetProperty("AnnualHistory");
        var ledger = campaign.GetProperty("AnnualHandoff");
        Require(ledger.GetProperty("ClosedMonth").GetInt32() == watermark &&
            ledger.GetProperty("GenerationId").GetString() == history.GetProperty("GenerationId").GetString() &&
            ledger.GetProperty("SnapshotHash").GetString() == history.GetProperty("SnapshotHash").GetString(), "save carryover identity and watermark");
        string[] events = ledger.GetProperty("CompletedEvents").EnumerateArray().Select(e => e.GetString()).Order(StringComparer.Ordinal).ToArray();
        return (history.GetProperty("SnapshotHash").GetString(), events, ledger.GetRawText(),
            new FileInfo(ProjectSettings.GlobalizePath(path)).Length);
    }

    private static int ParseInt(string value) => int.Parse(value, CultureInfo.InvariantCulture);

    private static void Require(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
    }
}
