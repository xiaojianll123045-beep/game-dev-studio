#if DEBUG
using Godot;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

public partial class IndustryEarlyYearsQa : Node
{
    private const string Prefix = "INDUSTRY EARLY YEARS QA ";
    private const string Slot = "user://early-years.json";
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly IndustryCrisisBalance Balance = JsonSerializer.Deserialize<IndustryCrisisBalance>(
        Godot.FileAccess.GetFileAsString("res://scripts/industry_crisis/balance_config.json"));
    private static readonly DateOnly Epoch = new(1980, 1, 1);
    private readonly List<object> evidence = new();
    private GameManager game;
    private string scenario;
    private string step = "startup";
    private int Month => game.GameMonth;
    private ResourceManager Cash => game.ResMgr;
    private GameDevManager Dev => game.GetNode<GameDevManager>("GameDevManager");
    private IndustryCampaignData World => Get<IndustryCampaignData>(game, "Industry");
    private IndustryCrisisState Crisis => World.Crisis;
    private Team Crew => game.GetNode<TeamManager>("TeamManager").Teams.First();
    private Employee Founder => game.GetNode<EmployeeManager>("EmployeeManager").Employees.Single(e => e.IsFounder);

    public override async void _Ready()
    {
        int exit = 0;
        try
        {
            scenario = OS.GetCmdlineUserArgs().Single();
            string profile = OS.GetEnvironment("APPDATA");
            string relative = Path.GetRelativePath(profile, OS.GetUserDataDir());
            Require(!Path.IsPathRooted(relative) && !relative.StartsWith("..") && !SteamManager.Initialized, "profile isolation");
            GD.Seed(19801985);
            await Frame();
            if (scenario == "returning")
            {
                await StartCareer(guide: true);
                Require(Crisis.FirstCareer && Crisis.RescueEnabled, "origin career must be guided");
                await DisposeCareer();
            }
            await StartCareer(guide: scenario != "skip");
            switch (scenario)
            {
                case "compact": await DateChoice(2); break;
                case "holiday": case "holiday-window": await Holiday(); break;
                case "crash": await Crash(); break;
                case "skip": case "returning": await Disabled(); break;
                case "wide-loss": case "bank-loss": case "wide-low": await Roadmap(); break;
            }
        }
        catch (Exception ex)
        {
            exit = 1;
            GD.Print($"{Prefix}BUG {scenario} [{step}] {ex}");
            evidence.Add(new { step, error = ex.ToString() });
        }
        if (IsInstanceValid(game)) await DisposeCareer();
        File.WriteAllText(ProjectSettings.GlobalizePath("user://evidence.json"),
            JsonSerializer.Serialize(evidence, new JsonSerializerOptions { WriteIndented = true }));
        if (exit == 0) GD.Print(Prefix + "PASS " + scenario);
        GetTree().Quit(exit);
    }

    private async Task StartCareer(bool guide, string slot = null)
    {
        step = "career";
        GlobalSettings.EnsureLoaded();
        Loc.SetLang(1);
        GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = GlobalSettings.AutoSaveEnabled = false;
        GlobalSettings.WindowGuidesEnabled = false;
        GlobalSettings.ReportPopupsEnabled = false;
        StudioSaveLibrary.ActivePath = slot;
        GlobalSettings.CustomSavePath = slot ?? "";
        GlobalSettings.SaveSlot = 1;
        GlobalSettings.NewGame = slot == null;
        GlobalSettings.LoadGame = slot != null;
        if (slot == null) GlobalSettings.TutorialCompleted = false;
        game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        game.Paused = true;
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        if (slot == null)
        {
            await Wait(() => game.FindChild("CareerOpening", true, false) is ConfirmationDialog { Visible: true }, "opening form");
            var opening = (ConfirmationDialog)game.FindChild("CareerOpening", true, false);
            var year = (OptionButton)opening.FindChild("OpeningYear", true, false);
            int index = Array.IndexOf(WorldOpening.Years, Epoch.Year);
            year.Select(index);
            year.EmitSignal(OptionButton.SignalName.ItemSelected, index);
            Press(opening.GetOkButton());
            await Wait(() => Named(game, "FounderStart") != null, "founder form");
            ((LineEdit)game.FindChild("FounderCompanyInput", true, false)).Text = "Early Years QA";
            Press(Named(game, "FounderTrait" + (int)FounderTrait.Business));
            foreach (int skill in new[] { 0, 0, 0, 1, 1, 2, 2, 2 }) Press(Named(game, "FounderPlus" + skill));
            Press(Named(game, "FounderStart"));
            await Wait(() => Named(game, guide ? "StartTutorial" : "DeclineTutorial")?.IsVisibleInTree() == true,
                "tutorial choice");
            Press(Named(game, guide ? "StartTutorial" : "DeclineTutorial"));
        }
        await Wait(() => game.HasStudioClock && game.UiLayer?.FindChild("ToggleTime", true, false) != null, "studio HUD");
        game.SetProcess(false);
        game.Paused = true;
        Note("all", "正常", slot == null ? "studio founded" : "career reloaded", new
        {
            game.Founder.CompanyName, guide, Crisis.FirstCareer, Crisis.RescueEnabled, Crisis.Seed,
            employees = Crew.Members.Count, cash = Cash.Money, game.SettledBusinessDays
        });
    }

    private async Task DisposeCareer()
    {
        foreach (var player in game.FindChildren("*", "AudioStreamPlayer", true, false).OfType<AudioStreamPlayer>())
        {
            player.Stop();
            player.Stream = null;
        }
        game.QueueFree();
        await Wait(() => !IsInstanceValid(game), "career disposal");
    }

    private void Note(string qa, string mode, string description, object values)
    {
        evidence.Add(new { qa, mode, description, month = Month, date = Epoch.AddMonths(Month).ToString("yyyy-MM"), values });
        if (description != "month closed") GD.Print(Prefix + description + " " + JsonSerializer.Serialize(values));
    }

    private static void Require(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    private static T Get<T>(object owner, string name)
    {
        if (owner.GetType().GetProperty(name, Members) is { } property) return (T)property.GetValue(owner);
        return (T)owner.GetType().GetField(name, Members).GetValue(owner);
    }

    private static void Call(object owner, string name, params object[] args) =>
        owner.GetType().GetMethods(Members).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(owner, args);

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    private async Task Wait(Func<bool> test, string description)
    {
        for (int i = 0; i < 240; i++)
        {
            if (test()) return;
            await Frame();
        }
        throw new InvalidOperationException("waiting for " + description);
    }

    private static Button Named(Node scope, string id) => scope?.FindChild(id, true, false) as Button;
    private static Button[] Buttons(Node scope) => scope?.FindChildren("*", "Button", true, false).OfType<Button>()
        .Where(b => b.IsVisibleInTree() && !b.IsQueuedForDeletion()).ToArray() ?? Array.Empty<Button>();
    private static string[] Labels(Node scope) => scope?.FindChildren("*", "Label", true, false).OfType<Label>()
        .Where(l => l.IsVisibleInTree()).Select(l => l.Text).ToArray() ?? Array.Empty<string>();
    private static void Press(Button button)
    {
        Require(button != null && button.IsVisibleInTree() && !button.Disabled, "missing or disabled action " + button?.Text);
        button.EmitSignal(Button.SignalName.Pressed);
    }

    private IDictionary<string, int> Inbox() => Get<IEnumerable>(game, "_studioEvents").Cast<object>()
        .Where(e => Get<string>(e, "Key")?.StartsWith("industry", StringComparison.Ordinal) == true)
        .ToDictionary(e => Get<string>(e, "Key"), e => Get<int>(e, "CreatedMonth"));
    private string OpenKey => Get<object>(game, "_openStudioEvent") is { } e ? Get<string>(e, "Key") : null;
    private Control Detail => Get<Control>(game, "_studioEventDetail");
    private async Task Present(string key)
    {
        for (int i = 0; i < 15; i++)
        {
            game._Process(0);
            Call(game, "RefreshStudioInboxBadge");
            if (OpenKey == key) return;
            if (OpenKey != null)
            {
                var acknowledge = Named(Detail, "AcknowledgeReport");
                if (acknowledge?.IsVisibleInTree() == true) Press(acknowledge);
                else Call(game, "CloseStudioEventDetail");
            }
            await Frame();
        }
        throw new InvalidOperationException("event did not present automatically: " + key + "; inbox=" + string.Join(",", Inbox().Keys));
    }

    private async Task Choose(string eventKey, string label)
    {
        await Present(eventKey);
        Press(Buttons(Detail).SingleOrDefault(b => b.Text == Loc.Tr(label)));
        await Frame();
    }

    private void CloseMonth(string mode, GameProject project = null)
    {
        if (project?.StagePlan is { PlannerId: 0 } plan)
            Require(Dev.AssignStagePlanner(project, plan, Founder) || Dev.AssignStagePlanner(project, plan, null), "planner assignment");
        int before = Month;
        float cashBefore = Cash.Money;
        var last = Cash.Cashbook.LastOrDefault();
        // Advance the real business-day drain and all monthly phases without wall-clock waiting.
        Call(game, "OnMonthEnd");
        Require(Month == before + 1 && game.SettledBusinessDays == Epoch.AddMonths(Month).DayNumber - Epoch.DayNumber &&
            game.IndustryTech.LastSettledMonth == Month && Crisis.LastTick == Month, "incomplete monthly settlement at " + before);
        int cursor = last == null ? -1 : Cash.Cashbook.ToList().FindLastIndex(e => ReferenceEquals(e, last));
        Require(last == null || cursor >= 0, "cashbook cursor expired");
        Note("all", mode, "month closed", new
        {
            cashBefore, cashAfter = Cash.Money, rigid6 = game.IndustrySixMonthExpenses(), game.SettledBusinessDays,
            demand = game.IndustryCrisisDemandFactor, World.Rivals.Crisis, Crisis.RescuePending, Crisis.RescueFromLoss,
            inbox = Inbox(), cashbook = Cash.Cashbook.Skip(cursor + 1).ToArray(),
            sales = Dev.ReleasedGameSources().Select(p => new { p.Name, receipt = p.Market?.Receipts.LastOrDefault(r => r.Month == Month) }).Where(s => s.receipt != null).ToArray(),
            architecture = game.IndustryTech.ArchitecturePerformance, history = game.IndustryTech.HistoricalPerformance,
            address = game.IndustryTech.AddressWindowKB, project = project == null ? null : Project(project)
        });
    }

    private void ToMonth(int target, string mode = "正常", GameProject project = null)
    {
        while (Month < target) CloseMonth(mode, project);
    }

    private static object Project(GameProject p) => new
    {
        p.Name, p.DesktopId, p.Scale, phase = p.Phase.ToString(), p.MonthsSpent, p.EstimatedMonths, p.DevProgress,
        p.TechDebt, p.MemoryUsage, p.MemoryOverLimit, p.DevelopmentCost, p.PublishedReviewScore, p.Sales, p.Revenue,
        plan = p.StagePlan?.Target.ToString()
    };

    private GameProject Create(string name, float scale, int estimate, float price = -1, DesignBlueprint blueprint = null)
    {
        var p = Dev.CreateProject(false, name, GameGenre.SIM, GameTheme.Modern, Platform.PC, estimate,
            MarketingStrategy.LowKey, 0, scale, customPrice: price, blueprint: blueprint);
        Require(p != null, "creation rejected for " + name);
        return p;
    }

    private void Start(GameProject p) => Require(Dev.StartDevelopment(p, Crew), "start production: " + p.Name);

    private async Task Publish(GameProject p)
    {
        game.CloseAll();
        var popup = new GameDevPopup(game);
        game.SetDevPopup(popup);
        popup.Show();
        popup.ShowProjectStatus(p);
        var panel = game.UiLayer.GetChildren().OfType<Panel>().Last();
        if (GameDevManager.NeedsPlaytestReview(p))
            Press(Buttons(panel).SingleOrDefault(b => b.Text == PlaytestText.Get("Keep")));
        Press(Buttons(panel).SingleOrDefault(b => b.Text == Loc.Tr("proj.btn_release")));
        const string reviewPath = "ReleaseReviewOverlay/ReleaseReview";
        await Wait(() => game.UiLayer.HasNode(reviewPath), "launch review");
        var review = game.UiLayer.GetNode<Panel>(reviewPath);
        var skip = review.GetNode<Button>("SkipReviewAnimation");
        if (skip.Visible) Press(skip);
        Press(review.GetNode<Button>("CloseReleaseReview"));
        await Wait(() => !game.UiLayer.HasNode(reviewPath), "dismiss launch review");
        Require(p.IsReleased && p.Market?.Receipts.Count > 0, "launch had no sale settlement");
        game.Paused = true;
    }

    private async Task DateChoice(int digits)
    {
        step = "1981 Q1 date choice and real production";
        var predecessor = Create("First Calendar", .25f, 1);
        Start(predecessor);
        while (Month < 12 && !GameDevManager.IsReleaseCandidate(predecessor)) CloseMonth("正常", predecessor);
        await Publish(predecessor);
        ToMonth(12);
        var light = Create("Light Calendar", .5f, 4, blueprint: new DesignBlueprint());
        Require(!light.MemoryOverLimit && !Inbox().ContainsKey("industry-date-choice"), "light advanced project prompted");
        string lightId = light.DesktopId;
        const string firmware = "qa/early-bios";
        Require(game.RecordIndustryDateAsset("bios", firmware, "Garage firmware") &&
            !Inbox().ContainsKey("industry-date-choice"), "unmeasured installation bypassed project RAM gate");
        Note("Q05", "受控", "register prior undated firmware and restore a pre-fix light-project decision ID", new { lightId, firmware });
        // A pre-fix save could contain this pending id even with ample RAM.
        (Crisis.DecisionProject, Crisis.DecisionTitle) = (lightId, light.Name);
        Save();
        await Reload();
        Require(!Inbox().ContainsKey("industry-date-choice") && Crisis.DateDigits == 0, "spurious offer restored");
        var draft = new DesignBlueprint { CreativeRulesVersion = 1, ModuleMask = DesignBlueprint.LargeMaps |
            DesignBlueprint.LocalCoop | DesignBlueprint.EnvironmentalNarrative };
        var p = Create("Calendar Project", .5f, 4, blueprint: draft);
        Require(p.MemoryUsage == p.PlatformMemoryLimit && !Inbox().ContainsKey("industry-date-choice"), "exact RAM limit prompted");
        Require(Dev.CompletedProjects.Any(g => g.Genre == p.Genre), "code reuse needs an earlier title");
        game.GetNode<TechDebtManager>("TechDebtManager").ApplyCodeReuse(p);
        CloseMonth("正常");
        string id = p.DesktopId;
        Require(p.MemoryOverLimit && Crisis.DecisionProject == id && Inbox().ContainsKey("industry-date-choice"), "first constrained project missed");
        Save();
        await Reload();
        p = Dev.Projects.Single(g => g.DesktopId == id);
        float before = p.EstimatedMonths, debt = p.TechDebt, ram = p.MemoryUsage;
        await Present("industry-date-choice");
        Require(Labels(Detail).Contains(Loc.TrF("industry.crisis.date.offer", p.Name)), "encoding tradeoff missing");
        Note("Q05", "正常", "light project silent, exact fit silent, signed 8-bit target exceeded after code reuse", new
        {
            lightId, project = Project(p), ramKB = ram * 1048576, p.PerformanceSpec.UsableMemoryKB,
            labels = Labels(Detail), dateChoices = Buttons(Detail).Select(b => b.Text).ToArray()
        });
        await Choose("industry-date-choice", digits == 2 ? "industry.crisis.date.two" : "industry.crisis.date.four");
        Require(Crisis.DateDigits == digits && p.EstimatedMonths == before + (digits == 4 ? Balance.FullMonths : 0) &&
            p.TechDebt == debt + (digits == 2 ? 2 : 0) && (digits == 2 ? p.MemoryUsage < ram : p.MemoryUsage == ram), "encoding effects");
        float signedMonths = p.EstimatedMonths;
        Start(p);
        while (Month < 35 && !GameDevManager.IsReleaseCandidate(p)) CloseMonth("正常", p);
        var asset = Crisis.Assets.Single(a => a.Id == p.DesktopId && a.Kind == "project");
        Note(digits == 2 ? "Q06" : "Q07", "正常", "date asset, time worked and per-copy BOM", new
        {
            before, project = Project(p), asset, costFor100 = game.IndustryPhysicalCopyCost(p, 100)
        });
        if (GameDevManager.IsReleaseCandidate(p))
        {
            await Publish(p);
            Note(digits == 2 ? "Q06" : "Q07", "正常", "date design launch receipt", p.Market.Receipts[0]);
        }
        Save();
        await Reload();
        var saved = Dev.Projects.Concat(Dev.CompletedProjects).First(x => x.DesktopId == asset.Id);
        var restoredAsset = Crisis.Assets.Single(a => a.Id == id && a.Kind == "project");
        var installed = Crisis.Assets.Single(a => a.Id == firmware && a.Kind == "bios");
        Require(installed.Digits == digits && installed.Installed == 12 && installed.Exposed == (digits == 2), "prior installation lost its date provenance");
        Require(Crisis.DateDigits == digits && restoredAsset.Digits == digits && restoredAsset.Exposed == (digits == 2) &&
            saved.EstimatedMonths == signedMonths && !Inbox().ContainsKey("industry-date-choice") &&
            game.IndustryPhysicalCopyCost(saved, 100) == 100 * Balance.CompactCopyCost * (digits == 4 ? Balance.FullBom : 1), "date save and BOM");
        Note(digits == 2 ? "Q06" : "Q07", "正常", "reloaded date asset", new
        {
            Crisis.DateDigits, project = Project(saved), asset = Crisis.Assets.Single(a => a.Id == asset.Id && a.Kind == "project")
        });
    }

    private void Save() => Require(game.ApplySaveSlot(Slot, isSave: true), "save rejected");
    private async Task Reload()
    {
        await DisposeCareer();
        await StartCareer(guide: false, slot: Slot);
    }

    private async Task Holiday()
    {
        bool legacy = scenario == "holiday";
        int seasonYear = legacy ? 1982 : 1981;
        int january = (seasonYear - Epoch.Year) * 12;
        int october = january + 9;
        step = $"{seasonYear} Q3 holiday flagship";
        ToMonth(january + 5);
        var p = Create("Christmas Flagship", .65f, 5);
        Require(!Inbox().ContainsKey("industry-date-choice"), "unconstrained flagship prompted");
        Start(p);
        while (Month < january + 8 && Crisis.HolidayProject == null) CloseMonth("正常", p);
        Note("Q10", "正常", "project warning probe", new { project = Project(p), Crisis.HolidayProject, inbox = Inbox() });
        Require(Crisis.HolidayProject == p.DesktopId && Crisis.HolidaySeasonYear == seasonYear && Month % 12 is >= 6 and <= 8,
            "flagship warning not bound to the actual Q3 season");
        string id = p.DesktopId;
        const string key = "industry-holiday", fundKey = "industry.crisis.holiday.fund";
        const float budget = 10000;
        object Offer() => Get<IEnumerable>(game, "_studioEvents").Cast<object>().Single(e => Get<string>(e, "Key") == key);
        Require(Inbox().ContainsKey(key), "Q3 warning missing from inbox");
        Call(game, "OpenStudioEventDetail", Offer());
        Require(OpenKey == key, "cannot open Q3 inbox warning");
        var warning = Labels(Detail);
        Require(warning.Any(text => text.Contains(Loc.TrF("industry.crisis.holiday", seasonYear), StringComparison.Ordinal)),
            "warning title disagrees with binding year");
        Panel OpenProject(GameProject project)
        {
            game.CloseAll();
            game.OpenProjectWorkspace(project);
            return game.UiLayer.GetChildren().OfType<Panel>().Last();
        }
        int Debits() => Cash.Cashbook.Count(e => e.Category == "stage_planning" && e.Detail == p.Name && e.ReasonKey == fundKey);
        Save();
        if (legacy)
        {
            string path = ProjectSettings.GlobalizePath(Slot);
            using var savedSlot = SaveFileIO.Read(Slot);
            var save = JsonObject.Create(savedSlot.RootElement);
            Require(save["industryCampaign"]["Crisis"].AsObject().Remove("HolidaySeasonYear"), "missing season field in migration fixture");
            File.WriteAllText(path, save.ToJsonString());
        }
        await Reload();
        p = Dev.Projects.Single(g => g.DesktopId == id);
        Require(Crisis.HolidayProject == id && Crisis.EffectiveHolidaySeasonYear == seasonYear && Inbox().ContainsKey(key) &&
            Crisis.HolidaySeasonYear == (legacy ? null : seasonYear), "pending holiday window lost on load");
        if (scenario == "holiday-window")
        {
            Call(game, "OpenStudioEventDetail", Offer());
            await Choose(key, "industry.crisis.holiday.defer");
            Require(Named(OpenProject(p), "FundHolidayFlagship") == null && Debits() == 0 && Crisis.HolidaySpend == 0 &&
                Crisis.HolidayDecision == "defer", "deferred project offered funding");
            await Reload();
            p = Dev.Projects.Single(g => g.DesktopId == id);
            var expiring = Get<GameManager.StudioEventOption[]>(Offer(), "Options").Single(o => o.Label == Loc.Tr(fundKey));
            foreach (int month in new[] { october, january + 18 })
            {
                ToMonth(month, project: p);
                Call(game, "RefreshStudioInboxBadge");
                Require(!expiring.Apply() && !Inbox().ContainsKey(key) && Named(OpenProject(p), "FundHolidayFlagship") == null &&
                    Debits() == 0 && Crisis.HolidaySpend == 0 && Crisis.HolidaySeasonYear == seasonYear,
                    "expired Q3 offer still payable or rebound to another season");
            }
            await Reload();
            p = Dev.Projects.Single(g => g.DesktopId == id);
        }
        var item = Offer();
        var inboxFund = Get<GameManager.StudioEventOption[]>(item, "Options").Single(o => o.Label == Loc.Tr(fundKey));
        var panel = OpenProject(p);
        float before = Cash.Money, estimate = p.EstimatedMonths;
        long originalCost = p.DevelopmentCost;
        Require(Labels(panel).Contains(Loc.TrF("industry.crisis.holiday.offer", p.Name, budget)) &&
            Labels(panel).Contains(Loc.TrF("debt.available", before)), "project funding terms missing");
        SetCash(budget - 1, "affordability probe");
        await Wait(() => Named(panel, "FundHolidayFlagship")?.Disabled == true, "funding disabled below quote");
        Named(panel, "FundHolidayFlagship").EmitSignal(Button.SignalName.Pressed);
        Require(!inboxFund.Available() && !inboxFund.Apply() && Debits() == 0 && Crisis.HolidayDecision == null, "insufficient funds contracted");
        SetCash(budget, "exact quote");
        await Wait(() => Named(panel, "FundHolidayFlagship")?.Disabled == false && inboxFund.Available(), "exact price available");
        SetCash(before, "restore operating cash");
        var projectFund = Named(panel, "FundHolidayFlagship");
        if (scenario == "holiday")
        {
            Press(projectFund);
            Require(!inboxFund.Apply() && !Inbox().ContainsKey(key), "stale inbox charged after project action");
        }
        else
        {
            Call(game, "OpenStudioEventDetail", item);
            Press(Buttons(Detail).Single(b => b.Text == Loc.Tr(fundKey)));
            projectFund.EmitSignal(Button.SignalName.Pressed);
        }
        Require(Cash.Money == before - budget && Debits() == 1 && p.DevelopmentCost == originalCost + (long)budget &&
            Crisis.HolidaySpend == budget && Crisis.HolidayDecision == "fund" &&
            p.EstimatedMonths == Math.Min(estimate, Math.Max(p.MonthsSpent + 1, estimate - 1.4f)), "funding settlement not reconciled");
        var entry = Cash.Cashbook.Single(e => e.ReasonKey == fundKey && e.Detail == p.Name);
        Require(entry.Amount == -budget && entry.Balance == Cash.Money && Named(OpenProject(p), "FundHolidayFlagship") == null,
            "settled project still payable or incorrect debit");
        Note("Q10", "正常；边界余额受控", "single signed payment across project and inbox", new
        {
            warning, origin = scenario == "holiday" ? "project" : "inbox", estimate, newEstimate = p.EstimatedMonths,
            originalCost, p.DevelopmentCost, before, after = Cash.Money, Crisis.HolidaySpend, entry, debits = Debits()
        });
        float paidEstimate = p.EstimatedMonths;
        Save();
        await Reload();
        p = Dev.Projects.Single(g => g.DesktopId == id);
        Require(Crisis.HolidayProject == id && Crisis.HolidayDecision == "fund" && Crisis.HolidaySpend == budget && Debits() == 1 &&
            Cash.Money == before - budget && p.EstimatedMonths == paidEstimate && p.DevelopmentCost == originalCost + (long)budget &&
            !Inbox().ContainsKey(key) && Named(OpenProject(p), "FundHolidayFlagship") == null, "settled holiday after reload");
        string mode = "正常";
        ToMonth(legacy ? october + 12 : october, project: p);
        if (!GameDevManager.IsReleaseCandidate(p))
        {
            mode = "受控";
            Note("Q12", mode, "calendar-aligned build readiness after real Q3 warning and payment", Project(p));
            p.DevProgress = 1;
            p.StagePlan = null;
            p.Phase = DevPhase.Polishing;
        }
        Note("Q11–Q12", mode, "flagship ready for release", Project(p));
        GlobalSettings.ReportPopupsEnabled = true;
        await Publish(p);
        await Present("industry-holiday-report");
        bool releasedInWindow = Crisis.HolidayReleased >= october && Crisis.HolidayReleased < january + 12;
        float expectedBonus = releasedInWindow ? (float)Math.Round(Crisis.HolidayBase * .40, MidpointRounding.AwayFromZero) : 0;
        Require(Crisis.HolidayBonus == expectedBonus && (legacy ? !releasedInWindow : releasedInWindow && expectedBonus > 0),
            "holiday launch bonus disagrees with release and binding season");
        Note("Q11–Q12", mode, "automatically opened actual sale waterfall", new
        {
            OpenKey, labels = Labels(Detail), Crisis.HolidayReleased, Crisis.HolidayBase, Crisis.HolidayBonus,
            Crisis.HolidaySpend, Crisis.HolidayPublisherShare, paid = p.Market.Receipts[0],
            entries = Cash.Cashbook.Where(e => e.Detail == p.Name).ToArray()
        });
        Save();
    }

    private void SetCash(float target, string reason) => Cash.SetCashDuringPlay(target, "qa_control", reason);

    private async Task Crash()
    {
        await DateChoice(4);
        step = "1983 cash rescue and dated demand shock";
        ToMonth(36);
        Note("Q07", "正常", "January 1983 settlement", new { cash = Cash.Money, demand = game.IndustryCrisisDemandFactor, World.Rivals.Crisis });
        for (int i = 0; i < 10 && !Crisis.RescuePending; i++)
        {
            // Same 10,000 increments offered by the monthly marketing slider.
            Cash.MonthlyMarketingBudget = Math.Clamp((float)Math.Floor((Cash.Money - 1500) / 10000) * 10000, 0, 100000);
            CloseMonth("正常");
        }
        Cash.MonthlyMarketingBudget = 0;
        if (Crisis.RescuePending)
        {
            await Present("industry-rescue");
            Note("Q07", "正常", "real operating expenses crossed the 1983 cash line", new
            {
                cash = Cash.Money, line = game.IndustrySixMonthExpenses() * Balance.CashCoefficient,
                Crisis.RescueFromLoss, OpenKey, labels = Labels(Detail), options = Buttons(Detail).Select(b => b.Text).ToArray()
            });
        }
        else await RescueAfterClose("Q07", "受控");
        await Choose("industry-rescue", "industry.crisis.deal.outsource");
        Save();
        await Reload();
        int first = Crisis.Deals.Single().Month;
        int cooldown = 3 * Balance.Cooldown;
        for (int delay = 1; delay <= cooldown; delay++)
        {
            SetCash(game.IndustrySixMonthExpenses() * (float)Balance.CashCoefficient + game.IndustrySixMonthExpenses() / 12, "repeat crossing without terminal default");
            CloseMonth("受控");
            Note("Q08", "受控", "monthly retry following reload", new { first, delay, cash = Cash.Money, deals = Crisis.Deals.Count, inbox = Inbox() });
            Require(Inbox().ContainsKey("industry-rescue") == (delay == cooldown), "unexpected cooldown behavior");
        }
        await Present("industry-rescue");
        await Choose("industry-rescue", "industry.crisis.deal.publisher");
        SetCash(game.IndustrySixMonthExpenses() * (float)Balance.CashCoefficient + game.IndustrySixMonthExpenses() / 12, "repeat crossing after second contract");
        CloseMonth("受控");
        Require(!Inbox().ContainsKey("industry-rescue"), "offer reappeared after second contract");
        Note("Q08", "受控", "after second signed rescue", new { Crisis.Deals, cash = Cash.Money, inbox = Inbox() });
        Save();
    }

    private async Task RescueAfterClose(string qa, string mode)
    {
        float rigid = game.IndustrySixMonthExpenses();
        Require(rigid > 0, "studio has no rigid expenses");
        SetCash(rigid * (float)Balance.CashCoefficient + rigid / 12, "opening reserve above line; monthly debits cross it");
        float before = Cash.Money;
        CloseMonth(mode);
        await Present("industry-rescue");
        Note(qa, mode, "cash-line triggered by monthly settlement", new
        {
            before, after = Cash.Money, rigid, line = rigid * (float)Balance.CashCoefficient, Crisis.RescueFromLoss, OpenKey,
            labels = Labels(Detail), options = Buttons(Detail).Select(b => b.Text).ToArray()
        });
    }

    private async Task Disabled()
    {
        step = "rescue disabled after real tutorial choice";
        ToMonth(36);
        float rigid = game.IndustrySixMonthExpenses();
        Require(rigid > 0, "studio has no rigid expenses");
        SetCash(rigid * (float)Balance.CashCoefficient + rigid / 12, "same opening reserve as the guided crossing");
        CloseMonth("受控");
        game._Process(0);
        Note("Q09", "受控", "1983 crossing with rescue disabled", new
        {
            scenario, rigid, cash = Cash.Money, Crisis.FirstCareer, Crisis.RescueEnabled, Crisis.RescuePending, OpenKey, inbox = Inbox()
        });
        Require(Cash.Money <= rigid * (float)Balance.CashCoefficient && !Crisis.RescueEnabled && !Inbox().ContainsKey("industry-rescue"), "disabled case crossed incorrectly");
        Save();
        await Reload();
        CloseMonth("受控");
        Require(!Crisis.RescueEnabled && !Inbox().ContainsKey("industry-rescue"), "rescue enabled on reload");
        Note("Q09", "受控", "same case after reload and another close", new { Crisis.RescueEnabled, Crisis.RescuePending, inbox = Inbox() });
    }

    private void ProbeBlueprint()
    {
        var ui = new ScrollContainer();
        game.UiLayer.AddChild(ui);
        var body = new VBoxContainer();
        ui.AddChild(body);
        var panel = new DesignBlueprintPanel();
        panel.AddTo(body, ui, Platform.PC, _ => true, _ => {}, () => {});
        panel.Reveal();
        foreach (string id in new[] { "precision", "maps", "coop", "narrative" })
        {
            var button = Named(ui, "Blueprint_" + id);
            Require(button != null && !button.Disabled, "unavailable module toggle: " + id);
            button.ButtonPressed = !button.ButtonPressed;
        }
        var warning = ui.FindChildren("*", "Label", true, false).OfType<Label>()
            .FirstOrDefault(l => l.Text == panel.StatusText && l.IsVisibleInTree());
        Note("Q13", "正常", "four legal module choices in production blueprint", new
        {
            game.IndustryTech.ActiveWallId, game.IndustryTech.AddressWindowKB,
            accepted = panel.CanSubmit, reason = panel.StatusText, warningColor = warning?.GetThemeColor("font_color").ToHtml(),
            quote = panel.Blueprint.Quote(Platform.PC),
            modules = Buttons(ui).OfType<CheckBox>().Select(b => new { b.Text, b.Disabled, b.ButtonPressed }).ToArray()
        });
        ui.QueueFree();
    }

    private async Task Roadmap()
    {
        step = "1984–85 64 KB wall and CTO";
        ToMonth(48);
        ProbeBlueprint();
        game.CloseAll();
        Call(game, "ShowIndustryDesk", "technology");
        string fund = Loc.TrF("industry.tech.fund", 48000);
        Press(Buttons(game.UiLayer).Single(b => b.Text == fund));
        game.CloseAll();
        var technology = game.IndustryTech;
        var proposal = TechRoadmap.ByRoute["wide"];
        while (Month < 60 && !technology.Proposals().Any(x => x.Id == proposal.Id)) CloseMonth("正常");
        ProbeBlueprint();
        Note("Q14", "正常", "address wall from dated monthly operation", new
        {
            technology.AddressableMemoryKB, technology.AddressWindowKB, technology.WallProgress,
            technology.ArchitecturePerformance, technology.PerformanceHistory,
            proposals = technology.Proposals().Select(x => x.Id).ToArray(), inbox = Inbox()
        });
        var mode = "正常";
        if (!technology.Proposals().Any(x => x.Id == proposal.Id))
        {
            mode = "受控";
            double old = technology.ArchitecturePerformance;
            technology.ArchitecturePerformance = technology.PerformanceCeiling * (proposal.Threshold + .001);
            Note("Q14–Q16", mode, "advance architecture readiness only", new { old, technology.ArchitecturePerformance, proposal.Threshold });
            CloseMonth(mode);
        }
        await Present("industry.tech.review.address");
        Note("Q15", mode, "first CTO review presented automatically", new { OpenKey, labels = Labels(Detail), inbox = Inbox() });
        Call(game, "CloseStudioEventDetail");
        string routeId = scenario == "bank-loss" ? "bank" : "wide";
        var route = proposal.Routes.Single(x => x.Id == routeId);
        game.CloseAll();
        Call(game, "ShowIndustryDesk", "technology");
        var desk = game.UiLayer.GetChildren().OfType<Control>().Last(c => Buttons(c).Any(b => b.Text.Contains(Loc.Tr("industry.tech.route." + routeId))));
        var action = Loc.TrF("industry.tech.authorize", Loc.Tr("industry.tech.route." + routeId), route.Cost, route.Months);
        Note("Q14–Q15", mode, "live route cards and technology plot", new { labels = Labels(desk), buttons = Buttons(desk).Select(b => b.Text).ToArray() });
        var zeroFunding = Buttons(desk).Single(b => b.Text == Loc.TrF("industry.tech.fund", 0));
        Press(zeroFunding);
        await Frame();
        float before = Cash.Money;
        Press(Buttons(desk).Single(b => b.Text == action));
        Require(technology.ActiveRouteId == routeId, "roadmap authorization did not start");
        Note("Q15", mode, "real authorization debit", new { routeId, route.Cost, route.Months, before, after = Cash.Money, cashbook = Cash.Cashbook.Last() });
        game.CloseAll();
        ToMonth(Month + proposal.Routes.Max(r => r.Months), mode);
        Note("Q15", mode, "real route completed", new { technology.Decisions, technology.AddressWindowKB, technology.EcosystemRetentionMultiplier, technology.PortingCostMultiplier });
        step = "real flagship launch loss";
        var p = Create("Architecture Flagship", .85f, 2, scenario == "wide-low" ? 15 : 5000);
        if (Inbox().ContainsKey("industry-date-choice")) await Choose("industry-date-choice", "industry.crisis.date.two");
        Start(p);
        if (scenario != "wide-low")
        {
            Cash.MonthlyMarketingBudget = 50000;
            CloseMonth(mode, p);
            Cash.MonthlyMarketingBudget = 0;
        }
        // Same launch month in all three runs, after the production plan and route have settled.
        ToMonth(70, mode, p);
        int limit = Month + 4;
        while (!GameDevManager.IsReleaseCandidate(p) && Month < limit) CloseMonth(mode, p);
        Require(GameDevManager.IsReleaseCandidate(p), "flagship did not reach release");
        float liquid = Cash.Money;
        await Publish(p);
        var receipt = p.Market.Receipts[0];
        float loss = p.DevelopmentCost - receipt.Net;
        Note("Q16", mode, "actual production cost and first-market receipt", new
        {
            routeId, project = Project(p), liquid, receipt, loss, ratio = loss / liquid, after = Cash.Money,
            rigid6 = game.IndustrySixMonthExpenses(), Crisis.RescuePending, Crisis.RescueFromLoss, inbox = Inbox(),
            entries = Cash.Cashbook.Where(e => e.Detail == p.Name).ToArray()
        });
        Require(Crisis.RescueFromLoss == (loss > liquid * Balance.LossRatio), "launch loss and common rescue diverged");
        Require(Crisis.RescueFromLoss == (scenario == "wide-loss"), "expected loss arm and control did not separate");
        if (Crisis.RescueFromLoss)
        {
            await Present("industry-rescue");
            Note("Q16", mode, "common rescue view", new { OpenKey, labels = Labels(Detail), options = Buttons(Detail).Select(b => b.Text).ToArray() });
        }
        Save();
    }
}
#endif
