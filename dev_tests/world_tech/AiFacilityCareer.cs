#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;

public partial class AiFacilityCareer : Node
{
    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    // Run one case per process: AiFacilityCareer.tscn -- positive (or -- negative).
    public override async void _Ready()
    {
        try
        {
            string mode = OS.GetCmdlineUserArgs().Single();
            if (mode is not ("positive" or "negative")) throw new ArgumentException("Expected positive or negative.");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.Init();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            GlobalSettings.CustomSavePath = "";
            StudioSaveLibrary.ActivePath = null;

            const ulong seed = 198001;
            GD.Seed(seed);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(seed);
            game.Founder.HasCreated = game.Paused = true;
            await Frame();
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int n = 0; n < 180 && game.Engines.Count == 0; n++) await Frame();
            game.CheckAiFacilityCareer(mode == "positive");
            GetTree().CurrentScene = this;
            game.QueueFree();
            await Frame();
            GD.Print("AI_FACILITY_PASS " + mode);
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("AI_FACILITY_FAIL " + error);
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    internal void CheckAiFacilityCareer(bool positive)
    {
        const string tech = "eda", facility = "eda_suite";
        var room = new CampusRoom(CampusUse.Lab, 8, 0, 6, CR.RoomDepth, 1) { FacilityId = facility };
        void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException($"{IndustryYear}-{GameMonth % 12 + 1:D2} (month {GameMonth}): {message}");
        }
        void RequireLocked()
        {
            Require(WorldTechnology.FirstEvidence(tech) == null && !WorldTechnology.IsAvailable(tech) &&
                FacilityLockReason(facility) != null && !FacilityAccess.Allows(facility) && !CanPlaceFacility(room),
                "Expected EDA and the EDA suite to remain locked before funded research completes.");
        }
        static bool IsEda(IndustryCompetitorProject project) => project is { Move: "sdk", Target: tech };
        const string home = "device.Home", cartridge = "media.Cartridge";
        var ordinaryOrders = new Dictionary<(string Company, int Quarter), int>();
        var paidLots = new Dictionary<(string Company, int Quarter), IndustryHardwareLot>();
        bool firstRetailVerified = false;

        void ObserveFirstRivalHardware()
        {
            foreach (var maker in MarketRivals.Firms)
            {
                if (maker.Manufacturing is not { } factory) continue;
                string company = RivalTechCompany(maker.Name);
                foreach (var sku in factory.Models.Where(p => p.Blueprint is
                    { Form: IndustryDevice.Home, Medium: IndustryMedium.Cartridge, Architecture: 1, Asic: false }))
                {
                    int quarter = sku.Id - 1;
                    var key = (company, quarter);
                    if (factory.Order is { Units: > 0 } order && order.Model == sku.Id)
                        ordinaryOrders.TryAdd(key, order.Month);
                    if (sku.InTransit.Find(lot => lot.Units > 0 && lot.Cost > 0 && lot.DueMonth > GameMonth) is { } paid)
                        paidLots.TryAdd(key, paid);
                    if (maker.ShippedModels.GetValueOrDefault(quarter) is not { Players: > 0 } sale || sale.FirstShipment != GameMonth) continue;
                    string receipt = ProductReceiptId(company, quarter);
                    var evidence = WorldTechnology.ToSave().Evidence;
                    var origin = evidence.SingleOrDefault(row => row.TechId == home && row.EvidenceId == receipt);
                    Require(ordinaryOrders.TryGetValue(key, out int signedMonth) && signedMonth < GameMonth,
                        "The first home console must have a normally signed factory order.");
                    Require(paidLots.TryGetValue(key, out var lot) && lot.DueMonth <= GameMonth,
                        "The first home console must have a previously paid, physically delivered lot.");
                    var mediumOrigin = evidence.SingleOrDefault(row => row.TechId == cartridge && row.EvidenceId == receipt);
                    Require(origin is { Kind: WorldTechEvidenceKind.Actual, Source: RivalProductSource } && origin.CompanyId == company &&
                        origin.Month == GameMonth && mediumOrigin is { Kind: WorldTechEvidenceKind.Actual, Source: RivalProductSource } &&
                        mediumOrigin.Month == GameMonth && mediumOrigin.CompanyId == company,
                        "Both actual records must identify the same confirmed rival retail shipment.");
                    GD.Print($"AI_HARDWARE_FIRST_RETAIL company={company} model={sku.Id} ordered={signedMonth} " +
                        $"paid={lot.Cost:R} delivered={lot.DueMonth} retail={GameMonth} players={sale.Players} receipt={origin.EvidenceId}");
                    firstRetailVerified = true;
                    return;
                }
            }
            Require(!WorldTechnology.ToSave().Evidence.Any(row => (row.TechId == home || row.TechId == cartridge) &&
                row.Kind == WorldTechEvidenceKind.Actual && row.Source == RivalProductSource),
                "Purchase orders and stock alone cannot create a retail receipt.");
        }

        Require(HasStudioClock && Engines.Count > 0 && GameMonth == 0 && IndustryYear == 1980, "Fresh industry career required.");
        Require(CampusFacilityAccess.RequiredTechnology(facility) == tech && room.Fits(CR) &&
            CampusFacilityCatalog.Fixtures(CampusFacilityCatalog.Find(facility), room, 0, CR).Count > 0,
            "Expected a physically placeable EDA lab behind the EDA gate.");
        _tutorialMgr.SkipAll();
        _res.Money = 50_000_000; // Player operating runway for the unattended control career.
        if (positive)
        {
            // A costly first-node mask gives its designer a measurable return on EDA tooling.
            var hardware = JsonNode.Parse(Godot.FileAccess.GetFileAsString("res://scripts/HardwareEngineering/hw_os_balance.json"));
            hardware["maskNre"][0] = 1_200_000;
            HardwareEngineeringBalance.SetScenario(JsonSerializer.SerializeToElement(hardware));
        }

        string researcher = null;
        IndustryCompetitorProject signed = null;
        double openingMaturity = 0;
        RequireLocked();
        Require(new[] { home, cartridge }.All(id => WorldTechnology.FirstEvidence(id) is
            { Kind: WorldTechEvidenceKind.Snapshot, Month: 0, CompanyId: null }) && Hardware.Products.Count == 0,
            "The 1980 test starts with historical inputs and no player models.");
        int lastMonth = positive ? 35 : 240;
        for (int month = 1; month <= lastMonth; month++)
        {
            OnMonthEnd();
            Require(GameMonth == month && Industry.LastMonth == month && Kernel.Month == month, "Month did not settle.");
            if (!firstRetailVerified) ObserveFirstRivalHardware();
            if (!positive)
            {
                Require(!Industry.Competitors.PendingDecisions.Concat(Industry.Competitors.Firms).Any(d => IsEda(d.Project)) &&
                    MarketRivals.Firms.All(f => f.MaskToolMaturity == 0), "EDA research occurred in the control career.");
                RequireLocked();
                continue;
            }

            // At this seeded close rival 74 has paid for ASIC masks. Its board normally chooses
            // another generation. Stage only the SDK choice at close, before any opening work or debit.
            if (month == 26)
            {
                var state = Industry.Competitors;
                var draft = state.PendingDecisions.Single(d => CompetitorCompanyId(d.Name) == 74);
                researcher = draft.Name;
                var firm = FindRivalFirm(researcher);
                var studio = RivalStudio(researcher);
                var board = BoardFor(CompetitorCompanyId(researcher));
                var actualChoice = draft.Project;
                Require(IndependentRival(firm) && state.DecisionMonth == month &&
                    state.Firms.Single(d => d.Name == researcher).Project == null &&
                    (actualChoice == null || actualChoice.SignedMonth == month && actualChoice.Spent == 0),
                    "Expected an independent designer with no project already under way.");

                var rules = CompetitorConfig.Value;
                var candidates = new IndustryCompetitorChoice[rules.Actions.Length];
                int count = IndustryCompetitorPolicy.Rank(rules, board.Species, draft, month, candidates);
                var sdk = candidates.Take(count).Single(c => c.Move == "sdk");
                double savings = ReadCompetitorEdaSavings(firm);
                Require(sdk.Target == "" && sdk.Cost > 0 && savings >= sdk.Cost &&
                    ReadGovernedProjectPlan(board, firm, studio, ref sdk, CompetitorOperatingWallet(firm, studio), out var plan) &&
                    sdk.Target == tech && plan == null && PopulationProjectAllowed(firm, sdk.Move, sdk.Target),
                    $"Production must qualify the SDK offer as EDA (respin savings {savings:R}, cost {sdk.Cost:R}).");
                signed = QuoteCompanyPortfolioProject(studio.Money, new(sdk.Move, sdk.Target, month, month + sdk.Months,
                    sdk.Cost, 0, sdk.Bid, sdk.Hostile) { FundFromNextMonth = true });
                Require(signed.FundByPortfolio && signed.Budget > 0 && signed.Due > month, "Expected a funded portfolio quote.");
                draft.Project = signed;
                openingMaturity = firm.MaskToolMaturity;
                GD.Print($"AI_FACILITY_STAGED company={researcher} id={board.CompanyId} month={month} boardChoice={actualChoice?.Move ?? "hold"} " +
                    $"qualified={sdk.Move}/{sdk.Target} savings={savings:R} budget={signed.Budget} due={signed.Due}");
            }
            if (signed == null || GameMonth < signed.Due)
            {
                if (signed != null)
                    Require(FindRivalFirm(researcher).MaskToolMaturity == openingMaturity, "EDA maturity changed before delivery.");
                RequireLocked();
                continue;
            }

            var companyId = RivalTechCompany(researcher);
            var payments = PopulationCompany(researcher).CashBook.Vouchers.Where(v => v.Month > signed.SignedMonth &&
                v.Month <= GameMonth && v.Kind == StudioCashKind.Investment && v.Source == signed.Move && v.Amount < 0).ToArray();
            double paid = -payments.Sum(v => v.Amount);
            double maturity = FindRivalFirm(researcher).MaskToolMaturity;
            Require(IndustryYear == 1982 && GameMonth == signed.Due && maturity > openingMaturity, "Paid EDA delivery expected in 1982.");
            Require(payments.Select(v => v.Month).SequenceEqual(Enumerable.Range(signed.SignedMonth + 1, signed.Due - signed.SignedMonth)) &&
                Math.Abs(paid - signed.Budget) < 0.01, $"Unreconciled SDK installments: {paid:R} of {signed.Budget:R}.");
            GD.Print($"AI_FACILITY_DELIVERED company={researcher} id={companyId} month={month} budget={signed.Budget} " +
                $"cash=[{string.Join(",", payments.Select(v => $"{v.Month}={v.Amount:R}"))}] maturity={openingMaturity:R}->{maturity:R}");

            // The campus gate is shared by the whole world. Check its actual placement consumer and distinguish
            // availability from company holdings using the discoverer, the player and independent non-holders.
            var origin = WorldTechnology.FirstEvidence(tech);
            var active = CompetitorPopulationCompanies();
            int otherNonHolders = active.Count(c => c.CompanyId != 0 && c.Name != researcher && !WorldTechnology.HasAcquired(RivalTechCompany(c.Name), tech));
            bool researcherOwns = WorldTechnology.HasAcquired(companyId, tech), playerOwns = WorldTechnology.HasAcquired(PlayerTechCompany, tech);
            bool global = WorldTechnology.IsAvailable(tech), allowed = FacilityAccess.Allows(facility), placeable = CanPlaceFacility(room);
            string reason = FacilityLockReason(facility);
            GD.Print($"AI_FACILITY_GATE month={month} origin={origin?.ToString() ?? "<none>"} world={global} researcherOwns={researcherOwns} " +
                $"playerOwns={playerOwns} companies={active.Count} otherNonHolders={otherNonHolders} shared={allowed} placement={placeable} lock={reason ?? "<none>"}");
            Require(origin == new WorldTechEvidence(tech, companyId, WorldTechEvidenceKind.Actual, "ai_research", month,
                FormattableString.Invariant($"eda/{companyId}/{signed.Start}")) && researcherOwns &&
                !playerOwns && otherNonHolders > 0 && global && allowed && placeable && reason == null,
                "Fully paid AI EDA completion must publish its researcher and enable the shared EDA suite immediately.");
            Require(firstRetailVerified, "No initial home cartridge console reached real rival retail.");
            return;
        }
        Require(firstRetailVerified, "No initial home cartridge console reached real rival retail.");
        Require(!positive, "The staged EDA project did not settle by the end of 1982.");
        Require(IndustryYear == 2000, "Control did not reach January 2000.");
        GD.Print($"AI_FACILITY_CONTROL months={GameMonth} date={IndustryYear}-01 EDA_orders=0 origin=<none> shared=locked placement=locked");
    }
}
#endif
