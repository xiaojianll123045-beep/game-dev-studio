#if DEBUG
using System;
using System.IO;
using System.Linq;
using Godot;
using WorldEconomy;

public partial class FirmEarnedCreditProbe : Node
{
    public override async void _Ready()
    {
        try
        {
            string profile = System.Environment.GetEnvironmentVariable("DM_FIRM_EARNED_CREDIT_PROFILE");
            string userDirectory = Path.GetFullPath(OS.GetUserDataDir());
            if (string.IsNullOrEmpty(profile) || System.Environment.GetEnvironmentVariable("GDT_QA_NO_STEAM") != "1" ||
                !userDirectory.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(profile)) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Use a dedicated workspace profile with Steam disabled");

            GlobalSettings.EnsureLoaded();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            GlobalSettings.TutorialCompleted = true;
            GD.Seed(198001);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(198001);
            game.SetCareerOpening(1980, "AU", WorldOpening.For(1980).Area("AU").StandardCash, "AUS");
            game.Founder.HasCreated = true;
            game.Founder.CompanyName = "Earned Credit Probe";
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int frame = 0; frame < 300 && (game.Engines.Count == 0 || game.AnnualHistory == null); frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            game.SetStudioClockPaused(true);
            game.SetProcess(false);
            game.CloseAll();
            GD.Print($"FIRM EARNED CREDIT START mvid={typeof(GameManager).Module.ModuleVersionId} user={userDirectory}");
            GetTree().Quit(game.CheckFirmEarnedCredit() ? 0 : 2);
        }
        catch (Exception error)
        {
            GD.PrintErr($"FIRM EARNED CREDIT FAIL {error}");
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    private static void RequireEarnedCredit(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal bool CheckFirmEarnedCredit()
    {
        const int maxOperatingMonths = 12, term = 12;
        const float draw = 1_000;
        RequireEarnedCredit(GameMonth == 0 && Kernel.Month == 0 && HasStudioClock && AnnualHistory != null &&
            HomeRegion == "AU" && HomeEconomy == "AUS" && !Loan.HasActiveLoan && KernelLastStatement == null,
            "expected a fresh AU/1980 formal career");
        var banks = IndustryBanks.Value.OrderBy(bank => bank.Id, StringComparer.Ordinal).ToArray();
        bool openingQualified = banks.Any(bank => UnderwriteIndustryLoan(draw, term, amount => UnderwriteBank(bank, amount)) is { } quote &&
            quote.Available >= draw);
        RequireEarnedCredit(!openingQualified, "opening already qualifies for the requested amount before earning revenue");
        GD.Print($"FIRM EARNED CREDIT BASELINE month=0 request={draw} contractIncome=0 qualifyingBanks=0");

        int deliveries = 0;
        while (GameMonth < maxOperatingMonths && !_gameOver && !IndustryKernelHalted)
        {
            int month = GameMonth + 1;
            var offer = OutsourceTaskPool.SingleOrDefault(task => task.OpeningService != null);
            float earned = 0;
            if (offer != null)
            {
                RequireEarnedCredit(offer.OpeningService == "software" && offer.Duration == 1 && !offer.Accepted &&
                    offer.Reward == OpeningSnapshot.ServiceRewardFor(HomeRegion), "unexpected opening service offer");
                var team = _teamMgr.Teams.Single();
                var quote = PreviewOutsourceDelivery(team, offer);
                RequireEarnedCredit(SignOutsourceDelivery(team, offer, quote), $"opening service could not be signed at M{month - 1}");
                float deposit = OutsourceContract.DepositFor(offer.Reward);
                var upfront = _res.Cashbook.Last();
                RequireEarnedCredit(upfront.Category == "outsource" && upfront.ReasonKey == "cashbook.tx.contract_deposit" &&
                    upfront.Detail == ContractOfferTitle(offer) && upfront.Amount == deposit, "missing opening service deposit");
                RequireEarnedCredit(!_res.Cashbook.Any(row => row.Category == "loan") && !Loan.HasActiveLoan,
                    "operating evidence must precede bank funding");
                var contract = team.CurrentContract.Value;
                CloseIndustryHeadlessMonth();
                var settlement = _res.Cashbook.Where(row => row.Category == "outsource" && row.Detail == upfront.Detail &&
                    row.AccountingMonth == month - 1 && row.ReasonKey is "cashbook.tx.contract_final" or "cashbook.tx.contract_delivery").ToArray();
                RequireEarnedCredit(settlement.Length == 1 && settlement[0].ReasonKey == "cashbook.tx.contract_final" &&
                    settlement[0].Amount == contract.FinalPayment && deposit + settlement[0].Amount == offer.Reward &&
                    offer.MonthsSpent == offer.Duration && !OutsourceTaskPool.Contains(offer) && team.CurrentContract == null,
                    $"opening service was not delivered and paid exactly once at M{month}");
                earned = upfront.Amount + settlement[0].Amount;
                deliveries++;
                GD.Print($"FIRM EARNED CREDIT WORK month={month} deposit={upfront.Amount} final={settlement[0].Amount} earned={earned} deliveries={deliveries}");
            }
            else
            {
                // Published offers replenish on the next regular close after settlement.
                CloseIndustryHeadlessMonth();
            }

            var statement = KernelLastStatement;
            RequireEarnedCredit(statement?.Month == month && Kernel.Month == month &&
                statement.Receipts >= earned && statement.Income >= earned &&
                B12DealerFinance.B12PlayerOperatingReceipts(statement, Channels) >= earned,
                $"M{month} financing close lost operating receipts");
            var (receipts, costs) = CapitalOperatingCash(null, month);
            var finance = GetCompanyFinance();
            GD.Print(FormattableString.Invariant($"FIRM EARNED CREDIT CLOSE month={month} income={statement.Income:R} operatingCost={statement.OperatingExpense:R} tax={statement.IncomeTax} ebitda={Kernel.Finance.RollingEbitda.Sum() / 4:R} receipts3={receipts:R} costs3={costs:R} stressedSurplus={receipts * .85 - costs:R} stop={statement.StopLending} breach={statement.CoverageBreach} suspended={finance.LendingSuspended} recoveryStatements={finance.GoodStatements}"));
            foreach (var bank in banks)
            {
                (double Available, double AnnualRate)? Underwrite(float amount) => UnderwriteBank(bank, amount);
                var actual = UnderwriteIndustryLoan(draw, term, Underwrite);
                var maximum = UnderwriteIndustryLoan(0, term, Underwrite);
                GD.Print(FormattableString.Invariant($"FIRM EARNED CREDIT QUOTE month={month} bank={bank.Id} request={draw} available={actual?.Available:R} rate={actual?.AnnualRate:R}"));
                if (deliveries == 0 || actual is not { } quote || quote.Available < draw ||
                    maximum is not { } limit || limit.Available < draw) continue;
                CheckEarnedCreditLoan(draw, (float)Math.Min(limit.Available, float.MaxValue), (float)(quote.AnnualRate / 12), term, Underwrite);
                return true;
            }
        }
        GD.PrintErr($"FIRM EARNED CREDIT NOT COVERED month={GameMonth} deliveries={deliveries} requested={draw} operatingMonthLimit={maxOperatingMonths} gameOver={_gameOver} halted={IndustryKernelHalted}");
        return false;
    }

    private void CheckEarnedCreditLoan(float draw, float maximum, float rate, int term,
        Func<float, (double Available, double AnnualRate)?> underwrite)
    {
        int loanMonth = GameMonth, dueMonth = GameMonth + 1;
        var signedAgainst = KernelLastStatement;
        decimal openingCash = decimal.Parse(_res.ExactCash, System.Globalization.CultureInfo.InvariantCulture);
        RequireEarnedCredit(FundStudioLoan(draw, maximum, rate, term, underwrite), "production bank rejected a qualifying quote");
        RequireEarnedCredit(Loan.ExactPrincipal == (decimal)draw && _res.Cashbook.Last() is { Category: "loan" } disbursed &&
            disbursed.Amount == draw && KernelLastStatement == signedAgainst &&
            decimal.Parse(_res.ExactCash, System.Globalization.CultureInfo.InvariantCulture) - openingCash == (decimal)draw,
            "loan principal and wallet disbursement differ");
        var identity = Loan.BankIdentity;
        string id = DmBankId(identity.Contract, 1);
        var risk = DynamicMarket.Enterprise.Risk;
        RequireEarnedCredit(risk.Pending.TryGetValue(id, out var due) && due.Source == DmBankSource &&
            due.Account == DmFirmPlayerAccount && due.At == new DmFirmRiskPoint(dueMonth, DmBankPhase) &&
            due.Amount > 0 && !risk.Receipts.ContainsKey(id) && Loan.Installments.Count == 0,
            "loan did not register its unique unbilled first installment");
        var submitted = Industry.Economy.Pending.Single(row => row.Id.Actor == "player" && row.Id.Business == "principal" &&
            row.Id.Document == "loan" && row.Id.Close == dueMonth && row.Entry is Credit { Drawn: > 0 });
        RequireEarnedCredit(((Credit)submitted.Entry).Drawn == Loan.ExactPrincipal, "regional disbursement differs from wallet and loan");

        const string slot = "user://earned-credit.json";
        RequireEarnedCredit(SaveGame(slot) && LoadGame(slot, careerBoot: false), "signed loan save or reload failed");
        risk = DynamicMarket.Enterprise.Risk;
        RequireEarnedCredit(GameMonth == loanMonth && Loan.BankIdentity == identity && Loan.ExactPrincipal == (decimal)draw &&
            risk.Pending.TryGetValue(id, out var restored) && restored == due && !risk.Receipts.ContainsKey(id), "signed loan identity or instruction changed on reload");

        CloseIndustryHeadlessMonth();
        risk = DynamicMarket.Enterprise.Risk;
        var receipt = risk.Receipts[id];
        var payments = _res.Cashbook.Where(row => row.Category == "loan_payment").ToArray();
        RequireEarnedCredit(GameMonth == dueMonth && Kernel.Month == dueMonth && !risk.Pending.ContainsKey(id) &&
            receipt.Due.At == due.At && receipt.SettledAt == due.At && receipt.Unpaid == 0 &&
            Loan.BankIdentity == (identity with { LastBilled = 1 }) && payments.Length == 1 &&
            payments[0].BankPayment is { Total: > 0, Capital: > 0 } payment && payment.Total * 100m == receipt.Due.Amount &&
            Loan.ExactPrincipal == (decimal)draw - payment.Capital, "first installment did not settle once with an exact bank voucher");
        var regionalPayment = Industry.Economy.Published.Applied.Single(row => row.Id.Close == dueMonth &&
            row.Id.Actor == "player" && row.Id.Business == "principal" && row.Id.Document == "loan_payment" && row.Entry is Credit { Repaid: > 0 });
        RequireEarnedCredit(((Credit)regionalPayment.Entry).Repaid == payments[0].BankPayment.Capital,
            "first installment principal differs between the regional and wallet vouchers");
        var principal = Loan.ExactPrincipal;
        var cash = _res.ExactCash;
        RequireEarnedCredit(SaveGame(slot) && LoadGame(slot, careerBoot: false), "paid loan save or reload failed");
        SettleDue();
        risk = DynamicMarket.Enterprise.Risk;
        RequireEarnedCredit(Loan.ExactPrincipal == principal && _res.ExactCash == cash && risk.Receipts[id] == receipt &&
            !risk.Pending.ContainsKey(id) && _res.Cashbook.Where(row => row.Category == "loan_payment").SequenceEqual(payments),
            "reloading or repeating settlement duplicated the first installment");
        GD.Print($"FIRM EARNED CREDIT PASS signedMonth={loanMonth} dueMonth={dueMonth} receipt={id} draw={draw} paid={payments[0].BankPayment.Total} principal={principal}");
    }
}
#endif
