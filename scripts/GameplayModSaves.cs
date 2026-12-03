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
        if (ScriptSlot.Count > 0) output.Append(",\"scriptMods\":").Append(JsonSerializer.Serialize(ScriptSlot));
    }
    private void ReadModSlot(JsonElement root)
    {
        _pendingGamePayouts = root.TryGetProperty("pendingGamePayouts", out var payouts)
            ? (payouts.Deserialize<List<PendingGamePayout>>() ?? new()).FindAll(p => p != null && p.Due >= 0 && float.IsFinite(p.Amount) && p.Amount > 0) : new();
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
        if ((modId == GameManager.CorporateDlcId && _gm.GroupSlotProtected) ||
            modId == GameManager.FranchiseSlot) return false;
        if (json.Length == 0) { _gm.ScriptSlot.Remove(modId); return true; }
        try { using var document = JsonDocument.Parse(json); }
        catch (JsonException) { return false; }
        _gm.ScriptSlot[modId] = json;
        return true;
    }
}
