using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    // Only use the detached, validated save. Loading a slot must never run a market
    // close, draw random numbers or charge the player for months already observed.
    internal static void ValidateEcoSave(IndustryCampaignData data, int month)
    {
        if (data?.Kernel == null || data.LastMonth < 0 || data.LastMonth > month ||
            data.Kernel.Month != data.LastMonth)
            throw new JsonException("Invalid economic close boundary");

        if (data.GroupPolicy is not { Valid: true } || data.EcoPolicyMonth < -1 ||
            data.EcoPolicyMonth > month || data.EcoPolicyAction is not { Length: <= 128 })
            throw new JsonException("Invalid delegated investment policy");

        // Before venture demand was saved, there is no evidence of a shortage.
        // Start with a neutral reading at the last actual close, not the calendar
        // month (a paused or interrupted campaign may be behind the calendar).
        if (data.LastVentureDemand == null && data.LastMonth > 0)
            data.LastVentureDemand = new VentureDemandClose(data.LastMonth, 0, 0);
        try { ValidateEcoHouseholds(data, month); }
        catch (Exception ex) when (ex is OverflowException or ArgumentException or InvalidOperationException)
        {
            throw new JsonException("Invalid household statement", ex);
        }
        if (data.LastVentureDemand is not { } close) return;
        static bool Gap(double value) => double.IsFinite(value) && value is >= 0 and <= 1;
        if (close.Month < 0 || close.Month > data.LastMonth || !Gap(close.GameGap) || !Gap(close.HardwareGap))
            throw new JsonException("Invalid closed venture demand");
    }

    private static void ValidateEcoHouseholds(IndustryCampaignData data, int month)
    {
        static bool Share(double x) => double.IsFinite(x) && x is >= 0 and <= 1;
        static void Parts(long[] income, double potential, HouseholdPart[] parts, bool transition, long saved, long spent, long deposited,
            long savingsRefunded, long pending, long deferred, long hardwareOrdinary, long[] ordinaryRefunds = null)
        {
            if (saved < 0 || spent < 0 || savingsRefunded < 0 || spent > checked(saved + savingsRefunded) ||
                deposited < 0 || pending < 0 || deferred < 0 || hardwareOrdinary < 0) throw new JsonException("Invalid household savings");
            _ = checked(saved + savingsRefunded - spent + deposited + pending + deferred);
            var limits = HouseholdWallet.Open(income, potential).Parts;
            if (parts == null || parts.Length != limits.Length) throw new JsonException("Missing household categories");
            if (ordinaryRefunds != null && (ordinaryRefunds.Length != limits.Length || ordinaryRefunds.Any(value => value < 0) ||
                ordinaryRefunds[(int)HouseholdUse.Hardware] != 0))
                throw new JsonException("Invalid precise ordinary refund categories");
            for (int i = 0; i < parts.Length; i++)
            {
                var p = parts[i];
                if (p == null || p.Use != limits[i].Use || p.BudgetCents < 0 || !transition && p.BudgetCents != limits[i].BudgetCents ||
                    p.ImmediateRefundCents < 0 || p.ImmediateRefundCents > p.GrossCents || p.DelayedRefundCents < 0 ||
                    (p.Use == HouseholdUse.Hardware
                        ? spent > p.GrossCents - p.ImmediateRefundCents ||
                            checked(p.GrossCents - p.ImmediateRefundCents - spent + deposited - hardwareOrdinary) > p.BudgetCents
                        : p.GrossCents - p.ImmediateRefundCents > checked(p.BudgetCents + (ordinaryRefunds?[i] ?? 0))))
                    throw new JsonException("Invalid household spending");
            }
            if (parts.Sum(p => p.BudgetCents) != income.Sum()) throw new JsonException("Unbalanced household budget");
            _ = parts.Sum(p => p.SpentCents);
        }

        static bool RegionSet(System.Collections.Generic.IEnumerable<string> regions)
        {
            var ids = regions.ToHashSet(StringComparer.Ordinal);
            return ids.SetEquals(EconomicRegionCatalog.ActiveIds) || ids.SetEquals(EconomicRegionCatalog.LegacyIds) ||
                ids.SetEquals(EconomicRegionCatalog.ActiveIds.Append("EM"));
        }
        static bool Transition(int count) => count == EconomicRegionCatalog.ActiveIds.Count + 1;
        if (data.ConsumerClose is { } closed)
        {
            if (closed.Month != data.LastMonth || closed.Regions == null || !RegionSet(closed.Regions.Keys))
                throw new JsonException("Invalid consumer statement month or region count");
            foreach (var region in closed.Regions.Keys)
            {
                if (!closed.Regions.TryGetValue(region, out var row) || row == null ||
                    row.BudgetCents < 0 || row.ImmediateRefundCents < 0 || row.GrossCents < row.ImmediateRefundCents ||
                    row.HeldCents < 0 || row.SpentCents > row.BudgetCents - row.HeldCents ||
                    !double.IsFinite(row.Opportunities) || row.Opportunities < 0 || !Share(row.SupplyPull) ||
                    row.PlatformPull is not { Length: 3 } || !row.PlatformPull.All(Share))
                    throw new JsonException("Invalid consumer region " + region);
                Parts(row.IncomeCents, row.Potential, row.Parts, Transition(closed.Regions.Count),
                    row.HardwareSavingsOpeningCents, row.HardwareSavingsSpentCents, row.HardwareSavingsDepositedCents,
                    row.HardwareSavingsRefundedCents, row.HardwareSavingsPendingRefundCents, row.HardwareSavingsDeferredRefundCents,
                    row.HardwareOrdinaryRefundCents, row.ExactOrdinaryRefundCents);
            }
        }

        // A sale between monthly closes can already belong to the next wallet.
        if (data.HouseholdBook is not { } book) return;
        if (book.Month < data.LastMonth || book.Month > Math.Max((long)data.LastMonth + 1, month) ||
            book.Regions == null || !RegionSet(book.Regions.Keys)) throw new JsonException("Invalid household period");
        var legacySavingsSources = data.Kernel.DynamicMarket?.Cohorts?.Groups
            .Where(group => group.HardConstraintId == "legacy-region")
            .SelectMany(group => DmCohortService.ReadExactLayers(group).Select(layer => (group.EconomyId, group.ClassId, layer.Id))).ToHashSet();
        foreach (var region in book.Regions.Keys)
        {
            if (!book.Regions.TryGetValue(region, out var wallet) || wallet?.Payments == null || wallet.HardwareSavingsDeposits == null)
                throw new JsonException("Missing household wallet " + region);
            var ordinary = VerifyDmHouseholdRefunds(wallet, data.Kernel.DynamicMarket?.Retail, region, book.Month);
            Parts(wallet.IncomeCents, wallet.Potential, wallet.Parts, Transition(book.Regions.Count),
                wallet.HardwareSavingsOpeningCents, wallet.HardwareSavingsSpentCents, wallet.HardwareSavingsDepositedCents,
                wallet.HardwareSavingsRefundedCents, wallet.HardwareSavingsPendingRefundCents, wallet.HardwareSavingsDeferredRefundCents,
                wallet.HardwareOrdinaryRefundCents, ordinary);
            if (wallet.HardwareSavingsOpeningCents == 0 ? wallet.HardwareSavingsSourceMonth != -1 :
                wallet.HardwareSavingsSourceMonth < 0 || wallet.HardwareSavingsSourceMonth >= book.Month)
                throw new JsonException("Invalid household savings source period");
            long deposits = 0;
            foreach (var (id, deposit) in wallet.HardwareSavingsDeposits)
            {
                bool verifiedLegacyRegion = deposit is { SourceKind: HouseholdSavingsSourceKind.Unspecified } &&
                    legacySavingsSources?.Contains((deposit.EconomyId, deposit.ClassId, id)) == true;
                deposits = checked(deposits + HouseholdSavingsDeposit.Validate(region, id, deposit, verifiedLegacyRegion));
            }
            if (deposits != wallet.HardwareSavingsDepositedCents) throw new JsonException("Household savings deposit mismatch");
            long savedSpent = 0;
            var totals = new (long Gross, long Immediate, long Delayed)[wallet.Parts.Length];
            foreach (var (id, payment) in wallet.Payments)
            {
                int sep = id.IndexOf(':');
                if (sep <= 0 || string.IsNullOrWhiteSpace(id[(sep + 1)..]) ||
                    !Enum.TryParse<HouseholdUse>(id.AsSpan(0, sep), out var use) || (uint)use >= totals.Length ||
                    id[..sep] != use.ToString() || payment == null || payment.Immediate < 0 || payment.Gross < payment.Immediate ||
                    payment.Delayed < 0 || payment.Delayed > 0 && payment.Gross != 0 ||
                    payment.HardwareSavingsCents < 0 || payment.HardwareSavingsCents > payment.Gross ||
                    payment.HardwareSavingsCents > 0 && (use != HouseholdUse.Hardware || payment.Immediate != 0 || payment.Delayed != 0) ||
                    payment.Form is Platform form && (uint)form >= 3)
                    throw new JsonException("Invalid household payment");
                ref var t = ref totals[(int)use];
                checked { t.Gross += payment.Gross; t.Immediate += payment.Immediate; t.Delayed += payment.Delayed; }
                savedSpent = checked(savedSpent + payment.HardwareSavingsCents);
            }
            if (savedSpent != wallet.HardwareSavingsSpentCents) throw new JsonException("Household savings spending mismatch");
            foreach (var p in wallet.Parts)
                if (totals[(int)p.Use] != (p.GrossCents, p.ImmediateRefundCents, p.DelayedRefundCents))
                    throw new JsonException("Household payment mismatch");
            if (data.ConsumerClose is { } snapshot && snapshot.Month == book.Month &&
                (!snapshot.Regions.TryGetValue(region, out var recorded) || !wallet.Parts.SequenceEqual(recorded.Parts) ||
                 !wallet.IncomeCents.SequenceEqual(recorded.IncomeCents) ||
                wallet.HardwareSavingsOpeningCents != recorded.HardwareSavingsOpeningCents ||
                wallet.HardwareSavingsSpentCents != recorded.HardwareSavingsSpentCents ||
                wallet.HardwareSavingsDepositedCents != recorded.HardwareSavingsDepositedCents ||
                wallet.HardwareSavingsRefundedCents != recorded.HardwareSavingsRefundedCents ||
                wallet.HardwareSavingsPendingRefundCents != recorded.HardwareSavingsPendingRefundCents ||
                wallet.HardwareSavingsDeferredRefundCents != recorded.HardwareSavingsDeferredRefundCents ||
                wallet.HardwareOrdinaryRefundCents != recorded.HardwareOrdinaryRefundCents ||
                !ordinary.SequenceEqual(recorded.ExactOrdinaryRefundCents ?? new long[4])))
                throw new JsonException("Household statement differs from wallet");
            if (data.ConsumerClose is { } previous && previous.Month < book.Month && previous.Regions.TryGetValue(region, out var prior) &&
                (wallet.HardwareSavingsOpeningCents != prior.HardwareSavingsClosingCents ||
                 wallet.HardwareSavingsOpeningCents > 0 && wallet.HardwareSavingsSourceMonth != previous.Month))
                throw new JsonException("Household savings carry does not reconcile");
        }
        var savingsByRegion = data.Kernel.DynamicMarket?.Cohorts?.Groups
            .Select(group => (Region: DmCohortGroupRegion(group), Savings: DmCohortService.SavingsTotal(group)))
            .Where(group => group.Savings != 0).GroupBy(group => group.Region)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Savings), StringComparer.Ordinal);
        if (savingsByRegion != null && (savingsByRegion.Keys.Any(region => !book.Regions.ContainsKey(region)) ||
            book.Regions.Any(row => row.Value.HardwareSavingsClosing != savingsByRegion.GetValueOrDefault(row.Key))))
            throw new JsonException("Household savings differs from precise cohort balances");
    }

    private static long[] VerifyDmHouseholdRefunds(HouseholdWallet wallet, DmRetailState retail, string region, int month)
    {
        if (wallet.HardwareRefunds == null || wallet.ExactOrdinaryRefunds == null)
            throw new JsonException("Missing precise household refund ledger");
        bool Original(string key, long amount, DmUnitCashUse use, out DmRetailReceipt receipt)
        {
            receipt = null;
            return retail != null && retail.Refunds.TryGetValue(key, out var refund) && refund.Month == month && refund.Minor == amount &&
                retail.Receipts.TryGetValue(refund.ReceiptId, out receipt) && receipt.CashUse == use && receipt.Region == region;
        }
        long current = 0, pending = 0, deferred = 0, hardwareCash = 0;
        foreach (var (key, refund) in wallet.HardwareRefunds)
        {
            if (refund == null || refund.OrdinaryCents < 0 || refund.SavingsCents < 0 || refund.SameMonth && refund.Deferred ||
                !Original(key, checked(refund.OrdinaryCents + refund.SavingsCents), DmUnitCashUse.Hardware, out var receipt) ||
                receipt.RegionalPaymentId != refund.OriginalPaymentId || refund.SameMonth != (receipt.Month == month))
                throw new JsonException("Invalid exact hardware refund provenance");
            hardwareCash = checked(hardwareCash + refund.OrdinaryCents);
            if (refund.SameMonth) current = checked(current + refund.SavingsCents);
            else if (refund.Deferred) deferred = checked(deferred + refund.SavingsCents);
            else pending = checked(pending + refund.SavingsCents);
        }
        if (current != wallet.HardwareSavingsRefundedCents || pending != wallet.HardwareSavingsPendingRefundCents ||
            deferred != wallet.HardwareSavingsDeferredRefundCents || hardwareCash != wallet.HardwareOrdinaryRefundCents)
            throw new JsonException("Hardware refund payment mismatch");
        var ordinary = new long[4];
        foreach (var (key, refund) in wallet.ExactOrdinaryRefunds)
        {
            if (refund == null || refund.Cents <= 0 || !Enum.IsDefined(refund.Use) || refund.Use == HouseholdUse.Hardware ||
                !Original(key, refund.Cents, (DmUnitCashUse)refund.Use, out _))
                throw new JsonException("Invalid exact ordinary refund provenance");
            ordinary[(int)refund.Use] = checked(ordinary[(int)refund.Use] + refund.Cents);
        }
        return ordinary;
    }
}
