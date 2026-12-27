#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Text.Json;

public partial class FirmBankProductionProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            string profile = System.Environment.GetEnvironmentVariable("DM_FIRM_BANK_PROFILE");
            string directory = System.IO.Path.GetFullPath(OS.GetUserDataDir());
            if (string.IsNullOrEmpty(profile) || !directory.StartsWith(System.IO.Path.GetFullPath(profile) +
                System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Use an isolated workspace profile via DM_FIRM_BANK_PROFILE");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.TutorialCompleted = true;
            var args = OS.GetCmdlineUserArgs();
            bool rejectedLoan = args.Contains("m0-loan", StringComparer.Ordinal);
            bool signedLoan = args.Contains("m0-signed-loan", StringComparer.Ordinal);
            if (rejectedLoan && signedLoan) throw new InvalidOperationException("Choose one opening loan scenario");
            bool openingLoan = rejectedLoan || signedLoan;
            GD.Seed(198001);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(198001);
            if (openingLoan)
            {
                GlobalSettings.MultiplayerCareerSaves = false;
                string region = EconomicRegionCatalog.ForEconomy("USA");
                game.SetCareerOpening(1980, region, WorldOpening.For(1980).Area(region).StandardCash, "USA");
            }
            game.Founder.HasCreated = true;
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 300 && (game.Engines.Count == 0 || openingLoan && game.AnnualHistory == null); i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print($"FIRM BANK PRODUCTION START mvid={typeof(GameManager).Assembly.ManifestModule.ModuleVersionId} user={directory}");
            if (openingLoan)
            {
                game.SetStudioClockPaused(true);
                game.SetProcess(false);
                game.CloseAll();
                if (rejectedLoan) game.CheckFirmBankOpeningRejection();
                else game.CheckFirmBankOpeningSignedLoan();
            }
            else game.CheckFirmBankProduction();
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    private static void CheckOpeningBank(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
    }

    private void CheckEmptyFirmBankOpening()
    {
        CheckOpeningBank(HasIndustryCampaign && HasStudioClock && AnnualHistory != null && GameMonth == 0 && Kernel.Month == 0 &&
            DynamicMarket.Version == DmCoreState.CurrentVersion && DynamicMarket.Enterprise is { OpenMonth: null } &&
            DynamicMarket.Enterprise.Risk.Pending.Count == 0 && DynamicMarket.Enterprise.Risk.Receipts.Count == 0 &&
            !Loan.HasActiveLoan && Loan.BankIdentity == null && Loan.NextBankSequence == 1 && Loan.Installments.Count == 0,
            "M0 career has an empty v3 enterprise and has never signed a loan");
    }

    internal void CheckFirmBankOpeningRejection()
    {
        CheckEmptyFirmBankOpening();
        CheckOpeningBank(ModAPI.IsFeatureEnabled(ModAPI.Features.LoanSystem), "M0 bank feature enabled");
        var opening = OpeningBankState();
        CheckRejection("initial M0 application");
        CheckRejection("repeated M0 application");

        const string checkpoint = "user://firm-bank-rejected-m0.json";
        var openingRisk = DynamicMarket.Enterprise.Risk;
        CheckOpeningBank(SaveGame(checkpoint) && LoadGame(checkpoint, careerBoot: false), "formal rejected M0 save and load");
        CheckOpeningBank(!ReferenceEquals(openingRisk, DynamicMarket.Enterprise.Risk) && OpeningBankState() == opening,
            "reloading M0 preserves the rejected application state");
        CheckRejection("M0 application after formal load");
        GD.Print("FIRM BANK OPENING M0 REJECTION PASS next=player-bank/1/1");

        void CheckRejection(string attempt)
        {
            const float draw = 120f;
            bool reviewed = false;
            CheckOpeningBank(!FundStudioLoan(draw, draw, underwrite: _ => { reviewed = true; return (draw, .12); }) && reviewed,
                attempt + " is rejected by formal underwriting");
            CheckEmptyFirmBankOpening();
            CheckOpeningBank(OpeningBankState() == opening, attempt + " leaves wallet, vouchers, financing and bank identity unchanged");
        }

        (float Money, decimal Available, string Cashbook, string LoanState, double FinancingIn, double? PriorInterest) OpeningBankState() =>
            (_res.Money, _res.AvailableForBank(decimal.MaxValue), JsonSerializer.Serialize(_res.Cashbook),
             JsonSerializer.Serialize(Loan.Serialize()), Kernel.Finance.Pending.FinancingIn, Kernel.Finance.PriorInterestDue);
    }

    internal void CheckFirmBankOpeningSignedLoan()
    {
        CheckEmptyFirmBankOpening();
        const float draw = 120f;
        var openingCash = _res.Money;
        // Start from a signed contract to exercise settlement independently of career underwriting.
        CheckOpeningBank(Loan.TakeLoan(draw, draw, .01f, underwrite: _ => (draw, .12), levelPayments: true), "sign known fixture terms");
        Kernel.Finance.PriorInterestDue ??= 0;
        _res.EarnMoney(draw, "loan");
        PostPlayerPrincipal("loan", WorldEconomy.Credit.Book(drawn: Loan.ExactPrincipal));
        ScheduleDmPlayerBankDue();
        CheckOpeningBank(_res.Money == openingCash + draw && Loan.ExactPrincipal == (decimal)draw, "fixture books matching principal and cash");
        var identity = Loan.BankIdentity;
        const string id = "player-bank/1/1";
        var first = Loan.PreviewNextBankBill();
        var openingRisk = DynamicMarket.Enterprise.Risk;
        CheckOpeningBank(identity is { Contract: 1, LastBilled: 0 } && first is { Total: > 0 } &&
            openingRisk.Pending.Count == 1 && openingRisk.Pending.TryGetValue(id, out var due) &&
            due.Source == DmBankSource && due.Account == DmFirmPlayerAccount && due.At == new DmFirmRiskPoint(1, DmBankPhase) &&
            due.Amount == first.Total * 100m && Loan.Installments.Count == 0 && !openingRisk.Receipts.ContainsKey(id),
            "signed fixture registers the first unbilled M1 instruction");
        var instruction = openingRisk.Pending[id];
        var fundedCash = _res.AvailableForBank(decimal.MaxValue);

        const string checkpoint = "user://firm-bank-signed-m0.json";
        CheckOpeningBank(SaveGame(checkpoint) && LoadGame(checkpoint, careerBoot: false), "formal signed M0 save and load");
        var loadedRisk = DynamicMarket.Enterprise.Risk;
        CheckOpeningBank(GameMonth == 0 && Kernel.Month == 0 && Loan.BankIdentity == identity && Loan.Installments.Count == 0 &&
            Loan.ExactPrincipal == (decimal)draw && Loan.PreviewNextBankBill() == first &&
            _res.AvailableForBank(decimal.MaxValue) == fundedCash &&
            !ReferenceEquals(loadedRisk, openingRisk) && loadedRisk.Pending.Count == 1 &&
            loadedRisk.Pending.TryGetValue(id, out var loadedDue) && loadedDue == instruction && !loadedRisk.Receipts.ContainsKey(id),
            "formal reload preserves the unique unbilled M1 instruction");

        int before = _res.Cashbook.Count(row => row.Category == "loan_payment");
        CheckOpeningBank(StepIndustryMonth() && GameMonth == 1 && Kernel.Month == 1, "formal M1 close commits");
        var closedRisk = DynamicMarket.Enterprise.Risk;
        CheckOpeningBank(closedRisk.Receipts.TryGetValue(id, out var receipt), "M1 records the first bank receipt");
        var payments = _res.Cashbook.Where(row => row.Category == "loan_payment").Skip(before).ToArray();
        const string nextId = "player-bank/1/2";
        CheckOpeningBank(closedRisk.Pending.TryGetValue(nextId, out var next) && next.At == new DmFirmRiskPoint(2, DmBankPhase),
            "M1 schedules the second installment for M2");
        CheckOpeningBank(!closedRisk.Pending.ContainsKey(id) && receipt.Due.Id == id && receipt.Due.At == instruction.At &&
            receipt.SettledAt == instruction.At && receipt.Unpaid == 0 && Loan.FirstDueExact == 0 &&
            Loan.BankIdentity == (identity with { LastBilled = 1 }) && payments.Length == 1 &&
            payments[0].BankPayment is { } paid && paid.Capital == first.Capital && paid.Interest == first.Interest &&
            paid.Total * 100m == receipt.Due.Amount && Loan.ExactPrincipal == (decimal)draw - paid.Capital,
            "M1 posts one actual bank payment matching the consumed instruction");
        var cash = _res.Money;
        var available = _res.AvailableForBank(decimal.MaxValue);
        var principal = Loan.ExactPrincipal;
        SettleDue();
        CheckOpeningBank(_res.Money == cash && _res.AvailableForBank(decimal.MaxValue) == available &&
            Loan.ExactPrincipal == principal && Loan.NextBankSequence == 2 && closedRisk.Receipts[id] == receipt &&
            closedRisk.Pending.TryGetValue(nextId, out var afterRetry) && afterRetry == next &&
            !_res.Cashbook.Where(row => row.Category == "loan_payment").Skip(before + 1).Any(),
            "repeating collection in M1 cannot debit the settled installment again");
        GD.Print($"FIRM BANK SIGNED FIXTURE M0 PASS id={id} month=1 paid={payments[0].BankPayment.Total}");
    }

    internal void CheckFirmBankProduction()
    {
        static void Check(bool condition, string label)
        {
            if (!condition) throw new InvalidOperationException(label);
        }
        static void RejectSave(LoanSystem loan, DmFirmRiskState risk, int month, string label)
        {
            try { ValidateDmPlayerBankSave(loan, risk, month); }
            catch (JsonException) { return; }
            throw new InvalidOperationException(label);
        }
        GameMonth = 1;
        Loan = new();
        Check(Loan.TakeLoan(120, 120, .01f, underwrite: _ => (120, .12)), "sign known test contract");
        Loan.SetFloatingRate(.12);
        var identity = Loan.BankIdentity;
        var enterprise = new DmEnterpriseState { EffectiveMonth = 1, LastCommittedMonth = 1 };
        DynamicMarket.Enterprise = enterprise;
        ScheduleDmPlayerBankDue();
        string id = DmBankId(identity.Contract, 1);
        var preview = enterprise.Risk.Pending[id];
        Check(preview.At.Month == 2 && Loan.Installments.Count == 0, "future hard due exists before billing");
        ValidateDmPlayerBankSave(Loan, enterprise.Risk, 1);
        var forecastOnly = new DmFirmRiskState();
        forecastOnly.Pending.Add(id, preview with { Amount = preview.Amount + 100m });
        ValidateDmPlayerBankSave(Loan, forecastOnly, 1);
        var wrongPending = new DmFirmRiskState();
        string wrongId = DmBankId(identity.Contract, 2);
        wrongPending.Pending.Add(wrongId, preview with { Id = wrongId });
        RejectSave(Loan, wrongPending, 1, "save accepted the wrong pending installment sequence");

        GameMonth = 2;
        enterprise.Begin(2, 1);
        SetDmFirmRiskPhase(MonthClosePhase.DebtService);
        _res.Money = 5;
        Loan.RepriceFloatingRate(.24);
        Loan.BillNext(GameMonth);
        PrepareDmPlayerBankDue();
        var actual = enterprise.Risk.Pending[id];
        Check(actual.Id == preview.Id && actual.Version > preview.Version && actual.Amount == Loan.FirstDueExact * 100m,
            "floating rate confirms same future intent at booked amount");
        int counts = _res.Cashbook.Count(row => row.Category == "loan_payment");
        var undo = IndustryKernelMonthUndo.Begin(this);
        try
        {
            try
            {
                SettleDue();
                Check(enterprise.Risk.Receipts[id].Unpaid > 0 && _res.AvailableForBank(100m) == 0, "automatic partial payment");
                throw new FirmBankInjectedFailure();
            }
            catch (FirmBankInjectedFailure)
            {
                undo.Restore();
                ClearDmFirmRiskQueuesAfterRollback();
            }
        }
        finally { undo.Release(); }
        Check(enterprise.Risk.Pending[id] == actual && !enterprise.Risk.Receipts.ContainsKey(id) &&
            Loan.Installments[0].BankSequence == 1 && Loan.FirstDueExact * 100m == actual.Amount &&
            _res.AvailableForBank(100m) == 5m && _res.Cashbook.Count(row => row.Category == "loan_payment") == counts,
            "failure restores cash, billed installment and pending event");
        SettleDue();
        var receipt = enterprise.Risk.Receipts[id];
        Check(receipt.Unpaid == actual.Amount - 500m && Loan.Installments[0].BankSequence == 1 &&
            Loan.Installments[0].BankDueMonth == 2 && _res.Cashbook.Count(row => row.Category == "loan_payment") == counts + 1,
            "automatic retry records one exact partial payment");
        SettleDue();
        Check(_res.Cashbook.Count(row => row.Category == "loan_payment") == counts + 1, "empty retry does not debit twice");

        var serializedLoan = Loan.Serialize();
        serializedLoan["outstandingPrincipal"] = true;
        using var save = JsonDocument.Parse(JsonSerializer.Serialize(new { loan = serializedLoan }));
        Loan = ReadStudioLoan(save.RootElement);
        enterprise.Risk = JsonSerializer.Deserialize<DmFirmRiskState>(JsonSerializer.Serialize(enterprise.Risk));
        ClearDmFirmRiskQueuesAfterRollback();
        Check(Loan.BankIdentity == (identity with { LastBilled = 1 }) && Loan.Installments[0].BankSequence == 1 &&
            enterprise.Risk.Receipts[id] == receipt, "saved identities and hard due receipt survive reload");
        ValidateDmPlayerBankSave(Loan, enterprise.Risk, 2);
        RejectSave(Loan, null, 1, "save accepted a future billed installment without an enterprise block");
        var wrongReceipts = new DmFirmRiskState();
        var wrongDate = receipt.Due.At with { Month = 1 };
        wrongReceipts.Receipts.Add(id, receipt with { Due = receipt.Due with { At = wrongDate }, SettledAt = wrongDate });
        RejectSave(Loan, wrongReceipts, 2, "save accepted a conflicting receipt due month");
        wrongReceipts.Receipts[id] = receipt with { Unpaid = 0 };
        RejectSave(Loan, wrongReceipts, 2, "save accepted an outstanding installment already fully cleared");
        wrongReceipts.Receipts[id] = receipt;
        decimal overdraw = receipt.Unpaid + 100m;
        string impossibleRetry = FormattableString.Invariant($"{id}/retry/{overdraw / 100m:G29}");
        wrongReceipts.Receipts.Add(impossibleRetry, receipt with
        {
            Due = receipt.Due with { Id = impossibleRetry, Source = DmBankRetrySource, Amount = overdraw },
            Unpaid = 0
        });
        RejectSave(Loan, wrongReceipts, 2, "save accepted retry above the preceding unpaid amount");
        // Simulate the post-close manual command on the same residual installment.
        DynamicMarket.Enterprise = new DmEnterpriseState { EffectiveMonth = 1, LastCommittedMonth = 2, Risk = enterprise.Risk };
        _res.Money = 2;
        SettleDue();
        decimal afterManualPartial = Loan.FirstDueExact;
        Check(afterManualPartial == receipt.Unpaid / 100m - 2m && Loan.Installments[0].BankSequence == 1,
            "manual partial payment retains the original installment identity");
        serializedLoan = Loan.Serialize();
        serializedLoan["outstandingPrincipal"] = true;
        using var partialSave = JsonDocument.Parse(JsonSerializer.Serialize(new { loan = serializedLoan }));
        Loan = ReadStudioLoan(partialSave.RootElement);
        var currentRisk = DynamicMarket.Enterprise.Risk;
        DynamicMarket.Enterprise.Risk = JsonSerializer.Deserialize<DmFirmRiskState>(JsonSerializer.Serialize(currentRisk));
        ClearDmFirmRiskQueuesAfterRollback();
        _res.Money = 100;
        decimal balance = Loan.FirstDueExact;
        decimal principal = Loan.ExactPrincipal;
        SettleDue();
        SettleDue();
        var payments = _res.Cashbook.Where(row => row.Category == "loan_payment").Skip(counts).ToArray();
        Check(Loan.FirstDueExact == 0 && Loan.ExactPrincipal < principal && payments.Length == 3 &&
            balance == afterManualPartial && payments[0].BankPayment.Total == 5m && payments[1].BankPayment.Total == 2m &&
            payments[2].BankPayment.Total == balance &&
            DynamicMarket.Enterprise.Risk.Receipts.Keys.Count(key => key.StartsWith(id + "/retry/", StringComparison.Ordinal)) == 2,
            "manual retry debits exact residual once after load");
        DynamicMarket.Enterprise.Risk.Validate(2);
        ValidateDmPlayerBankSave(Loan, DynamicMarket.Enterprise.Risk, 2);

        using var legacy = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            loan = new
            {
                outstandingPrincipal = true,
                principal = 30,
                months = 3,
                installments = new[] { new { Capital = 10, Interest = 1 } }
            }
        }));
        Loan = ReadStudioLoan(legacy.RootElement);
        ValidateDmPlayerBankSave(Loan, new DmFirmRiskState(), 2);
        DynamicMarket.Enterprise.Risk = new();
        ScheduleDmPlayerBankDue();
        string migrated = DmBankId(Loan.BankIdentity.Contract, Loan.NextBankSequence);
        Check(Loan.Installments[0].BankSequence == 0 && Loan.Installments[0].BankDueMonth == 0 &&
            DynamicMarket.Enterprise.Risk.Pending[migrated].At.Month == GameMonth + 1,
            "legacy arrears keep no guessed date or sequence");
        GameMonth = 3;
        DynamicMarket.Enterprise.Begin(3, 2);
        SetDmFirmRiskPhase(MonthClosePhase.DebtService);
        Loan.BillNext(GameMonth);
        PrepareDmPlayerBankDue();
        _res.Money = 11;
        SettleDue();
        var mixed = DynamicMarket.Enterprise.Risk;
        Check(Loan.Installments.Count == 1 && Loan.Installments[0].BankSequence == 1 &&
            mixed.Receipts[migrated].Unpaid == mixed.Receipts[migrated].Due.Amount,
            "older undated arrears consume cash before the identified current bill");
        ScheduleDmPlayerBankDue();
        string cancelled = DmBankId(Loan.BankIdentity.Contract, Loan.NextBankSequence);
        Check(mixed.Pending.ContainsKey(cancelled), "an active loan has its next hard due");
        _res.Money = 100;
        Check(PayOffStudioLoan(Loan.GetEarlyPayoff()) && !mixed.Pending.ContainsKey(cancelled),
            "early payoff cancels the future bank instruction");
        Check(Loan.TakeLoan(120, 120, .01f, underwrite: _ => (120, .12)), "new loan after early payoff");
        ScheduleDmPlayerBankDue();
        string replacement = DmBankId(Loan.BankIdentity.Contract, Loan.NextBankSequence);
        Check(replacement != cancelled && replacement != migrated && mixed.Pending.ContainsKey(replacement),
            "the new contract cannot replay an earlier contract event");
        ValidateDmPlayerBankSave(Loan, mixed, 3);
        counts = _res.Cashbook.Count(row => row.Category == "loan_payment");
        ConvertPlayerBankClaim();
        Check(!Loan.HasActiveLoan && !mixed.Pending.ContainsKey(replacement), "conversion must retire the pending installment immediately");
        serializedLoan = Loan.Serialize();
        serializedLoan["outstandingPrincipal"] = true;
        using var convertedSave = JsonDocument.Parse(JsonSerializer.Serialize(new { loan = serializedLoan, risk = mixed }));
        Loan = ReadStudioLoan(convertedSave.RootElement);
        var convertedRisk = convertedSave.RootElement.GetProperty("risk").Deserialize<DmFirmRiskState>();
        ValidateDmPlayerBankSave(Loan, convertedRisk, 3);
        DynamicMarket.Enterprise = new DmEnterpriseState { EffectiveMonth = 1, LastCommittedMonth = 3, Risk = convertedRisk };
        GameMonth = 4;
        DynamicMarket.Enterprise.Begin(4, 3);
        SetDmFirmRiskPhase(MonthClosePhase.DebtService);
        PrepareDmPlayerBankDue();
        SettleDue();
        Check(!convertedRisk.Receipts.ContainsKey(replacement) &&
            _res.Cashbook.Count(row => row.Category == "loan_payment") == counts, "converted loan must not debit next month after load");
        GD.Print("FIRM BANK PRODUCTION PASS");
    }

    private sealed class FirmBankInjectedFailure : Exception { }
}
#endif
