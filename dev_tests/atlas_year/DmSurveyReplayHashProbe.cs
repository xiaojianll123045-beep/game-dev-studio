#if DEBUG
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

public partial class DmSurveyReplayHashProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            Check(SteamManager.QaIsolationActive && DisplayServer.GetName() == "headless", "isolated headless profile required");
            CheckDefaultProjection();
            CheckKernelDigest();
            CheckLegacyInterview();
            CheckSegmentBoundary();
            CheckPagedGenreAndLayout();
            await CheckLiveWorld();
            GD.Print("DM_SURVEY_REPLAY_HASH PASS");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"DM_SURVEY_REPLAY_HASH FAIL {error}");
            GetTree().Quit(1);
        }
    }

    private static void CheckDefaultProjection()
    {
        var legacy = JsonNode.Parse("""
            {"Business":{"Interviews":{"legacy":{"ContractId":"legacy"}}},
             "Survey":{"RecentSamples":[{}],"Departments":{"d":{"InternalSamples":[{}]}},
               "Contracts":{"legacy":{"Periods":[{"Samples":[{}]}]}},"Reports":{"r":{"Samples":[{}]}}}}
            """)!.AsObject();
        string before = Hash(legacy);
        var defaults = legacy.DeepClone().AsObject();
        var business = defaults["Business"]!;
        business["InterviewAuthorizations"] = new JsonObject();
        business["InterviewAuthorizationSequence"] = 0;
        var interview = business["Interviews"]!["legacy"]!;
        interview["Authorization"] = null;
        interview["FromMonth"] = null;
        interview["RevokedMonth"] = null;
        var survey = defaults["Survey"]!;
        survey["CheckoutResponses"] = new JsonObject();
        survey["CheckoutResponseSequence"] = 0;
        survey["CheckoutContacts"] = new JsonArray();
        JsonNode[] samples = [survey["RecentSamples"]![0]!, survey["Departments"]!["d"]!["InternalSamples"]![0]!,
            survey["Contracts"]!["legacy"]!["Periods"]![0]!["Samples"]![0]!, survey["Reports"]!["r"]!["Samples"]![0]!];
        foreach (var sample in samples) sample["InterviewAuthorization"] = null;
        Check(before == Hash(defaults), "only empty defaults project to the legacy shape");

        Changed(business, "InterviewAuthorizationSequence", 2);
        Changed(business, "InterviewAuthorizations", JsonNode.Parse("""{"1":{"Authorization":1}}"""));
        Changed(interview, "Authorization", 1);
        Changed(interview, "FromMonth", 0);
        Changed(interview, "RevokedMonth", 0);
        Changed(survey, "CheckoutResponseSequence", 2);
        Changed(survey, "CheckoutResponses", JsonNode.Parse("""{"1":{"Revoked":true,"RevokedMonth":0}}"""));
        Changed(survey, "CheckoutContacts", JsonNode.Parse("""[{"Contract":"legacy"}]"""));
        foreach (var sample in samples) Changed(sample, "InterviewAuthorization", 1);
        survey["CheckoutResponses"] = JsonNode.Parse("""{"1":{"Revoked":false,"RevokedMonth":null}}""");
        string activeResponse = Hash(defaults);
        survey["CheckoutResponses"]!["1"]!["Revoked"] = true;
        survey["CheckoutResponses"]!["1"]!["RevokedMonth"] = 0;
        Check(Hash(defaults) != activeResponse, "revoking the same checkout response changes the hash");
        string revokedResponse = Hash(defaults);
        survey["CheckoutResponses"]!["1"]!["ConsentOnly"] = true;
        Check(Hash(defaults) != revokedResponse, "checkout consent-only evidence changes the hash");
        survey["CheckoutResponses"] = new JsonObject();
        defaults["Unrelated"] = new JsonObject { ["CheckoutContacts"] = new JsonArray(), ["RevokedMonth"] = null };
        Check(Hash(defaults) != before, "identically named unrelated fields stay in the hash");
        defaults.Remove("Unrelated");
        survey["Contracts"]!["legacy/Periods/[]/Samples"] = JsonNode.Parse("""[{"InterviewAuthorization":null}]""");
        string structural = Hash(defaults);
        survey["Contracts"]!["legacy/Periods/[]/Samples"]![0]!.AsObject().Remove("InterviewAuthorization");
        Check(Hash(defaults) != structural, "a slash-containing ID cannot impersonate a sample path");

        void Changed(JsonNode parent, string key, JsonNode value)
        {
            var prior = parent[key]?.DeepClone();
            parent[key] = value;
            Check(Hash(defaults) != before, $"{key} must affect the world hash");
            parent[key] = prior;
        }
    }

    private static void CheckKernelDigest()
    {
        var kernel = new IndustryKernelState();
        var options = new JsonSerializerOptions { Converters = { new DmGenreArrivalLegacyJsonConverter() } };
        var legacy = JsonSerializer.SerializeToNode(kernel, options)!.AsObject();
        var market = legacy["DynamicMarket"]!.AsObject();
        var survey = market["Survey"]!.AsObject();
        survey.Remove("CheckoutResponses");
        survey.Remove("CheckoutResponseSequence");
        survey.Remove("CheckoutContacts");
        var business = market["Business"]!.AsObject();
        business.Remove("InterviewAuthorizations");
        business.Remove("InterviewAuthorizationSequence");
        string expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(legacy.ToJsonString(options))));
        Check(kernel.Digest() == expected && legacy.Deserialize<IndustryKernelState>(options)!.Digest() == expected,
            "empty and missing survey fields preserve the legacy kernel byte digest");
        kernel.DynamicMarket.Survey.CheckoutResponseSequence = 1;
        Check(kernel.Digest() != expected, "kernel keeps nonzero checkout sequence");
        kernel.DynamicMarket.Survey.CheckoutResponseSequence = 0;
        kernel.DynamicMarket.Business.InterviewAuthorizationSequence = 1;
        Check(kernel.Digest() != expected, "kernel keeps nonzero interview sequence");
        kernel.DynamicMarket.Business.InterviewAuthorizationSequence = 0;
        kernel.DynamicMarket.Survey.CheckoutContacts.Add(new("contract", 0, "metric", 1, "source", 0, DmUnitSurveyReply.Agreed));
        Check(kernel.Digest() != expected, "kernel keeps nonempty checkout contacts");
        kernel.DynamicMarket.Survey.CheckoutContacts.Clear();
        var response = JsonSerializer.Deserialize<DmUnitSurveyResponse>("""{"EvidenceId":"1"}""")!;
        kernel.DynamicMarket.Survey.CheckoutResponses.Add("1", response);
        string active = kernel.Digest();
        Check(active != expected, "kernel keeps nonempty checkout responses");
        kernel.DynamicMarket.Survey.CheckoutResponses["1"] = response with { Revoked = true, RevokedMonth = 0 };
        Check(kernel.Digest() != active, "kernel keeps checkout revocation");
        kernel.DynamicMarket.Survey.CheckoutResponses["1"] = response with { ConsentOnly = true };
        Check(kernel.Digest() != active, "kernel keeps consent-only evidence");
    }

    private static void CheckLegacyInterview()
    {
        const string id = "legacy", buyer = "buyer", supplier = "supplier", metric = "dm.survey.metric.demand";
        var fixture = new DmCoreState();
        var terms = new DmSurveyTerms(new(metric, ["USA"]), DmSurveyMethod.Convenience, 0, 6, 0, 6, 7, 8, 6, 1, 1, 1, 1, 0);
        var sample = new DmSurveySample("buyer/software", DmBusinessInterviewConsent.Source, buyer, "USA", metric, 0, 0, true,
            DmSurveyMethod.Convenience, "authorized_procurement_buyers", "consenting_signed_buyer", Category: "Software",
            Platform: "Computer", Audience: "organization", AuthorizedCompany: supplier, AuthorizedContract: id);
        fixture.Business.Interviews.Add(id, new(id, buyer, supplier, metric, 6));
        fixture.Survey.Contracts.Add(id, new()
        {
            Id = id, Buyer = buyer, Supplier = supplier, Status = DmSurveyContractStatus.Signed,
            BuyerConfirmed = true, SupplierConfirmed = true, RequestedTerms = [terms],
            Periods = [new() { Terms = terms, Status = DmSurveyPeriodStatus.Sampling, Samples = [sample] }]
        });
        var legacy = ToNode(fixture);
        var business = legacy["Business"]!.AsObject();
        business.Remove("InterviewAuthorizations");
        business.Remove("InterviewAuthorizationSequence");
        var migrated = legacy.Deserialize<DmCoreState>()!;
        long? authorization = migrated.Survey.Contracts[id].Periods[0].Samples[0].InterviewAuthorization;
        Check(authorization is > 0 && migrated.Business.InterviewAuthorizations.ContainsKey(authorization.Value),
            "deserialization binds genuine legacy consent to its sample");
        var saved = ToNode(migrated);
        string migratedHash = Hash(saved);
        string migratedDigest = new IndustryKernelState { DynamicMarket = migrated }.Digest();
        Check(Hash(legacy) != migratedHash, "real migration changes the old hash");
        var reloaded = saved.Deserialize<DmCoreState>()!;
        Check(Hash(ToNode(reloaded)) == migratedHash, "migrated save reload preserves the hash");
        Check(new IndustryKernelState { DynamicMarket = reloaded }.Digest() == migratedDigest,
            "migrated save reload preserves the kernel digest");
        Check(DmBusinessInterviewConsent.Revoke(reloaded.Business, id, 2), "revoke migrated consent");
        var revoked = ToNode(reloaded);
        Check(Hash(revoked) != migratedHash && Hash(ToNode(revoked.Deserialize<DmCoreState>()!)) == Hash(revoked),
            "revocation changes the hash and survives reload");
        string revokedDigest = new IndustryKernelState { DynamicMarket = reloaded }.Digest();
        Check(revokedDigest != migratedDigest &&
            new IndustryKernelState { DynamicMarket = revoked.Deserialize<DmCoreState>()! }.Digest() == revokedDigest,
            "revocation changes the kernel digest and survives reload");
    }

    private static void CheckSegmentBoundary()
    {
        const string prefix = "{\"text\":\"";
        // One UTF-8 byte of the emoji is in the first 64 KiB page and three are in the next.
        string json = prefix + new string('a', 64 * 1024 - prefix.Length - 1) + "😀中文\"}";
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        string hash = IndustryReplayWorld.Hash(stream =>
        {
            stream.Write(bytes.AsSpan(0, 64 * 1024 + 1));
            stream.Write(bytes, 64 * 1024 + 1, bytes.Length - (64 * 1024 + 1));
        });
        Check(hash == IndustryReplayWorld.Hash(json), "UTF-8 emoji split across both writes and pages");
    }

    private static void CheckPagedGenreAndLayout()
    {
        var world = JsonNode.Parse("""
            {"industryCampaign":{"campus_spatial_summary_sim":{"Floors":[{"Rooms":[{"Room":{"Use":0,"Units":2,"Door":true,"area":12}}]}]},
             "campus_3d_scene_layout_cosmetic":{"Rooms":{"1":[{"X":1}]}},"Kernel":{"DynamicMarket":{"Genre":{}}}}}
            """)!.AsObject();
        var campaign = world["industryCampaign"]!;
        var genre = campaign["Kernel"]!["DynamicMarket"]!["Genre"]!;
        var archive = new DmGenreArrivalArchive();
        var row = new DmGenrePropagation("event", "source", 0, 1, "USA", "origin", "CAN", "target",
            "route", "genre", "product", .5, .4, .3);
        archive.Add(1, [row]);
        genre["Arrivals"] = JsonSerializer.SerializeToNode(archive,
            new JsonSerializerOptions { Converters = { new DmGenreArrivalJsonConverter() } });
        Check(genre["Arrivals"]!["Months"]!["1"]![0]!["Payload"] != null, "fixture must carry a real compressed genre page");
        string baseline = ComparePaths(world.ToJsonString());
        genre["Arrivals"] = new JsonObject { ["1"] = JsonSerializer.SerializeToNode(new[] { row }) };
        Check(ComparePaths(world.ToJsonString()) == baseline, "paged and inline genre rows hash identically");
        genre["Arrivals"]!["1"]![0]!["Reach"] = .6;
        Check(ComparePaths(world.ToJsonString()) != baseline, "genre row values affect the hash");
        genre["Arrivals"]!["1"]![0]!["Reach"] = .4;
        campaign["campus_3d_scene_layout_cosmetic"]!["Rooms"]!["1"]![0]!["X"] = 17;
        Check(ComparePaths(world.ToJsonString()) == baseline, "cosmetic layout is omitted");
        campaign["campus_spatial_summary_sim"]!["Floors"]![0]!["Rooms"]![0]!["Room"]!["area"] = 13;
        Check(ComparePaths(world.ToJsonString()) != baseline, "room summary affects the hash");
    }

    private async System.Threading.Tasks.Task CheckLiveWorld()
    {
        GlobalSettings.EnsureLoaded();
        Loc.Init();
        Loc.SetLang(1);
        GlobalSettings.NewGame = true;
        GlobalSettings.LoadGame = false;
        GlobalSettings.IndustryCareerStarted = true;
        GlobalSettings.TutorialCompleted = true;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        const ulong seed = 197601;
        GD.Seed(seed);
        var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.SetIndustryReplaySeed(seed);
        const string economy = "USA";
        string region = EconomicRegionCatalog.ForEconomy(economy);
        game.SetCareerOpening(1980, region, WorldOpening.For(1980).Area(region).StandardCash, economy);
        game.Founder.HasCreated = true;
        game.Founder.CompanyName = "Atlas UTF-8 世界 😀";
        game.Paused = true;
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        for (int frame = 0; frame < 240 && game.AnnualHistory == null; frame++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check(game.HasStudioClock && game.GameMonth == 0 && game.AnnualHistory != null, "production career boot");
        game.SetStudioClockPaused(true);
        game.SetProcess(false);
        CheckM0Enterprise(game.DynamicMarket, "new opening");
        var initial = CaptureLiveHashes(game, "m0_initial");
        string slot = $"user://atlas-replay-hash-{Guid.NewGuid():N}.json";
        var originalMarket = game.DynamicMarket;
        Check(game.ApplySaveSlot(slot, true), "official SaveGame failed");
        var saved = CaptureLiveHashes(game, "save_return");
        LogTransition(initial, saved);
        Check(SaveFileIO.Inspect(slot, out string summary, out bool draft) && !draft,
            $"official save inspection failed: {summary}");
        var inspected = CaptureLiveHashes(game, "inspect_return");
        LogTransition(saved, inspected);
        Check(game.ApplySaveSlot(slot, false), "official LoadGame failed");
        var loaded = CaptureLiveHashes(game, "load_return");
        LogTransition(inspected, loaded);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check(game.HasStudioClock && game.GameMonth == 0 && !ReferenceEquals(game.DynamicMarket, originalMarket),
            "official LoadGame must restore a new market model at the saved month");
        var settled = CaptureLiveHashes(game, "load_after_frame");
        LogTransition(loaded, settled);
        // Migration receipts are excluded from the world projection, so inspect the live model too.
        CheckM0Enterprise(game.DynamicMarket, "reloaded opening");
        GD.Print("DM_SURVEY_REPLAY_HASH M0_ENTERPRISE reloaded_empty");
        Check(initial.Hash == settled.Hash,
            $"official save and reload changed the canonical world hash: {initial.Hash} -> {settled.Hash}");
        Check(initial.Hash == saved.Hash && saved.Hash == inspected.Hash && inspected.Hash == loaded.Hash && loaded.Hash == settled.Hash,
            "an intermediate save or load boundary changed the canonical world hash");
    }

    private static void CheckM0Enterprise(DmCoreState market, string stage)
    {
        Check(market.Version == DmCoreState.CurrentVersion, $"{stage}: expected current market format (v3)");
        var enterprise = market.Enterprise ?? throw new InvalidOperationException($"{stage}: missing M0 enterprise state");
        Check(enterprise is { EffectiveMonth: 1, LastCommittedMonth: 0, OpenMonth: null, Migration: null },
            $"{stage}: M0 enterprise must be committed at 0 and effective at 1 with no open month or migration receipt");
        Check(enterprise.Units is { Month: -1, RegisteredCountries.Count: 0, Countries.Length: 0, Units.Length: 0, Independent.Length: 0 },
            $"{stage}: M0 firm units must be empty and unfrozen");
        Check(enterprise.Prefix is { Positions.Count: 0, Receipts.Count: 0 }, $"{stage}: M0 firm prefixes must be empty");
        Check(enterprise.Risk is { Forecasts.Count: 0, Pending.Count: 0, Receipts.Count: 0, CommittedPlayer: null },
            $"{stage}: M0 firm risk must be empty");
        Check(enterprise.Capacity is { Investments.Count: 0, DesktopValidations.Count: 0 }, $"{stage}: M0 firm capacity must be empty");
    }

    private sealed record HashSnapshot(string Stage, string Hash, byte[] Canonical);

    private static HashSnapshot CaptureLiveHashes(GameManager game, string stage)
    {
        var serialize = typeof(GameManager).GetMethod("SerializeSaveJson", BindingFlags.Instance | BindingFlags.NonPublic,
            null, [typeof(bool)], null);
        byte[] LegacyCanonical() => IndustryReplayWorld.Canonical((string)serialize!.Invoke(game, [false]));
        byte[] first = LegacyCanonical();
        string streaming = game.IndustryWorldHash();
        string repeated = game.IndustryWorldHash();
        byte[] last = LegacyCanonical();
        string startHash = Convert.ToHexString(SHA256.HashData(first));
        string endHash = Convert.ToHexString(SHA256.HashData(last));
        GD.Print($"DM_SURVEY_REPLAY_HASH STAGE {stage} oldBefore={startHash} new={streaming} newRepeat={repeated} oldAfter={endHash}");
        var snapshot = new HashSnapshot(stage, startHash, first);
        if (startHash != endHash) LogTransition(snapshot, new HashSnapshot(stage + "_after_hash_reads", endHash, last));
        Check(startHash == endHash, $"{stage}: hash reads changed canonical state");
        Check(streaming == repeated, $"{stage}: repeated streaming hash reads disagree");
        Check(streaming == startHash, $"{stage}: live world hash differs from old replay projection");
        return snapshot;
    }

    private static void LogTransition(HashSnapshot before, HashSnapshot after)
    {
        if (before.Hash == after.Hash) return;
        using var left = JsonDocument.Parse(before.Canonical);
        using var right = JsonDocument.Parse(after.Canonical);
        const int maxGroups = 24;
        var warehouseWatermark = (Path: "/industryCampaign/Rivals/Firms/*/Manufacturing/Warehouse/LastMonth", Kind: "value");
        var groups = new Dictionary<(string Path, string Kind), (int Count, string Sample)>();
        int total = 0, omitted = 0;
        VisitDifferences(left.RootElement, right.RootElement, "", "", Record);
        string transition = $"{before.Stage}->{after.Stage}";
        GD.Print($"DM_SURVEY_REPLAY_HASH DIFF {transition} differences={total} groupsShown={groups.Count} omittedDifferences={omitted}");
        foreach (var (key, group) in groups)
            GD.Print($"DM_SURVEY_REPLAY_HASH DIFF_GROUP {transition} group={QuoteBounded(key.Path)} kind={key.Kind} count={group.Count} {group.Sample}");

        void Record(string path, string normalized, string kind, JsonElement a, JsonElement b)
        {
            total++;
            var key = (normalized, kind);
            // Reserve one group for the previously observed warehouse watermark difference.
            int limit = key == warehouseWatermark || groups.ContainsKey(warehouseWatermark) ? maxGroups : maxGroups - 1;
            if (groups.TryGetValue(key, out var existing))
                groups[key] = (existing.Count + 1, existing.Sample);
            else if (groups.Count < limit)
                groups.Add(key, (1, $"samplePath={QuoteBounded(path)} before={Describe(a)} after={Describe(b)}"));
            else
                omitted++;
        }
    }

    private static void VisitDifferences(JsonElement left, JsonElement right, string path, string normalized,
        Action<string, string, string, JsonElement, JsonElement> record)
    {
        if (left.ValueKind != right.ValueKind)
        {
            string kind = left.ValueKind == JsonValueKind.Undefined ? "added" :
                right.ValueKind == JsonValueKind.Undefined ? "removed" : "type";
            record(path, normalized, kind, left, right);
            return;
        }
        switch (left.ValueKind)
        {
            case JsonValueKind.Object:
                var otherProperties = right.EnumerateObject();
                bool aligned = true;
                bool orderChanged = false;
                foreach (var property in left.EnumerateObject())
                {
                    string name = property.Name;
                    JsonElement other;
                    bool hasNext = aligned && otherProperties.MoveNext();
                    if (hasNext && name == otherProperties.Current.Name)
                        other = otherProperties.Current.Value;
                    else
                    {
                        if (hasNext && right.TryGetProperty(name, out _) && left.TryGetProperty(otherProperties.Current.Name, out _))
                            orderChanged = true;
                        aligned = false;
                        right.TryGetProperty(name, out other);
                    }
                    VisitDifferences(property.Value, other, PropertyPath(path, name), NormalizedPath(normalized, name), record);
                }
                if (!aligned || otherProperties.MoveNext())
                    foreach (var property in right.EnumerateObject())
                        if (!left.TryGetProperty(property.Name, out _))
                            record(PropertyPath(path, property.Name), NormalizedPath(normalized, property.Name), "added", default, property.Value);
                if (orderChanged) record(path, normalized, "property_order", left, right);
                break;
            case JsonValueKind.Array:
                var otherItems = right.EnumerateArray();
                int index = 0;
                foreach (var item in left.EnumerateArray())
                {
                    string child = path + "/" + (index++).ToString(CultureInfo.InvariantCulture);
                    VisitDifferences(item, otherItems.MoveNext() ? otherItems.Current : default, child, normalized + "/*", record);
                }
                while (otherItems.MoveNext())
                    record(path + "/" + (index++).ToString(CultureInfo.InvariantCulture), normalized + "/*", "added", default, otherItems.Current);
                break;
            default:
                if (left.GetRawText() != right.GetRawText()) record(path, normalized, "value", left, right);
                break;
        }
    }

    private static string PropertyPath(string parent, string name) => parent + "/" + name.Replace("~", "~0").Replace("/", "~1");

    private static string NormalizedPath(string parent, string name)
    {
        if (name.Length == 0) return parent + "/";
        foreach (char c in name)
            if (c is < '0' or > '9') return PropertyPath(parent, name);
        return parent + "/*";
    }

    private static string QuoteBounded(string path) => path.Length <= 200 ? JsonSerializer.Serialize(path) :
        $"<path length={path.Length} prefix={JsonSerializer.Serialize(path[..200])}>";

    private static string Describe(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Undefined) return "<missing>";
        if (value.ValueKind == JsonValueKind.Array) return $"<array count={value.GetArrayLength()}>";
        if (value.ValueKind == JsonValueKind.Object)
        {
            int count = 0;
            foreach (var _ in value.EnumerateObject()) count++;
            return $"<object members={count}>";
        }
        string text = value.GetRawText();
        return text.Length <= 160 ? text : $"<{value.ValueKind} jsonLength={text.Length} sha256={Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))}>";
    }

    private static string ComparePaths(string json)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(json);
        string actual = IndustryReplayWorld.Hash(stream => stream.Write(utf8));
        Check(IndustryReplayWorld.Hash(json) == actual, "UTF-8 and string world hash paths diverge");
        return actual;
    }

    private static JsonObject ToNode(DmCoreState state) => JsonSerializer.SerializeToNode(state)!.AsObject();

    private static string Hash(JsonObject market) => ComparePaths(
        new JsonObject { ["industryCampaign"] = new JsonObject { ["Kernel"] = new JsonObject
            { ["DynamicMarket"] = market.DeepClone() } } }.ToJsonString());

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
#endif
