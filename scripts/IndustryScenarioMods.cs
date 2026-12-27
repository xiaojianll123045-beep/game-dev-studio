using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

// Only installed by the data-mod dispatcher, after enablement and dependency resolution.
internal static partial class IndustryScenarioMods
{
    internal const string FileName = "data/industry_scenario.json";
    internal static readonly IReadOnlyDictionary<string, string> Sources = new Dictionary<string, string> {
        ["empire"] = "EmpireScenario.json", ["hardware"] = "HardwareEngineering/hw_os_balance.json",
        ["insurance"] = InsuranceRules.File,
        ["kernel"] = "IndustryKernel/balance_config.json", ["technology"] = "industry_technology/balance_config.json",
        ["economy"] = "world_economy/provisional_rules.json", ["economicHistory"] = "world_economy/history.json",
        ["crisis"] = "industry_crisis/balance_config.json", ["market"] = "industry_market_growth.json"
    };
    private static readonly Lazy<JsonObject> Original = new(() => {
        var docs = new JsonObject();
        foreach (var (domain, file) in Sources)
            docs.Add(domain, JsonNode.Parse(Godot.FileAccess.GetFileAsString("res://scripts/" + file)));
        docs.Add("scenarioEconomicEvents", new JsonArray());
        return docs;
    });
    private static readonly Lazy<Scenario> Defaults = new(() => Scenario.Read(Original.Value));
    internal static int NewCareerYear { get; private set; } = StudioCalendar.NewStartYear;
    private static JsonObject current;
    private static Dictionary<string,string> owners = new(StringComparer.Ordinal);
    private static Dictionary<string, (string Owner, string ModId)> openingTechnologies = new(StringComparer.Ordinal);

    // New careers seed the ledger once. Existing careers restore their own receipts from the save.
    internal static void ApplyOpeningWorldTechnology(WorldTechState state)
    {
        foreach (var (id, technology) in openingTechnologies.OrderBy(entry => entry.Key, StringComparer.Ordinal))
            state.Record(new(id, technology.Owner, WorldTechEvidenceKind.Snapshot, "scenario_mod", 0,
                $"scenario_mod/{technology.ModId}/{id}"));
    }

    internal static void Reset()
    {
        if (current == null) return;
        Defaults.Value.Install();
        current = null;
        owners.Clear();
        openingTechnologies.Clear();
    }

    internal static bool Apply(ModManifest mod)
    {
        string file = mod.Folder + "/" + FileName;
        if (!Godot.FileAccess.FileExists(file)) return true;
        try {
            using var input = Godot.FileAccess.Open(file, Godot.FileAccess.ModeFlags.Read);
            if (input == null) throw new JsonException(Godot.FileAccess.GetOpenError().ToString());
            using var doc = JsonDocument.Parse(input.GetAsText());
            UniqueKeys(doc.RootElement, "$");
            var root = doc.RootElement;
            Fields(root, "$", "schema", "set", "addProducts", "startYear", "openingTechnologies", "addEconomicEvents");
            if (!root.TryGetProperty("schema", out var schema) || schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out int version) || version != 1)
                throw new JsonException("$.schema must be integer 1");
            var candidate = (JsonObject)(current ?? Original.Value).DeepClone();
            var claims = new Dictionary<string,string>(owners, StringComparer.Ordinal);
            void Claim(string path)
            {
                for (string parent = path; ; parent = parent[..parent.LastIndexOf('.')]) {
                    if (claims.TryGetValue(parent, out var owner)) throw new JsonException($"{path} conflicts with {owner} ({parent})");
                    if (!parent.Contains('.')) break;
                }
                claims.Add(path, mod.Id);
            }
            if (root.TryGetProperty("startYear", out var year)) {
                Claim("startYear");
                Number(year, "$.startYear", 1, 9999, true);
                candidate["startYear"] = year.GetInt32();
            }
            if (root.TryGetProperty("set", out var changes)) {
                if (changes.ValueKind != JsonValueKind.Object) throw new JsonException("$.set must be an object");
                foreach (var entry in changes.EnumerateObject()) {
                    Claim(entry.Name);
                    Set(candidate, entry.Name, entry.Value);
                }
            }
            if (root.TryGetProperty("addProducts", out var added)) {
                if (added.ValueKind != JsonValueKind.Array) throw new JsonException("$.addProducts must be an array");
                int i = 0;
                foreach (var row in added.EnumerateArray()) AddProduct(candidate, row, i++, Claim);
            }
            if (root.TryGetProperty("addEconomicEvents",out var shocks)) {
                if (shocks.ValueKind!=JsonValueKind.Array) throw new JsonException("addEconomicEvents must be an array");
                foreach(var element in shocks.EnumerateArray()) {
                    var evt=GameManager.ReadEconomyEvent(element.GetRawText());
                    Claim("economicHistory."+evt.Fact.Id);
                    candidate["scenarioEconomicEvents"].AsArray().Add(JsonNode.Parse(element.GetRawText()));
                }
            }
            var opening = openingTechnologies;
            if (root.TryGetProperty("openingTechnologies", out var technologies)) {
                opening = new(openingTechnologies, StringComparer.Ordinal);
                ReadOpeningTechnologies(technologies, mod.Id, opening);
            }
            if (claims.Count == owners.Count && opening.Count == openingTechnologies.Count)
                throw new JsonException("Expected startYear, a set field, an added product, an opening technology or an economic event");
            var rules = Scenario.Read(candidate);
            rules.Install();
            current = candidate;
            owners = claims;
            openingTechnologies = opening;
            return true;
        } catch (Exception e) when (e is JsonException or FormatException or OverflowException or InvalidOperationException or ArgumentException) {
            string reason = $"{mod.Id}/{FileName}: {e.Message}";
            ModManager.ModStatus[mod.Id] = "FAIL:" + reason;
            ModManager.LoadErrors.Add(reason);
            DlcManager.Log("Mod", reason);
            return false;
        }
    }

    private static void UniqueKeys(JsonElement node, string path)
    {
        if (node.ValueKind == JsonValueKind.Object) {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in node.EnumerateObject()) {
                if (!seen.Add(p.Name)) throw new JsonException($"{path}.{p.Name}: duplicate key");
                UniqueKeys(p.Value, path + "." + p.Name);
            }
        } else if (node.ValueKind == JsonValueKind.Array) {
            int i = 0;
            foreach (var item in node.EnumerateArray()) UniqueKeys(item, $"{path}[{i++}]");
        }
    }

    private static void Fields(JsonElement node, string path, params string[] allowed)
    {
        if (node.ValueKind != JsonValueKind.Object) throw new JsonException($"{path}: expected object");
        foreach (var p in node.EnumerateObject())
            if (!allowed.Contains(p.Name, StringComparer.Ordinal)) throw new JsonException($"{path}.{p.Name}: unknown field");
    }

    private sealed record Scenario(string EmpireJson, IndustryKernelRules Kernel, JsonElement Hardware,
        IndustryOsRules Os, TechBalance Technology, IndustryCrisisBalance Crisis, IndustryMarketGrowth Market, int StartYear, WorldEconomy.Rules Economy, System.Collections.Immutable.ImmutableArray<RegisteredShock> EconomicEvents, InsuranceRules Insurance)
    {
        internal static Scenario Read(JsonObject docs)
        {
            string hardware = docs["hardware"].ToJsonString();
            var market = docs["market"].Deserialize<IndustryMarketGrowth>();
            if (market.CeilingScale <= market.TargetScale) throw new JsonException("market.CeilingScale must exceed market.TargetScale");
            market.Validate();
            var tech = TechRoadmap.Read(docs["technology"].ToJsonString());
            int previous = 0;
            foreach (var wall in tech.Walls) {
                if (wall.Benchmark <= previous) throw new JsonException($"technology.Walls.{wall.Id}.Benchmark must follow {previous}");
                previous = wall.Benchmark;
            }
            if ((double)docs["kernel"]["BaseRate"] > (double)docs["kernel"]["MaxRate"])
                throw new JsonException("kernel.BaseRate exceeds kernel.MaxRate");
            foreach (var region in docs["empire"]["Regions"].AsArray())
                if ((double)region["Console"] + (double)region["Pc"] > 1)
                    throw new JsonException($"empire.Regions.{region["Id"]}: Console + Pc exceeds 1");
            var events=System.Collections.Immutable.ImmutableArray.CreateRange(docs["scenarioEconomicEvents"].AsArray().Select(s=>GameManager.ReadEconomyEvent(s.ToJsonString())));
            var eventIds = docs["economicHistory"].AsArray().Select(s => GameManager.ReadEconomyEvent(s.ToJsonString()).Fact.Id)
                .Concat(events.Select(e => e.Fact.Id)).ToArray();
            if (eventIds.Distinct(StringComparer.Ordinal).Count() != eventIds.Length) throw new JsonException("Duplicate economic event ID");
            return new(docs["empire"].ToJsonString(), IndustryKernelRules.Read(docs["kernel"].ToJsonString()),
                JsonSerializer.Deserialize<JsonElement>(hardware), IndustryOsRules.Read(hardware), tech,
                docs["crisis"].Deserialize<IndustryCrisisBalance>(), market, (int?)docs["startYear"] ?? StudioCalendar.NewStartYear, WorldEconomy.Rules.Read(docs["economy"].ToJsonString()),events,
                InsuranceRules.Read(docs["insurance"].ToJsonString()));
        }
        internal void Install()
        {
            GameManager.SetEconomyScenario(Economy,EconomicEvents);
            GameManager.LoadEmpireScenario(EmpireJson);
            TechRoadmap.SetScenario(Technology);
            HardwareEngineeringBalance.SetScenario(Hardware);
            GameManager.SetIndustryScenario(Kernel, Os, Crisis);
            GameManager.ScenarioMarketGrowth = Market;
            NewCareerYear = StartYear;
            InsuranceRules.Override = Insurance;
        }
    }
}
