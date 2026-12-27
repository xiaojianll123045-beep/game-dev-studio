#if DEBUG
using Godot;
using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

public partial class JointCareer
{
    private void Diffusion()
    {
        foreach (int start in new[] { 1, 100 })
        {
            TechnologyMarketDiffusion Census(TechnologyMarketDiffusion prior, int month, int count) =>
                TechnologyDiffusion.Observe(prior, month, count, 10_000, true);
            Check(Census(null, start, 0) == null, "empty market deployed");
            var first = Census(null, start, 100);
            Check(first.Stage == TechnologyDiffusionStage.CommercialDeployment && first.FirstDeploymentMonth == start, "first sale");
            var healthy = Census(first, start + 1, 100);
            Check(healthy.Stage == TechnologyDiffusionStage.Adoption, "repeat usage");
            var declining = healthy;
            for (int m = 2; m <= 4; m++)
            {
                healthy = Census(healthy, start + m, 100);
                declining = Census(declining, start + m, 0);
                Check(Census(declining, start + m, 100) == declining, "duplicate observation");
                Check((declining.Stage == TechnologyDiffusionStage.Decline) == (m == 4), "early or missed decline");
            }
            var recovery = Census(declining, start + 5, 35);
            Check(healthy.Stage == TechnologyDiffusionStage.Adoption && recovery.Stage == healthy.Stage, "calendar decay or failed recovery");
            Log("diffusion", new { first, healthy, declining, recovery });
        }
    }

    private void Network()
    {
        var retail = new InternetEconomyMonth(1, [], [new("a", "x", "NA", InternetAccessKind.Internet,
            1000, 1000, .2, 10, 1000, InternetCapacityBottleneck.None, true, 20, 100, 2000, 0)]);
        NetworkInfrastructureMonth Measure(int downloads, bool link = true, bool cache = false)
        {
            var state = new InternetState {
                Networks = [new InternetNetwork("a", "x", "NA", 1000, OpenImplementation:true, AccessLines:1000, RetailLineMbps:10)
                        { CacheStorageGb = cache ? 1024 : 0, CacheThroughputMbps = cache ? 1000 : 0 },
                    new("b", "y", "EU", 1000, OpenImplementation:true, WebService:true)],
                Links = [new("edge", "x", "a", "b", 40, link)] };
            return NetworkInfrastructure.Measure(state, retail, [new("NA", downloads, 0)]);
        }
        var idle = Measure(0).FindProvider("a");
        var cut = Measure(0, false).FindProvider("a");
        var busy = Measure(3600);
        var cached = Measure(3600, cache:true);
        var overloaded = busy.FindProvider("a");
        var hit = cached.FindProvider("a");
        Log("infrastructure", new { idle, cut, overloaded, hit, beforeMbps = busy.Routes.Single().LoadMbps, afterMbps = cached.Routes.Single().LoadMbps });
        Check(cut.InteractiveQuality == 0 && cut.DownloadMbps == 0 && idle.DownloadMbps > 0, "disconnected public route");
        Check(overloaded.Bottleneck == NetworkBottleneck.InternationalGateway && overloaded.DownloadQuality < idle.DownloadQuality,
            "high load did not bottleneck the gateway");
        Check(hit.CacheHitShare is > 0 and <= 1 && hit.DownloadQuality > overloaded.DownloadQuality &&
            cached.Routes.Single().LoadMbps < busy.Routes.Single().LoadMbps, "cache did not relieve the same path");
    }

    private void ObserveDomains()
    {
        var hash = State();
        var draft = game.PreviewConsumerAppeal("NA", GameGenre.ACT, GameTheme.Fantasy, null, 80);
        var free = game.PreviewConsumerAppeal("NA", GameGenre.ACT, GameTheme.Fantasy, 0, 80, true);
        var low = game.PreviewConsumerAppeal("NA", GameGenre.ACT, GameTheme.Fantasy, 8, 80);
        var high = game.PreviewConsumerAppeal("NA", GameGenre.ACT, GameTheme.Fantasy, 1_000, 80);
        Check(low.Bands.Count == 3 && draft.Bands.All(r => r.Reason == "price_unknown") && free.Bands.All(r => r.Reason != "price_unknown"), "price states");
        Check(low.Bands.SequenceEqual(game.PreviewConsumerAppeal("NA", GameGenre.ACT, GameTheme.Fantasy, 8, 80).Bands), "unstable estimate");
        Check(high.Bands.All(r => r.Attraction == null || r.Attraction == 0), "over-budget estimate");
        Log("appeal", new { draft, free, low, high });
        double retained = PlatformEcosystem.MigrationCost(true, 1, false);
        double broken = PlatformEcosystem.MigrationCost(false, 1, false);
        Check(retained < broken && retained > PlatformEcosystem.MigrationCost(true, 0, false), "migration loss");
        var visible = game.ReadPlatformEcosystems();
        var facts = game.ReadPlatformEcosystemFacts().ToDictionary(r => (r.SystemId, r.MajorVersion, r.RegionId));
        foreach (var row in visible)
        {
            var real = facts[(row.SystemId, row.MajorVersion, row.RegionId)];
            Check(row.DriverCoverage is >= 0 and <= 1 && real.InstalledDevices >= 0 && (row.InstalledDevices == null || row.InstalledDevices == real.InstalledDevices), "platform exposure");
        }
        Log("ecosystem", new { retained, broken, rows = visible.Count, hidden = visible.Count(r => r.InstalledDevices == null) });
        var labor = game.GetResearchOrganizationPreview();
        Check(labor.Count > 0, "no organization domains");
        foreach (var d in labor)
        {
            double[] parts = [d.ProductiveHours, d.RoleMismatchHours, d.CoordinationHours, d.TrainingHours, d.ReworkHours, d.DebtHours];
            Check(parts.All(x => x >= 0) && Math.Abs(parts.Sum() - d.ReservedHours) < 1e-6, "unbalanced hours " + d.DomainId);
        }
        Log("hours", labor);
        foreach (var region in new[] { "NA", "EU", "EA", "EM", "AU" })
        {
            var m = game.RegionalMacro(region);
            Check(m.Region == region && m.ClosedMonth <= game.GameMonth && m.NominalWageIndex > 0 && m.RealPurchasingPower > 0 &&
                (m.MatchedItems != 0 || m.Inflation == null), "macro sample " + region);
            Log("regional", m);
        }
        State(hash);
    }

    private async Task ResearchOrder()
    {
        Check(DisplayServer.GetName() != "headless", "rendered order required");
        await Open("order");
        for (int i = 0; i < 16; i++) await Frame();
        if (VisibleControls().Any(c => c.Name == "DeclineTutorial")) await Click("DeclineTutorial");
        string maker = null;
        for (int i = 0; i <= 12; i++)
        {
            maker = game.ObserveMarketCompanies().FirstOrDefault(n => game.QueryPlayerMarketResearch(n).Status == "available");
            if (maker != null) break;
            if (i < 12) await Step(i + 1);
        }
        Check(maker != null, "no eligible private report in first year");
        game.CloseAll(); await Frame();
        await Click("app:industry"); await Click("IndustrySection_market"); await Click("MarketTab_signals");
        await Pick((OptionButton)Target("MarketMaker"), Array.IndexOf(game.ObserveMarketCompanies(), maker));
        var before = State();
        var quote = game.QueryPlayerMarketResearch(maker);
        int month = game.GameMonth;
        float cash = game.ResMgr.Money;
        await Click("MarketOrder"); State(before);
        Check(game.ResMgr.Money == cash && quote.Cost == 30_000 && quote.Available == month + 1, "unexpected prepayment or terms");
        await Click("MarketConfirm");
        var pending = game.QueryPlayerMarketResearch(maker);
        Check(pending.Status == "pending" && game.ResMgr.Money == cash - (float)quote.Cost, "order not debited once");
        var paid = State();
        await Open("pending", Checkpoint("order"), month); State(paid);
        Check(game.OrderPlayerMarketResearch(maker, month) == pending, "duplicate not rejected"); State(paid);
        await Step(month + 1);
        var delivered = game.QueryPlayerMarketResearch(maker);
        Check(delivered.Status != "pending" && delivered.Status != "unavailable", "report did not mature");
        Log("market-order", new { maker, quote, pending, delivered });
    }
}
#endif
