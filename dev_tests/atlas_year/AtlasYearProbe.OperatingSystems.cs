using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;

public partial class AtlasYearProbe
{
    private const string AnnualV5 = "annual-world/5";

    private static void CheckAnnualOsBaselines()
    {
        const string baseline = "res://dev_tests/atlas_year/annual-v4-performance-20261218.log";
        var receipt = File.ReadAllLines(ProjectSettings.GlobalizePath(baseline));
        var rows = receipt.Where(line => line.StartsWith("YEARHASH ", StringComparison.Ordinal)).ToArray();
        Require(rows.Length == 7, "seven retained V1–V4 fixtures");
        foreach (string row in rows)
        {
            var fields = row.Split(' ');
            string key = fields[1];
            var fixture = key.Split('-');
            int version = ParseInt(fixture[0][1..]);
            int year = ParseInt(fixture[1]);
            ulong seed = ulong.Parse(fixture[2], System.Globalization.CultureInfo.InvariantCulture);
            string expectedHash = receipt.First(line => line.StartsWith($"CURVE {key} ", StringComparison.Ordinal)).Split(" hash=")[1];
            string[] expectedYears = fields[2].Split(',');
            var candidate = Generate(year, seed, rulesVersion: $"annual-world/{version}");
            Require(candidate.YearHashes.Length == expectedYears.Length, $"{key} annual hash count");
            for (int i = 0; i < expectedYears.Length; i++)
                Require(candidate.Years[i].Hash == expectedYears[i], $"{key} historical hash differs in {candidate.Years[i].Year}");
            Require(candidate.SnapshotHash == expectedHash, $"{key} opening hash differs from retained baseline");
            Require(candidate.Snapshot.OperatingSystems == null && candidate.Snapshot.Products.All(product => product.PlatformTarget == null) &&
                candidate.Snapshot.Contracts.All(contract => contract.PreinstalledTarget == null),
                $"{key} keeps the pre-V5 schema");
            GD.Print($"ATLAS_OS BASELINE {key} years={expectedYears.Length} hash={expectedHash}");
        }
    }

    private async Task CheckAnnualOsOpening(int year, ulong seed, bool career)
    {
        Require(year is 1980 or 2010, "V5 sample year is 1980 or 2010");
        Require(WorldAnnualEngine.RulesVersion == AnnualV5, "V5 is the default annual simulation");
        var opening = RunAnnualOs(year, seed, useCache: false, expectedFirstYear: 1960);
        CheckAnnualOsSnapshot(opening);
        GD.Print($"ATLAS_OS CANDIDATE year={year} seed={seed} sha={AnnualOsCandidateDigest(opening)}");
        if (!career) return;

        var (game, _, _) = await BootCareer(year, seed, 1, opening, injectOpening: true);
        CheckAnnualOsMarket(game, opening);
        const string slot = "user://atlas-os-v5.json";
        Require(game.ApplySaveSlot(slot, true) && game.ApplySaveSlot(slot, false), "V5 opening saves and loads through the production path");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        CheckIdentity(game, opening);
        CheckAnnualOsMarket(game, opening);
        GD.Print($"ATLAS_OS SAVE year={year} seed={seed} hash={opening.SnapshotHash} reload=true");
    }

    private static void CheckAnnualOsCheckpoint(string coldDigest)
    {
        var seed = RunAnnualOs(2000, Seed, useCache: true, expectedFirstYear: 1960);
        var resumed = RunAnnualOs(2010, Seed, useCache: true, expectedFirstYear: 2000);
        Require(resumed.YearHashes.Take(seed.Years.Length).SequenceEqual(seed.YearHashes), "V5 checkpoint preserves the completed prefix");
        var sameYear = RunAnnualOs(2010, Seed, useCache: true, expectedFirstYear: 2010);
        string resumedDigest = AnnualOsCandidateDigest(resumed);
        Require(AnnualOsCandidateDigest(sameYear) == resumedDigest, "resumed and same-year V5 candidates have identical serialized hashes");
        coldDigest ??= AnnualOsCandidateDigest(RunAnnualOs(2010, Seed, useCache: false, expectedFirstYear: 1960));
        Require(coldDigest == resumedDigest, "cold and checkpoint V5 candidates have identical serialized hashes");
        GD.Print($"ATLAS_OS CHECKPOINT year=2010 seed={Seed} candidateHash={resumedDigest} years={resumed.Years.Length}");
        var legacyRequest = WorldAnnualEngine.Prepare(1980, Seed, rulesVersion: AnnualV4);
        string legacyCold = AnnualOsCandidateDigest(WorldAnnualEngine.GenerateOpening(legacyRequest));
        int legacyClosed = 0;
        var legacyWritten = WorldAnnualEngine.GenerateOpening(legacyRequest, progress =>
        {
            if (progress.Stage == WorldAnnualStage.Closed) legacyClosed++;
        }, useCache: true);
        Require(legacyClosed == 20 && AnnualOsCandidateDigest(legacyWritten) == legacyCold,
            "V4 writes its own checkpoint after the V5 case has populated the same profile");
        legacyClosed = 0;
        var legacyRead = WorldAnnualEngine.GenerateOpening(legacyRequest, progress =>
        {
            if (progress.Stage == WorldAnnualStage.Closed) legacyClosed++;
        }, useCache: true);
        Require(legacyClosed == 0 && AnnualOsCandidateDigest(legacyRead) == legacyCold && legacyRead.Snapshot.OperatingSystems == null,
            "V4 reads its legacy checkpoint without taking V5 state");
        GD.Print($"ATLAS_OS LEGACY_CACHE year=1980 candidateHash={legacyCold} rules={legacyRead.RulesVersion}");
    }

    private static async Task CheckAnnualOsWorker()
    {
        const int year = 1980;
        var request = WorldAnnualEngine.Prepare(year, Seed, rulesVersion: AnnualV5);
        var client = AnnualWorkerClient.Create(request);
        Require(client != null, "worker available for the built-in annual scenario");
        var progress = new ConcurrentQueue<WorldAnnualProgress>();
        var external = await Task.Run(() => client.Generate(request, progress, CancellationToken.None));
        Require(progress.Any(row => row.Stage == WorldAnnualStage.StartingWorker) &&
            progress.Any(row => row.Stage == WorldAnnualStage.ReadingResult), "fresh V5 opening traverses the worker process");
        var cold = RunAnnualOs(year, Seed, useCache: false, expectedFirstYear: 1960);
        string digest = AnnualOsCandidateDigest(external);
        Require(AnnualOsCandidateDigest(cold) == digest, "worker and in-process V5 candidates have identical serialized hashes");
        progress.Clear();
        var cached = await Task.Run(() => client.Generate(request, progress, CancellationToken.None));
        Require(progress.Count == 1 && progress.TryPeek(out var hit) && hit.Stage == WorldAnnualStage.ReadingResult &&
            AnnualOsCandidateDigest(cached) == digest, "worker opening cache is V5 and preserves the full candidate");
        GD.Print($"ATLAS_OS WORKER year={year} candidateHash={digest} cached=true");
    }

    private static WorldAnnualCandidate RunAnnualOs(int year, ulong seed, bool useCache, int expectedFirstYear)
    {
        var request = WorldAnnualEngine.Prepare(year, seed, rulesVersion: AnnualV5);
        int firstYear = year;
        int closedYears = 0;
        var stageMs = new double[(year - 1960) / 10, 3];
        double priorStage = 0;
        long startBytes = GC.GetTotalAllocatedBytes(true);
        var timer = Stopwatch.StartNew();
        var result = WorldAnnualEngine.GenerateOpening(request, progress =>
        {
            double elapsed = timer.Elapsed.TotalMilliseconds;
            if (progress.Stage == WorldAnnualStage.Environment) firstYear = Math.Min(firstYear, progress.Year);
            if (progress.Stage is WorldAnnualStage.Decisions or WorldAnnualStage.Settlement or WorldAnnualStage.Closed)
                stageMs[(progress.Year - 1960) / 10, (int)progress.Stage - 1] += elapsed - priorStage;
            if (progress.Stage == WorldAnnualStage.Closed) closedYears++;
            priorStage = elapsed;
        }, useCache: useCache);
        timer.Stop();
        long bytes = GC.GetTotalAllocatedBytes(true) - startBytes;
        Require(firstYear == expectedFirstYear && closedYears == year - expectedFirstYear,
            $"V5 year {year} starts at {expectedFirstYear}, got {firstYear} with {closedYears} closes");
        GD.Print($"ATLAS_OS RUN year={year} seed={seed} cache={useCache} first={firstYear} closed={closedYears} " +
            $"ms={timer.ElapsedMilliseconds} allocated={bytes} hash={result.SnapshotHash}");
        string stages = string.Join(" ", Enumerable.Range(0, stageMs.GetLength(0)).Select(decade =>
            FormattableString.Invariant($"{1960 + decade * 10}={stageMs[decade, 0]:F0},{stageMs[decade, 1]:F0},{stageMs[decade, 2]:F0}")));
        GD.Print($"ATLAS_OS STAGES year={year} seed={seed} cache={useCache} {stages}");
        return result;
    }

    private static string AnnualOsCandidateDigest(WorldAnnualCandidate candidate)
    {
        using var sha = SHA256.Create();
        using var stream = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write);
        JsonSerializer.Serialize(stream, candidate);
        stream.FlushFinalBlock();
        return Convert.ToHexString(sha.Hash);
    }

    private static void CheckAnnualOsSnapshot(WorldAnnualCandidate candidate)
    {
        var snapshot = candidate.Snapshot;
        var os = snapshot.OperatingSystems;
        Require(os != null && os.Isas.Length > 0 && os.Families.Length > 0 && os.Versions.Length > 0 && os.Installations.Length > 0,
            "V5 produces a distinct ISA, OS and installation ecology");
        var products = snapshot.Products.ToDictionary(product => product.Id, StringComparer.Ordinal);
        var firms = snapshot.Firms.ToDictionary(firm => firm.Id, StringComparer.Ordinal);
        var isas = os.Isas.ToDictionary(isa => isa.IsaId, StringComparer.Ordinal);
        var families = os.Families.ToDictionary(family => family.SystemId, StringComparer.Ordinal);
        var versions = os.Versions.ToDictionary(version => (version.SystemId, version.Major));
        var ports = os.Versions.SelectMany(version => version.Ports.Select(port =>
            (Key: (version.SystemId, version.Major, port.IsaId), Port: port))).ToDictionary(row => row.Key, row => row.Port);
        Require(families.Values.All(family => !products.ContainsKey(family.SystemId) && firms.ContainsKey(family.PublisherId)),
            "V5 OS identities are independent of hardware and have known publishers");
        foreach (var version in os.Versions)
        {
            Require(families.ContainsKey(version.SystemId) && version.Major > 0 && version.ReleasedOn < candidate.Cutoff &&
                version.ReleasedOn < version.SupportEndsOn && version.Ports.Length > 0, $"valid OS version {version.SystemId}/{version.Major}");
            foreach (var port in version.Ports)
                Require(isas.TryGetValue(port.IsaId, out var isa) && isa.AvailableOn <= port.CompletedOn && port.CompletedOn < candidate.Cutoff,
                    $"published port has an available ISA {version.SystemId}/{version.Major}/{port.IsaId}");
        }
        foreach (var agreement in os.Agreements)
            Require(firms.ContainsKey(agreement.OemId) && ports.TryGetValue((agreement.SystemId, agreement.Major, agreement.IsaId), out var port) &&
                port.CompletedOn <= agreement.EffectiveFrom && agreement.EffectiveFrom < agreement.EffectiveUntil && agreement.Royalty >= 0,
                $"valid OEM agreement for {agreement.OemId}/{agreement.SystemId}/{agreement.IsaId}");
        var agreementTerms = os.Agreements.ToLookup(row => (row.OemId, row.SystemId, row.Major, row.IsaId));
        var scheduledPreloads = snapshot.Contracts.Where(row => row.PreinstalledTarget != null).ToArray();
        foreach (var order in scheduledPreloads)
        {
            var target = order.PreinstalledTarget;
            Require(products.TryGetValue(order.ProductId, out var hardware) && hardware.InstructionSetId == target.IsaId &&
                agreementTerms[(order.SellerId, target.SystemId, target.Major, target.IsaId)].Any(agreement =>
                    agreement.EffectiveFrom <= order.DeliverOn && order.DeliverOn < agreement.EffectiveUntil),
                $"pending V5 OEM order preserves the applicable preload: {order.Id}");
        }
        foreach (var install in os.Installations)
        {
            Require(install.Units > 0 && products.TryGetValue(install.HardwareId, out var hardware) &&
                hardware.Kind == WorldAnnualProductKind.Computer && isas.ContainsKey(hardware.InstructionSetId) &&
                (install.SystemId == null ? install.Major == 0 : ports.ContainsKey((install.SystemId, install.Major, hardware.InstructionSetId))),
                $"installation references a computer and an ISA-compatible OS or bare hardware: {install.HardwareId}/{install.SystemId}");
        }
        var byStock = os.Installations.ToLookup(row => (row.HardwareId, row.RegionId, row.Institutional));
        foreach (var hardware in snapshot.Products.Where(product => product.Kind == WorldAnnualProductKind.Computer))
            foreach (var stock in hardware.Stocks)
                Require(byStock[(hardware.Id, stock.RegionId, false)].Sum(row => row.Units) == stock.ActiveUnits &&
                    byStock[(hardware.Id, stock.RegionId, true)].Sum(row => row.Units) == stock.InstitutionalUnits,
                    $"opening installation conservation for {hardware.Id}/{stock.RegionId}");
        foreach (var region in snapshot.Regions)
        {
            var local = os.Installations.Where(row => row.RegionId == region.RegionId).ToArray();
            Require(local.Sum(row => row.Units) == region.InstalledComputers &&
                local.Where(row => row.Institutional).Sum(row => row.Units) == region.InstitutionalComputers,
                $"opening regional census conservation for {region.RegionId}");
        }
        var targets = snapshot.Products.Where(product => product.PlatformTarget != null).ToArray();
        foreach (var product in targets)
        {
            var target = product.PlatformTarget;
            Require(isas.TryGetValue(target.IsaId, out var isa) && isa.AvailableOn <= product.ReleasedOn &&
                (target.SystemId == null ? target.Major == 0 :
                    versions.TryGetValue((target.SystemId, target.Major), out var version) && version.ReleasedOn <= product.ReleasedOn &&
                    ports.TryGetValue((target.SystemId, target.Major, target.IsaId), out var port) && port.CompletedOn <= product.ReleasedOn),
                $"product targets a platform available at release: {product.Id}");
        }
        long total = os.Installations.Sum(row => row.Units);
        long bare = os.Installations.Where(row => row.SystemId == null).Sum(row => row.Units);
        var installed = os.Installations.Where(row => row.SystemId != null).GroupBy(row => row.SystemId)
            .Select(group => (group.Key, Units: group.Sum(row => row.Units))).OrderByDescending(row => row.Units).ToArray();
        var multiIsa = ports.Keys.GroupBy(key => key.SystemId).Where(group => group.Select(key => key.IsaId).Distinct().Count() > 1)
            .Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        int activeMultiIsa = installed.Count(row => multiIsa.Contains(row.Key));
        var mixedModels = os.Installations.GroupBy(row => row.HardwareId).Count(group => group.Select(row => row.SystemId).Distinct().Count() > 1);
        GD.Print($"ATLAS_OS SNAPSHOT year={candidate.Cutoff.Year} seed={candidate.WorldSeed} families={families.Count} versions={versions.Count} " +
            $"isas={isas.Count} ports={ports.Count} multiIsa={multiIsa.Count} activeMultiIsa={activeMultiIsa} agreements={os.Agreements.Length} " +
            $"scheduledPreloads={scheduledPreloads.Length} " +
            $"rows={os.Installations.Length} installedFamilies={installed.Length} total={total} bare={bare} mixedModels={mixedModels} productTargets={targets.Length} " +
            $"top={string.Join(',', installed.Take(5).Select(row => $"{row.Key}:{row.Units}"))}");
        Require(installed.Length > 0 && bare > 0 && mixedModels > 0,
            "V5 models have OS and bare installations and shared hardware choices");
        var leaderIsas = os.Installations.Where(row => row.SystemId == installed[0].Key)
            .GroupBy(row => products[row.HardwareId].InstructionSetId).Select(group => group.Sum(row => row.Units)).ToArray();
        int bareIsaCount = os.Installations.Where(row => row.SystemId == null)
            .Select(row => products[row.HardwareId].InstructionSetId).Distinct(StringComparer.Ordinal).Count();
        decimal leaderShare = 100m * installed[0].Units / (total - bare);
        decimal topThree = 100m * installed.Take(3).Sum(row => row.Units) / (total - bare);
        decimal bareShare = 100m * bare / total;
        decimal primaryIsaShare = 100m * leaderIsas.Max() / installed[0].Units;
        var cohortsBySystem = os.Installations.ToLookup(row => row.SystemId);
        int rank = 0;
        foreach (var row in installed.Take(10))
        {
            var family = families[row.Key];
            var installedIsas = cohortsBySystem[row.Key].GroupBy(cohort => products[cohort.HardwareId].InstructionSetId)
                .Select(group => (Isa: isas[group.Key], Units: group.Sum(cohort => cohort.Units))).OrderByDescending(group => group.Units);
            string split = string.Join(", ", installedIsas.Select(group =>
                FormattableString.Invariant($"{group.Isa.Name} ({group.Isa.IsaId})={group.Units} ({100m * group.Units / row.Units:F2}%)")));
            GD.Print(FormattableString.Invariant($"ATLAS_OS FAMILY year={candidate.Cutoff.Year} seed={candidate.WorldSeed} rank={++rank} id={row.Key} name={family.Name} publisher={firms[family.PublisherId].Name} units={row.Units} share={100m * row.Units / (total - bare):F2}% isas=[{split}]"));
        }
        var bands = new List<string>();
        if (candidate.Cutoff.Year == 1980)
        {
            CheckBand("families", families.Count, 8, 18);
            CheckBand("active", installed.Length, 5, 12);
            CheckBand("leader", leaderShare, 20, 35);
            CheckBand("dual", multiIsa.Count, 0, 3);
            CheckBand("bare", bareShare, 20, 45);
        }
        else
        {
            CheckBand("families", families.Count, 25, 55);
            CheckBand("active", installed.Length, 10, 20);
            CheckBand("leader", leaderShare, 45, 65);
            CheckBand("topThree", topThree, 75, 90);
            CheckBand("leaderIsaCount", leaderIsas.Length, 2, 4);
            CheckBand("primaryIsa", primaryIsaShare, 65, 90);
            CheckBand("bare", bareShare, .5m, 3);
            CheckBand("bareIsaCount", bareIsaCount, 3, 6);
        }
        GD.Print(FormattableString.Invariant($"ATLAS_OS SCALE year={candidate.Cutoff.Year} seed={candidate.WorldSeed} families={families.Count} active={installed.Length} leader={leaderShare:F2}% topThree={topThree:F2}% leaderIsaCount={leaderIsas.Length} primaryIsa={primaryIsaShare:F2}% dual={multiIsa.Count} activeDual={activeMultiIsa} bare={bareShare:F2}% bareIsas={bareIsaCount} outside={string.Join(',', bands.DefaultIfEmpty("none"))}"));
        Require(candidate.Cutoff.Year < 2010 || targets.Length > 0, "V5 produces platform-targeted software or games by 2010");

        void CheckBand(string name, decimal value, decimal min, decimal max)
        {
            if (value < min || value > max) bands.Add(name);
        }
    }

    private static void CheckAnnualOsMarket(GameManager game, WorldAnnualCandidate opening)
    {
        var snapshot = opening.Snapshot;
        var hardware = snapshot.Products.Where(product => product.Kind == WorldAnnualProductKind.Computer)
            .ToDictionary(product => product.Id, StringComparer.Ordinal);
        var installs = snapshot.OperatingSystems.Installations;
        var expected = installs.GroupBy(row =>
        {
            string isa = hardware[row.HardwareId].InstructionSetId;
            return (Region: row.RegionId, Hardware: row.HardwareId, System: row.SystemId ?? WorldAnnualOsQueries.BareTargetId(isa),
                Major: row.SystemId == null ? 1 : row.Major, Isa: isa, Bare: row.SystemId == null);
        }).ToDictionary(group => group.Key, group => (Units: group.Sum(row => row.Units),
            Audience: group.Sum(row => row.Units * (row.Institutional ? .15 : 1))));
        var full = game.ReadTechMarket();
        var audience = game.ReadTechMarketAudience();
        var covered = audience.Coverage(expected.Keys.Select(key => new TechMarketTarget(key.System, IsaId: key.Isa, MajorVersion: key.Major)).Distinct(),
            forms: new[] { MarketDeviceForm.Computer });
        Require(covered.CoveredUnits == expected.Values.Sum(row => row.Units) &&
            Math.Abs(covered.EffectiveUnits - expected.Values.Sum(row => row.Audience)) < .00001,
            "union of exact OS and bare targets covers the annual audience once");
        foreach (var version in snapshot.OperatingSystems.Versions)
        {
            var actualPorts = game.FindAnnualPlatform(version.SystemId, version.Major)?.PortIsaIds;
            Require(actualPorts != null && version.Ports.Select(port => port.IsaId).ToHashSet(StringComparer.Ordinal).SetEquals(actualPorts),
                $"opening handoff retains the exact ISA ports for {version.SystemId}/{version.Major}");
        }
        foreach (string target in expected.Keys.Select(row => row.System).Distinct(StringComparer.Ordinal))
            Require(game.TechAvailability.IsSystemAvailable(target), $"installed runtime target is available: {target}");
        var installedTargets = expected.Keys.Select(row => row.System).ToHashSet(StringComparer.Ordinal);
        var offered = game.GetAnnualDevelopmentTargets().Select(row => row.Id).ToArray();
        Require(offered.Length == installedTargets.Count && installedTargets.SetEquals(offered),
            "development targets include every installed OS and bare ISA, each once");
        var installedByTarget = installs.ToLookup(row => (row.SystemId, row.Major, hardware[row.HardwareId].InstructionSetId));
        var companies = snapshot.Firms.ToDictionary(firm => firm.Id, firm => firm.Name, StringComparer.Ordinal);
        var releasedVersions = snapshot.OperatingSystems.Versions.ToLookup(row => row.SystemId);
        foreach (var language in snapshot.Languages)
            Require(game.ResolveLanguageName(language.Id) == language.Name, $"language name resolves from the frozen design: {language.Id}");
        foreach (var family in snapshot.OperatingSystems.Families)
        {
            var ports = game.GetOsPorts(family.SystemId);
            var expectedPorts = releasedVersions[family.SystemId].SelectMany(version => version.Ports.Select(port => (version, port)))
                .ToDictionary(row => (row.version.Major, row.port.IsaId));
            Require(game.ResolveSystemName(family.SystemId) == family.Name && game.ResolvePublisherName(family.PublisherId) == companies[family.PublisherId] &&
                ports.Length == expectedPorts.Count,
                $"public OS reads return all frozen family ports: {family.SystemId}");
            foreach (var port in ports)
            {
                var (version, evidence) = expectedPorts[(port.Major, port.IsaId)];
                var original = installedByTarget[(family.SystemId, port.Major, port.IsaId)];
                var modelIds = original.Select(row => row.HardwareId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
                Require(port.ReleasedOn == version.ReleasedOn && port.CompletedOn == evidence.CompletedOn && port.SupportEndsOn == version.SupportEndsOn &&
                    port.CapabilityTechIds.SequenceEqual(evidence.CapabilityTechIds) && port.LanguageIds.SequenceEqual(evidence.LanguageIds) &&
                    port.EngineVersionIds.SequenceEqual(evidence.EngineVersionIds) &&
                    port.OpeningHouseholdUnits == original.Where(row => !row.Institutional).Sum(row => row.Units) &&
                    port.OpeningInstitutionalUnits == original.Where(row => row.Institutional).Sum(row => row.Units) &&
                    port.ModelIds.SequenceEqual(modelIds), $"public OS port totals and model index match {family.SystemId}/{port.Major}/{port.IsaId}");
            }
        }
        foreach (var isa in snapshot.OperatingSystems.Isas)
        {
            var original = installedByTarget[(null, 0, isa.IsaId)];
            var bare = game.GetAnnualInstallations(null, 0, isa.IsaId);
            var runtimeBare = game.GetAnnualInstallations(WorldAnnualOsQueries.BareTargetId(isa.IsaId), 1, isa.IsaId);
            Require(game.ResolveIsaName(isa.IsaId) == isa.Name && bare.Sum(row => row.Units) == original.Sum(row => row.Units) &&
                bare.SequenceEqual(runtimeBare), $"public queries reconcile bare target aliases for {isa.IsaId}");
        }
        var softwareTargets = snapshot.Products.Where(product => product.Kind == WorldAnnualProductKind.Software)
            .ToDictionary(product => product.Id, product => product.PlatformTarget, StringComparer.Ordinal);
        int imported = 0;
        foreach (var row in game.RivalSoftwareReleases())
        {
            var release = row.Release;
            if (release.Plan?.DesktopId is not { } id || !softwareTargets.TryGetValue(id, out var build)) continue;
            var support = release.ProductLine.SupportedSystems.Single();
            Require(support.SystemId == (build.SystemId ?? WorldAnnualOsQueries.BareTargetId(build.IsaId)) &&
                support.MajorVersion == (build.SystemId == null ? 1 : build.Major) &&
                support.DevelopmentInstructionSets.SequenceEqual(new[] { build.IsaId }),
                $"imported annual software retains its exact released target: {id}");
            imported++;
        }
        foreach (var market in new[] { full, audience })
        {
            var actual = market.Devices.Where(row => hardware.ContainsKey(row.DeviceId)).GroupBy(row =>
                (Region: row.RegionId, Hardware: row.DeviceId, System: row.SystemId, Major: row.MajorVersion, Isa: row.IsaId, Bare: row.IsBareMetal))
                .ToDictionary(group => group.Key, group => (Units: group.Sum(row => row.ActiveUnits), Audience: group.Sum(row => row.AudienceUnits)));
            Require(actual.Count == expected.Count, $"annual market contains all {expected.Count} installed cohort keys, got {actual.Count}");
            foreach (var row in expected)
                Require(actual.TryGetValue(row.Key, out var values) && values.Units == row.Value.Units &&
                    Math.Abs(values.Audience - row.Value.Audience) < .00001, $"annual market reconciles cohort {row.Key}");
        }
        foreach (var systems in full.Devices.Where(row => row.SystemId != null).GroupBy(row => row.SystemId))
        {
            double units = systems.Sum(row => row.ActiveUnits);
            Require(game.ReadTechMarketSystemUnits(systems.Key) == units && audience.SystemUnits(systems.Key) == units,
                $"annual market direct OS total {systems.Key}");
        }
        foreach (var isas in full.Devices.Where(row => row.IsaId != null).GroupBy(row => row.IsaId))
        {
            double units = isas.Sum(row => row.ActiveUnits);
            Require(game.ReadTechMarketIsaUnits(isas.Key) == units && audience.IsaUnits(isas.Key) == units,
                $"annual market direct ISA total {isas.Key}");
        }
        int readinessChecks = 0;
        var liveLanguages = game.TechAvailability.AvailableLanguageIds.ToHashSet(StringComparer.Ordinal);
        var installedIsas = expected.Keys.Select(key => key.Isa).ToHashSet(StringComparer.Ordinal);
        foreach (var port in snapshot.OperatingSystems.Versions.SelectMany(version => version.Ports).Where(port => installedIsas.Contains(port.IsaId)))
            foreach (string language in port.LanguageIds.Where(liveLanguages.Contains))
            {
                Require(game.IsaLanguageReady(language, port.IsaId), $"public port language is ready for ISA {language}/{port.IsaId}");
                readinessChecks++;
            }
        foreach (var region in snapshot.Regions)
        {
            var eligible = installs.Where(row => row.RegionId == region.RegionId).GroupBy(row =>
                (Hardware: row.HardwareId, System: row.SystemId ?? WorldAnnualOsQueries.BareTargetId(hardware[row.HardwareId].InstructionSetId),
                    Major: row.SystemId == null ? 1 : row.Major)).ToDictionary(group => group.Key,
                        group => group.Sum(row => row.Units * (row.Institutional ? .15 : 1)));
            var devices = game.GameDeviceCohorts(region.RegionId, Platform.PC, 0).Where(row => hardware.ContainsKey(row.Hardware))
                .GroupBy(row => (row.Hardware, row.System, row.Major)).ToDictionary(group => group.Key, group => group.Sum(row => row.Units));
            Require(devices.Count == eligible.Count && eligible.All(row => devices.TryGetValue(row.Key, out double units) && Math.Abs(units - row.Value) < .00001),
                $"annual game device coverage reconciles household installations and eligible institutional seats in {region.RegionId}");
        }
        GD.Print($"ATLAS_OS MARKET year={opening.Cutoff.Year} seed={opening.WorldSeed} cohorts={expected.Count} " +
            $"units={expected.Values.Sum(row => row.Units)} audience={expected.Values.Sum(row => row.Audience):F2} ready={readinessChecks} " +
            $"platforms={game.AnnualPlatforms().Count()} imported={imported}");
    }

    private async Task CheckAnnualOsLegacy(int version)
    {
        const int year = 1980;
        Require(version is >= 1 and <= 4, "legacy annual version is 1 through 4");
        var candidate = Generate(year, Seed, rulesVersion: $"annual-world/{version}");
        var (game, _, _) = await BootCareer(year, Seed, 1, candidate, injectOpening: true);
        var rows = game.ReadTechMarket().Devices.ToArray();
        Require(rows.Length > 0 && game.AnnualPlatforms().Any() && game.AnnualHistory.Snapshot.OperatingSystems == null,
            "legacy annual career launches with its original derived systems and devices");
        string slot = $"user://atlas-os-v{version}.json";
        Require(game.ApplySaveSlot(slot, true) && game.ApplySaveSlot(slot, false), "production annual OS fallback save and load");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        CheckIdentity(game, candidate);
        Require(game.ReadTechMarket().Devices.SequenceEqual(rows) && game.AnnualHistory.Snapshot.OperatingSystems == null,
            "legacy reload preserves market rows and omits V5 OS data");
        GD.Print($"ATLAS_OS LEGACY version={version} year={year} devices={rows.Length} hash={candidate.SnapshotHash}");
    }

    private async Task CheckAnnualOsHistorical()
    {
        const int year = 2010;
        var (game, _, _) = await BootCareer(year, Seed, 1, null, historical: true);
        var physical = game.ReadTechMarket().Devices.ToArray();
        Require(physical.Any(row => row.Form == MarketDeviceForm.Computer) && !game.AnnualPlatforms().Any(),
            "historical career still uses dated catalog computers and has no annual platforms");
        const string slot = "user://atlas-os-historical.json";
        Require(game.ApplySaveSlot(slot, true) && game.ApplySaveSlot(slot, false), "production historical OS fallback save and load");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Require(game.IsHistoricalOpening && game.AnnualHistory == null && game.ReadTechMarket().Devices.SequenceEqual(physical),
            "historical reload retains catalog market rows and no annual archive");
        GD.Print($"ATLAS_OS HISTORICAL year={year} devices={physical.Length}");
    }
}
