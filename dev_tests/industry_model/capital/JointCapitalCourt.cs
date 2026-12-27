#if DEBUG
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class JointCareer : Node
{
    private async Task Probecapitalcourt()
    {
        await Open("capitalcourt-trade");
        Log("capitalcourt-minor-trade", game.CapitalCourtExactTrade());

        await Open("capitalcourt-pipeline");
        await Step(1);
        var fixture = game.CapitalCourtFixture();
        await Step(2);
        var before = game.CapitalCourtRead(fixture.Id);
        Check(before.Stage == CompetitorCourtStage.Court && before.Pipeline == 0 && before.Cleared == 3 &&
            before.Invoices == 1 && before.ProductionMonth == fixture.ProductionMonth && !before.Archived,
            "court failed to receive old inventory or waited improperly for the future invoice");
        game.TickCompetitorLiquidation();
        Check(game.CapitalCourtRead(fixture.Id) == before, "repeating a court tick repeated receipts");
        string slot = Checkpoint("capitalcourt-interim");
        await Step(3);
        await Step(4);
        var final = game.CapitalCourtRead(fixture.Id);
        Check(final.Archived && final.Stage == CompetitorCourtStage.Archived && final.Invoices == 0 &&
            final.Pipeline == 0 && final.Cleared == 3 && final.ProductionMonth == fixture.ProductionMonth &&
            final.Collected > 0 && Math.Abs(final.Collected + final.DealerLoss - 80) < .000001,
            "court did not collect/write down the old invoice and archive without producing");
        await Open("capitalcourt-reload", slot, 2);
        Check(game.CapitalCourtRead(fixture.Id) == before, "court interim state changed on reload");
        await Step(3);
        await Step(4);
        Check(game.CapitalCourtRead(fixture.Id) == final, "replaying from an interim save changed closure, cash collections or loss");
        Log("capitalcourt-pipeline", final);

        await Open("capitalcourt-specialist");
        await Step(1);
        var specialist = game.CapitalCourtSpecialistFixture();
        await Step(2);
        var discharged = game.CapitalCourtRead(specialist.Failed);
        Check(discharged.Archived && discharged.Stage == CompetitorCourtStage.Archived &&
            game.CapitalCourtOrdinarySpecialist(specialist.Healthy), "firm-less case did not archive or ordinary specialist was pulled into court");
        Log("capitalcourt-specialist", new { specialist.Failed, specialist.Healthy, discharged });
        await ProbeSpecialistArrears();
    }

    private async Task ProbeSpecialistArrears()
    {
        await Open("capitalcourt-arrears");
        await Step(1);
        var fixture = game.CapitalCourtArrearsFixture();
        await Step(2);
        var grace = game.CapitalCourtArrears(fixture.Distressed);
        Check(grace.Phase == CompanyFinancePhase.Default && grace.Defaults == 1 && grace.Observed == 2 &&
            grace.Wages == 1_000_000m && grace.Rent >= 1_000_000m && !grace.Archived,
            "first missed payment must preserve both claims and grace");
        var cured = game.CapitalCourtArrears(fixture.Curable);
        Check(cured.Phase == CompanyFinancePhase.Healthy && cured.Wages == 0 && cured.Rent == 0 && !cured.Archived,
            "affordable legitimate arrears were reported as default");
        var empty = game.CapitalCourtArrears(fixture.NoClaims);
        Check(empty.Phase == CompanyFinancePhase.Healthy && empty.Defaults == 0 &&
            empty.Wages == 0 && empty.Rent == 0 && !empty.Archived,
            "zero cash and headcount alone caused a default");
        string first = Checkpoint("capitalcourt-arrears-grace");
        await Open("capitalcourt-arrears-reload-grace", first, 2);
        game.TickCompetitorLiquidation();
        Check(game.CapitalCourtArrears(fixture.Distressed) == grace, "grace count or claims changed on reload or repeat close");
        await Step(3);
        var workout = game.CapitalCourtArrears(fixture.Distressed);
        Check(workout.Phase == CompanyFinancePhase.Restructuring && workout.Defaults == CompanyFinanceRules.RestructuringDefaults &&
            workout.Observed == 3 && !workout.Archived && workout.Rent >= grace.Rent,
            "second missed payment did not enter workout with intact claims");
        string second = Checkpoint("capitalcourt-arrears-workout");
        await Open("capitalcourt-arrears-reload-workout", second, 3);
        Check(game.CapitalCourtArrears(fixture.Distressed) == workout, "workout or claims changed on consecutive reloads");
        int deadline = 3 + CompanyFinanceRules.RestructuringMonths;
        for (int month = 4; month <= deadline; month++) await Step(month);
        Check(game.CapitalCourtArrears(fixture.Distressed).Phase == CompanyFinancePhase.Liquidation,
            "unfunded workout did not enter liquidation at the established deadline");
        int closes = game.CapitalCourtDeadline(fixture.Distressed);
        for (int month = deadline + 1; month <= closes; month++) await Step(month);
        var final = game.CapitalCourtArrears(fixture.Distressed);
        Check(final.Archived && final.Phase == CompanyFinancePhase.Liquidation && final.StaffWriteOff >= 2_000_000,
            "unpaid wages and lease claims did not reach the existing liquidation write-off");
        Log("capitalcourt-specialist-arrears", new { grace, cured, empty, workout, final });
    }
}

public partial class GameManager
{
    internal sealed record CapitalCourtProof(CompetitorCourtStage Stage, long Pipeline, int Invoices,
        int Cleared, double Collected, double DealerLoss, int ProductionMonth, bool Archived);

    internal object CapitalCourtExactTrade()
    {
        const double markdown = .05979833919000299, protection = .04, penalty = .03;
        var studio = new AIStudio { Money = 3_000_000 };
        var book = new CompetitorManufacturingBook { PenaltyDue = penalty };
        book.Dealers.ProtectionDue = protection;
        book.Dealers.MarkdownAccounts["NA"] = new(markdown, 0);
        var opening = studio.Wallet;
        PayCourtSuppliers(studio, book);
        var settled = studio.Wallet;
        decimal paid = (decimal)markdown + (decimal)protection + (decimal)penalty;
        // Each claim is below a half ULP, but their sum crosses it; only the exact wallet
        // (projection plus decimal remainder) must move by precisely the sum of the claims.
        var markdownEntry = book.Dealers.MarkdownPayments.SingleOrDefault();
        var expectedProjection = (float)(3_000_000m - paid);
        decimal actualDebit = settled.ChangeFrom(opening);
        var full = new {
            opening = new { wallet = opening.Available, projection = opening.Balance },
            closing = new { wallet = settled.Available, projection = settled.Balance, expectedWallet = 3_000_000m - paid, expectedProjection },
            delta = new { actual = actualDebit, expected = -paid },
            due = new { actual = CourtTradeDue(book), expected = 0d },
            protection = new { actual = book.Dealers.ProtectionPaid, expected = protection },
            penalty = new { actual = book.PenaltyPaid, expected = penalty },
            markdown = new { actual = markdownEntry?.Amount, expected = (double)(decimal)markdown }
        };
        GD.Print("CAPITAL_COURT_TRADE full=" + System.Text.Json.JsonSerializer.Serialize(full));
        CapitalRequire(actualDebit == -paid, "trade debits must reconcile exactly");
        CapitalRequire(studio.Money == expectedProjection, "float projection must match the rounded exact balance");
        CapitalRequire(CourtTradeDue(book) == 0 && book.PenaltyPaid == penalty && book.Dealers.ProtectionPaid == protection &&
            markdownEntry?.Amount == (double)(decimal)markdown,
            "fully paid trade claims must close and record the paid amounts");
        PayCourtSuppliers(studio, book);
        CapitalRequire(studio.Wallet == settled && book.Dealers.MarkdownPayments.Count == 1, "duplicate trade debit");
        var underfunded = new AIStudio { Money = 0, CashRemainder = .02m };
        var partialBook = new CompetitorManufacturingBook();
        partialBook.Dealers.MarkdownAccounts["NA"] = new(markdown, 0);
        var partialOpening = underfunded.Wallet;
        PayCourtSuppliers(underfunded, partialBook);
        var partialClosing = underfunded.Wallet;
        var partialDebit = partialClosing.ChangeFrom(partialOpening);
        double expectedUnpaid = (double)((decimal)markdown - .02m);
        var partialEntry = partialBook.Dealers.MarkdownPayments.SingleOrDefault();
        var partialPayment = new {
            opening = new { wallet = partialOpening.Available, projection = partialOpening.Balance, due = markdown },
            closing = new { wallet = partialClosing.Available, projection = partialClosing.Balance, expectedWallet = 0m, expectedProjection = 0f },
            delta = new { actual = partialDebit, expected = -.02m },
            due = new { actual = CourtTradeDue(partialBook), expected = expectedUnpaid },
            protection = new { actual = partialBook.Dealers.ProtectionPaid, expected = 0d },
            penalty = new { actual = partialBook.PenaltyPaid, expected = 0d },
            markdown = new { actual = partialEntry?.Amount, expected = .02 }
        };
        GD.Print("CAPITAL_COURT_TRADE partial=" + System.Text.Json.JsonSerializer.Serialize(partialPayment));
        CapitalRequire(partialDebit == -.02m && partialClosing.Available == 0 && partialClosing.Balance == 0 &&
            CourtTradeDue(partialBook) == expectedUnpaid && partialEntry?.Amount == .02 &&
            partialBook.Dealers.ProtectionPaid == 0 && partialBook.PenaltyPaid == 0,
            "partial payment must reconcile wallet and leave the unpaid principal");
        return new { full, partialPayment };
    }

    private void CapitalCourtMarkLiquidation(CompetitorLegalCompany company, AIStudio studio)
    {
        var finance = CompanyFinanceBook(company.Id);
        // Historical distressed fixture: the opening workout deadline is already reached.
        CapitalRequire(finance.StartWorkout(0, 0), "court fixture workout did not open");
        // Observe on actual future dates when testing workouts elsewhere. For the legacy
        // court-stage fixture we only open the legally ordered final asset window here.
        OpenFinalRivalCourtCase(company, studio, CourtFirm(company.Id), CourtAccount(company.Id));
        CourtAccount(company.Id).Until = GameMonth + 1;
        var distress = Math.Max(0, studio.Wallet.Available + 1_000_000m);
        studio.PostCash(-(double)distress, StudioCashKind.Expense, "qa-court-default", exact: -distress);
    }

    internal (int Id, int ProductionMonth) CapitalCourtFixture()
    {
        var company = Population.Active.First(c => c.Id > 0 && c.Tier == CompetitorTier.Full && !CourtFrozen(c.Id) &&
            CourtFirm(c.Id) is { Parent.Length: 0 } && RivalStudio(c.Name) is { IsOperating: true, IsListed: false });
        var studio = RivalStudio(company.Name);
        var firm = CourtFirm(company.Id);
        var book = firm.Manufacturing = new CompetitorManufacturingBook { ProductionMonth = GameMonth };
        var model = new IndustryHardwareProduct { Id = firm.ModelQuarter + 1, Name = firm.Name,
            Blueprint = RivalModelBlueprint(firm, firm.ModelQuarter), LaunchMonth = GameMonth, GenerationMonth = GameMonth };
        book.Models.Add(model);
        model.InTransit.Add(new IndustryHardwareLot(GameMonth, 3, 60));
        book.Dealers.Invoices.Add(new(GameMonth + 2, 80, "NA", OverdueShare: .5));
        CapitalCourtMarkLiquidation(company, studio);
        return (company.Id, book.ProductionMonth);
    }

    internal (int Failed, int Healthy) CapitalCourtSpecialistFixture()
    {
        var firms = Population.Active.Where(c => c.Id > 0 && c.Tier == CompetitorTier.Specialist && CourtFirm(c.Id) == null &&
            RivalStudio(c.Name) is { IsOperating: true, IsListed: false } && !GetCompanyFinance(c.Id).Frozen).Take(2).ToArray();
        CapitalRequire(firms.Length == 2, "need two ordinary firm-less specialists");
        CapitalCourtMarkLiquidation(firms[0], RivalStudio(firms[0].Name));
        return (firms[0].Id, firms[1].Id);
    }

    internal bool CapitalCourtOrdinarySpecialist(int id) => PopulationById(id) is { Tier: CompetitorTier.Specialist } &&
        !GetCompanyFinance(id).Frozen && !Court.Companies.ContainsKey(id);

    internal sealed record CapitalCourtArrearsProof(CompanyFinancePhase Phase, int Defaults, int Observed,
        decimal Wages, decimal Rent, bool Archived, double StaffWriteOff);

    internal (int Distressed, int Curable, int NoClaims) CapitalCourtArrearsFixture()
    {
        var candidates = Population.Active.Where(c => c.Id > 0 && c.Tier == CompetitorTier.Specialist && CourtFirm(c.Id) == null &&
            RivalStudio(c.Name) is { IsOperating: true, IsListed: false } && !GetCompanyFinance(c.Id).Frozen).Take(3).ToArray();
        CapitalRequire(candidates.Length == 3, "need three ordinary specialists to exercise arrears controls");
        for (int n = 0; n < candidates.Length; n++) {
            var studio = RivalStudio(candidates[n].Name);
            studio.EmployeeCount = 0;
            studio.Payroll = new StudioPayroll {
                WageBalance = n == 0 ? 1_000_000m : n == 1 ? 100m : 0,
                RentBalance = n == 0 ? 1_000_000m : n == 1 ? 150m : 0
            };
            decimal cash = n == 1 ? 1_000_000m : 0;
            decimal delta = cash - studio.Wallet.ChangeFrom(default);
            studio.PostCash((double)delta, StudioCashKind.PaidIn, "qa-specialist-arrears", exact: delta);
        }
        return (candidates[0].Id, candidates[1].Id, candidates[2].Id);
    }

    internal int CapitalCourtDeadline(int id) => Court.Companies[id].Until;

    internal CapitalCourtArrearsProof CapitalCourtArrears(int id)
    {
        var company = PopulationById(id);
        var payroll = company == null ? null : RivalStudio(company.Name)?.Payroll;
        var finance = GetCompanyFinance(id);
        return new(finance.Phase, finance.DefaultMonths, finance.LastObserved, payroll?.WageBalance ?? 0,
            payroll?.RentBalance ?? 0, company == null && Population.Archive.Any(row => row.Id == id),
            Court.Companies.TryGetValue(id, out var court) ? court.StaffWriteOff : 0);
    }

    internal CapitalCourtProof CapitalCourtRead(int id)
    {
        bool archived = Population.Archive.Any(a => a.Id == id);
        var name = PopulationById(id)?.Name ?? Population.Archive.First(a => a.Id == id).Name;
        var book = FindRivalFirm(name)?.Manufacturing;
        var court = Court.Companies[id];
        return new(court.Stage, book?.Pipeline ?? 0, book?.Dealers.Invoices.Count ?? 0, court.Cleared,
            book?.Dealers.Collections ?? 0, book?.Dealers.F13BadDebts.Sum(d => d.Amount) ?? 0,
            book?.ProductionMonth ?? -1, archived);
    }
}
#endif
