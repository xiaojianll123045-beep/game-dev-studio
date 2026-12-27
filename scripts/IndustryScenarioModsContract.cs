using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class IndustryScenarioMods
{
    // Paths address stable IDs. Never accept array offsets or edits to keys stored in career saves.
    private static void Set(JsonObject docs, string path, JsonElement value)
    {
        var keys = path.Split('.');
        if (path == "empire.Cycles") {
            CheckCycles(docs, value);
            docs["empire"]["Cycles"] = JsonNode.Parse(value.GetRawText());
            return;
        }
        if (keys.Length < 2 || keys.Any(string.IsNullOrWhiteSpace)) throw new JsonException($"{path}: invalid field path");
        JsonNode node = docs;
        foreach (string key in keys[..^1]) {
            node = node switch {
                JsonObject obj => obj[key],
                JsonArray rows => rows.OfType<JsonObject>().FirstOrDefault(row => (row["Id"] ?? row["Key"])?.ToString() == key),
                _ => null
            };
            if (node == null) throw new JsonException($"{path}: unknown key or ID '{key}'");
        }
        if (node is not JsonObject target || !target.ContainsKey(keys[^1])) throw new JsonException($"{path}: unknown field");
        switch (keys) {
            case ["economy", var parameter] when parameter!="Version": Number(value,path,0,1e12); break;
            case ["insurance", "TermMonths" or "LookbackMonths" or "BlacklistMonths"]: Number(value,path,1,120,true); break;
            case ["insurance", "ReputationPenalty"]: Number(value,path,1,100,true); break;
            case ["insurance", "MinimumPremium"]: Number(value,path,1,1e7,true); break;
            case ["insurance", "MissingFireLoading" or "MissingSecurityLoading" or "OpenNoticeLoading" or "ClaimLoading" or "DeductibleCredit"]:
                Number(value,path,0,10); break;
            case ["insurance", "CleanYearDiscount"]: Number(value,path,0,1); break;
            case ["insurance", "MinimumExperience" or "MinimumDeductibleFactor"]: Number(value,path,.01,1); break;
            case ["insurance", "MaximumExperience"]: Number(value,path,1,10); break;
            case ["insurance", "Products", _, "AnnualRate"]: Number(value,path,.00001,1); break;
            case ["insurance", "Products", _, "UnprotectedFireShare" or "UnprotectedTheftShare"]: Number(value,path,0,1); break;
            case ["insurance", "Products", _, "Limits" or "Deductibles"]:
                if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() is < 1 or > 32) throw new JsonException(path);
                foreach (var n in value.EnumerateArray()) Number(n,path,keys[^1] == "Limits" ? 1 : 0,1e8,true);
                break;
            case ["insurance", "Products", _, "Perils" or "LossKinds"]:
                string[] supported = keys[^1] == "Perils" ? ["fire", "theft", "natural_disaster", "breakdown", "workplace_injury"] :
                    ["property", "computer", "cash", "interruption", "employee_injury"];
                if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() < 1 || value.GetArrayLength() > supported.Length ||
                    value.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String || !supported.Contains(item.GetString())) ||
                    value.EnumerateArray().Select(item => item.GetString()).Distinct().Count() != value.GetArrayLength())
                    throw new JsonException($"{path}: expected distinct supported IDs");
                break;
            case ["empire", "Products" or "Regions", _, "Zh" or "En"]:
            case ["empire", "Entrants", _, "Name"]: Text(value, path); break;
            case ["empire", "Products", _, "Year"]:
            case ["empire", "Entrants", _, "Legacy"]:
            case ["technology", "Walls" or "Reviews", _, "Benchmark"]: Number(value,path,1,9999,true); break;
            case ["empire", "Products", _, "Price"]:
            case ["empire", "Regions", _, "Power" or "Labor" or "Grid"]:
            case ["empire", "Entrants", _, "Market"]: Number(value,path,0.000001,1e12); break;
            case ["empire", "Regions", _, "Pue"]: Number(value,path,1,100); break;
            case ["empire", "Products", _, "Y2k"]:
            case ["empire", "Regions", _, "Piracy" or "Yield" or "Risk" or "Gray" or "Console" or "Pc"]:
            case ["empire", "Entrants", _, "Maturity" or "Margin"]:
            case ["crisis", "rescue_cash_coeff" or "rescue_single_loss_ratio"]:
            case ["kernel", "BaseChurn" or "NoticeDiscount" or "SwitchThreshold"]: Number(value,path,0,1); break;
            case ["empire", "Regions", _, "Tam"]: Vector(value,path,3,0.000001,1e6); break;
            case ["empire", "Entrants", _, "Quarters" or "Warning"]:
            case ["hardware", "abiInterval" or "riskMonths" or "normalLeadMonths" or "contractMonths"]:
            case ["technology", "ArchitectureGrowthMonths" or "WallIntervalReferenceMonths"]:
                Number(value,path,1,int.MaxValue,true); break;
            case ["technology", "WallIntervalDifficultyWeight"]: Number(value,path,0,1); break;
            case ["technology", "WallIntervalMaxAdjustment"]: Number(value,path,0,Math.BitDecrement(1d)); break;
            case ["technology", "ReverseEngineeringMonths"]:
            case ["technology", "Walls" or "Reviews", _, "Routes", _, "Months"]: Number(value,path,1,1200,true); break;
            case ["technology", "Walls" or "Reviews", _, "Routes", _, "Cost"]:
            case ["technology", "AdvancedShipmentLot"]: Number(value,path,1,1e8,true); break;
            case ["technology", "Walls" or "Reviews", _, "Threshold"]:
            case ["technology", "ProposalThreshold" or "BreakthroughFloor" or "RiscBackendCostShare" or "DisplaySensitiveFraction"]:
            case ["kernel", "BaseRate" or "MaxRate" or "TailSurvival"]:
            case ["hardware", "assemblyYield" or "baseUtilization" or "flagshipShare" or "contractDeposit"]: Number(value,path,0.000001,1); break;
            case ["hardware", "finishedGoodsStoragePerUnitMonth"]:
                if (value.ValueKind != JsonValueKind.Null) Number(value,path,0,(double)float.MaxValue/int.MaxValue);
                break;
            case ["hardware", "operatingSystem", "monthlyRetention" or "breakRetention"]: Number(value,path,0.000001,0.999999); break;
            case ["technology", "BudgetExponent" or "WallDamping"]: Number(value,path,0.000001,4); break;
            case ["technology", "BaselineRate" or "BudgetUnit" or "HdDisplayTransitionMonths" or "StandardDisplayPerformance"]:
            case ["hardware", "ramBaseMb" or "dramBaseGb" or "osResearchCost" or "opsPerByte" or "bidReserve" or "referenceStarts"]:
            case ["hardware", "operatingSystem", "oemFee" or "serviceFee" or "releaseCost" or "guiCost" or "supportPerMonth" or "certificationCost"]:
            case ["kernel", "SupportWage" or "BandwidthCost" or "ReferenceUsers" or "ProfitMultiple" or "RecurringMultiple" or "RdScale"]: Number(value,path,0.000001,1e8); break;
            case ["hardware", "maskNre" or "waferCost" or "storageMb"]:
                Vector(value,path,target[keys[^1]].AsArray().Count,0.000001,1e9); break;
            case ["kernel", "FirstHazard" or "ReplaceHazard"]: Vector(value,path,3,0.000001,1); break;
            case ["kernel", "CrossSubstitution"]: Vector(value,path,9,0,1); break;
            case ["crisis", "rescue_max_triggers" or "rescue_cooldown_quarters"]: Number(value,path,0,120,true); break;
            case ["market", "TargetScale"]: Number(value,path,Math.BitIncrement(1d),1000); break;
            case ["market", "TargetYears"]: Number(value,path,1,200); break;
            case ["market", "CeilingScale"]: Number(value,path,Math.BitIncrement(1d),2000); break;
            case ["market", "OrganicCapacity"]: Number(value,path,double.Epsilon,10); break;
            case ["market", "SpendPerMarket"]: Number(value,path,1,1e12); break;
            case ["market", "FollowersPerMarket"]: Number(value,path,1,1e9); break;
            case ["market", "RivalMonthlyUnitsPerWorker"]: Number(value,path,1,10000); break;
            case ["crisis", "enable_tutorial_rescue"]:
                if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw new JsonException($"{path}: expected boolean");
                break;
            default: throw new JsonException($"{path}: field is not writable in schema 1");
        }
        target[keys[^1]] = JsonNode.Parse(value.GetRawText());
    }

    private static void Number(JsonElement value, string path, double low, double high, bool integer = false)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var n) || !double.IsFinite(n) || n < low || n > high || integer && !value.TryGetInt32(out _))
            throw new JsonException($"{path}: expected {(integer ? "integer" : "number")} in [{low}, {high}]");
    }
    private static string Text(JsonElement value, string path)
    {
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()) || value.GetString().Length > 160 || value.GetString().Any(char.IsControl))
            throw new JsonException($"{path}: expected non-empty text (at most 160 characters)");
        return value.GetString();
    }
    private static void Vector(JsonElement value, string path, int length, double low, double high)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != length) throw new JsonException($"{path}: expected {length} numbers");
        int i = 0;
        foreach (var item in value.EnumerateArray()) Number(item,$"{path}[{i++}]",low,high);
    }
    private static JsonElement Required(JsonElement obj, string name, string path) => obj.TryGetProperty(name, out var v) ? v : throw new JsonException($"{path}.{name}: missing required field");

    private static void ReadOpeningTechnologies(JsonElement value, string modId,
        Dictionary<string, (string Owner, string ModId)> opening)
    {
        const string path = "$.openingTechnologies";
        if (value.ValueKind != JsonValueKind.Array) throw new JsonException($"{path}: expected array");
        int i = 0;
        foreach (var row in value.EnumerateArray()) {
            string at = $"{path}[{i++}]";
            Fields(row, at, "id", "owner");
            string id = Text(Required(row, "id", at), at + ".id");
            // The scenario dispatcher runs before this Mod's techs.json. Custom IDs must
            // come from a provider already loaded, normally a declared dependency.
            if (id != id.Trim() || WorldTechCatalog.PrerequisitesFor(id) == null)
                throw new JsonException($"{at}.id: unknown world technology '{id}'");
            if (opening.TryGetValue(id, out var previous))
                throw new JsonException($"{at}.id: duplicate opening technology '{id}' (declared by {previous.ModId})");
            string owner = null;
            if (row.TryGetProperty("owner", out var ownerValue) && ownerValue.ValueKind != JsonValueKind.Null) {
                owner = Text(ownerValue, at + ".owner");
                if (owner != owner.Trim()) throw new JsonException($"{at}.owner: expected a stable company ID");
            }
            opening.Add(id, (owner, modId));
        }
    }

    private static void AddProduct(JsonObject docs, JsonElement item, int i, Action<string> claim)
    {
        string path = $"addProducts[{i}]";
        Fields(item,path,"prototype","workload");
        var row = Required(item,"prototype",path);
        string[] names = ["Id","Zh","En","Family","Year","Price","Hook","Y2k"];
        Fields(row,path + ".prototype",names);
        foreach (string key in names) Required(row,key,path + ".prototype");
        string Read(string name) => Text(row.GetProperty(name),path + ".prototype." + name);
        string id = Read("Id");
        if (id.Length > 64 || !char.IsAsciiLetter(id[0]) || id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
            throw new JsonException($"{path}.prototype.Id: invalid ID '{id}'");
        var products = docs["empire"]["Products"].AsArray();
        var workloads = docs["hardware"]["operatingSystem"]["workloads"].AsObject();
        claim("empire.Products." + id);
        if (products.Any(p => (string)p["Id"] == id) || workloads.ContainsKey(id)) throw new JsonException($"{path}.prototype.Id: duplicate '{id}'");
        Read("Zh"); Read("En");
        foreach (string key in new[]{"Family","Hook"}) {
            string name = Read(key);
            if (!products.Any(p => (string)p[key] == name)) throw new JsonException($"{path}.prototype.{key}: unknown '{name}'");
        }
        Number(row.GetProperty("Year"),path+".prototype.Year",1,9999,true);
        Number(row.GetProperty("Price"),path+".prototype.Price",0.000001,1e12);
        Number(row.GetProperty("Y2k"),path+".prototype.Y2k",0,1);
        var load = Required(item,"workload",path);
        Vector(load,path+".workload",6,0,1e8);
        Number(load[5],path+".workload[5]",0.000001,1e8);
        products.Add(JsonNode.Parse(row.GetRawText()));
        workloads.Add(id,JsonNode.Parse(load.GetRawText()));
    }

    private static void CheckCycles(JsonObject docs, JsonElement value)
    {
        const string path = "empire.Cycles";
        if (value.ValueKind != JsonValueKind.Array) throw new JsonException($"{path}: expected array");
        var regions = docs["empire"]["Regions"].AsArray().Select(r => (string)r["Id"]).ToHashSet(StringComparer.Ordinal);
        var rows = new System.Collections.Generic.List<EmpireCycle>();
        foreach (var row in value.EnumerateArray()) {
            string at = $"{path}[{rows.Count}]";
            string[] fields = ["From","Through","Regions","Demand","Memory"];
            Fields(row,at,fields);
            foreach (string key in fields) Required(row,key,at);
            foreach (string key in new[]{"From","Through"}) Number(row.GetProperty(key),at+"."+key,1,9999,true);
            foreach (string key in new[]{"Demand","Memory"}) Number(row.GetProperty(key),at+"."+key,0.000001,1000);
            var refs = row.GetProperty("Regions");
            if (refs.ValueKind != JsonValueKind.Array) throw new JsonException($"{at}.Regions: expected region IDs");
            int index = 0;
            foreach (var region in refs.EnumerateArray()) Text(region, $"{at}.Regions[{index++}]");
            var c = row.Deserialize<EmpireCycle>();
            if (c.From > c.Through) throw new JsonException($"{at}.Through precedes From");
            foreach (var id in c.Regions)
                if (!regions.Contains(id) || c.Regions.Count(r => r == id) != 1) throw new JsonException($"{at}.Regions: unknown or duplicate ID '{id}'");
            if (rows.Any(other => other.From <= c.Through && c.From <= other.Through && (other.Regions.Length == 0 || c.Regions.Length == 0 || other.Regions.Intersect(c.Regions).Any())))
                throw new JsonException($"{at}: overlaps an earlier cycle in the same region");
            rows.Add(c);
        }
    }
}
