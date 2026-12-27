#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;

public partial class UnitMigrationProbe : Node
{
    private const string Scene = "res://dev_tests/unit_migration/unit_migration.tscn";
    private const string Checkpoints = "user://studios/.dm-unit-checkpoints/";
    private const string FixtureGroup = "migration-fixture";
    private const string FixtureLayer = "migration-fixture-origin";
    private const ulong Seed = 197601;

    public override async void _Ready()
    {
        try
        {
            Check(SceneFilePath == Scene && SteamManager.QaIsolationActive && DisplayServer.GetName() == "headless",
                "launch the isolated Debug headless scene");
            Check(Guid.TryParse(OS.GetEnvironment("GDT_UNIT_MIGRATION_QA_MVID"), out var expected) &&
                expected == typeof(GameManager).Module.ModuleVersionId, "loaded assembly matches the launcher lock");
            if (OS.GetCmdlineUserArgs().SequenceEqual(new[] { "atomic-save" }))
            {
                VerifyAtomicSave(await StartCareer());
                GD.Print("UNIT_MIGRATION ATOMIC_SAVE PASS");
                GetTree().Quit(0);
                return;
            }
            if (OS.GetCmdlineUserArgs().SequenceEqual(new[] { "bank-saves" }))
            {
                var bankGame = await StartCareer(2000, 198001);
                bankGame.QaUnitMigrationRegisterBankOpening();
                Check(bankGame.StepIndustryMonth() && bankGame.GameMonth == 1, "commit the independent bank opening at M1");
                VerifyRivalBankSaves(bankGame);
                GD.Print("UNIT_MIGRATION BANK_SAVES PASS");
                GetTree().Quit(0);
                return;
            }
            string folder = StudioSaveLibrary.FullPath(Checkpoints);
            Check(!Directory.Exists(folder), "start in a fresh QA profile");
            var game = await StartCareer();
            Check(game.QaUnitMigrationSave("user://baseline.json"), "save M0 template");
            using var template = SaveFileIO.Read("user://baseline.json");
            VerifyLegacy(game, template.RootElement, folder, marked: true);
            VerifyLegacy(game, template.RootElement, folder, marked: false);
            VerifyEnterprise(game, template.RootElement, folder);
            VerifyBadSaves(game, template.RootElement, folder);
            VerifyTechnologyDiffusion(game, template.RootElement, folder);
            VerifyArrivalArchive(game);
            VerifyCompetitorObservationSaves(game);
            GD.Print("UNIT_MIGRATION PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"UNIT_MIGRATION FAIL {error}");
            GetTree().Quit(1);
        }
    }

    private async Task<GameManager> StartCareer(int year = 1960, ulong seed = Seed)
    {
        GlobalSettings.EnsureLoaded();
        Loc.Init();
        GlobalSettings.NewGame = GlobalSettings.IndustryCareerStarted = GlobalSettings.TutorialCompleted = true;
        GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        GD.Seed(seed);
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.SetIndustryReplaySeed(seed);
        const string economy = "USA";
        string region = EconomicRegionCatalog.ForEconomy(economy);
        game.SetCareerOpening(year, region, WorldOpening.For(year).Area(region).StandardCash, economy);
        game.Founder.HasCreated = true;
        game.Founder.CompanyName = "QA Unit Migration";
        game.Paused = true;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        for (int frame = 0; frame < 240 && (game.AnnualHistory == null || game.Engines.Count == 0 ||
            game.UiLayer.FindChild("ToggleTime", true, false) == null); frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check(game.AnnualHistory != null && game.HasStudioClock && game.GameMonth == 0, "production M0 career");
        Check(game.OpeningSnapshot?.Year == year && game.CampaignStartYear == year && game.HomeRegion == region &&
            game.Engines.Count > 0 && game.UiLayer.FindChild("ToggleTime", true, false) != null, "complete formal opening");
        game.SetStudioClockPaused(true);
        game.SetProcess(false);
        game.CloseAll();
        return game;
    }

    private static void VerifyLegacy(GameManager game, JsonElement template, string folder, bool marked)
    {
        string label = marked ? "v1" : "unmarked";
        string source = $"user://{label}.json";
        string current = $"user://{label}-resaved.json";
        var legacy = LegacyFixture(template, marked);
        byte[] bytes = PutFixture(source, legacy);
        string sourceHash = Convert.ToHexString(SHA256.HashData(bytes));
        string checkpoint = Path.Combine(folder, sourceHash + ".json");
        var before = CheckpointNames(folder);
        Check(SaveFileIO.Inspect(source, out _, out _), $"{label} menu preview");
        using (var preview = SaveFileIO.Read(source))
        {
            _ = SaveFileIO.LoadRoot(preview.RootElement, out _, out var candidate);
            Check(candidate.Kernel.DynamicMarket.Version == 1, $"{label} compatibility preview remains V1");
        }
        Check(before.SequenceEqual(CheckpointNames(folder)), $"{label} preview does not write checkpoints");
        SameBytes(source, bytes, $"{label} preview preserves source");

        Check(game.QaUnitMigrationLoad(source), $"{label} production load");
        var market = game.DynamicMarket;
        var receipt = market.UnitMigration;
        Check(market.Version == DmCoreState.CurrentVersion && market.UnitRulesVersion == DmUnitIntegrationMigration.RuleVersion &&
            receipt?.SourceSha256 == sourceHash && receipt.SourceClockMonth == 0 && receipt.SourceKernelMonth == 0 &&
            receipt.SourceMarketMonth == -1 && market.CountryUnits.Month == -1, $"{label} migration version, source and watermarks");
        SameBytes(source, bytes, $"{label} migration preserves source");
        Check(CheckpointNames(folder).Length == before.Length + 1 &&
            File.ReadAllBytes(checkpoint).SequenceEqual(bytes) &&
            DmUnitIntegrationMigration.ReadRollbackCheckpoint(receipt).SequenceEqual(bytes), $"{label} rollback source bytes");
        using (var rollback = JsonDocument.Parse(DmUnitIntegrationMigration.ReadRollbackCheckpoint(receipt)))
        {
            _ = SaveFileIO.LoadRoot(rollback.RootElement, out _, out var candidate);
            Check(candidate.Kernel.DynamicMarket.Version == 1, $"{label} rollback remains readable via V1 compatibility");
        }

        File.SetLastWriteTimeUtc(checkpoint, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var checkpointTime = File.GetLastWriteTimeUtc(checkpoint);
        var checkpointNames = CheckpointNames(folder);
        Check(game.QaUnitMigrationLoad(source) && game.DynamicMarket.UnitMigration == receipt, $"{label} repeat migration receipt");
        Check(checkpointNames.SequenceEqual(CheckpointNames(folder)) && File.GetLastWriteTimeUtc(checkpoint) == checkpointTime,
            $"{label} repeat migration does not rewrite original checkpoint");
        SameBytes(source, bytes, $"{label} repeat load preserves source");

        VerifyHouseholdSlots(game.DynamicMarket.Cohorts);
        Check(game.QaUnitMigrationSave(current), $"{label} write V3");
        using (var saved = SaveFileIO.Read(current))
        {
            var root = saved.RootElement;
            var savedMarket = root.GetProperty("industryCampaign").GetProperty("Kernel").GetProperty("DynamicMarket");
            Check(savedMarket.GetProperty("Version").GetInt32() == DmCoreState.CurrentVersion &&
                savedMarket.GetProperty("UnitMigration").Deserialize<DmUnitMigrationReceipt>() == receipt &&
                savedMarket.GetProperty("CountryUnits").GetProperty("Month").GetInt32() == -1, $"{label} durable consumer state in V3");
            var provenanceOnly = JsonObject.Create(root);
            Market(provenanceOnly)["UnitMigration"]["SourceSha256"] = new string('A', 64);
            Check(IndustryReplayWorld.Hash(root.GetRawText()) == IndustryReplayWorld.Hash(provenanceOnly.ToJsonString()),
                $"{label} checkpoint provenance excluded from world hash");
            var changedMoney = JsonObject.Create(root);
            var groups = Market(changedMoney)["Cohorts"]["Groups"].AsArray();
            var group = groups.Single(row => row["Id"].GetValue<string>() == FixtureGroup);
            var cell = group["SavingsBuckets"][0]["Cells"][0];
            cell["SavingsMinor"] = cell["SavingsMinor"].GetValue<long>() + 1;
            Check(IndustryReplayWorld.Hash(root.GetRawText()) != IndustryReplayWorld.Hash(changedMoney.ToJsonString()),
                $"{label} exact savings included in world hash");
        }

        string heldCheckpoint = checkpoint + ".held";
        File.Move(checkpoint, heldCheckpoint);
        try
        {
            Check(game.QaUnitMigrationLoad(current) && game.DynamicMarket.UnitMigration == receipt && !File.Exists(checkpoint),
                $"{label} V3 reload works without the machine-local V1 checkpoint");
        }
        finally { File.Move(heldCheckpoint, checkpoint, overwrite: true); }
        Check(checkpointNames.SequenceEqual(CheckpointNames(folder)), $"{label} V3 reload leaves existing checkpoints alone");
        AssertArchivedSlots(game.DynamicMarket.Cohorts);
        Check(game.GetDmUnitCountrySnapshot("USA") != null, $"{label} successful V3 load publishes a country view");
        string observationsBefore = game.IndustryWorldHash();
        for (int i = 0; i < 3; i++)
        {
            _ = game.GetDmUnitCountrySnapshot("USA");
            _ = game.GetDmUnitRegionSnapshot(EconomicRegionCatalog.ForEconomy("USA"));
            _ = game.GetDmUnitCompanySnapshot();
            _ = SaveFileIO.Inspect(current, out _, out _);
        }
        Check(game.IndustryWorldHash() == observationsBefore, $"{label} observation plans leave world hash unchanged");
        SameBytes(source, bytes, $"{label} V3 writes preserve V1 source");

        byte[] invalid = Encoding.UTF8.GetBytes("{}");
        File.WriteAllBytes(checkpoint, invalid);
        try
        {
            ExpectInvalidCheckpoint(receipt, label);
            Check(!game.QaUnitMigrationLoad(source), $"{label} corrupt checkpoint blocks migration before swapping worlds");
            Check(File.ReadAllBytes(checkpoint).SequenceEqual(invalid) && game.IndustryWorldHash() == observationsBefore,
                $"{label} corrupt checkpoint is not overwritten and the live world is preserved");
            Check(game.QaUnitMigrationLoad(current), $"{label} restore valid V3 after refused migration");
        }
        finally { File.WriteAllBytes(checkpoint, bytes); }
        GD.Print($"UNIT_MIGRATION CASE {label} {sourceHash}");
    }

    private static void VerifyEnterprise(GameManager game, JsonElement template, string folder)
    {
        const string source = "user://enterprise-v2.json";
        const string current = "user://enterprise-v3.json";
        var fixture = JsonObject.Create(template);
        Market(fixture)["Version"] = DmCoreState.ConsumerVersion;
        Market(fixture).Remove("Enterprise");
        var bytes = PutFixture(source, fixture);
        var before = CheckpointNames(folder);
        Check(SaveFileIO.Inspect(source, out _, out _), "V2 preview");
        using (var preview = SaveFileIO.Read(source))
        {
            _ = SaveFileIO.LoadRoot(preview.RootElement, out _, out var candidate);
            Check(candidate.Kernel.DynamicMarket.Version == DmCoreState.ConsumerVersion &&
                candidate.Kernel.DynamicMarket.Enterprise == null, "V2 preview retains the consumer-only format");
        }
        Check(before.SequenceEqual(CheckpointNames(folder)), "V2 preview leaves checkpoints untouched");
        Check(game.QaUnitMigrationLoad(source), "V2 production load");
        var enterprise = game.DynamicMarket.Enterprise;
        var receipt = enterprise?.Migration;
        string hash = Convert.ToHexString(SHA256.HashData(bytes));
        Check(game.DynamicMarket.Version == DmCoreState.CurrentVersion && enterprise != null &&
            enterprise.EffectiveMonth == 1 && enterprise.LastCommittedMonth == 0 &&
            enterprise.EnterpriseRulesVersion == DmEnterpriseState.CurrentRulesVersion &&
            receipt?.SourceFormat == DmCoreState.ConsumerVersion && receipt.SourceSha256 == hash, "V2 enterprise activation");
        SameBytes(source, bytes, "V2 migration preserves source bytes");
        using (var rollback = JsonDocument.Parse(DmUnitIntegrationMigration.ReadEnterpriseRollbackCheckpoint(receipt)))
        {
            _ = SaveFileIO.LoadRoot(rollback.RootElement, out _, out var candidate);
            Check(candidate.Kernel.DynamicMarket.Version == DmCoreState.ConsumerVersion &&
                candidate.Kernel.DynamicMarket.Enterprise == null, "enterprise rollback restores the V2 candidate");
        }
        Check(DmUnitIntegrationMigration.ReadEnterpriseRollbackCheckpoint(receipt).SequenceEqual(bytes), "enterprise rollback bytes");
        var after = CheckpointNames(folder);
        Check(after.Length == before.Length + 1 && game.QaUnitMigrationSave(current), "V3 save and one checkpoint");
        string checkpoint = Path.Combine(folder, hash + ".json");
        string hidden = checkpoint + ".held";
        File.Move(checkpoint, hidden);
        try
        {
            Check(game.QaUnitMigrationLoad(current) && game.DynamicMarket.Enterprise.Migration == receipt &&
                !File.Exists(checkpoint), "V3 reload retains enterprise rules without the local checkpoint");
        }
        finally { File.Move(hidden, checkpoint, overwrite: true); }
        Check(after.SequenceEqual(CheckpointNames(folder)), "V3 reload leaves checkpoints untouched");

        using var saved = SaveFileIO.Read(current);
        string committedHash = IndustryReplayWorld.Hash(saved.RootElement.GetRawText());
        var changedReceipt = JsonObject.Create(saved.RootElement);
        Market(changedReceipt)["Enterprise"]["Migration"]["SourceSha256"] = new string('A', 64);
        Check(committedHash == IndustryReplayWorld.Hash(changedReceipt.ToJsonString()), "enterprise migration provenance excluded from replay hash");
        var changedRule = JsonObject.Create(saved.RootElement);
        Market(changedRule)["Enterprise"]["EnterpriseRulesVersion"] = 99;
        Check(committedHash != IndustryReplayWorld.Hash(changedRule.ToJsonString()), "enterprise rules included in replay hash");
        File.WriteAllBytes(checkpoint, Encoding.UTF8.GetBytes("{}"));
        try
        {
            bool rejected = false;
            try { _ = DmUnitIntegrationMigration.ReadEnterpriseRollbackCheckpoint(receipt); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "corrupt enterprise rollback checkpoint rejected");
        }
        finally { File.WriteAllBytes(checkpoint, bytes); }
        var bad = JsonObject.Create(saved.RootElement);
        Market(bad)["Enterprise"]["LastCommittedMonth"] = 1;
        Reject("bad-enterprise-watermark", bad);
        var missing = JsonObject.Create(saved.RootElement);
        Market(missing).Remove("Enterprise");
        Reject("missing-enterprise-block", missing);
        var missingPrefix = JsonObject.Create(saved.RootElement);
        Market(missingPrefix)["Enterprise"].AsObject().Remove("Prefix");
        Reject("missing-enterprise-prefix", missingPrefix);
        var unsupported = JsonObject.Create(saved.RootElement);
        Market(unsupported)["Enterprise"]["EnterpriseRulesVersion"] = 99;
        Reject("unknown-enterprise-rules", unsupported);
        GD.Print($"UNIT_MIGRATION CASE consumer-v2 {hash}");

        void Reject(string name, JsonObject changed)
        {
            string path = $"user://{name}.json";
            PutFixture(path, changed);
            string beforeHash = game.IndustryWorldHash();
            Check(!SaveFileIO.Inspect(path, out _, out _) && !game.QaUnitMigrationLoad(path), $"{name} rejected");
            Check(beforeHash == game.IndustryWorldHash() && after.SequenceEqual(CheckpointNames(folder)),
                $"{name} preserves world and rollback checkpoints");
        }
    }

    private static void VerifyHouseholdSlots(DmCohortState cohorts)
    {
        var group = cohorts.Groups.Single(row => row.Id == FixtureGroup);
        var layer = group.Layers.Single();
        Check(layer.Id == FixtureLayer && layer.Count == 4 && layer.HouseholdSpans.Count == 0 &&
            layer.WalletMinor == 120 && layer.LockedMinor == 7 && layer.HardwareSavingsMinor == 11,
            "migration leaves exact old layer unsigned and its original book intact");
        var (selected, remaining) = DmCohortService.Split(layer, 2, Seed, 0, "qa-migration", 0, "test");
        Check(selected.HouseholdSpans.SequenceEqual(new[] { new DmCountryHouseholdSpan(FixtureLayer, 0, 2) }) &&
            remaining.HouseholdSpans.SequenceEqual(new[] { new DmCountryHouseholdSpan(FixtureLayer, 2, 2) }),
            "first split keeps the legacy origin and both disjoint intervals");
        selected.HardwareSavingsMinor = 9;
        group.Layers = [selected, remaining];
        DmCohortService.PackSavings(cohorts);
        AssertArchivedSlots(cohorts);
    }

    private static void AssertArchivedSlots(DmCohortState cohorts)
    {
        var group = cohorts.Groups.Single(row => row.Id == FixtureGroup);
        Check(group.SavingsBuckets != null && group.Layers.Count == 0, "archive owns savings");
        var exact = DmCohortService.ReadExactLayers(group).OrderBy(row => row.HouseholdSpans.Single().Start).ToArray();
        Check(exact.Length == 2 && exact[0].HouseholdSpans.Single() == new DmCountryHouseholdSpan(FixtureLayer, 0, 2) &&
            exact[1].HouseholdSpans.Single() == new DmCountryHouseholdSpan(FixtureLayer, 2, 2) &&
            exact.All(row => row.Count == 2 && row.WalletMinor == 120 && row.LockedMinor == 7) &&
            exact[0].HardwareSavingsMinor == 9 && exact[1].HardwareSavingsMinor == 11 && group.Layers.Count == 0,
            "archive roundtrip preserves exact per-slot balances and household identities");
    }

    private static void VerifyBadSaves(GameManager game, JsonElement template, string folder)
    {
        string[] before = CheckpointNames(folder);
        string beforeWorld = game.IndustryWorldHash();
        var corruptLedger = LegacyFixture(template, marked: true);
        var groups = Market(corruptLedger)["Cohorts"]["Groups"].AsArray();
        groups[groups.Count - 1]["Layers"][0]["WalletMinor"] = -1;
        Reject("bad-ledger", corruptLedger);
        var unsupported = LegacyFixture(template, marked: true);
        Market(unsupported)["Version"] = 99;
        Reject("unknown-version", unsupported);
        var truncatedV2 = LegacyFixture(template, marked: true);
        Market(truncatedV2)["Version"] = 2;
        Market(truncatedV2)["UnitRulesVersion"] = DmUnitIntegrationMigration.RuleVersion;
        Reject("missing-v2-country-book", truncatedV2);

        void Reject(string name, JsonObject fixture)
        {
            string path = $"user://{name}.json";
            var bytes = PutFixture(path, fixture);
            Check(!SaveFileIO.Inspect(path, out _, out _) && !game.QaUnitMigrationLoad(path), $"{name} rejected by preview and production load");
            Check(game.GetDmUnitCountrySnapshot("USA") == null && game.GetDmUnitCompanySnapshot() == null &&
                game.IndustryWorldHash() == beforeWorld, $"{name} clears views and preserves live economic state");
            SameBytes(path, bytes, $"{name} rejected bytes unchanged");
            Check(before.SequenceEqual(CheckpointNames(folder)), $"{name} leaves checkpoints unchanged");
        }
    }

    private static void VerifyTechnologyDiffusion(GameManager game, JsonElement template, string folder)
    {
        const string field = nameof(IndustryCampaignData.TechnologyDiffusion);
        const string techId = "applied.compiler.ir";
        var absent = LegacyV2();
        LoadAndRoundtrip("absent", absent, null);

        var evidenced = LegacyV2();
        var inherited = new WorldTechEvidence(techId, GameManager.PlayerTechCompany, WorldTechEvidenceKind.Snapshot,
            "qa_legacy_opening", 0, "qa/diffusion/opening-compiler");
        evidenced["worldTech"]["evidence"].AsArray().Add(JsonSerializer.SerializeToNode(inherited));
        var definition = AppliedResearchCatalog.Find(techId);
        var expected = new TechnologyEngineeringOrder(0, Work: TechnologyDiffusion.RequiredWork(definition.Info.RequiredManMonths),
            QualifiedMonth: 0);
        LoadAndRoundtrip("evidenced", evidenced, expected);

        var explicitNull = LegacyV2();
        explicitNull["industryCampaign"].AsObject()[field] = null;
        Reject("null", explicitNull);
        var unknown = LegacyV2();
        unknown["industryCampaign"].AsObject()[field] = JsonSerializer.SerializeToNode(TechnologyDiffusionBook.Empty with { Version = 99 });
        Reject("unknown-version", unknown);
        GD.Print("UNIT_MIGRATION DIFFUSION PASS absent evidenced null unknown-version");

        JsonObject LegacyV2()
        {
            var fixture = JsonObject.Create(template);
            var market = Market(fixture);
            market["Version"] = DmCoreState.ConsumerVersion;
            market.Remove("Enterprise");
            Check(fixture["industryCampaign"].AsObject().Remove(field), "M0 opening supplies a diffusion book");
            return fixture;
        }

        void LoadAndRoundtrip(string label, JsonObject fixture, TechnologyEngineeringOrder expectedOrder)
        {
            string path = $"user://diffusion-{label}-v2.json";
            string current = $"user://diffusion-{label}-v3.json";
            byte[] bytes = PutFixture(path, fixture);
            var before = CheckpointNames(folder);
            Check(SaveFileIO.Inspect(path, out _, out _), $"diffusion {label} preview");
            using (var preview = SaveFileIO.Read(path))
            {
                _ = SaveFileIO.LoadRoot(preview.RootElement, out _, out var candidate);
                Check(candidate.Kernel.DynamicMarket.Version == DmCoreState.ConsumerVersion, $"diffusion {label} preview stays V2");
                CheckBook(candidate.TechnologyDiffusion, expectedOrder);
            }
            Check(before.SequenceEqual(CheckpointNames(folder)), $"diffusion {label} preview does not write checkpoints");
            Check(game.QaUnitMigrationLoad(path) && game.DynamicMarket.Version == DmCoreState.CurrentVersion,
                $"diffusion {label} production upgrade to V3");
            CheckBook(game.QaUnitMigrationDiffusion, expectedOrder);
            byte[] rollback = DmUnitIntegrationMigration.ReadEnterpriseRollbackCheckpoint(game.DynamicMarket.Enterprise.Migration);
            Check(rollback.SequenceEqual(bytes), $"diffusion {label} rollback preserves original omission and evidence");
            SameBytes(path, bytes, $"diffusion {label} source remains unchanged");
            Check(game.QaUnitMigrationSave(current), $"diffusion {label} V3 save");
            using (var saved = SaveFileIO.Read(current))
            {
                bool present = saved.RootElement.GetProperty("industryCampaign").TryGetProperty(field, out var book);
                Check(present == (expectedOrder != null), $"diffusion {label} expected serialized field presence");
                if (present) CheckBook(book.Deserialize<TechnologyDiffusionBook>(), expectedOrder);
            }
            string committed = game.IndustryWorldHash();
            var after = CheckpointNames(folder);
            Check(game.QaUnitMigrationLoad(current) && game.IndustryWorldHash() == committed, $"diffusion {label} V3 reload preserves world hash");
            CheckBook(game.QaUnitMigrationDiffusion, expectedOrder);
            Check(after.SequenceEqual(CheckpointNames(folder)), $"diffusion {label} V3 reload does not migrate again");
        }

        void CheckBook(TechnologyDiffusionBook book, TechnologyEngineeringOrder expectedOrder)
        {
            if (expectedOrder == null)
                Check(book == null, "absent diffusion without engineering evidence remains absent");
            else
                Check(book is { Version: 1 } && book.Engineering.Count == 1 &&
                    book.Engineering.TryGetValue(techId, out var actual) && actual == expectedOrder && book.PublicMarkets.Count == 0,
                    "only the evidenced engineering qualification is recovered");
        }

        void Reject(string label, JsonObject fixture)
        {
            string path = $"user://diffusion-{label}.json";
            byte[] bytes = PutFixture(path, fixture);
            var before = CheckpointNames(folder);
            string world = game.IndustryWorldHash();
            Check(!SaveFileIO.Inspect(path, out _, out _), $"diffusion {label} preview rejected");
            Check(!game.QaUnitMigrationLoad(path), $"diffusion {label} production load rejected");
            Check(world == game.IndustryWorldHash() && before.SequenceEqual(CheckpointNames(folder)),
                $"diffusion {label} preserves live world and checkpoints");
            SameBytes(path, bytes, $"diffusion {label} rejected bytes unchanged");
        }
    }

    private static JsonObject LegacyFixture(JsonElement template, bool marked)
    {
        var root = JsonObject.Create(template);
        var market = Market(root);
        market.Remove("Enterprise");
        market.Remove("CountryUnits");
        market.Remove("UnitRulesVersion");
        market.Remove("UnitMigration");
        if (marked) market["Version"] = 1;
        else market.Remove("Version");
        var group = new DmCohortGroup
        {
            Id = FixtureGroup, EconomyId = "USA", ClassId = "0", PurposeId = "household", CurrencyId = "CNY",
            Layers = [new() { Id = FixtureLayer, Count = 4, WalletMinor = 120, LockedMinor = 7, HardwareSavingsMinor = 11 }]
        };
        var groupJson = JsonSerializer.SerializeToNode(group).AsObject();
        groupJson["Layers"][0].AsObject().Remove("HouseholdSpans");
        market["Cohorts"]["Groups"].AsArray().Add(groupJson);
        return root;
    }

    private static JsonObject Market(JsonObject root) => root["industryCampaign"]["Kernel"]["DynamicMarket"].AsObject();

    private static string[] CheckpointNames(string folder) => Directory.Exists(folder)
        ? Directory.GetFiles(folder).Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal).ToArray() : [];

    private static byte[] PutFixture(string path, JsonObject fixture)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(fixture.ToJsonString());
        File.WriteAllBytes(StudioSaveLibrary.FullPath(path), bytes);
        return bytes;
    }

    private static void SameBytes(string path, byte[] expected, string message) =>
        Check(File.ReadAllBytes(StudioSaveLibrary.FullPath(path)).SequenceEqual(expected), message);

    private static void ExpectInvalidCheckpoint(DmUnitMigrationReceipt receipt, string label)
    {
        try { _ = DmUnitIntegrationMigration.ReadRollbackCheckpoint(receipt); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException($"{label} corrupt rollback was accepted");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

public partial class GameManager
{
    internal TechnologyDiffusionBook QaUnitMigrationDiffusion => Industry.TechnologyDiffusion;
    internal bool QaUnitMigrationSave(string path) => SaveGame(path);
    internal bool QaUnitMigrationLoad(string path) => LoadGame(path);
}
#endif
