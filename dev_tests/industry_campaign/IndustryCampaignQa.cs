#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using WorldEconomy;

// Built by the parent Debug build. The Release assembly does not contain this driver.
public partial class IndustryCampaignQa : Node
{
    private const string Prefix = "INDUSTRY CAMPAIGN QA ";
    private const BindingFlags Instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private const string Slot = "user://macro-campaign.json";
    private GameManager game;
    private string scenario;
    private string step = "startup";
    private readonly List<object> evidence = new();
    private ResourceManager Cash => game.GetNode<ResourceManager>("ResourceManager");
    private GameDevManager Dev => game.GetNode<GameDevManager>("GameDevManager");
    private EmployeeManager Staff => game.GetNode<EmployeeManager>("EmployeeManager");
    private TeamManager Teams => game.GetNode<TeamManager>("TeamManager");
    private IndustryCampaignData Industry => Member<IndustryCampaignData>(game, "Industry");
    private int Year => game.CalendarYearAt(game.GameMonth);

    private int OpeningYear => scenario.StartsWith("y2k-start-", StringComparison.Ordinal)
        ? int.Parse(scenario[10..], CultureInfo.InvariantCulture) : 1980;

    public override async void _Ready()
    {
        int exit = 0;
        try
        {
            scenario = OS.GetCmdlineUserArgs().Single();
            var profile = OS.GetEnvironment("APPDATA");
            var local = Path.GetRelativePath(profile, OS.GetUserDataDir());
            Check(profile.Length > 0 && !Path.IsPathRooted(local) && !local.StartsWith(".."), "user:// escaped APPDATA");
            Check(!SteamManager.Initialized, "Steam connected in the isolated fixture");
            GD.Seed(19841995);
            await StartCareer();
            switch (scenario)
            {
                case "timeline": await Timeline(); break;
                case "finance": await Finance(); break;
                case "y2k-clear": await Rollover("clear"); break;
                case "y2k-late": await Rollover("late"); break;
                case "y2k-recall": await Rollover("recall"); break;
                case var opening when opening.StartsWith("y2k-start-", StringComparison.Ordinal): await RolloverOpening(); break;
                case "four-walls": await FourWalls(); break;
                case "legacy": await Legacy(); break;
                default: throw new ArgumentException("Unknown case " + scenario);
            }
        }
        catch (Exception ex)
        {
            exit = 1;
            var cause = ex.GetBaseException();
            GD.Print($"{Prefix}BUG {scenario} [{step}] {cause.Message}\n{ex}");
            evidence.Add(new { outcome = "FAIL", step, error = cause.Message, exception = ex.ToString() });
        }
        try
        {
            if (IsInstanceValid(game))
            {
                foreach (var player in game.FindChildren("*", "AudioStreamPlayer", true, false).OfType<AudioStreamPlayer>())
                {
                    player.Stop();
                    player.Stream = null;
                }
                game.QueueFree();
                await WaitFor(() => !IsInstanceValid(game), "career disposal");
            }
            File.WriteAllText(ProjectSettings.GlobalizePath("user://evidence.json"),
                JsonSerializer.Serialize(evidence, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            exit = 1;
            GD.Print($"{Prefix}BUG {scenario} [teardown] {ex}");
        }
        if (exit == 0) GD.Print(Prefix + "PASS " + scenario);
        GetTree().Quit(exit);
    }

    private async Task StartCareer(string slot = null, int? openingYear = null)
    {
        GlobalSettings.EnsureLoaded();
        Loc.SetLang(1);
        StudioSaveLibrary.ActivePath = slot;
        GlobalSettings.CustomSavePath = slot ?? "";
        GlobalSettings.SaveSlot = 1;
        GlobalSettings.NewGame = slot == null;
        GlobalSettings.LoadGame = slot != null;
        GlobalSettings.TutorialCompleted = true;
        GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
        GlobalSettings.AutoSaveEnabled = GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
        game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
        if (slot == null && (openingYear.HasValue || scenario.StartsWith("y2k-", StringComparison.Ordinal)))
        {
            game.SetCareerOpening(openingYear ?? OpeningYear, "NA", "20000000");
            game.SetIndustryReplaySeed(198001);
        }
        game.Founder.HasCreated = slot == null;
        game.Paused = true;
        await NextFrame();
        GetTree().Root.AddChild(game);
        GetTree().CurrentScene = game;
        await WaitFor(() => game.Engines.Count > 0 && game.UiLayer.FindChild("ToggleTime", true, false) != null, "real main scene HUD");
        game.Paused = true;
        Loc.SetLang(1);
        game.CloseAll();
        if (slot == null)
        {
            Equal(openingYear ?? OpeningYear, Year, "new career epoch");
            Equal(0, game.GameMonth, "new career initial month");
            Check(Industry.Milestones.Any(e => e.Id == "founded"), "new career lacks its founding event");
            Industry.Crisis.Seed = 19841995;
            Accelerate("set the pre-settlement campaign RNG seed to 19841995");
        }
    }

    private void Begin(string phase)
    {
        step = phase;
        GD.Print($"{Prefix}STEP {scenario} [{step}] month={game.GameMonth} year={Year}");
    }

    private void Witness(string description, object values)
    {
        evidence.Add(new { step, description, month = game.GameMonth, year = Year, values });
        GD.Print($"{Prefix}EVIDENCE {description} {JsonSerializer.Serialize(values)}");
    }

    private void Accelerate(string description) => Witness("ACCELERATION " + description, new { });
    private async Task NextFrame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

    private async Task WaitFor(Func<bool> test, string description)
    {
        for (int frame = 0; frame < 180; frame++)
        {
            if (test()) return;
            await NextFrame();
        }
        throw new InvalidOperationException("Timed out waiting for " + description);
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static void Equal<T>(T expected, T actual, string message) =>
        Check(EqualityComparer<T>.Default.Equals(expected, actual), $"{message}. Expected {expected}, got {actual}");

    private static T Member<T>(object owner, string name)
    {
        var type = owner.GetType();
        if (type.GetProperty(name, Instance) is { } property) return (T)property.GetValue(owner);
        if (type.GetField(name, Instance) is { } field) return (T)field.GetValue(owner);
        throw new MissingMemberException(type.Name, name);
    }

    private static object Invoke(object owner, string name, params object[] args)
    {
        var method = owner.GetType().GetMethods(Instance).SingleOrDefault(candidate => candidate.Name == name &&
            candidate.GetParameters().Length == args.Length && candidate.GetParameters().Zip(args).All(pair =>
                pair.Second == null || pair.First.ParameterType.IsByRef || pair.First.ParameterType.IsInstanceOfType(pair.Second)));
        if (method == null) throw new MissingMethodException(owner.GetType().Name, name);
        return method.Invoke(owner, args);
    }

    private void SeedCash(float cash)
    {
        Cash.Money = cash;
        Accelerate($"opening cash set to {cash.ToString("0", CultureInfo.InvariantCulture)} for this scenario");
    }

    private void JumpTo(int year, int month = 1)
    {
        int target = (year - 1980) * 12 + month - 1;
        Check(target > game.GameMonth, "checkpoint must be later than the current month");
        Accelerate($"skip business simulation before {year:D4}-{month:D2}; no outcomes or milestones inserted");
        game.GameMonth = target - 1;
        game.MonthProgress = 0;
        var calendar = Member<StudioCalendar>(game, "_calendar");
        typeof(GameManager).GetField("_settledBusinessDays", Instance)!.SetValue(game, calendar.Start(game.GameMonth));
        Staff.LastWorkMonth = game.GameMonth;
        // Research has no funded work across the omitted years in these checkpoint cases.
        game.IndustryTech.LastSettledMonth = game.GameMonth;
        Month();
    }

    private void Month()
    {
        int previous = game.GameMonth;
        game.MonthProgress = 0;
        // Same transaction as the clock's month boundary, including every day in this month.
        Invoke(game, "OnMonthEnd");
        Equal(previous + 1, game.GameMonth, "monthly transaction must advance once");
        Equal(game.GameMonth, Industry.LastMonth, "industry settlement watermark");
        Check(game.HasStudioClock, "career ended during monthly settlement");
    }

    private void Advance(int months)
    {
        for (int i = 0; i < months; i++) Month();
    }

    private void Until(Func<bool> goal, int maximumMonths, string description)
    {
        for (int i = 0; i < maximumMonths && !goal(); i++) Month();
        Check(goal(), $"{description} did not settle within {maximumMonths} months (month {game.GameMonth})");
    }

    private static IEnumerable<Button> Buttons(Node scope) => scope.FindChildren("*", "Button", true, false)
        .OfType<Button>().Where(button => button.IsVisibleInTree() && !button.IsQueuedForDeletion());

    private static Button FindButton(Node scope, Func<Button, bool> match, string description)
    {
        var candidates = Buttons(scope).Where(match).ToArray();
        Check(candidates.Length == 1, $"Expected one visible {description}, found {candidates.Length}. Buttons: " +
            string.Join(" | ", Buttons(scope).Take(35).Select(b => b.Text)));
        return candidates[0];
    }

    private static void Press(Button button)
    {
        Check(!button.Disabled, $"Action disabled: {button.Text}");
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private Control Desk(string tab = "history")
    {
        game.CloseAll();
        // Invoke the registered desktop application's handler; tab navigation below uses real button signals.
        Invoke(game, "ShowIndustryDesk", "history");
        var panel = LatestDesk();
        if (tab != "history")
        {
            Press(FindButton(panel, b => b.Text == Loc.Tr("industry.tab." + tab), "industry tab " + tab));
            panel = LatestDesk();
        }
        return panel;
    }

    private Control LatestDesk() => game.UiLayer.GetChildren().OfType<Control>()
        .Last(node => node.Name.ToString().Contains("IndustryChronicle", StringComparison.Ordinal) && !node.IsQueuedForDeletion());

    private void Save(string slot = Slot)
    {
        Check(game.ApplySaveSlot(slot, isSave: true), "game rejected save " + slot);
        Check(File.Exists(ProjectSettings.GlobalizePath(slot)), "save file missing " + slot);
    }

    private async Task Reload(string slot = Slot)
    {
        game.QueueFree();
        await WaitFor(() => !IsInstanceValid(game), "old career scene disposal");
        await StartCareer(slot);
    }

    private GameProject CreateTitle(string name, float scale = .5f)
    {
        var project = Dev.CreateProject(name, GameGenre.SIM, GameTheme.Modern, Platform.PC, 8, MarketingStrategy.LowKey, 0, scale);
        Check(project != null && Dev.Projects.Contains(project), "normal project creation failed: " + name);
        return project;
    }

    private async Task Publish(GameProject project)
    {
        Accelerate($"supply completed-build inputs for {project.Name}; use real playtest and launch");
        project.GraphicsScore = project.GameplayScore = project.AudioScore = 96;
        project.StoryScore = project.NetworkScore = project.StabilityScore = 96;
        project.BugCount = 0;
        project.MonthsSpent = (int)Math.Ceiling(project.EstimatedMonths);
        project.DevProgress = 1;
        project.Phase = DevPhase.ReadyToRelease;
        game.CloseAll();
        var popup = new GameDevPopup(game);
        game.SetDevPopup(popup);
        popup.Show();
        popup.ShowProjectStatus(project);
        var panel = game.UiLayer.GetChildren().OfType<Panel>().Last();
        Check(GameDevManager.NeedsPlaytestReview(project), "finished build skipped playtest");
        Press(FindButton(panel, b => b.Text == PlaytestText.Get("Keep"), "Keep playtest action"));
        Check(project.Playtest?.Choice == PlaytestChoice.Keep, "Keep did not settle");
        Press(FindButton(panel, b => b.Text == Loc.Tr("proj.btn_release"), "publish action"));
        const string reviewPath = "ReleaseReviewOverlay/ReleaseReview";
        await WaitFor(() => game.UiLayer.HasNode(reviewPath), "published game review");
        var review = game.UiLayer.GetNode<Panel>(reviewPath);
        var skip = review.GetNode<Button>("SkipReviewAnimation");
        if (skip.Visible) Press(skip);
        Press(review.GetNode<Button>("CloseReleaseReview"));
        await WaitFor(() => !game.UiLayer.HasNode(reviewPath), "published game review dismissal");
        game.Paused = true;
        Check(project.IsReleased && Dev.CompletedProjects.Contains(project), "published title absent from catalogue");
        if (project.PlatformTarget is { } machine && game.ActualTargetLaunch(machine) == null)
        {
            Check(project.Market is { Receipts.Count: 0, LastMonth: -1 } && project.Sales == 0,
                "model-specific release booked orders before the hardware shipped");
        }
        else Check(project.Market.Receipts.Any(r => r.Month == game.GameMonth), "launch settlement missing");
        Witness("commercial title", new { project.Name, project.DesktopId, project.Sales, project.Revenue });
    }

    private void TabSet(params string[] ids)
    {
        const string prefix = "IndustrySection_";
        var panel = Desk();
        var expected = ids.Concat(["history", "crisis", "archive", "os", "service_life", "technology", "commerce"]).Order().ToArray();
        var actual = panel.FindChildren(prefix + "*", "Button", true, false).OfType<Button>()
            .Where(b => !b.IsQueuedForDeletion()).Select(b => b.Name.ToString()[prefix.Length..]).Order().ToArray();
        Equal(string.Join(",", expected), string.Join(",", actual), "available chronicle pages");
        Witness("chronicle navigation", new { tabs = actual });
    }

    private void SetResearchBudget(Control panel, int budget, string domain)
    {
        ((LineEdit)panel.FindChild("ResearchBudgetValue", true, false)).Text = budget.ToString(CultureInfo.InvariantCulture);
        const string prefix = "ResearchShare_";
        foreach (var share in panel.FindChildren(prefix + "*", "LineEdit", true, false).OfType<LineEdit>())
            share.Text = share.Name == prefix + domain ? "100" : "0";
        var team = Teams.Teams.Single(t => t.Members.Any(e => e.IsFounder));
        string staff = ($"ResearchLead_{domain}_team_{team.DesktopId}").ValidateNodeName();
        foreach (var lead in panel.FindChildren("ResearchLead_*", "CheckBox", true, false).OfType<CheckBox>())
            lead.ButtonPressed = budget > 0 && lead.Name == staff;
        Press(FindButton(panel, b => b.Name == "ApplyResearchPlan", "apply the research portfolio"));
        var policy = Industry.Portfolio.Policy;
        Equal((long)budget, policy.FixedBudget, "research plan fixed budget saved");
        if (budget > 0)
            Check(policy.Assignments.Single().DomainId == domain, "research plan did not assign the requested lead");
    }

    private void AuthorizeRoadmap(string routeId)
    {
        var tech = game.IndustryTech;
        var proposal = TechRoadmap.ByRoute[routeId];
        var route = proposal.Routes.Single(r => r.Id == routeId);
        string wall = "industry.wall." + proposal.Id;
        string recipe = TechRoadmap.DisplayRoute(routeId);
        tech.ArchitecturePerformance = Math.Max(tech.ArchitecturePerformance, tech.PerformanceCeiling * (proposal.Threshold + .001));
        Accelerate("architecture at the review threshold for " + proposal.Id);
        var proposals = tech.Proposals().ToArray();
        int index = Array.IndexOf(proposals, proposal);
        Check(index >= 0 && tech.RoutePrerequisitesAvailable(route), "roadmap review unavailable for " + routeId);
        int price = tech.PrototypeCost(route);
        Button AuthorizationButton()
        {
            var panel = Desk("technology");
            if (proposals.Length > 1)
            {
                var picker = panel.FindChildren("*", "OptionButton", true, false).OfType<OptionButton>()
                    .Single(o => o.ItemCount == proposals.Length && o.GetItemText(index) == Loc.Tr("industry.tech.proposal." + proposal.Id));
                picker.Select(index);
                picker.EmitSignal(OptionButton.SignalName.ItemSelected, index);
            }
            string label = Loc.TrF("industry.tech.authorize", Loc.Tr("industry.tech.route." + recipe), price, route.Months);
            return FindButton(panel, b => b.Text == label, "roadmap authorization " + routeId);
        }
        if (routeId == "wide")
        {
            Loc.SetLang(0);
            string chinese = AuthorizationButton().Text;
            Loc.SetLang(1);
            string english = AuthorizationButton().Text;
            Check(chinese.Contains($"基准工期 {route.Months} 个月") && english.Contains($"Baseline: {route.Months} months"), "authorization must identify the baseline");
            Witness("route authorization button", new { chinese, english });
        }
        float cash = Cash.Money;
        Press(AuthorizationButton());
        Equal(routeId, tech.ActiveRouteId, "route started");
        Check(Math.Abs(cash - Cash.Money - price) <= 16, "route authorization price was not debited");
        Check(Cash.Cashbook.Any(row => row.ReasonKey == "industry.tech.tx.prototype" && row.Amount == -price), "prototype debit missing from the cashbook");
        int started = game.GameMonth;
        SetResearchBudget(Desk("technology"), 20000, WorldTechCatalog.BuiltIn.Find(wall).Domain);
        double remaining = tech.RoutePortfolioWork ?? throw new InvalidOperationException("route did not commit research work");
        Check(remaining > 0 && tech.Decisions.All(d => d.RouteId != routeId), "route completed at authorization");
        for (int i = 0; i < 36 && tech.ActiveRouteId == routeId; i++)
        {
            remaining = tech.RoutePortfolioWork ?? 0;
            Check(remaining > 0, "active route has no work left");
            if (routeId == "wide")
            {
                string forecast = Loc.TrF("research_portfolio.eta_months", Loc.Tr("industry.tech.route.wide"), 2 - i);
                Check(Desk("technology").FindChildren("*", "Label", true, false).OfType<Label>().Any(l => l.Text == forecast), "missing active route forecast: " + forecast);
                Witness("active route forecast", new { forecast, remaining });
            }
            Month();
            Check(tech.LastPortfolioCharge > 0, "monthly portfolio debit missing");
            if (tech.ActiveRouteId == routeId) Check(tech.RoutePortfolioWork < remaining, "paid research did not advance " + routeId);
        }
        var decision = tech.Decisions.SingleOrDefault(d => d.RouteId == routeId);
        Check(decision != null && decision.CompletedMonth == game.GameMonth && decision.CompletedMonth > started,
            "paid route did not complete within 36 closes: " + routeId);
        var eventRow = Industry.Milestones.Single(m => m.Id == "technology:" + proposal.Id);
        Equal(decision.CompletedMonth, eventRow.Month, "roadmap event date");
        Check(game.WorldTechnology.IsAvailable(wall) && game.WorldTechnology.IsAvailable(recipe) &&
            game.WorldTechnology.ToSave().Evidence.Any(e => e.TechId == recipe && e.CompanyId == GameManager.PlayerTechCompany &&
                e.Month == decision.CompletedMonth && e.EvidenceId == "industry.route:" + routeId), "completion omitted player technology evidence");
        Witness("roadmap decision", new { decision, eventRow, price, tech.LastPortfolioCharge, remainingBeforeCompletion = remaining, tech.EffectivePerformance });
        SetResearchBudget(Desk("technology"), 0, WorldTechCatalog.BuiltIn.Find(wall).Domain);
    }

    private void ToYear(int year)
    {
        var months = (year - game.CampaignStartYear) * 12 - game.GameMonth;
        Check(months >= 0, "fixture overshot January " + year);
        Advance(months);
        Equal(year, Year, "year boundary");
    }

    private async Task Timeline()
    {
        Begin("chronicle navigation and commercial access");
        SeedCash(100_000_000);
        Accelerate("normal month settlement without wall-clock animation");
        ToYear(1983);
        TabSet("hardware", "rivals");
        Check(game.WorldTechnology.IsAvailable("media.Disk") && game.EraFollowup(PostReleaseType.Expansion),
            "historical disk snapshot did not enable expansions before the old 1994 calendar gate");
        Check(!game.WorldTechnology.IsAvailable("industry.wall.address"), "address wall was already available before player research");
        await Publish(CreateTitle("QA Chronicle Debut"));
        TabSet("hardware", "rivals", "governance");
        Press(FindButton(Desk("governance"), b => b.Text == Loc.Tr("industry.gov.incorporate"), "incorporate after the first release"));
        Check(game.IndustryGroupActive && Industry.Governance.GroupMonth == game.GameMonth, "group charter did not take effect");

        Begin("firmware choice before the first factory line");
        string HardwareLabel(string key, params object[] args) => Loc.TrF("industry.hardware." + key, args);
        var hardware = Desk("hardware");
        Press(FindButton(hardware, b => b.Text == HardwareLabel("page.factory"), "factory page"));
        var quote = HardwareLabel("buy.line", Industry.Hardware.Draft.Process, Invoke(game, "HardwareLinePrice", Industry.Hardware.Draft.Process));
        Check(Industry.Crisis.DateDigits == 0 && FindButton(hardware, b => b.Text == quote, "factory quote").Disabled &&
            !(bool)Invoke(game, "BuyHardwareLine"), "factory accepted an order before firmware format choice");
        Press(FindButton(hardware, b => b.Text == Loc.Tr("industry.crisis.date.four"), "four-digit firmware choice"));
        Check(Year < 1989 && Industry.Crisis.DateDigits == 4, "expected a dated firmware choice before the old factory benchmark");
        var buy = FindButton(LatestDesk(), b => b.Text == quote, "factory quote after firmware choice");
        float cash = Cash.Money;
        Press(buy);
        Check(Industry.Hardware.Lines.Count == 1 && Cash.Money < cash, "factory purchase did not debit cash and add one line");
        Month();
        var factoryClose = Industry.Kernel.Finance.Statements.Single(row => row.Month == game.GameMonth);
        Check(factoryClose.Depreciation > 0 && Industry.Hardware.LastLineFees == 0 && Industry.Hardware.DepreciationDue == 0,
            "new factory line must depreciate on the statement without a cash charge or payable");
        Witness("factory line and book depreciation", new { lines = Industry.Hardware.Lines.Count, factoryClose.Depreciation, Industry.Hardware.LastLineFees });

        Begin("qualify roadmap choices through the research portfolio");
        AuthorizeRoadmap("wide");
        Equal(1, game.IndustryTech.WallsCleared, "address wall generation");
        Check(Year < 1985 && game.IndustryTech.AddressableMemoryKB > 64, "early qualification had no memory effect");
        AuthorizeRoadmap("risc");
        AuthorizeRoadmap("asic");
        AuthorizeRoadmap("compiler");
        Check(game.IndustryTech.CompilerAvailable && game.IndustryTech.WallsCleared == 2, "second wall did not unlock the compiler");
        double beforePorting = game.IndustryTech.PortingCostMultiplier;
        AuthorizeRoadmap("targets");
        double porting = game.IndustryTech.PortingCostMultiplier;
        Check(porting < beforePorting, "backend choice did not reduce porting costs");

        Begin("scheduled rival warning and funded arrival");
        const int key = 1;
        int due = (game.GameMonth / 3 + 3) * 3;
        Check(!Industry.Milestones.Any(m => m.Id is "rival:warning1" or "rival:entry1"), "rival fixture already has a warning or arrival");
        Industry.Empire.EntryDue[key] = due / 3;
        Accelerate("stage a previously scheduled entrant commitment at quarter " + due / 3 + "; exercise warning, capital transfer and arrival");
        Month();
        var warning = Industry.Milestones.Single(m => m.Id == "rival:warning1");
        Check(warning.Month == game.GameMonth && Industry.Competitors.ArrivalMonths[key] == due, "rival warning did not preserve the scheduled arrival");
        Advance(due - game.GameMonth - 1);
        Check(!Industry.Milestones.Any(m => m.Id == "rival:entry1"), "rival entered before its commitment");
        Month();
        var arrival = Industry.Milestones.Single(m => m.Id == "rival:entry1");
        var entrant = Industry.Rivals.Firms.Single(f => f.Name == arrival.Names[0]);
        var funding = Industry.Competitors.EntryFunding[key];
        Check(warning.Month < arrival.Month && arrival.Month == due && funding.Month == due &&
            funding.Transferred > 0 && funding.Remaining == 0, "rival did not arrive with the scheduled parent capital");
        Witness("rival arrives", new { entrant.Name, warning, arrival, funding });
        Equal(IndustryOfficeCycle.Annual, Industry.Pacing.LastCycle, "incorporated studio uses annual cadence outside an emergency");
        int storedMonth = game.GameMonth;
        Save();
        await Reload();
        Equal(storedMonth, game.GameMonth, "reloaded calendar month");
        Equal(2, game.IndustryTech.WallsCleared, "reloaded roadmap generation");
        Equal(porting, game.IndustryTech.PortingCostMultiplier, "backend cost persists on load");
        Check(game.IndustryGroupActive && Industry.Hardware.Lines.Count == 1, "reloaded charter and line");
        Check(Industry.Milestones.Count(m => m.Id == "technology:backend") == 1, "persisted backend chronicle event missing or duplicated");
        Check(Industry.Competitors.EntryFunding[key] == funding, "scheduled entrant transfer was lost on reload");
    }

    private void BuyLine()
    {
        int count = Industry.Hardware.Lines.Count;
        float cash = Cash.Money;
        Check((bool)Invoke(game, "BuyHardwareLine"), "production factory purchase denied");
        Equal(count + 1, Industry.Hardware.Lines.Count, "factory line count");
        Check(Cash.Money < cash, "factory purchase had no cash debit");
    }

    private async Task Finance()
    {
        Begin("public credit after a settled operating result");
        SeedCash(2_000_000);
        JumpTo(1988);
        Invoke(game, "OpenStudioCredit");
        Check(!Buttons(game.UiLayer).Any(b => b.Name.ToString().StartsWith("BankBorrow", StringComparison.Ordinal)),
            "an unprofitable studio received a bank quote before trading");
        var release = CreateTitle("QA Bank Receipts", 1f);
        await Publish(release);
        Month();
        Check(game.EraShowsApp("bank"), "bank desktop entry not disclosed after the release");
        game.CloseAll();
        Invoke(game, "OpenStudioCredit");
        var (available, annualRate) = ((double, double))Invoke(game, "UnderwriteIndustryLoan", 50000f);
        Witness("bank underwriting after first operating month", new { release.Revenue,
            close = Industry.Kernel.Finance.Statements.Last(), available, annualRate });
        var loanButton = FindButton(game.UiLayer, b => b.Name == "BankBorrow50000", "public loan quote for 50,000");
        float cash = Cash.Money;
        Press(loanButton);
        Equal(50000f, game.Loan.Principal, "loan principal after taking quote");
        Equal(cash + 50000, Cash.Money, "loan credit");
        var request = new object[] { null, IssuerBook.Size.Standard };
        cash = Cash.Money;
        Check(!(bool)Invoke(game, "IssuerApply", request) && !Dev.IsListed, "unqualified career was allowed to list");
        Equal(cash, Cash.Money, "rejected IPO charged an audit fee");
        Check(request[0] is string { Length: > 0 }, "failed IPO gave no eligibility explanation");
        Witness("IPO admission guard", new { message = request[0] });
        Month();
        Check(game.Loan.Principal is > 0 and < 50000 && game.Loan.RemainingMonths == 11, "first instalment missing");
        float principal = game.Loan.Principal;
        float payoff = game.Loan.GetEarlyPayoff();
        Witness("first loan instalment", new { principal, payoff, game.Loan.RemainingMonths });
        Save();
        await Reload();
        Equal(principal, game.Loan.Principal, "persisted loan principal");
        Equal(payoff, game.Loan.GetEarlyPayoff(), "persisted payoff quote");
        game.CloseAll();
        Invoke(game, "OpenStudioCredit");
        cash = Cash.Money;
        Press(FindButton(game.UiLayer, b => b.Name == "BankPayoff" && b.Text == Loc.TrF("workui.corp.payoff", payoff), "live payoff quote"));
        Check(!game.Loan.HasActiveLoan && game.Loan.Principal == 0, "loan remained active after repayment");
        Check(Math.Abs((cash - Cash.Money) - payoff) < 1, "repayment ledger debit differs from the quote");
        Witness("early payoff", new { payoff, game.Loan.Principal });
    }

    private async Task Rollover(string outcome)
    {
        Begin("1981 date architecture choice");
        var predecessor = CreateTitle("First Calendar", .25f);
        await Publish(predecessor);
        ToYear(1981);
        var draft = new DesignBlueprint { CreativeRulesVersion = 1, ModuleMask = DesignBlueprint.LargeMaps |
            DesignBlueprint.LocalCoop | DesignBlueprint.EnvironmentalNarrative };
        var source = Dev.CreateProject("QA shared calendar", GameGenre.SIM, GameTheme.Modern, Platform.PC, 8,
            MarketingStrategy.LowKey, 0, .5f, blueprint: draft);
        Check(source?.PerformanceSpec != null && source.MemoryUsage == source.PlatformMemoryLimit &&
            Industry.Crisis.DecisionProject == null, "exact-fit signed project should be silent");
        Check(Dev.CompletedProjects.Any(p => p.Genre == source.Genre), "code reuse needs a released predecessor");
        game.GetNode<TechDebtManager>("TechDebtManager").ApplyCodeReuse(source);
        game.RegisterIndustryCrisisProject(source);
        Witness("signed calendar RAM", new { source.PerformanceSpec, usedKB = source.MemoryUsage * 1048576,
            source.TechDebt, generation = game.IndustryTech.HardwareGenerationAt(source.PerformanceSpec.SignedMonth),
            hardwareEvidence = game.WorldTechnology.FirstEvidence("wide"), Industry.Crisis.DecisionProject });
        Check(source.MemoryOverLimit && Industry.Crisis.DecisionProject == source.DesktopId, "code reuse failed to exceed signed RAM");
        float signedMonths = source.EstimatedMonths;
        var digits = outcome == "clear" ? 4 : 2;
        var optionText = Loc.TrF("industry.crisis.date." + (digits == 4 ? "four" : "two"));
        // Open the genuine queued event by key independent of unrelated inbox reports.
        Invoke(game, "CloseStudioEventDetail");
        var events = Member<System.Collections.IEnumerable>(game, "_studioEvents");
        var choice = events.Cast<object>().Single(item => Member<string>(item, "Key") == "industry-date-choice");
        Invoke(game, "OpenStudioEventDetail", choice);
        await WaitFor(() => Buttons(game.UiLayer).Any(b => b.Text == optionText), "date standard decision dialog");
        Press(FindButton(game.UiLayer, b => b.Text == optionText, "date standard choice"));
        Equal(digits, Industry.Crisis.DateDigits, "selected date digits");
        var projectAsset = Industry.Crisis.Assets.Single(a => a.Kind == "project" && a.Id == source.DesktopId);
        Equal(digits == 2, projectAsset.Exposed, "installed project date exposure");
        var crisisBalance = JsonSerializer.Deserialize<IndustryCrisisBalance>(
            Godot.FileAccess.GetFileAsString("res://scripts/industry_crisis/balance_config.json"))
            ?? throw new JsonException("Invalid industry crisis balance");
        Equal(signedMonths + (digits == 4 ? crisisBalance.FullMonths : 0), source.EstimatedMonths, "date engineering lead time");
        Witness("date standard and installation", new { digits, source.EstimatedMonths, projectAsset.Exposed });

        Begin("1997–1999 audit availability and settlement");
        ToYear(1989);
        BuyLine();
        var plc = Industry.Crisis.Assets.Single(a => a.Kind == "plc");
        Check(plc.Digits == digits && plc.Exposed == (digits == 2), "owned line firmware does not match date standard");
        ToYear(1997);
        Check(game.IndustryAuditWindow, "audit window failed to open in 1997");
        var desk = Desk("crisis");
        if (outcome == "late")
        {
            ToYear(1999);
            foreach (var asset in new[] { projectAsset, plc })
            {
                int unit = asset.Kind == "plc" ? 48000 : 18000;
                int quote = 2 * (unit + 1500 * asset.MaintenanceDebt);
                desk = Desk("crisis");
                float cash = Cash.Money;
                Press(FindButton(desk, b => b.Text == Loc.TrF("industry.crisis.audit.action", quote), "doubled late audit quote"));
                Equal(game.GameMonth, asset.Repaired, "repair date");
                var debit = Cash.Cashbook.Last(e => e.ReasonKey == "industry.crisis.audit");
                Check(debit.Amount == -quote && Math.Abs(cash - Cash.Money - quote) <= 2 && game.IndustryProjectWorkBlocked, "audit debit or work hold missing");
                Witness("late audit", new { asset.Kind, asset.Repaired, quote, debit, Industry.Crisis.AuditBusyUntil });
                Advance(3);
            }
        }
        else if (outcome == "clear")
        {
            ToYear(1998);
            desk = Desk("crisis");
            var gold = FindButton(desk, b => b.Text == Loc.Tr("industry.crisis.gold.accept"), "golden remediation contract");
            Press(gold);
            Check(Industry.Crisis.GoldenTeam != null && Teams.Teams.Any(game.IndustryTeamOnAuditContract), "gold contract did not assign a real team");
            Advance(3);
            Equal(1, Industry.Crisis.GoldenContracts, "gold contract did not pay after three months");
            Check(Industry.Milestones.Any(m => m.Id == "y2k-gold"), "gold contract chronicle record missing");
        }
        Advance((1999 - game.CampaignStartYear) * 12 + 11 - game.GameMonth);
        var installed = Industry.Crisis.Assets;
        Check(installed.Count == 2 && installed.Any(a => a.Kind == "project") && installed.Any(a => a.Kind == "plc"), "expected same project and line in each fleet: " + string.Join(",", installed.Select(a => a.Kind)));
        Witness("installed fleet before rollover", installed.ToArray());
        Check(Industry.Crisis.Rollover == null, "rollover settled before January 2000");
        Save();
        await Reload();
        Equal(1999, Year, "pre-rollover save restored the wrong year");
        Equal(digits, Industry.Crisis.DateDigits, "date choice persisted across pre-rollover load");
        Begin("January 2000 rollover and consequences");
        // The registered pure foundry supplies capacity even when it has no consumer device model.
        var supplier = Industry.Rivals.Firms.First(f => f.Asset == "foundry" && f.DivestedLines.Count == 0 &&
            f.Manufacturing?.Models.Count is null or 0 && (bool)Invoke(game, "IndependentRival", f) &&
            (bool)Invoke(game, "OwnRivalFab", f));
        var suppliedLine = new IndustryHardwareLine();
        supplier.DivestedLines.Add(suppliedLine);
        string supplierActor = IndustryReplay.StudioKey(supplier.Name);
        Witness("registered foundry comparison fixture", new { supplier.Name, supplierActor, suppliedLine.Capacity });
        Month();
        Equal(2000, Year, "rollover year");
        var crisis = Industry.Crisis;
        Equal(outcome, crisis.Rollover, "Y2K result");
        Equal("industry.crisis.rollover." + outcome, Industry.Milestones.Single(m => m.Id == "y2k-rollover").Key, "rollover chronicle result");
        float expected = outcome == "recall" ? 132000 : 0;
        var debits = Cash.Cashbook.Where(e => e.ReasonKey == "industry.crisis.claims").ToArray();
        Equal(expected, -debits.Sum(e => e.Amount), "rollover maintenance cashbook debits");
        Equal(expected, crisis.ClaimsPaid, "paid claims");
        Equal(0f, crisis.ClaimsDue, "unpaid claims");
        Equal(outcome == "recall" ? 8 : 0, crisis.TrustLost, "trust loss from the two installations");
        if (outcome == "recall") Equal(game.GameMonth + 3, crisis.ProductionResumes, "PLC shutdown deadline");
        Witness("settled claims", new { expected, debits, crisis.TrustLost, Dev.PlayerTrust });
        float claims = crisis.ClaimsPaid;
        Witness("Y2K result", new { crisis.Rollover, crisis.ClaimsPaid, crisis.ClaimsDue, crisis.TrustLost, crisis.ProductionResumes, crisis.GoldenContracts });
        for (int offset = 0; offset <= 3; offset++)
        {
            if (offset > 0) Month();
            var line = Industry.Hardware.Lines.Single();
            bool stopped = outcome == "recall" && offset < 3;
            Check((line.Capacity == line.Reserved) == stopped && (game.IndustryFactoryAvailability == 0) == stopped, "actual PLC line capacity at offset " + offset);
            var receipts = Industry.Economy.Published.Applied;
            var foundry = receipts.Where(v => v.Id.Actor == supplierActor && v.Entry is FabActivity).ToArray();
            var rivals = receipts.Where(v => v.Id.Actor != "player" && v.Id.Business == "factory" && v.Entry is Goods)
                .Select(v => new { v.Id.Actor, Goods = (Goods)v.Entry }).ToArray();
            Witness("settled line and rival factory journal", new { offset, line.Capacity, line.Reserved, line.LastBuilt, line.LastRented,
                foundry = foundry.Select(v => new { v.Id, region = v.Area.ToString(), Activity = (FabActivity)v.Entry }),
                capacity = rivals.Sum(v => v.Goods.Capacity), made = rivals.Sum(v => v.Goods.Made),
                built = rivals.Where(v => v.Goods.Made > 0).ToArray() });
            Check(foundry.SingleOrDefault()?.Entry is FabActivity { Capacity: 180 }, "pure foundry must post its own capacity");
            Check(rivals.Any(v => v.Goods is { Capacity: > 0, Made: > 0 }), "live peer must fund and start a batch in the same close");
        }
        Equal(claims, crisis.ClaimsPaid, "rollover claims collected twice");
        Equal(1, Industry.Milestones.Count(m => m.Id == "y2k-rollover"), "rollover event duplicated");
        Check(game.IndustryFactoryAvailability > 0, "post-rollover production did not resume");
        Save();
        await Reload();
        Equal(outcome, Industry.Crisis.Rollover, "rollover outcome did not persist");
        if (outcome == "clear") await CheckSharedManufacturingMarket(supplierActor);
    }

    private async Task CheckSharedManufacturingMarket(string supplierActor)
    {
        Begin("legacy wafer disruption and live chip market from the same checkpoint");
        string region = game.HomeRegion;
        var board = new IndustryHardwareBlueprint { Form = IndustryDevice.Home };
        var maker = Industry.Rivals.Firms.First(f => f.Manufacturing?.Built > 0).Name;
        (double Player, double Rival) Quotes()
        {
            var firm = Industry.Rivals.Firms.Single(f => f.Name == maker);
            return (((IndustryHardwareQuote)Invoke(game, "HardwareQuote", board, 1d, false)).UnitBom,
                ((IndustryHardwareQuote)Invoke(game, "RivalBoardQuote", firm, board, null)).UnitBom);
        }
        long Unfilled() => Industry.Economy.Published.Regions.Single(r => r.Next.Area.ToString() == region)
            .Markets.Single(m => m.Next.Product == Product.Chips).Unfilled;
        (int Player, long Foundry) Capacity()
        {
            var line = Industry.Hardware.Lines.Single();
            var supply = Industry.Economy.Published.Applied.Single(v => v.Id.Actor == supplierActor && v.Entry is FabActivity);
            return (line.Capacity - line.Reserved, ((FabActivity)supply.Entry).Capacity);
        }

        Month();
        var baselineCapacity = Capacity();
        var baselineQuote = game.EconomyQuote(region, Product.Chips);
        var baselineUnfilled = Unfilled();
        var baseline = Quotes();
        Witness("normal shared-market control", new { baselineCapacity.Player, baselineCapacity.Foundry,
            baselineQuote, baselineUnfilled, playerBom = baseline.Player, rivalBom = baseline.Rival });

        await Reload();
        int fireMonth = game.GameMonth + 1;
        Industry.Crisis.Incident = new("fire", fireMonth - 1, fireMonth, fireMonth + 6);
        const string fireSlot = "user://legacy-wafer-disruption.json";
        Save(fireSlot);
        await Reload(fireSlot);
        Month();
        var disrupted = Capacity();
        Witness("loaded legacy memory wafer supply disruption", new { disrupted.Player, disrupted.Foundry, Industry.Crisis.Incident });
        Equal(117, disrupted.Player, "legacy external wafer loss on player factory");
        Equal(117L, disrupted.Foundry, "legacy external wafer loss on independent fab");

        await Reload();
        // Use the world ledger's normal orders-before-rationing path. No shipment or payment is injected.
        Invoke(game, "PostEconomy", game.GameMonth + 1, "qa-chip-demand", "sale", "unfilled-chip-orders",
            Enum.Parse<Area>(region), new Sale(Product.Chips, 100000, 0, 0));
        Month();
        var shocked = Quotes();
        var shockedQuote = game.EconomyQuote(region, Product.Chips);
        var unfilled = Unfilled();
        Witness("world chip demand feeds both live BOM quotes", new { region, maker, shockedQuote, unfilled,
            playerBom = shocked.Player, rivalBom = shocked.Rival });
        Check(unfilled == baselineUnfilled + 100000 && shockedQuote > baselineQuote &&
            shocked.Player > baseline.Player && shocked.Rival > baseline.Rival, "published world chip shortage must raise both BOMs");
        Equal(baselineCapacity, Capacity(), "market shortage does not overwrite installed capacity");
    }

    private async Task RolloverOpening()
    {
        Begin("calendar windows for a configured opening");
        bool HasWindow(string property) => Member<bool>(game, property);
        void CheckWindows(bool software, bool hardware, bool audit)
        {
            Equal(software, HasWindow("EarlyDateEngineering"), "software date window");
            Equal(hardware, HasWindow("HardwareDateChoiceNeeded"), "hardware date window");
            Equal(audit, game.IndustryAuditWindow, "audit window");
        }
        CheckWindows(false, false, false);
        if (OpeningYear < 1980)
        {
            ToYear(1980);
            CheckWindows(false, true, false);
            ToYear(1981);
            CheckWindows(true, true, false);
            ToYear(1989);
            CheckWindows(true, true, false);
            ToYear(1990);
        }
        if (Year == 1990)
        {
            CheckWindows(false, false, false);
            ToYear(1997);
            CheckWindows(false, false, true);
            ToYear(2000);
        }
        int? expectedMonth = OpeningYear <= 2000 ? (2000 - OpeningYear) * 12 : null;
        int? RecordedMonth() => Industry.Milestones.SingleOrDefault(m => m.Id == "y2k-rollover")?.Month;
        Equal(expectedMonth, RecordedMonth(), "January rollover must be recorded even in a month-zero opening");
        Advance(1);
        Equal(expectedMonth, RecordedMonth(), "first subsequent close must not repeat or move rollover");
        CheckWindows(false, false, false);
        var crisis = Industry.Crisis;
        Check(crisis.ClaimsPaid == 0 && crisis.ClaimsDue == 0 && crisis.TrustLost == 0 && crisis.Assets.All(a => !a.Exposed), "opening generated a phantom legacy loss");
        Equal(OpeningYear <= 2000 ? "clear" : null, crisis.Rollover, "rollover in other opening");
        Witness("opening result", new { game.CampaignStartYear, Year, game.GameMonth, crisis.Rollover, crisis.DateDigits,
            assets = crisis.Assets.Select(a => new { a.Kind, a.Digits }), crisis.ClaimsPaid, crisis.TrustLost,
            milestone = Industry.Milestones.SingleOrDefault(m => m.Id == "y2k-rollover") });
        Save();
        await Reload();
        Equal(crisis.Rollover, Industry.Crisis.Rollover, "opening rollover after reload");
        Equal(expectedMonth, RecordedMonth(), "opening rollover chronicle after reload");
    }

    private string FrontierLabel(string key, params object[] args) => Loc.TrF("industry.endgame." + key, args);

    private async Task FourWalls()
    {
        Begin("four frontiers reject a garage application");
        var routes = new (string Wall, string Route, bool Hardware)[] {
            ("silicon", "photonics", true), ("memory", "pim", true),
            ("compiler", "verified", false), ("graphics", "neural", false)
        };
        foreach (var candidate in routes)
            Check(!game.StartIndustryFrontier(candidate.Route), "garage was allowed to start " + candidate.Wall);
        Check(!game.CompleteIndustryChronicle(), "chronicle could be signed before a wall shipped");
        game.QueueFree();
        await WaitFor(() => !IsInstanceValid(game), "early garage fixture disposal");
        await StartCareer(openingYear: 2030);
        SeedCash(100_000_000);
        Accelerate("start a new 2030 scenario through its normal opening snapshot; all frontier projects start empty");
        var tech = game.IndustryTech;
        foreach (var employee in Staff.Employees) employee.BirthMonth = -28 * 12;
        tech.ArchitecturePerformance = tech.PerformanceCeiling;
        tech.ProcessMaturity = tech.CompilerMaturity = 100;
        foreach (var employee in Staff.Employees) employee.PlanningLevel = 6;
        var servers = game.GetNode<ServerManager>("ServerManager");
        while (servers.CurrentTier < ServerTier.Standard) Check(servers.UpgradeServer(), "late-era research server upgrade failed");
        var office = game.GetNode<RoomManager>("RoomManager");
        int recruits = Math.Max(0, FrontierBalance.Config.MinResearchers * 2 - Staff.Employees.Count);
        var cells = from y in Enumerable.Range(0, office.GridSize.Y)
                    from x in Enumerable.Range(0, office.GridSize.X)
                    select new Vector2I(x, y);
        foreach (var cell in cells.Where(c => office.FurnitureAt(c) == null).Take(Math.Max(0, recruits - office.FreeWorkstations)))
            Check(office.PlaceFurniture(OfficeFurniture.WorkstationId, cell, 0), "office workstation purchase failed");
        for (int i = 0; i < recruits; i++)
        {
            var employee = new Employee { Name = "QA researcher " + (i + 1), Salary = 12000, PlanningLevel = 6 };
            Check(Staff.HireAtPrice(employee, 0) == EmployeeManager.DrawStatus.Ready, "late-era fixture researcher could not be hired");
        }
        Accelerate("set starting staff age and skills, then hire enough qualified researchers to keep four available during absences and validation");
        Check(Industry.Frontiers.Projects.Count == 0 && Industry.Frontiers.CeremonyMonth < 0, "frontier fixture is contaminated");
        BuyLine();
        BuyLine();
        // An ordinary commercial product supplies actual device units for royalties after conversion trials.
        var hardware = Industry.Hardware;
        hardware.Draft = new IndustryHardwareBlueprint { Form = IndustryDevice.Peripheral, Price = 90 };
        hardware.DraftName = "QA Peripheral";
        Accelerate("peripheral input fields supplied directly to the real engineering commission handler");
        Check((bool)Invoke(game, "CommissionHardware"), "normal peripheral design failed to commission");
        var device = hardware.Products.Single(p => p.Name == "QA Peripheral");
        Until(() => device.ShippedUnits > 0, 8, "commercial hardware order and shipment");
        Witness("ordinary hardware sales", new { device.Name, device.ShippedUnits });
        var firstTitle = CreateTitle("QA Heritage 1");
        await Publish(firstTitle);
        for (int i = 2; i <= 5; i++)
        {
            Month();
            await Publish(CreateTitle("QA Heritage " + i));
        }
        var engine = new GameEngine { Name = "QA inherited engine", Generation = 6, AppliedTechs = new() { "2d_v1" }, BizModel = EngineBizModel.Closed };
        engine.UpdateCapabilities();
        engine.DerivePerks();
        game.Engines.Add(engine);
        Accelerate("supplied one archived generation-six engine to satisfy graphics expertise");
        string firstId = firstTitle.DesktopId;
        string[] signedHistory = null;
        foreach (var candidate in routes)
        {
            Begin("frontier " + candidate.Wall + " pilot to commercialization");
            var config = FrontierBalance.Config;
            var state = Industry.Frontiers;
            var price = (float)Math.Round(config.PilotSetup * config.Routes[candidate.Route].SetupFactor);
            var label = FrontierLabel("open", FrontierLabel("route." + candidate.Route), price);
            float cash = Cash.Money;
            Check(game.IndustryWallReadiness(candidate.Wall) >= config.FrontierThreshold,
                $"late-era fixture below {candidate.Wall} readiness: {game.IndustryWallReadiness(candidate.Wall)}");
            Press(FindButton(Desk("endgame"), b => b.Text == label, "start " + candidate.Route));
            var pilot = state.Projects[candidate.Wall];
            Check(pilot.Stage == IndustryFrontierStage.Pilot && pilot.Proof == 0 && pilot.Validation == 0 && Cash.Money < cash,
                "pilot start did not debit setup or started with completed output");
            Check(!game.ShipIndustryFrontier(candidate.Wall), "unproven pilot shipped");
            var next = routes.First(other => other.Wall != candidate.Wall);
            Check(!game.StartIndustryFrontier(next.Route), "concurrent frontier bypassed active slot");
            Press(FindButton(Desk("endgame"), b => b.Text == FrontierLabel("funding.3"), "maximum funded pilot"));
            int pilotStart = game.GameMonth;
            while (pilot.Stage == IndustryFrontierStage.Pilot && game.GameMonth - pilotStart < 36)
            {
                Month();
                if (game.GameMonth == pilotStart + 1 || game.GameMonth == pilotStart + 36)
                    Witness("frontier pilot attendance and spend", new { pilot.Proof, pilot.Spent, pilot.Funding, pilot.LastFundedMonth,
                        crew = Member<double>(game, "FrontierAvailableResearchers"), game.IndustryBreakthroughFactor, staff = Staff.Employees.Count,
                        servers.CurrentTier, lastServerReceipt = servers.LastReceipt });
            }
            Check(pilot.Stage == IndustryFrontierStage.Proven, "pilot proof did not settle within 36 months");
            Check(pilot.Spent > price && pilot.Proof >= config.ProofTarget, "proof did not consume monthly investment");
            Check(!game.ShipIndustryFrontier(candidate.Wall), "research proof alone commercialized a frontier");
            GameProject flagship = null;
            if (candidate.Hardware)
            {
                Press(FindButton(Desk("endgame"), b => b.Text == FrontierLabel("allocate", 75), "convert line at 75% capacity"));
                Check(pilot.Stage == IndustryFrontierStage.Validation && pilot.Lots == 0, "line conversion skipped validation");
                Check(!game.ShipIndustryFrontier(candidate.Wall), "unvalidated factory was allowed to ship");
                Until(() => pilot.Validation >= config.CommercialYield, 42, "commercial manufacturing yield");
                Check(pilot.Lots > 1 && pilot.Accepted > 0, "no accepted factory batches");
            }
            else
            {
                flagship = CreateTitle("QA " + candidate.Wall + " flagship", .8f);
                Press(FindButton(Desk("endgame"), b => b.Text == FrontierLabel("designate", flagship.Name), "select live flagship"));
                Equal(flagship.DesktopId, pilot.Flagship, "validation flagship identity");
                Press(FindButton(Desk("endgame"), b => b.Text == FrontierLabel("funding.3"), "maximum funded software validation"));
                Until(() => pilot.Validation >= config.ProofTarget, 36, "software commercial validation");
                Check(!game.ShipIndustryFrontier(candidate.Wall), "unreleased flagship commercialized a frontier");
                await Publish(flagship);
            }
            Press(FindButton(Desk("endgame"), b => b.Text == FrontierLabel("ship"), "commercialize " + candidate.Wall));
            Check(game.IndustryWallBroken(candidate.Wall) && pilot.ShippedMonth == game.GameMonth && state.Active.Length == 0,
                "commercialization did not settle the wall");
            var milestone = Industry.Milestones.Single(m => m.Id == "frontier:shipped:" + candidate.Wall);
            Equal(pilot.ShippedMonth, milestone.Month, "commercial chronicle date");
            if (signedHistory == null)
            {
                Begin("automatically signed completion chronicle and same-save continuation");
                var ceremony = game.UiLayer.GetChildren().OfType<Control>().Single(n => n.Name == "IndustryCompletionChronicle");
                Equal(game.GameMonth, state.CeremonyMonth, "ceremony is stamped with current month");
                Equal(candidate.Wall, state.FirstWall, "first wall title identity");
                signedHistory = game.GetIndustryCompletionChronicle().Select(m => m.Id).ToArray();
                Check(signedHistory.Contains("frontier:title") && signedHistory.Contains(milestone.Id), "signed chronicle lacks title or commercial milestone");
                var title = game.IndustryCompletionTitleKey();
                Check(title.StartsWith("industry.endgame.legacy.silicon.", StringComparison.Ordinal) &&
                    Loc.Tr(title) != title && Industry.Milestones.Single(m => m.Id == "frontier:title").Key == title,
                    "ceremony legacy title missing from translation or signed history");
                Press(FindButton(ceremony, b => b.Text == FrontierLabel("continue"), "continue same studio"));
                game.Paused = true;
                Check(FrontierBalance.Rules.All(game.IndustryEndlessRuleEnabled), "endless rules did not default to enabled");
                Press(FindButton(Desk("endgame"), b => b.Text == FrontierLabel("creator"), "disable the five endless rules"));
                Check(FrontierBalance.Rules.All(r => !game.IndustryEndlessRuleEnabled(r)), "all-off preset left a rule enabled");
                Press(FindButton(Desk("endgame"), b => b.Text == FrontierLabel("empire"), "enable the five endless rules"));
                Check(FrontierBalance.Rules.All(game.IndustryEndlessRuleEnabled), "all-on preset left a rule disabled");
                foreach (string rule in new[] { "rivals", "retirement" })
                {
                    var toggle = (CheckButton)FindButton(Desk("endgame"), b => b.Text == FrontierLabel("rule." + rule), "toggle " + rule);
                    toggle.ButtonPressed = false;
                }
                Check(!game.IndustryEndlessRuleEnabled("rivals") && !game.IndustryEndlessRuleEnabled("retirement") &&
                      game.IndustryEndlessRuleEnabled("poison"), "mixed endless settings did not take effect");
                Save();
                await Reload();
                pilot = Industry.Frontiers.Projects[candidate.Wall];
                servers = game.GetNode<ServerManager>("ServerManager");
                Check(game.IndustryWallBroken("silicon") && !game.IndustryEndlessRuleEnabled("rivals") &&
                    !game.IndustryEndlessRuleEnabled("retirement") && game.IndustryEndlessRuleEnabled("poison"), "mixed endless settings or first wall lost on load");
                Check(game.HasStudioClock && Dev.CompletedProjects.Any(p => p.DesktopId == firstId), "continue failed to preserve the studio catalogue");
                Witness("endless rules after load", new { Industry.Frontiers.FirstWall, Industry.Frontiers.CeremonyMonth,
                    disabled = Industry.Frontiers.DisabledRules.ToArray(), signedEntries = signedHistory.Length, title });
            }
            Until(() => pilot.Receipts > 0, 4, "commercial receipts for " + candidate.Wall);
            Witness("frontier commercialization", new { candidate.Wall, candidate.Route, pilot.Proof, pilot.Validation, pilot.Lots,
                pilot.Accepted, pilot.Flagship, pilot.Receipts, pilot.Spent, pilot.ShippedMonth });
        }
        Begin("four-wall physics and standard hardware commissioning");
        Check(routes.All(x => game.IndustryWallBroken(x.Wall) && game.WorldTechnology.IsAvailable("frontier.wall." + x.Wall)),
            "four commercial wall receipts were not retained together");
        Check(signedHistory.SequenceEqual(game.GetIndustryCompletionChronicle().Select(e => e.Id)), "ongoing career changed the signed history");
        Check(!Desk("endgame").FindChildren("*", "LineEdit", true, false).OfType<LineEdit>()
            .Any(line => line.PlaceholderText == FrontierLabel("console.name")), "removed singularity commission still appears");
        var limits = game.ApplyIndustryFrontierHardware(new IndustryHardwareLimits(1, 1, 0, 0, 1));
        Check(limits.ComputeFactor > 1 && limits.YieldFactor is > 0 and < 1 && limits.HeatFactor > 0 && limits.BomFactor > 0,
            "compound engineering gains erased a physical tradeoff");
        Witness("compound frontier engineering", new { limits.ComputeFactor, limits.YieldFactor, limits.HeatFactor, limits.BomFactor });
        Industry.Hardware.Draft = new IndustryHardwareBlueprint { Form = IndustryDevice.Home,
            Accelerator = IndustryAccelerator.Tensor, Price = 299 };
        Accelerate("supply a tensor home-console draft to the standard hardware editor");
        var consoleDesk = Desk("hardware");
        Press(FindButton(consoleDesk, b => b.Text == Loc.Tr("industry.hardware.page.design"), "standard hardware design page"));
        var nameField = consoleDesk.FindChildren("*", "LineEdit", true, false).OfType<LineEdit>()
            .Single(line => line.PlaceholderText == Loc.Tr("industry.hardware.name"));
        const string consoleName = "QA Frontier Console";
        nameField.Text = consoleName;
        nameField.EmitSignal(LineEdit.SignalName.TextChanged, consoleName);
        var beforeCommission = Cash.Money;
        Press(FindButton(consoleDesk, b => b.Text == Loc.Tr("industry.hardware.commission"), "commission the standard tensor console"));
        var console = Industry.Hardware.Products.Single(p => p.Name == consoleName);
        Check(console.Blueprint.Accelerator == IndustryAccelerator.Tensor && Cash.Money < beforeCommission,
            "normal tensor-console commission did not preserve the design or debit engineering costs");
        var machine = game.ResolveOwnTarget(console.Id);
        Check(machine != null && console.ShippedUnits == 0, "expected the newly commissioned model before its first shipment");
        var source = Dev.CreateProject("QA Frontier Console Exclusive", GameGenre.SIM, GameTheme.Modern, machine.Platform,
            8, MarketingStrategy.LowKey, 0, blueprint: new DesignBlueprint { Target = machine, ModuleMask = DesignBlueprint.LocalCoop });
        Check(source?.PlatformTarget?.SameModel(machine) == true && source.PerformanceSpec is { SpecificTarget: true },
            "source did not sign the console model and performance limits");
        await Publish(source);
        string sourceId = source.DesktopId;
        for (int i = 0; i < 18 && console.FirstSale == null; i++)
        {
            Check(console.ShippedUnits == 0 && source.Market.Receipts.Count == 0, "unshipped model recorded sales");
            Month();
        }
        Check(console.FirstSale != null && console.ShippedUnits > 0 && console.LastSale.Month == game.GameMonth,
            $"normal console had no first shipment within 18 closes: launch={console.LaunchMonth}, last={console.LastSale}");
        Check(source.Market.Receipts.Single() is { Target: not null } listing && listing.Month == console.FirstSale.Month,
            "source missed its first model settlement");
        Witness("model-specific source and first hardware market month", new { console.Name, console.Id, console.ShippedUnits,
            console.LastSale.Orders, sourceId, source.OriginalReleaseMonth, source.Sales, modelReceipts = source.Market.Receipts.Count });

        Begin("ordinary remaster of the same model-specific source");
        Save();
        var ordinary = Dev.CreatePostReleaseContent(source, PostReleaseType.Remaster);
        Check(ordinary?.Platform == machine.Platform && machine.SameModel(ordinary.PlatformTarget) &&
            ordinary.PerformanceSpec is { SpecificTarget: true } && ordinary.PerformanceSpec.ComputeLimit == machine.ComputeLimit,
            "ordinary remaster lost its model or signed performance limits");
        Witness("ordinary remaster creation", new { ordinary.Name, model = ordinary.PlatformTarget.Name, ordinary.PerformanceSpec });
        await Reload();
        source = Dev.CompletedProjects.Single(p => p.DesktopId == sourceId);
        Check(!Dev.Projects.Any(p => p.BaseProject == source && p.PostRelease == PostReleaseType.Remaster), "comparison checkpoint contains a remaster");

        Begin("commission, produce and settle the all-platform remaster");
        var remaster = FrontierLabel("remaster", source.Name, GameDevManager.GetPostReleaseCost(PostReleaseType.Remaster, source));
        Press(FindButton(Desk("endgame"), b => b.Text == remaster, "create all-platform legacy remaster"));
        var legacyEdition = Dev.Projects.Single(p => p.BaseProject == source && p.PostRelease == PostReleaseType.Remaster);
        var budget = source.Blueprint.ForTarget(null).Quote(Platform.All, source.EquippedComponents);
        int signedMonth = game.GameMonth;
        void CheckScope()
        {
            Equal(Platform.All, legacyEdition.Platform, "legacy remaster platforms");
            Check(legacyEdition.PlatformTarget == null && legacyEdition.PerformanceSpec is { SpecificTarget: false } spec &&
                spec.SignedMonth == signedMonth && spec.ComputeLimit == budget.ComputeLimit && spec.StorageLimit == budget.StorageLimit &&
                spec.ComputeUsed == budget.ComputeUsed && spec.StorageUsed == budget.StorageUsed, "incorrect signed all-platform performance budget");
            Check(machine.SameModel(source.PlatformTarget) && source.PerformanceSpec is { SpecificTarget: true } &&
                legacyEdition.BaseProject == source && Industry.Frontiers.Remasters.ContainsKey(sourceId), "source or frontier registration changed");
        }
        CheckScope();
        string editionId = legacyEdition.DesktopId;
        var crew = Teams.CreateTeam("QA Remaster Production", Staff.Employees.ToList());
        foreach (var member in crew.Members)
        {
            member.SetSkill(SkillType.Program, 6);
            member.SetSkill(SkillType.Art, 6);
            member.SetSkill(SkillType.Audio, 6);
        }
        Accelerate("assemble the existing staff as a skilled production team for the remaster without supplying completed-build progress");
        Check(Dev.StartDevelopment(legacyEdition, crew), "could not assign the remaster to a production team");
        for (int i = 0; i < 36 && !legacyEdition.IsReleased; i++)
        {
            Month();
            if (i == 0 || i == 35 || legacyEdition.IsReleased)
                Witness("remaster production", new { legacyEdition.Phase, legacyEdition.DevProgress, legacyEdition.EstimatedMonths,
                    legacyEdition.MonthsSpent, legacyEdition.IsReleased, staff = crew.Members.Count, crew.Task,
                    block = Dev.ReleaseBlockReason(legacyEdition) });
        }
        Check(legacyEdition.IsReleased, "team production and publication of the remaster did not settle within 36 months");
        Check(Dev.CompletedProjects.Contains(legacyEdition), "published remaster missing from the catalogue");
        int launchMonth = legacyEdition.OriginalReleaseMonth;
        void CheckSettlements()
        {
            var market = legacyEdition.Market;
            Equal(game.GameMonth, market.LastMonth, "all-platform settlement watermark");
            Equal(game.GameMonth - launchMonth + 1, market.Receipts.Count, "one remaster settlement per month");
            for (int age = 0; age < market.Receipts.Count; age++)
            {
                var row = market.Receipts[age];
                Check(row.Month == launchMonth + age && row.Age == age && row.Target == null &&
                    row.Audit?.StorefrontShare == GameDevManager.StoreShare(Platform.All), "incorrect all-platform receipt at age " + age);
            }
            Equal(1 - GameDevManager.AudienceOverlap(Platform.All, source.Platform), market.Edition.Unserved, "remaster launch audience");
            Equal(market.Receipts.Sum(r => r.Units), legacyEdition.Sales, "booked remaster units");
            Equal(market.Receipts.Sum(r => r.Gross), market.Gross, "booked remaster gross");
        }
        CheckSettlements();
        Month();
        CheckSettlements();
        var booked = legacyEdition.Market.Receipts.Select(r => (r.Month, r.Units, r.Gross, r.Net)).ToArray();
        Save();
        await Reload();
        source = Dev.CompletedProjects.Single(p => p.DesktopId == sourceId);
        legacyEdition = Dev.CompletedProjects.Single(p => p.DesktopId == editionId);
        CheckScope();
        CheckSettlements();
        Check(booked.SequenceEqual(legacyEdition.Market.Receipts.Select(r => (r.Month, r.Units, r.Gross, r.Net))), "reload changed the remaster ledger");
        Month();
        CheckSettlements();
        Check(routes.All(x => game.IndustryWallBroken(x.Wall)), "all-wall postgame was not restored");
        var hardwareAfterLoad = Industry.Hardware.Products.Single(p => p.Id == machine.ProductId);
        Check(hardwareAfterLoad.Name == consoleName && hardwareAfterLoad.FirstSale is { } shipment &&
            shipment.Month == console.FirstSale.Month && shipment.Units == console.FirstSale.Units &&
            source.Market.Receipts.FirstOrDefault() is { Target: not null } first && first.Month == hardwareAfterLoad.FirstSale.Month &&
            source.Market.Receipts.All(r => r.Target != null), "source lost its model market at first shipment or reload");
        Witness("all-platform remaster settlements across reload", new { sourceId, editionId, model = source.PlatformTarget.Name,
            hardwareAfterLoad.ShippedUnits, sourceUnits = source.Sales, sourceReceipts = source.Market.Receipts.Count,
            platform = legacyEdition.Platform.ToString(), legacyEdition.PerformanceSpec, legacyEdition.Market.Edition.Unserved, legacyEdition.Sales,
            receipts = legacyEdition.Market.Receipts.Select(r => new { r.Month, r.Age, r.Units, r.Gross, r.Net, r.Audit.StorefrontShare, r.Target }) });
    }

    private async Task Legacy()
    {
        Begin("earn and spend a studio legacy point");
        Accelerate("position the talent timer one second before a point; settle the real month and use the talent desk");
        if (Member<bool>(game, "_tutorialOfferPending") || Member<bool>(game, "_tutorialOfferOpen"))
        {
            await WaitFor(() => Buttons(game).Any(b => b.Name == "DeclineTutorial"), "initial walkthrough would not open");
            Press(FindButton(game, b => b.Name == "DeclineTutorial", "skip initial walkthrough"));
        }
        var project = CreateTitle("QA Talent Debut");
        await Publish(project);
        Check(game.EraShowsApp("talent"), "talent desktop entry not disclosed after the release");
        game.LegacyTalents.PlaySeconds = StudioLegacy.SecondsPerPoint - 1;
        Equal(0, game.LegacyTalents.Available, "no legacy point before settlement");
        Month();
        Equal(1, game.LegacyTalents.Available, "first legacy point earned on month close");
        Witness("legacy time after month close", new { game.LegacyTalents.PlaySeconds, game.LegacyTalents.Available });
        Invoke(game, "ShowTalentTree");
        Press(FindButton(game.UiLayer, b => b.Name == "Talent_Production_1", "production talent rank one"));
        Equal(1, game.LegacyTalents.Production, "legacy production rank");
        Equal(0, game.LegacyTalents.Available, "legacy point spent");
        Check(game.LegacyTalents.ProductionMultiplier > 1, "legacy talent has no production effect");
        Save();
        await Reload();
        Equal(1, game.LegacyTalents.Production, "legacy rank persisted");
        Equal(1980, Year, "new career epoch before old-slot compatibility probe");
        Witness("persisted legacy rank", new { game.LegacyTalents.Production, game.LegacyTalents.ProductionMultiplier, game.LegacyTalents.Available });

        Begin("historical slot without campaign epoch");
        const string oldSlot = "user://old-epoch-fixture.json";
        // A pre-business save has no calendar-dependent exchange or lottery ledger.
        using var savedSlot = SaveFileIO.Read(Slot);
        var payload = JsonObject.Create(savedSlot.RootElement);
        Check(payload["meta"].AsObject().Remove("CampaignStartYear"), "fixture requires the new epoch field before conversion");
        Check(payload["meta"].AsObject().Remove("CampaignKind"), "fixture requires the new campaign tag before conversion");
        foreach (string section in new[] { "industryCampaign", "business", "opening", "worldTech", "replaySimulation", "outsourceOffers" })
            payload.Remove(section);
        File.WriteAllText(ProjectSettings.GlobalizePath(oldSlot), payload.ToJsonString());
        Accelerate("strip both calendar fields and the campaign, business, opening (including offers), and world-technology sections from the saved rank checkpoint");
        await Reload(oldSlot);
        Equal(2025, Year, "field-less slot epoch");
        Check(!game.HasIndustryCampaign, "old save unexpectedly entered the 1980 campaign");
        int month = game.GameMonth;
        Invoke(game, "OnMonthEnd");
        Equal(month + 1, game.GameMonth, "old slot did not keep operating after migration");
        Equal(2025, Year, "old slot changed epoch during playback");
        Equal(1, game.LegacyTalents.Production, "legacy production rank lost during old-epoch load");
        Save(oldSlot);
        using var rewrittenSlot = SaveFileIO.Read(oldSlot);
        var rewritten = JsonObject.Create(rewrittenSlot.RootElement);
        Equal(2025, (int)rewritten["meta"]["CampaignStartYear"], "old epoch not written explicitly on the next save");
        Witness("historical slot normalization", new { epoch = Year, game.GameMonth, game.LegacyTalents.Production });
    }
}
#endif
