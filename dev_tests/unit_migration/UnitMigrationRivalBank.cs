#if DEBUG
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;

public partial class UnitMigrationProbe
{
    private static void VerifyRivalBankSaves(GameManager game)
    {
        const string original = "user://rival-bank-original.json", target = "user://rival-bank-validated.json";
        int month = game.GameMonth;
        Check(game.QaUnitMigrationSave(original), "save the committed career before rival bank fixtures");
        byte[] originalBytes = File.ReadAllBytes(StudioSaveLibrary.FullPath(original));
        JsonObject legacy;
        using (var saved = SaveFileIO.Read(original)) legacy = JsonObject.Create(saved.RootElement.Clone());
        var campaign = legacy["industryCampaign"];
        var workouts = campaign["Liquidation"]["Companies"].AsObject();
        int companyId = game.QaUnitMigrationRivalBorrower();
        Check(companyId > 0, "bank opening must provide a borrower before running save fixtures");
        string companyKey = companyId.ToString(CultureInfo.InvariantCulture);
        var legacyWorkout = workouts[companyKey]?.AsObject() ?? JsonSerializer.SerializeToNode(new CompetitorWorkout()).AsObject();
        var loan = new LoanSystem { Principal = 100, RemainingMonths = 2, MonthlyPayment = 50 };
        legacyWorkout["BankPrincipal"] = loan.ExactPrincipal;
        legacyWorkout["LastBankBill"] = month;
        legacyWorkout["InstalmentContract"] = JsonSerializer.SerializeToNode(loan.Serialize());
        legacyWorkout.Remove("BankContractGeneration");
        Contract(legacyWorkout)["installments"] = JsonSerializer.SerializeToNode(new[] { new LoanSystem.Installment(50m, 0m) });
        if (legacyWorkout.Parent == null) workouts[companyKey] = legacyWorkout;

        // The loan exists only in save-validation fixtures and has no regional draw voucher.
        const string legacyPath = "user://rival-bank-legacy-no-due.json";
        byte[] legacyBytes = PutFixture(legacyPath, legacy);
        Check(SaveFileIO.Inspect(legacyPath, out _, out _), "preview a legacy rival loan without a queue entry");
        Check(game.QaUnitMigrationLoad(legacyPath) && game.QaUnitMigrationLegacyRivalLoan(companyId),
            "load a legacy rival loan without assigning a generation or scheduling a due");
        Check(game.QaUnitMigrationSave(target), "officially save the legacy rival loan without a due");
        SameBytes(legacyPath, legacyBytes, "legacy AI source remains unchanged");
        Check(game.QaUnitMigrationLoad(original), "restore the original career before testing rejections");
        string kernel = game.QaUnitMigrationKernelDigest(), world = game.IndustryWorldHash();
        var regional = game.QaUnitMigrationRegionalBooks();

        var matched = legacy.DeepClone().AsObject();
        var matchedWorkout = Workout(matched, companyKey);
        matchedWorkout["BankContractGeneration"] = 1;
        var contract = Contract(matchedWorkout);
        contract["bankIdentity"] = JsonSerializer.SerializeToNode(new LoanSystem.BankScheduleIdentity(1, 1));
        contract["installments"][0]["BankSequence"] = 1;
        contract["installments"][0]["BankDueMonth"] = month;
        string dueId = FormattableString.Invariant($"rival-bank/{companyId}/1/{month + 1}");
        var due = new DmFirmHardDue(dueId, new(companyId, "SIM"), new(month + 1, (int)MonthClosePhase.RivalSettlement + 1),
            1, 5000m, "scheduled-rival-bank-installment");
        Pending(matched)[dueId] = JsonSerializer.SerializeToNode(due);
        SaveFileIO.WriteAtomic(target, matched.ToJsonString());
        Check(SaveFileIO.Inspect(target, out _, out _), "preview the matching rival loan and instruction");
        byte[] targetBytes = File.ReadAllBytes(StudioSaveLibrary.FullPath(target));

        var future = matched.DeepClone().AsObject();
        Contract(Workout(future, companyKey))["installments"][0]["BankDueMonth"] = month + 1;
        Reject("rival-bank-future-billed", future, "Bank installment was billed after the save month");
        var mismatch = matched.DeepClone().AsObject();
        Workout(mismatch, companyKey)["BankContractGeneration"] = 2;
        Reject("rival-bank-generation-mismatch", mismatch, "Rival bank instruction disagrees with the saved contract");
        SameBytes(original, originalBytes, "independent bank original bytes remain unchanged");
        GD.Print("UNIT_MIGRATION RIVAL_BANK PASS legacy-no-due future-billed generation-mismatch save preview load unchanged");

        void Reject(string label, JsonObject fixture, string expectedError)
        {
            bool saveRejected = false;
            try { SaveFileIO.WriteAtomic(target, fixture.ToJsonString()); }
            catch (JsonException error) when (error.Message.Contains(expectedError, StringComparison.Ordinal)) { saveRejected = true; }
            string path = $"user://{label}.json";
            byte[] bytes = PutFixture(path, fixture);
            bool previewAccepted = SaveFileIO.Inspect(path, out _, out _);
            bool loadAccepted = game.QaUnitMigrationLoad(path);
            Check(saveRejected && !previewAccepted && !loadAccepted, $"{label} rejects write, preview and live load");
            SameBytes(target, targetBytes, $"{label} rejected write preserves the valid target");
            SameBytes(path, bytes, $"{label} rejected preview and load preserve the source");
            Check(game.GameMonth == month && game.QaUnitMigrationKernelDigest() == kernel && game.IndustryWorldHash() == world &&
                game.QaUnitMigrationRegionalBooks() == regional, $"{label} leaves the committed career unchanged");
        }
    }

    private static JsonObject Pending(JsonObject root) => Market(root)["Enterprise"]["Risk"]["Pending"].AsObject();
    private static JsonObject Workout(JsonObject root, string id) => root["industryCampaign"]["Liquidation"]["Companies"][id].AsObject();
    private static JsonObject Contract(JsonObject workout) => workout["InstalmentContract"].AsObject();
}

public partial class GameManager
{
    internal void QaUnitMigrationRegisterBankOpening() => RegisterOpeningMarketRivals();

    internal int QaUnitMigrationRivalBorrower()
    {
        var registered = Population.Active.Where(company => company.Id > 0 && company.Tier == CompetitorTier.Full && company.ParentId < 0 &&
            CourtFirm(company.Id) is { Parent.Length: 0 }).OrderBy(company => company.Id).ToArray();
        if (registered.Length == 0) throw new InvalidOperationException("bank opening has no registered independent full rival");
        var eligible = registered.Where(company => CanFinanceCompany(company.Id, out _) &&
            Industry.CompanyFinance.GetValueOrDefault(company.Id) is not { CanRaiseCapital: false }).ToArray();
        if (eligible.Length == 0) throw new InvalidOperationException($"bank opening has {registered.Length} registered rivals but none is finance-eligible");
        foreach (var company in eligible)
        {
            var account = Court.Companies.GetValueOrDefault(company.Id);
            if ((account is null or { BankCalled: false, Stage: CompetitorCourtStage.Monitoring or CompetitorCourtStage.Recovered }) &&
                RivalBankSlotAvailable(account, GameMonth) && !QaUnitMigrationHasRivalBankDue(company.Id))
            {
                GD.Print($"UNIT_MIGRATION BANK_BORROWER id={company.Id} registered={registered.Length} eligible={eligible.Length}");
                return company.Id;
            }
        }
        throw new InvalidOperationException($"bank opening has {eligible.Length} finance-eligible rivals but none has a free bank slot and no bank instruction");
    }

    private bool QaUnitMigrationHasRivalBankDue(int id) => DynamicMarket.Enterprise.Risk.Pending.Values.Any(row =>
        row.Account.CompanyId == id && (row.Source == DmRivalBankSource || row.Id.StartsWith("rival-bank/", StringComparison.Ordinal)));

    internal bool QaUnitMigrationLegacyRivalLoan(int id) =>
        Court.Companies.TryGetValue(id, out var workout) && workout.BankContractGeneration == 0 &&
        workout.TermLoan is { BankIdentity: null } loan && loan.Installments.SequenceEqual(new[] { new LoanSystem.Installment(50m, 0m) }) &&
        !QaUnitMigrationHasRivalBankDue(id);
}
#endif
