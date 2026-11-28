using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text;

public partial class GameManager
{
    internal Dictionary<string, string> ScriptSlot { get; private set; } = new(StringComparer.Ordinal);
    private Dictionary<string, byte[]> _assemblySlot = new(StringComparer.Ordinal);
    private void WriteModSlot(StringBuilder output)
    {
        foreach (var (id, bytes) in ModAssemblyLoader.CollectSaveData()) _assemblySlot[id] = bytes;
        if (_assemblySlot.Count > 0) output.Append(",\"assemblyMods\":").Append(JsonSerializer.Serialize(_assemblySlot));
        if (ScriptSlot.Count > 0) output.Append(",\"scriptMods\":").Append(JsonSerializer.Serialize(ScriptSlot));
    }
    private void ReadModSlot(JsonElement root)
    {
        ScriptSlot = root.TryGetProperty("scriptMods", out var scripts) ? scripts.Deserialize<Dictionary<string, string>>() ?? new() : new();
        _assemblySlot = root.TryGetProperty("assemblyMods", out var assemblies) ? assemblies.Deserialize<Dictionary<string, byte[]>>() ?? new() : new();
        ModAssemblyLoader.RestoreSaveData(_assemblySlot);
    }
}

public partial class ModBridge
{
    public string gameplay_slot_get(string modId) => _gm?.ScriptSlot.GetValueOrDefault(modId, "") ?? "";
    public bool gameplay_slot_set(string modId, string json)
    {
        if (_gm == null || string.IsNullOrWhiteSpace(modId) || json == null) return false;
        if (json.Length == 0) { _gm.ScriptSlot.Remove(modId); return true; }
        try { using var document = JsonDocument.Parse(json); }
        catch (JsonException) { return false; }
        _gm.ScriptSlot[modId] = json;
        return true;
    }
}
