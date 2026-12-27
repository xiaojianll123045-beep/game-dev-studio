using Godot;
using ResearchPortfolio;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

public partial class PlaytestCareer : Node
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private GameManager _game;
    private string _step = "startup";
    private readonly HashSet<string> _postLaunchEvents = new(StringComparer.Ordinal);

    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            Require(args.Length == 1, "expected a start year");
            int year = int.Parse(args[0], CultureInfo.InvariantCulture);
            string profile = Path.GetFullPath(OS.GetEnvironment("TYCOON_PLAYTEST_PROFILE"));
            string user = Path.GetFullPath(OS.GetUserDataDir());
            Require(Path.GetRelativePath(profile, user).StartsWith("Godot" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                $"unexpected user:// location {user}");
            GD.Print($"PLAYTEST PROFILE {user}");
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 1;
            Loc.SetLang(1);
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = GlobalSettings.AutoSaveEnabled = false;
            GlobalSettings.ReportPopupsEnabled = GlobalSettings.WindowGuidesEnabled = false;
            GlobalSettings.Save();
            await Frame();
            GetTree().CurrentScene = null; // Keep this observer alive across production scene changes.
            await OpenCareer(year);
            if (year == 1980) await FullCareer();
            else
            {
                for (int month = 1; month <= 6; month++) await CloseMonth();
                Require(_game.GameMonth == 6 && _game.CampaignStartYear == year, "incorrect endpoint for era smoke");
            }
            GD.Print($"PLAYTEST PASS year={year} month={_game.GameMonth}");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr($"PLAYTEST FAIL step={_step} month={_game?.GameMonth} {error.GetBaseException()}");
            GetTree().Quit(1);
        }
    }

    private async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    private async Task<T> WaitFor<T>(Func<T> lookup, string description) where T : class
    {
        for (int frame = 0; frame < 480; frame++)
        {
            if (lookup() is { } value) return value;
            await Frame();
        }
        throw new TimeoutException(description);
    }

    private static T Find<T>(Node parent, string name) where T : Node => parent.FindChild(name, true, false) as T;
    private static IEnumerable<Button> Buttons(Node parent) => parent.FindChildren("*", "Button", true, false).OfType<Button>()
        .Where(button => button.IsVisibleInTree() && !button.Disabled && !button.IsQueuedForDeletion());
    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
    private void Begin(string step) { _step = step; GD.Print($"PLAYTEST BEGIN {step}"); }
    private static void Press(Button button)
    {
        Require(button != null && !button.Disabled && button.IsVisibleInTree(), "button missing or disabled");
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }
    private static void Select(OptionButton options, int index)
    {
        Require(index >= 0 && index < options.ItemCount && !options.IsItemDisabled(index), "selection unavailable");
        options.Select(index);
        options.EmitSignal(OptionButton.SignalName.ItemSelected, index);
    }
    private static void Enter(LineEdit field, string value)
    {
        field.Text = value;
        field.EmitSignal(LineEdit.SignalName.TextChanged, value);
    }
    private static object Invoke(object target, string name, params object[] args) => target.GetType().GetMethods(Instance)
        .Single(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(target, args);
    private static T Read<T>(object target, string name) => (T)target.GetType().GetProperty(name, Instance).GetValue(target);

    private async Task<MenuManager> Menu()
    {
        var menuPath = ProjectSettings.GetSetting("application/run/main_scene").AsString();
        Require(GetTree().ChangeSceneToFile(menuPath) == Error.Ok, "could not open production menu");
        return await WaitFor(() => GetTree().CurrentScene as MenuManager, "main menu");
    }

    private async Task OpenCareer(int year)
    {
        Begin($"opening year={year}");
        var menu = await Menu();
        Press(Buttons(menu).Single(button => Find<Label>(button, "ShortcutCaption")?.Text == Loc.Tr("menu.new_game")));
        _game = await WaitFor(() => GetTree().CurrentScene as GameManager, "production career scene");
        Require(_game.SceneFilePath == "res://scenes/main.tscn", "unexpected career scene");
        var opening = await WaitFor(() => Find<ConfirmationDialog>(_game, "CareerOpening"), "opening form");
        var yearOptions = Find<OptionButton>(opening, "OpeningYear");
        int regionIndex = year switch { 1960 => 1, 1980 => 2, 2020 => 4, _ => throw new ArgumentOutOfRangeException(nameof(year)) };
        Select(yearOptions, yearOptions.GetItemIndex(year));
        Select(Find<OptionButton>(opening, "OpeningRegion"), regionIndex);
        var capital = Find<LineEdit>(opening, "OpeningCapital");
        string amount = year == 1980 ? "8000000" : capital.Text;
        if (year == 1980) Enter(capital, amount);
        Press(opening.GetOkButton());
        if (year == 1980)
            Press((await WaitFor(() => Find<ConfirmationDialog>(opening, "OpeningCustomCapitalConfirm"), "capital confirmation")).GetOkButton());
        var founder = await WaitFor(() => Find<Control>(_game, "FounderCreation"), "founder form");
        Enter(Find<LineEdit>(founder, "FounderNameInput"), "Alex Chen");
        Enter(Find<LineEdit>(founder, "FounderCompanyInput"), "Paper Kite Studio");
        for (int i = 0; i < 7 && _game.Founder.UnusedPoints > 0; i++)
        {
            var plus = Find<Button>(founder, "FounderPlus" + i);
            while (_game.Founder.UnusedPoints > 0 && !plus.Disabled) Press(plus);
        }
        Press(Find<Button>(founder, "FounderStart"));
        Require(_game.Founder.HasCreated && _game.Founder.CompanyName == "Paper Kite Studio" && _game.Founder.Name == "Alex Chen",
            "founder form did not start the career");
        Require(_game.CampaignStartYear == year && _game.HomeRegion == WorldOpening.RegionIds[regionIndex] && _game.GameMonth == 0,
            "year or region mismatch");
        Require(OpeningAmount.TryRead(amount, out _) &&
            _game.ResMgr.Money == float.Parse(amount, NumberStyles.Float, CultureInfo.InvariantCulture), "opening funds mismatch");
        GD.Print($"PLAYTEST OPEN year={year} region={_game.HomeRegion} cash={_game.ResMgr.Money:R} seed={_game.ReplayStreams?.Seed} menu_save={StudioSaveLibrary.ActivePath}");
        bool inheritsWideKernel = year == 2020;
        var tech = Read<IndustryTechnologyState>(_game, "IndustryTech");
        foreach (var id in new[] { "os.Wide", "kernel64", "industry.wall.address64" })
        {
            var receipt = _game.WorldTechnology.FirstEvidence(id);
            Require(_game.WorldTechnology.IsAvailable(id) == inheritsWideKernel &&
                (!inheritsWideKernel || receipt is { Kind: WorldTechEvidenceKind.Snapshot, Month: 0 }), $"incorrect opening availability for {id}");
        }
        bool addressProposal = tech.Proposals().Any(proposal => proposal.Id == "address64");
        if (inheritsWideKernel)
            Require(!addressProposal && tech.AddressableMemoryKB > IndustryTechnologyState.FourGiBInKB &&
                !_game.WorldTechnology.CanUse(GameManager.PlayerTechCompany, "os.Wide"), "inherited market kernel should remove the world limit without granting a studio OS implementation");
        GD.Print($"PLAYTEST TECH year={year} wide_snapshot={inheritsWideKernel} address64_proposal={addressProposal} addressable_kb={tech.AddressableMemoryKB:R}");
        var decline = await WaitFor(() => Find<Button>(_game, "DeclineTutorial"), "optional tutorial offer");
        Press(decline);
        await DrainDialogs();
    }

    private GameDevManager Dev => _game.GetNode<GameDevManager>("GameDevManager");
    private StoryEvents Story => _game.GetNode<StoryEvents>("StoryEvents");

    private async Task FullCareer()
    {
        var people = _game.GetNode<EmployeeManager>("EmployeeManager");
        var teams = _game.GetNode<TeamManager>("TeamManager");
        var rooms = _game.GetNode<RoomManager>("RoomManager");
        Begin("hire and form team");
        var founder = people.Employees.Single(person => person.IsFounder);
        var hiring = people.DrawCandidates(1, out var candidates, SkillType.Program);
        Require(hiring == EmployeeManager.DrawStatus.Ready, $"candidate draw {hiring}");
        var candidate = candidates.Single();
        Require(people.SignCandidate(candidate) == EmployeeManager.DrawStatus.Ready && people.Employees.Contains(candidate), "candidate did not join");
        var team = teams.CreateTeam("Paper Kite Production", [founder, candidate], founder);
        Require(team?.Members.Count == 2, "could not create the production team");
        GD.Print($"PLAYTEST STAFF employed={people.Employees.Count} team_members={team.Members.Count}");
        Begin("rent first office");
        var firstTier = HouseData.NextTier(rooms.CurrentTier);
        double cashBefore = _game.ResMgr.Money;
        Require(rooms.MoveToBiggerHouse() && rooms.CurrentTier == firstTier && rooms.TotalMonthlyRent > 0 && _game.ResMgr.Money < cashBefore,
            "office move or rent missing");
        GD.Print($"PLAYTEST OFFICE tier={rooms.CurrentTier} monthly_rent={rooms.TotalMonthlyRent} move_paid={cashBefore - _game.ResMgr.Money}");
        Begin("create first game");
        var project = CreateGame("Paper Kite Arcade", team, 5);
        bool sawDevelopment = false;
        int devMonths = 0;
        for (int months = 0; months < 28 && (!Dev.CanReleaseNow(project) || project.PolishMonths == 0); months++)
        {
            await PlanProject(project, team);
            var phase = project.Phase;
            await CloseMonth();
            GD.Print($"PLAYTEST PROJECT month={_game.GameMonth} phase={phase}->{project.Phase} progress={project.DevProgress:F4} polish_months={project.PolishMonths}");
            if (phase == DevPhase.Developing) { sawDevelopment = true; devMonths++; }
        }
        Require(sawDevelopment && devMonths >= 2 && project.PolishMonths >= 1 && Dev.CanReleaseNow(project), "project did not finish concept, development and polishing");
        Begin("release first game");
        string releaseError = Dev.TryLaunchProject(project, team);
        Require(releaseError == null && project.IsReleased && Dev.CompletedProjects.Contains(project), $"launch rejected {releaseError}");
        await DrainDialogs();
        int releaseMonth = _game.GameMonth;
        GD.Print($"PLAYTEST RELEASE month={releaseMonth} score={project.ReleaseReviewScore} title={project.Name}");
        await BuyComputer(rooms);
        Begin("fund research plan");
        var book = (PortfolioBook)Invoke(_game, "ReadCurrentPortfolio");
        var domain = book.Policy.Domains.First().DomainId;
        var leads = (IEnumerable<(LeadId Id, string Title)>)Invoke(_game, "ResearchLeadChoices");
        var lead = leads.Single(item => item.Title == team.Name).Id;
        var plan = book.Policy with
        {
            Mode = BudgetMode.Fixed,
            FixedBudget = 1000,
            Domains = [..book.Policy.Domains.Select(share => share with { Share = share.DomainId == domain ? Ratio.One : Ratio.Zero })],
            Assignments = [new(lead, domain, new Ratio(1, 4))]
        };
        Require(_game.TrySetResearchPortfolio(plan, _game.GameMonth), "budget application failed");
        // An active project keeps ordinary studio story events eligible after the first release.
        Begin("start follow-up project and trade for 24 months");
        var followUp = CreateGame("Paper Kite Journeys", team, 12);
        var seen = Story.GetTriggeredEvents().ToHashSet(StringComparer.Ordinal);
        for (int i = 1; i <= 36 && (i <= 24 || !_postLaunchEvents.Any(IsRandomStory)); i++)
        {
            await PlanProject(followUp, team);
            await CloseMonth();
            foreach (string marker in Story.GetTriggeredEvents().Where(seen.Add))
            {
                GD.Print($"PLAYTEST STORY month={_game.GameMonth} key={marker}");
                _postLaunchEvents.Add(marker);
            }
            if (i == 1)
            {
                var close = ((PortfolioBook)Invoke(_game, "ReadCurrentPortfolio")).Closed.Last();
                Require(close.PortfolioPaid == 1000 && close.Domains.Any(row => row.DomainId == domain && row.EffectiveInvestment.CompareTo(Ratio.Zero) > 0),
                    $"research funding did not reach staffed work, paid={close.PortfolioPaid}");
                GD.Print($"PLAYTEST RESEARCH month={close.CloseMonth} domain={domain} paid={close.PortfolioPaid} hours={close.Domains.Single(row => row.DomainId == domain).ResearchHours}");
            }
        }
        Require(_game.GameMonth - releaseMonth >= 24 && project.MonthsOnMarket >= 24, "post-release close count mismatch");
        Require(_postLaunchEvents.Any(IsRandomStory), "no naturally generated random story event after release");
        GD.Print($"PLAYTEST MARKET months={project.MonthsOnMarket} sales={project.Sales}");
        Begin("save, reopen from main menu and continue");
        string path = StudioSaveLibrary.ActivePath;
        int savedMonth = _game.GameMonth;
        double savedCash = _game.ResMgr.Money;
        Require(path != null && path.StartsWith("user://", StringComparison.Ordinal) && (bool)Invoke(_game, "SaveGame"), "save failed");
        Require(System.IO.File.Exists(ProjectSettings.GlobalizePath(path)), "save file missing");
        var menu = await Menu();
        Press(Buttons(menu).Single(button => Find<Label>(button, "ShortcutCaption")?.Text == Loc.Tr("menu.continue")));
        _game = await WaitFor(() => GetTree().CurrentScene as GameManager, "continue career scene");
        await WaitFor(() => _game.HasStudioClock && _game.GameMonth == savedMonth ? _game : null, "continue did not restore the month");
        Require(_game.HomeRegion == "EA" && _game.CampaignStartYear == 1980 && _game.ResMgr.Money == savedCash &&
            Dev.CompletedProjects.Any(p => p.Name == "Paper Kite Arcade" && p.Sales == project.Sales), "restored business state differs");
        GD.Print($"PLAYTEST RESTORED month={savedMonth} cash={savedCash:R} path={path}");
        await DrainDialogs();
        await CloseMonth();
    }

    private GameProject CreateGame(string title, Team team, int duration)
    {
        var project = Dev.CreateProject(true, title, _game.EraGenres().First(), GameTheme.Fantasy,
            Platform.PC, duration, Enum.GetValues<MarketingStrategy>()[0], 0, scale: .15f, selectedEngine: _game.Engines.First());
        Require(project != null && Dev.StartDevelopment(project, team) && project.Phase == DevPhase.ConceptPlanning, "project did not enter concept");
        GD.Print($"PLAYTEST CONCEPT month={_game.GameMonth} title={title} phase={project.Phase}");
        return project;
    }

    private async Task PlanProject(GameProject project, Team team)
    {
        if (GameDevManager.NeedsPlaytestReview(project))
            Require(Dev.TryApplyPlaytest(project, PlaytestChoice.Keep), "playtest review rejected");
        if (project.StagePlan is { PlannerId: 0 } stage)
            Require(team.Members.Any(person => Dev.AssignStagePlanner(project, stage, person)), $"no planner for {stage.Target}");
        await DrainDialogs();
    }

    private async Task BuyComputer(RoomManager rooms)
    {
        Begin("purchase office computer");
        var seats = ((IEnumerable<ComputerSeat>)Invoke(_game, "OfficeSeats")).ToArray();
        foreach (var seat in seats.OrderBy(seat => _game.CurrentComputer(seat.Id) != null))
        foreach (var model in OfficeComputerCatalog.Data.Models.Where(model => _game.WorldTechnology.IsAvailable(model.Tech)))
        {
            var build = Invoke(_game, "NewOfficeBuild", model.Id);
            var offer = ((IEnumerable<ComputerOffer>)Invoke(_game, "OfficeOffers", build)).FirstOrDefault(candidate => candidate.Source == "assembly");
            if (offer == null) continue;
            double before = _game.ResMgr.Money;
            var order = Invoke(_game, "PlanComputers", new[] { seat.Id }, offer, 100_000d, true);
            if (order == null) continue;
            object[] purchase = [order, 0d];
            Require((bool)Invoke(_game, "CommitComputers", purchase) && (double)purchase[1] > 0 && _game.ResMgr.Money < before,
                "computer purchase not charged");
            await DrainDialogs();
            GD.Print($"PLAYTEST COMPUTER month={_game.GameMonth} seat={seat.Id} model={model.Id} paid={purchase[1]}");
            return;
        }
        throw new InvalidOperationException($"no available computer order for {rooms.CurrentTier}");
    }

    private static bool IsRandomStory(string marker) => marker.StartsWith("romance_", StringComparison.Ordinal) ||
        marker.StartsWith("code_war_", StringComparison.Ordinal) || marker.StartsWith("team_building_", StringComparison.Ordinal) ||
        marker.StartsWith("training_opp_", StringComparison.Ordinal) || marker.StartsWith("hackathon_", StringComparison.Ordinal) ||
        marker.StartsWith("fanletter_", StringComparison.Ordinal) || marker.StartsWith("catkey_", StringComparison.Ordinal);

    private async Task CloseMonth()
    {
        await DrainDialogs();
        int next = _game.GameMonth + 1;
        GD.Print($"PLAYTEST MONTH_BEGIN {next}");
        Require(_game.AdvanceIndustryOneMonth(), $"player Next Month refused month {next}");
        Require(_game.GameMonth == next && _game.KernelLastStatement?.Month == next && double.IsFinite(_game.ResMgr.Money),
            $"world clock or financial close did not reach month {next}");
        GD.Print($"PLAYTEST MONTH_END {next} ledger={_game.KernelLastStatement.Month} cash={_game.ResMgr.Money:R}");
        await DrainDialogs();
    }

    private async Task DrainDialogs()
    {
        for (int pass = 0; pass < 20; pass++)
        {
            await Frame();
            await Frame();
            if (Find<Button>(_game, "CloseReleaseReview") is { } close && close.IsVisibleInTree()) { Press(close); continue; }
            if (Find<Control>(_game, "StudioEventDetail") is not { } detail || !detail.IsVisibleInTree() || detail.IsQueuedForDeletion()) return;
            var item = typeof(GameManager).GetField("_openStudioEvent", Instance).GetValue(_game);
            if (item == null) return;
            var options = Read<GameManager.StudioEventOption[]>(item, "Options");
            var buttons = Buttons(detail).ToArray();
            var chosen = options.Reverse().Select(option => buttons.FirstOrDefault(button => button.Text == option.Label)).FirstOrDefault(button => button != null)
                ?? buttons.FirstOrDefault(button => button.Name == "AcknowledgeReport");
            Require(chosen != null, "unsupported modal " + Read<string>(item, "Title"));
            GD.Print($"PLAYTEST DIALOG month={_game.GameMonth} title={Read<string>(item, "ShortTitle")} choice={chosen.Text}");
            Press(chosen);
        }
        throw new InvalidOperationException("modal queue did not drain");
    }
}
