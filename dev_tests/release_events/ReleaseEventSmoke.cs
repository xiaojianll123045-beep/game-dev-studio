#if DEBUG
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Godot;

public partial class ReleaseEventSmoke : Node
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string Digital = "media.Digital";
    private const string Broadband = "network.fixed_broadband";
    private const string Payments = "commerce.digital_payments";
    private static readonly string[] Early = ["local_newspaper", "player_letters", "retail_reorder", "industry_bulletin"];
    private static readonly string[] DigitalOffers = ["streamer", "streamer_meme", "steam_feature", "steam_award",
        "humble_bundle", "major_review", "license_issue", "piracy", "ost_req", "collector_edition", "charity_stream"];

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static GameProject ReadyTitle(string name) => new()
    {
        Name = name, Genre = GameGenre.SIM, Theme = GameTheme.Modern, Platform = Platform.PC,
        PriceModel = PriceModel.BuyToPlay, SuggestedPrice = 45, EstimatedMonths = 12,
        GenreThemeCompatibility = .8f, GameplayScore = 90, GraphicsScore = 85,
        StoryScore = 85, AudioScore = 85, StabilityScore = 90, BugCount = 8, Scale = .4f,
        Phase = DevPhase.ReadyToRelease
    };

    public override async void _Ready()
    {
        GameManager gm = null;
        try
        {
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = GlobalSettings.SoundEnabled = false;
            gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.EnableIndustryHeadless();
            gm.SetIndustryReplaySeed(101);
            string awardCase = OS.GetCmdlineUserArgs().SingleOrDefault(arg => arg.StartsWith("--buy-bug=", StringComparison.Ordinal));
            gm.SetCareerOpening(1980, "NA", awardCase == null ? "2000000" : WorldOpening.For(1980).Area("NA").StandardCash);
            gm.Founder.HasCreated = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            gm.Paused = true;
            var story = gm.GetNode<StoryEvents>("StoryEvents");
            var dev = gm.GetNode<GameDevManager>("GameDevManager");
            var fans = gm.GetNode<FanManager>("FanManager");
            var inbox = (IList)typeof(GameManager).GetField("_studioEvents", Hidden).GetValue(gm);
            using var rules = JsonDocument.Parse(FileAccess.GetFileAsString("res://scripts/story_events/release_events.json"));
            var dependencies = rules.RootElement.GetProperty("Dependencies").EnumerateObject().ToArray();
            var ids = dependencies.Select(e => e.Name).ToArray();
            var balance = rules.RootElement.GetProperty("Early");
            double Value(string name) => balance.GetProperty(name).GetDouble();
            string EarlyKey(string id) => "story.release." + id + ".title";
            string Title(object item) => (string)item.GetType().GetProperty("ShortTitle").GetValue(item);
            GameManager.StudioEventOption[] Options(object item) =>
                (GameManager.StudioEventOption[])item.GetType().GetProperty("Options").GetValue(item);
            object ReadOffer(string key) => inbox.Cast<object>().Single(item => Title(item) == Loc.Tr(key));
            void OfferOnly(string id) => story.SetTriggeredEvents(ids.Where(other => other != id).ToList());

            GameProject Launch(string name, bool permitMeme = false, int bugs = 8, float stability = 90)
            {
                var project = ReadyTitle(name);
                project.BugCount = bugs;
                project.StabilityScore = stability;
                project.LaunchBugEventTriggered = !permitMeme;
                dev.Projects.Add(project);
                Check(!GameDevManager.NeedsPlaytestReview(project) || dev.TryApplyPlaytest(project, PlaytestChoice.Keep), "playtest readiness");
                dev.ReleaseGameDirect(project);
                Check(project.IsReleased && project.Market != null && dev.CompletedProjects.Contains(project), "normal release: " + name);
                return project;
            }

            if (awardCase != null)
            {
                Loc.SetLang(1);
                inbox.Clear();
                RunBuyBugAchievement(awardCase, gm, dev, Launch, () => OfferOnly("retail_reorder"),
                    () => Options(ReadOffer(EarlyKey("retail_reorder")))[0], () => story.SetTriggeredEvents(ids.ToList()),
                    (int)Value("RetailOrderCopies"));
                GetTree().Quit();
                return;
            }

            foreach (var item in dependencies)
                foreach (string tech in item.Value.EnumerateArray().SelectMany(group => group.EnumerateArray().Select(value => value.GetString())))
                    Check(WorldTechCatalog.PrerequisitesFor(tech) != null, "unknown dependency " + tech);

            Check(gm.CampaignStartYear == 1980 && !gm.WorldTechnology.IsAvailable(Digital), "1980 founding fixture");
            var gatedTitles = new HashSet<string>(StringComparer.Ordinal)
            {
                Loc.Tr("evt.steam_feature.title"), Loc.Tr("evt.steam_award.title"), Loc.Tr("evt.license_issue.title")
            };
            GameProject probe = null;
            var choices = new HashSet<string>();
            for (int n = 0; n < 100; n++)
            {
                story.SetTriggeredEvents(new()); // Sample independently against the same world and retained launch history.
                inbox.Clear();
                int first = inbox.Count;
                var project = Launch("1980 tape " + (n + 1), permitMeme: true);
                Check(!project.StreamerMemeDecisionPending && !story.GetTriggeredEvents().Any(id => DigitalOffers.Contains(id) || id == "subscription"), "early tech offer drawn");
                Check(!inbox.Cast<object>().Skip(first).Any(item => gatedTitles.Contains(Title(item))), "early Steam inbox offer");
                choices.UnionWith(story.GetTriggeredEvents());
                probe = project;
            }
            Check(choices.Overlaps(Early) && choices.Count > 4, "1980 draw coverage");
            GD.Print($"RELEASE EVENTS CASE 100 actual 1980 releases, 0 Steam offers, {choices.Count} distinct draws");

            foreach (int lang in new[] { 0, 1 })
            {
                Loc.SetLang(lang);
                foreach (string id in Early)
                {
                    OfferOnly(id);
                    var offer = story.BuildReleasePool(probe, dev).Single(x => x.Id == id);
                    Check(offer.Title == Loc.Tr(EarlyKey(id)) && !offer.Title.StartsWith("story.release.") &&
                        offer.Description.Contains(probe.Name) && !offer.OptionA.StartsWith("story.release.") &&
                        !offer.OptionA.Contains("{0"), "localized offer " + id);
                }
            }
            Loc.SetLang(1);
            foreach (string id in Early)
            {
                inbox.Clear();
                OfferOnly(id);
                var project = Launch("Early effect " + id);
                var option = Options(ReadOffer(EarlyKey(id)))[0];
                int copies = project.Sales, bugs = project.BugCount, diehard = fans.DiehardFans;
                float cash = gm.ResMgr.Money, revenue = project.Revenue, rep = dev.PublisherReputation;
                var launchReceipt = project.Market.Receipts.Single();
                int entry = gm.ResMgr.CashbookRevision;
                int log = project.DevLog.Count;
                Check(option.Apply() && !option.Apply() && project.DevLog.Count == log + 1, "one settlement " + id);
                switch (id)
                {
                    case "local_newspaper":
                        Check(Math.Abs(project.MonthlySalesBonus - Value("NewspaperDemandMultiplier")) < .0001 && project.Sales == copies, id);
                        break;
                    case "player_letters":
                        Check(bugs > 0 && project.BugCount == Math.Max(0, bugs - Value("LettersBugFixes")) &&
                            fans.DiehardFans == diehard + Value("LettersDiehardFans"), id);
                        break;
                    case "retail_reorder":
                        var order = project.Market.RegionalReceipts.Single();
                        Check(project.Sales == copies + Value("RetailOrderCopies") && order.Units == Value("RetailOrderCopies") &&
                            order.Gross == Math.Round(order.Units * project.Market.UnitValue * Value("RetailWholesaleShare"), MidpointRounding.AwayFromZero) &&
                            gm.ResMgr.CashbookRevision == entry + 1 && gm.ResMgr.Cashbook.Last().Detail == project.Name &&
                            Math.Abs(project.Revenue - revenue - order.Net) < .05 && Math.Abs(gm.ResMgr.Money - cash - order.Net) <= 1 &&
                            order.Net > 0 && project.Market.Receipts.Single() == launchReceipt, id);
                        break;
                    case "industry_bulletin":
                        Check(Math.Abs(dev.PublisherReputation - (rep + Value("BulletinPublisherReputation"))) < .0001, id);
                        break;
                }
            }
            GD.Print("RELEASE EVENTS CASE four early events have effects and settle once, English and Chinese labels resolved");

            gm.GameMonth = 36;
            Check(gm.CalendarYearAt(gm.GameMonth) == 1983, "1983 fixture");
            var initialWorld = gm.WorldTechnology;
            var campaign = (IndustryCampaignData)typeof(GameManager).GetProperty("Industry", Hidden).GetValue(gm);
            // Compare identical titles and month with controlled technology receipts on the live career ledger.
            var title = ReadyTitle("1983 test");
            title.FinalScore = 90;
            title.Sales = 200_000;
            title.IsReleased = true;
            story.SetTriggeredEvents(new());
            var rival = gm.GetNode<CompetitorAI>("CompetitorAI").Studios.First();
            string owner = GameManager.RivalTechCompany(rival.Name);
            void Discover(string tech)
            {
                if (!initialWorld.IsAvailable(tech))
                    initialWorld.Record(new(tech, owner, WorldTechEvidenceKind.Actual, "ai_research", gm.GameMonth, "release-fixture/" + tech));
            }
            HashSet<string> CandidateIds() => story.BuildReleasePool(title, dev).Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
            Discover(Broadband);
            Check(!CandidateIds().Overlaps(DigitalOffers), "broadband alone unlocked digital releases");
            Discover(Payments);
            Check(!CandidateIds().Overlaps(DigitalOffers), "digital payments alone unlocked the store");
            Discover(Digital);
            Check(initialWorld.FirstEvidence(Digital) is { Month: 36, Kind: WorldTechEvidenceKind.Actual } proof &&
                proof.CompanyId == owner && !initialWorld.HasAcquired(GameManager.PlayerTechCompany, Digital), "AI-only digital completion evidence");
            Check(CandidateIds().IsSupersetOf(DigitalOffers), "same month AI unlock did not reach candidate list");
            Check(!CandidateIds().Contains("subscription"), "store and payment technology cannot stand in for subscriptions");
            campaign.Commerce.Trials["subscription"] = new() { Pioneer = rival.Name, Started = 24 };
            Check(!CandidateIds().Contains("subscription"), "a subscription experiment is not a proven channel");
            campaign.Commerce.Trials["subscription"].Proven = gm.GameMonth;
            Check(CandidateIds().Contains("subscription"), "rival's proven subscription service did not unlock offer");
            OfferOnly("steam_feature");
            inbox.Clear();
            var digitalLaunch = Launch("Same-month Steam feature");
            Check(story.GetTriggeredEvents().Contains("steam_feature"), $"normal release did not draw Steam feature (score {digitalLaunch.FinalScore})");
            var committed = Options(ReadOffer("evt.steam_feature.title"))[1];
            GD.Print("RELEASE EVENTS CASE AI digital receipt creates same-month Steam offer at normal 1983 launch, subscription needs a proven channel");

            var digitalOnly = new WorldTechState(WorldTechCatalog.PrerequisitesFor);
            digitalOnly.Record(new(Digital, owner, WorldTechEvidenceKind.Actual, "ai_research", 36, "release-fixture/digital-only"));
            campaign.WorldTechnology = digitalOnly;
            story.SetTriggeredEvents(new());
            Check(CandidateIds().Contains("collector_edition") && !CandidateIds().Overlaps(new[] { "steam_feature", "streamer", "subscription" }),
                "digital media enables deluxe editions while remaining store prerequisites are missing");
            var digitalRetailProbe = ReadyTitle("Digital-only edition");
            digitalRetailProbe.Platform = Platform.Mobile;
            digitalRetailProbe.Market = new() { UnitValue = 45 };
            Check(!story.BuildReleasePool(digitalRetailProbe, dev).Any(offer => offer.Id == "retail_reorder"), "boxed order for a digital-only edition");

            var isolatedWorld = new WorldTechState(WorldTechCatalog.PrerequisitesFor);
            campaign.WorldTechnology = isolatedWorld;
            Check(committed.Apply() && !committed.Apply(), "queued decision lost its commitment when tech availability changed");
            story.SetTriggeredEvents(new());
            Check(!CandidateIds().Overlaps(new[] { "modding", "level_editor", "dlc_plan" }), "tools/expansion without world tech");
            isolatedWorld.Record(new("tools.game_mod_kit", owner, WorldTechEvidenceKind.Actual, "ai_research", 36, "release-fixture/tools"));
            Check(CandidateIds().IsSupersetOf(new[] { "modding", "level_editor" }) && !CandidateIds().Contains("dlc_plan"), "mod tools gate");
            isolatedWorld.Record(new("media.Disc", owner, WorldTechEvidenceKind.Actual, "ai_research", 36, "release-fixture/disc"));
            Check(CandidateIds().Contains("dlc_plan"), "one qualifying expansion medium is sufficient");
            EventModDB.MergeFromJson("""
                [{"id":"release_opt_in","title":"A mod offer","description":"Probe","requiredTech":["media.Digital"]},
                 {"id":"release_legacy","title":"A legacy mod offer","description":"Probe"},
                 {"id":"release_invalid","title":"A bad mod offer","description":"Probe","requiredTech":"media.Digital"}]
                """);
            Check(CandidateIds().Contains("release_legacy") && !CandidateIds().Overlaps(new[] { "release_opt_in", "release_invalid" }), "mod technology filter");
            campaign.WorldTechnology = initialWorld;
            Check(CandidateIds().Contains("release_opt_in"), "mod technology receipt");
            EventModDB.CustomEvents.Clear();

            // Exercise the existing restore path for a saved, pending streamer choice in a world without streaming tech.
            campaign.WorldTechnology = isolatedWorld;
            title.LaunchBugEventTriggered = title.StreamerMemeDecisionPending = true;
            title.BugCount = 6;
            dev.CompletedProjects.Add(title);
            inbox.Clear();
            story.RestoreReleaseDecisions(dev);
            story.RestoreReleaseDecisions(dev);
            var meme = Options(ReadOffer("evt.streamer_meme.title"))[1];
            Check(meme.Apply() && !meme.Apply() && title.LaunchBugEventTriggered && !title.StreamerMemeDecisionPending &&
                title.BugCount == 3 && title.Sales == 204000, "restored streamer commitment settles once");
            GD.Print("RELEASE EVENTS CASE mod and expansion gates, existing queued and restored offers preserved");
            GetTree().Quit();
            GD.Print("RELEASE EVENTS PASS");
        }
        catch (Exception e)
        {
            GD.PrintErr("RELEASE EVENTS FAIL " + e);
            GetTree().Quit(1);
        }
    }
}
#endif
