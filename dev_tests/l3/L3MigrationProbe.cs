#if DEBUG
using System;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

public partial class L3MigrationProbe : Node
{
    private const int SavedMonth = 17;
    private const ulong Seed = 509;

    public override void _Ready()
    {
        try
        {
            Check(DisplayServer.GetName() == "headless" && SteamManager.QaIsolationActive && !SteamManager.Initialized,
                "start the scene with the isolated Godot Debug profile");
            using (var legacy = JsonDocument.Parse("{\"__version\":2}"))
                Check(SaveFileIO.ReadFormatVersion(legacy.RootElement)==0,"legacy format");
            using (var current = JsonDocument.Parse("{\"saveFormatVersion\":1}"))
                Check(SaveFileIO.ReadFormatVersion(current.RootElement)==1,"current format");
            foreach (string value in new[]{"2","0","null","\"1\"","1,\"saveFormatVersion\":1"})
            {
                using var invalid = JsonDocument.Parse("{\"saveFormatVersion\":" + value + "}");
                try { SaveFileIO.ReadFormatVersion(invalid.RootElement); throw new InvalidOperationException("Invalid version accepted"); }
                catch (JsonException) { }
            }
            Run(streaming: false);
            Run(streaming: true);
            GD.Print("L3_MIGRATION_PROBE PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"L3_MIGRATION_PROBE FAIL {error}");
            GetTree().Quit(1);
        }
    }

    private static void Run(bool streaming)
    {
        const string region = "NA";
        var state = new IndustryCampaignData { LastMonth = SavedMonth, Kernel = IndustryKernelState.FromMonth(SavedMonth) };
        state.CompanyRegister.Register("annual/NA/firm/1");
        state.CompanyRegister.Register("studio/probe");
        state.Population.Active.Add(new() { Id = 2, Name = "Probe studio" });
        state.Population.PlayerHardwareReceipts = 12_345;
        state.GarageContracts.PublisherTrust = 2;
        var order = new CommissionOrder(CommissionService.Art, 600, 16, 18, 18) { F17Vendor = "Probe vendor", F17Escrow = 600 };
        state.F17RivalCommissions.Add(new("Probe studio", 3, order));
        state.F17RivalCommissions.Add(new("Probe studio", 4, order with { F17Vendor = null, F17Escrow = 0 })
            { BackgroundTerms = new(region, "probe/work/4") });
        state.Background = new L3World { Month = SavedMonth - 1, Seed = Seed + 1 };
        var oldRegion = new L3Region { Id = region, Wage = 1_000m, FreeWorkers = 9, Wallet = 700m, Savings = 200m };
        var oldBucket = new L3Bucket { Sector = "local", Staff = 2, Cash = 400m, Capacity = 3_000m };
        state.Background.Regions.Add(oldRegion);
        oldRegion.Buckets.Add(oldBucket);
        state.Background.AddBatch(oldBucket, 2, 14, "old-pool");
        var campaign = JsonNode.Parse(CampusPersistence.WriteCampaign(state)).AsObject();
        string oldPool = JsonSerializer.Serialize(state.Background);
        string books = Books(state);
        string version = nameof(IndustryCampaignData.BackgroundFormatVersion);
        string background = nameof(IndustryCampaignData.Background);
        Check(campaign[version].GetValue<int>() == L3Migration.CurrentVersion, "new saves write the format version");
        Check(JsonSerializer.Serialize(Restore(campaign, streaming).Background) == oldPool, "current pool survives unchanged");

        campaign.Remove(version);
        var legacy = Restore(campaign, streaming);
        Check(legacy.BackgroundFormatVersion == L3Migration.CurrentVersion &&
            JsonSerializer.Serialize(legacy.Background) == oldPool && Books(legacy) == books,
            "unversioned pool, stable company IDs, player books and pending contracts survive unchanged");

        campaign.Remove(background);
        var empty = Restore(campaign, streaming);
        Check(empty.Background.Month == SavedMonth && empty.Background.Regions.Count == 0 && Books(empty) == books,
            "legacy save without annual history remains empty at the saved month");

        var row = new WorldAnnualRegion(region, 1_000_000, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            600_000, 150_000, 1_000m, 120_000m, 0m, "probe", "probe");
        int first = WorldAnnualEngine.FirstYear;
        WorldAnnualYear[] years = [new(first, "probe/0", [row]), new(first + 1, "probe/1", [row with { Employed = 151_000 }])];
        var history = new WorldAnnualHistoryState { WorldSeed = Seed, Years = years };
        string observedYears = JsonSerializer.Serialize(years);
        var expected = L3World.ReplayHistory(Seed, years);
        expected.Month = SavedMonth;
        campaign[nameof(IndustryCampaignData.AnnualHistory)] = JsonSerializer.SerializeToNode(history);
        campaign[background] = JsonSerializer.SerializeToNode(state.Background);
        Check(JsonSerializer.Serialize(Restore(campaign, streaming).Background) == oldPool,
            "annual observations do not replace a saved pool");
        campaign.Remove(background);
        var migrated = Restore(campaign, streaming);
        Check(migrated.Background.Regions.Count == 1 && migrated.Background.ActiveCount > 0 &&
            migrated.BackgroundFormatVersion == L3Migration.CurrentVersion &&
            JsonSerializer.Serialize(migrated.Background) == JsonSerializer.Serialize(expected) && Books(migrated) == books &&
            JsonSerializer.Serialize(migrated.AnnualHistory.Years) == observedYears,
            "valid saved observations rebuild only the L3 ledger without settling any playable month");
        var rewritten = JsonNode.Parse(CampusPersistence.WriteCampaign(migrated)).AsObject();
        var reloaded = Restore(rewritten, streaming);
        Check(JsonSerializer.Serialize(reloaded.Background) == JsonSerializer.Serialize(expected) && Books(reloaded) == books,
            "resaving and loading the converted campaign preserves the reconstructed ledger");

        campaign[background] = null;
        Rejected(campaign, streaming, "Null L3 world");
        campaign[background] = JsonSerializer.SerializeToNode(new L3World { Month = SavedMonth + 1 });
        Rejected(campaign, streaming, "Invalid L3 world");
        campaign[background] = JsonSerializer.SerializeToNode(state.Background);
        campaign[version] = L3Migration.CurrentVersion + 1;
        Rejected(campaign, streaming, "Unsupported L3 background format");
        campaign[version] = L3Migration.CurrentVersion;
        campaign.Remove(background);
        Rejected(campaign, streaming, "Missing L3 world");
    }

    private static string Books(IndustryCampaignData state) => JsonSerializer.Serialize(new
    {
        state.LastMonth, state.Kernel.Month, state.CompanyRegister, state.Population, state.GarageContracts, state.F17RivalCommissions
    });

    private static IndustryCampaignData Restore(JsonObject campaign, bool streaming)
    {
        if (!streaming)
        {
            using var document = JsonDocument.Parse(campaign.ToJsonString());
            return RestoreDecoded(document.RootElement, CampusPersistence.ReadCampaign(document.RootElement));
        }

        string folder = OS.GetUserDataDir();
        using var scratch = SaveFileIO.OpenScratch(folder);
        using (var writer = new Utf8JsonWriter(scratch))
        {
            writer.WriteStartObject();
            writer.WriteNumber("simulationRegionsVersion", 1);
            writer.WritePropertyName("industryCampaign");
            campaign.WriteTo(writer);
            writer.WriteEndObject();
        }
        // Exercise the production reader that strips large books from the root and decodes them lazily.
        var reader = typeof(SaveFileIO).GetMethod("ReadCandidate", BindingFlags.NonPublic | BindingFlags.Static);
        using var load = (SaveFileIO.LoadData)reader.Invoke(null, [scratch, folder, false]);
        var index = load.RootElement.GetProperty("industryCampaign");
        Check(load.DecodeCampaign != null, "the fixture uses the compact streaming path");
        if (campaign.ContainsKey(nameof(IndustryCampaignData.Background)))
            Check(index.GetProperty(nameof(IndustryCampaignData.Background)).ValueKind == JsonValueKind.Null,
                "streaming index records the pool without copying it");
        return RestoreDecoded(index, load.DecodeCampaign());
    }

    private static IndustryCampaignData RestoreDecoded(JsonElement campaign, IndustryCampaignData state)
    {
        L3Migration.Restore(state, campaign, SavedMonth);
        return state;
    }

    private static void Rejected(JsonObject campaign, bool streaming, string message)
    {
        try { _ = Restore(campaign, streaming); }
        catch (JsonException exception) when (exception.Message.Contains(message, StringComparison.Ordinal)) { return; }
        throw new InvalidOperationException("expected a load rejection: " + message);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
