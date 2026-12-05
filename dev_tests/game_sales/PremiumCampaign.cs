#if DEBUG
using System;
using System.Linq;
using Godot;

// Freeze production quality and market conditions so price, discovery and cash are comparable across builds.
internal static class PremiumCampaign
{
    internal static void Run(GameManager gm, string scenario)
    {
        var (quality, scale, price, budget, hype, wage, forecasts) = scenario switch
        {
            "weak" => (40, .25f, 20, 0, 0, 0, 0),
            "ordinary" => (70, .5f, 35, 20_000, 14, 10_000, 0),
            "hit" => (95, 1f, 60, 240_000, 56, 20_000, 1),
            "forecast" => (95, 1f, 60, 240_000, 56, 20_000, 12),
            "overpriced" => (70, .5f, 1_000_000, 20_000, 14, 10_000, 0),
            _ => throw new ArgumentException(scenario)
        };
        var dev = Services.GameDevManager;
        var fans = Services.FanManager;
        var ops = gm.GetNode<LiveOpsSystem>("LiveOpsSystem");
        var res = gm.ResMgr;
        var random = new Random(20261205);
        gm.GetNode<CompetitorAI>("CompetitorAI").Studios.Clear();
        res.Money = 500_000;
        long fees = 0;
        float atThird = 0;
        for (int month = 0; month < 59; month++)
        {
            gm.GameMonth = month;
            gm.BillStudioWages(wage);
            gm.BillStudioRent(1500);
            if (month < 24 && month % 8 == 0 && budget > 0)
            {
                if (!res.SpendMoney(budget, "project_marketing")) throw new Exception("Unfunded production plan");
                fees += budget;
            }
            if (month is 7 or 15 or 23)
            {
                var p = new GameProject { Name = $"Premium-{month}", Genre = GameGenre.RPG,
                    Theme = new[] { GameTheme.Fantasy, GameTheme.Modern, GameTheme.Space }[month / 8],
                    Platform = Platform.PC, Scale = scale, SuggestedPrice = price, MarketingBudget = budget,
                    TrackedMarketingSpend = budget, MarketingHype = hype, DevelopmentCost = wage * 8,
                    GraphicsScore = quality, GameplayScore = quality, StoryScore = quality, AudioScore = quality, StabilityScore = quality };
                double fair = GameDevManager.FairPrice(p, quality);
                p.FinalScore = quality + GameDevManager.PriceReviewAdjustment(quality, price, fair);
                p.PublishedReviewScore = (int)p.FinalScore;
                gm.WindInsurances.Clear();
                for (int i = 0; i < forecasts; i++) gm.WindInsurances.Add(new() { GenreOrTheme = p.Genre.ToString(), MonthsLeft = 12, SalesBonus = .05f });
                int novelty = 2000 + random.Next(5000);
                dev.Projects.Add(p);
                int earnedNovelty = dev.OpenGameMarket(p, novelty, fans, null, fair);
                fans.OnGameReleased(p);
                fans.ChangeFans(casual: earnedNovelty);
                p.IsReleased = true;
                dev.CompletedProjects.Add(p);
                ops.InitGameMetrics(p);
            }
            dev.ProcessMonthlySales();
            ops.MonthlyUpdate();
            fans.MonthlyUpdate();
            if (month == 23) atThird = res.Money;
        }
        var titles = dev.CompletedProjects;
        long store = (long)titles.Sum(p => p.MonthlySalesHistory.Sum(x => (double)x));
        long live = (long)res.Cashbook.Where(e => e.Category == "liveops").Sum(e => (double)e.Amount);
        long costs = fees + (wage + 1500L) * 59;
        GD.Print($"PREMIUM {scenario} seed=20261205 launch={string.Join(",", titles.Select(p => p.Market.Receipts[0].Units))} copies={titles.Sum(p => p.Sales)} store={store} live={live} costs={costs} cashAtThird={atThird:F0} final={res.Money:F0} arrears={gm.SeniorDue:F0}");
        if (live != 0 || atThird >= 100_000_000) throw new Exception("Premium campaign generated unearned cash");
        if (scenario == "weak" && titles[0].Sales > 2_000 || scenario == "ordinary" && titles.Sum(p => p.Sales) > 40_000 ||
            (scenario is "hit" or "forecast") && store < 5_000_000 || scenario == "overpriced" && store > 0)
            throw new Exception("Unexpected conversion under controlled conditions");
        if (titles.Count != 3 || titles.Any(p => p.Market.Receipts.Count != 36)) throw new Exception("Missing or repeated sales month");
        if (Math.Abs(res.Money - gm.SeniorDue - (500_000d + store + live - costs)) > 1000) throw new Exception("Cash and accounts payable did not reconcile");
    }
}
#endif
