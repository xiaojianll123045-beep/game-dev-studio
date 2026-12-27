#if DEBUG
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using WorldEconomy;

public partial class BubbleProbe : Node
{
    private const ulong Seed = 198001;

    public override async void _Ready()
    {
        var tree = GetTree();
        try
        {
            var profile = CheckProfile();
            GlobalSettings.EnsureLoaded();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.MultiplayerCareerSaves = false;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            GlobalSettings.TutorialCompleted = true;
            GD.Seed(Seed);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(Seed);
            game.SetCareerOpening(1980, "AU", WorldOpening.For(1980).Area("AU").StandardCash, "AUS");
            game.Founder.HasCreated = true;
            game.Founder.CompanyName = "Bubble Cycle Probe";
            game.Paused = true;
            GD.Print($"BUBBLE START seed={Seed} user={profile} mvid={typeof(GameManager).Module.ModuleVersionId}");
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            tree.Root.AddChild(game);
            tree.CurrentScene = game;
            for (int frame = 0; frame < 300 && (game.Engines.Count == 0 || game.AnnualHistory == null); frame++)
                await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            game.SetStudioClockPaused(true);
            game.SetProcess(false);
            game.CloseAll();
            game.RunBubbleProbe();
            GD.Print("BUBBLE PASS");
            tree.Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr($"BUBBLE FAIL {error}");
            tree.Quit(1);
        }
    }

    private static string CheckProfile()
    {
        string expected = System.Environment.GetEnvironmentVariable("GDT_BUBBLE_PROFILE");
        Require(!string.IsNullOrWhiteSpace(expected) && OS.GetEnvironment("GDT_QA_NO_STEAM") == "1",
            "Set GDT_BUBBLE_PROFILE and GDT_QA_NO_STEAM before starting the probe.");
        string actual = Path.GetFullPath(OS.GetUserDataDir());
        string scope = Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot/era-release/profile"));
        string profile = Path.GetFullPath(expected);
        Require((IsBelow(profile, scope) || string.Equals(profile, scope, StringComparison.OrdinalIgnoreCase)) &&
            IsBelow(actual, profile), "The Godot user directory must be inside res://.godot/era-release/profile.");
        return actual;
    }

    private static bool IsBelow(string path, string parent) => path.StartsWith(
        Path.TrimEndingDirectorySeparator(parent) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    internal static void Report(FormattableString message) => GD.Print(message.ToString(CultureInfo.InvariantCulture));
}

public partial class GameManager
{
    private const long BubbleProbeAdFee = 80_000;
    private const int BubbleProbeOrders = 8;
    private const string BubbleProbeHitId = "d23201c1d9ea4e2ebbd5fe9899170001";

    internal void RunBubbleProbe()
    {
        BubbleProbe.Require(GameMonth == 0 && Kernel.Month == 0 && AnnualHistory != null && HasIndustryCampaign && HasStudioClock,
            "Expected a fresh formal career with the production world and clock running.");
        var genre = EraGenres().First();
        BubbleProbeCheckFollowOn(genre);
        BubbleProbeCheckAdsAndCapital(genre);
        BubbleProbeCheckAdvisor(genre);
    }

    private void BubbleProbeCheckAdvisor(GameGenre genre)
    {
        while (GameMonth < 8) BubbleProbeClose();
        int month = GameMonth;
        var baseline = ReadAdvisorMarketAccounts(month).SingleOrDefault(row => row.Genre == genre);
        const long cost = 1_000_000;
        const int cash = 20_000;
        for (int i = 0; i < 2; i++)
        {
            var game = AddBubbleProbeRelease(genre, $"{0xf100UL:x16}{i + 1:x16}", $"Probe Advisor Ledger {i}", 500);
            game.DevelopmentCost = cost;
            game.Revenue = cash;
            game.OriginalReleaseMonth = month - 6;
            game.Market.LastMonth = month - 6;
            game.Market.Posted = new() { CashReceived = cash };
            game.Market.Receipts[0] = game.Market.Receipts[0] with { Month = month - 6, Net = cash };
        }
        var totals = ReadAdvisorMarketAccounts(month).Single(row => row.Genre == genre);
        var card = BuildRailAdvisor();
        BubbleProbe.Require(totals.Titles == (baseline?.Titles ?? 0) + 2 &&
            totals.UnrecoveredTitles == (baseline?.UnrecoveredTitles ?? 0) + 2 &&
            totals.Investment - (baseline?.Investment ?? 0) == 2 * cost &&
            totals.NetReceipts - (baseline?.NetReceipts ?? 0) == 2 * cash &&
            totals.Profit - (baseline?.Profit ?? 0) == 2 * (cash - cost),
            "The player advisor did not aggregate the two settled title investments and cash receipts.");
        BubbleProbe.Require(new AdvisorGenreAccount(genre, 4, 3, 1000, 995).ShowsRisk &&
            !new AdvisorGenreAccount(genre, 4, 3, 1000, 995).WarrantsAlert(1000) &&
            !new AdvisorGenreAccount(genre, 4, 3, 1000, 100).WarrantsAlert(100000) &&
            new AdvisorGenreAccount(genre, 4, 3, 1000, 100).WarrantsAlert(1000), "Loss scale filtering failed");
        if (totals.WarrantsAlert(ReadAdvisorMarketAccounts(month).Sum(row => row.Investment)))
            BubbleProbe.Require(card is { Decision: false, Kind: "advisor" } && card.Valid(),
                "The completed loss evidence did not produce an actionable player advisor card.");
        BubbleProbe.Require(ReadAdvisorMarketAccounts(month + 1).Length == 0, "The advisor read an unsettled month.");
        BubbleProbe.Report($"BUBBLE ADVISOR month={month} genre={genre} titles={totals.Titles} unrecovered={totals.UnrecoveredTitles} investment={totals.Investment:F0} receipts={totals.NetReceipts:F0} profit={totals.Profit:F0} card={card != null}");
    }

    private void BubbleProbeClose()
    {
        int before = GameMonth;
        CloseIndustryHeadlessMonth();
        BubbleProbe.Require(GameMonth == before + 1 && Kernel.Month == GameMonth && !IndustryKernelHalted && !_gameOver,
            $"Production career did not complete month {before + 1}.");
    }

    private void BubbleProbeCheckFollowOn(GameGenre genre)
    {
        const string title = "Probe Breakout";
        BubbleProbeClose(); // Leave month zero for opening state rather than completed market receipts.
        int launchMonth = GameMonth;
        var hit = AddBubbleProbeRelease(genre, BubbleProbeHitId, title, 2_000_000);
        var comparison = AddBubbleProbeRelease(EraGenres().First(other => other != genre),
            "d23201c1d9ea4e2ebbd5fe9899170003", "Probe Ordinary Launch", 5_000);
        int before = _competitor.CountBubbleProbeProposals(genre);
        // Supply a launch cohort that has already settled, without setting public evidence or AI decisions.
        int deadline = launchMonth + GameReleaseDisclosureDelay + 3;
        while (GameMonth < deadline)
        {
            int age = GameMonth - launchMonth;
            if (age is 0 or 1)
            {
                int units = age == 0 ? 1_000_000 : 500_000;
                hit.Market.Receipts.Add(hit.Market.Receipts[0] with {
                    Month = GameMonth + 1, Age = age + 1, Units = units, Net = units * 30f, Gross = units * 40d
                });
                comparison.Market.Receipts.Add(comparison.Market.Receipts[0] with { Month = GameMonth + 1, Age = age + 1 });
            }
            BubbleProbeClose();
            int month = GameMonth;
            if (month < launchMonth + GameReleaseDisclosureDelay)
                BubbleProbe.Require(!ObserveCompetitorGameReleases(GameMonth).Any(r => r.WorkId == BubbleProbeHitId),
                    $"M{month}: release reporting leaked the breakout before disclosure.");
            var publicSample = ReadGenreObservations().FirstOrDefault(row => row.Genre == genre.ToString());
            if (month < launchMonth + GameReleaseDisclosureDelay + 2)
                BubbleProbe.Require(publicSample?.LeadingTitle != title, $"M{month}: unpublished receipts reached the public chart.");
            if (publicSample?.LeadingTitle != title) continue;
            BubbleProbe.Require(publicSample.SampledReleases > 0 && publicSample.LeadingLaunchUnits == 3_500_000,
                $"M{month}: public launch sample disagrees with booked units.");
            int after = _competitor.CountBubbleProbeProposals(genre);
            BubbleProbe.Require(after > before && after < CompetitorAI.BubbleProbeProposalCount,
                "Rival proposal selection did not respond to public sales, or crowded out every other genre.");
            BubbleProbe.Report($"BUBBLE FOLLOW month={month} genre={genre} publicWorks={publicSample.RecentReleases} sampled={publicSample.SampledReleases} leaderUnits={publicSample.LeadingLaunchUnits} seedPairs={CompetitorAI.BubbleProbeProposalCount} picksBefore={before} picksAfter={after}");
            return;
        }
        throw new InvalidOperationException("The production monthly report did not publish the settled breakout.");
    }

    private GameProject AddBubbleProbeRelease(GameGenre genre, string id, string title, int units)
    {
        var project = new GameProject {
            Name = title, DesktopId = id, Genre = genre, IsReleased = true, Phase = DevPhase.Released,
            Platform = Platform.PC, OriginalReleaseMonth = GameMonth, PriceModel = PriceModel.BuyToPlay,
            FinalScore = units >= 1_000_000 ? 96 : 60,
            Market = new GameSalesAccount { UnitValue = 40, ReferencePrice = 40, BaseReferencePrice = 40, LastMonth = GameMonth }
        };
        project.SetBookedUnits(units);
        project.Market.Receipts.Add(new(GameMonth, 0, 1, 1, 1, 0, 1, 1, 1, 1, units, units * 40d, units * 30f, "", 0));
        _devMgr.CompletedProjects.Add(project);
        return project;
    }

    private double BuyBubbleProbeAd(GameProject game)
    {
        var quote = PreviewGameAdvertising(game, GameAdAudience.Automatic, BubbleProbeAdFee);
        BubbleProbe.Require(quote.CanOrder && quote.Month == GameMonth + 1 && quote.EffectiveBudget > 0,
            $"M{GameMonth}: advertisement could not be quoted: {quote.DisabledReason}");
        decimal before = decimal.Parse(_res.ExactCash, CultureInfo.InvariantCulture);
        BubbleProbe.Require(OrderGameAdvertising(game, quote), $"M{GameMonth}: advertisement order was rejected.");
        BubbleProbe.Require(before - decimal.Parse(_res.ExactCash, CultureInfo.InvariantCulture) == BubbleProbeAdFee &&
            _res.Cashbook.Last() is { Category: "marketing", Amount: -BubbleProbeAdFee } &&
            game.Market.RegionAdPlans.Count(plan => plan.Month == quote.Month) == 1,
            $"M{GameMonth}: ad order must post its cash and book a single plan.");
        BubbleProbe.Require(!OrderGameAdvertising(game, quote), $"M{GameMonth}: duplicate advertisement accepted.");
        return quote.EffectiveBudget;
    }

    private void BubbleProbeCheckAdsAndCapital(GameGenre genre)
    {
        // Test endowment buys real orders. It is not an operating receipt for the bidder.
        _res.EarnMoney(3_000_000, "bubble-probe-fixture");
        var supplier = new AIStudio { Name = "Bubble Probe Media Supplier", Money = 1_000_000, FinanceBook = new() };
        const int draw = 100_000;
        long openingEntered = Industry.AdMarket.Entered;
        long openingExited = Industry.AdMarket.Exited;
        double peakPriceFactor = 0;
        int busySlotMonth = -1;
        for (int round = 0; round < 2; round++)
        {
            int paidMonth = GameMonth, slotMonth = GameMonth + 1;
            busySlotMonth = slotMonth;
            var before = AdMarketAt(slotMonth, genre);
            double firstBudget = 0, lastBudget = 0;
            for (int order = 0; order < BubbleProbeOrders; order++)
            {
                string title = $"Probe Advertiser {round}-{order}";
                var game = AddBubbleProbeRelease(genre, $"{round + 1:x16}{order + 1:x16}", title, 1);
                // The post-release fixture only needs to stay active until the real purchase is booked.
                _devMgr.Projects.Add(game);
                lastBudget = BuyBubbleProbeAd(game);
                if (order == 0) firstBudget = lastBudget;
                _devMgr.Projects.Remove(game);
                _devMgr.CompletedProjects.Remove(game);
            }
            var after = AdMarketAt(slotMonth, genre);
            BubbleProbe.Require(after.BookedSlots > before.BookedSlots && after.CostFactor > before.CostFactor &&
                after.Efficiency < before.Efficiency && lastBudget < firstBudget,
                $"M{paidMonth}: paid bookings failed to raise the unit price and reduce later exposure.");
            peakPriceFactor = Math.Max(peakPriceFactor, after.CostFactor);
            BubbleProbe.Report($"BUBBLE AD ORDERS month={paidMonth} orders={BubbleProbeOrders} priceBefore={before.CostFactor:F4} priceAfter={after.CostFactor:F4} booked={after.BookedSlots:F4} firstBudget={firstBudget:F6} lastBudget={lastBudget:F6}");
            BubbleProbeClose();
            BubbleProbe.Require(Industry.AdMarket.LastSettledMonth == paidMonth &&
                Industry.AdMarket.LastRevenue + Industry.AdMarket.LastMediaReceipts >= BubbleProbeOrders * BubbleProbeAdFee,
                $"M{paidMonth}: agency settlement omitted paid player orders.");
            AppendBubbleProbeSupplierStatement(supplier);
        }
        BubbleProbe.Require(Industry.AdMarket.Entered > openingEntered, "Agency supply did not expand after two profitable months.");
        long highCapacity = Industry.AdMarket.ServiceCapacity;
        var funded = StudioCapitalQuote(supplier, draw, GameMonth);
        BubbleProbe.Require(funded.Credit > draw && !funded.Stop, "Profitable supplier fixture does not qualify for credit.");
        for (int i = 0; i < 12 && Industry.AdMarket.Exited == openingExited; i++)
        {
            BubbleProbeClose();
            AppendBubbleProbeSupplierStatement(supplier);
        }
        var quiet = AdMarketAt(GameMonth + 1, genre);
        BubbleProbe.Require(quiet.CostFactor < peakPriceFactor && Industry.AdMarket.Exited > openingExited &&
            Industry.AdMarket.ServiceCapacity < highCapacity,
            "Without player orders, price and agency capacity did not retreat to a viable market.");
        // Same studio, liquidity and maturity. Only the closed operating accounts roll forward.
        var quieter = StudioCapitalQuote(supplier, draw, GameMonth);
        BubbleProbe.Require(quieter.Credit < funded.Credit && quieter.Cap < funded.Cap && quieter.Rate >= funded.Rate,
            "Ordinary underwriting did not reprice the supplier after lower operating earnings.");
        BubbleProbe.Report($"BUBBLE SOFT LANDING month={GameMonth} adPeak={peakPriceFactor:F4} adNow={quiet.CostFactor:F4} capacityPeak={highCapacity} capacityNow={Industry.AdMarket.ServiceCapacity} capBefore={funded.Cap:F2} capAfter={quieter.Cap:F2} creditBefore={funded.Credit:F2} creditAfter={quieter.Credit:F2} rateBefore={funded.Rate:F4} rateAfter={quieter.Rate:F4} lendingStopped={quieter.Stop}");
        int quietSlotMonth = GameMonth + 1;
        var check = AddBubbleProbeRelease(genre, "d23201c1d9ea4e2ebbd5fe9899170002", "Probe Quiet Advertiser", 1);
        _devMgr.Projects.Add(check);
        BuyBubbleProbeAd(check);
        _devMgr.Projects.Remove(check);
        _devMgr.CompletedProjects.Remove(check);
        BubbleProbeClose();
        BubbleProbeClose();
        var busyPrice = SettledAdUnitPrice(busySlotMonth, genre);
        var quietPrice = SettledAdUnitPrice(quietSlotMonth, genre);
        BubbleProbe.Require(busyPrice.HasValue && quietPrice.HasValue && quietPrice.Value < busyPrice.Value,
            "Same-genre settled ad placement price did not fall under lower demand.");
        BubbleProbe.Report($"BUBBLE AD TRANSACTIONS busyMonth={busySlotMonth} busyPrice={busyPrice:F2} quietMonth={quietSlotMonth} quietPrice={quietPrice:F2}");
    }

    private void AppendBubbleProbeSupplierStatement(AIStudio supplier)
    {
        // The advertising sector reports market-wide cash, while underwriting reads a company book.
        // Feed the observed receipt/cost pairs to a representative applicant with fixed cash.
        var market = Industry.AdMarket;
        var row = supplier.FinanceBook.Period(GameMonth);
        row.Post(StudioCashKind.Sale, "probe-actual-ad-market", (double)market.LastRevenue);
        row.Post(StudioCashKind.Expense, "probe-actual-agency-cost", -(double)market.LastFixedCost);
        BubbleProbe.Report($"BUBBLE AD CLOSE month={market.LastSettledMonth} commission={market.LastRevenue:F0} media={market.LastMediaReceipts:F0} fixedCost={market.LastFixedCost:F0} capacity={market.ServiceCapacity} entered={market.Entered} exited={market.Exited}");
    }
}

public partial class CompetitorAI
{
    internal const int BubbleProbeProposalCount = 256;

    internal int CountBubbleProbeProposals(GameGenre genre)
    {
        var eligibility = new StudioTitleEligibility(_gm);
        var replay = new StudioTitleEligibility(_gm);
        BubbleProbe.Require(eligibility.BuiltPools == 0 && eligibility.PoolSeed(0) != eligibility.PoolSeed(1), "distinct deferred pools");
        var coverage = new HashSet<GameGenre>();
        int influenced = 0;
        var counts = new Dictionary<(GameGenre, GameTheme), int>();
        int picked = 0;
        for (ulong seed = 1; seed <= BubbleProbeProposalCount; seed++)
        {
            using var rng = new RandomNumberGenerator { Seed = seed };
            var proposal = default(AIStudio.AIGameRelease);
            int duration = 9;
            BubbleProbe.Require(eligibility.TrySelectConcept(rng, AIStrategy.Balanced, null, counts, ref proposal, ref duration, out _),
                "The production concept planner had no eligible genres or themes.");
            if (proposal.Genre == genre) picked++;
            coverage.Add(proposal.Genre);
            if (seed == 1) BubbleProbe.Require(eligibility.BuiltPools == 1, "unused pool built early");
            rng.Seed = seed;
            var copy = default(AIStudio.AIGameRelease);
            BubbleProbe.Require(replay.TrySelectConcept(rng, AIStrategy.Balanced, null, counts, ref copy, ref duration, out _) &&
                proposal.Genre == copy.Genre && proposal.Theme == copy.Theme, "pool replay mismatch");
            rng.Seed = seed;
            if (replay.TrySelectConcept(rng, AIStrategy.Balanced, genre, counts, ref copy, ref duration, out _) && copy.Genre == genre) influenced++;
        }
        BubbleProbe.Require(eligibility.BuiltPools == 2 && coverage.Count > 1 && influenced > picked, "pool coverage or player signal");
        GD.Print($"POOL PASS genres={coverage.Count}/{_gm.EraGenres().Length} ordinary={picked} visible={influenced}");
        return picked;
    }
}
#endif
