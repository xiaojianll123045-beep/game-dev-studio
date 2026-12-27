#if DM_SAVINGS_PROBE
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text;

internal static class SavingsProbe
{
    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException) { return; }
        throw new InvalidOperationException("Expected household payment rejection");
    }

    private static void Main(string[] args)
    {
        var manager = new GameManager();
        var parent = new DmCohortLayer { Id = "family", Count = 10, WalletMinor = 100, LockedMinor = 10, HardwareSavingRoomMinor = 120 };
        var group = new DmCohortGroup { Id = "g", EconomyId = "USA", ClassId = "0", Layers = [parent] };
        var (saving, other) = DmCohortService.Split(parent, 4, 7, 1, "test", 0, "choose-save");
        group.Layers = [saving, other];
        var wallet = HouseholdWallet.Open([4000, 0, 0], 10);
        wallet.Post(HouseholdUse.Hardware, "old-channel", new(1800, 0, 0, null));
        wallet.Post(HouseholdUse.Hardware, "delayed-refund", new(0, 0, 70, null));
        wallet.Post(HouseholdUse.Hardware, "delayed-refund", new(0, 0, 70, null));
        manager.RecordDmHardwareSavingsIntent(group, saving, saving.Count, "model", 0);
        Require(wallet.Available(HouseholdUse.Hardware) == 200, "Intent must leave legacy checkout capacity intact until close");
        Require(GameManager.ApplyDmHardwareSavings(wallet, group, other, 1) == 0, "No savings without an intent");
        Require(GameManager.ApplyDmHardwareSavings(wallet, group, saving, 1) == 50, "Deposit must respect the remaining regional allowance");
        Require(wallet.HardwareSavingsDeposits[saving.Id].SourceKind == HouseholdSavingsSourceKind.Country, "Write canonical country provenance");
        Require(wallet.HardwareSavingsAvailable == 0 && wallet.HardwareSavingsClosing == 200 && saving.AvailableMinor == 40 && saving.LockedMinor == 10,
            "Deposit preserves locks, excludes delayed refunds and unlocks next month");
        Require(GameManager.ApplyDmHardwareSavings(wallet, group, saving, 1) == 0 && wallet.HardwareSavingsDeposits.Count == 1, "Seal replay");

        string savedWallet = JsonSerializer.Serialize(wallet);
        wallet = JsonSerializer.Deserialize<HouseholdWallet>(savedWallet);
        group = JsonSerializer.Deserialize<DmCohortGroup>(JsonSerializer.Serialize(group));
        var state = new DmCohortState { LastOpenedMonth = 1, Groups = [group] };
        DmCohortService.OpenMonth(state, 2, (_, _) => new(80, 180, 45, 0));
        DmCohortService.OpenMonth(state, 2, (_, _) => throw new Exception("Reopened month"));
        saving = group.Layers.Single(layer => layer.HardwareSavingsMinor > 0);
        other = group.Layers.Single(layer => layer.HardwareSavingsMinor == 0);
        var next = HouseholdWallet.Open([4000, 0, 0], 10, wallet.HardwareSavingsClosing, 1);
        Require(next.HardwareSavingsAvailable == saving.Count * saving.HardwareSavingsMinor && other.AvailableMinor == 80, "Save and load preserve owned savings only");
        Reject(() => next.Post(HouseholdUse.Software, "illegal", new(50, 0, 0, null, 50)));
        Require(DmCohortService.CheckAction(saving, new(130, 0), 2) == DmCohortEligibility.No, "Other purchases cannot see hardware savings");
        var purchase = new DmCohortAction(130, 0, UseHardwareSavings: true);
        Require(DmCohortService.CheckAction(other, purchase, 2) == DmCohortEligibility.No, "Another household cannot spend the reserve");
        var sale = DmCohortService.PlanFulfilment(saving, 3, 2, purchase, 7, 2, "test", 0, "sale");
        next.Post(HouseholdUse.Hardware, "sale", new(sale.TotalPaidMinor, 0, 0, null, 100));
        next.Post(HouseholdUse.Hardware, "sale", new(sale.TotalPaidMinor, 0, 0, null, 100));
        Require(sale.Units == 2 && sale.Blocked.Count == 1 && sale.Unselected.Count == 1, "Only shipped households pay");
        Require(sale.Delivered.AvailableMinor == 0 && sale.Delivered.HardwareSavingsMinor == 0 &&
            sale.Blocked.HardwareSavingsMinor == 50 && sale.Unselected.HardwareSavingsMinor == 50 && next.HardwareSavingsClosing == 100,
            "Partial shipment and checkout replay preserve balances");
        using var stripped = JsonDocument.Parse(savedWallet);
        var legacyFields = stripped.RootElement.EnumerateObject().Where(p => !p.Name.StartsWith("HardwareSavings", StringComparison.Ordinal))
            .ToDictionary(p => p.Name, p => p.Value);
        var legacy = JsonSerializer.Deserialize<HouseholdWallet>(JsonSerializer.Serialize(legacyFields));
        Require(legacy.HardwareSavingsSourceMonth == -1 && legacy.HardwareSavingsClosing == 0 && legacy.HardwareSavingsDeposits.Count == 0, "Legacy defaults");
        VerifySources();
        VerifyJointCash();
        LegacyRefundProbe.Verify();
        PotentialPurchaseProbe.Verify();
        SavingsDecisionEquivalence.Run();
        if (args.Length == 1) VerifyM36(args[0]);
        Console.WriteLine("dm_savings PASS");
    }

    private static void VerifyJointCash()
    {
        var left = new DmCohortLayer { Id = "left", Count = 1, WalletMinor = 100, CashByUse = new(40, 60, 0, 0) };
        var right = new DmCohortLayer { Id = "right", Count = 1, HardwareSavingsMinor = 60 };
        var group = new DmCohortGroup { Id = "joint", EconomyId = "USA", ClassId = "0", Layers = [left, right] };
        var state = new DmCohortState { Groups = [group] };
        var order = new DmCohortAction(100, 0, UseHardwareSavings: true);
        DmCohortService.PackSavings(state);
        state = JsonSerializer.Deserialize<DmCohortState>(JsonSerializer.Serialize(state));
        DmCohortService.MaterializeSavings(state);
        group = state.Groups.Single();
        left = group.Layers.Single(l => l.Id == "left");
        right = group.Layers.Single(l => l.Id == "right");
        Require(!DmCohortService.TryQuoteActionPayment(left, order, out _) &&
            !DmCohortService.TryQuoteActionPayment(right, order, out _), "Packed cells cannot pool different households or purposes");
        Require(!DmCohortService.TryQuoteActionPayment(left, new(60, 0, CashUse: DmUnitCashUse.Software), out _),
            "Ordinary cash from another purpose cannot buy software");
        left.HardwareSavingsPendingMinor = 65;
        left.HardwareSavingsDeferredRefundMinor = 7;
        DmCohortService.PackSavings(state);
        state = JsonSerializer.Deserialize<DmCohortState>(JsonSerializer.Serialize(state));
        group = state.Groups.Single();
        DmCohortService.OpenMonth(state, 1, (_, _) => new(0, 180, 45));
        left = group.Layers.Single(l => l.Id == "left");
        Require(left.HardwareSavingsMinor == 65 && left.HardwareSavingsPendingMinor == 7 && left.HardwareSavingsDeferredRefundMinor == 0,
            "First reopen promotes savings without early deferred refund");
        Require(DmCohortService.TryQuoteActionPayment(left, order, out var payment) && payment == new DmUnitCashPayment(35, 65),
            "Only the same household combines 35 ordinary and 65 saved cents");
        var fulfilled = DmCohortService.PlanFulfilment(left, 1, 1, order, 7, 1, "cash", 0, "sale");
        Require(fulfilled.Units == 1 && fulfilled.TotalPaidMinor == 100 && fulfilled.Delivered.WalletMinor == 65 &&
            fulfilled.Delivered.CashByUse.Value.Hardware == 25 && fulfilled.Delivered.HardwareSavingsMinor == 0, "Exact checkout debits both sources");
        var first = DmUnitCash.Refund(payment, 0, 58);
        var crossing = DmUnitCash.Refund(payment, 58, 15);
        var final = DmUnitCash.Refund(payment, 73, 27);
        Require(first == new DmUnitCashPayment(0, 58) && crossing == new DmUnitCashPayment(8, 7) &&
            final == new DmUnitCashPayment(27, 0), "Partial refunds restore exactly the original 35/65 funding split");
        Reject(() => DmUnitCash.Refund(payment, 100, 1));
        DmCohortService.OpenMonth(state, 2, (_, _) => new(0, 180, 45));
        left = group.Layers.Single(l => l.Id == "left");
        Require(left.HardwareSavingsMinor == 72 && left.HardwareSavingsPendingMinor == 0 &&
            group.Layers.Sum(l => l.HardwareSavingsMinor * l.Count) == 132, "Cross-month integer-cent conservation after reload");
        Console.WriteLine("PASS joint cash, packed identity, promotion and partial refunds");
    }

    private static void ExpectInvalidDeposit(string region, string key, HouseholdSavingsDeposit receipt)
    {
        try { HouseholdSavingsDeposit.Validate(region, key, receipt); }
        catch (JsonException) { return; }
        throw new InvalidOperationException("Wrong household savings provenance or amount was accepted");
    }

    private static void VerifySources()
    {
        var country = new HouseholdSavingsDeposit("MAF", "0", "row", "target", 3, 737, HouseholdSavingsSourceKind.Country);
        var old = country with { SourceKind = HouseholdSavingsSourceKind.Unspecified };
        var regional = country with { SourceKind = HouseholdSavingsSourceKind.OperatingRegion };
        Require(HouseholdSavingsDeposit.Validate("CAR", "row", country) == 2211 &&
            HouseholdSavingsDeposit.Validate("CAR", "row", old) == 2211, "Saint Martin in CAR");
        Require(HouseholdSavingsDeposit.Validate("MAF", "row", regional) == 2211 &&
            HouseholdSavingsDeposit.Validate("MAF", "row", old, verifiedLegacyRegion: true) == 2211, "Operating region MAF");
        Require(HouseholdSavingsDeposit.Validate("SAF", "row", country with { EconomyId = "NAM" }) == 2211 &&
            HouseholdSavingsDeposit.Validate("SAF", "row", old with { EconomyId = "NAM" }) == 2211, "Namibia in SAF");
        Require(HouseholdSavingsDeposit.Validate("NA", "row", regional with { EconomyId = "NA" }) == 2211 &&
            HouseholdSavingsDeposit.Validate("NA", "row", old with { EconomyId = "NA" }) == 2211, "North America in NA");
        ExpectInvalidDeposit("MAF", "row", country);
        ExpectInvalidDeposit("MAF", "row", old);
        ExpectInvalidDeposit("CAR", "row", regional);
        ExpectInvalidDeposit("NA", "row", country with { EconomyId = "NAM" });
        ExpectInvalidDeposit("SAF", "row", regional with { EconomyId = "NA" });
        ExpectInvalidDeposit("NA", "row", country with { EconomyId = "NA" });
        ExpectInvalidDeposit("CAR", "wrong-key", country);
        ExpectInvalidDeposit("CAR", "row", country with { UnitCents = 0 });
        var wallet = HouseholdWallet.Open([8000, 0, 0], 0);
        Require(wallet.DepositHardwareSavings(country) == 737 && wallet.DepositHardwareSavings(country) == 0, "Duplicate receipt is idempotent");
        Reject(() => wallet.DepositHardwareSavings(regional));
    }

    private static void VerifyM36(string path)
    {
        // The retained snapshot is over 1 GB. Read only the prefix containing the household book.
        using var snapshot = File.OpenRead(path);
        var bytes = new byte[(int)Math.Min(snapshot.Length, 32 * 1024 * 1024)];
        snapshot.ReadExactly(bytes);
        int label = bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes("\"HouseholdBook\""));
        Require(label >= 0, "HouseholdBook must occur in the bounded snapshot prefix");
        int start = label + bytes.AsSpan(label).IndexOf((byte)'{');
        var reader = new Utf8JsonReader(bytes.AsSpan(start));
        using var book = JsonDocument.ParseValue(ref reader);
        Require(book.RootElement.GetProperty("Month").GetInt32() == 36, "Expected the retained M36 snapshot");
        long verified = 0, conflictMinor = 0, conflicts = 0;
        foreach (var region in book.RootElement.GetProperty("Regions").EnumerateObject())
        {
            long sum = 0;
            foreach (var row in region.Value.GetProperty("HardwareSavingsDeposits").EnumerateObject())
            {
                var deposit = row.Value.Deserialize<HouseholdSavingsDeposit>();
                long amount = HouseholdSavingsDeposit.Validate(region.Name, row.Name, deposit);
                sum = checked(sum + amount);
                verified++;
                if (region.Name == "CAR" && deposit.EconomyId == "MAF")
                {
                    conflictMinor = checked(conflictMinor + amount);
                    conflicts++;
                }
            }
            Require(sum == region.Value.GetProperty("HardwareSavingsDepositedCents").GetInt64(), "Archived region deposit total " + region.Name);
        }
        Require(verified == 73123 && conflicts == 3 && conflictMinor == 5937, "Retained M36 totals and conflict principal must match");
        Console.WriteLine($"M36 PASS deposits={verified} CAR/MAF={conflicts} minor={conflictMinor}");
    }
}

#endif
