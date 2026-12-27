using Godot;
using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Collections.Generic;

public partial class S16Probe : Node
{
    public override async void _Ready()
    {
        try
        {
            GlobalSettings.EnsureLoaded();
            GlobalSettings.IndustryCareerStarted = true;
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = GlobalSettings.AutoSaveEnabled = false;
            GD.Seed(198001);
            var game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            game.EnableIndustryHeadless();
            game.SetIndustryReplaySeed(198001);
            game.Founder.HasCreated = true;
            game.Paused = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(game);
            GetTree().CurrentScene = game;
            for (int frame = 0; frame < 180 && game.Engines.Count == 0; frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (game.Engines.Count == 0) throw new InvalidOperationException("Game initialization timed out");
            game.RunS16(OS.GetCmdlineUserArgs().FirstOrDefault());
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }
}

public partial class GameManager
{
    private static void S16Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static object S16Call(object target, string method, params object[] args) => target.GetType()
        .GetMethod(method, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
        .Invoke(target, args);

    private static System.Collections.Generic.IEnumerable<Label> S16Labels(Node node) =>
        node.GetChildren().SelectMany(child => child is Label label ? [label] : S16Labels(child));

    internal void RunS16(string id)
    {
        var story = GetNode<StoryEvents>("StoryEvents");
        switch (id)
        {
            case "08.09":
                var team = new Team { Members = [_empMgr.Employees.First()] };
                _teamMgr.Teams.Clear();
                _teamMgr.Teams.Add(team);
                _res.Money = 100000;
                float cash = _res.Money;
                int ledger = _res.Cashbook.Count;
                S16Check(!_staffAutoTeamBuilding && _res.QuoteTeamBuilding(null) > 0, "manual default and quote");
                ProcessStaffTeamBuilding();
                var offer = _studioEvents.Single(e => e.Key == "staff-auto-team-building:" + GameMonth);
                S16Check(_res.Money == cash && _res.Cashbook.Count == ledger, "no unapproved spend");
                S16Check(offer.Options[0].Apply() && _res.Money < cash && _res.Cashbook.Count == ledger + 1, "accepted offer posts expense");
                break;
            case "08.01":
                var prankStaff = new Employee { Id = 240, Fatigue = 35 };
                var affectedTeam = new Team { Members = [prankStaff], Task = TeamTask.DevelopGame,
                    CurrentProject = new GameProject { EstimatedMonths = 6 } };
                S16Call(story, "ReserveMediationTime", new[] { affectedTeam }.AsEnumerable());
                S16Check(affectedTeam.CurrentProject.EstimatedMonths > 6 && prankStaff.Fatigue > 35, "mediation takes work time");
                RunPrank(0, true);
                RunPrank(1, false);
                void RunPrank(int choice, bool promoted)
                {
                    prankStaff.Fatigue = 35;
                    var audience = _fanMgr.CasualFans;
                    story.QueuePrankDecision(prankStaff, _fanMgr);
                    var decision = _studioEvents.Last();
                    S16Check(decision.Options.Length == 2 && decision.Options[choice].Apply(), "prank responds to both choices");
                    S16Check(promoted ? _fanMgr.CasualFans > audience && prankStaff.Fatigue > 35 :
                        _fanMgr.CasualFans == audience && prankStaff.Fatigue < 35, "audience growth competes with workload reduction");
                }
                break;
            case "08.03":
                var clone = new GameProject { Name = "Clone fixture", Sales = 100000, FinalScore = 80 };
                var letter = story.BuildReleasePool(clone, _devMgr).Single(e => e.Id == "clone_game");
                S16Check(letter.CostA.Amount > 0 && letter.OptionA.Contains(Loc.Tr("ui.sales")), "paid option describes sales effect");
                float initialBonus = clone.MonthlySalesBonus;
                letter.OnA();
                S16Check(clone.MonthlySalesBonus > initialBonus, "lawyer letter changes sales expectation");
                var art = story.BuildReleasePool(clone, _devMgr).Single(e => e.Id == "art_poach");
                float graphics = clone.GraphicsScore;
                art.OnA();
                S16Check(art.CostA.Amount > 0 && clone.GraphicsScore == graphics + 3, "art retention applies its advertised effect");
                break;
            case "08.02":
                var refund = new GameProject { Name = "Refund fixture", IsReleased = true, FinalScore = 50, Revenue = 100000 };
                _devMgr.CompletedProjects.Add(refund);
                var refundOffer = story.BuildReleasePool(refund, _devMgr).Single(e => e.Id == "refund_wave");
                int refundEntries = _res.Cashbook.Count;
                S16Check(refundOffer.OnD() && refund.Revenue == 100000 && _res.Cashbook.Count == refundEntries, "patch precedes refunds without an upfront charge");
                var patch = _devMgr.Projects.Single(p => p.BaseProject == refund);
                story.FinishRefundPatch(patch);
                story.FinishRefundPatch(patch);
                S16Check(refund.Revenue == 95000 && _res.Cashbook.Count == refundEntries + 1, "refund settled once after patch");
                break;
            case "08.04":
                foreach (var trait in new[] { EmployeeTrait.Genius, EmployeeTrait.Ambitious })
                {
                    var talent = new Employee { Id = 250 + (int)trait, Salary = 5000, MonthsEmployed = 30, Trait = trait, Satisfaction = 80 };
                    _empMgr.Employees.Add(talent);
                    for (int attempts = 0; attempts < 150 && talent.PendingRaise == null; attempts++) story.PickPersonalityEvent(talent);
                    S16Check(talent.PendingRaise is { } quote && quote.Target > talent.Salary, $"{trait} offers a real raise");
                    var request = talent.PendingRaise;
                    S16Check(SettleSalaryRequest(talent, request, request.Target) && talent.Salary == request.Target, $"{trait} retained with concrete raise");
                }
                void Discover(string id)
                {
                    if (WorldTechnology.IsAvailable(id)) return;
                    foreach (var dependency in WorldTechCatalog.PrerequisitesFor(id)) Discover(dependency);
                    WorldTechnology.Record(new(id, PlayerTechCompany, WorldTechEvidenceKind.Actual, "ai_research", GameMonth, "s16/" + id));
                    S16Check(WorldTechnology.IsAvailable(id), "world technology evidence registered: " + id);
                }

                S16Check(!EraOnline && !BlackSwanManager.CanRunTemplate(4, this), "opening fixture lacks broadband and advanced AI");
                story.TriggerReviewBomb();
                S16Check(!story.PreorderTrustCollapsePending, "offline release does not queue a review bomb");
                Discover("network.fixed_broadband");
                Discover("commerce.digital_payments");
                S16Check(!StoryEvents.ReleaseDependenciesAllow(this, "streamer") && !StoryEvents.ReleaseDependenciesAllow(this, "streamer_meme"),
                    "online payment alone does not create a streaming ecosystem");
                Discover("video");
                Discover("ml_ai");
                S16Check(StoryEvents.ReleaseDependenciesAllow(this, "streamer") && StoryEvents.ReleaseDependenciesAllow(this, "streamer_meme") &&
                    BlackSwanManager.CanRunTemplate(4, this), "streamer and technology leap qualify immediately upon verified discovery");
                story.TriggerReviewBomb();
                var free = new GameProject { PriceModel = PriceModel.Free };
                var next = new GameProject { PriceModel = PriceModel.BuyToPlay };
                story.AssignTrustCollapseToRelease(free);
                story.AssignTrustCollapseToRelease(next);
                S16Check(story.TrustCollapseLaunchFactor(free) == 1 && story.TrustCollapseLaunchFactor(next) < 1, "only next qualifying release receives launch impact");
                break;
            case "08.05":
                var press = new GameProject { Name = "Press fixture", FinalScore = 75 };
                _devMgr.PlayerTrust = 100;
                var deal = story.BuildReleasePool(press, _devMgr).Single(e => e.Id == "review_war");
                S16Check(deal.CostA.Amount > 0, "bribe costs money");
                int tries = 0;
                while (_devMgr.PlayerTrust == 100 && tries++ < 100) deal.OnA();
                S16Check(_devMgr.PlayerTrust < 100 && _devMgr.TrustHistory.Last() == _devMgr.PlayerTrust, "exposure reduces and records trust");
                GD.Print($"S16 exposure {tries} draws, trust {_devMgr.PlayerTrust}");
                break;
            case "08.06":
                var first = new GameProject { Name = "First", FinalScore = 90, Sales = 10000000 };
                var second = new GameProject { Name = "Second", FinalScore = 90, Sales = 10000000 };
                S16Check(story.BuildReleasePool(first, _devMgr).Any(x => x.Id == "acquisition"), "first acquisition is eligible");
                story.TryMarkCampaignEvent(StoryEvents.ReleaseEventKey(first, "acquisition"));
                S16Check(!story.BuildReleasePool(first, _devMgr).Any(x => x.Id == "acquisition") &&
                    story.BuildReleasePool(second, _devMgr).Any(x => x.Id == "acquisition"), "first cannot repeat, second is eligible");
                using (var json = System.Text.Json.JsonDocument.Parse("{\"id\":\"acquisition\",\"releaseDefinition\":{\"Disabled\":true}}"))
                {
                    EventModDB.CustomEvents.Add(json.RootElement.Deserialize<Dictionary<string, JsonElement>>());
                    S16Check(!story.BuildReleasePool(second, _devMgr).Any(x => x.Id == "acquisition"), "mod disables data-defined acquisition");
                    EventModDB.CustomEvents.RemoveAt(EventModDB.CustomEvents.Count - 1);
                }
                break;
            case "08.07":
                const int awardYear = 1980;
                float score = MarketSystemEx.AnnualStudioScore(_devMgr.PublisherReputation * 100, _fanMgr.TotalFans);
                _res.Money = 200000000;
                S16Check(score == MarketSystemEx.AnnualStudioScore(_devMgr.PublisherReputation * 100, _fanMgr.TotalFans), "cash is excluded");
                var candidate = GetNode<CompetitorAI>("CompetitorAI").Studios.Where(s => !s.IsAcquired).OrderByDescending(s => MarketSystemEx.AnnualStudioScore(s.Reputation, s.Fans)).First();
                _marketSys.HoldAwards(awardYear);
                var expected = score > MarketSystemEx.AnnualStudioScore(candidate.Reputation, candidate.Fans) ? Founder.CompanyName : candidate.Name;
                S16Check(_marketSys.AwardHistory[$"{awardYear}_studio_of_year"] == expected, "published winner follows same score");
                break;
            case "08.08":
                var qualified = new GameProject { Name = "Met promise", IsReleased = true, OriginalReleaseMonth = 12, FinalScore = 90 };
                _devMgr.CompletedProjects.Add(qualified);
                _devMgr.PlayerTrust = 80;
                for (GameMonth = 13; GameMonth <= 18; GameMonth++) ApplyInactiveStudioTrustChange();
                S16Check(_devMgr.PlayerTrust == 80, "no decay in first six months");
                GameMonth = 12 + StoryEventBalance.Config.Trust.InactiveMonths;
                ApplyInactiveStudioTrustChange();
                S16Check(_devMgr.PlayerTrust < 80, "long inactivity causes decay");
                using (var holder = new VBoxContainer())
                {
                    var refresh = AddTrustRecoveryAction(holder);
                    refresh();
                    var action = holder.GetChildren().OfType<Button>().Single();
                    float before = _devMgr.PlayerTrust;
                    action.EmitSignal(Button.SignalName.Pressed);
                    float repaired = _devMgr.PlayerTrust;
                    action.EmitSignal(Button.SignalName.Pressed);
                    S16Check(repaired > before && action.Disabled && _devMgr.PlayerTrust == repaired, "recovery action respects cooldown");
                }
                var staff = new Employee { Id = 240, Salary = 4000 };
                S16Check(MarketTreatmentMorale(staff, 2000) > MarketTreatmentMorale(staff, 8000), "morale tracks wage treatment");
                break;
            case "08.10":
                GameMonth = 19 * 12;
                int original = _res.Cashbook.Count;
                CheckPerformanceMilestones();
                S16Check(_res.Cashbook.Count == original, "year 20 doesn't pay a weak company");
                var major = StoryEventBalance.Config.Milestones.Single(m => m.Id == "major");
                S16Check(!major.Earned(19, long.MaxValue, double.MaxValue, 100) && major.Earned(20, 5000000, 0, 50), "year and performance thresholds");
                _devMgr.CompletedProjects.Add(new GameProject { IsReleased = true, Sales = 5000000 });
                while (_empMgr.Employees.Count < 50) _empMgr.Employees.Add(new Employee());
                _res.EarnMoney(major.Cash, "era_milestone");
                CheckPerformanceMilestones();
                CheckPerformanceMilestones();
                S16Check(_res.Cashbook.Count(e => e.Category == "era_milestone") == 1 && story.HasCampaignEvent("performance-milestone/major"), "legacy payout not duplicated");
                break;
            case "08.11":
                var swan = BlackSwanManager.CreateEconomicCrisis();
                BlackSwanManager.StartEvent(this, swan);
                var crisisOption = _studioEvents.Single(e => e.Key == "black_swan:" + swan.Id);
                S16Check(crisisOption.Message == swan.Description && crisisOption.Options.Length == 3, "description and three responses");
                var work = new GameProject();
                float disruption = BlackSwanManager.GetSalesModifier(work);
                S16Check(crisisOption.Options[2].Apply() && swan.PlayerResponded && BlackSwanManager.GetSalesModifier(work) == disruption && disruption < 1,
                    "accepting the event leaves the actual sales disruption in place");
                break;
            case "08.12":
                var active = new GameProject { Name = "Midpoint", Phase = DevPhase.Developing, EstimatedMonths = 6, DevelopmentCost = 100000 };
                _devMgr.Projects.Add(active);
                _teamMgr.Teams.Add(new Team { CurrentProject = active, Task = TeamTask.DevelopGame });
                S16Call(_devMgr, "ShowDevelopmentChoice", active, false, "Midpoint", "Before", "A", "B", (Action)(() => active.BugCount += 10),
                    (Action)(() => active.EstimatedMonths += 1), Colors.Gray, null, true);
                var mid = _studioEvents.Single(e => e.ShortTitle == "Midpoint");
                S16Check(mid.Options.Length == 3 && mid.Options[2].Apply() && active.BugCount == 0 && active.EstimatedMonths == 6, "keep plan has no impacts");
                var priced = new CrisisOption { LabelKey = "crisis.server_emergency", Effects = new() { ["money"] = -10000 } };
                S16Check(CrisisEventTree.ChoiceCost(priced, active) == 5000, "crisis charge scales with actual budget");
                break;
            case "08.16":
                GameMonth = 120;
                _legacySys.CheckSuccession();
                S16Check(_legacySys.DeferSuccession(), "postpone available");
                _legacySys.CheckRetirementSuccession();
                _legacySys.CheckSuccession();
                S16Check(!_legacySys.TryChooseHeir(HeirType.TechArchitect), "same-year entrances honor postponement");
                GameMonth += 12;
                _legacySys.CheckSuccession();
                S16Check(SuccessionResearchSpeed == 1 && _legacySys.TryChooseHeir(HeirType.TechArchitect) && SuccessionResearchSpeed > 1, "next year and actual research multiplier");
                break;
            case "08.17":
                // Both loss and profit at the old 30-year threshold must leave play unchanged.
                GameMonth = 29 * 12 - 1;
                _res.MonthlyExpense = 200;
                _res.MonthlyIncome = 100;
                S16Check(HasStudioClock && !GetTree().Paused, "late losing studio has a clock");
                GameMonth++;
                _res.MonthlyIncome = 300;
                S16Check(HasStudioClock && !GetTree().Paused && GetTree().GetFirstNodeInGroup("studio_ending_screening") == null,
                    "crossing the 30-year threshold does not stop play or start a screening");
                break;
            case "08.18":
                _res.Money = 1000000;
                _fanMgr.CasualFans = 10000;
                _fanMgr.DiehardFans = 0;
                var tiers = StoryEventBalance.Config.FanMeetings;
                var small = tiers.Single(t => t.Size == "small");
                S16Check(tiers.Select(t => t.Cost).Distinct().Count() == 3 && tiers.Select(t => t.Cooldown).Distinct().Count() == 3 &&
                    tiers.Select(t => t.Conversion).Distinct().Count() == 3, "three different tiers");
                S16Check(_fanMgr.HoldFanEvent(small) && _fanMgr.DiehardFans > 0 && _fanMgr.FanEventCooldown == small.Cooldown &&
                    _res.Money == 1000000 - small.Cost && !_fanMgr.HoldFanEvent(small), "small event settles and applies cooldown");
                break;
            case "08.19":
                using (var card = new VBoxContainer())
                {
                    AddBrandProfile(card, _brandSys, _devMgr);
                    S16Check(card.GetChildCount() > 0 && S16Labels(card).Any(l => l.Text == Loc.Tr("sim.brand.title")), "company detail includes brand axes");
                }
                break;
            case "08.21":
                _lottery = LotteryStation.ParseJson("", (delta, reason) => true, 1980, 1, 31337, () => true);
                LotteryStation.Result prize = default;
                for (int i = 0; i < 100 && (prize == null || prize.revealedPrize <= 0); i++)
                    prize = Lottery.Scratch(Lottery.BuyScratch().ticketId);
                S16Check(prize != null && prize.revealedPrize > 0, "winning scratch card");
                NotifyScratchPrize(prize);
                NotifyScratchPrize(prize);
                var notice = _studioEvents.Single(e => e.IndustrySource?.Detail == "scratch");
                S16Check(notice.Options.Length == 1 && !notice.CanMarkRead && notice.Valid(), "winning ticket retains claim action");
                var reference = LotteryStation.ParseJson("", (delta, reason) => true, 1980, 1, 31337, () => true);
                int drawDay = Lottery.NextDigitDay();
                reference.Advance(drawDay);
                var matching = Lottery.BuyDigit(reference.LatestDigitDraw().Numbers());
                _settledBusinessDays = drawDay - 1;
                LotteryAdvanceDay();
                S16Check(Lottery.GetTicket(matching.ticketId).status == LotteryStation.Status.WIN &&
                    _studioEvents.Any(e => e.IndustrySource?.Detail == "draw" && e.IndustrySource.Month == drawDay && e.Options.Length == 1),
                    "scheduled draw posts actionable win");
                int deadline = Lottery.GetTicket(prize.ticketId).claimUntilDay;
                _settledBusinessDays = deadline - LotteryStation.ClaimReminderDays - 1;
                LotteryAdvanceDay();
                S16Check(_studioEvents.Any(e => e.IndustrySource?.Detail == "deadline" && e.IndustrySource.Month == deadline), "seven-day reminder delivered");
                S16Check(Lottery.Claim(prize.ticketId).claimedCount > 0 && !notice.Valid(), "claimed notice invalidated");
                break;
            case "07.25":
                QueueStudioReport("fixture", "report", GameMonth, "1", "FYI 1", "Message", Colors.Gray);
                QueueStudioEvent("FYI 2", "Message", Colors.Gray);
                S16Check(!_studioEvents.Any(e => e.ShortTitle.StartsWith("FYI ")), "pure reports do not enter the inbox");
                _studioEvents.Add(new StudioEvent("Legacy FYI", "Message", Colors.Gray, [], "legacy-fyi", null));
                QueueStudioEvent("Decision", "Message", Colors.Gray, new StudioEventOption("Choose", () => true));
                S16Check(MarkStudioReportsRead() == 1 && _studioEvents.Any(e => e.ShortTitle == "Decision"), "read-all preserves decision");
                StudioEvent Urgent(string kind) => new(kind, "", Colors.Red, [new StudioEventOption("Choose", () => true)], kind, null)
                    { Tone = IndustryAlertTone.Red, IndustrySource = new(kind), IndustryDecision = true, UrgentDecision = true, CreatedMonth = GameMonth };
                var audit = Urgent("audit");
                var rescue = Urgent("rescue");
                var report = new StudioEvent("Red FYI", "Message", Colors.Red, [], "red-fyi", null)
                    { Tone = IndustryAlertTone.Red, CreatedMonth = GameMonth };
                _studioEvents.AddRange([audit, rescue, report]);
                S16Check(NextUrgentStudioEvent() == rescue && NextStudioRedEvent() == report,
                    "urgent priority is separate from informational red reports");
                _lastRedPresentationMonth = GameMonth;
                S16Check(NextUrgentStudioEvent() == rescue && NextStudioRedEvent() == null && PendingStudioRedCount >= 2,
                    "same-month red report limit does not suppress an urgent decision");
                break;
            default: throw new ArgumentException(id);
        }
        GD.Print("S16_PASS " + id);
    }
}
