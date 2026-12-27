using System;
using System.Linq;

public partial class GameManager
{
    internal void RecordDmHardwareSavingsIntent(DmCohortGroup group, DmCohortLayer layer, long count, string targetId, int round, int slot = -1)
    {
        if (DynamicMarketMonth is not { } active || round < 0 || count <= 0 || count != layer.Count ||
            string.IsNullOrWhiteSpace(targetId) || layer.HardwareSavingRoomMinor == 0 || !OwnsSavingLayer(group, layer, slot)) return;
        if (layer.HardwareSavingIntentMonth == active.Month) return;
        layer.HardwareSavingIntentMonth = active.Month;
        layer.HardwareSavingTargetId = targetId;
    }

    private static bool OwnsSavingLayer(DmCohortGroup group, DmCohortLayer layer, int slot) =>
        slot == -1 ? group.Layers.Contains(layer) : slot >= 0 && slot < group.Layers.Count && ReferenceEquals(group.Layers[slot], layer);

#if DEBUG
    internal static void CheckSavingSlots()
    {
        var group = new DmCohortGroup();
        var indices = new DmRetailLayerIndices();
        for (int i = 0; i < 4096; i++) group.Layers.Add(new() { Id = i.ToString(), Count = 3, WalletMinor = 7 });
        for (int i = 4095; i >= 0; i--)
        {
            var old = group.Layers[i];
            var buyer = new DmRetailLayer(group, old);
            var saved = new DmCohortLayer { Id = old.Id, Count = 2, WalletMinor = 7 };
            var rest = new DmCohortLayer { Id = old.Id + "r", Count = 1, WalletMinor = 7 };
            int slot = ReplaceDmRetailLayer(buyer, saved, rest, indices);
            if (slot != i || !OwnsSavingLayer(group, saved, slot) || OwnsSavingLayer(group, old, slot) ||
                OwnsSavingLayer(group, saved, group.Layers.Count) || !OwnsSavingLayer(group, rest, indices.For(group)[rest]) ||
                saved.Count + rest.Count != old.Count || saved.Count * saved.WalletMinor + rest.Count * rest.WalletMinor != old.Count * old.WalletMinor)
                throw new System.InvalidOperationException("Invalid savings slot");
        }
        Godot.GD.Print("SAVING SLOT PASS splits=4096 layers=8192");
    }
#endif

    private void SealDmHardwareSavings(HouseholdMonth book)
    {
        if (DynamicMarketMonth is not { } active || book.Month != active.Month) return;
#if DEBUG
        bool reference = SteamManager.QaIsolationActive && Environment.GetEnvironmentVariable("GDT_REFERENCE_SAVINGS_SEAL") == "1";
#endif
        foreach (var group in DynamicMarket.Cohorts.Groups.OrderBy(group => group.Id, StringComparer.Ordinal))
        {
            string region = DmCohortGroupRegion(group);
            if (region == null || !book.Regions.TryGetValue(region, out var wallet)) continue;
            // Only the intent month is fixed throughout the pass. Amounts are checked when each layer is applied.
            var layers = group.Layers.Where(layer => layer.HardwareSavingIntentMonth == active.Month);
#if DEBUG
            if (reference) layers = group.Layers;
#endif
            foreach (var layer in layers.OrderBy(layer => layer.Id, StringComparer.Ordinal))
                ApplyDmHardwareSavings(wallet, group, layer, active.Month);
        }
    }

    internal static long ApplyDmHardwareSavings(HouseholdWallet wallet, DmCohortGroup group, DmCohortLayer layer, int month)
    {
        if (layer.HardwareSavingIntentMonth != month || wallet.HardwareSavingsDeposits.ContainsKey(layer.Id)) return 0;
        long unit = Math.Min(Math.Min(DmUnitCash.Available(layer, DmUnitCashUse.Hardware), layer.HardwareSavingRoomMinor),
            wallet.Available(HouseholdUse.Hardware) / layer.Count);
        if (unit <= 0) return 0;
        bool legacyRegion = group.HardConstraintId == "legacy-region";
        string source = legacyRegion ? group.EconomyId : EconomicRegionCatalog.CanonicalEconomy(group.EconomyId);
        long after = checked(layer.HardwareSavingsPendingMinor + unit);
        _ = checked(layer.HardwareSavingsMinor + after);
        wallet.DepositHardwareSavings(new(source, group.ClassId, layer.Id, layer.HardwareSavingTargetId, layer.Count, unit,
            legacyRegion ? HouseholdSavingsSourceKind.OperatingRegion : HouseholdSavingsSourceKind.Country));
        layer.HardwareSavingsPendingMinor = after;
        DmUnitCash.ApplyOrdinary(layer, DmUnitCashUse.Hardware, -unit);
        layer.HardwareSavingRoomMinor -= unit;
        return unit;
    }
}
