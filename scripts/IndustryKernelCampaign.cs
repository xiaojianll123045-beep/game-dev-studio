using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    private static Lazy<IndustryKernelRules> KernelConfig = new(() => IndustryKernelRules.Read(
        FileAccess.GetFileAsString("res://scripts/IndustryKernel/balance_config.json")));
    internal static IndustryKernelRules KernelRules => KernelConfig.Value;
    internal IndustryKernelState Kernel => Industry.Kernel;
    internal bool IndustryKernelHalted => HasIndustryCampaign && Industry?.Kernel?.Interrupted == true;
#if DEBUG
    internal Action KernelAfterFinanceProbe;
#endif
    private void ReleaseKernelBudget()
    {
        var b = Kernel.Budget;
        int fiscalEnd = ((GameMonth - 1) / 12 + 1) * 12;
        CapitalFundRemaining(b, fiscalEnd);
        b.Close(GameMonth);
        Array.Copy(b.Released, Gov.Supplement, b.Released.Length);
    }
    // Published buffers always identify the simulated month. Decision code can consume the preceding close throughout the tick.
    internal IndustryKernelWorld KernelPreviousWorld => Kernel.World.LastOrDefault();
    internal IndustryKernelStatement KernelLastStatement => Kernel.Finance.Statements.LastOrDefault();
    internal IndustryKernelPhase? KernelPhase { get; private set; }
    private int KernelNextBookMonth => Math.Max(GameMonth, (KernelLastStatement?.Month ?? Kernel.Month) + 1);

    private void RecordKernelMilestone(IndustryMilestone entry)
    {
        string id = entry.Id;
        int type = id switch { "first-hit" => 1, "frontier:title" => 8, "frontier:legend" => 7,
            _ when id.StartsWith("genre:", StringComparison.Ordinal) => 1,
            _ when id.StartsWith("hw.first.", StringComparison.Ordinal) => 2,
            _ when id.StartsWith("technology", StringComparison.Ordinal) => 3,
            _ when id.StartsWith("y2k-", StringComparison.Ordinal) => 4,
            _ when id.StartsWith("commerce.", StringComparison.Ordinal) => 5,
            _ when id.StartsWith("frontier:shipped:", StringComparison.Ordinal) => 7, _ => 6 };
        Kernel.Record(GameMonth, type, _res?.Money ?? 0);
    }
    private double KernelInventory() => Hardware.Products.Sum(p => p.InventoryValue + p.InTransit.Sum(l => l.Cost)) + HardwareEngineeringCutInventoryValue +
        HardwareDevelopment.Chips.Where(chip => chip.Spec.OwnerId == PlayerTechCompany && chip.Stock != null)
            .Sum(chip => chip.Stock.InventoryValue + chip.Stock.InTransit.Sum(l => l.Cost) + chip.Stock.BinBook.TotalInventoryValue) +
        Hardware.Products.Where(p => p.Blueprint.ChipId != null).Sum(p => {
            string order = PlayerAssemblyOrder(p);
            return HardwareDevelopment.F13ChipBasis.GetValueOrDefault(order,
                HardwareDevelopment.AllocatedChips.GetValueOrDefault(order) * LegacyAssemblyChipCost(p));
        });

    // The hardware owner calls this once per platform, including zero-sales months after production ends.
    // A second quote for the same month must have no economic effect.
    internal double KernelSoftwareRoyalty(int productId, int month, int units, double monthlyAttach, double hwPiracy,
        double swArbitrage, double swPiracy, double netPrice)
    {
        if (!Kernel.Devices.TryGetValue(productId, out var cohort)) Kernel.Devices.Add(productId, cohort = new());
        if (cohort.Month != month || cohort.Cohorts.Length == 0) {
            if (cohort.Cohorts.Length > 0 && month > cohort.Month + 1) cohort.AgeThrough(month - 1, KernelRules);
            cohort.Open(month, KernelRules);
            cohort.Ship(KernelRules, units, 0);
        }
        return cohort.Royalty(monthlyAttach, hwPiracy, swArbitrage, swPiracy, netPrice);
    }
    // The producer maintains a cumulative count for each model even after it stops selling.
    private long KernelRivalShipments() => MarketRivals.Firms.Sum(f => f.ShippedModels.Values.Sum(m => m.TotalShipped));

    private void PublishKernelWorld(int month, long rivalUnits)
    {
        int healthy = 0;
        double share = Hardware.LastMarketShare;
        foreach (var firm in MarketRivals.Firms) {
            if (!IndependentRival(firm)) continue;
            if (RivalStudio(firm.Name).Money > 0) healthy++;
            share = Math.Max(share, firm.MarketShare);
        }
        long direct = Hardware.Products.Where(p => p.LastSale?.Month == month).Sum(p => (long)p.LastSale.Units);
        long dealer = Channels.Receipts.Where(r => r.Month == month && r.Item.StartsWith("hw/", StringComparison.Ordinal)).Sum(r => (long)r.Units);
        Kernel.World.Add(new(month, healthy, share, direct + dealer,
            rivalUnits, IndustryTech.EffectivePerformance, _devMgr.PlayerTrust, Distribution.Accounts, _empMgr.Employees.Count,
            IndustryTech.WallsCleared, Kernel.Events.Count));
    }
    internal static void ValidateKernel(IndustryKernelState s, int month)
    {
        bool Amounts(double[] a, int length) => a?.Length == length && a.All(SaveAmount);
        bool ValidWorldDates() {
            int previous = s.FirstObserved - 1, gap = 0;
            foreach (var w in s.World) {
                if (w == null) return false;
                if (w.Month > previous + 1 && (gap >= s.SkippedThrough.Count || s.SkippedThrough[gap++] != w.Month - 1)) return false;
                if (w.Month <= previous) return false;
                previous = w.Month;
            }
            return previous == month && gap == s.SkippedThrough.Count;
        }
        if (s == null || s.Month != month || s.FirstObserved < 1 || s.FirstObserved > month + 1 || s.Finance?.Pending == null ||
            s.Finance.Assets == null || s.Finance.Statements == null || s.World == null || s.Events == null || s.Devices == null ||
            s.Budget == null || !ValidCapitalTransfers(s.Budget, month) || s.Budget.LastMonth != month || !Amounts(s.Budget.Remaining, 6) || !Amounts(s.Budget.Released, 6) ||
            !Amounts(s.Finance.RollingIncome, 36) || !Amounts(s.Finance.RollingRecurring, 12) || !ValidCapitalAccounts(s.Finance) ||
            s.Finance.BasisVouchers == null || s.Finance.BasisVouchers.Any(v => v == null || v.Owner == 0 || v.Owner < -3 || v.Owner > s.Finance.LastLineId ||
                !Enum.IsDefined(v.Source) || v.Start < 1 || v.Start > month + 1 || !SavedMonth(v.RecordedMonth, month + 1) || v.ReceiptDay < 0 || !SaveAmount(v.ReceiptAmount) ||
                !SaveAmount(v.OriginalCost) || v.OriginalCost == 0 || !SaveAmount(v.CarryingValue) || v.CarryingValue > v.OriginalCost) ||
            s.SkippedThrough == null || !ValidWorldDates() || s.Finance.Statements.Count != s.World.Count ||
            s.Finance.Statements.Where((w,i) => w == null || w.Month != s.World[i].Month || !SaveAmount(w.Capex) || !SaveAmount(w.Depreciation) || w.RestrictedAssets < 0m).Any() ||
            s.Devices.Any(p => p.Key < 1 || p.Value == null || !SavedMonth(p.Value.Month, month) || !Amounts(p.Value.Cohorts, KernelRules.EndOfLifeAge)) ||
            s.Finance.Assets.Any(a => a == null || a.RemainingLifeMonths is <= 0 || !Enum.IsDefined(a.Kind) || !Enum.IsDefined(a.Source) || a.ReceiptDay < 0 || !SaveAmount(a.ReceiptAmount) || a.Start < 1 || a.Start > month + 1 || !(a.Cost > 0)) ||
            s.Events.Where((e,i) => e == null || e.Sequence != i || e.Month < 0 || e.Month > month + 1).Any())
            throw new JsonException("Invalid industry kernel ledger or month sequence");
        if (!double.IsFinite(s.Finance.Pending.DmSurveyExpense) || s.Finance.Pending.DmSurveyExpense < 0)
            throw new JsonException("Invalid pending survey expense");
        if (!double.IsFinite(s.Finance.Pending.DmBusinessExpense) || s.Finance.Pending.DmBusinessExpense < 0)
            throw new JsonException("Invalid pending procurement expense");
        (s.DynamicMarket ?? throw new JsonException("Null dynamic market state")).Validate(month);
    }
}
