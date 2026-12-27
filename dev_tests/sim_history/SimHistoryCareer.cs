#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

public partial class SimHistoryCareer : Node
{
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            string mode = args[0];
            int seed = int.Parse(args[1]), months = int.Parse(args[2]);
            string home = Path.GetFullPath(args[3]) + Path.DirectorySeparatorChar;
            if (!Path.GetFullPath(OS.GetUserDataDir()).StartsWith(home, StringComparison.OrdinalIgnoreCase))
                throw new Exception("Refusing non-isolated user profile");
            bool resume = mode is "resume" or "legacy" or "idle-load" or "shock-load";
            int year = mode == "late" ? 2000 : mode == "natural" ? 1980 : 1990;
            const string slot = "user://sim-history.json";
            string load = slot;
            if (mode == "legacy")
            {
                // Pre-opening-flag structure. Preserve existing projects, rights and release records.
                using var savedSlot = SaveFileIO.Read(slot);
                var root = JsonObject.Create(savedSlot.RootElement);
                var state = root[TechAvailabilitySave.Key].AsObject();
                if (!state.Remove("OpeningEngineVersions")) throw new Exception("legacy fixture key missing");
                foreach (string key in new[] { "Languages", "Systems" })
                    foreach (var row in state[key].AsArray()) row.AsObject().Remove("Opening");
                load = "user://sim-history-legacy.json";
                File.WriteAllText(ProjectSettings.GlobalizePath(load), root.ToJsonString());
            }
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.NewGame = !resume;
            GlobalSettings.LoadGame = resume;
            GlobalSettings.CustomSavePath = resume ? load : "";
            StudioSaveLibrary.ActivePath = resume ? load : null;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.SetIndustryReplaySeed((ulong)seed);
            if (mode == "shock") GameManager.SimShockScenario();
            if (!resume) game.SetCareerOpening(year, "NA", WorldOpening.For(year).Area("NA").StandardCash);
            game.Founder.HasCreated = !resume;
            game.Paused = true;
            await Frame();
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int i = 0; i < 300 && (!game.HasStudioClock || game.Engines.Count == 0 ||
                game.UiLayer.FindChild("ToggleTime", true, false) == null); i++) await Frame();
            game.Paused = true;
            game.CloseAll();
            if (!game.HasStudioClock || game.CampaignStartYear != year || game.Engines.Count == 0 || resume != (game.GameMonth > 0))
                throw new Exception($"bad career {mode} {game.CampaignStartYear}/{game.GameMonth}");
            GD.Print("SIM_RESULT " + game.SimHistoryRun(mode, seed, months, slot));
            GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr("SIM_FAILURE " + e); GetTree().Quit(1); }
    }
}

public partial class GameManager
{
    private const string SimLang = "LUA";
    private static void SimRequire(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
    }

    internal static void SimShockScenario()
    {
        var source = EconomyHistoryRegistry.First();
        var item = source with { WarningDate = null, WarningSource = null,
            Fact = source.Fact with { Id = "qa_trade_1990", Effective = new DateOnly(1990, 2, 1), DurationMonths = 1,
                Channel = WorldEconomy.Transmission.DeliverableCapacity } };
        SetEconomyScenario(EconomyRules, [item]);
    }

    private void SimStep()
    {
        int month = GameMonth;
        MonthProgress = 0;
        OnMonthEnd();
        SimRequire(GameMonth == month + 1 && Kernel.Month == GameMonth, $"clock stalled {month}");
        var close = Industry.Economy.Published;
        SimRequire(close != null && close.Facts.Length == 0 && close.ExternalIds.Length == 0 &&
            close.Regions.All(r => r.ExternalStressByChannel.All(x => x == 0)), $"external replay {GameMonth}");
    }

    private void SimObservation()
    {
        var firms = _competitor.Studios.Where(s => s.IsOperating).ToArray();
        var titles = firms.SelectMany(s => s.Releases).ToArray();
        SimRequire(firms.All(s => float.IsFinite(s.Money)) && titles.All(t => t.Sales >= 0), "invalid natural state");
        GD.Print("SIM_MONTH " + JsonSerializer.Serialize(new {
            month = GameMonth, firms = firms.Length, cash = firms.Sum(s => (double)s.Money),
            indebted = firms.Count(s => s.Money < 0), games = titles.Length, sales = titles.Sum(t => (long)t.Sales),
            pipeline = _competitor.UpcomingReleases.Count, active = _rivalProductResearch.Active.Count,
            starts = _rivalProductResearch.Active.Where(p => p.StartedMonth == GameMonth).Select(p => p.DirectionId).ToArray(),
            finished = _rivalProductResearch.FinishedDirections.Count, systems = TechAvailability.AvailableSystemIds.Count,
            languages = TechAvailability.AvailableLanguageIds.Count, actual = WorldTechnology.Snapshot().Count(r => r.Kind == WorldTechEvidenceKind.Actual)
        }));
    }

    private void SimRollback()
    {
        MonthProgress = 0;
        var ledger = WorldTechnology;
        string before = IndustryWorldHash();
        var failure = new InvalidOperationException("simulated post-research failure");
        void Stop(MonthClosePhase phase) { if (phase == MonthClosePhase.ResearchProgress) throw failure; }
        StudioMonthPhaseCompleted += Stop;
        try { OnMonthEnd(); throw new Exception("rollback hook not reached"); }
        catch (Exception ex) when (ReferenceEquals(ex, failure)) { }
        finally { StudioMonthPhaseCompleted -= Stop; }
        SimRequire(ReferenceEquals(ledger, WorldTechnology) && before == IndustryWorldHash(), "month rollback changed world");
    }

    // Controlled treatment: vary initial resources and constrain the available proposal to Lua.
    // Natural runs never enter this helper. No benchmark, progress or publication is assigned here.
    private string SimMergerResearch(int seed)
    {
        // As in Revision08AcquisitionChecks, settle the first operating month before querying full operators.
        GD.Print($"SIM_OPEN month={GameMonth} firms={MarketRivals.Firms.Count} independent={MarketRivals.Firms.Count(IndependentRival)} address={WorldTechnology.IsAvailable("industry.wall.address")}");
        SimStep();
        SimRequire(!TechAvailability.IsLanguageAvailable(SimLang), "unexpected first-month Lua release");
        var firms = MarketRivals.Firms.Where(IndependentRival).Where(f => RivalStudio(f.Name) is { IsOperating: true }).ToArray();
        var candidates = firms.Where(f => CanResearchCompiler(RivalStudio(f.Name)) ||
            CanDevelopCatalogLanguage(CompetitorAI.IndustryStudioId(RivalStudio(f.Name)), SimLang)).ToArray();
        GD.Print($"SIM_OPERATORS month={GameMonth} firms={MarketRivals.Firms.Count} independent={firms.Length} candidates={candidates.Length} address={WorldTechnology.IsAvailable("industry.wall.address")}");
        var pair = (from acquirer in candidates
                    from sellerFirm in firms
                    where sellerFirm != acquirer && string.IsNullOrEmpty(RivalRestriction(sellerFirm, acquirer.Name))
                    select (acquirer, sellerFirm)).FirstOrDefault();
        SimRequire(pair.acquirer != null, "no independent, compiler-capable acquisition pair after operating close");
        var buyerFirm = pair.acquirer;
        var target = pair.sellerFirm;
        var buyer = RivalStudio(buyerFirm.Name);
        string company = CompetitorAI.IndustryStudioId(buyer);
        buyer.PostCash(500000000, StudioCashKind.PaidIn, "test-capital");
        var seller = RivalStudio(target.Name);
        var ids = new HashSet<long>();
        // 12 specialists delivered 24.103 of 43.389 Lua person-months by the deadline.
        // Keep this baseline by default. An explicit sensitivity run can triple paid seats.
        int seats = System.Environment.GetEnvironmentVariable("GDT_SIM_LANGUAGE_SEATS") == "36" ? 36 : 12;
        for (int i = 0; i < seats; i++)
        {
            var person = Recruitment.AdoptIncumbent(seller.Name, GameMonth, TalentMarketDomain.Languages, 11, 8000, "Research " + i);
            ids.Add(person.Id);
            seller.SignStaff(MarketContract(person.Id), person.Salary, ContractDepartment(person.Domain));
        }
        SimRequire(!F19SignedRivalRoster(buyer).Any(p => ids.Contains(p.Id)) &&
            F19SignedRivalRoster(seller).Count(p => ids.Contains(p.Id)) == ids.Count, "wrong pre-deal employer");
        var previous = (buyerFirm.Performance, buyerFirm.Sdk);
        decimal cash = buyer.Wallet.Available;
        SimRequire(BuyRival(target, buyer.Name, false) && buyer.Wallet.Available < cash && target.Parent == buyer.Name,
            "AI acquisition/control/payment");
        SimRequire(previous == (buyerFirm.Performance, buyerFirm.Sdk), "performance copied at close");
        int retained = F19SignedRivalRoster(buyer).Count(p => ids.Contains(p.Id));
        SimRequire(retained > 0 && !F19SignedRivalRoster(seller).Any(p => F19SignedRivalRoster(buyer).Any(b => b.Id == p.Id)), "transfer of signed staff");
        var signals = new Dictionary<AiResearchLine,double> { [AiResearchLine.Language] = 1 };
        void StartDirection(string direction)
        {
            var active = _rivalProductResearch.Active.Where(p => p.CompanyId == company).ToArray();
            if (active.Any(p => p.DirectionId == direction)) return;
            RivalResearchOption Option(decimal budget) => BuildRivalResearchOptions(buyer, company, CalendarYearAt(GameMonth), active, budget, signals)
                .Single(o => o.Candidate.Id == direction);
            var context = new AiResearchDecisionContext((int)GlobalSettings.Difficulty.Hard, GameMonth, seed, company,
                AiCompanyPersonality.Technology, true, active.Length > 0, active.Select(p => p.DirectionId).ToArray()) { ReliableIntelligence = true };
            var broke = Option(0);
            SimRequire(!IndustryAiBrain.ChooseResearch(context, [broke.Candidate]).Any() && !broke.Candidate.AffordableAndStaffed, "unfunded start");
            var proposal = Option(RivalResearchAvailableCash(buyer));
            SimRequire(IndustryAiBrain.ChooseResearch(context, [proposal.Candidate]).Single().Id == direction, "AI declined " + direction);
            var project = proposal.Start() ?? throw new Exception("production start rejected");
            _rivalProductResearch.Active.Add(project);
            RegisterRivalFundingProject(buyer, project);
            GD.Print($"SIM_MERGER direction={direction} retained={retained} budget={proposal.Budget} work={project.RequiredPersonMonths} owner={company}");
        }
        if (!CanDevelopCatalogLanguage(company, SimLang))
        {
            SimRequire(!BuildRivalResearchOptions(buyer, company, CampaignStartYear, [], RivalResearchAvailableCash(buyer), signals)
                .Any(o => o.Candidate.Id == "language/" + SimLang), "proposal bypassed compiler");
            StartDirection("compiler");
            while (GameMonth < 35 && !CanDevelopCatalogLanguage(company, SimLang)) SimStep();
            SimRequire(WorldTechnology.Snapshot().Any(row => row.TechId == "compiler" && row.CompanyId == TechParty(buyer) &&
                row.Kind == WorldTechEvidenceKind.Actual && row.Source == "ai_research"), "missing compiler R&D receipt");
        }
        SimRequire(CanDevelopCatalogLanguage(company, SimLang) && !TechAvailability.IsLanguageAvailable(SimLang), "prerequisites vs publication");
        StartDirection("language/" + SimLang);
        // Refuse one positive invoice on an isolated copy of the actual committed project.
        var initial = LanguageResearch.Projects.Single(p => p.LanguageId == SimLang && p.Plan != null);
        var control = new LanguageResearchPortfolio(TechHistoryCatalog.Current, (_, _) => throw new Exception("unpaid publication"),
            TechAvailability.IsLanguageAvailable, TechAvailability.IsSystemAvailable, (_, _) => false, _ => null,
            mayDevelopLanguage: CanDevelopCatalogLanguage);
        control.LoadJson(LanguageResearch.SaveJson());
        var staff = RivalResearchRoster(buyer, TalentMarketDomain.Languages);
        var input = new LanguageResearchMonth { TeamSize = staff.Length, WeightedMonthlyWage = staff.Average(p => (decimal)p.Salary),
            EffectivePersonMonths = F19RivalTeamWork(RivalProductKind.Language, staff, null) };
        decimal invoice = 0;
        int next = GameMonth + 1;
        var unpaid = control.AdvanceMonth(initial.Id, CalendarYearAt(next), next % 12 + 1, input, (_, cost) => { invoice = cost; return false; });
        SimRequire(invoice > 0 && unpaid.Code == LanguageResearchResultCode.InsufficientFunds && unpaid.Project.State == LanguageResearchState.Stalled &&
            unpaid.Project.CompletedPersonMonths == initial.CompletedPersonMonths && unpaid.Project.Spent == initial.Spent && unpaid.Charged == 0,
            "refused invoice changed work or cash");
        GD.Print($"SIM_UNPAID month={next} invoice={invoice} status={unpaid.Code} staff={staff.Length}");
        return company;
    }

    private void SimRestart()
    {
        SimStep();
        int month = GameMonth;
        var opening = OpeningSnapshot;
        var evidence = WorldTechnology.Snapshot().ToArray();
        SimRequire(evidence.Length > 0, "empty opening");
        var buyer = MarketRivals.Firms.First(f => EligiblePlayerAcquirer(f, AcquisitionBusinessLines()));
        RivalStudio(buyer.Name).PostCash(100000000, StudioCashKind.PaidIn, "test-buyer");
        decimal price = Math.Ceiling(1000000m / AcquisitionShares);
        var offer = new FixF26Offer(Acquisition.Sequence + 1, 0, buyer.Name, false, month + 1,
            AcquisitionShares, price, price, price, false, []);
        PublishPlayerAcquisition(offer);
        SimRequire(AcceptPlayerAcquisition(offer.Id, 0) == null && Acquisition.Pending != null, "player sale rejected");
        string former = RivalTechCompany(Acquisition.Pending.Seller);
        string Rename(string id) => id == PlayerTechCompany ? former : id;
        var expected = evidence.Select(r => r with { CompanyId = Rename(r.CompanyId), SourceCompanyId = Rename(r.SourceCompanyId) });
        string error = RestartAfterPlayerAcquisition(offer.Id, "SimNext", "NA", EmpireKind.Games);
        SimRequire(error == null && Acquisition.Pending == null && GameMonth == month && OpeningSnapshot.Year == opening.Year &&
            !expected.Except(WorldTechnology.Snapshot()).Any(), "successor lost world: " + error);
        SimStep();
    }

    private static void SimMarkets()
    {
        SimRequire(ObservedMarketPotential(2, 120, 0, 100) == 2 && ObservedMarketPotential(2, 120, 50, 100) == 4 &&
            ObservedMarketPotential(2, 120, 50, 0) == 1 && ObservedMarketPotential(2, 120, 1, long.MaxValue) == 120, "employment response");
        var history = new IndustryEconomicHistory();
        SimRequire(FixF21IndustryRevenue.AnnualReceipts(history, 1990, 0) == FixF21IndustryRevenue.Baseline, "missing observations");
        history.Closed.Add(new EconomicMonth { Month = 1 });
        SimRequire(FixF21IndustryRevenue.AnnualReceipts(history, 1990, 1) == 0, "zero revenue masked by history");
        history.Closed.Add(new EconomicMonth { Month = 2, Companies = { ["A"] = new("A", "A", 125) { NonOperatingReceipts = 25 } } });
        SimRequire(FixF21IndustryRevenue.AnnualReceipts(history, 1990, 2) == 600, "annualized operating revenue");
        SimRequire(FixF04MarketRules.GameMonthlyPurchases(RegionalMarketPool.Mobile, "NA", 1992, 1, 10000, 1992, 1) > 0 &&
            FixF04MarketRules.GameMonthlyPurchases(RegionalMarketPool.Mobile, "NA", 1991, 12, 10000, 1992, 1) == 0 &&
            FixF04MarketRules.GameMonthlyPurchases(RegionalMarketPool.Mobile, "NA", 1992, 1, 0, 1992, 1) == 0, "mobile demand timing");
        var a = new RegionalMarketOffer("A", 1, 30, 30, 0, 50, 50, 50, 12);
        RegionalMarketResult Settle(double demand, params RegionalMarketOffer[] offers) =>
            RegionalMarket.Settle("NA", 2000, 0, MarketBuyer.CorePlayer, demand, offers);
        var alone = Settle(1000, a).Orders["A"];
        var split = Settle(1000, a, a with { Id = "B" });
        SimRequire(alone.Units > Settle(1000, a with { Price = 60 }).Orders["A"].Units &&
            split.Orders["A"].Units < alone.Units && split.Orders.Values.Sum(o => o.Units) <= split.OfferedDemand + 1e-8, "demand budget/elasticity");
        foreach (var result in new[] { Settle(0, a), Settle(1000, a with { Reach = 0 }), Settle(1000, a with { Capacity = 0 }) })
            SimRequire(result.Orders["A"].Units == 0 && result.Orders["A"].Gross == 0, "phantom sale");
        var genres = Enum.GetValues<GameGenre>();
        SimRequire(genres.Length == 22 && genres.All(g => FixF04MarketRules.GameGenreBudget(g, 0) == 0) &&
            Math.Abs(genres.Sum(g => FixF04MarketRules.GameGenreBudget(g, 1000)) - 1000) < 1e-6, "genre double counting");
        double paid = 0;
        bool Pay(double value) { paid += value; return true; }
        SimRequire(IndustryHardwareFactory.FundBatch(0, 10, 100, Pay) == 0 && IndustryHardwareFactory.FundBatch(10, 10, 0, Pay) == 0 &&
            paid == 0 && IndustryHardwareFactory.FundBatch(10, 10, 29, Pay) == 2 && paid == 20, "production liquidity");
        double ticket = SoftwareMarket.ComparableCustomerPrice(SoftwareMode.Subscription, 10);
        SimRequire(ticket > 10 && SoftwareMarket.ComparableCustomerPrice(SoftwareMode.Subscription, 15) > ticket &&
            SoftwareMarket.ComparableCustomerPrice(SoftwareMode.Buyout, ticket) == ticket, "comparable spend");
        var system = new SoftwareSystemSupport("test", 1);
        SoftwareRelease Product(SoftwareMode mode) => new() {
            Plan = new() { DesktopId = "sku", Mode = mode, Genre = 0, MonthlyPrice = 10, ProductLine = new() { PriceBand = 0 } },
            ProductLine = new() { SupportedSystems = [system] }, Rating = 85 };
        var item = new SoftwareMarketProduct(Product(SoftwareMode.Buyout), 30, 0, 80, 80, 1, 1, 0, 0, 1, RegionalPriceTier.Parity);
        var segment = new SoftwareMarketSegment("NA", (SoftwareCategory)0, MarketBuyer.CorePlayer, system, 0, 0);
        SimRequire(SoftwareRegionalSales.Eligible(item, segment with { PreviousProduct = "other" }, (_,_) => true) &&
            !SoftwareRegionalSales.Eligible(item, segment with { PreviousProduct = "sku" }, (_,_) => true), "duplicate SKU");
        SoftwareChannel[] channels = [new(SoftwareChannelKind.Store, "A", null, .3, .1, .5, 0, 0),
            new(SoftwareChannelKind.Store, "B", null, .3, .1, .5, 0, 0)];
        SoftwareRegionLedger Renew(int fee, int entrants)
        {
            var ledger = new SoftwareRegionLedger { Active = 1000, Subscribers = 1000, LastSubscriptionPrice = 10 };
            long credited = 0;
            ledger.Close(Product(SoftwareMode.Subscription), 2, 30, 31, "NA", [new(entrants, entrants, 0, fee * entrants, fee, 1)],
                channels, "0", null, fee, .9, (_, amount) => credited += amount, out _);
            SimRequire(credited == ledger.LastChannelPostings.Sum(x => x.ChannelFee), "missing fee credit");
            return ledger;
        }
        var normal = Renew(10, 0);
        SimRequire(normal.Renewals > Renew(15, 0).Renewals && normal.Subscribers == normal.Renewals && normal.Renewals <= 1000, "renewal churn");
        var mixed = Renew(10, 1000);
        SimRequire(mixed.LastChannelPostings.Count == 2 && mixed.LastChannelPostings.Sum(x => x.Gross) == mixed.Subscriptions &&
            Math.Abs(mixed.LastChannelPostings.Sum(x => x.ChannelFee) - (3000 + mixed.Renewals)) <= 2, "duplicated renewal fee");
    }

    internal string SimHistoryRun(string mode, int seed, int months, string slot)
    {
        string tech = WorldTechCatalog.LanguageTechnologyId(SimLang);
        SimRequire(TechHistoryCatalog.Current.FindLanguage(SimLang)?.HistoricalYear == 1993, "Lua catalogue drift");
        void Absent() => SimRequire(!TechAvailability.IsLanguageAvailable(SimLang) && !WorldTechnology.IsAvailable(tech) &&
            LanguageRuntimeBenchmark(SimLang) == null && LanguageResearch.Projects.All(p => p.LanguageId != SimLang), "unearned Lua at " + GameMonth);
        LanguageResearchProject Completed()
        {
            var p = LanguageResearch.Projects.Single(p => p.LanguageId == SimLang && p.Plan != null);
            int? release = TechAvailability.GetLanguageReleaseMonth(SimLang);
            SimRequire(p.State == LanguageResearchState.Completed && p.CompletedPersonMonths >= p.RequiredPersonMonths && p.Spent > 0 &&
                release is > 0 and < 36 && release == (p.CompletedYear - 1990) * 12 + p.CompletedMonth - 1 &&
                TechAvailability.IsLanguageDeployedBy(p.CompanyId, SimLang) && TechAvailability.GetLanguagePublisher(SimLang) == p.CompanyId &&
                !TechAvailability.IsOpeningLanguageAvailable(SimLang) && LanguageRuntimeBenchmark(SimLang) > 100 &&
                WorldTechnology.Snapshot().Single(r => r.TechId == tech && r.Kind == WorldTechEvidenceKind.Actual).Month == release,
                $"bad Lua release {release} {p.State} {p.CompletedPersonMonths}/{p.RequiredPersonMonths} spent={p.Spent} score={LanguageRuntimeBenchmark(SimLang)}");
            int year = CalendarYearAt(GameMonth);
            if (p.Plan.InitialSystemId != "WIN" && !LanguageResearch.Supplement.HasCompletedSystemBackend(SimLang, "WIN", year))
                SimRequire(TechHistoryCatalog.Current.QueryRuntimeLanguageSystem(SimLang, "WIN", "hosted") == TechSupportStatus.Supported &&
                    LanguageResearch.Supplement.QueryLanguageSystem(SimLang, "WIN", year, "hosted") != TechSupportStatus.Supported,
                    "actual Lua inherited historical WIN backend");
            return p;
        }
        LanguageResearchProject done = null;
        switch (mode)
        {
            case "shock":
                SimStep();
                OnMonthEnd();
                var shock = Industry.Economy.Published;
                SimRequire(GameMonth == 2 && shock.ExternalIds.Single() == "qa_trade_1990" && shock.Facts.Single().Id == "qa_trade_1990" && SaveGame(slot), "scenario event absent");
                break;
            case "shock-load":
                SimRequire(GameMonth == 2, "scenario checkpoint");
                SimStep();
                SimRequire(Industry.Economy.Published.Next.AppliedExternalIds.Single() == "qa_trade_1990", "scenario receipt lost");
                break;
            case "market": SimMarkets(); break;
            case "restart": SimRestart(); break;
            case "natural":
                SimRequire(!HistoricalConsoleInOpening("FC") && !HistoricalConsoleOnSale("FC", "NA", 120), "future NES from history");
                SimObservation();
                while (GameMonth < months) { SimStep(); SimObservation(); }
                break;
            case "late":
                SimRequire(TechAvailability.IsOpeningLanguageAvailable(SimLang) && TechAvailability.GetLanguageReleaseMonth(SimLang) == null &&
                    LanguageRuntimeBenchmark(SimLang) == 100 && HistoricalConsoleInOpening("FC"), "missing or fabricated 2000 snapshot");
                break;
            case "idle": case "idle-load":
                ModAPI.DisableFeature(ModAPI.Features.CompetitorSystem);
                Absent();
                if (mode == "idle-load") SimRequire(GameMonth == 49, "wrong idle checkpoint");
                while (GameMonth < (mode == "idle" ? 49 : 50)) { SimStep(); Absent(); }
                if (mode == "idle") SimRequire(SaveGame(slot), "save idle");
                break;
            case "early":
                Absent();
                string company = SimMergerResearch(seed);
                SimRollback();
                var original = RivalResearchRoster(F11Studio(company), TalentMarketDomain.Languages).Select(p => p.Id).ToHashSet();
                void TraceResearch(MonthClosePhase phase)
                {
                    if (phase is not (MonthClosePhase.TalentAttendance or MonthClosePhase.ResearchProgress)) return;
                    var studio = F11Studio(company);
                    int institution = CompetitorCompanyId(studio.Name);
                    var court = Court.Companies.GetValueOrDefault(institution);
                    var finance = GetCompanyFinance(institution);
                    var stage = court?.Stage;
                    var assignments = _rivalProductResearch.Handovers.Where(pair => original.Contains(pair.Key))
                        .Select(pair => $"{pair.Key}@{pair.Value.Project}/{pair.Value.Month}");
                    GD.Print($"SIM_FINANCE month={GameMonth} phase={phase} finance={finance.Phase} plan={finance.Plan} defaults={finance.DefaultMonths} denials={court?.Denials} operating={studio.IsOperating} assignments={string.Join(',', assignments)}");
                    var directions = _rivalProductResearch.Active.Where(p => p.CompanyId == company && DomainFor(p.Kind) == TalentMarketDomain.Languages)
                        .OrderBy(p => p.StartedMonth).ThenBy(p => p.Id, StringComparer.Ordinal)
                        .Select(p => $"{p.DirectionId}/{p.StartedMonth}/{p.CompletedPersonMonths}/{p.Id}");
                    var people = _competitor.Studios.SelectMany(s => Recruitment.Roster(s.Name).Where(p => original.Contains(p.Id))
                        .Select(p => $"{p.Id}@{s.Name}/{p.Domain}")).ToArray();
                    GD.Print($"SIM_PHASE month={GameMonth} phase={phase} frozen={CourtFrozen(studio.Name)} court={stage} last={_rivalProductResearch.LastProgressMonth} projects={string.Join(',', directions)} roster={string.Join(',', people)}");
                }
                StudioMonthPhaseCompleted += TraceResearch;
                try { while (GameMonth < 35 && !TechAvailability.IsLanguageAvailable(SimLang))
                {
                    SimStep();
                    var current = LanguageResearch.Projects.Single(p => p.LanguageId == SimLang && p.Plan != null);
                    var owner = F11Studio(company);
                    var team = RivalResearchRoster(owner, TalentMarketDomain.Languages);
                    int parallel = _rivalProductResearch.Active.Count(p => p.CompanyId == company && DomainFor(p.Kind) == TalentMarketDomain.Languages);
                    GD.Print($"SIM_WORK month={GameMonth} state={current.State} settled={current.LastSettledMonth} work={current.CompletedPersonMonths} spent={current.Spent} signed={team.Length} free={team.Count(p => F19Work(p).Course == null)} parallel={parallel} wallet={owner.Wallet.Available} reserve={3m * (decimal)owner.MonthlyStaffCost} due={owner.SeniorPayrollDue} debt={RivalResearchDebtDue(owner)} cash={RivalResearchAvailableCash(owner)} compiler={CanDevelopCatalogLanguage(company, SimLang)}");
                } }
                finally { StudioMonthPhaseCompleted -= TraceResearch; }
                done = Completed();
                SimRequire(done.CompanyId == company && SaveGame(slot) && SaveFileIO.Inspect(slot, out _, out _), "early save");
                break;
            case "resume": case "legacy":
                done = Completed();
                SimRequire(GameMonth < 36, "wrong early checkpoint");
                while (GameMonth < 49) { SimStep(); SimRequire(Completed() == done, "duplicate or altered project"); }
                break;
            default: throw new Exception(mode);
        }
        return JsonSerializer.Serialize(new { mode, seed, month = GameMonth, score = LanguageRuntimeBenchmark(SimLang),
            release = TechAvailability.GetLanguageReleaseMonth(SimLang), publisher = TechAvailability.GetLanguagePublisher(SimLang),
            spent = done?.Spent, project = done?.Id, hash = IndustryWorldHash() });
    }
}
#endif
