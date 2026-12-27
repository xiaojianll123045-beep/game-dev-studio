using Godot;
using System;
using System.Linq;
using System.Text.Json;

public partial class S15Probe : Node
{
    public override async void _Ready()
    {
        try
        {
            GlobalSettings.EnsureLoaded();
            GlobalSettings.IndustryCareerStarted = GlobalSettings.NewGame = GlobalSettings.TutorialCompleted = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = false;
            GlobalSettings.ReportPopupsEnabled = GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            Loc.Init();
            Loc.SetLang(1);
            var args = OS.GetCmdlineUserArgs();
            string mode = args.FirstOrDefault() ?? "core";
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            if (mode != "acquisition") game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(198001);
            game.Paused = game.Founder.HasCreated = true;
            game.SetCareerOpening(1980, "NA", WorldOpening.For(1980).Area("NA").StandardCash);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int frame = 0; frame < 180 && (game.Engines.Count == 0 || !game.HasStudioClock); frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (game.Engines.Count == 0 || !game.HasStudioClock) throw new Exception("Career did not boot");
            if (mode == "core") game.S15Core();
            else if (mode == "date") game.S15Date();
            else if (mode == "releases") game.S15Releases();
            else if (mode == "server") game.S15Server();
            else if (mode == "acquisition") game.Revision08AcquisitionChecks(null);
            else throw new Exception(mode);
            GD.Print($"S15 PASS {mode}");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    private static void S15Check(bool condition, string assertion)
    {
        if (!condition) throw new Exception(assertion);
        GD.Print("S15 PASS " + assertion);
    }

    internal void S15Core()
    {
        var team = _teamMgr.Teams.First();
        team.Members.First().SetSkill(SkillType.Program, 10);
        var settings = EmergencyRules.Value;
        GameMonth = _lastEmergencyOfferMonth = 6;
        _devMgr.MonthlyProfitLog.Clear();
        _devMgr.MonthlyProfitLog.AddRange([(3, 0, 9000), (4, 0, 12000), (5, 0, 21000), (6, 0, 27000)]);
        float expected = (float)Math.Floor(20000 * settings.RewardPerAverageExpense);
        for (int i = 0; i < OpenOfferLimit + 2; i++) OutsourceTaskPool.Add(new() { Reward = 100, Remaining = 1 });
        QueueEmergencyDeliveryOffer(GameMonth);
        float before = _res.Money;
        var offer = _studioEvents.Single(e => e.Key == EmergencyContractKey);
        S15Check(offer.Options[0].Apply() && _res.Money == before, "08.13 accepting opens contract without payment");
        var task = OutsourceTaskPool.Single(IsEmergencyContract);
        S15Check(OutsourceTaskPool.Count(t => !t.Accepted) == OpenOfferLimit && task.Reward == expected, "08.13 exact pool cap and last-three-expense quote");
        S15Check(!TryStartDeliveryContract(null, task), "08.13 assignment requires a qualified team");
        int deadline = EmergencyContractDeadline(GameMonth, task.Duration);
        GameMonth = deadline - task.Duration;
        S15Check(TryStartDeliveryContract(team, task), "08.13 latest eligible start accepted");
        for (int worked = 1; worked < task.Duration; worked++)
        {
            GameMonth++;
            ProcessOutsourceMonthly(new Random(1));
            S15Check(_res.Money == before && team.CurrentContract != null, "08.13 intermediate work pays nothing");
        }
        GameMonth = deadline;
        ProcessOutsourceMonthly(new Random(1));
        S15Check(_res.Money == before + expected && !OutsourceTaskPool.Contains(task) && team.CurrentContract == null,
            "08.13 full payment on deadline and team released");
        ProcessOutsourceMonthly(new Random(1));
        S15Check(_res.Money == before + expected, "08.13 no duplicate payment");
        task = new() { Name = "Late", Description = EmergencyContractKey, RequiredSkill = SkillType.Program,
            RequiredLevel = settings.RequiredProgrammingLevel, Duration = settings.WorkMonths, Remaining = settings.WorkMonths, Reward = expected };
        OutsourceTaskPool.Add(task);
        GameMonth = deadline - task.Duration + 1;
        S15Check(!TryStartDeliveryContract(team, task), "08.13 late start blocked in service");
        GameMonth--;
        S15Check(TryStartDeliveryContract(team, task), "08.13 delayed delivery fixture assigned");
        GameMonth = deadline;
        ProcessOutsourceMonthly(new Random(2));
        S15Check(!OutsourceTaskPool.Contains(task) && team.CurrentContract == null && _res.Money == before + expected,
            "08.13 incomplete on deadline expires without payment");
        Crisis.RescueEnabled = Crisis.RescuePending = Crisis.RescueFromLoss = true;
        S15Check(DeclineRescueDeal() && Crisis.Deals.Count == 0 && !IndustryRescueAwaitingDecision,
            "08.14 refusal signs no debt");

        var scope = _devMgr.QuoteProjectScope(.6f, 0, 6);
        S15Check(scope.HistoryMaxPercent == 60 && scope.MaxPercent == 60 && scope.CanStart,
            "01.1 new company can fund 60 percent scope");
        _res.SetCashDuringPlay(1, "s15");
        scope = _devMgr.QuoteProjectScope(.6f, 0, 6);
        S15Check(scope.CashLimited && scope.MaxPercent < 60 && !scope.CanStart, "01.1 cash lowers maximum scope");

        var early = new IndustryTechnologyState();
        var later = new IndustryTechnologyState();
        early.InitializeHistoricalStart(new StudioCalendar(0, 0, 1980));
        later.InitializeHistoricalStart(new StudioCalendar(0, 0, 2000));
        S15Check(early.HistoryOffset != later.HistoryOffset && early.FoundingWallCount < later.FoundingWallCount,
            "01.3 starts preserve distinct inherited histories");
        // The earlier career must first reach the wall and progress of the later career.
        early.World = new(_ => []) { CurrentLicenseMonth = later.FoundingWallCount * TechRoadmap.Balance.WallIntervalReferenceMonths };
        later.World = new(_ => []);
        for (int i = 0; i < later.FoundingWallCount; i++)
        {
            string id = "industry.wall." + TechRoadmap.Walls[i].Id;
            early.World.Record(new(id, PlayerTechCompany, WorldTechEvidenceKind.Actual, "research", (i + 1) * TechRoadmap.Balance.WallIntervalReferenceMonths, "s15"));
            later.World.Record(new(id, null, WorldTechEvidenceKind.Snapshot, "opening", 0, "s15"));
        }
        // Compare the same observed innovation interval before checking the faster live breakthrough.
        var observed = new WorldTechState(_ => []);
        var next = TechRoadmap.Walls[later.FoundingWallCount];
        string previous = "industry.wall." + TechRoadmap.Walls[next.Stage - 1].Id;
        int reference = TechRoadmap.Balance.WallIntervalReferenceMonths;
        int baselineMonth = next.Stage == 1 ? 0 : 1;
        if (next.Stage >= 2)
            observed.Record(new("industry.wall." + TechRoadmap.Walls[next.Stage - 2].Id, "s15-rival", WorldTechEvidenceKind.Actual, "ai_research", baselineMonth, "s15"));
        observed.Record(new(previous, "s15-rival", WorldTechEvidenceKind.Actual, "ai_research", baselineMonth + reference / 2, "s15"));
        early.ArchitecturePerformance = later.ArchitecturePerformance;
        var balance = TechRoadmap.Balance;
        double expectedGain = later.PerformanceCeiling * balance.BaselineRate / balance.ArchitectureGrowthMonths * 12 *
            Math.Pow(1 - later.WallProgress, balance.WallDamping);
        int beforeBreakthrough = early.World.CurrentLicenseMonth + 1;
        S15Check(early.NextWallId == later.NextWallId && expectedGain > 0 &&
            Math.Abs(early.ArchitectureGain(12, beforeBreakthrough) - expectedGain) < 1e-9 &&
            Math.Abs(later.ArchitectureGain(12, beforeBreakthrough) - expectedGain) < 1e-9, "01.3 equal gain on the same architecture wall");
        double liveDifficulty = IndustryFrontierResearch.ArchitectureWallDifficulty(observed, next, baselineMonth + reference);
        S15Check(liveDifficulty > 1 && IndustryFrontierResearch.ArchitectureWallDifficulty(observed, next, baselineMonth + reference / 2) == 1,
            "01.3 completed AI breakthrough changes next wall difficulty using the live interval");

        var rules = IntelConfig.Value;
        var intel = new IndustryCompetitorIntelligence();
        int month = 10;
        var report = new CompetitorGameReleaseReport(0, "S15-player", "S15", IndustryInfluence.PlayerStudioId, "S15", month, month, 0, GameGenre.SIM,
            GameTheme.Modern, 1);
        intel.RecordGameRelease(report, 17, rules with { GameThemeAccuracy = 1 });
        intel.RecordGameRelease(report with { CompanyId = 1, WorkId = "S15-rival", StudioId = "studio/s15-rival" }, 17, rules with { GameThemeAccuracy = 1 });
        S15Check(!intel.ObserveGameReleases(month).Any() && intel.ObserveGameReleases(month + rules.GameReleaseDelay).Count(r => r.Theme == GameTheme.Modern) == 2,
            "01.6 reports for both sides observe the same delayed release channel");

        _res.SetCashDuringPlay(100_000_000, "s15");
        // Give both variants the same profitable credit history.
        Array.Fill(Kernel.Finance.RollingEbitda, 350_000);
        Founder.Trait = FounderTrait.Balanced;
        var normal = UnderwriteIndustryLoan(0).Value;
        Founder.Trait = FounderTrait.Business;
        var merchant = UnderwriteIndustryLoan(0).Value;
        S15Check(normal.Available > 0 && merchant.Available > normal.Available && merchant.AnnualRate == normal.AnnualRate,
            "08.23 merchant raises available credit without changing the contract rate");
        var foundingRegion = _opening.Region;
        var quote = HeadquartersRelocationQuote("EU");
        S15Check(!RelocateHeadquarters("EU", quote + 1) && RelocateHeadquarters("EU", quote) && HomeRegion == "EU" &&
            OpeningArea.Id == "EU" && EconomyHome.ToString() == "EU" && _campusRegion == "EU" && _opening.Region == foundingRegion,
            "08.23 relocation requotes, updates economy and campus, and retains founding region");
        var custom = new GameManager();
        custom.SetCareerOpening(1980, "NA", "1234567");
        S15Check(!custom.OpeningAchievementsAllowed, "08.23 custom capital disables achievements");
        custom.Free();
        var difficulty = new VBoxContainer();
        AddOpeningDifficultySetting(difficulty, () => throw new Exception("Difficulty write failed"));
        var picker = difficulty.GetNode<OptionButton>("OpeningDifficulty");
        picker.Select(picker.GetItemIndex((int)GlobalSettings.Difficulty.Hard));
        picker.EmitSignal(OptionButton.SignalName.ItemSelected, picker.Selected);
        var openingPicker = BuildOpeningDifficulty();
        S15Check(openingPicker.GetSelectedId() == (int)GlobalSettings.Difficulty.Hard, "08.23 difficulty preference reaches opening");
        openingPicker.Free();
        difficulty.Free();
    }

    internal void S15Date()
    {
        Crisis.PendingFirmwareDateLine = "hardware/Arcade";
        for (int lang = 0; lang < Loc.LangNames.Length; lang++)
        {
            Loc.SetLang(lang);
            string terms = DateChoiceDescription();
            if (terms.Contains("industry.") || terms.Contains("{0") || terms.Contains("{4"))
                throw new Exception("Unformatted date terms: " + Loc.LangNames[lang] + " " + terms);
        }
        Loc.SetLang(1);
        GD.Print("S15 PASS 08.15 firmware date copy resolves in " + Loc.LangNames.Length + " languages");
        _res.SetCashDuringPlay(100_000_000, "s15");
        GameMonth = 12 * 19 + 10;
        var team = _teamMgr.Teams.First();
        var assets = new IndustryDateAsset[] { new("plc", "s15-plc", "PLC", GameMonth, 2), new("bios", "s15-bios", "BIOS", GameMonth, 2) };
        Crisis.Assets.Add(assets[0]);
        QueueIndustryAuditForNewExposure();
        S15Check(_studioEvents.Count(e => e.Key == "industry-audit") == 1, "08.15 first exposure produces one reminder");
        RemoveStudioEvent("industry-audit");
        QueueIndustryAuditForNewExposure();
        S15Check(_studioEvents.All(e => e.Key != "industry-audit"), "08.15 same asset does not repeat reminder");
        Crisis.Assets.Add(assets[1]);
        QueueIndustryAuditForNewExposure();
        S15Check(_studioEvents.Count(e => e.Key == "industry-audit") == 1, "08.15 another asset posts a new reminder");
        long quote = DateRules.AuditTotal(assets, IndustryYear);
        var before = _res.Money;
        S15Check(ScheduleDateAudit(assets, team, quote) && _res.Money == before - quote && team.Task == TeamTask.Outsource &&
            _teamMgr.Teams.Where(t => t != team).All(t => !TeamHasDateAudit(t)), "08.15 all repairs charge once and reserve one team");
        var studio = new AIStudio { Name = "S15 Foundry", Money = 10_000_000, EmployeeCount = 40 };
        _competitor.Studios.Add(studio);
        var rival = new IndustryRivalFirm { Name = studio.Name, Type = "silicon", Asset = "foundry", Manufacturing = new() };
        MarketRivals.Firms.Add(rival);
        foreach (var asset in assets)
            S15Check(RecordIndustryRivalDateAsset(studio, asset.Kind, asset.Id, asset.Name, 2), $"01.8 register rival {asset.Kind}");
        var state = RivalDateState(CompetitorCompanyId(studio.Name));
        SettleIndustryDateEngineering();
        var batch = assets.Where(a => a.Kind == state.PendingAudit?.Single().Kind).ToArray();
        S15Check(batch.Length == 1 && state.AuditPaid == DateRules.AuditTotal(batch, IndustryYear), "01.8 funded rival pays the shared audit price");
        GameMonth = 240;
        var four = new IndustryDateAsset("plc", "s15-four", "Four digits", GameMonth - 12, 4) { MaintenanceDebt = 1 };
        var unknown = new IndustryDateAsset("project", "s15-unknown", "Undated", GameMonth - 12, 0) { MaintenanceDebt = 5 };
        var clear = DateRules.Close([four, unknown], GameMonth, CalendarYearAt);
        S15Check(!four.Exposed && !unknown.Exposed && clear.Claims == 0 && clear.ProductionResumes == -1,
            "four digits and routine maintenance debt carry no Y2K recall or stoppage");
        unknown.MaintenanceDebt = 6;
        S15Check(unknown.Exposed, "severe unreviewed legacy exposure still counts");
        var legacy = new IndustryRivalDateState { Assets = [four], Rollover = new(GameMonth, "recall",
            [new(four.Kind, four.Id)], DateRules.Claim(four), 4, GameMonth + 3) };
        S15Check(ValidRivalDate(legacy, GameMonth), "an old four-digit recall receipt remains readable");
        S15Check(CompleteDateAssets([four], [new(four.Kind, four.Id)], GameMonth).Length == 1 && four.Repaired == GameMonth,
            "the old paid audit completes even after the asset becomes exempt");
        SettleIndustryDateEngineering();
        S15Check(Crisis.Rollover == "recall" && Crisis.ClaimsDue == assets.Sum(DateRules.Claim), "08.15 unfinished repairs count at rollover");
        var receipt = state.Rollover;
        S15Check(receipt.Result == Crisis.Rollover && receipt.Claims == Crisis.ClaimsDue && receipt.TrustLost == Crisis.TrustLost &&
            receipt.ProductionResumes == Crisis.ProductionResumes && IndustryFactoryAvailability == 0 && IndustryRivalFactoryAvailability(rival) == 0,
            "01.8 unprotected assets cause identical recall losses and factory shutdowns");
        CollectRivalDateClaims();
        S15Check(state.ClaimsPaid > 0 && state.ClaimsDue < receipt.Claims, "01.8 rival pays recall claims from its own wallet");
        GameMonth = receipt.ProductionResumes;
        SettleIndustryDateEngineering();
        var restored = JsonSerializer.Deserialize<IndustryRivalDateState>(JsonSerializer.Serialize(state));
        S15Check(state.PendingAudit == null && receipt.Failed.Length == 2 && ValidRivalDate(restored, GameMonth) &&
            IndustryRivalFactoryAvailability(rival) == 1, "01.8 rival reopens on schedule and late repair preserves the saved recall");
        GameMonth += DateRules.AuditMonths;
        FinishDateAudit();
        S15Check(assets.All(a => a.Repaired >= 240) && team.Task == TeamTask.None && Crisis.Rollover == "recall",
            "08.15 cross-year batches complete and release team without erasing recall");
    }
}

public partial class GameManager
{
    internal void S15Releases()
    {
        var story = GetNode<StoryEvents>("StoryEvents");
        var gated = new[] { "steam_feature", "steam_award", "streamer", "subscription" };
        GameProject Release(int index) => new() {
            Name = $"S15 Release {index}", Platform = Platform.PC, FinalScore = 92, Sales = 100_000
        };
        S15Check(Enumerable.Range(0, 100).All(index => {
            var pool = story.BuildReleasePool(Release(index), _devMgr).Select(offer => offer.Id).ToArray();
            return pool.Contains("player_letters") && !pool.Intersect(gated).Any();
        }), "01.2 no digital events across 100 candidate pools in 1980, with early alternatives");
        GameMonth = 36;
        foreach (var id in new[] { "network.fixed_broadband", "media.Digital", "commerce.digital_payments" })
            S15Check(WorldTechnology.Record(new(id, "studio/s15-rival", WorldTechEvidenceKind.Actual,
                "ai_research", GameMonth, "s15-digital")), $"01.2 AI evidence for {id}");
        var later = story.BuildReleasePool(Release(100), _devMgr).Select(offer => offer.Id).ToArray();
        S15Check(gated.Take(3).All(later.Contains) && !later.Contains("subscription"),
            "01.2 AI technology in 1983 opens digital events; subscription still needs a proven service");
    }

    internal void S15Server()
    {
        _res.SetCashDuringPlay(100_000_000, "s15");
        var server = GetNode<ServerManager>("ServerManager");
        S15Check(server.UpgradeServer() && server.UpgradeServer(), "08.20 buys two server tiers");
        var tier = server.CurrentTier;
        var previous = ServerData.PreviousTier(tier);
        var quote = server.QuoteTierReduction(previous).Value;
        var balance = _res.Money;
        S15Check(server.DowngradeServer() && server.CurrentTier == previous && _res.Money == balance + quote.Recovery,
            "08.20 downgrade applies the quoted recovery and lower capacity");
        var empty = ServerData.Quote(previous, 0, false);
        var used = ServerData.Quote(previous, 20, false);
        S15Check(empty.Fee > 0 && used.Fee > empty.Fee, "08.20 running cost includes base and metered charges");
        var retirement = server.QuoteTierReduction(ServerTier.None).Value;
        balance = _res.Money;
        S15Check(server.RetireServer() && server.HasNoServer && server.MonthlyCost == 0 && _res.Money == balance + retirement.Recovery,
            "08.20 retirement recovers value and stops billing");
    }
}
