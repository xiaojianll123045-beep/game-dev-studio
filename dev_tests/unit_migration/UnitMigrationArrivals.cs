#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

public partial class UnitMigrationProbe
{
    private static void VerifyArrivalArchive(GameManager game)
    {
        for (int i = 0; i < 2; i++) Check(game.StepIndustryMonth(), "advance to a closed genre month");
        int month = game.GameMonth;
        Check(month == 2 && game.DynamicMarket.Genre.ClosedMonth == month, "genre fixture is at closed M2");
        var earlier = Enumerable.Range(0, DmGenreArrivalArchive.RowsPerPage + 1).Reverse().Select(Row).ToArray();
        DmGenrePropagation[] later = [Row(earlier.Length)];
        var legacyBuckets = new JsonObject { ["1"] = JsonSerializer.SerializeToNode(earlier), ["2"] = JsonSerializer.SerializeToNode(later) };
        var baselineArchive = new DmGenreArrivalArchive();
        baselineArchive.Add(1, earlier);
        baselineArchive.Add(2, later);
        game.DynamicMarket.Genre.Arrivals = baselineArchive;
        const string seed = "user://arrivals-seed.json", legacy = "user://arrivals-legacy.json", paged = "user://arrivals-paged.json";
        Check(game.QaUnitMigrationSave(seed), "save closed genre fixture through production");
        string seedKernel = game.QaUnitMigrationKernelDigest(), seedWorld = game.IndustryWorldHash();
        var seedBooks = game.QaUnitMigrationRegionalBooks();
        Check(game.StepIndustryMonth(), "close M3 directly from M2 with the original economy and loan");
        VerifyWatermarks(month + 1);
        string directKernel = game.QaUnitMigrationKernelDigest(), directWorld = game.IndustryWorldHash();
        var directBooks = game.QaUnitMigrationRegionalBooks();
        Check(game.QaUnitMigrationLoad(seed), "reopen the original M2 career for the readback control");
        Check(game.QaUnitMigrationKernelDigest() == seedKernel && game.IndustryWorldHash() == seedWorld,
            "unmodified M2 readback preserves the closed economy and both hashes");
        Check(SaveFileIO.Inspect(seed, out _, out _) && game.QaUnitMigrationKernelDigest() == seedKernel && game.IndustryWorldHash() == seedWorld,
            "preview does not alter the live M2 career");
        Check(game.QaUnitMigrationRegionalBooks() == seedBooks, "M2 reopen and preview preserve regional stocks and vouchers");
        Check(game.StepIndustryMonth(), "close M3 after reloading the unmodified M2 career");
        VerifyWatermarks(month + 1);
        Check(game.QaUnitMigrationKernelDigest() == directKernel && game.IndustryWorldHash() == directWorld,
            "unmodified M3 close agrees with the uninterrupted control");
        Check(game.QaUnitMigrationRegionalBooks() == directBooks, "M3 reopen control matches uninterrupted regional stocks and vouchers");
        using (var seedDoc = SaveFileIO.Read(seed))
        {
            var tree = JsonObject.Create(seedDoc.RootElement);
            Genre(tree)["Arrivals"] = legacyBuckets.DeepClone();
            // The synthetic old bill is only for M2 validation. It has no regional draw.
            var loan = tree["loan"].AsObject();
            loan.Remove("bankIdentity");
            loan["principal"] = 100m;
            loan["months"] = 2;
            loan["payment"] = 50m;
            loan["installments"] = JsonSerializer.SerializeToNode(new[] { new LoanSystem.Installment(50m, 0m) });
            _ = PutFixture(legacy, tree);
        }
        Check(game.QaUnitMigrationLoad(legacy), "load legacy arrival buckets through production");
        Check(game.Loan.BankIdentity == null && game.Loan.Installments.Single() == new LoanSystem.Installment(50m, 0m),
            "the old undated installment loads without a bank identity");
        VerifyRows();
        string kernel = game.QaUnitMigrationKernelDigest(), world = game.IndustryWorldHash();
        Check(game.QaUnitMigrationSave(paged), "save paged arrival buckets through production");
        JsonObject packed;
        using (var saved = SaveFileIO.Read(paged)) packed = JsonObject.Create(saved.RootElement.Clone());
        var months = Genre(packed)["Arrivals"]["Months"];
        Check(months["1"].AsArray().Count == 2 && months["2"].AsArray().Count == 1, "the first month splits across two pages");
        var legacyProjection = packed.DeepClone().AsObject();
        Genre(legacyProjection)["Arrivals"] = legacyBuckets.DeepClone();
        Check(IndustryReplayWorld.Hash(packed.ToJsonString()) == IndustryReplayWorld.Hash(legacyProjection.ToJsonString()),
            "paged world hash matches the original arrival representation");
        Check(game.QaUnitMigrationLoad(paged) && game.QaUnitMigrationKernelDigest() == kernel && game.IndustryWorldHash() == world,
            "paged production reload preserves both hashes");
        VerifyRows();

        var dated = packed.DeepClone().AsObject();
        dated["loan"]["bankIdentity"] = JsonSerializer.SerializeToNode(new LoanSystem.BankScheduleIdentity(1, 1));
        dated["loan"]["installments"][0]["BankSequence"] = 1;
        dated["loan"]["installments"][0]["BankDueMonth"] = month;
        const string datedPath = "user://arrivals-dated-bank.json";
        _ = PutFixture(datedPath, dated);
        Check(SaveFileIO.Inspect(datedPath, out _, out _) && game.QaUnitMigrationLoad(datedPath) &&
            game.Loan.Installments.Single().BankDueMonth == month, "accept a bill dated to the saved month");
        Check(game.QaUnitMigrationLoad(paged) && game.IndustryWorldHash() == world, "restore the legacy installment for rollback");
        dated["loan"]["installments"][0]["BankDueMonth"] = month + 1;
        Reject("future-bank-bill", dated);

        var future = packed.DeepClone().AsObject();
        var futureArchive = new DmGenreArrivalArchive();
        futureArchive.Add(month + 1, later);
        var futurePage = JsonSerializer.SerializeToNode(futureArchive)["Months"]["3"];
        Genre(future)["Arrivals"]["Months"]["3"] = futurePage.DeepClone();
        Reject("future-paged-arrival", future);
        var beyondGenreClose = packed.DeepClone().AsObject();
        Genre(beyondGenreClose)["Arrivals"] = legacyBuckets.DeepClone();
        Genre(beyondGenreClose)["ClosedMonth"] = month - 1;
        Reject("arrival-after-genre-close", beyondGenreClose);

        months["1"][1]["Digest"] = Convert.ToBase64String(new byte[32]);
        Reject("arrivals-invalid-page", packed);

        Check(game.QaUnitMigrationLoad(seed), "restore the archive with the original balanced M2 ledger");
        Check(!game.Loan.HasActiveLoan && game.Loan.Installments.Count == 0, "rollback starts without a synthetic bank balance");
        VerifyRows();
        kernel = game.QaUnitMigrationKernelDigest();
        world = game.IndustryWorldHash();
        Check(kernel == seedKernel && world == seedWorld && game.QaUnitMigrationRegionalBooks() == seedBooks,
            "fault injection starts from the same committed M2 as both controls");
        var injected = new ArrivalRollbackFailure();
        Check(GameManager.KernelAfterFirmClosedAccountsProbe == null, "genre rollback hook starts empty");
        GameManager.KernelAfterFirmClosedAccountsProbe = closing =>
        {
            Check(ReferenceEquals(closing, game) && closing.GameMonth == month + 1, "inject into the real month transaction");
            var archive = closing.DynamicMarket.Genre.Arrivals;
            // M3 can already have a naturally applied bucket at this point.
            archive.RemoveBefore(month + 2L);
            archive.Add(month + 1, [Row(earlier.Length + 1)]);
            Check(!archive.Months.Contains(1) && archive.ReadRows(month + 1).Single().EventId == Row(earlier.Length + 1).EventId,
                "failed branch both prunes and appends archive pages");
            throw injected;
        };
        bool rolledBack = false;
        try { game.StepIndustryMonth(); }
        catch (ArrivalRollbackFailure error) when (ReferenceEquals(error, injected)) { rolledBack = true; }
        finally { GameManager.KernelAfterFirmClosedAccountsProbe = null; }
        Check(rolledBack && game.GameMonth == month && game.QaUnitMigrationKernelDigest() == kernel && game.IndustryWorldHash() == world,
            "month rollback restores both hashes and the committed month");
        VerifyWatermarks(month);
        Check(game.QaUnitMigrationRegionalBooks() == seedBooks, "rollback restores M2 regional stocks and vouchers");
        Check(!game.Loan.HasActiveLoan && game.Loan.Installments.Count == 0,
            "month rollback preserves the original bank balance");
        VerifyRows();
        Check(game.StepIndustryMonth() && game.GameMonth == month + 1, "retry the month after rollback");
        VerifyWatermarks(month + 1);
        Check(game.DynamicMarket.Genre.Arrivals.ReadRows(month + 1).All(row => row.EventId != Row(earlier.Length + 1).EventId),
            "retry excludes the failed branch page");
        string retryKernel = game.QaUnitMigrationKernelDigest(), retryWorld = game.IndustryWorldHash();
        Check(retryKernel == directKernel && retryWorld == directWorld && game.QaUnitMigrationRegionalBooks() == directBooks,
            "M3 retry matches the uninterrupted close hashes, regional stocks and vouchers");
        const string retried = "user://arrivals-retry-committed.json";
        Check(game.QaUnitMigrationSave(retried) && game.QaUnitMigrationLoad(retried), "roundtrip the committed retry");
        VerifyWatermarks(month + 1);
        Check(game.QaUnitMigrationKernelDigest() == retryKernel && game.IndustryWorldHash() == retryWorld,
            "reload preserves both committed retry hashes");
        Check(game.QaUnitMigrationRegionalBooks() == directBooks, "retry reload preserves M3 regional stocks and vouchers");
        GD.Print("UNIT_MIGRATION ARRIVALS PASS legacy paged cross-month corrupt rollback retry");
        GD.Print("UNIT_MIGRATION FUTURE_DATES PASS bank legacy paged genre-close");

        void Reject(string label, JsonObject tree)
        {
            string file = $"user://{label}.json";
            byte[] bytes = PutFixture(file, tree);
            bool previewAccepted = SaveFileIO.Inspect(file, out _, out _);
            bool loadAccepted = game.QaUnitMigrationLoad(file);
            Check(!previewAccepted && !loadAccepted, $"{label} preview and load rejected");
            Check(game.QaUnitMigrationKernelDigest() == kernel && game.IndustryWorldHash() == world, $"{label} leaves live state unchanged");
            SameBytes(file, bytes, $"{label} source remains unchanged");
        }

        void VerifyWatermarks(int committedMonth)
        {
            Check(game.GameMonth == committedMonth && game.QaUnitMigrationKernelIsCommitted(committedMonth) &&
                game.DynamicMarket.LastClosedMonth == committedMonth &&
                game.DynamicMarket.Genre.FrozenMonth == committedMonth && game.DynamicMarket.Genre.ClosedMonth == committedMonth &&
                game.DynamicMarket.Enterprise is { OpenMonth: null } enterprise && enterprise.LastCommittedMonth == committedMonth,
                "kernel, market, genre and enterprise agree on the committed month");
        }

        void VerifyRows()
        {
            var genre = game.DynamicMarket.Genre;
            Check(genre.Arrivals.Months.SequenceEqual(new[] { 1, 2 }) && genre.Arrivals.RowCount == earlier.Length + later.Length,
                "arrival archive month keys and row count");
            Check(DmGenreMarket.ReadArrivals(genre, 2).SequenceEqual(later) &&
                DmGenreMarket.ReadArrivals(genre, 1).SequenceEqual(earlier) &&
                DmGenreMarket.ReadArrivals(genre, 3).Count == 0, "out-of-order reads preserve row order and applied month");
        }

        static DmGenrePropagation Row(int id) => new($"qa/arrival/{id}", "qa/source", 0, 1,
            "USA", "qa/origin", "JPN", "qa/destination", "qa/channel", "qa/genre", null, .25, .5, .75, "qa/origin-event");
        static JsonObject Genre(JsonObject tree) => Market(tree)["Genre"].AsObject();
    }

    private sealed class ArrivalRollbackFailure : Exception { }
}

public partial class GameManager
{
    internal string QaUnitMigrationKernelDigest() => Kernel.Digest();
    internal bool QaUnitMigrationKernelIsCommitted(int month) => Kernel.Month == month && Kernel.InFlight == null && !Kernel.Interrupted;

    internal (string Stocks, string Vouchers) QaUnitMigrationRegionalBooks()
    {
        var book = Industry.Economy;
        var close = book.Published;
        return (JsonSerializer.Serialize(close.Next.Regions, EconomyJson),
            JsonSerializer.Serialize(new { close.Applied, book.Pending, book.UnobservedReceipts }, EconomyJson));
    }
}
#endif
