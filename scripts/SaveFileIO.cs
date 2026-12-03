using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

internal static class SaveFileIO
{
    internal static void WriteAtomic(string path, string json)
    {
        // A bad number or a malformed mod fragment must not replace the last readable save.
        using (var doc = JsonDocument.Parse(json)) ValidateAndReadHeader(doc.RootElement);

        string target = Path.GetFullPath(ProjectSettings.GlobalizePath(path));
        string temp = Path.Combine(Path.GetDirectoryName(target), Path.GetRandomFileName() + ".tmp");
        bool created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.None))
            {
                created = true;
                using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, target, overwrite: true); // same directory, also works for the first save
            created = false;
        }
        finally
        {
            if (created) File.Delete(temp);
        }
    }

    internal static JsonDocument Read(string path)
    {
        using var stream = new FileStream(ProjectSettings.GlobalizePath(path), FileMode.Open,
            System.IO.FileAccess.Read, FileShare.Read | FileShare.Delete);
        return JsonDocument.Parse(stream);
    }

    // Version 1 also used the root itself for the slot header.
    private static (int month, float money, float debt) ValidateAndReadHeader(JsonElement root)
    {
        // These lists are cleared by the loader. Reject wrong container types before touching live objects.
        foreach (var block in root.EnumerateObject())
        {
            if (block.Name is "employees" or "teams" or "projects" or "completed" or "engines" or "competitors")
            {
                if (block.Value.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException($"Expected array: {block.Name}");
                foreach (var item in block.Value.EnumerateArray())
                    if (item.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"Invalid item: {block.Name}");
            }
        }
        var header = root.TryGetProperty("meta", out var meta) ? meta : root;
        int month = header.GetProperty("Month").GetInt32();
        if (month < 0) throw new InvalidDataException("Invalid save header: Month");
        float Number(string key, float fallback)
        {
            float n = header.TryGetProperty(key, out var value) ? value.GetSingle() : fallback;
            return float.IsFinite(n) ? n : throw new InvalidDataException($"Invalid save header: {key}");
        }
        if (root.TryGetProperty("__version", out var version)) version.GetInt32();
        Number("Inspiration", 30);
        GameManager.ValidateSavePayload(root);
        _ = VictoryManager.ReadProgress(root);
        return (month, Number("Money", 500000), Number("TechDebt", 0));
    }

    internal static bool TryGetSummary(string path, out string summary)
    {
        try
        {
            using var doc = Read(path);
            var (month, money, debt) = ValidateAndReadHeader(doc.RootElement);
            var root = doc.RootElement;
            var header = root.TryGetProperty("meta", out var meta) ? meta : root;
            float progress = header.TryGetProperty("MonthProgress", out var fraction) ? fraction.GetSingle() : 0;
            if (!root.TryGetProperty("business", out var business) || !business.TryGetProperty("calendarMonth", out _))
                progress = StudioCalendar.FromLegacyProgress(month, progress);
            string date = GameManager.FormatStudioDate(month, StudioCalendar.DayIndex(month, progress));
            summary = Loc.TrF("save.entry_fmt", date, money, debt);
            return true;
        }
        catch (FileNotFoundException) { summary = Loc.Tr("save.empty"); }
        catch (DirectoryNotFoundException) { summary = Loc.Tr("save.empty"); }
        catch (Exception) { summary = Loc.Tr("save.corrupt"); }
        return false;
    }

    internal static void ImportEndingProgress(string path)
    {
        if (!Godot.FileAccess.FileExists(path)) return;
        try
        {
            using var doc = Read(path);
            ValidateAndReadHeader(doc.RootElement);
            EndingAlbum.Import(VictoryManager.ReadProgress(doc.RootElement));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
            InvalidDataException or InvalidOperationException or FormatException or ArgumentException or NotSupportedException or System.Collections.Generic.KeyNotFoundException)
        {
            GD.PushWarning($"Unable to read ending progress from save: {error.Message}");
        }
    }

    internal static JsonElement LoadRoot(JsonElement root)
    {
        ValidateAndReadHeader(root);
        bool flat = !root.TryGetProperty("meta", out _);
        bool needsStarterTechs = !root.TryGetProperty("techs", out _) &&
            (!root.TryGetProperty("engines", out var engines) || engines.GetArrayLength() == 0);
        if (!flat && !needsStarterTechs) return root;

        var legacy = JsonObject.Create(root);
        if (flat)
        {
            var meta = new JsonObject();
            foreach (var pair in legacy)
                if (pair.Value is JsonValue) meta[pair.Key] = pair.Value.DeepClone();
            legacy["meta"] = meta;
        }
        if (needsStarterTechs)
            legacy["techs"] = new JsonObject { ["researched"] = new JsonArray(), ["progress"] = new JsonArray() };
        return JsonSerializer.SerializeToElement(legacy);
    }
}
