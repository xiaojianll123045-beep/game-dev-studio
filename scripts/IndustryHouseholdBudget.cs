using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal enum HouseholdUse { Games, Hardware, Software, Services }
internal sealed record HouseholdDenial(HouseholdUse Use, long BlockedUnits = 0, long BlockedCents = 0,
    long FlexibleUnits = 0, long FlexibleCents = 0, long ProtectedCents = 0, long UnfundedCents = 0);
internal sealed record HouseholdPayment(long Gross, long Immediate, long Delayed, Platform? Form, long HardwareSavingsCents = 0);
internal sealed record HouseholdHardwareRefund(string OriginalPaymentId, long OrdinaryCents, long SavingsCents, bool SameMonth, bool Deferred = false);
internal sealed record HouseholdOrdinaryRefund(HouseholdUse Use, long Cents);
internal enum HouseholdSavingsSourceKind { Unspecified, Country, OperatingRegion }
internal sealed record HouseholdSavingsDeposit(string EconomyId, string ClassId, string LayerId, string TargetId, long Count, long UnitCents,
    HouseholdSavingsSourceKind SourceKind = HouseholdSavingsSourceKind.Unspecified)
{
    internal string ResolveRegion(bool verifiedLegacyRegion = false)
    {
        string country = EconomicRegionCatalog.CanonicalEconomy(EconomyId);
        bool canonical = country != null && string.Equals(country, EconomyId, StringComparison.Ordinal);
        return SourceKind switch
        {
            HouseholdSavingsSourceKind.Country when canonical => EconomicRegionCatalog.ForEconomy(country),
            HouseholdSavingsSourceKind.OperatingRegion when EconomicRegionCatalog.IsActive(EconomyId) => EconomyId,
            HouseholdSavingsSourceKind.Unspecified when verifiedLegacyRegion && EconomicRegionCatalog.IsActive(EconomyId) => EconomyId,
            HouseholdSavingsSourceKind.Unspecified when canonical => EconomicRegionCatalog.ForEconomy(country),
            HouseholdSavingsSourceKind.Unspecified when EconomicRegionCatalog.IsActive(EconomyId) => EconomyId,
            HouseholdSavingsSourceKind.Unspecified when country != null => EconomicRegionCatalog.ForEconomy(country),
            _ => null,
        };
    }

    internal static long Validate(string region, string key, HouseholdSavingsDeposit deposit, bool verifiedLegacyRegion = false)
    {
        if (deposit == null || string.IsNullOrWhiteSpace(key) || key != deposit.LayerId ||
            string.IsNullOrWhiteSpace(deposit.ClassId) || string.IsNullOrWhiteSpace(deposit.TargetId) ||
            deposit.ResolveRegion(verifiedLegacyRegion) != region || deposit.Count <= 0 || deposit.UnitCents <= 0)
            throw new JsonException("Invalid household savings deposit");
        return checked(deposit.Count * deposit.UnitCents);
    }
}
internal sealed record HouseholdPart(HouseholdUse Use, long BudgetCents, long GrossCents,
    long ImmediateRefundCents, long DelayedRefundCents)
{
    [JsonIgnore] public long SpentCents => checked(GrossCents - ImmediateRefundCents - DelayedRefundCents);
}

// The regional ceiling is partitioned once. A direct game authorization is a second
// constraint on a sale, never an additional source of household money.
internal sealed class HouseholdWallet
{
    public long[] IncomeCents { get; init; }
    public double Potential { get; init; }
    public double BaseOpening { get; set; }
    public double RequestedOpening { get; set; }
    public double PopulationLimitedOpening { get; set; }
    public double FundedOpening { get; set; }
    public HouseholdPart[] Parts { get; init; }
    public Dictionary<string, HouseholdPayment> Payments { get; init; } = new(StringComparer.Ordinal);
    public long HardwareSavingsOpeningCents { get; init; }
    public int HardwareSavingsSourceMonth { get; init; } = -1;
    public Dictionary<string, HouseholdSavingsDeposit> HardwareSavingsDeposits { get; init; } = new(StringComparer.Ordinal);
    public long HardwareSavingsSpentCents { get; set; }
    public long HardwareSavingsDepositedCents { get; set; }
    public Dictionary<string, HouseholdHardwareRefund> HardwareRefunds { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, HouseholdOrdinaryRefund> ExactOrdinaryRefunds { get; init; } = new(StringComparer.Ordinal);
    public long HardwareSavingsRefundedCents { get; set; }
    public long HardwareSavingsPendingRefundCents { get; set; }
    public long HardwareSavingsDeferredRefundCents { get; set; }
    public long HardwareOrdinaryRefundCents { get; set; }

    internal long HardwareSavingsAvailable => checked(HardwareSavingsOpeningCents + HardwareSavingsRefundedCents - HardwareSavingsSpentCents);
    internal long HardwareSavingsClosing => checked(HardwareSavingsAvailable + HardwareSavingsDepositedCents +
        HardwareSavingsPendingRefundCents + HardwareSavingsDeferredRefundCents);
    private readonly Dictionary<string, (HouseholdUse Use, long Units, long Price)> refused = new(StringComparer.Ordinal);

    internal void Observe(HouseholdUse use, string key, long units, long cents)
    {
        if (units > 0 && cents > 0) refused.TryAdd($"{use}:{key}", (use, units, cents));
    }

    // Counterfactual only. Replay rejected orders once against residual cash after all
    // successful transactions. Never redirect replacement savings or rewrite the book.
    internal HouseholdDenial[] Denials()
    {
        var totals = Parts.Select(p => new HouseholdDenial(p.Use)).ToArray();
        long remaining = Parts.Sum(p => Available(p.Use));
        long flexible = remaining - Available(HouseholdUse.Hardware);
        foreach (var (use, units, price) in refused.Values)
        {
            long blocked = Math.Min(units, remaining / price);
            long recovered = Math.Min(blocked, flexible / price);
            remaining -= blocked * price;
            flexible -= recovered * price;
            var old = totals[(int)use];
            checked
            {
                totals[(int)use] = new(use, old.BlockedUnits + blocked, old.BlockedCents + blocked * price,
                    old.FlexibleUnits + recovered, old.FlexibleCents + recovered * price,
                    old.ProtectedCents + (blocked - recovered) * price, old.UnfundedCents + (units - blocked) * price);
            }
        }
        return totals;
    }

    internal static HouseholdWallet Open(long[] income, double potential, long hardwareSavings = 0, int savingsSourceMonth = -1)
    {
        if (income is not { Length: 3 } || income.Any(x => x < 0) || !double.IsFinite(potential) || potential < 0 ||
            hardwareSavings < 0 || (hardwareSavings > 0 ? savingsSourceMonth < 0 : savingsSourceMonth != -1))
            throw new ArgumentException("Invalid household census");
        long total = income.Sum();
        long games = total / 10, devices = total / 2, software = total / 10;
        return new() { IncomeCents = (long[])income.Clone(), Potential = potential, HardwareSavingsOpeningCents = hardwareSavings,
            HardwareSavingsSourceMonth = savingsSourceMonth, Parts = [
            new(HouseholdUse.Games, games, 0, 0, 0), new(HouseholdUse.Hardware, devices, 0, 0, 0),
            new(HouseholdUse.Software, software, 0, 0, 0),
            new(HouseholdUse.Services, total - games - devices - software, 0, 0, 0)] };
    }

    internal long Available(HouseholdUse use)
    {
        var part = Parts[(int)use];
        // Delayed refunds are reported separately. Generic checkout cannot spend the dedicated reserve.
        long transfer = use == HouseholdUse.Hardware ? HardwareSavingsDepositedCents - HardwareSavingsSpentCents : 0;
        long refunded = ExactOrdinaryCredit(use);
        return checked(part.BudgetCents - (part.GrossCents - part.ImmediateRefundCents) - transfer + refunded);
    }

    private long ExactOrdinaryCredit(HouseholdUse use) => use == HouseholdUse.Hardware ? HardwareOrdinaryRefundCents :
        ExactOrdinaryRefunds.Values.Where(row => row.Use == use).Sum(row => row.Cents);

    internal long BaseFunding(HouseholdUse use) => Math.Max(0, checked(Available(use) - ExactOrdinaryCredit(use)));

    internal void PostExactOrdinaryRefund(string key, HouseholdUse use, long cents)
    {
        if (string.IsNullOrWhiteSpace(key) || cents <= 0 || use == HouseholdUse.Hardware || !Enum.IsDefined(use))
            throw new ArgumentException("Invalid precise ordinary refund");
        var entry = new HouseholdOrdinaryRefund(use, cents);
        if (ExactOrdinaryRefunds.TryGetValue(key, out var prior))
        {
            if (entry != prior) throw new InvalidOperationException("Conflicting precise ordinary refund");
            return;
        }
        _ = checked(ExactOrdinaryCredit(use) + cents);
        _ = checked(Available(use) + cents);
        ExactOrdinaryRefunds.Add(key, entry);
    }

    internal void PostHardwareRefund(string key, string originalPaymentId, long ordinary, long savings, bool sameMonth, bool deferred)
    {
        if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(originalPaymentId) || ordinary < 0 || savings < 0 ||
            checked(ordinary + savings) == 0 || sameMonth && deferred) throw new ArgumentException("Invalid hardware household refund");
        var refund = new HouseholdHardwareRefund(originalPaymentId, ordinary, savings, sameMonth, deferred);
        if (HardwareRefunds.TryGetValue(key, out var prior))
        {
            if (prior != refund) throw new InvalidOperationException("Conflicting hardware household refund");
            return;
        }
        if (sameMonth)
        {
            if (!Payments.TryGetValue($"{HouseholdUse.Hardware}:{originalPaymentId}", out var source))
                throw new InvalidOperationException("Original hardware household payment is missing");
            long cashReturned = 0, savingsReturned = 0;
            foreach (var row in HardwareRefunds.Values)
            {
                if (!row.SameMonth || row.OriginalPaymentId != originalPaymentId) continue;
                cashReturned = checked(cashReturned + row.OrdinaryCents);
                savingsReturned = checked(savingsReturned + row.SavingsCents);
            }
            if (ordinary > source.Gross - source.HardwareSavingsCents - cashReturned ||
                savings > source.HardwareSavingsCents - savingsReturned)
                throw new InvalidOperationException("Hardware refund exceeds its original payment sources");
        }
        long available = checked(HardwareSavingsRefundedCents + (sameMonth ? savings : 0));
        long pending = checked(HardwareSavingsPendingRefundCents + (!sameMonth && !deferred ? savings : 0));
        long beforeOpen = checked(HardwareSavingsDeferredRefundCents + (deferred ? savings : 0));
        long cash = checked(HardwareOrdinaryRefundCents + ordinary);
        _ = checked(HardwareSavingsOpeningCents + available - HardwareSavingsSpentCents + HardwareSavingsDepositedCents + pending + beforeOpen);
        _ = checked(Available(HouseholdUse.Hardware) + ordinary);
        HardwareRefunds.Add(key, refund);
        HardwareSavingsRefundedCents = available;
        HardwareSavingsPendingRefundCents = pending;
        HardwareSavingsDeferredRefundCents = beforeOpen;
        HardwareOrdinaryRefundCents = cash;
    }

    internal void Post(HouseholdUse use, string key, HouseholdPayment payment)
    {
        var (gross, immediate, delayed, _, saved) = payment;
        if (string.IsNullOrWhiteSpace(key) || immediate < 0 || immediate > gross || delayed < 0 || delayed > 0 && gross != 0 ||
            saved < 0 || saved > gross || saved > 0 && (use != HouseholdUse.Hardware || immediate != 0 || delayed != 0))
            throw new ArgumentException("Invalid household posting");
        string id = $"{use}:{key}";
        if (Payments.TryGetValue(id, out var prior))
        {
            if (prior != payment) throw new InvalidOperationException($"Conflicting household posting {id}");
            return;
        }
        if (gross - saved > Available(use) || saved > HardwareSavingsAvailable)
            throw new InvalidOperationException($"Household budget exceeded {id}");
        var part = Parts[(int)use];
        Parts[(int)use] = new(use, part.BudgetCents, checked(part.GrossCents + gross),
            checked(part.ImmediateRefundCents + immediate), checked(part.DelayedRefundCents + delayed));
        Payments.Add(id, payment);
        HardwareSavingsSpentCents += saved;
    }

    internal long DepositHardwareSavings(HouseholdSavingsDeposit deposit)
    {
        if (deposit.Count <= 0 || deposit.UnitCents <= 0 || string.IsNullOrWhiteSpace(deposit.LayerId) ||
            string.IsNullOrWhiteSpace(deposit.EconomyId) || string.IsNullOrWhiteSpace(deposit.ClassId) || string.IsNullOrWhiteSpace(deposit.TargetId))
            throw new ArgumentException("Invalid household savings deposit");
        if (HardwareSavingsDeposits.TryGetValue(deposit.LayerId, out var prior))
        {
            if (prior != deposit) throw new InvalidOperationException("Conflicting household savings deposit");
            return 0;
        }
        long cents = checked(deposit.UnitCents * deposit.Count);
        if (cents > Available(HouseholdUse.Hardware)) throw new InvalidOperationException("Household savings exceeds unspent hardware allowance");
        HardwareSavingsDepositedCents = checked(HardwareSavingsDepositedCents + cents);
        HardwareSavingsDeposits.Add(deposit.LayerId, deposit);
        return deposit.UnitCents;
    }
}

internal sealed record HouseholdMonth(int Month, Dictionary<string, HouseholdWallet> Regions);

public partial class IndustryCampaignData
{
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal HouseholdMonth HouseholdBook { get; set; }
}

public partial class GameManager
{
    internal void ObserveHouseholdDenial(string region, int month, HouseholdUse use, string key, long refusedUnits, long unitCents)
    {
#if DEBUG
        if (HasIndustryCampaign && refusedUnits > 0 && unitCents > 0)
            HouseholdFor(region, month).Observe(use, key, refusedUnits, unitCents);
#endif
    }

    private HouseholdWallet CreateHouseholdWallet(string region, int month, HouseholdMonth prior)
    {
        int year = CalendarYearAt(month);
        // Country income bands already differentiate local affordability. Use the common legacy
        // calibration for their opening budget and only apply shocks from the local ledger.
        double power = Math.Max(0, RegionalHouseholdBudgetPower(region));
        var census = EmpireRegionalEconomyData.Annual(region, year);
        double[] bands = [census.LowIncome, census.MiddleIncome, census.HighIncome];
        // Monthly digital goods, device replacement savings and connectivity, in cents.
        long savings = prior?.Regions.GetValueOrDefault(region)?.HardwareSavingsClosing ?? 0;
        return HouseholdWallet.Open(bands.Select(b => checked((long)Math.Floor(Math.Max(0, b) * power * 58000))).ToArray(),
            census.Potential, savings, savings == 0 ? -1 : prior.Month);
    }

    private void OpenEcoConsumerBudget()
    {
        if (HasIndustryCampaign) HouseholdFor(RegionalMarket.Regions[0], GameMonth);
    }

    private HouseholdWallet HouseholdFor(string region, int month)
    {
        // Between closes, a new release can precede the next macro tick. Bill it once
        // in the next open accounting period, without rewriting the sealed statement.
        int period = Math.Max(Kernel.Month + 1, GameMonth);
        if (month > period || month < GameMonth - 1) throw new ArgumentOutOfRangeException(nameof(month));
        var book = Industry.HouseholdBook;
        if (book == null || book.Month < period)
        {
            var prior = book;
            Industry.HouseholdBook = book = new(period, RegionalMarket.Regions.ToDictionary(r => r,
                r => CreateHouseholdWallet(r, period, prior), StringComparer.Ordinal));
        }
        if (book.Month != period) throw new InvalidOperationException("Future household book");
        ExpandLegacyHouseholds(book);
        return book.Regions[region];
    }

    private void ExpandLegacyHouseholds(HouseholdMonth book)
    {
        if (!book.Regions.TryGetValue("EM", out var parent) || book.Regions.ContainsKey(EconomicRegionCatalog.EmergingIds[0])) return;
        int year = CalendarYearAt(book.Month);
        var oldParts = parent.Parts.ToArray();
        var remaining = oldParts.Select(p => p.BudgetCents - p.GrossCents + p.ImmediateRefundCents).ToArray();
        // The old game settlement can still carry an authorization in the current period.
        // Keep its allowance in the old wallet until that period seals.
        remaining[(int)HouseholdUse.Games] = 0;
        var parts = remaining.Select(n => EmpireRegionalEconomyData.SplitMarketUnits(n, year)).ToArray();
        var income = (long[])parent.IncomeCents.Clone();
        long assigned = remaining.Sum();
        var bands = new long[income.Length];
        for (int i = 0; i < bands.Length; i++) {
            bands[i] = Math.Min(assigned, income[i]);
            income[i] -= bands[i];
            assigned -= bands[i];
        }
        var allocated = bands.Select(n => EmpireRegionalEconomyData.SplitMarketUnits(n, year)).ToArray();
        Array.Copy(income, parent.IncomeCents, income.Length);
        foreach (var part in oldParts) parent.Parts[(int)part.Use] = part with { BudgetCents = part.BudgetCents - remaining[(int)part.Use] };
        for (int i = 0; i < EconomicRegionCatalog.EmergingIds.Count; i++) {
            int index = i;
            string id = EconomicRegionCatalog.EmergingIds[i];
            var wallet = HouseholdWallet.Open(allocated.Select(b => b[index]).ToArray(), 0);
            // Per-use balances are configured once per month, and are restored exactly after migration.
            for (int j = 0; j < wallet.Parts.Length; j++) wallet.Parts[j] = wallet.Parts[j] with { BudgetCents = parts[j][i] };
            long expected = wallet.Parts.Sum(p => p.BudgetCents);
            long difference = expected - wallet.IncomeCents.Sum();
            // At most a few cents of integer remainder move between child income bands. The
            // partition below corrects them explicitly to satisfy each wallet's accounting equation.
            if (difference > 0) wallet.IncomeCents[^1] += difference;
            else for (int j = wallet.IncomeCents.Length - 1; difference < 0 && j >= 0; j--) {
                long reduction = Math.Min(-difference, wallet.IncomeCents[j]);
                wallet.IncomeCents[j] -= reduction;
                difference += reduction;
            }
            book.Regions.Add(id, wallet);
        }
    }

    internal long HouseholdAvailableCents(string region, int month, HouseholdUse use) =>
        HasIndustryCampaign ? HouseholdFor(region, month).Available(use) : long.MaxValue;

    internal long HouseholdHardwareSavingsAvailable(string region, int month) =>
        HasIndustryCampaign ? HouseholdFor(region, month).HardwareSavingsAvailable : 0;

    internal void ChargeHousehold(string region, int month, HouseholdUse use, string key, long grossCents,
        long immediateRefundCents = 0, Platform? platform = null, long hardwareSavingsCents = 0)
    {
        if (HasIndustryCampaign && (grossCents != 0 || immediateRefundCents != 0 || hardwareSavingsCents != 0))
            HouseholdFor(region, month).Post(use, key, new(grossCents, immediateRefundCents, 0, platform, hardwareSavingsCents));
    }

    internal void RefundHousehold(string region, int month, HouseholdUse use, string key, long cents)
    {
        if (!HasIndustryCampaign || cents == 0) return;
        if (region == "EM") {
            int period = Math.Max(Kernel.Month + 1, GameMonth);
            if (Industry.HouseholdBook?.Month != period || !Industry.HouseholdBook.Regions.ContainsKey("EM"))
                region = EconomicRegionCatalog.EmergingFallbackId;
        }
        HouseholdFor(region, month).Post(use, key, new(0, 0, cents, null));
    }
}
