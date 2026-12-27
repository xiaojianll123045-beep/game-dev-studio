using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

internal enum Step6ModWriteKind
{
    SetMoney = 1,
    AddMoney = 2,
    AddInspiration = 3,
    SetInspiration = 4,
    SetTrust = 5,
    AddCasualFans = 6,
    AddDiehardFans = 7
}

internal readonly record struct Step6ModWrite(Step6ModWriteKind Kind, double Value)
{
    internal bool IsValid => Kind switch
    {
        Step6ModWriteKind.SetMoney or Step6ModWriteKind.AddMoney or Step6ModWriteKind.AddInspiration or
        Step6ModWriteKind.SetInspiration or Step6ModWriteKind.SetTrust => float.IsFinite((float)Value),
        Step6ModWriteKind.AddCasualFans or Step6ModWriteKind.AddDiehardFans =>
            Value >= int.MinValue && Value <= int.MaxValue && Math.Truncate(Value) == Value,
        _ => false
    };
}

public partial class GameManager
{
    private sealed record Step6ModWriteBatch(long DueMonth, List<Step6ModWrite> Commands)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<OfficeOrder> Office { get; set; }
    }
    private Step6ModWriteBatch _step6ModWrites;
    internal bool ModDecisionReadOnly => KernelPhase == IndustryKernelPhase.Rivals || AcquisitionCareerStopped || DuePlayerAcquisition;

    // True means this call was handled at the decision boundary, even if its value was invalid.
    internal bool DeferStep6ModWrite(Step6ModWriteKind kind, double value)
    {
        if (!ModDecisionReadOnly) return false;
        var command = new Step6ModWrite(kind, value);
        if (!command.IsValid) return true;
        _step6ModWrites ??= new((long)GameMonth + 1, new());
        _step6ModWrites.Commands.Add(command);
        return true;
    }

    private void ApplyStep6ModCommands()
    {
        if (!HasIndustryCampaign || _step6ModWrites is not { } batch || batch.DueMonth > GameMonth) return;
        _step6ModWrites = null;
        foreach (var command in batch.Commands)
        {
            float value = (float)command.Value;
            switch (command.Kind)
            {
                case Step6ModWriteKind.SetMoney: _res?.SetCashDuringPlay(value); break;
                case Step6ModWriteKind.AddMoney: if (_res != null) _res.AddCashDuringPlay(value); break;
                case Step6ModWriteKind.AddInspiration: _res?.GainInspiration(value); break;
                case Step6ModWriteKind.SetInspiration: if (_res != null) _res.Inspiration = Mathf.Min(value, _res.MaxInspiration); break;
                case Step6ModWriteKind.SetTrust: if (_devMgr != null) _devMgr.PlayerTrust = Mathf.Clamp(value, 0, 100); break;
                case Step6ModWriteKind.AddCasualFans: _fanMgr?.ChangeFans(casual: (int)command.Value); break;
                case Step6ModWriteKind.AddDiehardFans: _fanMgr?.ChangeFans(diehard: (int)command.Value); break;
            }
        }
        if (batch.Office is {} orders) foreach (var order in orders) ExecuteOfficeOrder(order);
    }

    private static Step6ModWriteBatch ReadStep6ModWrites(JsonElement root, bool industry, int month)
    {
        if (!root.TryGetProperty("step6ModWrites", out var data)) return null;
        var batch = data.Deserialize<Step6ModWriteBatch>();
        if (!industry || batch?.Commands == null || (batch.Commands.Count == 0 && batch.Office is not { Count: > 0 }) ||
            batch.Office is { } orders && (orders.Count > MaxOfficeOrders || orders.Exists(o => o?.Request?.Valid != true || o.Signed != month)) || batch.DueMonth != (long)month + 1 ||
            batch.Commands.Exists(command => !command.IsValid))
            throw new JsonException("Invalid pending Step 6 Mod writes.");
        return batch;
    }
}

public partial class ModBridge
{
    private bool DecisionReadOnly => _gm?.ModDecisionReadOnly == true;
    private bool DeferDecisionWrite(Step6ModWriteKind kind, double value) => _gm?.DeferStep6ModWrite(kind, value) == true;
}
