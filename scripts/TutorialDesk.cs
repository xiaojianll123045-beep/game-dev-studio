using Godot;
using System;
using System.Linq;
using Chapter = TutorialManager.Chapter;

public partial class GameManager
{
    private TutorialResourceTile _inspirationTile;
    private TutorialResourceTile[] _resourceTiles;
    private Button _deskTaskGuide;
    private Button _deskMoreButton;
    private bool _browseTutorial;
    private static readonly string[] WindowGuideTopics = { "planning", "production", "release", "ledger", "teams", "recruit", "save_folder", "project_wizard", "research_portfolio", "campus_build", "diplomacy",
        "contracts", "research", "engine", "business", "software", "server", "companies", "competition", "social", "exchange", "listing", "lottery", "office", "records", "legacy", "career", "clock" };
    private static readonly string[] FollowupGuideTopics = { "contracts", "legacy", "research", "software" };

    internal void AddWindowGuide(VBoxContainer host, string topic)
    {
        RegisterPageTutorial(host, topic, TutorialText("window." + topic, "title"), TutorialText("window." + topic, "body"));
    }

    internal string TutorialChapterText(Chapter chapter, string part) => TutorialText(TutorialManager.KeyFor(chapter), part);

    private string TutorialRoute => Loc.UiText("当前页：点高亮的「开发游戏」按钮，打开开发中心。", "On this page: click the highlighted ‘Develop game’ button to open Development center.");

    internal string[] TutorialProjectSteps => new[]
    {
        TutorialRoute + "\n" + Loc.Tr("newgame.ui.step1") + " · " + TutorialPageNote(1),
        WizardChoiceText.Current.Market + " · " + TutorialPageNote(2),
        WizardChoiceText.Current.Technology + " · " + TutorialPageNote(3),
        Loc.Tr("newgame.ui.step3") + " · " + TutorialPageNote(4) + " → " + Loc.Tr("newgame.ui.confirm")
    };

    internal string TutorialProjectGuide => string.Join("\n", TutorialProjectSteps.Select((text, index) => $"{index + 1}/4  {text}")) +
        $"\n← {Loc.Tr("newgame.ui.back")}   /   {Loc.Tr("newgame.ui.next")} →\n{Loc.Tr("tut.plan.nudge")}\n{Loc.Tr("manual.first_game.note")}";

    internal static string TutorialPageNote(int page)
    {
        if (Loc.CurrentLangCode is not ("zh" or "en")) return page switch
        {
            1 => string.Join(" · ", Loc.Tr("newgame.ui.name"), Loc.Tr("newgame.ui.genre"), Loc.Tr("newgame.ui.theme"), Loc.Tr("newgame.ui.design")),
            2 => WizardChoiceText.Current.DeviceScope + " · " + WizardChoiceText.Current.LanguageFirst,
            3 => WizardChoiceText.Current.Edit + " · " + Loc.Tr("newgame.ui.engine") + " · " + WizardChoiceText.Current.Uncovered,
            _ => string.Join(" · ", Loc.Tr("newgame.ui.team"), Loc.Tr("development.scale.base_months"), Loc.Tr("development.scale.label"),
                Loc.Tr("devpop.mkt_budget"), Loc.Tr("newgame.ui.allocation"), Loc.Tr("newgame.ui.estimate"))
        };
        return page switch
        {
            1 => Loc.UiText("给游戏起个不重复的名字，选类型和题材。可展开设计详情调整方案。",
                "Choose a unique title, genre and theme. Expand design details to refine the concept."),
            2 => Loc.UiText("勾选目标系统，比较设备覆盖和预计受众。也可以先选编程语言。",
                "Select target systems and compare device coverage and audience. You can choose a language first."),
            3 => Loc.UiText("选择首选语言和引擎。用预备语言补齐覆盖，或编辑系统与架构。",
                "Choose a primary language and engine. Add reserve languages for gaps or edit systems and architectures."),
            _ => Loc.UiText("选空闲团队，调整工期、规模、营销预算和人员分配。签约前核对开工需付和可用资金。",
                "Choose an idle team. Set duration, scale, marketing and staffing. Compare upfront cost with available funds before signing.")
        };
    }

    private static string TutorialNextNote => string.Format(Loc.UiText(
        "引导卡的「{0}」只翻说明。接单、立项和发售都要亲自操作高亮窗口。",
        "{0} on this card only advances the guide. Take contracts, start projects and release games in the highlighted window."), Loc.Tr("tut.next"));

    private string TutorialArticle(string topic) => topic switch
    {
        "resources" => Loc.Tr("tut.resources.action") + "\n" + Loc.Tr("tut.desktop.balance") + "\n" + TutorialNextNote,
        "speed" => Loc.Tr(HasIndustryCampaign ? "tut.monthly.speed" : "tut.spotlight.speed") + "\n" + TutorialSpeedNote,
        "pause" => Loc.Tr(HasIndustryCampaign ? "tut.monthly.continue" : "tut.spotlight.space_resume") + "\n" +
            Loc.Tr(HasIndustryCampaign ? "tut.monthly.pause" : "tut.spotlight.pause"),
        "contract" => Loc.Tr("tut.contract.nudge") + "\n" + Loc.Tr("tut.contract.body") + "\n" +
            Loc.Tr(HasIndustryCampaign ? "tut.monthly.contract" : "tut.contract.wait"),
        "team" => TutorialPageNote(4) + "\n" + Loc.Tr("manual.first_game.note"),
        "develop" => Loc.Tr("manual.production.steps") + "\n\n" + Loc.Tr("tut.spotlight.sprint_message") +
            "\n" + Loc.Tr("tut.spotlight.sprint_detail") + "\n" + Loc.Tr("tut.spotlight.sprint_plan") +
            "\n" + Loc.Tr(HasIndustryCampaign ? "tut.monthly.clock" : "tut.spotlight.resume"),
        "release" => Loc.Tr("tut.release.body") + "\n" + TutorialReleaseBlock,
        "finance" => TutorialFinanceNote + "\n" + Loc.Tr("tut.finance.body"),
        _ => null
    };

    private static string TutorialSpeedNote => Loc.UiText("先选低倍速，方便看清待办。底栏显示所选倍速后，再练习暂停。",
        "Start slow so you can spot new tasks. Once the bar shows your speed, try pausing.");
    private static string TutorialAssignNote => string.Format(Loc.UiText("在有成员的空闲团队旁点「{0}」。对比预计工期，优先选能按时完成的团队。看到立项策划后，再检查谁负责方案。",
        "Choose {0} beside an idle team with members. Compare estimates to meet the deadline. When concept planning starts, check who is writing the plan."), Loc.Tr("dev.assign_dev"));
    private static string TutorialReleaseBlock => Loc.UiText("还没看到发售按钮？先处理试玩，继续制作。按钮变灰时，按旁边的提示解除限制。只有需要等待时才推进时间。",
        "No release button yet? Resolve playtest feedback and continue production. If the button is disabled, read the reason beside it. Advance time only if you need to wait.");
    private static string TutorialFinanceNote => Loc.UiText("对照账本里的收入和支出。销量不等于可用余额。先扣除工资和房租，再估算下一款游戏的预算。",
        "Compare cash received with expenses. Sales are not your available balance. Allow for wages and rent before budgeting the next game.");

    private string TutorialText(string topic, string part)
    {
        string key = $"tut.{topic}.{part}";
        if (topic == "plan" && part == "nudge") return TutorialRoute;
        if (part == "body" && topic is ("plan" or "window.planning" or "window.project_wizard"))
            return TutorialProjectGuide + (topic == "plan" && Loc.CurrentLangCode is ("zh" or "en") ? "\n" + TutorialNextNote : "");
        if (part == "body" && Loc.CurrentLangCode is ("zh" or "en") && TutorialArticle(topic) is { } article) return article;
        if (topic == "window.office" && part == "body" && InStarterGarage)
            return Loc.TrF("garage.guide.office", Loc.Tr(HasIndustryCampaign ? "industry.desktop.capacity" : "desk.nav_room"));
        if (!HasIndustryCampaign) return Loc.Tr(key);
        return (topic, part) switch {
            ("speed", "body" or "nudge") => Loc.Tr("tut.monthly.speed"),
            ("pause", "title") => Loc.Tr("tut.monthly.pause_title"),
            ("pause", "nudge") => Loc.Tr(Paused ? "tut.monthly.continue" : "tut.monthly.pause"),
            ("pause" or "window.clock", "body") => Loc.Tr("tut.monthly.clock"),
            ("develop", "body") => Loc.Tr("manual.production.steps") + "\n\n" + Loc.Tr("tut.spotlight.sprint_plan"),
            ("develop", "nudge") => Loc.Tr("manual.production.purpose"),
            ("contract", "body") => Loc.Tr("tut.contract.nudge") + "\n\n" + Loc.Tr("tut.monthly.contract"),
            ("window.recruit", "body") => Loc.Tr(key) + "\n\n" + TutorialText("window.office", "body"),
            ("window.office", "title") => Loc.Tr("industry.desktop.capacity"),
            ("window.office", "body") => Loc.TrF("tut.desktop.capacity", Loc.Tr("industry.desktop.capacity")),
            _ => Loc.Tr(key)
        };
    }

    private static string FollowupApp(string topic) => topic == "legacy" ? "talent" : topic;

    private bool TutorialAppAvailable(string app) => _deskApps != null && _deskApps.TryGetValue(app, out var entry) &&
        AppDisclosed(entry) && !AppTechLocked(app) && (app != "contracts" || ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem));

    private string NextWindowGuide() => GlobalSettings.WindowGuidesEnabled && _tutorialMgr.PageGuidesEnabled &&
        _devMgr.CompletedProjects.Any(IsTutorialGameRelease)
        ? FollowupGuideTopics.FirstOrDefault(topic => TutorialAppAvailable(FollowupApp(topic)) && !_tutorialMgr.SeenPages.Contains(topic)) : null;

    private void RenderFollowupGuide(VBoxContainer parent, string topic)
    {
        if (_tutorialMgr.Suspended) AddResumeTutorial(parent);
        if (topic == null) return;
        var card = WorkspaceUi.Card(parent, WorkspaceUi.Soft, rail: DeskTeal);
        WorkspaceUi.Heading(card, Loc.Tr("tut.window.next"), Loc.Tr($"tut.window.{topic}.title"));
        string hint = topic == "software" && !HasStudioPack("software") ? "tut.window.software.locked" : $"tut.window.{topic}.next";
        card.AddChild(WorkspaceUi.Text(Loc.Tr(hint), 14));
        var open = WorkspaceUi.ActionButton(Loc.Tr("tut.window.open"), () => {
            CloseManagementPanel(_studioTaskWindow);
            OpenFile("app:" + FollowupApp(topic));
        });
        open.Name = "OpenFollowupGuide";
        open.SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin;
        card.AddChild(open);
    }

    internal Chapter ReadTutorialBusinessChapter()
    {
        if (_devMgr.CompletedProjects.Any(IsTutorialGameRelease)) return Chapter.Finance;
        var project = FindTutorialProject();
        if (project == null)
        {
            if (!_tutorialMgr.FirstContractDelivered && ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem))
            {
                if (HasActiveTutorialContract) return Chapter.Contract;
                if (FirstTutorialOffer() == null && _teamMgr.Teams.Any(t => _teamMgr.CanTakeContract(t, SkillType.Program, 0)))
                    EnsureTutorialContractOffer();
                if (FirstTutorialOffer() != null) return Chapter.Contract;
            }

            // Keep a resumable checkpoint if no direction can be selected.
            if (AcquisitionBusinessBlockReason(EmpireKind.Games) != null || !Enum.GetValues<Platform>().Any(_devMgr.PlatformAvailable) ||
                EraGenres().Length == 0 || !Enum.GetValues<GameTheme>().Any(theme => GameInitialUnlocks.IsThemeUnlocked(theme, WorldTechnology)))
            {
                if (IndustryHeadless || _deskApps == null || !_deskApps.ContainsKey("tasks"))
                {
                    _tutorialMgr.Suspend();
                }
                else DeferTutorial();
            }
            return Chapter.Plan;
        }
        if (project.Phase == DevPhase.Planning) return Chapter.Team;
        if (GameDevManager.NeedsPlaytestReview(project) || GameDevManager.IsReleaseCandidate(project) ||
            project.Phase == DevPhase.Marketing) return Chapter.Release;
        return Chapter.Develop;
    }

    private bool TeachingFirstContract => _tutorialMgr.Active && _tutorialMgr.Current == Chapter.Contract;
    private bool WaitingForFirstDelivery => TeachingFirstContract && HasActiveTutorialContract;

    internal void CloseFirstContractWindows()
    {
        foreach (var panel in _openPanels.Where(p => p.IsInGroup("TutorialContractWindow")).ToArray())
            CloseManagementPanel(panel);
    }

    private bool HasActiveTutorialContract => _teamMgr.Teams.Any(team => team.CurrentContract.HasValue);

    private bool EligibleForContract(OutsourceTask offer) => !offer.Accepted &&
        _teamMgr.Teams.Any(t => _teamMgr.CanTakeContract(t, offer.RequiredSkill, offer.RequiredLevel));

    private OutsourceTask FirstTutorialOffer() => OutsourceTaskPool.FirstOrDefault(t => t.OpeningService != null && EligibleForContract(t)) ??
        OutsourceTaskPool.FirstOrDefault(t => t.GarageScrolling && EligibleForContract(t)) ??
        OutsourceTaskPool.LastOrDefault(t => !t.GarageScrolling && t.Duration == 1 && EligibleForContract(t));

    internal void EnsureTutorialContractOffer()
    {
        OfferOpeningWork();
        if (OpeningSnapshot?.ServicesOnly == true && !WorldTechnology.IsAvailable("device.Desktop")) return;
        if (HasActiveTutorialContract || FirstTutorialOffer() != null) return;
        var team = _teamMgr.Teams.FirstOrDefault(t => _teamMgr.CanTakeContract(t, SkillType.Program, 0));
        if (team == null) return;

        // Offer a small job in a skill the starting crew already has, even before the first monthly refresh.
        var skills = new[] { SkillType.Program, SkillType.Art, SkillType.Audio, SkillType.Network, SkillType.AI };
        var skill = skills.Where(s => s != SkillType.Network || EraOnline).MaxBy(team.GetTotalSkillLevel);
        OutsourceTaskPool.Add(new OutsourceTask {
            Name = Loc.Tr($"workui.contract.{skill}.0"), Description = Loc.Tr("outsource.func_dev"),
            RequiredSkill = skill, RequiredLevel = Math.Min(2, team.GetTotalSkillLevel(skill)),
            Duration = 1, Remaining = 1, Reward = 20000, Difficulty = .3f
        });
        TrimOutsourceOffers();
    }

    // Expansions and software launches do not replace the first in-house game in the walkthrough.
    private static bool IsTutorialGameRelease(GameProject project) => project.IsReleased && GameDevManager.UsesFullProduction(project);

    // Projects retain creation order across saves. A second game's changing phase must not redirect a lesson.
    private GameProject FindTutorialProject() => _devMgr.Projects.FirstOrDefault(project =>
        !project.IsReleased && GameDevManager.UsesFullProduction(project));

    private string TutorialCrewStatus(GameProject project)
    {
        var team = _teamMgr.Teams.FirstOrDefault(t => t.CurrentProject == project);
        if (team == null) return Loc.Tr("stage_plan.choose");
        string status = $"{Loc.Tr("newgame.ui.team")} · {team.Name}";
        if (project.StagePlan is not { } plan) return status;
        if (plan.PlannerId == 0) return status + "\n" + Loc.Tr("stage_plan.choose");
        string owner = plan.PlannerId < 0 ? Loc.Tr("stage_plan.contractor")
            : _empMgr.Employees.FirstOrDefault(employee => employee.Id == plan.PlannerId)?.DisplayName;
        return status + "\n" + owner + " · " + Loc.Tr("stage_plan.running");
    }

    private void RenderTutorialChapter(VBoxContainer rows)
    {
        var chapter = _tutorialMgr.Current;
        var key = TutorialManager.KeyFor(chapter);
        rows.AddChild(StudioInboxText(_tutorialMgr.ChapterHeading, 18, DeskTeal));
        var project = chapter is Chapter.Develop or Chapter.Release ? FindTutorialProject() : null;
        string nudge = project?.StagePlan != null ? TutorialCrewStatus(project)
            : WaitingForFirstDelivery ? Loc.Tr(HasIndustryCampaign ? "tut.monthly.contract" : "tut.contract.wait")
            : TutorialChapterText(chapter, "nudge");
        rows.AddChild(StudioInboxText(nudge, 15, DeskInk));
        if (project != null) rows.AddChild(StudioInboxText(GameTitles.DisplayName(project), 13, DeskSlate));

        if (chapter == Chapter.Team)
        {
            rows.AddChild(StudioInboxText(Loc.TrF("industry.desktop.seats", _empMgr.Employees.Count, _roomMgr.TotalCapacity), 14, DeskSlate));
            AddPayBadge(rows, Loc.Tr("recruit.pay_example"), false);
        }
        var actions = new HFlowContainer();
        actions.AddThemeConstantOverride("h_separation", 8);
        actions.AddThemeConstantOverride("v_separation", 6);
        rows.AddChild(actions);
        if (chapter == Chapter.Team && !_teamMgr.Teams.Any(_devMgr.CanTakeProject) && TutorialAppAvailable("teams"))
            AddGuideButton(actions, "TutorialTeams", "panel.team_manage", () => OpenTutorialFeature("teams"));
        if (!WaitingForFirstDelivery)
            AddGuideButton(actions, "TutorialPrimary", project != null ? "tut.open" : $"tut.{key}.action", () => PerformTutorialAction(chapter), primary: true);
        else if (Paused)
            AddGuideButton(actions, "TutorialPrimary", "desk.resume", () => SetStudioClockPaused(false), primary: true);
        AddGuideButton(actions, "TutorialReference", "tut.reference", () => SwitchTutorialView(true));
        AddGuideButton(actions, "DeferTutorial", "tut.defer", DeferTutorial);
        AddGuideButton(actions, "SkipTutorial", "tut.skip", _tutorialMgr.SkipAll);
    }

    private void PerformTutorialAction(Chapter chapter)
    {
        if (!_tutorialMgr.Active || _tutorialMgr.Current != chapter || !CanUseDeskWindows) return;
        if (Alive(_studioTaskWindow)) CloseManagementPanel(_studioTaskWindow);
        switch (chapter)
        {
            case Chapter.Resources:
                ShowFinancePanel();
                break;
            case Chapter.Speed:
            case Chapter.Pause:
                break; // Closing the guide returns to the highlighted desk control.
            case Chapter.Contract:
                ShowContractsPanel();
                break;
            case Chapter.Plan:
                OpenFile("app:dev");
                break;
            case Chapter.Finance:
                OpenFinancePanel("game", _devMgr.CompletedProjects.FirstOrDefault(IsTutorialGameRelease)?.Name);
                break;
            default:
                var project = FindTutorialProject();
                if (FindTutorialSprintMessage(project) is { } message) OpenStudioEventDetail(message);
                else if (project != null) OpenProjectWorkspace(project);
                else OpenFile("app:dev");
                break;
        }
    }

    private void DeferTutorial()
    {
        if (!_tutorialMgr.Active) return;
        _tutorialMgr.Suspend();
        // Preserve the player’s clock intent.
        if (IsInstanceValid(_studioTaskWindow)) CloseManagementPanel(_studioTaskWindow);
        ShowToast(Loc.Tr("tut.guide"), Loc.TrF("tut.resume_from", _deskApps["tasks"].DisplayName), DeskTeal);
    }

    private void OpenTutorialFeature(string app)
    {
        if (!CanUseDeskWindows || !TutorialAppAvailable(app)) return;
        // Free the clock and keep the checkpoint while the player works outside the guided sequence.
        if (_tutorialMgr.Active) DeferTutorial();
        OpenFile("app:" + app);
    }

    private void AddResumeTutorial(Container host) => AddGuideButton(host, "ResumeTutorial", "tut.resume", () => {
        if (IsInstanceValid(_studioTaskWindow)) CloseManagementPanel(_studioTaskWindow);
        StartSpotlight();
    }, primary: true);

    private void RenderTutorialReference(VBoxContainer rows)
    {
        var links = new HFlowContainer();
        rows.AddChild(links);
        AddGuideButton(links, "BackToTaskGuide", "tut.back", () => SwitchTutorialView(false));
        if (_tutorialMgr.Suspended) AddResumeTutorial(links);
        if (!_tutorialMgr.Active)
            AddGuideButton(links, "RestartTutorial", "tut.restart", () => {
                CloseManagementPanel(_studioTaskWindow);
                StartSpotlight(reset: true);
            });
        else
        {
            AddGuideButton(links, "DeferTutorial", "tut.defer", DeferTutorial);
            AddGuideButton(links, "SkipTutorial", "tut.skip", _tutorialMgr.SkipAll);
        }
        var tips = new CheckBox { Name = "EnableWindowGuides", Text = Loc.Tr("tut.window.enable"),
            Disabled = !GlobalSettings.WindowGuidesEnabled,
            ButtonPressed = GlobalSettings.WindowGuidesEnabled && _tutorialMgr.PageGuidesEnabled, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new(0, 34) };
        if (tips.Disabled) tips.TooltipText = Loc.Tr("set.page_guides_disabled_hint");
        Theme.StyleToggle(tips);
        tips.Toggled += enabled => { _tutorialMgr.PageGuidesEnabled = enabled; };
        rows.AddChild(tips);
        var topics = TutorialManager.Walkthrough.Select(TutorialManager.KeyFor).Append("staff").Append("skills").Append("trust").Append("more")
            .Concat(WindowGuideTopics.Select(topic => "window." + topic));
        foreach (string key in topics)
        {
            var card = new PanelContainer();
            card.AddThemeStyleboxOverride("panel", BusinessSurface(new Color("eeeae0"), 8, 8, 6));
            var details = new VBoxContainer();
            details.AddThemeConstantOverride("separation", 4);
            card.AddChild(details);
            string title = TutorialText(key, "title");
            var article = new VBoxContainer { Visible = false };
            article.AddChild(StudioInboxText(TutorialText(key, "body"), 14, DeskInk));
            string app = key switch {
                "window.teams" => "teams", "staff" or "window.recruit" => "staff",
                "window.office" when HasIndustryCampaign => "room", "window.contracts" => "contracts",
                "window.planning" => "dev", "window.production" or "window.release" => "work",
                "window.ledger" => "finance", "window.research" => "research", _ => null
            };
            if (app != null && TutorialAppAvailable(app))
                AddGuideButton(article, "GuideOpen_" + app, "tut.window.open", () => OpenTutorialFeature(app));
            var topic = new Button { Name = $"GuideTopic_{key}", Text = "▸  " + title,
                Alignment = HorizontalAlignment.Left, AutowrapMode = TextServer.AutowrapMode.WordSmart, ToggleMode = true };
            BusinessButtonColors(topic, new Color("e3eae0"), DeskInk);
            topic.Toggled += expanded => {
                topic.Text = (expanded ? "▾  " : "▸  ") + title;
                article.Visible = expanded;
            };
            details.AddChild(topic);
            details.AddChild(article);
            rows.AddChild(card);
        }
    }

    private void SwitchTutorialView(bool reference)
    {
        _browseTutorial = reference;
        RenderStudioTasks();
    }

    private static void AddGuideButton(Container parent, string name, string key, Action action, bool primary = false)
    {
        var button = Theme.CreateButton(Loc.Tr(key), action);
        button.Name = name;
        if (parent is VBoxContainer) button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        BusinessButtonColors(button, primary ? DeskTeal : new Color("e3eae0"), primary ? DeskPaper : DeskInk);
        parent.AddChild(button);
    }
}

internal partial class TutorialResourceTile : Panel
{
    internal string Explanation { get; set; }

    public override void _Ready()
    {
        MouseFilter = MouseFilterEnum.Stop;
        MouseDefaultCursorShape = CursorShape.Help;
        MouseEntered += () => Restyle(true);
        MouseExited += () => Restyle(false);
        Restyle(false);
    }

    private void Restyle(bool hovered)
    {
        var outline = new StyleBoxFlat { BgColor = hovered ? new Color("29464f") : Colors.Transparent };
        outline.SetCornerRadiusAll(5);
        AddThemeStyleboxOverride("panel", outline);
    }
}

internal partial class TaskGuideButton : Button
{
    public override Control _MakeCustomTooltip(string text) => WorkspaceUi.CreateHintTooltip(this, text);
}
