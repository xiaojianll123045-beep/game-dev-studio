using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using Chapter = TutorialManager.Chapter;

public partial class GameManager
{
    private Control _guidedScrollTarget;
    private bool _tutorialOfferPending, _tutorialOfferOpen;
    private CanvasLayer _tutorialLayer;
    private TutorialMask _tutorialMask;
    private PanelContainer _tutorialPrompt, _tutorialSpotlight, _resourceExplanation;
    private Label _spotlightTitle, _spotlightHint, _resourceExplanationText;
    private Button _spotlightContinue, _spotlightOpenSprint, _spotlightRepairComputer, _spotlightTeams;
    private Control _spotlightTarget;
    private bool _spotlightFallback;
    private VBoxContainer _spotlightRows;
    private string _spotlightMessage;

    private bool TutorialCapturesInput => false; // A guide never owns global input.
    private readonly bool _traceTutorial = OS.GetCmdlineUserArgs().Contains("--trace-tutorial");
    private (Chapter Chapter, string Target)? _tracedTutorialStep;

    private void EnsureTutorialLayer()
    {
        if (IsInstanceValid(_tutorialLayer)) return;
        _tutorialLayer = new CanvasLayer { Name = "TutorialLayer", Layer = 170 };
        AddChild(_tutorialLayer);
        _tutorialMask = new TutorialMask { Name = "TutorialMask", MouseFilter = Control.MouseFilterEnum.Ignore };
        _tutorialLayer.AddChild(_tutorialMask);
        _tutorialMask.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _tutorialMask.Hide();

        (_resourceExplanation, var explanationRows) = MakeTutorialCard("ResourceExplanation", childrenIgnoreMouse: true);
        _resourceExplanationText = StudioInboxText("", 15, DeskInk);
        explanationRows.AddChild(_resourceExplanationText);
        _resourceExplanation.Hide();
    }

    private (PanelContainer card, VBoxContainer rows) MakeTutorialCard(string name, bool childrenIgnoreMouse = false, bool scrollable = false)
    {
        var card = new PanelContainer { Name = name,
            MouseFilter = childrenIgnoreMouse ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop };
        var surface = UiTheme.Box("card", "Fieldnotes");
        surface.BgColor = WorkspaceUi.Paper;
        surface.BorderColor = WorkspaceUi.Accent;
        surface.BorderWidthTop = UiTheme.Metric("focus_width");
        card.AddThemeStyleboxOverride("panel", surface);
        _tutorialLayer.AddChild(card);
        var rows = WorkspaceUi.Stack(UiTheme.Metric("gap_card"));
        rows.MouseFilter = childrenIgnoreMouse ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Pass;
        if (scrollable)
        {
            var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
            card.AddChild(scroll);
            scroll.AddChild(rows);
        }
        else card.AddChild(rows);
        return (card, rows);
    }

    private void ShowTutorialOffer()
    {
        _tutorialOfferPending = false;
        _tutorialOfferOpen = true;

        if (IndustryHeadless) return;
        (_tutorialPrompt, var rows) = MakeTutorialCard("TutorialOffer");
        rows.AddChild(StudioInboxText(Loc.Tr("tut.offer.title"), 24, DeskInk));
        string introduction = ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem) ? "tut.offer.body" : "manual.first_game.purpose";
        rows.AddChild(StudioInboxText(Loc.Tr(introduction), 16, DeskInk));
        var pageTips = new CheckBox { Name = "OfferPageTutorials", Text = Loc.Tr("tut.window.enable"),
            Disabled = !GlobalSettings.WindowGuidesEnabled, ButtonPressed = GlobalSettings.WindowGuidesEnabled && _tutorialMgr.PageGuidesEnabled };
        pageTips.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        if (pageTips.Disabled) pageTips.TooltipText = Loc.Tr("set.page_guides_disabled_hint");
        Theme.StyleToggle(pageTips);
        pageTips.Toggled += enabled => _tutorialMgr.PageGuidesEnabled = enabled;
        rows.AddChild(pageTips);
        var buttons = new HFlowContainer();
        buttons.AddThemeConstantOverride("h_separation", 10);
        rows.AddChild(buttons);
        AddGuideButton(buttons, "StartTutorial", "tut.offer.start", () => AnswerTutorialOffer(true), primary: true);
        AddGuideButton(buttons, "DeclineTutorial", "tut.skip", () => AnswerTutorialOffer(false));
        // Do not steal keyboard focus from the desktop.
        _tutorialPrompt.Modulate = new Color(1, 1, 1, 0);
        CreateTween().TweenProperty(_tutorialPrompt, "modulate:a", 1f, 0.18);
    }

    private void AnswerTutorialOffer(bool start)
    {
        if (!_tutorialOfferOpen) return;
        _tutorialOfferOpen = false;

        if (IsInstanceValid(_tutorialPrompt)) { _tutorialPrompt.Hide(); _tutorialPrompt.QueueFree(); }
        _tutorialPrompt = null;
        SetIndustryRescueMode(start);
        if (start) StartSpotlight();
        else SkipSpotlight();
        if (!IndustryHeadless) UpdateTutorialPresentation();
    }

    private void SkipSpotlight()
    {
        _tutorialMgr.SkipAll();
        if (_traceTutorial) GD.Print($"TUTORIAL skipped active={_tutorialMgr.Active} step={_tutorialMgr.CurrentStepIndex}");
    }

    private void ResetTutorialOverlaysForLoad()
    {
        ClosePageTutorial();
        _tutorialOfferPending = _tutorialOfferOpen = false;
        _guidedScrollTarget = null;
        if (IsInstanceValid(_tutorialPrompt)) { _tutorialPrompt.Hide(); _tutorialPrompt.QueueFree(); }
        _tutorialPrompt = null;
        if (Alive(_tutorialMask)) _tutorialMask.Hide();
        if (Alive(_tutorialSpotlight)) _tutorialSpotlight.Hide();
        _spotlightTarget = null;
        _tracedTutorialStep = null;
    }

    private void StartSpotlight(bool reset = false)
    {
        _tracedTutorialStep = null;
        if (_files?.OfficeVisible == true) PresentOffice(false);
        if (reset) _tutorialMgr.ResetTutorial();
        else if (_tutorialMgr.Suspended) _tutorialMgr.Resume();
        else _tutorialMgr.StartTutorial();
        _guidedScrollTarget = null;
        if (TeachingFirstContract) EnsureTutorialContractOffer();
        if (HasIndustryCampaign) { RefreshGarageDesktop(); UpdateIndustryDesktopBoard(); }
        UpdateStudioClockBar();
        if (_traceTutorial) GD.Print($"TUTORIAL {(reset ? "restart" : "start")} active={_tutorialMgr.Active} chapter={_tutorialMgr.Current}");
    }

    private void EnsureSpotlightCard()
    {
        if (IsInstanceValid(_tutorialSpotlight)) return;
        (_tutorialSpotlight, _spotlightRows) = MakeTutorialCard("TutorialSpotlight", scrollable: true);
        _spotlightTitle = WorkspaceUi.Title("", WorkspaceUi.Accent, "section");
        _spotlightHint = WorkspaceUi.Text("", UiTheme.Size("action"));
        _spotlightRows.AddChild(_spotlightTitle);
        _spotlightRows.AddChild(_spotlightHint);
        var actions = WorkspaceUi.Actions();
        _spotlightRows.AddChild(actions);
        ConfigureSpotlightInput(actions);
         AddGuideButton(actions, "ContinueSpotlight", "tut.understood", () => {
             if (!_tutorialMgr.Active) return;
             // The contract chapter cannot be advanced while the accepted job is still active.
             // Delivery is the real progression event; keep the card actionable only as a status prompt.
             if (WaitingForFirstDelivery) return;
             var front = FrontTutorialPanel();
            if (_tutorialMgr.Current is (Chapter.Resources or Chapter.Finance) && IsTutorialLedger(front))
                _tutorialMgr.SeenPages.Add("ledger");
            if (_tutorialMgr.Current == Chapter.Resources && IsTutorialLedger(front)) CloseManagementPanel(front);
            _tutorialMgr.NextLesson();
        }, primary: true);
        _spotlightContinue = actions.GetChild<Button>(0);
        AddGuideButton(actions, "OpenSpotlightSprint", "inbox.sprint_open", () => {
            if (FindTutorialSprintMessage(FindTutorialProject()) is { } message) OpenStudioEventDetail(message);
        }, primary: true);
        _spotlightOpenSprint = actions.GetChild<Button>(1);
        _spotlightRepairComputer = Theme.CreateButton(Loc.Tr("computer.review_repair_cost"), () => {
            if (!_tutorialMgr.Active || !CanUseDeskWindows ||
                TutorialComputerRepair(FindTutorialProject()) is not { } seat) return;
            OpenComputerDesk(seat.Id, seat.Floor, ComputerAction.Repair, null);
        });
        _spotlightRepairComputer.Name = "OpenSpotlightComputerRepair";
        actions.AddChild(_spotlightRepairComputer);
        _spotlightTeams = Theme.CreateButton(Loc.Tr("panel.team_manage"), () => OpenTutorialFeature("teams"));
        _spotlightTeams.Name = "OpenSpotlightTeams";
        actions.AddChild(_spotlightTeams);
        AddGuideButton(actions, "SpotlightReference", "tut.spotlight.help", () => {
            if (!CanUseDeskWindows) return;
            ShowStudioTasks();
            SwitchTutorialView(true);
        });
        AddGuideButton(actions, "DeferSpotlight", "tut.defer", DeferTutorial);
        AddGuideButton(actions, "SkipSpotlight", "tut.skip", SkipSpotlight);
        foreach (var button in actions.GetChildren().OfType<Button>())
        {
            bool advances = button == _spotlightContinue || button == _spotlightOpenSprint || button == _spotlightRepairComputer;
            WorkspaceUi.ButtonStyle(button, primary: advances);
            button.Flat = !advances && button != _spotlightTeams;
        }
        // Keep the explanation above the dimmer and the instructional card.
        _tutorialLayer.MoveChild(_resourceExplanation, -1);
    }

    private void UpdateTutorialPresentation()
    {
        if (!WindowLayoutStability.Ready(this)) return;
        EnsureTutorialLayer();
        Rect2 screen = GetViewport().GetVisibleRect();
        if (_tutorialOfferPending && !IsUIPanelOpen && HasStudioClock) ShowTutorialOffer();
        if (_tutorialOfferOpen)
        {
            _tutorialMask.Hide();
            if (!Alive(_tutorialPrompt)) return;
            _tutorialPrompt.Visible = !IsUIPanelOpen && !ImportantEventWaiting && !PageGuideVisible && !Alive(spatialOverlay);
            if (!_tutorialPrompt.Visible) return;
            _tutorialSpotlight?.Hide();
            _resourceExplanation.Hide();
            float width = Mathf.Min(492, screen.Size.X - 32);
            _tutorialPrompt.CustomMinimumSize = new(width, 0);
            _tutorialPrompt.Size = new(width, 0);
            _tutorialPrompt.Position = (screen.GetCenter() - _tutorialPrompt.Size / 2).Round();
            return;
        }

        bool showGuide = _tutorialMgr.Active && !ImportantEventWaiting && !PageGuideVisible &&
            HasStudioClock && CanUseDeskWindows;
        if (showGuide) UpdateSpotlight(screen);
        else
        {
            _tutorialMask.Hide();
            _tutorialSpotlight?.Hide();
        }
        UpdateResourceExplanation(screen);
    }

    private Panel FrontTutorialPanel() => _openPanels.FirstOrDefault(panel => Alive(panel) && panel.IsVisibleInTree());

    private static bool IsTutorialLedger(Panel panel) => panel?.FindChild("Cashbook", true, false) != null;

    private string DetailedSpotlightHint(string hint, Control target, Panel panel, GameProject project,
        Button center, bool projectOpen)
    {
        string text = hint == "computer.broken" ? $"{Loc.Tr("computer.title")} · {Loc.Tr(hint)}" : Loc.Tr(hint);
        if (Loc.CurrentLangCode is not ("zh" or "en"))
            return center == null ? text : Loc.TrF("campus_build.browse_actions", center.Text) + "\n" + text;

        static string Click(string label) => string.Format(Loc.UiText("点「{0}」。", "Click {0}."), label);
        if (center != null) return Click(center.Text) + Loc.UiText("展开后，找下一处高亮。", " Then follow the next highlight.");
        string OpenCard() => target is Button button && !string.IsNullOrWhiteSpace(button.Text)
            ? Click(button.Text) : Loc.UiText("点高亮的项目卡片。", "Click the highlighted project card.");
        string TakeLabel()
        {
            string label = Loc.Tr("dev.take_contract");
            if (panel.FindChild("TutorialTakeContract", true, false) is Button take &&
                take.IsVisibleInTree() && !string.IsNullOrWhiteSpace(take.Text)) return take.Text;
            return panel.FindChildren("*", "Button", true, false).OfType<Button>()
                .FirstOrDefault(b => b.IsVisibleInTree() && b.Text == label)?.Text ?? label;
        }
        string More(string zh, string en) => text + "\n" + Loc.UiText(zh, en);
        return hint switch
        {
            "tut.resources.action" => (target is Button ledger && ledger.IsVisibleInTree() && !string.IsNullOrWhiteSpace(ledger.Text)
                ? Click(ledger.Text) : text) + Loc.UiText("查看当前显示的余额和收支记录。", " Check the balance and transactions shown."),
            "tut.desktop.balance" => Loc.UiText("核对账本上显示的余额和收支记录。", "Check the balance and transactions shown in the ledger."),
            "tut.monthly.speed" or "tut.spotlight.speed" => text + "\n" + TutorialSpeedNote,
            "tut.spotlight.space_resume" => text + "\n" + Loc.Tr("tut.spotlight.pause"),
            "tut.monthly.pause" or "tut.spotlight.pause" => Click(Loc.UiText("暂停按钮", "the Pause button")) + Loc.UiText("看到时钟停下即完成；若仍在推进，先等当前月结算结束，再点一次。然后查看下一项任务。", " When the clock stops, this step is complete; if it keeps moving, wait for the current month to finish and try again. Then check the next task."),
            "tut.contract.nudge" when panel == null => OpenCard() + Loc.UiText("先找工期短、团队技能达标的合同。", " Look for a short job your team qualifies for.") + "\n" + TutorialNextNote,
            "tut.contract.nudge" when panel.Name == "ContractsBoard" => string.Format(Loc.UiText(
                "在短单旁点「{0}」。先对照技能要求和工期。下一页还要选团队并确认。",
                "Click {0} on a short job. Check the skill and duration. Choose a team and confirm on the next screen."), TakeLabel()),
            "tut.contract.nudge" when panel.IsInGroup("TutorialContractWindow") => string.Format(Loc.UiText(
                "先选择技能达标的空闲团队，再点「{0}」。看到定金与团队出现在合同中就是签约完成；交付前引导卡的「等待交付」不可跳过合同章。",
                "First select an idle team with the required skills, then click {0}. Signing is complete when the deposit and team appear in the contract; before delivery, the guide’s ‘Waiting for delivery’ status cannot skip this chapter."), TakeLabel()),
            "tut.monthly.contract" or "tut.contract.wait" => More(HasIndustryCampaign ? "定金只是首款。交付前，接单团队不能同时开发游戏；点「进入下月」推进到交付。" : "定金只是首款。交付前，接单团队不能同时开发游戏；等待交付后再继续。", HasIndustryCampaign ? "The deposit is only the first payment. The team stays busy until delivery; click ‘Next month’ to advance to delivery." : "The deposit is only the first payment. The team stays busy until delivery; continue after delivery."),
            "tut.plan.nudge" => Loc.UiText("关闭合同窗口，回到桌面找高亮的项目按钮。", "Close the contract window and find the highlighted project button on the desktop."),
            "tut.spotlight.plan" when target == _boardProduction && target is Button action && !string.IsNullOrWhiteSpace(action.Text) =>
                string.Format(Loc.UiText("在「{0}」点「{1}」，打开「{2}」。", "In {0}, click {1} to open {2}."), DockTitle(3), action.Text, Loc.Tr("workui.dev.title")),
            "tut.spotlight.plan" => TutorialRoute,
            "tut.spotlight.team" when panel == null => OpenCard() + Loc.UiText("先点项目卡片打开项目，再选择一个有成员的空闲团队；看到团队名字出现在项目中即完成。没有合适团队时，先补人或等待交付，再回来选择。", " First click the project card to open it, then choose an idle team with members; the step is complete when the team name appears in the project. If none qualifies, add staff or wait for delivery, then return and choose one."),
            "tut.spotlight.assign" => Click(Loc.Tr("dev.assign_dev")) + Loc.UiText("看到团队和阶段策划出现在项目中即完成；若按钮灰色，团队忙碌或没有成员，请换队、补人或等待。完成后引导卡会提示下一步。", " When the team and planner appear in the project, this step is complete; if the button is disabled, the team is busy or empty—choose another, add staff, or wait. The guide then shows the next step."),
            "manual.first_game.note" when TutorialAppAvailable("teams") => string.Format(Loc.UiText(
                "点「{0}」暂存引导。给空队补人，或等忙碌的团队交付。再从「{1}」点「{2}」，回到项目分配团队。",
                "Click {0} to suspend the guide. Add members or wait for a busy team to finish. Choose {2} in {1} to return and assign the team."),
                Loc.Tr("panel.team_manage"), Loc.Tr("inbox.tasks"), Loc.Tr("tut.resume")),
            "manual.first_game.note" => Loc.UiText("先检查团队是否有成员。若都在忙，等现有工作结束，再从项目卡片回来分配。", "Check that teams have members. If all are busy, let them finish, then reopen the project card to assign one."),
            "tut.spotlight.plan_stage" when project?.Blueprint?.Prototype?.Phase == PrototypePhase.Review => OpenCard() + Loc.UiText("先处理原型评审。", " Resolve the prototype review first."),
            "tut.spotlight.plan_stage" => OpenCard() + Loc.UiText("打开项目后，选一名策划员工，再确认指派。", "In the project, select a planner and confirm the assignment."),
            "tut.spotlight.wait_concept" => More("先看方案进度。进入制作后再看开发进度。", "Watch plan progress first. Development progress follows once production starts."),
            "tut.spotlight.develop" => Click(Loc.UiText("开发", "Development")) + " → " + Click(Loc.UiText("查看项目进度", "View project progress")) + Loc.UiText("进度条前进即完成信号；若停滞，先点「分配开发」补齐团队，再点「进入下月」。提示卡会自动避开主要操作。", " → ‘View project progress’; a moving bar is the completion signal. If stalled, click ‘Assign development’ to fill the team, then click ‘Next month’. The hint card automatically avoids the main controls."),
            "tut.spotlight.sprint_shortcut" => Click(Loc.Tr("inbox.sprint_open")) + Loc.UiText("从引导卡直接打开待处理的冲刺消息。", " Open the pending sprint message from this guide."),
            "tut.spotlight.sprint_plan" => More("优先补项目短板。点数不够就取消次要任务。确认后再看项目进度。", "Prioritize weak areas. Drop lower priorities if short on points. Check progress after confirming."),
            "tut.spotlight.open_release" when panel == null => Click(Loc.UiText("开发", "Development")) + " → " + Click(Loc.UiText("查看项目进度", "View project progress")) + Loc.UiText("再点「发售」查看条件；看到「发售」按钮或灰色原因即完成检查。若没有项目，按「" + TutorialRoute + "」进入四步向导完成立项并签约。", " Then click ‘Release’ to check conditions; the check is complete when the ‘Release’ button or its disabled reason is visible. If no project exists, follow the visible route ‘" + TutorialRoute + "’ into the four-step wizard and sign the project."),
            "tut.spotlight.playtest" => More("比较返工、调整和保留现状的费用与进度变化。选定后看处理结果。若进度回退，继续开发。", "Compare cost and progress for each option. Check the result after choosing. Resume development if progress fell."),
            "tut.spotlight.release" when panel.FindChild("ProjectReleaseButton", true, false) is Button release && release.IsVisibleInTree() =>
                Click(release.Text) + Loc.UiText("路径为「开发 → 查看项目进度 → 发售」；看到项目状态变为已发售即完成。若「发售」灰色，按旁边原因处理试玩或等待限制解除，再重新点「发售」；成功后教程卡会自动进入下一章。提示卡会自动避开主要操作。", " The path is ‘Development → View project progress → Release’; the step is complete when the project status changes to Released. If ‘Release’ is disabled, follow the reason beside it to resolve playtest or wait, then click ‘Release’ again; after success the guide advances automatically. The hint card automatically avoids the main controls.") +
                (panel.FindChild("U01QA", true, false) is Button { Disabled: false } qa && qa.IsVisibleInTree()
                    ? "\n" + string.Format(Loc.UiText("想先查问题，可在发售前点「{0}」看报告。", "To check issues first, click {0} before release."), qa.Text) : ""),
            "tut.spotlight.resume" or "tut.monthly.resume" or "tut.spotlight.wait_release" when projectOpen && _tutorialMgr.Current == Chapter.Release =>
                GameDevManager.IsReleaseCandidate(project)
                    ? Loc.UiText("查看灰色发售按钮旁的原因。先处理限制。若提示等待，再推进时间。", "Read the reason beside the disabled release button. Clear the restriction or advance time if asked to wait.")
                    : Loc.UiText("继续制作。进入发售候选阶段并处理试玩后，才会出现发售按钮。", "Continue production. The release button appears once the game is a release candidate and playtest feedback is resolved.") + "\n" + text,
            "tut.spotlight.resume" or "tut.monthly.resume" => More("观察方案或开发进度。若仍不动，先检查项目里的待办。", "Watch planning or development progress. If stalled, check the project for pending tasks."),
            "tut.spotlight.finance" when panel == null => OpenCard() + "\n" + TutorialFinanceNote,
            "tut.spotlight.cashbook" => TutorialFinanceNote + "\n" + text,
            _ => text
        };
    }

    private void UpdateSpotlight(Rect2 screen)
    {
        EnsureSpotlightCard();
        var chapter = _tutorialMgr.Current;
        string key = TutorialManager.KeyFor(chapter);
        var panel = FrontTutorialPanel();
        bool readingLedger = chapter is (Chapter.Resources or Chapter.Finance) && IsTutorialLedger(panel);
        var tutorialProject = chapter is Chapter.Team or Chapter.Develop or Chapter.Release ? FindTutorialProject() : null;
        Control primary = panel;
        var wizard = chapter == Chapter.Plan ? panel?.GetChildren().OfType<NewGameWizard>().FirstOrDefault(view => view.IsVisibleInTree()) : null;
        _spotlightTitle.Visible = wizard == null;
        string planMessage = null;
        Rect2 sprintRow = default;
        Rect2 contractFocus = default;
        bool showSprintShortcut = false;
        var sprint = FindTutorialSprintMessage(tutorialProject);
        bool projectWindowOpen = panel != null && _openDevPopup?.OwnsPanel(panel) == true;
        bool repairWindowOpen = panel?.Name == "OfficeComputers";
        var repairTotal = repairWindowOpen ? panel.FindChild("OfficeComputerRepairTotal", true, false) as Label : null;
        bool computerRepair = chapter is Chapter.Develop or Chapter.Release &&
            (panel == null || projectWindowOpen || repairWindowOpen) && TutorialComputerRepair(tutorialProject) != null;
        bool waitingForContract = WaitingForFirstDelivery;
        bool needsTeam = chapter == Chapter.Team && projectWindowOpen && !_teamMgr.Teams.Any(_devMgr.CanTakeProject);
        var planningEntry = panel != null && panel == _devCenterWindow ? TutorialVisibleButton(panel, "OpenPlanningProject", screen) : null;
        bool planningFocus = false;
        Rect2 planningKeepClear = default;
        bool stagePlanning = false;
        string hint = chapter == Chapter.Contract ? (waitingForContract ? "tut.contract.wait" : "tut.contract.nudge") : $"tut.spotlight.{key}";
        var review = chapter == Chapter.Finance ? _uiLayer.GetNodeOrNull<Control>("ReleaseReviewOverlay/ReleaseReview") : null;
        if (IsInstanceValid(review) && review.IsVisibleInTree() && !review.GetParent().IsQueuedForDeletion())
        {
            primary = review;
            readingLedger = false;
            hint = "tut.spotlight.report";
        }
        else if (panel?.IsInGroup(SprintPlanningGroup) == true)
        {
            hint = "tut.spotlight.sprint_plan";
        }
        else if (sprint != null && panel != null && panel == _studioEventDetail && sprint == _openStudioEvent)
        {
            hint = "tut.spotlight.sprint_detail";
        }
        else if (sprint != null && (panel == null || projectWindowOpen))
        {
            if (TryGetVisibleSprintRow(sprint, screen, out var rowButton, out sprintRow))
            {
                primary = rowButton;
                hint = "tut.spotlight.sprint_message";
            }
            else
            {
                primary = panel ?? (Control)_boardProduction;
                hint = "tut.spotlight.sprint_shortcut";
                showSprintShortcut = true;
            }
        }
        else if (computerRepair)
        {
            primary = panel ?? (Control)_boardProduction;
            hint = repairTotal != null ? "computer.review_repair_hint" : "computer.broken";
        }
        else if (panel != null)
        {
            if (chapter == Chapter.Contract && !waitingForContract && panel.Name == "ContractsBoard" &&
                panel.FindChild("TutorialContractCard", true, false) is Control offer &&
                panel.FindChild("ContractOffersScroll", true, false) is ScrollContainer scroll)
                contractFocus = ViewportBounds(offer, screen, 0).Intersection(ViewportBounds(scroll, screen, 0));
            else if (panel == _studioTaskWindow) hint = "tut.spotlight.reference";
            else if (wizard != null)
            {
                primary = wizard.TutorialField;
                if (!ViewportBounds(primary, screen).HasArea()) primary = wizard.TutorialNext;
                planMessage = wizard.TutorialMessage;
            }
            else if (chapter == Chapter.Plan && panel.FindChild("DevelopmentNewProject", true, false) is Button start && start.IsVisibleInTree())
            {
                primary = start;
                var caption = panel.GetNodeOrNull<Label>("WindowTitle");
                string prefix = caption?.IsVisibleInTree() == true && !string.IsNullOrWhiteSpace(caption.Text) ? caption.Text + " → " : "";
                planMessage = prefix + (Loc.CurrentLangCode is "zh" or "en"
                    ? string.Format(Loc.UiText("点「{0}」，打开后进入第1/4步。", "Click {0} to open step 1/4."), start.Text)
                    : $"{start.Text} → 1/4  {Loc.Tr("newgame.ui.step1")}");
            }
            else if (chapter == Chapter.Plan && panel.Name == "ContractsBoard") hint = "tut.plan.nudge";
            else if (chapter == Chapter.Finance && readingLedger) hint = "tut.spotlight.cashbook";
            else if (projectWindowOpen)
            {
                hint = chapter switch
                {
                    Chapter.Team when needsTeam => "manual.first_game.note",
                    Chapter.Team => "tut.spotlight.assign",
                    Chapter.Release when GameDevManager.NeedsPlaytestReview(tutorialProject) => "tut.spotlight.playtest",
                    Chapter.Release when tutorialProject != null && _devMgr.CanReleaseNow(tutorialProject) => "tut.spotlight.release",
                    Chapter.Release => Paused ? "tut.spotlight.resume" : "tut.spotlight.wait_release",
                    Chapter.Finance => HasIndustryCampaign ? "tut.monthly.open_cashbook" : "tut.spotlight.report",
                    Chapter.Develop when Paused => "tut.spotlight.resume",
                    _ => hint
                };
            }
        }
        else
        {
            primary = chapter switch
            {
                Chapter.Contract when waitingForContract => HasIndustryCampaign ? _nextMonthBtn : _pauseBtn,
                Chapter.Contract => _boardContracts,
                Chapter.Resources => _boardLedger,
                Chapter.Speed => _speedOpt,
                Chapter.Pause => _pauseBtn,
                Chapter.Develop when Paused => _pauseBtn,
                Chapter.Finance => _boardLedger,
                _ => _boardProduction
            };
            hint = chapter switch
            {
                Chapter.Develop when Paused => "tut.spotlight.resume",
                Chapter.Release => "tut.spotlight.open_release",
                Chapter.Pause when Paused => "tut.spotlight.space_resume",
                _ => hint
            };
        }

        if (!computerRepair && tutorialProject?.Blueprint?.Prototype?.Phase == PrototypePhase.Review && sprint == null &&
            (panel == null || projectWindowOpen || planningEntry != null))
        {
            primary = (Control)planningEntry ?? panel ?? (Control)_boardProduction;
            if (PendingGarageDate(tutorialProject))
            {
                var dateInbox = TutorialVisibleButton(panel, "PrototypeDateInbox", screen);
                if (dateInbox != null) primary = dateInbox;
                else if (_inboxButton is { Disabled: false } && TutorialControlFits(_inboxButton, screen)) primary = _inboxButton;
                if (dateInbox != null) planningKeepClear = ViewportBounds(panel.FindChild("PrototypeActions", true, false) as Control, screen);
                planMessage = Loc.UiText("打开收件箱，处理年份位数的消息，再回项目决定是否量产。",
                    "Open the inbox and resolve the year-format message, then return to the project to decide on production.");
                planningFocus = true;
            }
            else if (projectWindowOpen)
            {
                var reviewActions = panel.FindChild("PrototypeActions", true, false) as Control;
                primary = (Control)(TutorialVisibleButton(panel, "PrototypeCommit", screen) ??
                    TutorialVisibleButton(panel, "PrototypeReduce", screen) ??
                    TutorialVisibleButton(panel, "PrototypeRedesign", screen)) ?? panel;
                planningKeepClear = ViewportBounds(reviewActions, screen);
                planningFocus = true;
                hint = "tut.desktop.prototype_choice";
            }
            else hint = "tut.spotlight.plan_stage";
        }
        else if (!computerRepair && chapter is Chapter.Develop or Chapter.Release && !GameDevManager.NeedsPlaytestReview(tutorialProject) && tutorialProject?.StagePlan is { PlannerId: 0 } && sprint == null &&
            (panel == null || projectWindowOpen || planningEntry != null))
        {
            primary = (Control)planningEntry ?? panel ?? (Control)_boardProduction;
            hint = "tut.spotlight.plan_stage";
            stagePlanning = true;
            if (projectWindowOpen)
            {
                (primary, planMessage) = TutorialPlannerAction(panel, tutorialProject, screen);
                planningFocus = true;
            }
            else planningFocus = planningEntry != null;
        }
        else if (!computerRepair && sprint == null && (chapter is Chapter.Develop or Chapter.Release) &&
            !GameDevManager.NeedsPlaytestReview(tutorialProject) && tutorialProject?.StagePlan is { PlannerId: not 0 } activePlan &&
            (panel == null || projectWindowOpen))
        {
            primary = panel ?? (Control)_boardProduction;
            if (activePlan.WorkDone >= GameDevManager.PlanningWork(tutorialProject))
                planMessage = Loc.Tr("stage_plan.wait_build");
            else if (Paused)
            {
                var advance = HasIndustryCampaign ? _nextMonthBtn : _pauseBtn;
                if (advance != null && !advance.Disabled && TutorialControlFits(advance, screen)) primary = advance;
                hint = HasIndustryCampaign ? "tut.monthly.resume" : "tut.spotlight.resume";
                planMessage = Loc.Tr(hint) + "\n" + Loc.UiText("推进后查看方案进度。", "Check plan progress after advancing time.");
            }
            else
                planMessage = activePlan.Target == PlanTarget.Concept ? Loc.Tr("tut.spotlight.wait_concept") : Loc.Tr("stage_plan.running");
            stagePlanning = true;
            planningFocus = true;
        }
        else if (!computerRepair && !needsTeam && chapter == Chapter.Team && projectWindowOpen &&
            TutorialVisibleButton(panel, "AssignProjectTeam", screen) is { } assignTeam)
        {
            primary = assignTeam;
            planningFocus = true;
        }
        Button businessCenter = null;
        if (Alive(primary) && Alive(_industryBoard) && _industryBoard.IsAncestorOf(primary))
        {
            if (!_industryBoard.IsVisibleInTree())
            {
                _guidedScrollTarget = null;
                businessCenter = _desktopBar?.GetNodeOrNull<Button>("CompanyRail/CompanyGroup3");
                primary = businessCenter;
            }
            else
            {
                if (_guidedScrollTarget != primary)
                {
                    _guidedScrollTarget = primary;
                    _industryBoard.EnsureControlVisible(primary);
                }
            }
        }
        var primaryRect = sprintRow.HasArea() ? sprintRow : ViewportBounds(primary, screen);
        // This button only advances the tutorial chapter. Project controls own both assignment and time.
        _spotlightContinue.Visible = wizard == null && !stagePlanning;
        _spotlightProtectsStage = stagePlanning;
        Rect2 stageBar = default;
        if (stagePlanning && projectWindowOpen)
            stageBar = ViewportBounds(panel.FindChild("StagePlanActions", true, false) as Control, screen);
        _spotlightFallback = !primaryRect.HasArea();
        if (_spotlightFallback)
        {
            _tutorialMask.Hide();
            if (_spotlightTarget != null) ResetSpotlightPosition();
            _spotlightTarget = null;
            _spotlightTitle.Text = _tutorialMgr.ChapterHeading;
            bool returnToDesk = Alive(spatialOverlay) || _files?.OfficeVisible == true;
            _spotlightHint.Text = returnToDesk ? Loc.Tr("campus.desktop") : TutorialChapterText(chapter, "nudge");
            _spotlightOpenSprint.Visible = _spotlightRepairComputer.Visible = _spotlightTeams.Visible = false;
         _spotlightContinue.Text = waitingForContract
             ? Loc.UiText("等待交付", "Waiting for delivery")
             : Loc.Tr(chapter == Chapter.Finance ? "tut.finish" : "tut.next");
         _spotlightContinue.Disabled = waitingForContract;
            if (wizard != null) PlaceWizardGuide(screen, panel);
            else
            {
                _tutorialSpotlight.Show();
                PlaceSpotlightCard(screen, new Rect2(screen.GetCenter(), Vector2.Zero), default, default, stageBar, default,
                    protectFocus: stagePlanning);
            }
            return;
        }
        var clockRect = !HasIndustryCampaign || chapter is Chapter.Plan or Chapter.Team or Chapter.Develop or Chapter.Release || waitingForContract
            ? ViewportBounds(_speedOpt, screen).Merge(ViewportBounds(_pauseBtn, screen)) : default;
        var nextMonthRect = HasIndustryCampaign ? ViewportBounds(_nextMonthBtn, screen) : default;
        if (nextMonthRect.HasArea()) clockRect = clockRect.HasArea() ? clockRect.Merge(nextMonthRect) : nextMonthRect;
        var messagesRect = chapter == Chapter.Develop && sprint == null && !Paused && panel == null && _studioEvents.Count > 0
            ? ViewportBounds(_inboxButton, screen) : default;
        // Let players acknowledge the deposit and delivery receipts before they start their own project.
        if (chapter is Chapter.Contract or Chapter.Plan)
            messagesRect = ViewportBounds(_noticePanel, screen);
        _tutorialMask.MouseFilter = Control.MouseFilterEnum.Ignore;
        if (wizard != null)
            _tutorialMask.SetHighlights(primaryRect, ViewportBounds(wizard.TutorialBack, screen), ViewportBounds(wizard.TutorialNext, screen));
        else _tutorialMask.SetHighlights(primaryRect, clockRect, messagesRect, contractFocus);
        _tutorialMask.Show();
        _spotlightTitle.Text = waitingForContract
            ? Loc.TrF("tut.chapter", Array.IndexOf(TutorialManager.Walkthrough, chapter) + 1, TutorialManager.Walkthrough.Length, Loc.Tr("interface.contract.accepted"))
            : _tutorialMgr.ChapterHeading;
        if (HasIndustryCampaign) hint = hint switch
        {
            "tut.spotlight.speed" => "tut.monthly.speed",
            "tut.spotlight.space_resume" => "tut.monthly.continue",
            "tut.spotlight.pause" => "tut.monthly.pause",
            "tut.spotlight.resume" => "tut.monthly.resume",
            "tut.contract.wait" => "tut.monthly.contract",
            _ => hint
        };

        if (chapter == Chapter.Resources && (panel == null || readingLedger)) hint = readingLedger ? "tut.desktop.balance" : "tut.resources.action";
        string message = planMessage ?? DetailedSpotlightHint(hint, primary, panel, tutorialProject, businessCenter, projectWindowOpen);
        if (projectWindowOpen && tutorialProject?.StagePlan != null && !computerRepair && sprint == null && !planningFocus)
            message = TutorialCrewStatus(tutorialProject) + "\n" + message;
        if (_spotlightHint.Text != message)
        {
            _spotlightHint.Text = message;
            _spotlightScroll.ScrollVertical = 0;
        }
            _spotlightContinue.Text = waitingForContract
                ? Loc.UiText("等待交付", "Waiting for delivery")
                : Loc.Tr(chapter == Chapter.Finance ? "tut.finish" : "tut.next");
            _spotlightContinue.Disabled = waitingForContract;
        _spotlightOpenSprint.Visible = showSprintShortcut;
        _spotlightRepairComputer.Visible = computerRepair && !repairWindowOpen && sprint == null;
        _spotlightTeams.Visible = needsTeam && TutorialAppAvailable("teams");
        if (wizard == null) _tutorialSpotlight.Show();
        if (_traceTutorial && _tracedTutorialStep != (chapter, primary.Name.ToString()))
        {
            _tracedTutorialStep = (chapter, primary.Name.ToString());
            GD.Print($"TUTORIAL visible step={Array.IndexOf(TutorialManager.Walkthrough, chapter) + 1} chapter={chapter} target={primary.Name} rect={primaryRect}");
        }
        // Leave room for the engine-positioned popup above the bottom taskbar.
        var speedMenuSpace = HasIndustryCampaign && chapter == Chapter.Speed && panel == null ?
            new Rect2(primaryRect.Position.X, screen.Position.Y, Math.Max(primaryRect.Size.X, screen.Size.X / 4),
                screen.Size.Y).Intersection(screen) : default;
        var close = panel?.FindChild("WindowClose", true, false) as Button;
        var keepClear = contractFocus.HasArea() ? contractFocus : ViewportBounds(repairTotal?.GetParentControl() ?? close, screen);
        if (planningFocus)
        {
            keepClear = stageBar.HasArea() ? stageBar :
                planningKeepClear.HasArea() ? planningKeepClear : primaryRect;
        }
        if (readingLedger)
        {
            var summary = ViewportBounds(panel.FindChild("CashbookSummary", true, false) as Control, screen);
            var first = ViewportBounds(panel.FindChild("CashbookFirstPosting", true, false) as Control, screen);
            if (summary.HasArea()) keepClear = first.HasArea() ? summary.Merge(first) : summary;
        }
        if (primary != _spotlightTarget || hint != _spotlightMessage) ResetSpotlightPosition();
        if (wizard != null) PlaceWizardGuide(screen, panel);
        else
        {
            var stageTarget = stagePlanning && primary != panel ? primaryRect : default;
            bool protectStage = stagePlanning && (stageBar.HasArea() || stageTarget.HasArea());
            PlaceSpotlightCard(screen, primaryRect, clockRect, messagesRect, keepClear, speedMenuSpace, protectStage, stageTarget);
            // The project itself gives the action hint when there is no safe room for the floating card.
            if (!protectStage && planningFocus && (planningKeepClear.HasArea() || primary != panel) &&
                new Rect2(_tutorialSpotlight.Position, _tutorialSpotlight.Size).Intersects(keepClear))
                _tutorialSpotlight.Hide();
        }
        if (primary != _spotlightTarget || hint != _spotlightMessage)
        {
            _spotlightTarget = primary;
            _spotlightMessage = hint;
            _tutorialMask.Pulse();
        }
    }

    private static bool TutorialControlFits(Control control, Rect2 screen)
    {
        if (!IsInstanceValid(control) || !control.IsVisibleInTree() || control.Size.X <= 0 || control.Size.Y <= 0) return false;
        var transform = control.GetGlobalTransformWithCanvas();
        var bounds = new Rect2(transform * Vector2.Zero, transform.BasisXform(control.Size)).Abs();
        return ViewportBounds(control, screen, 0).Encloses(bounds);
    }

    private static Button TutorialVisibleButton(Panel panel, string name, Rect2 screen) =>
        panel?.FindChild(name, true, false) is Button { Disabled: false } button && TutorialControlFits(button, screen) ? button : null;

    private (Control Target, string Message) TutorialPlannerAction(Panel panel, GameProject project, Rect2 screen)
    {
        var selector = panel.FindChild("StagePlanner", true, false) as OptionButton;
        var assignControl = panel.FindChild("AssignStagePlan", true, false) as Button;
        var assign = TutorialVisibleButton(panel, "AssignStagePlan", screen);
        var outsource = TutorialVisibleButton(panel, "OutsourceStagePlan", screen);
        string choose = Loc.Tr("stage_plan.assign");
        string confirm = Loc.Tr("stage_plan.assign_staff");
        if (assign != null)
            return (assign, string.Format(Loc.UiText("点「{0}」确认。看到负责人姓名后，再推进时间。",
                "Click {0} to confirm. Advance time once you see the planner's name."), assign.Text));

        if (selector is { Disabled: false } &&
            Enumerable.Range(0, selector.ItemCount).Any(i => selector.GetItemId(i) > 0 && !selector.IsItemDisabled(i)))
        {
            if (selector.GetSelectedId() > 0 && assignControl is { Disabled: true })
            {
                string selected = string.IsNullOrWhiteSpace(selector.Text) ? choose : selector.Text;
                return (TutorialControlFits(selector, screen) ? selector : panel, string.Format(Loc.UiText("已选「{0}」，但「{1}」当前不可用。请按按钮旁的原因处理后再确认。", "{0} is selected, but {1} is disabled. Resolve the reason beside it before confirming."), selected, assignControl.Text));
            }
            if (selector.GetSelectedId() > 0 && assignControl != null && !assignControl.IsVisibleInTree())
            {
                string selected = string.IsNullOrWhiteSpace(selector.Text) ? choose : selector.Text;
                return (TutorialControlFits(selector, screen) ? selector : panel, string.Format(Loc.UiText("已选「{0}」。确认按钮在项目窗口底部；请放大窗口后再点「{1}」。", "{0} is selected. The confirmation button is at the bottom of the project window; enlarge the window or scroll the project details, then click {1}."), selected, assignControl?.Text ?? confirm));
            }
            return (TutorialControlFits(selector, screen) ? selector : panel, string.Format(Loc.UiText("先在「{0}」里选人，再点「{1}」确认。",
                "Choose a person in {0}, then click {1} to confirm."), choose, confirm));
        }

        int fee = GameDevManager.PlanningFee(project);
        string cost = Loc.TrF("stage_plan.outsource", fee, GameDevManager.PlanningDays(project, null));
        if (_res.Money < fee)
            return (panel, Loc.Tr("stage_plan.no_staff") + "\n" + cost + " · " + Loc.Tr("ui.insufficient_funds"));
        if (outsource != null)
            return (outsource, Loc.Tr("stage_plan.no_staff") + "\n" + cost);
        return (panel, Loc.Tr("stage_plan.choose"));
    }

    private ComputerSeat TutorialComputerRepair(GameProject project)
    {
        if (project == null || _computers == null) return null;
        var founder = _teamMgr.Teams.FirstOrDefault(team => team.CurrentProject == project)?
            .Members.FirstOrDefault(employee => employee.IsFounder);
        if (founder == null || ComputerSeatFor(founder.Id) is not string id || !CanRepairComputer(id)) return null;
        return OfficeSeats().FirstOrDefault(seat => seat.Id == id && ComputerFloorSeats(seat.Floor).Any(target => target.Id == id));
    }

    private StudioEvent FindTutorialSprintMessage(GameProject project)
    {
        if (project is not { SprintPlanningPending: true }) return null;
        var team = _teamMgr.Teams.FirstOrDefault(team => team.CurrentProject == project);
        if (team == null) return null;
        string key = SprintMessageKey(team);
        return _studioEvents.FirstOrDefault(item => item.Key == key && item.Valid?.Invoke() != false);
    }

    private bool TryGetVisibleSprintRow(StudioEvent item, Rect2 screen, out Button button, out Rect2 row)
    {
        row = default;
        if (!_studioMessageButtons.TryGetValue(item, out button) || !IsInstanceValid(button)) return false;
        var rawRow = ViewportBounds(button, screen);
        var scroll = _studioMessageRows.GetParent<ScrollContainer>();
        var visibleRow = rawRow.Intersection(ViewportBounds(scroll, screen, 0));
        // A clipped row can be visible in the tree and still have no usable hit target.
        var clickPoint = rawRow.GetCenter();
        if (!visibleRow.HasPoint(clickPoint) || _openPanels.Any(panel => ViewportBounds(panel, screen, 0).HasPoint(clickPoint)))
            return false;
        row = visibleRow;
        return true;
    }

    private static Rect2 ViewportBounds(Control control, Rect2 screen, float padding = 4)
    {
        if (!IsInstanceValid(control) || !control.IsVisibleInTree()) return default;
        // Both the spotlight and pointer positions use viewport coordinates, including per-canvas transforms.
        var transform = control.GetGlobalTransformWithCanvas();
        var bounds = new Rect2(transform * Vector2.Zero, transform.BasisXform(control.Size)).Abs().Grow(padding).Intersection(screen);
        for (Node parent = control.GetParent(); parent is Control clip; parent = parent.GetParent())
        {
            if (!clip.ClipContents && clip is not ScrollContainer) continue;
            var clipTransform = clip.GetGlobalTransformWithCanvas();
            bounds = bounds.Intersection(new Rect2(clipTransform * Vector2.Zero, clipTransform.BasisXform(clip.Size)).Abs());
        }
        return bounds;
    }

    private ScrollContainer _spotlightScroll;
    private Rect2 _spotlightSafeArea;
    private bool _spotlightProtectsStage;
    private Vector2? _spotlightDragOffset, _spotlightManual;

    private void ConfigureSpotlightInput(HFlowContainer actions)
    {
        _spotlightScroll = _spotlightRows.GetParent<ScrollContainer>();
        _spotlightScroll.Name = "SpotlightScroll";
        _spotlightHint.Name = "SpotlightHint";
        _tutorialSpotlight.MouseFilter = _spotlightRows.MouseFilter = actions.MouseFilter =
            _spotlightHint.MouseFilter = Control.MouseFilterEnum.Ignore;
        _spotlightTitle.Name = "SpotlightDragHandle";
        _spotlightTitle.MouseFilter = Control.MouseFilterEnum.Stop;
        _spotlightTitle.MouseDefaultCursorShape = Control.CursorShape.Move;
        _spotlightTitle.GuiInput += input =>
        {
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } click)
            {
                _spotlightDragOffset = click.Pressed ? click.GlobalPosition - _tutorialSpotlight.Position : null;
                _spotlightTitle.AcceptEvent();
            }
            else if (_spotlightDragOffset is Vector2 offset && input is InputEventMouseMotion motion)
            {
                if (!motion.ButtonMask.HasFlag(MouseButtonMask.Left)) { _spotlightDragOffset = null; return; }
                _spotlightManual = ClampCard(motion.GlobalPosition - offset, _tutorialSpotlight.Size, _spotlightSafeArea).Round();
                // During project planning, placement validates drag positions against both reserved regions.
                if (!_spotlightProtectsStage) _tutorialSpotlight.Position = _spotlightManual.Value;
                _spotlightTitle.AcceptEvent();
            }
        };
        _tutorialSpotlight.Hidden += ResetSpotlightPosition;
    }

    private void ResetSpotlightPosition()
    {
        _spotlightManual = _spotlightDragOffset = null;
        _spotlightScroll.ScrollVertical = 0;
    }

    private void PlaceWizardGuide(Rect2 screen, Panel panel)
    {
        // Reserve the entire window, including its step strip, form, quote and footer.
        var window = ViewportBounds(panel, screen, 6);
        var inner = screen.Grow(-4);
        float left = window.Position.X - inner.Position.X;
        float right = inner.End.X - window.End.X;
        float side = Mathf.Max(left, right);
        bool beside = side >= 216;
        var padding = _tutorialSpotlight.GetThemeStylebox("panel").GetMinimumSize();
        float available = beside ? window.Size.Y : window.Position.Y - inner.Position.Y;
        if (!window.HasArea() || available < padding.Y + _spotlightHint.GetLineHeight() + 2)
        {
            // A maximized wizard may leave no safe space. Its highlights remain active.
            _tutorialSpotlight.Hide();
            return;
        }
        float width = beside ? Mathf.Min(326, side) : Mathf.Min(window.Size.X, inner.Size.X);
        float height = Mathf.Min(available, _spotlightRows.GetCombinedMinimumSize().Y + padding.Y);
        _tutorialSpotlight.Size = new Vector2(width, height).Floor();
        var size = _tutorialSpotlight.Size;
        var position = beside
            ? new Vector2(right >= left ? window.End.X : window.Position.X - size.X, window.GetCenter().Y - size.Y / 2)
            : new Vector2(window.GetCenter().X - size.X / 2, window.Position.Y - size.Y);
        var bounds = new Rect2(ClampCard(position, size, inner).Round(), size);
        _tutorialSpotlight.Position = bounds.Position;
        _spotlightScroll.MouseFilter = Control.MouseFilterEnum.Stop;
        _tutorialSpotlight.Visible = inner.Encloses(bounds) && !bounds.Intersects(window.Grow(-1));
    }

    private void PlaceSpotlightCard(Rect2 screen, Rect2 target, Rect2 clock, Rect2 messages, Rect2 focus, Rect2 speedMenuSpace,
        bool protectFocus = false, Rect2 protectedTarget = default)
    {
        const float gap = 12;
        var inner = screen.Grow(-gap);
        if (!inner.HasArea()) return;
        _spotlightSafeArea = inner;
        var avoid = focus.HasArea() && target.Encloses(inner) ? focus : target;
        float side = Mathf.Max(inner.End.X - avoid.End.X, avoid.Position.X - inner.Position.X) - gap;
        float vertical = Mathf.Max(inner.End.Y - avoid.End.Y, avoid.Position.Y - inner.Position.Y) - gap;
        float width = Mathf.Min(326, inner.Size.X);
        float padding = _tutorialSpotlight.GetThemeStylebox("panel").GetMinimumSize().Y;
        float height = Mathf.Min(_spotlightRows.GetCombinedMinimumSize().Y + padding, inner.Size.Y * .65f);
        // Fit a narrow side or scroll above/below the target instead of covering it.
        if (side >= 216 && vertical < height) width = Mathf.Min(width, Mathf.Floor(side));
        else if (side < width && vertical >= 124) height = Mathf.Min(height, Mathf.Floor(vertical));
        _tutorialSpotlight.Size = new(width, Mathf.Ceil(height));
        var size = _tutorialSpotlight.Size;
        _spotlightScroll.MouseFilter = _spotlightScroll.GetVScrollBar().Visible
            ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;

        bool IntersectsReserved(Rect2 bounds) => protectFocus &&
            ((focus.HasArea() && bounds.Intersects(focus)) || (protectedTarget.HasArea() && bounds.Intersects(protectedTarget)));

        if (_spotlightManual is Vector2 manual)
        {
            var position = ClampCard(manual, size, inner).Round();
            var rect = new Rect2(position, size);
            if (!IntersectsReserved(rect) && (_spotlightDragOffset.HasValue || (!rect.Intersects(focus) && !rect.Intersects(clock) &&
                !rect.Intersects(messages) && !rect.Intersects(speedMenuSpace) &&
                (!rect.Intersects(target) || (side < size.X && vertical < size.Y)))))
            {
                _tutorialSpotlight.Position = position;
                return;
            }
            if (!_spotlightDragOffset.HasValue) _spotlightManual = null;
        }

        var midpoint = target.GetCenter();
        var best = (float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        void Consider(Vector2 candidate)
        {
            var position = ClampCard(candidate, size, inner).Round();
            var bounds = new Rect2(position, size);
            if (IntersectsReserved(bounds)) return;
            // Protect actionable controls first when a full window cannot be cleared.
            float blocked = bounds.Intersection(focus).Area + bounds.Intersection(speedMenuSpace).Area
                + bounds.Intersection(messages).Area + bounds.Intersection(clock).Area;
            var score = (blocked, bounds.Intersection(target).Area, bounds.GetCenter().DistanceSquaredTo(midpoint));
            if (score.CompareTo(best) >= 0) return;
            best = score;
            _tutorialSpotlight.Position = position;
        }
        void Around(Rect2 rect)
        {
            var center = rect.GetCenter() - size / 2;
            Consider(new(rect.End.X + gap, center.Y));
            Consider(new(rect.Position.X - gap - size.X, center.Y));
            Consider(new(center.X, rect.End.Y + gap));
            Consider(new(center.X, rect.Position.Y - gap - size.Y));
        }
        Around(target);
        if (focus.HasArea()) Around(focus);
        if (speedMenuSpace.HasArea()) Around(speedMenuSpace);
        Consider(inner.Position);
        Consider(inner.End - size);
        Consider(new(inner.End.X - size.X, inner.Position.Y));
        Consider(new(inner.Position.X, inner.End.Y - size.Y));
        if (protectFocus && float.IsPositiveInfinity(best.Item1)) _tutorialSpotlight.Hide();
    }

    private static Vector2 ClampCard(Vector2 position, Vector2 size, Rect2 available) => new(
        Mathf.Clamp(position.X, available.Position.X, Mathf.Max(available.Position.X, available.End.X - size.X)),
        Mathf.Clamp(position.Y, available.Position.Y, Mathf.Max(available.Position.Y, available.End.Y - size.Y)));

    private TutorialResourceTile _explanationOwner;

    private void UpdateResourceExplanation(Rect2 screen)
    {
        // Explicit in-game help avoids the native tooltip timer and its separate popup window.
        if (_campusView is { IsCameraDragging: true })
        {
            _explanationOwner = null;
            if (_resourceExplanation.Visible) _resourceExplanation.Hide();
            return;
        }
        bool focused = GetWindow().HasFocus();
        var tile = focused ? GetViewport().GuiGetHoveredControl() as TutorialResourceTile : _explanationOwner;
        if (!HasStudioClock || !CanUseDeskWindows || !IsInstanceValid(tile) || !tile.IsVisibleInTree() ||
            string.IsNullOrEmpty(tile.Explanation))
        {
            _explanationOwner = null;
            _resourceExplanation.Hide();
            return;
        }
        if (!focused) return;
        _explanationOwner = tile;
        var target = ViewportBounds(tile, screen);
        _resourceExplanationText.Text = tile.Explanation;
        _resourceExplanation.CustomMinimumSize = new(308, 0);
        _resourceExplanation.Size = new(308, 0);
        var size = _resourceExplanation.Size;
        var inner = screen.Grow(-10);
        var position = new Vector2(target.GetCenter().X - size.X / 2, target.End.Y + 6);
        if (_tutorialSpotlight is { Visible: true } && new Rect2(position, size).Intersects(_tutorialSpotlight.GetRect()))
        {
            float toLeft = _tutorialSpotlight.Position.X - size.X - 8;
            position.X = toLeft >= inner.Position.X ? toLeft : _tutorialSpotlight.GetRect().End.X + 8;
        }
        _resourceExplanation.Position = ClampCard(position, size, inner).Round();
        _resourceExplanation.Show();
    }

    private bool HandleTutorialInput(InputEvent input)
    {
        var viewport = GetViewport();
        if (UiKeyboard.IsTextInput(viewport.GuiGetFocusOwner()) || IsAnyModalOpen || PageGuideVisible) return false;
        if (_tutorialOfferOpen && Alive(_tutorialPrompt) && _tutorialPrompt.Visible &&
            input is InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false })
        {
            AnswerTutorialOffer(false);
            viewport.SetInputAsHandled();
            return true;
        }
        return _tutorialMgr.Active && TryHandleStudioRateKey(input);
    }
}

// Read the live form only. Validation, focus, scrolling and submitting stay with the wizard.
internal sealed partial class NewGameWizard
{
    internal Button TutorialNext => next;
    internal Button TutorialBack => back;
    internal Control TutorialField
    {
        get
        {
            if (issue == null && GetViewport().GuiGetFocusOwner() is Control focused && form.IsAncestorOf(focused))
                return focused;
            string key = issue?.Field ?? (CurrentPage switch { 1 => "name", 2 => "systems", 3 => "language", _ => "team" });
            if (fields.TryGetValue(key, out var field)) return field;
            if (key == "ip" && fields.TryGetValue("design", out var design)) return design;
            if (key == "systems" && fields.TryGetValue("editTargets", out var edit)) return edit;
            return next;
        }
    }

    internal string TutorialMessage
    {
        get
        {
            string text = $"{step.Text}   ·   ← {back.Text}   /   {next.Text} →";
            if (!debounce.IsStopped()) return text + "\n" + T("pending");
            if (hint.Visible) text += "\n" + hint.Text;
            if (CurrentPage == 4)
            {
                string Amount(string value) => string.IsNullOrWhiteSpace(value) ? T("pending") : Iso(value);
                text += "   ·   " + T("payment", Amount(quote.Upfront), Amount(quote.Funds)).Replace("\n", "   ·   ");
            }
            return text + "   ·   " + GameManager.TutorialPageNote(CurrentPage);
        }
    }
}

internal partial class TutorialMask : Control
{
    private static readonly Color Outline = new("61b7a5ba");
    private readonly Rect2[] _highlights = new Rect2[4];
    private float _pulse;
    private Tween _pulseTween;

    internal void SetHighlights(Rect2 primary = default, Rect2 clock = default, Rect2 messages = default, Rect2 focus = default)
    {
        if (_highlights[0] == primary && _highlights[1] == clock && _highlights[2] == messages && _highlights[3] == focus) return;
        _highlights[0] = primary;
        _highlights[1] = clock;
        _highlights[2] = messages;
        _highlights[3] = focus;
        QueueRedraw();
    }

    internal bool Allows(Vector2 point) => Array.Exists(_highlights, rect => rect.HasPoint(point));
    public override bool _HasPoint(Vector2 point) => false;
    public override void _Ready() => Resized += QueueRedraw;

    internal void Pulse()
    {
        _pulseTween?.Kill();
        _pulse = 1;
        QueueRedraw();
        _pulseTween = CreateTween();
        _pulseTween.TweenMethod(Callable.From<float>(value => { _pulse = value; QueueRedraw(); }), 1f, 0f, .36)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
    }

    public override void _Draw()
    {
        // Only outline the target. No full-screen fill or per-frame cutout lists.
        foreach (var hole in _highlights)
        {
            if (!hole.HasArea()) continue;
            DrawRect(hole.Grow(1), Outline, false, 2);
            if (_pulse > 0) DrawRect(hole.Grow(2 + 8 * (1 - _pulse)), new Color(Outline, _pulse * .6f), false, 2);
        }
    }


}
