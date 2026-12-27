#if DEBUG
using Godot;
using System;
using System.Linq;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Chapter = TutorialManager.Chapter;

public partial class DevelopmentEntryProbe
{
    private TutorialManager Tutorial => _game.GetNode<TutorialManager>("TutorialManager");
    private Control Spotlight => Find<Control>(_game, "TutorialSpotlight");
    private Label SpotlightHint => Find<Label>(_game, "SpotlightHint");

    private async Task ExerciseTutorial()
    {
        await OpenBusinessDrawer();
        var ledger = Find<Button>(_game, "DesktopCashbook");
        string ledgerHint = await Hint($"「{ledger.Text}」");
        Check(ledgerHint.Contains("余额"), "resources guide names the actual ledger button and the balance to check");
        await ClickInView(ledger);
        await Until(() => On(Find<Control>(_game, "Cashbook")), "resources opens the actual ledger");
        string balanceHint = await Hint("余额");
        Check(!balanceHint.Contains("查看收支明细"), "resources guide does not require a missing details action");
        Record($"resources action={ledger.Text} hint={ledgerHint.Replace((char)10, ' ')} opened hint={balanceHint.Replace((char)10, ' ')}");
        await Close(Panel(Find<Control>(_game, "Cashbook")));

        Tutorial.RestoreProgress((int)Chapter.Contract, false, false);
        _game.EnsureTutorialContractOffer();
        await OpenBusinessDrawer();
        var contractButton = Find<Button>(_game, "IndustryContractAction");
        await Until(() => On(Spotlight) && On(contractButton), "contract action is visible after resources");
        string contractRouteHint = SpotlightHint.Text;
        Check(contractRouteHint.Contains(contractButton.Text, StringComparison.Ordinal) || contractRouteHint.Contains("合同中心", StringComparison.Ordinal),
            $"contract lesson does not identify the visible action {contractButton.Text}: {contractRouteHint}");
        Record($"contract route action={contractButton.Text} guidance={contractRouteHint.Replace((char)10, ' ')}");
        await ClickInView(contractButton);
        await Until(() => On(Find<Control>(_game, "TutorialContractCard")), "tutorial contract is visible");
        string offerHint = await Hint("短单旁");
        var offer = Find<Control>(_game, "TutorialContractCard");
        var takeOffer = Visible<Button>(offer).Single(b => b.Text == Loc.Tr("dev.take_contract"));
        Check(takeOffer.Text == "接取" && offerHint.Contains($"「{takeOffer.Text}」"), "offer guidance matches the actual 接取 button");
        await ClickInView(takeOffer);
        var picker = Visible<DragPanel>(_game).Last(p => p.IsInGroup("TutorialContractWindow"));
        string teamHint = await Hint("空闲团队");
        Check(offerHint.Contains("下一页") && teamHint.Contains("定金") && offerHint != teamHint, "contract select and team confirmation have distinct instructions");
        var team = Visible<CheckBox>(picker).First(b => !b.Disabled);
        if (!team.ButtonPressed) await ClickInView(team);
        var signContract = Visible<Button>(picker).Single(b => b.Text == Loc.Tr("dev.take_contract"));
        Check(signContract.Text == "接取" && teamHint.Contains($"「{signContract.Text}」"), "team guidance matches the actual 接取 button");
        await ClickInView(signContract);
        await Until(() => Services.TeamManager.Teams.Any(t => t.CurrentContract.HasValue), "second take signs the contract");
        await Hint("交付前");
        Record($"tutorial contract card: {offerHint.Replace((char)10, ' ')}");
        Record($"tutorial contract team: {teamHint.Replace((char)10, ' ')}");
        _game.CloseAll();
        await Frames();
        var nextMonth = Find<Button>(_game, "NextMonth");
        string waitingHint = await Hint($"「{nextMonth.Text}」");
        var waiting = Find<Button>(_game, "ContinueSpotlight");
        Check(On(waiting) && waiting.Disabled && waiting.Text.Contains("等待交付"), "contract waiting indicator disables Next");
        for (Node parent = waiting.GetParent(); parent != null; parent = parent.GetParent())
            if (parent is ScrollContainer scroll) scroll.EnsureControlVisible(waiting);
        await Frames();
        int monthBefore = _game.GameMonth;
        SendClick(waiting);
        await Frames();
        Check(Tutorial.Current == Chapter.Contract && !Tutorial.FirstContractDelivered && _game.GameMonth == monthBefore &&
            Services.TeamManager.Teams.Any(t => t.CurrentContract.HasValue), "clicking the waiting indicator cannot skip delivery");
        Record($"contract waiting action={waiting.Text} next-month action={nextMonth.Text} hint={waitingHint.Replace((char)10, ' ')}");
        int remaining = Services.TeamManager.Teams.Single(t => t.CurrentContract.HasValue).OutsourceMonthsRemaining;
        for (int step = 0; step < Math.Max(1, remaining) && !Tutorial.FirstContractDelivered; step++)
        {
            int currentMonth = _game.GameMonth;
            await ClickInView(Find<Button>(_game, "NextMonth"));
            await Until(() => _game.GameMonth > currentMonth && (Tutorial.FirstContractDelivered ||
                On(Find<Button>(_game, "NextMonth")) && !Find<Button>(_game, "NextMonth").Disabled), "month advance settles through the real clock action", 90_000);
        }
        await Until(() => Tutorial.FirstContractDelivered && Tutorial.Active && Tutorial.Current == Chapter.Plan &&
            Services.TeamManager.Teams.All(t => !t.CurrentContract.HasValue), "real delivery advances to planning and frees the team", 90_000);
        Record($"real contract delivery advances M{monthBefore} to M{_game.GameMonth} and unlocks the development lesson");
        await ReloadPlanCheckpoint();
        await CheckReferencePages();

        await OpenBusinessDrawer();
        await CheckPlanLayout();
        var center = await OpenBusinessWorkbench();
        var wizard = await OpenWizard(center);
        var baseline = Defaults(wizard);
        SetName(wizard, CancelledName);
        await CheckWizardStep(wizard, 1);
        await Cancel(wizard, center);
        Check(Tutorial.Active && Tutorial.Current == Chapter.Plan && Dev.Projects.Count == 0, "cancel keeps the active planning lesson and portfolio");
        await Close(center);

        center = await OpenDevelopmentCenter(fromStart: true);
        wizard = await OpenWizard(center);
        Check(Defaults(wizard) == baseline && ReadName(wizard) != CancelledName, "开始 → 产品开发 → 开发中心 opens the same initial draft");
        await CheckWizardStep(wizard, 1);
        await Cancel(wizard, center);
        await Close(center);

        await CloseBusinessDrawer();
        var shelf = Find<ScrollContainer>(_game, "CompanyShelf");
        await ClickInView(Caption(shelf, "项目类型"));
        await Until(() => On(Find<Control>(_game, "DevelopmentCards")), "项目类型 opens its card menu");
        var types = Panel(Visible<Control>(_game).Single(n => n.Name == "DevelopmentCards"));
        Check(Visible<Label>(types).Any(l => l.Text.Contains("开发中心", StringComparison.Ordinal)), "项目类型 opens the legacy-titled menu");
        await ClickInView(Caption(types, "新项目"));
        wizard = await RequireWizard();
        Check(Defaults(wizard) == baseline, "项目类型 → 新项目 uses the same initial draft");
        await CheckWizardStep(wizard, 1);
        await ClickInView(Caption(wizard, Loc.Tr("newgame.ui.cancel")));
        await Until(() => Wizard == null && On(Find<Control>(_game, "DevelopmentCards")), "取消返回项目类型");
        await Close(Panel(Visible<Control>(_game).Single(n => n.Name == "DevelopmentCards")));

        await OpenStartApp("项目操作");
        await Until(() => Visible<DragPanel>(_game).Any(p => HasLabel(p, "项目") && Visible<Button>(p).Any(b => b.Text == "开发游戏")),
            "项目操作 shows the 项目 workbench and its 开发游戏 button");
        var projects = Visible<DragPanel>(_game).Single(p => HasLabel(p, "项目") && Visible<Button>(p).Any(b => b.Text == "开发游戏"));
        var projectsAction = Visible<Button>(projects).Single(b => b.Text == "开发游戏");
        await CheckPlanningActionHint(projectsAction, "项目");
        wizard = await OpenWizard(projects);
        Check(Defaults(wizard) == baseline, "项目操作 → 开发游戏 opens the same initial draft");
        await CheckWizardStep(wizard, 1);
        await Cancel(wizard, projects);
        await Close(projects);

        var tasks = await OpenStudioTasks();
        await ClickInView(Caption(tasks, "打开游戏立项"));
        await Until(() => DevelopmentWindow != null, "工作室待办 opens the development workbench");
        center = DevelopmentWindow;
        wizard = await OpenWizard(center);
        Check(Defaults(wizard) == baseline, "工作室待办 → 打开游戏立项 opens the same initial draft");
        await CheckWizardStep(wizard, 1);
        await ClickInView(Find<Button>(_game, "DeferSpotlight"));
        await Until(() => Tutorial.Suspended && !On(Spotlight), "稍后继续 suspends the tutorial");
        await Cancel(wizard, center);
        wizard = await OpenWizard(center);
        Check(Defaults(wizard) == baseline, "suspending teaching preserves the same initial draft");
        await Cancel(wizard, center);
        await Close(center);
        tasks = await OpenStudioTasks();
        await ClickInView(Caption(tasks, Loc.Tr("tut.resume")));
        await Until(() => Tutorial.Active && Tutorial.Current == Chapter.Plan && On(Spotlight), "继续阅读 restores the active planning lesson");
        Record("active tutorial launchers agree: 经营中心, 开始 → 产品开发, 项目类型, 项目操作, 工作室待办; cancel and resume verified");

        await OpenBusinessDrawer();
        center = await OpenBusinessWorkbench();
        wizard = await OpenWizard(center);
        Check(Defaults(wizard) == baseline && ReadName(wizard) != CancelledName, "reopened business wizard uses clean defaults");
        SetName(wizard, ProjectName);
        for (int page = 1; page < 4; page++)
        {
            var next = await CheckWizardStep(wizard, page);
            if (page == 2) await SaveScreenshot("business-tutorial-market.png");
            await ClickInView(next);
        }
        var sign = await CheckWizardStep(wizard, 4);
        var teamPicker = Visible<OptionButton>(wizard).Single(input => input.AccessibilityName == Loc.Tr("newgame.ui.team"));
        await ClickInView(teamPicker);
        await Until(() => teamPicker.GetPopup().Visible, "team selector opens while teaching is active");
        teamPicker.GetPopup().Hide();
        var budget = Visible<LineEdit>(wizard).Single(input => input.AccessibilityName == Loc.Tr("devpop.mkt_budget"));
        await ClickInView(budget);
        Check(budget.HasFocus(), "marketing budget remains reachable by mouse");
        string accepted = budget.Text;
        float cash = _game.ResMgr.Money;
        EditValue(budget, "-1");
        string validation = Loc.Tr("newgame.ui.badBudget");
        await Until(() => HasLabel(wizard, validation), "invalid marketing budget is shown in the real wizard");
        await Hint(validation);
        await ClickInView(sign);
        Check(Wizard == wizard && Field<int>(wizard, "page") == 4 && Dev.Projects.Count == 0 && _game.ResMgr.Money == cash,
            "invalid quote is rejected without a project or cash movement");
        EditValue(budget, accepted);
        await Until(() => Field<NewGameIssue>(wizard, "issue") == null, "restoring budget clears the real validation message");
        string selectedTeam = Field<NewGameDraft>(wizard, "draft").TeamId;
        await SaveScreenshot("business-tutorial-signing.png");
        await AdvanceSigning(wizard);
        await Until(() => Tutorial.Active && Tutorial.Current == Chapter.Develop && Dev.Projects.Count == 1,
            "the signed project advances the active tutorial to development");
        var project = Dev.Projects.Single();
        var crew = Services.TeamManager.Teams.Single(team => team.DesktopId == selectedTeam);
        Check(project.Name == ProjectName && project.WizardPlan?.TeamId == selectedTeam && crew.CurrentProject == project &&
            crew.Task == TeamTask.DevelopGame && project.StagePlan != null && project.Phase == DevPhase.ConceptPlanning,
            "one signed project occupies the selected team and starts concept planning");
        Check(Math.Abs((cash - _game.ResMgr.Money) - (project.DevelopmentCost + project.PlannedMarketingBudget)) <= 1,
            "signed upfront cost is charged exactly once");
        var workspace = RequireProjectWindow(project);
        project.StagePlan.PlannerId = 0;
        await Hint("指派");
        Record($"business route signed once, phase={project.Phase}, team={crew.Name}, charge={cash - _game.ResMgr.Money}, tutorial={Tutorial.Current}");
        _game.CloseAll();
        await Frames();
        project.StagePlan = null;
        project.Blueprint = null;
        project.SprintPlanningPending = false;
        project.Phase = DevPhase.Developing;
        _game.SetStudioClockPaused(true);
        await Hint("待办");
        project.Phase = DevPhase.ReadyToRelease;
        project.DevProgress = 1;
        Tutorial.RecheckCondition();
        await Until(() => Tutorial.Current == Chapter.Release, "tutorial enters release review");
        await OpenBusinessDrawer();
        await ClickBusinessAction();
        workspace = RequireProjectWindow(project);
        await Hint("返工");
        Check(!On(Find<Button>(workspace, "ProjectReleaseButton")), "release button is absent while playtest is pending");
        project.Playtest = new(PlaytestChoice.Keep, PlaytestFocus.Gameplay, 0, _game.GameMonth + 1);
        await Close(workspace);
        await OpenBusinessDrawer();
        await ClickBusinessAction();
        workspace = RequireProjectWindow(project);
        var release = ReleaseAction(workspace, project);
        Check(release.Disabled, "release is disabled while its date is held");
        await Hint("灰色发售按钮");
        project.Playtest = new(PlaytestChoice.Keep, PlaytestFocus.Gameplay, 0, _game.GameMonth);
        await Close(workspace);
        await OpenBusinessDrawer();
        await ClickBusinessAction();
        workspace = RequireProjectWindow(project);
        release = ReleaseAction(workspace, project);
        Check(!release.Disabled, "release action becomes available");
        string releaseHint = await Hint($"「{release.Text}」");
        Record("tutorial playtest, disabled release, and ready release show distinct guidance");
        Record($"tutorial release: {releaseHint.Replace((char)10, ' ')}");
        await ClickInView(release);
        await Until(() => project.IsReleased && Tutorial.Current == Chapter.Finance, "actual release enters finance lesson");
        var skip = Find<Button>(_game, "SkipReviewAnimation");
        if (On(skip)) await ClickInView(skip);
        var closeReview = Find<Button>(_game, "CloseReleaseReview");
        if (On(closeReview)) await ClickInView(closeReview);
        _game.CloseAll();
        await Frames();
        await OpenBusinessDrawer();
        await ClickInView(Find<Button>(_game, "DesktopCashbook"));
        await Until(() => On(Find<Control>(_game, "Cashbook")), "finance opens the real cashbook");
        await Hint("收入和支出");
        Record("release action and finance cashbook verified");
        Check(_planningHintMisses == 0, $"{_planningHintMisses} planning hints failed to identify the current action; see the logged screen text");
    }

    private Button ReleaseAction(DragPanel workspace, GameProject project)
    {
        var actions = Visible<Button>(workspace).ToArray();
        var button = actions.FirstOrDefault(b => b.Name == "ProjectReleaseButton");
        Check(button != null, $"release action required; phase={project.Phase} candidate={GameDevManager.IsReleaseCandidate(project)} block={Dev.ReleaseBlockReason(project)} actions={string.Join(" | ", actions.Select(b => b.Text))}");
        return button;
    }

    private async Task ReloadPlanCheckpoint()
    {
        string path = "user://development-entry-plan.json";
        var save = typeof(GameManager).GetMethod("SaveGame", PrivateFields, null, new[] { typeof(string) }, null);
        var load = typeof(GameManager).GetMethod("LoadGame", PrivateFields, null, new[] { typeof(string), typeof(bool) }, null);
        Check((bool)save.Invoke(_game, new object[] { path }), "write the normal local planning checkpoint");
        foreach (bool legacy in new[] { false, true })
        {
            string readPath = path;
            if (legacy)
            {
                using var document = SaveFileIO.Read(path);
                var oldSave = JsonNode.Parse(document.RootElement.GetRawText()).AsObject();
                Check(oldSave["tutorial"].AsObject().Remove("FirstContractDelivered"), "make an isolated legacy tutorial payload");
                oldSave["tutorial"].AsObject().Remove("Suspended");
                readPath = "user://development-entry-legacy-tutorial.json";
                SaveFileIO.WriteAtomic(readPath, oldSave.ToJsonString());
            }
            Tutorial.Suspend();
            Check((bool)load.Invoke(_game, new object[] { readPath, false }), "read checkpoint using the production save loader");
            await Until(() => Tutorial.Active && Tutorial.FirstContractDelivered && Tutorial.Current == Chapter.Plan && On(Spotlight),
                "checkpoint restores the active planning tutorial");
            await OpenBusinessDrawer();
            var center = await OpenBusinessWorkbench();
            var wizard = await OpenWizard(center);
            await CheckWizardStep(wizard, 1);
            await Cancel(wizard, center);
            await Close(center);
            Record($"loaded {(legacy ? "simulated legacy tutorial fields" : "current normal local save")} at active Plan and clicked into four-step wizard");
        }
    }

    private async Task<DragPanel> OpenBusinessWorkbench()
    {
        Check(BusinessAction.Text == "开发游戏", $"经营中心 shows 开发游戏, got {BusinessAction.Text}");
        await CheckPlanningActionHint(BusinessAction, "经营中心");
        await ClickBusinessAction();
        await Until(() => DevelopmentWindow != null, "经营中心 → 开发游戏 opens the shared workbench");
        Check(Wizard == null && HasLabel(DevelopmentWindow, "开发中心"), "business route shows the same development center first");
        var launch = Find<Button>(DevelopmentWindow, "DevelopmentNewProject");
        Check(On(launch) && launch.Text == "开发游戏", "actual workbench new-project button is 开发游戏");
        await CheckPlanningActionHint(launch, "开发中心");
        return DevelopmentWindow;
    }

    private int _planningHintMisses;

    private async Task CheckPlanningActionHint(Button action, string location)
    {
        await Until(() => On(Spotlight) && On(SpotlightHint), $"planning guide is visible at {location}");
        await Frames(8);
        string hint = SpotlightHint.Text;
        bool namesAction = On(action) && hint.Contains(action.Text, StringComparison.Ordinal);
        bool namesLocation = hint.Contains(location, StringComparison.Ordinal);
        bool routeResult = location == "经营中心"
            ? hint.Contains("打开「开发中心」", StringComparison.Ordinal)
            : location == "开发中心"
                ? hint.Contains("打开后进入第1/4步", StringComparison.Ordinal)
                : true;
        bool actionable = namesAction && (namesLocation || hint.Contains($"点「{action.Text}」", StringComparison.Ordinal)) && routeResult;
        Record($"planning location={location} action={action.Text} guidance={(actionable ? "matches" : "missing current action")} hint={hint.Replace((char)10, ' ')}");
        if (!actionable) _planningHintMisses++;
    }

    private async Task<DragPanel> OpenStudioTasks()
    {
        await OpenStartApp("工作室待办");
        await Until(() => On(Find<DragPanel>(_game, "StudioTaskGuide")), "工作室待办 opens the task guide");
        return Find<DragPanel>(_game, "StudioTaskGuide");
    }

    private static string[] WizardTitles() => new[] { Loc.Tr("newgame.ui.step1"), WizardChoiceText.Current.Market,
        WizardChoiceText.Current.Technology, Loc.Tr("newgame.ui.step3") };

    private async Task<Button> CheckWizardStep(NewGameWizard wizard, int page)
    {
        string[] titles = WizardTitles();
        string title = titles[page - 1];
        Check(Tutorial.Active && Tutorial.Current == Chapter.Plan && Field<int>(wizard, "page") == page, $"active first-game lesson uses wizard page {page}");
        var next = Find<Button>(wizard, "WizardPrimary");
        Check(On(next) && !string.IsNullOrEmpty(next.Text), "current wizard primary action is visible");
        string action = next.Text;
        string hint = await Hint($"{page}/4");
        var card = BoundsOf(Spotlight);
        foreach (string text in titles)
        {
            var heading = Visible<Label>(wizard).Single(l => l.Text.EndsWith("  " + text, StringComparison.Ordinal));
            Check(GetViewport().GetVisibleRect().Encloses(BoundsOf(heading)) && !card.Intersects(BoundsOf(heading)),
                $"step {page} heading {text} is fully visible outside teaching card {card}");
        }
        var mask = Visible<TutorialMask>(_game).Single();
        Vector2 nextPoint = BoundsOf(next).GetCenter();
        Check(hint.Contains(title) && hint.Contains(action) && mask.Allows(nextPoint) && !BoundsOf(Spotlight).HasPoint(nextPoint),
            $"teaching identifies step {page}, {action}, and leaves the action reachable");
        Record($"step {page}/4 {title} action={action} hint={hint.Replace((char)10, ' ')}");
        return next;
    }

    private async Task CheckReferencePages()
    {
        var tasks = await OpenStudioTasks();
        await ClickInView(Caption(tasks, "查看完整指南"));
        var topic = Caption(tasks, "▸  " + Loc.Tr("tut.plan.title"));
        await ClickInView(topic);
        string guide = Visible<Label>(topic.GetParent()).Select(l => l.Text).Single(text => text.Contains("1/4"));
        CheckFourStepText(guide, "full tutorial guide");
        Check(Enumerable.Range(1, 4).All(n => guide.Contains($"{n}/4")), "full guide numbers all four pages");
        await ClickInView(Caption(tasks, Loc.Tr("manual.link")));
        await Until(() => On(Find<LineEdit>(_game, "EncyclopediaSearch")), "player manual is visible");
        var search = Find<LineEdit>(_game, "EncyclopediaSearch");
        EditValue(search, Loc.Tr("manual.first_game.title"));
        var article = Find<RichTextLabel>(_game, "EncyclopediaArticle");
        await Until(() => article.Text.Contains(WizardTitles()[0]), "first-game manual article is selected");
        CheckFourStepText(article.Text, "first-game player manual");
        Record("full tutorial guide and first-game player manual both show the four steps and formal confirmation label");
        await Close(Panel(article));
        await Close(tasks);
    }

    private static void CheckFourStepText(string text, string source)
    {
        Check(WizardTitles().All(text.Contains) && text.Contains(Loc.Tr("newgame.ui.confirm")) &&
            !text.Contains("两页") && !text.Contains("普通四步") && !text.Contains("立项并分配团队"),
            $"{source} describes the formal four steps and current confirmation action");
    }

    private async Task SaveScreenshot(string file)
    {
        Check(DisplayServer.GetName() != "headless", "evidence requires a rendering window");
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string path = Path.Combine(OS.GetEnvironment("APPDATA"), file);
        Check(GetViewport().GetTexture().GetImage().SavePng(path) == Error.Ok, $"save {file}");
        Record($"screenshot={path}");
    }
    private async Task CheckPlanLayout()
    {
        Window window = GetTree().Root;
        var originalScale = window.ContentScaleMode;
        foreach (Vector2I size in new[] { new Vector2I(1920, 1080), new Vector2I(1280, 720), new Vector2I(750, 500) })
        {
            if (size.X < 768) window.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
            window.Size = size;
            await Frames(15);
            string route = await Hint("开发游戏");
            Check(!route.Contains("两页") && !route.Contains("普通四步"), "guide references the shared development route");
            var scroller = Find<ScrollContainer>(_game, "SpotlightScroll");
            Check(GetViewport().GetVisibleRect().Encloses(BoundsOf(Spotlight)), "guide is within the viewport");
            Check(!BoundsOf(Spotlight).HasPoint(BoundsOf(BusinessAction).GetCenter()), "guidance leaves the project action clickable");
            var scrollbar = scroller.GetVScrollBar();
            if (On(scrollbar))
            {
                scroller.ScrollVertical = (int)scrollbar.MaxValue;
                await Frames();
                Check(scroller.ScrollVertical > 0, "long instructions scroll to their end");
                scroller.ScrollVertical = 0;
                await Frames();
            }
            Record($"tutorial layout window={GetTree().Root.Size} guide={BoundsOf(Spotlight)} scroll={On(scrollbar)}");
        }
        window.ContentScaleMode = originalScale;
        window.Size = new(1728, 1080);
        await Frames(15);
    }

    private async Task<string> Hint(string fragment)
    {
        await Until(() => On(Spotlight) && SpotlightHint.Text.Contains(fragment, StringComparison.Ordinal), $"guide contains {fragment}");
        return SpotlightHint.Text;
    }

    private async Task ClickInView(Control control)
    {
        Check(On(control), $"visible control required: {control?.Name}");
        for (Node parent = control.GetParent(); parent != null; parent = parent.GetParent())
            if (parent is ScrollContainer scroll) scroll.EnsureControlVisible(control);
        await Frames();
        Click(control);
        await Frames();
    }

    private static void EditValue(LineEdit input, string value)
    {
        input.Text = value;
        input.EmitSignal(LineEdit.SignalName.TextChanged, value);
    }

    private static Rect2 BoundsOf(Control control)
    {
        var t = control.GetGlobalTransformWithCanvas();
        return new Rect2(t.Origin, t * control.Size - t.Origin).Abs();
    }
}
#endif
