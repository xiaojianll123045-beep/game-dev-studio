#if DEBUG
using System;
using System.Linq;

public partial class GameManager
{
    internal void VerifyF13ComponentKitRegression()
    {
        static void Check(bool ok, string scenario) { if (!ok) throw new InvalidOperationException(scenario); }
        const int month = 2;
        var plan = new FixF13Components();
        static bool Fits(StudioWallet cash, int count) =>
            FixF13ComponentKitPlan.Preflight(cash, 0, count * 6d, count * 7.2, out bool blocked) && !blocked;
        Check(FixF13ComponentKitPlan.LargestTarget(Math.Min(230649, 240), n => Fits(new(5190.43f, 0), n)) == 240, "NA/243 R28 capacity reference");
        Check(FixF13ComponentKitPlan.LargestTarget(Math.Min(206819, 160), n => Fits(new(49638.38f, 0), n)) == 160, "EU/173 R28 capacity reference");
        Check(FixF13ComponentKitPlan.MonthlyGap(10, 0, true, month, 3, [new(true, 10, 3, 1, 0)]) == 7, "Contract expires before the third prefix");
        Check(FixF13ComponentKitPlan.MonthlyGap(10, 0, true, month, 3, [new(true, 30, 4, 1, 0)]) == 10, "Later receipt cannot cover first prefix");
        Check(FixF13ComponentKitPlan.MonthlyGap(10, 10, true, month, 3, [new(true, 10, 2, 1, 0)]) == 7, "Already received stock counted once");
        FixF13ComponentContract[] partial = [new(true, 40, 3, 1, 0)];
        var partialSchedule = FixF13ComponentKitPlan.BuildSchedule(100, month, 3, 0, 0, false, partial);
        Check(partialSchedule.SequenceEqual(new[] { 40, 100, 100 }) &&
            FixF13ComponentKitPlan.MonthlyGap(partialSchedule, 0, false, month, partial) == 80,
            "Expiring 40-unit memory commitment limits only its locked month");
        FixF13ComponentContract[] fullFirst = [new(true, 100, 3, 1, 0)];
        var fullSchedule = FixF13ComponentKitPlan.BuildSchedule(100, month, 3, 0, 0, false, fullFirst);
        Check(fullSchedule.SequenceEqual(new[] { 100, 100, 100 }) &&
            FixF13ComponentKitPlan.MonthlyGap(fullSchedule, 0, false, month, fullFirst) == 100,
            "Full first-month commitment gives a full media schedule");
        var usedStock = new FixF13Components { Memory = 100, Media = 100 };
        usedStock.Use(100);
        Check(FixF13ComponentKitPlan.MonthlyGap(100, usedStock.Memory, true, month, 3, []) == 100,
            "Actual consumption must precede contract sizing");
        int postCloseSignatures = 0;
        var complete = FixF13ComponentKitPlan.Once(() => postCloseSignatures++);
        complete(); complete();
        Check(postCloseSignatures == 1, "Sync close and async fallback cannot each sign a kit");
        plan.Contracts.Add(new(true, 10, 3, 3, 60));
        plan.ReceiveContracts(2);
        Check(plan.Memory == 0, "M2 new contract cannot arrive in M2");
        plan.ReceiveContracts(3); plan.ReceiveContracts(3); plan.ReceiveContracts(4); plan.ReceiveContracts(5);
        Check(plan.Memory == 30 && plan.Contracts.Count == 0, "Three deliveries and same-month idempotence");

        static bool OfferBudget(int _, decimal cost) => cost <= 120;
        FixF13ComponentKitPlan.SpotOffer[] offers = [new(10, n => 20 + n * 4), new(100, n => 50 + n * 5)];
        Check(FixF13ComponentKitPlan.FirstPeriodCost(111, 0, offers) == null, "Oversized request is unquoted");
        Check(FixF13ComponentKitPlan.LargestQuotedTarget(101, 0, offers, OfferBudget, OfferBudget) == 12, "Pooled quotes include each supplier fixed charge");
        FixF13ComponentKitPlan.SpotOffer[] split = [new(50, n => n * 2), new(50, n => n * 3)];
        Check(FixF13ComponentKitPlan.FirstPeriodCost(100, 0, split) == 250 &&
            FixF13ComponentKitPlan.FirstPeriodCost(101, 0, split) == null, "Two stations supply 50 each without inflating supply");
        Check(FixF13ComponentKitPlan.FirstPeriodScenarioCost(100, 0, [], split) == 250 &&
            FixF13ComponentKitPlan.FirstPeriodCost(100, 0, []) == null, "Sold-out prices are next-month references only");
        Check(FixF13ComponentKitPlan.LargestQuotedTarget(101, 8, [], OfferBudget, OfferBudget) == 8, "Unavailable spot preserves covered quantity");
        Check(FixF13ComponentKitPlan.LargestQuotedTarget(101, 0, [], OfferBudget, OfferBudget) == 0 &&
            FixF13ComponentKitPlan.LargestQuotedTarget(101, 0, offers, OfferBudget, OfferBudget) == 12, "Next close can retry when supply appears");
        Check(!FixF13ComponentKitPlan.WithinBudget(new(100, 0), 0, 60, 60), "First payment alone is insufficient");
        Check(FixF13ComponentKitPlan.Preflight(new(100_000_000, 0), 0, 16, 1, out bool rounded) && rounded, "Second payment is below float debit precision");
        Check(FixF13ComponentKitPlan.LargestQuotedTarget(10, 10, [], (_, _) => true, (n, _) => n is 4 or 9) == 9, "Nonmonotone debit rule selects largest exact quantity");
        int digitalDebits = 0;
        FixF13ComponentKitPlan.Commit(5, 0, (memory, quantity) => { digitalDebits++; return memory && quantity == 5; });
        Check(digitalDebits == 1, "Digital material commit only pays memory");

        var studio = new AIStudio { Name = "f13-kit-regression", Money = 100 };
        var cashBook = new StudioCashBook { Opening = 100, Month = GameMonth, Origin = "f13-regression", ExpectedWallet = studio.Wallet };
        studio.CashManager = this;
        studio.CashCompany = new CompetitorLegalCompany { CashBook = cashBook };
        var model = new IndustryHardwareProduct { Blueprint = new() { Medium = IndustryMedium.Disc } };
        var components = model.F13Components;
        const string region = "NA";
        var memoryQuote = QuoteComponentContract(model, true, 1, region, studio.Money);
        var mediaQuote = QuoteComponentContract(model, false, 1, region, studio.Money);
        Check(memoryQuote.Allowed && mediaQuote.Allowed && memoryQuote.Months == 3 && mediaQuote.Months == 3 &&
            FixF13ComponentKitPlan.Preflight(studio.Wallet, 0, memoryQuote.Cost, mediaQuote.Cost, out bool blocked) && !blocked,
            "Two real quotes pass joint preflight");
        FixF13ComponentKitPlan.Commit(1, 1, (memory, quantity) =>
            SignComponentContract(model, memory, quantity, region, studio.Money, fee => PayFactory(studio, fee)));
        Check(cashBook.Vouchers.Count == 2 && cashBook.Vouchers[0].Amount == -memoryQuote.Cost &&
            cashBook.Vouchers[1].Amount == -mediaQuote.Cost && components.Contracts.Count == 2,
            "Successful kit records two actual payments and two contracts");
        var paidWallet = studio.Wallet;
        components.ReceiveContracts(GameMonth);
        Check(components.Available == 0, "No early kit receipt in signature month");
        for (int offset = 1; offset <= 3; offset++) components.ReceiveContracts(GameMonth + offset);
        Check(components.Available == 3 && components.Contracts.Count == 0 && studio.Wallet == paidWallet &&
            cashBook.Vouchers.Count == 2, "Three paired arrivals do not debit the wallet again");
    }
}
#endif
