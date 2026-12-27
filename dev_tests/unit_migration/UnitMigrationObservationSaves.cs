#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

public partial class UnitMigrationProbe
{
    private static void VerifyCompetitorObservationSaves(GameManager game)
    {
        const string original = "user://arrivals-retry-committed.json";
        byte[] originalBytes = File.ReadAllBytes(StudioSaveLibrary.FullPath(original));
        JsonObject baseline;
        using (var saved = SaveFileIO.Read(original)) baseline = JsonObject.Create(saved.RootElement.Clone());
        int month = game.GameMonth;
        string kernel = game.QaUnitMigrationKernelDigest(), world = game.IndustryWorldHash();
        var firms = Competitors(baseline)["Firms"].AsArray();
        var existing = firms.OfType<JsonObject>().FirstOrDefault(desk => desk["Close"] is JsonObject);
        string name = existing?["Name"].GetValue<string>() ?? "QA observation rival";
        var template = existing?["Close"].DeepClone().AsObject() ?? JsonSerializer.SerializeToNode(
            new IndustryCompetitorFrame(0, 0, 199, 0, 0, 0, 0, 0, 1, 0, false, false, false,
                "", 0, "", 0, false, 0, false, false, false)).AsObject();
        const double oldPrice = 199;

        foreach (string collection in new[] { "Firms", "PendingDecisions" })
        {
            Accept(collection, "old-positive", Fixture(collection, oldPrice, true), oldPrice, true, false);
            Accept(collection, "unlisted", Fixture(collection, 0, false, true), 0, false, true);
            Reject(collection, "listed-missing-price", Fixture(collection, null, true), "Price");
            Reject(collection, "unmarked-missing-price", Fixture(collection, null, false), "Price");
            Reject(collection, "unlisted-missing-price", Fixture(collection, null, false, true), "Price");
            Reject(collection, "unmarked-zero", Fixture(collection, 0, false), "Price");
            Reject(collection, "listed-zero", Fixture(collection, 0, true), "Price");
            Reject(collection, "negative", Fixture(collection, -1, false, true), "Price");
            Reject(collection, "unlisted-positive", Fixture(collection, oldPrice, false, true), "Price");
            Reject(collection, "unlisted-with-model", Fixture(collection, 0, true, true), "HasModel");
        }
        SameBytes(original, originalBytes, "observation fixtures preserve the committed M3 source");
        GD.Print("UNIT_MIGRATION OBSERVATIONS PASS Firms PendingDecisions legacy unlisted malformed save preview load bytes dual-hash");

        JsonObject Fixture(string collection, double? price, bool hasModel, bool unlisted = false)
        {
            var candidate = baseline.DeepClone().AsObject();
            var competitors = Competitors(candidate);
            var desks = competitors[collection].AsArray();
            var desk = desks.OfType<JsonObject>().FirstOrDefault(row => row["Name"].GetValue<string>() == name);
            if (desk == null)
            {
                desk = JsonSerializer.SerializeToNode(new IndustryCompetitorDesk { Name = name }).AsObject();
                desks.Add(desk);
            }
            var close = template.DeepClone().AsObject();
            if (price.HasValue) close["Price"] = price.Value;
            else close.Remove("Price");
            close["HasModel"] = hasModel;
            if (unlisted) close["Unlisted"] = true;
            else close.Remove("Unlisted");
            desk["Close"] = close;
            if (collection == "PendingDecisions")
                competitors["DecisionMonth"] = candidate["industryCampaign"]["LastMonth"].DeepClone();
            return candidate;
        }

        void Accept(string collection, string label, JsonObject fixture, double price, bool hasModel, bool unlisted)
        {
            string path = $"user://observation-{collection}-{label}.json";
            string resaved = $"user://observation-{collection}-{label}-resaved.json";
            SaveFileIO.WriteAtomic(path, fixture.ToJsonString());
            byte[] bytes = File.ReadAllBytes(StudioSaveLibrary.FullPath(path));
            Check(SaveFileIO.Inspect(path, out _, out _), $"preview accepts {collection}/{label}");
            Check(game.QaUnitMigrationLoad(path), $"load accepts {collection}/{label}");
            string loadedKernel = game.QaUnitMigrationKernelDigest(), loadedWorld = game.IndustryWorldHash();
            Check(game.QaUnitMigrationSave(resaved) && game.QaUnitMigrationLoad(resaved), $"round-trip {collection}/{label}");
            Check(game.QaUnitMigrationKernelDigest() == loadedKernel && game.IndustryWorldHash() == loadedWorld,
                $"{collection}/{label} preserves both hashes after resave and reload");
            using var saved = SaveFileIO.Read(resaved);
            var close = saved.RootElement.GetProperty("industryCampaign").GetProperty("Competitors").GetProperty(collection)
                .EnumerateArray().Single(row => row.GetProperty("Name").GetString() == name).GetProperty("Close");
            bool marked = close.TryGetProperty("Unlisted", out var marker);
            Check(close.GetProperty("Price").GetDouble() == price && close.GetProperty("HasModel").GetBoolean() == hasModel &&
                marked == unlisted && (!marked || marker.GetBoolean()), $"{collection}/{label} preserves observation and marker wire format");
            SameBytes(path, bytes, $"{collection}/{label} source bytes survive preview, load and resave");
            Check(game.QaUnitMigrationLoad(original), "restore committed M3 before the next observation case");
            CheckBaseline();
        }

        void Reject(string collection, string label, JsonObject fixture, string field)
        {
            string path = $"user://observation-{collection}-{label}.json";
            string target = $"user://observation-{collection}-old-positive.json";
            byte[] targetBytes = File.ReadAllBytes(StudioSaveLibrary.FullPath(target));
            bool saveRejected = false;
            try { SaveFileIO.WriteAtomic(target, fixture.ToJsonString()); }
            catch (JsonException error) when (IsExpectedRejection(error, collection, field)) { saveRejected = true; }
            byte[] sourceBytes = PutFixture(path, fixture);
            bool previewAccepted = SaveFileIO.Inspect(path, out _, out _);
            bool loadAccepted = game.QaUnitMigrationLoad(path);
            Check(saveRejected && !previewAccepted && !loadAccepted, $"{collection}/{label} rejects prewrite, preview and load on {field}");
            SameBytes(target, targetBytes, $"{collection}/{label} rejected write preserves the valid target");
            SameBytes(path, sourceBytes, $"{collection}/{label} rejected reads preserve the source");
            CheckBaseline();
        }

        static bool IsExpectedRejection(JsonException error, string collection, string field) =>
            (error.Message.Contains($"Invalid observed competitor market: collection={collection} ", StringComparison.Ordinal) &&
             error.Message.Contains($" field={field} ", StringComparison.Ordinal)) ||
            (field == "Price" && error.Path?.Contains($".Competitors.{collection}[", StringComparison.Ordinal) == true &&
             error.Path.EndsWith(".Close", StringComparison.Ordinal) &&
             error.Message.Contains("missing required properties", StringComparison.OrdinalIgnoreCase) &&
             error.Message.Contains("'Price'", StringComparison.Ordinal));

        void CheckBaseline() => Check(game.GameMonth == month && game.QaUnitMigrationKernelDigest() == kernel && game.IndustryWorldHash() == world,
            "committed M3 month and both hashes are unchanged");

        static JsonObject Competitors(JsonObject root) => root["industryCampaign"]["Competitors"].AsObject();
    }
}
#endif
