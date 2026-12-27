using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed record DmRefundRun(DmCountryHouseholdSpan Household, DmUnitCashPayment Credit, bool Revoke,
        string EconomyId, string CurrencyId);

    private static IEnumerable<DmRefundRun> DmRefundRuns(DmRetailReceipt receipt, long cumulative, long revokeThrough)
    {
        long unit = receipt.UnitMinor;
        long offset = 0;
        long previousRevocations = receipt.RevokedUnits;
        foreach (var payer in receipt.Payers)
        {
            if (payer?.Household is not { Start: >= 0, Count: > 0 } span ||
                string.IsNullOrWhiteSpace(span.SourceId) || span.Start > long.MaxValue - span.Count)
                throw new InvalidOperationException("Invalid stable household in retail receipt");
            var original = new DmUnitCashPayment(payer.OrdinaryMinorPerUnit, payer.SavingsMinorPerUnit);
            if (original.OrdinaryMinor < 0 || original.SavingsMinor < 0 || original.TotalMinor != unit)
                throw new InvalidOperationException("Retail receipt payer amounts do not reconcile");
            long first = Math.Clamp(receipt.RefundedMinor / unit - offset, 0, span.Count);
            long last = Math.Clamp(cumulative / unit - offset, 0, span.Count);
            long revokeFirst = Math.Clamp(previousRevocations - offset, 0, span.Count);
            long revokeLast = Math.Clamp(revokeThrough - offset, 0, span.Count);
            long[] boundaries = [0, first, Math.Min(first + (first < span.Count ? 1 : 0), span.Count), last,
                Math.Min(last + (last < span.Count ? 1 : 0), span.Count), revokeFirst, revokeLast, span.Count];
            var cuts = boundaries.Distinct().Order().ToArray();
            for (int i = 0; i + 1 < cuts.Length; i++)
            {
                long position = cuts[i];
                long purchaseStart = checked((offset + position) * unit);
                long before = Math.Clamp(receipt.RefundedMinor - purchaseStart, 0, unit);
                long after = Math.Clamp(cumulative - purchaseStart, 0, unit);
                bool revoke = position >= revokeFirst && position < revokeLast;
                if (after == before && !revoke) continue;
                var refund = DmUnitCash.Refund(original, before, after - before);
                yield return new(new(span.SourceId, checked(span.Start + position), cuts[i + 1] - position),
                    refund, revoke, payer.EconomyId, payer.CurrencyId);
            }
            offset = checked(offset + span.Count);
        }
        if (offset != receipt.Units) throw new InvalidOperationException("Retail refund payer count differs from the receipt");
    }

    private void ApplyDmExactRefund(DmRetailReceipt receipt, string refundId, long cumulative, long revokeThrough, int month)
    {
        var runs = DmRefundRuns(receipt, cumulative, revokeThrough).ToArray();
        var bySource = runs.ToLookup(run => run.Household.SourceId, StringComparer.Ordinal);
        var state = DynamicMarket.Cohorts;
        var archives = state.Groups.Where(group => group.SavingsBuckets != null)
            .Select(group => (Group: group, group.Layers, group.SavingsBuckets)).ToArray();
        DmCohortService.MaterializeSavings(state);
        try
        {
            ApplyDmExactRefundRuns(state, receipt, refundId, month, cumulative - receipt.RefundedMinor, runs, bySource);
        }
        catch
        {
            foreach (var (group, layers, buckets) in archives)
            {
                group.Layers = layers;
                group.SavingsBuckets = buckets;
            }
            throw;
        }
        if (archives.Length > 0) DmCohortService.PackSavings(state);
    }

    private static List<(long Start, long Count, DmRefundRun Run)> MatchRefundSlots(DmCohortGroup group, DmCohortLayer layer, ILookup<string, DmRefundRun> bySource)
    {
        List<(long Start, long Count, DmRefundRun Run)> intervals = null;
        long offset = 0;
        foreach (var span in DmCountryUnits.Households(layer))
        {
            foreach (var run in bySource[span.SourceId])
            {
                long start = Math.Max(span.Start, run.Household.Start);
                long end = Math.Min(span.End, run.Household.End);
                if (start >= end) continue;
                if (group.EconomyId != run.EconomyId || group.CurrencyId != run.CurrencyId)
                    throw new InvalidOperationException("Original payer changed economy or currency");
                (intervals ??= new()).Add((checked(offset + (start - span.Start)), end - start, run));
            }
            offset = checked(offset + span.Count);
        }
        return intervals;
    }
#if DEBUG
    internal static void CheckRefundSlots()
    {
        var receipt = new DmRetailReceipt("purchase", "pc", "hardware", 2, 2, 100)
        {
            Payers = [new("AUS", "AUD", new("source", 3, 2), 40, 60)]
        };
        var group = new DmCohortGroup { EconomyId = "AUS", CurrencyId = "AUD" };
        var layer = new DmCohortLayer { Id = "merged", Count = 5, HouseholdSpans = [new("other", 0, 2), new("source", 2, 3)] };
        var neighbour = new DmCohortLayer { Id = "neighbour", Count = 2, HouseholdSpans = [new("source", 0, 2)] };
        var credits = new long[2]; long ordinary = 0, savings = 0;
        foreach (long cumulative in new long[] { 35, 140, 200 })
        {
            receipt = System.Text.Json.JsonSerializer.Deserialize<DmRetailReceipt>(System.Text.Json.JsonSerializer.Serialize(receipt));
            var runs = DmRefundRuns(receipt, cumulative, cumulative / 100).ToLookup(r => r.Household.SourceId);
            if (MatchRefundSlots(group, neighbour, runs) != null) throw new InvalidOperationException("Neighbour refund");
            foreach (var (start, count, run) in MatchRefundSlots(group, layer, runs))
            {
                for (long i = start; i < start + count; i++) credits[i-3] += run.Credit.TotalMinor;
                ordinary += count * run.Credit.OrdinaryMinor; savings += count * run.Credit.SavingsMinor;
            }
            if (ordinary + savings != cumulative) throw new InvalidOperationException("Refund total");
            receipt.RefundedMinor = cumulative; receipt.RevokedUnits = cumulative / 100;
        }
        if (credits[0] != 100 || credits[1] != 100 || ordinary != 80 || savings != 120) throw new InvalidOperationException("Refund identity");
        var hardware = new DmRetailReceipt("paid", "pc", "hardware", 2, 1, 100) { HardwareId = "pc", CashUse = DmUnitCashUse.Hardware };
        var credit = new DmRefundRun(new("source", 3, 1), new(40, 60), true, "AUS", "AUD");
        foreach (var (month, opened) in new[] { (2, 2), (3, 2), (3, 3) })
        {
            var payer = new DmCohortLayer { Id = "payer", Count = 1 };
            payer.Devices.Add("paid", new("paid", "pc"));
            payer.Entitlements.Add("included", new("included", "license", "primary", "paid", 2));
            payer.Devices.Add("kept", new("kept", "pc"));
            CreditRefundLayer(payer, hardware, credit, month, opened);
            var purchaseBook = HouseholdWallet.Open([200, 0, 0], 0, 60, 1);
            purchaseBook.Post(HouseholdUse.Hardware, "payment", new(100, 0, 0, null, 60));
            var book = month == 2 ? purchaseBook : HouseholdWallet.Open([200, 0, 0], 0);
            for (int repeat = 0; repeat < 2; repeat++)
                book.PostHardwareRefund("refund", "payment", 40, 60, month == 2, opened < month);
            try { book.PostHardwareRefund("refund", "payment", 41, 60, month == 2, opened < month); throw new Exception("Conflicting refund accepted"); }
            catch (InvalidOperationException ex) when (ex.Message == "Conflicting hardware household refund") { }
            if (month == 2)
            {
                try { book.PostHardwareRefund("excess", "payment", 0, 1, true, false); throw new Exception("Excess accepted"); }
                catch (InvalidOperationException ex) when (ex.Message == "Hardware refund exceeds its original payment sources") { }
            }
            if (book.HardwareRefunds.Count != 1 || book.HardwareOrdinaryRefundCents != payer.WalletMinor + (payer.OrdinaryRefundCarry?.Hardware ?? 0) ||
                book.HardwareSavingsRefundedCents != payer.HardwareSavingsMinor || book.HardwareSavingsPendingRefundCents != payer.HardwareSavingsPendingMinor ||
                book.HardwareSavingsDeferredRefundCents != payer.HardwareSavingsDeferredRefundMinor || book.HardwareSavingsClosing != 60)
                throw new InvalidOperationException("Regional refund mismatch");
            if (payer.Devices.ContainsKey("paid") || !payer.Devices.ContainsKey("kept") || payer.Entitlements["included"].RevokedMonth != month ||
                payer.WalletMinor != (opened < month ? 0 : 40) || (payer.OrdinaryRefundCarry?.Hardware ?? 0) != (opened < month ? 40 : 0) ||
                payer.HardwareSavingsMinor != (month == 2 ? 60 : 0) || payer.HardwareSavingsPendingMinor != (month == 3 && opened == 3 ? 60 : 0) ||
                payer.HardwareSavingsDeferredRefundMinor != (opened < month ? 60 : 0)) throw new InvalidOperationException("Refund credit timing");
        }
        Godot.GD.Print("REGIONAL REFUND PASS periods=3 duplicates=3 conflicts=3 excess=1");
        Godot.GD.Print("REFUND CREDIT PASS sameMonth=1 beforeOpen=1 afterOpen=1 rights=1");
        Godot.GD.Print("REFUND SLOT PASS payers=2 ordinary=80 savings=120 neighbour=0");
    }
#endif
    private void ApplyDmExactRefundRuns(DmCohortState state, DmRetailReceipt receipt, string refundId, int month, long refundMinor,
        DmRefundRun[] runs, ILookup<string, DmRefundRun> bySource)
    {
        var replacements = new List<(DmCohortGroup Group, DmCohortLayer Layer, List<DmCohortLayer> Branches)>();
        var trades = new List<(string LayerId, string EconomyId, long Units)>();
        ulong seed = ReplayStreams?.DomainSeed("dynamic-market-retail-refund") ?? 0;
        long matched = 0, ordinary = 0, savings = 0;
        bool sameMonth = month == receipt.Month;
        foreach (var group in state.Groups)
        foreach (var layer in group.Layers)
        {
            var intervals = MatchRefundSlots(group, layer, bySource);
            if (intervals == null) continue;

            var branches = new List<DmCohortLayer>();
            var rest = layer;
            long consumed = 0, revoked = 0;
            int ordinal = 0;
            foreach (var (start, count, run) in intervals.OrderBy(row => row.Start))
            {
                if (start < consumed) throw new InvalidOperationException("Overlapping original household refund slots");
                if (start > consumed)
                {
                    var (skipped, tail) = DmCohortService.Split(rest, start - consumed, seed, month, "retail-refund", ordinal++, refundId);
                    branches.Add(skipped);
                    rest = tail;
                }
                var (returned, after) = DmCohortService.Split(rest, count, seed, month, "retail-refund", ordinal++, refundId);
                CreditRefundLayer(returned, receipt, run, month, state.LastOpenedMonth);
                if (run.Revoke) revoked = checked(revoked + count);
                branches.Add(returned);
                rest = after;
                consumed = checked(start + count);
                matched = checked(matched + count);
                ordinary = checked(ordinary + count * run.Credit.OrdinaryMinor);
                savings = checked(savings + count * run.Credit.SavingsMinor);
            }
            if (rest != null) branches.Add(rest);
            replacements.Add((group, layer, branches));
            if (revoked > 0) trades.Add((layer.Id, group.EconomyId, revoked));
        }
        if (matched != runs.Sum(run => run.Household.Count) || checked(ordinary + savings) != refundMinor)
            throw new InvalidOperationException("Original household refund slots did not reconcile");

        if (receipt.CashUse == DmUnitCashUse.Hardware && (ordinary > 0 || savings > 0))
            HouseholdFor(receipt.Region, month).PostHardwareRefund(refundId, receipt.RegionalPaymentId, ordinary, savings,
                sameMonth, !sameMonth && state.LastOpenedMonth < month);
        else if (ordinary > 0 && !sameMonth && receipt.CashUse is { } purpose)
            HouseholdFor(receipt.Region, month).PostExactOrdinaryRefund(refundId, (HouseholdUse)purpose, ordinary);
        foreach (var (group, layer, branches) in replacements)
        {
            int index = group.Layers.IndexOf(layer);
            group.Layers[index] = branches[0];
            group.Layers.AddRange(branches.Skip(1));
        }
        if (DynamicMarketMonth?.Retail is { Closed: false } retail && receipt.Content)
            foreach (var (layerId, economyId, units) in trades)
                retail.Trades.Add(new(DmExposurePools.Key(refundId, layerId), economyId, receipt.CategoryId, 0, units));
    }

    private static void CreditRefundLayer(DmCohortLayer returned, DmRetailReceipt receipt, DmRefundRun run, int month, int opened)
    {
        bool sameMonth = month == receipt.Month;
        if (run.Credit.OrdinaryMinor > 0 && opened < month && receipt.CashUse is { } purpose)
            returned.OrdinaryRefundCarry = (returned.OrdinaryRefundCarry ?? default).Add(purpose, run.Credit.OrdinaryMinor);
        else
        {
            DmUnitCash.ApplyOrdinary(returned, receipt.CashUse, run.Credit.OrdinaryMinor);
            if (receipt.CashUse == DmUnitCashUse.Hardware)
                returned.HardwareSavingRoomMinor = checked(returned.HardwareSavingRoomMinor + run.Credit.OrdinaryMinor);
        }
        if (sameMonth) returned.HardwareSavingsMinor = checked(returned.HardwareSavingsMinor + run.Credit.SavingsMinor);
        else if (opened == month)
            returned.HardwareSavingsPendingMinor = checked(returned.HardwareSavingsPendingMinor + run.Credit.SavingsMinor);
        else
            returned.HardwareSavingsDeferredRefundMinor = checked(returned.HardwareSavingsDeferredRefundMinor + run.Credit.SavingsMinor);
        _ = checked(returned.HardwareSavingsMinor + returned.HardwareSavingsPendingMinor + returned.HardwareSavingsDeferredRefundMinor);
        if (run.Revoke) RevokeDmRetailRefundRights(returned, receipt, month);
    }

    private static void RevokeDmRetailRefundRights(DmCohortLayer layer, DmRetailReceipt receipt, int month)
    {
        if (receipt.RenewalLicenseId is { } license)
        {
            var right = layer.Entitlements.Values.SingleOrDefault(x => x.LicenseId == license && x.RenewalTerms.ContainsKey(receipt.Id));
            if (right == null) throw new InvalidOperationException("Renewal refund lost its purchased term");
            var terms = new Dictionary<string, int>(right.RenewalTerms, DmRetailOrdinal);
            int period = terms[receipt.Id];
            terms.Remove(receipt.Id);
            int? end = terms.Count == 0 ? right.InitialEndMonthExclusive : right.EndMonthExclusive - period;
            if (end is null || end <= right.StartMonth)
                throw new InvalidOperationException("Renewal refund would discard its original term");
            layer.Entitlements[right.Id] = right with { EndMonthExclusive = end, RenewalTerms = terms };
            return;
        }
        if (!DmCohortService.RevokeOrderRights(layer, receipt.Id, month))
            throw new InvalidOperationException("Retail refund lost its purchased right");
        if (receipt.HardwareId != null) layer.Devices.Remove(receipt.Id);
    }
}
