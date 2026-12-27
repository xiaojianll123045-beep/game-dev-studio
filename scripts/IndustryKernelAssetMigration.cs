using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    // Runs on the detached candidate slot, after module validation and before replacing live state.
    private static void MigrateKernelAssetOwners(JsonElement root, IndustryCampaignData state)
    {
        var f = state.Kernel.Finance;
        var hw = state.Hardware;
        var sold = state.Rivals.Firms.SelectMany(firm => firm.DivestedLines).ToArray();
        var lines = hw.Lines.Concat(sold).ToArray();
        var ids = new HashSet<int>();
        foreach (var line in lines) {
            if (line.CapitalId < 0 || line.CapitalId > f.LastLineId || line.CapitalId > 0 && !ids.Add(line.CapitalId))
                throw new JsonException("Invalid factory cost owner");
        }
        if (f.LegacyBasisAllocated) {
            foreach (var line in lines.Where(l => l.CapitalId == 0)) line.CapitalId = checked(++f.LastLineId);
            return;
        }
        var lots = f.Assets.Where(a => a.Owner == 0 && a.Kind == IndustryKernelAssetKind.Equipment && a.Source == IndustryBasisSource.LegacyPool).ToArray();
        var owners = new List<IndustryBasisOwner>();
        for (int i = 0; i < lines.Length; i++) {
            var line = lines[i];
            if (line.CapitalId == 0) line.CapitalId = checked(++f.LastLineId);
            int? installed = sold.Length == 0 && state.Frontiers.Restructurings == 0
                ? state.Milestones.Find(m => m.Id == "hw.line/" + (i + 1))?.Month + 1 : null;
            owners.Add(new(line.CapitalId, installed, IndustryHardwareFactory.LinePrice(0, line.Process), i >= hw.Lines.Count));
        }
        // Court liquidation removes the physical line from all rosters. The highest numbered purchase milestone
        // is a lower bound on how many lines once existed; only the provably missing count is charged to opening equity.
        if (lots.Length > 0 && state.Frontiers.Restructurings > 0) {
            var history = state.Milestones.Where(m => m.Id.StartsWith("hw.line/", StringComparison.Ordinal))
                .Select(m => (Index: int.TryParse(m.Id.AsSpan(8), out int id) ? id : 0, m.Month)).ToArray();
            int missing = Math.Min(history.Length, history.Select(m => m.Index).DefaultIfEmpty().Max() - lines.Length);
            double weight = owners.Select(o => o.Weight).DefaultIfEmpty(IndustryHardwareFactory.LinePrice(0, 1)).Average();
            for (int i = 0; i < missing; i++) owners.Add(new(checked(++f.LastLineId), null, weight, true));
        }
        for (int tier = 1; tier <= hw.Engineering.InstalledTier; tier++)
            owners.Add(new(-tier, null, HardwareEngineeringBalance.At("capex", tier)));
        if (lots.Length > 0 && owners.Count > 0) {
            var cal = SavedStudioClock.Read(root).Calendar;
            var retained = root.TryGetProperty("studioFinance", out var block) && block.TryGetProperty("Cashbook", out var rows) && rows.ValueKind == JsonValueKind.Array
                ? rows.Deserialize<ResourceManager.CashEntry[]>() : Array.Empty<ResourceManager.CashEntry>();
            var payments = retained.Where(e => e is { Day: > 0, Amount: < 0, Category: "industry_hardware" }).ToLookup(e => cal.MonthOf(e.Day) + 1);
            foreach (var lot in lots) {
                var entries = payments[lot.Start];
                double design = entries.Where(e => e.ReasonKey == "industry.hardware.cash.engineering" && !string.IsNullOrEmpty(e.Detail)).Sum(e => -(double)e.Amount);
                // A tagged purchase may share a day and price with an anonymous one. Consume each already-accounted receipt at most once.
                var receipts = entries.Where(e => e.ReasonKey == "industry.hardware.cash.factory").Select(e => new IndustryBasisReceipt(e.Day, -e.Amount)).ToList();
                var tagged = f.Assets.Where(a => a.Start == lot.Start && a.Kind == lot.Kind && a.Owner != 0 && a.Source is IndustryBasisSource.Posted or IndustryBasisSource.LegacyPool).ToArray();
                double taggedCost = tagged.Sum(a => a.Cost);
                double factory = receipts.Sum(v => v.Paid);
                foreach (var known in tagged) {
                    int j = receipts.FindIndex(v => Math.Abs(v.Paid - known.Cost) < .01);
                    if (j >= 0) receipts.RemoveAt(j); else receipts.Clear();
                }
                bool completeHistory = retained.Length < ResourceManager.CashbookLimit || retained[0].Day < cal.Start(lot.Start - 1) + 1;
                double protectedCost = completeHistory && entries.Any() ? Math.Max(design, lot.Cost - Math.Max(0, factory - taggedCost)) : design;
                f.AllocateLegacyLot(KernelRules, lot, state.LastMonth, owners, receipts, protectedCost);
            }
        }
        f.LegacyBasisAllocated = true;
    }
}
