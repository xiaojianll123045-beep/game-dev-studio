#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class ReleaseEventSmoke
{
    private const string BuyBug = "ach_buy_bug_get_game";
    private const int Million = 1_000_000;

    private static void RunBuyBugAchievement(string awardCase, GameManager gm, GameDevManager dev,
        Func<string, bool, int, float, GameProject> launch, Action offerReorder,
        Func<GameManager.StudioEventOption> readReorder, Action suppressOffers, int retailCopies)
    {
        Check(!SteamManager.Initialized, "use an offline test snapshot");
        Check(AchievementV231SteamIds.ApiName(BuyBug) == "1003" && AchievementV231Progress.IsKnown(BuyBug),
            "authoritative Steam API name and account achievement ID");
        var account = gm.GetNode<AchievementManager>("AchievementManager");
        var awards = ((IndustryCampaignData)typeof(GameManager).GetProperty("Industry", Hidden).GetValue(gm)).AwardEvidence;
        Check(gm.OpeningAchievementsAllowed && !AchievementV231Progress.IsUnlocked(BuyBug) && !awards.ContainsKey(BuyBug),
            "start with a fresh, eligible account");
        suppressOffers();

        void Locked(string step) => Check(!AchievementV231Progress.IsUnlocked(BuyBug) &&
            !account.Unlocked.Contains(BuyBug) && !awards.ContainsKey(BuyBug), step);

        GameProject winner;
        switch (awardCase)
        {
            case "--buy-bug=launch":
                // Increase launch demand at the storefront policy seam. ReleaseGameDirect still has to
                // quote and book actual orders before its achievement callback can see them.
                var hooks = GameplayInterceptors.Active;
                var token = hooks.Register(GameplayInterceptors.Sales, "after",
                    Callable.From((string _, Godot.Collections.Dictionary args, Variant value) =>
                        args["factor"].AsString() == "marketing" ? (Variant)1000 : value));
                var monthlyToken = hooks.Register("game.monthly_demand", "after",
                    Callable.From((string _, Godot.Collections.Dictionary args, Variant value) => (Variant)10));
                Check(token != 0 && monthlyToken != 0, "launch demand setup");
                try { winner = launch("Defective day-one hit", false, 40, 39); }
                finally { hooks.Remove(token); hooks.Remove(monthlyToken); }
                var opening = winner.Market.Receipts.Single();
                Check(opening.Age == 0 && opening.Month == gm.GameMonth && opening.Units == winner.Sales &&
                    opening.Units >= Million && winner.Market.RegionalReceipts.Count == 0, "million units genuinely booked at launch");
                break;
            case "--buy-bug=monthly":
                void CloseSales(params (GameProject Title, int GrossOrders)[] targets)
                {
                    gm.GameMonth++;
                    foreach (var (title, gross) in targets)
                    {
                        // Calibrate only forecast demand, using the real quote's pre-rounding order count.
                        title.Market.Demand = Million;
                        double forecast = dev.QuoteSalesMonth(title, title.Market, title.MonthsOnMarket, gm.GameMonth).Audit.Orders;
                        Check(forecast > 0, "calibratable demand for " + title.Name);
                        title.Market.Demand *= gross / forecast;
                    }
                    dev.ProcessMonthlySales();
                    foreach (var (title, gross) in targets)
                    {
                        var row = title.Market.Receipts.Last();
                        Check(row.Month == gm.GameMonth && row.Age >= 1 && row.Units + row.Refunds == gross,
                            "production monthly receipt for " + title.Name);
                        title.Market.Demand = 0;
                    }
                }

                var stable = launch("Stable at the boundary", false, 40, 40);
                var cleaner = launch("Fewer launch bugs", false, 39, 39);
                cleaner.BugCount = 50;
                Check(cleaner.ReleaseEvidence.LaunchBugs == 39, "later bugs leave launch evidence intact");
                var legacy = launch("Unreceipted legacy total", false, 40, 39);
                legacy.SetBookedUnits(Million); // Simulate a legacy total without fabricating a receipt.
                offerReorder();
                winner = launch("Defective long-tail hit", false, 40, 39);
                Check(winner.Sales > 0 && winner.Sales + retailCopies < Million && winner.ReleaseEvidence.LaunchBugs == 40,
                    "defective release starts below threshold");
                int launchSales = winner.Sales;
                winner.Sales = Million + 1; // Legacy event API changes forecast demand after launch.
                Check(winner.Sales == launchSales && winner.Market.Receipts.Single().Units == launchSales && winner.Market.EventDemand > 1,
                    "event demand leaves booked units untouched");
                Locked("demand alone must not earn the award");

                var refunds = GameplayInterceptors.Active;
                long refundHook = refunds.Register("game.refund_rate", "after",
                    Callable.From((string _, Godot.Collections.Dictionary args, Variant value) => (Variant)0.5));
                Check(refundHook != 0, "refund policy setup");
                try { CloseSales((winner, Million), (legacy, 20)); }
                finally { refunds.Remove(refundHook); }
                Check(legacy.Sales > Million && legacy.Market.Receipts.Sum(row => row.Units) < Million,
                    "legacy total exceeds threshold without corresponding receipts");
                var refunded = winner.Market.Receipts.Last();
                Check(refunded.Refunds == Million / 2 && refunded.Units == Million / 2 && winner.Sales == launchSales + refunded.Units,
                    "gross orders reach a million while net units stay below it");
                Locked("refunds and unreceipted totals must not earn the award");

                CloseSales((stable, Million - stable.Sales), (cleaner, Million - cleaner.Sales));
                Check(stable.Sales == Million && cleaner.Sales == Million, "both defect controls reached real net sales threshold");
                Locked("launch bug count and strict stability threshold both apply");

                var reorder = readReorder();
                int priorSales = winner.Sales;
                Check(reorder.Apply() && !reorder.Apply() && winner.Sales == priorSales + retailCopies &&
                    winner.Market.RegionalReceipts.Single().Units == retailCopies, "real retail choice posts a single supplemental receipt");
                winner.FixBugs(winner.BugCount);
                Check(winner.BugCount == 0 && winner.ReleaseEvidence.LaunchBugs == 40, "post-release fix preserves launch defect evidence");
                CloseSales((winner, Million - winner.Sales - 1));
                Check(winner.Sales == Million - 1, "exactly one net copy short");
                Locked("one copy short must not earn the award");
                CloseSales((winner, 1));
                Check(winner.Sales == Million && winner.Market.Receipts.Sum(row => row.Units) == Million - retailCopies,
                    "regular and supplemental net receipts together reach exactly one million");
                break;
            default:
                throw new InvalidOperationException("Unknown achievement case " + awardCase);
        }

        Check(AchievementV231Progress.IsUnlocked(BuyBug) && account.Unlocked.Contains(BuyBug), "release settlement earns the account achievement");
        var evidence = awards[BuyBug];
        Check(evidence.Subject == winner.Name && evidence.Month == gm.GameMonth &&
            evidence.Facts.Single(fact => fact.Key == "blueprint.bugs").Value == 40 &&
            evidence.Facts.Single(fact => fact.Key == "ui.sales").Value == winner.Sales, "career award records launch bugs and booked net units");
        using var profile = JsonDocument.Parse(FileAccess.GetFileAsString("user://player_profile.json"));
        Check(profile.RootElement.GetProperty("achievement_v231").GetProperty("unlocked").EnumerateArray()
            .Count(item => item.GetString() == BuyBug) == 1, "account profile persists exactly one award");
        GD.Print($"RELEASE ACHIEVEMENT PASS {awardCase} steam=1003 units={winner.Sales} launch_bugs=40");
    }
}
#endif
