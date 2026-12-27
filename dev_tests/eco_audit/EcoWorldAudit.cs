#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    private const string WarehouseAuditName = "QA retained warehouse inventory";

    internal void AuditWarehouseOpening()
    {
        if (Industry.Warehouse.LastMonth != -1 || Industry.Warehouse.Accounts.Count != 0)
            throw new InvalidOperationException("Expected a fresh warehouse ledger");
        var product = new IndustryHardwareProduct { Id = Hardware.NextProductId, Name = WarehouseAuditName,
            Blueprint = new() { Form = IndustryDevice.Coprocessor, Price = 200 }, LaunchMonth = GameMonth, Retired = true };
        product.ReceiveStock(109, 10900);
        Hardware.Products.Add(product);
    }

    internal void AuditWarehouseClose(int month)
    {
        var product = Hardware.Products.Single(row => row.Name == WarehouseAuditName);
        var warehouse = Industry.Warehouse;
        var rows = warehouse.Accounts.GetValueOrDefault(product.Id) ?? [];
        var row = rows.Single(r => r.Month == month);
        GD.Print($"AUDIT WORLD WAREHOUSE M{month} sku={product.Id} inventory={product.Inventory} rows={rows.Count} billed={row.Units} openingDue={row.OpeningDue:R} expense={row.Expense:R} paid={row.Paid:R} due={row.ClosingDue:R}");
        var postings = _res.Cashbook.Where(entry => entry.ReasonKey == HardwarePrefix + "cash.warehouse").ToArray();
        decimal posted = -postings.Sum(entry => entry.ExactPosting.GetValueOrDefault());
        GD.Print($"AUDIT WORLD WAREHOUSE VOUCHERS storageDebits={postings.Length} exactTotal={posted}");
        if (warehouse.LastMonth != month || rows.Count != month || product.Inventory != 109 || row.Units != 109 ||
            row.Exact is not { Expense: 13.08m, Paid: 13.08m, OpeningDue: 0m, ClosingDue: 0m } || postings.Length != month || posted != month * 13.08m)
            throw new InvalidOperationException("Warehouse stock, expense or payment differs at M" + month);
    }

    internal void AuditWorldSnapshot(string label, string reference = null)
    {
        byte[] canonical = IndustryReplayWorld.Canonical(SerializeSaveJson(includeCampusLayout: false));
        string directory = OS.GetEnvironment("APPDATA");
        File.WriteAllBytes(Path.Combine(directory, label + ".canonical.json"), canonical);
        GD.Print($"AUDIT WORLD {label} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(canonical))}");
        if (reference == null) return;

        using var original = JsonDocument.Parse(File.ReadAllBytes(reference));
        using var current = JsonDocument.Parse(canonical);
        var changes = new List<string>();
        AuditWorldDifferences(original.RootElement, current.RootElement, "", changes);
        GD.Print($"AUDIT WORLD DIFF {label} fields={changes.Count}");
        foreach (var change in changes.Take(12)) GD.Print("AUDIT WORLD FIELD " + change);
    }

    internal void AuditWarehouseFinalSave(string slot)
    {
        string before = IndustryWorldHash();
        if (!SaveGame(slot) || !SaveFileIO.Inspect(slot, out _, out bool draft) || draft ||
            IndustryWorldHash() != before) throw new InvalidOperationException("Final warehouse checkpoint rejected");
        using var saved = SaveFileIO.Read(slot);
        if (IndustryReplayWorld.Hash(saved.RootElement.GetRawText()) != before)
            throw new InvalidOperationException("Final warehouse checkpoint differs from live state");
        GD.Print($"AUDIT WORLD WAREHOUSE SAVED month={GameMonth} vouchers={Population.Active.Sum(c => c.CashBook?.Vouchers.Count ?? 0)} hash={before}");
    }

    internal void AuditWorldCheckpoint(string slot)
    {
        AuditCheckpoint(slot);
        using var save = SaveFileIO.Read(slot);
        string path = Path.Combine(OS.GetEnvironment("APPDATA"), "disk.canonical.json");
        File.WriteAllBytes(path, IndustryReplayWorld.Canonical(save.RootElement.GetRawText()));
        AuditWorldSnapshot("pre-save", path);
    }

    private static void AuditWorldDifferences(JsonElement before, JsonElement after, string path, List<string> changes)
    {
        if (before.ValueKind == JsonValueKind.Object && after.ValueKind == JsonValueKind.Object)
        {
            var left = before.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
            var right = after.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
            foreach (string key in left.Keys.Union(right.Keys).OrderBy(key => key, StringComparer.Ordinal))
                AuditWorldDifferences(left.GetValueOrDefault(key), right.GetValueOrDefault(key),
                    path + "/" + key.Replace("~", "~0").Replace("/", "~1"), changes);
            return;
        }
        if (before.ValueKind == JsonValueKind.Array && after.ValueKind == JsonValueKind.Array)
        {
            int a = before.GetArrayLength(), b = after.GetArrayLength();
            for (int i = 0; i < Math.Max(a, b); i++)
                AuditWorldDifferences(i < a ? before[i] : default, i < b ? after[i] : default, path + "/" + i, changes);
            return;
        }
        string oldValue = Describe(before), newValue = Describe(after);
        if (!StringComparer.Ordinal.Equals(oldValue, newValue)) changes.Add($"{path} before={oldValue} after={newValue}");

        static string Describe(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Undefined => "<missing>",
            JsonValueKind.Object => "<object>",
            JsonValueKind.Array => "<array>",
            _ => value.GetRawText()
        };
    }
}
#endif
