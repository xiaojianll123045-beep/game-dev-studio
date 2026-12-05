#if DEBUG
using System;
using System.Linq;
using System.Text.Json.Nodes;
using Godot;

public partial class GameSalesSmoke
{
    private void CheckSalesAttention(GameManager gm, Action closeSales, Func<JsonObject> save, Action<JsonObject> load)
    {
        var dev = Services.GameDevManager;
        dev.Projects.Clear();
        dev.CompletedProjects.Clear();
        dev.InvalidateAudienceProfile();
        gm.GameMonth = 120;
        const GameGenre genre = GameGenre.RAC;
        var empty = save();
        GameProject Launch(int index, float price = 45)
        {
            var p = dev.CreateProject(true, "Attention " + index, genre, GameTheme.Modern, Platform.PC,
                8, MarketingStrategy.Hype, 0, scale: .5f, customPrice: price);
            p.GraphicsScore = p.GameplayScore = p.AudioScore = p.StoryScore = p.NetworkScore = p.StabilityScore = 85;
            p.DevProgress = 1;
            p.Phase = DevPhase.ReadyToRelease;
            Check(dev.TryApplyPlaytest(p, PlaytestChoice.Keep) && dev.TryLaunchProject(p) == null && p.IsReleased, "normal storefront launch");
            return p;
        }
        var expensive = Launch(1, 500);
        load(empty);
        var first = Launch(1);
        Near(Factor(first, "base"), Factor(expensive, "base"), "price-independent discovery");
        Near(Factor(first, "marketing"), Factor(expensive, "marketing"), "price-independent campaign visibility");
        Check(first.ReleaseReviewScore > expensive.ReleaseReviewScore && Factor(first, "price") > Factor(expensive, "price") && first.Sales > expensive.Sales,
            "regular price still affects the public review and paid orders");
        GD.Print($"SALES CASE identical work at 45 / 500: discovery {Factor(first, "base"):F1} / {Factor(expensive, "base"):F1}, checkout {Factor(first, "price"):F3} / {Factor(expensive, "price"):F3}");

        var originalReceipt = first.Market.Receipts.Single();
        double allocated = 0, previous = 2;
        const int launches = 12;
        for (int i = 1; i <= launches; ++i)
        {
            var p = i == 1 ? first : Launch(i);
            var r = p.Market.Receipts.Single();
            double totalShare = 5d * i / (4 + i);
            Near(r.Competition, totalShare - allocated, "marginal share of the launch audience", 1e-12);
            Check(r.Rivals == i - 1 && r.Competition < previous, $"strictly declining launch attention at {i}");
            double solo = p.Market.Demand * r.Share * r.Season * r.Editions * r.Promotion * r.Generation * r.SocialReach;
            Near(r.Units, Math.Round(solo * (totalShare - allocated)), "booked marginal orders", 0);
            previous = r.Competition;
            allocated += r.Competition;
        }
        closeSales();
        Check(first.Market.Receipts.Single() == originalReceipt && dev.Projects.All(p => p.MonthsOnMarket == 1), "later releases and month close leave prior cash booked once");
        GD.Print($"SALES CASE {launches} same-month launches: total {allocated:F4} standalone launch audiences; #9 {dev.Projects[8].Market.Receipts[0].Competition:F4}, #10 {dev.Projects[9].Market.Receipts[0].Competition:F4}, #12 {previous:F4}");

        var last = dev.Projects.Last();
        var launch = last.Market.Receipts.Single();
        Near(launch.DeferredShare, launch.Share * (1 - launch.Competition) / 3, "only part of displaced browsing is carried", 1e-12);
        var crowded = save();
        gm.GameMonth++;
        closeSales();
        var tail = last.Market.Receipts.Last();
        double regular = GameDevManager.LifecycleShare(last, 1);
        Near(tail.Share, regular + launch.DeferredShare, "one next-month purchase opportunity", 1e-12);
        Near(tail.DeferredShare, regular * (1 - tail.Competition) / 3, "returning shoppers are never requeued", 1e-12);
        var cash = gm.ResMgr.Money;
        load(crowded);
        dev.Projects.Reverse();
        gm.GameMonth++;
        closeSales();
        var restored = dev.Projects.Single(p => p.Name == last.Name);
        Check(restored.Market.Receipts.Last() == tail && gm.ResMgr.Money == cash, "save/load and reverse monthly booking order preserve the receipt and cash");
        closeSales();
        Check(restored.Market.Receipts.Count == 2 && gm.ResMgr.Money == cash, "returning buyers only book once");

        var old = crowded.DeepClone().AsObject();
        foreach (var row in old["modData"]["core.gameSales.v1"].AsArray())
            foreach (var r in row["Market"]["Receipts"].AsArray()) r.AsObject().Remove("DeferredShare");
        load(old);
        last = dev.Projects.Last();
        Check(last.Market.Receipts.Single().DeferredShare == 0 && last.Sales == launch.Units, "old receipts keep booked units and have no waiting buyers");
        gm.GameMonth++;
        closeSales();
        Near(last.Market.Receipts.Last().Share, regular, "old receipt cannot create deferred buyers", 1e-12);
        Check(last.Market.Receipts.Last().Units < tail.Units, "deferred browsing increased actual paid orders");

        var probe = new GameProject { Genre = genre, Platform = Platform.PC, OriginalReleaseMonth = gm.GameMonth + 5 };
        GameSalesReceipt Quote() => dev.QuoteSalesMonth(probe, new GameSalesAccount { Demand = 100_000 }, 0, probe.OriginalReleaseMonth);
        var older = Quote();
        Check(older.Rivals == launches && older.Competition < 1 && older.Units > 0, "older titles still sell alongside a newcomer");
        probe.Platform = Platform.Mobile;
        var mobile = Quote();
        Check(mobile.Rivals == launches && mobile.Competition > older.Competition && mobile.Units > older.Units, "only the overlapping platform audience competes");
        foreach (var p in dev.Projects) p.MonthsOnMarket = p.SalesLifetimeMonths;
        Check(Quote() is { Rivals: 0, Competition: 1 }, "expired catalogue releases stop competing");
        var studio = gm.GetNode<CompetitorAI>("CompetitorAI").Studios.First(s => s.IsOperating);
        double before = 1;
        for (int i = 1; i <= 20; ++i)
        {
            studio.Releases.Add(new() { Genre = genre, Score = 95, ReleaseMonth = probe.OriginalReleaseMonth });
            var r = Quote();
            Check(r.Rivals == i && r.Competition < before, $"AI release {i} still changes competition");
            before = r.Competition;
        }
        studio.Releases.Add(new() { Genre = genre, ReleaseMonth = probe.OriginalReleaseMonth + 13 });
        studio.Releases.Add(new() { Genre = GameGenre.FPS, ReleaseMonth = probe.OriginalReleaseMonth });
        Check(Quote().Rivals == 20, "future and different-genre releases do not take attention");
        probe.OriginalReleaseMonth += 3;
        var fading = Quote();
        Check(fading.Rivals == 20 && fading.Competition > before && fading.Competition < 1, "AI releases still compete after the third month");
        probe.OriginalReleaseMonth += 9;
        Check(Quote() is { Rivals: 0, Competition: 1 }, "external release visibility expires");
        GD.Print($"SALES CASE tail share {regular:F5} + {launch.DeferredShare:F5}; paid copies {tail.Units}; older catalogue PC {older.Competition:F4}, mobile {mobile.Competition:F4}; 20 AI rivals {before:F4}");
    }
}
#endif
