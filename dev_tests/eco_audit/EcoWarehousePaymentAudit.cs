#if DEBUG
using System;
using System.Globalization;
using System.Linq;
using Godot;

public partial class GameManager
{
    private const decimal WarehouseHistoricalDue = 0.01750000000000007m;

    private decimal WarehouseAuditCash() => decimal.Parse(_res.ExactCash ??
        _res.Money.ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    internal void AuditWarehousePriorityOpening(string slot)
    {
        AuditWarehouseOpening();
        if (!StepIndustryMonth()) throw new InvalidOperationException("Unable to reach warehouse checkpoint");
        var product = Hardware.Products.Single(row => row.Name == WarehouseAuditName);
        // Replace the fixture row with the recorded pre-fix M1 row (legacy JSON has no Exact field).
        Industry.Warehouse.Accounts[product.Id][0] = new(0, product.Id, GameMonth, 109, 0.12, 0, 13.08, 13.0625, 0, (double)WarehouseHistoricalDue);
        IndustryHardwareMarkets.RemoveStock(product, product.Inventory);
        if (!Loan.SignTerms(12000, 12000, null, 12, _ => (12000d, 0d)))
            throw new InvalidOperationException("Unable to open fixture loan");
        PostPlayerPrincipal("qa/warehouse/loan", WorldEconomy.Credit.Book(drawn: Loan.ExactPrincipal));
        if (!_res.PostExactCorporateCash(-WarehouseAuditCash(), "qa/warehouse/cash"))
            throw new InvalidOperationException("Unable to set zero fixture cash");
        AuditCheckpoint(slot);
    }

    internal void AuditWarehousePriorityPayments()
    {
        var rows = Industry.Warehouse.Accounts.Values.Single();
        var initial = rows.Single();
        if (initial.Exact != null || initial.ClosingDue != (double)WarehouseHistoricalDue || WarehouseAuditCash() != 0 ||
            Loan.ExactPrincipal != 12000)
            throw new InvalidOperationException("Historical warehouse balance, zero cash or loan failed to reload");
        PayPlayerWarehouseOutstanding();
        if (WarehouseAuditCash() != 0 || rows.Single() != initial)
            throw new InvalidOperationException("Zero cash changed historical warehouse payable");
        _res.PostExactCorporateCash(0.01m, "qa/warehouse/cash");
        PayPlayerWarehouseOutstanding();
        var partial = rows.Single();
        const decimal remaining = WarehouseHistoricalDue - 0.01m;
        if (partial.ClosingDue != (double)remaining || WarehouseAuditCash() != 0 ||
            _res.Cashbook.Last().ExactPosting != -0.01m)
            throw new InvalidOperationException("Partial warehouse debit did not preserve unpaid balance");
        PayPlayerWarehouseOutstanding();
        if (rows.Single() != partial) throw new InvalidOperationException("Zero-cash retry changed warehouse amount");
        GD.Print($"AUDIT WORLD WAREHOUSE PRIORITY zeroPaid=0 partialPaid=0.01 remaining={remaining}");

        _res.PostExactCorporateCash(remaining - 0.001m, "qa/warehouse/cash");
        DivestPlayerForWorkout(courtFinal: true);
        if (rows.Single().ClosingDue != 0.001 || Loan.ExactPrincipal != 12000 || WarehouseAuditCash() != 0)
            throw new InvalidOperationException("Unpaid warehouse balance did not protect loan priority");
        _res.PostExactCorporateCash(12000.001m, "qa/warehouse/cash");
        DivestPlayerForWorkout(courtFinal: true);
        if (rows.Single().ClosingDue != 0 || Loan.HasActiveLoan || WarehouseAuditCash() != 0)
            throw new InvalidOperationException("Warehouse settlement did not release loan payoff");
        var settled = rows.Single();
        DivestPlayerForWorkout(courtFinal: true);
        decimal paid = -_res.Cashbook.Where(entry => entry.Category == "warehouse").Sum(entry => entry.ExactPosting.GetValueOrDefault());
        if (rows.Single() != settled || WarehouseAuditCash() != 0 || paid != WarehouseHistoricalDue)
            throw new InvalidOperationException("Repeated court close or warehouse wallet conservation");
        GD.Print($"AUDIT WORLD WAREHOUSE PRIORITY historical={WarehouseHistoricalDue} unrepaidAt=0.001 loanRepaid=12000 finalDue=0 wallet=0 feesPaid={paid}");
    }

    internal void AuditWarehouseOwnerTransfer()
    {
        if (!StepIndustryMonth()) throw new InvalidOperationException("Unable to reach transfer month");
        int month = GameMonth;
        var company = Population.Active.First(c => c.Id > 0 && RivalStudio(c.Name) is { Audited: true });
        var purchaser = RivalStudio(company.Name);
        var product = new IndustryHardwareProduct { Id = 991, LaunchMonth = month };
        product.ReceiveStock(109, 10900);
        var original = new IndustryWarehouseBook();
        original.ClosePlayer(month, [product], 0.12, (_, _) => 13.0625m);
        var transferred = original.TransferTo(company.Id);
        string source = WarehouseSource(company.Id, product.Id);
        var before = purchaser.Wallet;
        transferred.B10PayStudioOutstanding(month, purchaser);
        var after = purchaser.Wallet;
        var first = transferred.Accounts[product.Id].Single();
        transferred.B10PayStudioOutstanding(month, purchaser);
        if (first.Owner != company.Id || first.Exact is not { Paid: 13.08m, ClosingDue: 0m } ||
            original.Accounts[product.Id].Single().Exact.ClosingDue != 0.0175m ||
            after.ChangeFrom(before) != -0.0175m || purchaser.Wallet != after ||
            company.CashBook.Vouchers.Count(v => v.Source == source && v.ExactAmount == -0.0175m) != 1)
            throw new InvalidOperationException("Transferred warehouse balance was not paid once by new owner");
        transferred.B10CloseStudio(month + 1, company.Id, [product], 0.12, purchaser);
        transferred.Validate(company.Id, month + 1);
        var second = transferred.Accounts[product.Id].Last();
        if (second.Exact is not { Expense: 13.08m, Paid: 13.08m, ClosingDue: 0m } ||
            purchaser.Wallet.ChangeFrom(after) != -13.08m || company.CashBook.ReplayWallet() != purchaser.Wallet)
            throw new InvalidOperationException("Next-month transferred warehouse payments differ");
        GD.Print($"AUDIT WORLD WAREHOUSE TRANSFER owner={company.Id} previousPaid=13.0625 currentPaid=0.0175 duplicate=0 nextPaid=13.08 finalDue=0");
    }
}
#endif
