using System;
using System.Text.Json;

public static class EcoCapitalRegression
{
    public static void Run()
    {
        static void Reject(Action operation) {
            try { operation(); } catch (JsonException) { return; }
            throw new Exception("Invalid financing save accepted");
        }
        var borrower = new CompetitorWorkout { LastBankBill = 5 };
        if (GameManager.RivalBankSlotAvailable(borrower, 5) || !GameManager.RivalBankSlotAvailable(borrower, 6))
            throw new Exception("Same-month borrowing gate");
        borrower.BankPrincipal = 0.01m;
        if (GameManager.RivalBankSlotAvailable(borrower, 6)) throw new Exception("Duplicate bank draw");
        var journal = new StudioCashBook { Origin = "migrated-wallet", Month = 5, Opening = 12, OpeningRemainder = 0.01m };
        var small = new AIStudio { CashCompany = new CompetitorLegalCompany { Id = 1, Tier = CompetitorTier.Specialist, CashBook = journal } };
        if (!small.Audited) throw new Exception("Missing specialist cash journal");
        journal.Vouchers.Add(new(6, StudioCashKind.Loan, "bank", 3.12, StudioCashRounding.Nearest) { ExactAmount = 3.12m });
        small.CashCompany.Tier = CompetitorTier.Full;
        if (!small.Audited || journal.ReplayWallet().Available != 15.13m) throw new Exception("Promotion changed cash");
        if (EcoCapitalWindow.Scale(2, 1, 0) != 2m || EcoCapitalWindow.Scale(2, 1, 1000000) <= 2m ||
            EcoCapitalWindow.Scale(2, 1, double.NaN) != 2m) throw new Exception("Market scale");
        var emptyRetail = new ConsumerDemandRegion(0, 0, 0, 0, 0, 0, [], [],
            [new(HouseholdUse.Games, 473374657826L, 0, 0, 0), new(HouseholdUse.Hardware, 100, 0, 0, 0)], 0);
        if (GameManager.FundingDemand(emptyRetail) != 4733746578.26d || GameManager.FundingDemand(null) != 0 ||
            GameManager.FundingDemand(emptyRetail with { BudgetCents = 123 }) != GameManager.FundingDemand(emptyRetail) ||
            GameManager.FundingDemand(emptyRetail with { BudgetCents = 123, Parts = [] }) != 1.23d)
            throw new Exception("Household demand lost or counted twice in an empty market");
        var legacy = new CompetitorVentureOrder(-1, 1, 3, 2) { MonthlyFunding = true, HardwareRegion = "NA" };
        var restored = JsonSerializer.Deserialize<CompetitorVentureOrder>(JsonSerializer.Serialize(legacy));
        if (restored.HardwareDevice != null) throw new Exception("Legacy device changed");
        GameManager.ValidateVentureOrders([restored], 3, 0);
        var home = legacy with { HardwareDevice = IndustryDevice.Home };
        var desktop = legacy with { HardwareDevice = IndustryDevice.Desktop, HardwareRegion = "EU" };
        GameManager.ValidateVentureOrders([home, desktop], 3, 0);
        Reject(() => GameManager.ValidateVentureOrders([home, desktop with { HardwareRegion = "NA" }], 3, 0));
        Reject(() => GameManager.ValidateVentureOrders([home with { HardwareDevice = IndustryDevice.Handheld }], 3, 0));
        Reject(() => GameManager.ValidateVentureOrders([home with { Sector = 0, GameRegion = "NA", HardwareRegion = null }], 3, 0));
        Reject(() => GameManager.ValidateVentureOrders([home], 4, 0));
        int size = CompetitorPopulationRules.Value.Founders;
        var first = new long[size];
        var second = new long[size];
        for (int i = 0; i < size; i++) { first[i] = i + 1L; second[i] = size + i + 1L; }
        var teamA = home with { HardwareFounderIds = first };
        var teamB = home with { HardwareFounderIds = second };
        GameManager.ValidateVentureOrders([teamA, teamB], 3, 0);
        Reject(() => GameManager.ValidateVentureOrders([home, teamA], 3, 0));
        Reject(() => GameManager.ValidateVentureOrders([teamA, legacy], 3, 0));
        Reject(() => GameManager.ValidateVentureOrders([teamA with { HardwareFounderIds = [] }], 3, 0));
        second[0] = first[0];
        Reject(() => GameManager.ValidateVentureOrders([teamA, teamB with { HardwareRegion = "EU" }], 3, 0));
        second[0] = 0;
        Reject(() => GameManager.ValidateVentureOrders([teamB], 3, 0));
        if (size > 1) {
            second[0] = second[1];
            Reject(() => GameManager.ValidateVentureOrders([teamB], 3, 0));
        }
        decimal[] used = [0m, 0m, 0m];
        var shared = EcoCapitalWindow.Open(null, 1980, 1980, 3, used, [2m, 5m, 3m]);
        shared.Post(new(4, 1, CompanyEquityRound.Venture, home.Capital, true), used);
        shared.Post(new(4, 2, CompanyEquityRound.Venture, desktop.Capital, true), used);
        try { shared.Post(new(4, 2, CompanyEquityRound.Venture, 1, true), used); throw new Exception("Duplicate startup"); }
        catch (InvalidOperationException) { }
        try { shared.Post(new(4, 3, CompanyEquityRound.Venture, 2, true), used); throw new Exception("Overdrawn shared round"); }
        catch (InvalidOperationException) { }
        shared.Reconcile(used, 4, 3);
        if (used[0] != 0 || used[1] != 4 || used[2] != 0) throw new Exception("Hardware round mismatch");
        decimal[] spent = [1.11m, 0, 0];
        var pool = EcoCapitalWindow.Open(null, 1980, 1980, 3, spent, [2m, 3m, 4m]);
        if (pool.Opening[0] != 1.11m || pool.Remaining(CompanyEquityRound.Angel, spent) != 0.89m)
            throw new Exception("Legacy spending not carried forward");
        pool.Post(new(3, 0, CompanyEquityRound.Angel, 0.89m, false), spent);
        pool.Post(new(4, 2, CompanyEquityRound.Venture, 2.01m, true), spent);
        pool = JsonSerializer.Deserialize<EcoCapitalWindow>(JsonSerializer.Serialize(pool));
        pool.Reconcile(spent, 4, 2);
        if (pool.Remaining(CompanyEquityRound.Venture, spent) != 0.99m) throw new Exception("Venture cents");
        try { pool.Post(new(4, 1, CompanyEquityRound.Angel, 0.01m, true), spent); throw new Exception("Overspend"); }
        catch (InvalidOperationException) { }
        pool = EcoCapitalWindow.Open(pool, 1980, 1980, 6, spent, [2m, 1m, 4m]);
        if (pool.Remaining(CompanyEquityRound.Venture, spent) != 0) throw new Exception("Contraction");
        pool.Reconcile(spent, 6, 2);
        Reject(() => pool.Reconcile([2m, 2m, 0m], 6, 2));
        pool.Draws.Add(pool.Draws[1]);
        Reject(() => pool.Reconcile([2m, 4.02m, 0m], 6, 2));
        pool.Draws.RemoveAt(2);
        pool = EcoCapitalWindow.Open(pool, 1980, 1980, 12, spent, [2m, 4m, 4m]);
        pool.Post(new(13, 3, CompanyEquityRound.Venture, 1.99m, true), spent);
        pool.Reconcile(spent, 13, 3);
        pool = EcoCapitalWindow.Open(pool, 1980, 1981, 15, spent, [2m, 4m, 4m]);
        if (pool.Draws.Count != 0 || spent[0] != 0 || spent[1] != 0 || pool.Opening[1] != 0)
            throw new Exception("Annual capital rollover");
        pool.Reconcile(spent, 15, 3);
        var book = new CompanyFundingBook { LastClosedMonth = 0, PoolOpeningMonth = 0, PoolBudget = 10,
            PoolCommitted = 3.33m, AnnualCommitments = new() { [0] = 3.33m } };
        book.Awards[0] = new() { Application = new(0, CompanyFundingKind.IndustrySubsidy, "test", 0, 0),
            PaidMilestones = 1, Paid = 1.33m, Amount = 3.33m };
        book.ValidateCapital(0);
        book.Awards[0].Paid += 0.01m;
        Reject(() => book.ValidateCapital(0));
        book.Awards.Clear();
        book.ValidateCapital(1);
        book.PoolCommitted -= 0.01m;
        Reject(() => book.ValidateCapital(1));
    }
}
