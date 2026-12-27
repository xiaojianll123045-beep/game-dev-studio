using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text;

public partial class GameManager
{
    internal Dictionary<string, string> ScriptSlot { get; private set; } = new(StringComparer.Ordinal);
    private Dictionary<string, byte[]> _assemblySlot = new(StringComparer.Ordinal);
    private Godot.GodotObject GroupSlotModel => CorporateDlc?.Get("model").AsGodotObject();
    internal bool GroupSlotProtected => GroupSlotModel?.Get("save_blocked").AsBool() == true;

    private void WriteModSlot(StringBuilder output)
    {
        // Keep the base-game cash and the DLC ledger in the same disk checkpoint.
        var group = GroupSlotModel;
        if (group != null && group.Get("save_blocked").VariantType == Godot.Variant.Type.Bool && !group.Get("save_blocked").AsBool())
        {
            if (group.Get("_settling_month").AsInt32() >= 0)
                throw new InvalidOperationException("Group month close is still in progress.");
            if (group.Get("save_error").AsString() == "write_failed" && !group.Call("persist").AsBool())
                throw new InvalidOperationException("The group ledger could not be written to the gameplay slot.");
        }
        foreach (var (id, bytes) in ModAssemblyLoader.CollectSaveData()) _assemblySlot[id] = bytes;
        if (_assemblySlot.Count > 0) output.Append(",\"assemblyMods\":").Append(JsonSerializer.Serialize(_assemblySlot));
        if (_pendingGamePayouts.Count > 0) output.Append(",\"pendingGamePayouts\":").Append(JsonSerializer.Serialize(_pendingGamePayouts));
        if (_step6ModWrites != null) output.Append(",\"step6ModWrites\":").Append(JsonSerializer.Serialize(_step6ModWrites));
        if (ScriptSlot.Count > 0) output.Append(",\"scriptMods\":").Append(JsonSerializer.Serialize(ScriptSlot));
    }
    private static (List<PendingGamePayout> Payouts, Dictionary<string, string> Scripts, Dictionary<string, byte[]> Assemblies,
        Dictionary<string, string> Extensions, Step6ModWriteBatch DecisionWrites) ReadModSlot(JsonElement root, bool industry, int month)
    {
        var payouts = root.TryGetProperty("pendingGamePayouts", out var pending)
            ? (pending.Deserialize<List<PendingGamePayout>>() ?? new()).FindAll(p => p != null && p.Due >= 0 && float.IsFinite(p.Amount) && p.Amount > 0) : new();
        var scripts = root.TryGetProperty("scriptMods", out var scriptData) ? scriptData.Deserialize<Dictionary<string, string>>() ?? new() : new();
        var assemblies = root.TryGetProperty("assemblyMods", out var assemblyData) ? assemblyData.Deserialize<Dictionary<string, byte[]>>() ?? new() : new();
        var extensions = new Dictionary<string, string>();
        if (root.TryGetProperty("modData", out var extensionData))
            foreach (var entry in extensionData.EnumerateObject()) extensions[entry.Name] = entry.Value.GetRawText();
        return (payouts, scripts, assemblies, extensions, ReadStep6ModWrites(root, industry, month));
    }

    private void RestoreModSlot(JsonElement root)
    {
        var (payouts, scripts, assemblies, extensions, decisionWrites) = ReadModSlot(root, HasIndustryCampaign, GameMonth);
        _pendingGamePayouts = payouts;
        ScriptSlot = scripts;
        _assemblySlot = assemblies;
        _step6ModWrites = decisionWrites;
        ModAssemblyLoader.RestoreSaveData(_assemblySlot);
        ModAPI.LoadSaveData(extensions);
    }
}

public partial class ModBridge
{
    public string gameplay_slot_get(string modId) => _gm?.ScriptSlot.GetValueOrDefault(modId, "") ?? "";
    public bool gameplay_slot_set(string modId, string json)
    {
        if (DecisionReadOnly || _gm == null || string.IsNullOrWhiteSpace(modId) || json == null) return false;
        // Foundry and Franchise persist through their validated transaction methods.
        if (modId is GameManager.FoundrySlot or GameManager.FranchiseSlot) return false;
        if (modId == GameManager.CorporateDlcId && (!_gm.IsCorporateSession || _gm.GroupSlotProtected)) return false;
        if (modId == "release_winter" && !DlcManager.IsDlcRunning(modId)) return false;
        if (json.Length == 0) { _gm.ScriptSlot.Remove(modId); return true; }
        try { using var document = JsonDocument.Parse(json); }
        catch (JsonException) { return false; }
        _gm.ScriptSlot[modId] = json;
        return true;
    }
}
