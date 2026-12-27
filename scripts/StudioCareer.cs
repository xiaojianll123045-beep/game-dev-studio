using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private const int StudioStartMinute = 9 * 60;
    private const int MinutesPerDay = StudioCalendar.MinutesPerDay;
    private static readonly float[] StudioClockRates = { .1f, .25f, .5f, 1, 2, 3, 4, 5, 6, 7, 8 };
    private static StudioLegacy _pendingRebirth;
    private int _studioRateIndex = 3;
    private Panel _talentTreeWindow;
    private Panel _rebirthConfirmationWindow;
    internal StudioLegacy LegacyTalents { get; private set; } = new();
    public float StudioTimeRate => HasIndustryCampaign ? _industryClock.Speed : StudioClockRates[_studioRateIndex];
    internal int StudioMinuteOfDay => _calendar.MinuteOfMonth(GameMonth, MonthProgress) % MinutesPerDay;

    internal static bool SupportsStudioRate(float rate) => Array.IndexOf(StudioClockRates, rate) >= 0;

    internal void SetStudioMultiplier(float rate)
    {
        int index = Array.IndexOf(StudioClockRates, rate);
        if (index >= 0) SetStudioRate(index);
    }

    internal void SetStudioRate(int index)
    {
        CancelIndustryFastForward();
        _studioRateIndex = Mathf.Clamp(index, 0, StudioClockRates.Length - 1);
        if (HasIndustryCampaign) _industryClock.SetSpeed((int)StudioClockRates[_studioRateIndex]);
        UpdateStudioClockBar();
    }

    private void TickStudioCareer(double delta)
    {
        if (HasIndustryCampaign) { FrameIndustryClock(delta); return; }
        if (LegacyTalents.Advance(delta))
            ShowToast(Loc.Tr("legacy.point_earned"), Loc.TrF("legacy.available", LegacyTalents.Available), DeskTeal);
        AdvanceStudioTime(StudioElapsedMonths(delta, StudioTimeRate));
    }

    internal static float StudioElapsedMonths(double seconds, float rate) => (float)(seconds / IndustryMonthClock.BaseMonthSeconds * rate);

    private void ShowTalentTree()
    {
        if (IsInstanceValid(_talentTreeWindow) && !_talentTreeWindow.IsQueuedForDeletion())
        {
            RaiseManagementPanel(_talentTreeWindow);
            return;
        }

        var panel = MakeWorkspaceWindow(Loc.Tr("legacy.title"), new(750, 552), new(365, 300));
        _talentTreeWindow = panel;
        panel.Name = "StudioTalentTree";
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var body = WorkspaceUi.Stack(10);
        body.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(body);
        AddWindowGuide(body, "legacy");

        var summary = WorkspaceUi.Card(body, WorkspaceUi.Soft, rail: DeskTeal);
        var balance = WorkspaceUi.Text("", 20, DeskTeal);
        ProgressBar progress = null;
        Label clock = null;
        summary.AddChild(balance);
        summary.AddChild(ManualLink("talents"));
        if (HasIndustryCampaign)
            summary.AddChild(WorkspaceUi.Text(Loc.Tr("legacy.industry.annual_hint"), 13));
        else
        {
            progress = WorkspaceUi.Progress(0);
            progress.Name = "NextTalentPoint";
            progress.MaxValue = StudioLegacy.SecondsPerPoint;
            clock = WorkspaceUi.Text("", 13, DeskMuted);
            summary.AddChild(progress);
            summary.AddChild(clock);
            summary.AddChild(WorkspaceUi.Text(Loc.Tr("legacy.earn_rule"), 13));
        }

        var industry = new List<(StudioLegacy.Branch Branch, Label Effect, Label Activity)>();
        var branches = new List<(StudioLegacy.Branch Branch, Label CurrentBonus, Button[] Tiers)>();
        foreach (var branch in Enum.GetValues<StudioLegacy.Branch>())
        {
            if (StudioLegacy.IsIndustryBranch(branch)) continue;
            var card = WorkspaceUi.Card(body, WorkspaceUi.Paper, rail: DeskGold);
            WorkspaceUi.Heading(card, branch == StudioLegacy.Branch.Production ? StoreFinanceText.Production : Loc.Tr(StudioLegacy.BranchNameKey(branch)));
            var current = WorkspaceUi.Text("", 13, DeskTeal);
            current.Name = "Bonus_" + branch;
            card.AddChild(current);
            var buttons = new Button[StudioLegacy.MaxRank];
            branches.Add((branch, current, buttons));
            var tiers = new HFlowContainer();
            tiers.AddThemeConstantOverride("h_separation", 8);
            tiers.AddThemeConstantOverride("v_separation", 6);
            card.AddChild(tiers);
            for (int rank = 1; rank <= StudioLegacy.MaxRank; rank++)
            {
                int target = rank;
                var tier = WorkspaceUi.ActionButton("", () =>
                {
                    if (!LegacyTalents.Unlock(branch, target)) return;
                    Update();
                    MarkHUDDirty();
                });
                tier.Name = $"Talent_{branch}_{rank}";
                tiers.AddChild(tier);
                buttons[rank - 1] = tier;
            }
        }

        if (HasIndustryCampaign)
        {
            WorkspaceUi.Heading(body, Loc.Tr("legacy.industry.section"));
            foreach (var branch in Enum.GetValues<StudioLegacy.Branch>().Where(StudioLegacy.IsIndustryBranch))
            {
                var card = WorkspaceUi.Card(body, WorkspaceUi.Paper, rail: DeskTeal);
                card.Name = "IndustryTalent_" + StudioLegacy.BranchId(branch);
                WorkspaceUi.Heading(card, Loc.Tr(StudioLegacy.BranchNameKey(branch)));
                var effect = WorkspaceUi.Text("", 14, DeskTeal);
                var activity = WorkspaceUi.Text("", 13, DeskMuted);
                card.AddChild(effect);
                card.AddChild(activity);
                industry.Add((branch, effect, activity));
            }
        }

        var rebirth = WorkspaceUi.Card(body, WorkspaceUi.Soft, rail: DeskTeal);
        WorkspaceUi.Heading(rebirth, Loc.Tr("legacy.rebirth"), HasIndustryCampaign ? null : Loc.Tr("legacy.rebirth_help"));
        var openRebirth = WorkspaceUi.ActionButton(Loc.Tr("legacy.rebirth_open"), () => ShowRebirthConfirmation());
        openRebirth.Name = "OpenRebirthConfirmation";
        rebirth.AddChild(openRebirth);

        void Update()
        {
            var legacy = LegacyTalents;
            balance.Text = Loc.TrF("legacy.balance", legacy.Generation, legacy.Available);
            if (progress != null)
            {
                int remaining = legacy.SecondsUntilNext;
                progress.Value = legacy.Complete ? StudioLegacy.SecondsPerPoint : StudioLegacy.SecondsPerPoint - remaining;
                clock.Text = legacy.Complete ? Loc.Tr("legacy.all_earned") : Loc.TrF("legacy.next_point", remaining / 60, remaining % 60);
            }
            foreach (var (branch, effect, activity) in industry)
            {
                int rank = legacy.Rank(branch);
                string Effect(int level) => Loc.TrF(StudioLegacy.BranchEffectKey(branch), StudioLegacy.Bonus(branch, level));
                string next = rank < StudioLegacy.MaxRank ? $"\n→ {rank + 1}/{StudioLegacy.MaxRank} · {Effect(rank + 1)}" : "";
                effect.Text = $"{rank}/{StudioLegacy.MaxRank} · " + Loc.TrF("legacy.current_bonus", Effect(rank)) + next;
                double weight = legacy.GetActivityWeight(branch);
                activity.Text = weight > 0 || legacy.IsIndustryBranchUnlocked(branch)
                    ? Loc.TrF("legacy.industry.activity", weight.ToString("G4")) : Loc.Tr("legacy.industry.locked");
            }
            foreach (var (branch, current, buttons) in branches)
            {
                int unlocked = legacy.Rank(branch);
                string Bonus(int rank) => branch == StudioLegacy.Branch.Production
                    ? string.Format(StoreFinanceText.ProductionBonus, StudioLegacy.Bonus(branch, rank))
                    : Loc.TrF(StudioLegacy.BranchEffectKey(branch), StudioLegacy.Bonus(branch, rank));
                current.Text = Loc.TrF("legacy.current_bonus", Bonus(unlocked));
                for (int i = 0; i < buttons.Length; i++)
                {
                    int rank = i + 1;
                    var button = buttons[i];
                    bool owned = rank <= unlocked;
                    button.Text = Loc.TrF(owned ? "legacy.rank_owned" : "legacy.rank_cost", rank, Bonus(rank));
                    button.Disabled = owned || rank != unlocked + 1 || legacy.Available < rank;
                    if (owned) button.TooltipText = Loc.Tr("legacy.owned");
                    else if (rank > unlocked + 1) button.TooltipText = Loc.Tr("legacy.prerequisite");
                    else if (legacy.Available < rank) button.TooltipText = Loc.TrF("legacy.points_needed", rank - legacy.Available);
                    else button.TooltipText = Loc.Tr("legacy.spend");
                }
            }
        }
        Update();
        var timer = new Timer { Autostart = true, WaitTime = .5 };
        panel.AddChild(timer);
        timer.Timeout += Update;
    }

    private void ShowRebirthConfirmation()
    {
        if (IsInstanceValid(_rebirthConfirmationWindow) && !_rebirthConfirmationWindow.IsQueuedForDeletion())
        {
            RaiseManagementPanel(_rebirthConfirmationWindow);
            return;
        }

        var panel = MakeWorkspaceWindow(Loc.Tr("legacy.rebirth"), new(575, 390), new(340, 260));
        _rebirthConfirmationWindow = panel;
        RegisterLesson(panel, "rebirth", "manual.rebirth");
        panel.Name = "RebirthConfirmation";
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var body = WorkspaceUi.Stack(12);
        body.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        scroll.AddChild(body);
        body.AddChild(WorkspaceUi.Text(Loc.TrF("legacy.rebirth_generation", LegacyTalents.NextGeneration().Generation), 18, DeskTeal));
        var keep = WorkspaceUi.Card(body, WorkspaceUi.Soft, rail: DeskTeal);
        keep.Name = "InheritedProgress";
        WorkspaceUi.Heading(keep, Loc.Tr("legacy.rebirth_keep"), HasIndustryCampaign ? Loc.Tr("legacy.owned") : Loc.Tr("legacy.rebirth_kept_details"));
        var reset = WorkspaceUi.Card(body, WorkspaceUi.Paper, rail: DeskGold);
        reset.Name = "ResetProgress";
        WorkspaceUi.Heading(reset, Loc.Tr("legacy.rebirth_reset"), Loc.Tr("legacy.rebirth_reset_details"));
        body.AddChild(WorkspaceUi.Text(Loc.Tr("legacy.rebirth_warning"), 14, WorkspaceUi.Warn));
        var status = WorkspaceUi.Text("", 14, WorkspaceUi.Warn);
        body.AddChild(status);

        var actions = new HBoxContainer();
        actions.Alignment = BoxContainer.AlignmentMode.End;
        actions.AddThemeConstantOverride("separation", 8);
        panel.AddChild(actions);
        actions.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.BottomWide);
        actions.OffsetLeft = 15;
        actions.OffsetRight = -15;
        actions.OffsetTop = -49;
        actions.OffsetBottom = -13;
        scroll.OffsetBottom = -58;
        actions.AddChild(WorkspaceUi.ActionButton(Loc.Tr("legacy.cancel"), () => CloseManagementPanel(panel)));
        var confirm = WorkspaceUi.ActionButton(Loc.Tr("legacy.rebirth_confirm"), () =>
        {
            if (BeginRebirth(GetTree(), LegacyTalents, GlobalSettings.MultiplayerCareerSaves)) return;
            status.Text = Loc.Tr("legacy.rebirth_error");
            scroll.EnsureControlVisible(status);
        }, caution: true);
        confirm.Name = "ConfirmRebirth";
        actions.AddChild(confirm);
    }


    private static bool BeginRebirth(SceneTree tree, StudioLegacy previous, bool multiplayer)
    {
        bool wasNew = GlobalSettings.NewGame, wasLoading = GlobalSettings.LoadGame;
        bool wasMultiplayer = GlobalSettings.MultiplayerCareerSaves;
        GlobalSettings.NewGame = true;
        GlobalSettings.LoadGame = false;
        GlobalSettings.MultiplayerCareerSaves = multiplayer;
        _pendingRebirth = previous.NextGeneration();
        if (tree.ChangeSceneToFile("res://scenes/main.tscn") == Error.Ok) return true;
        _pendingRebirth = null;
        GlobalSettings.NewGame = wasNew;
        GlobalSettings.LoadGame = wasLoading;
        GlobalSettings.MultiplayerCareerSaves = wasMultiplayer;
        return false;
    }

    private void StartLegacyGeneration()
    {
        if (_pendingRebirth == null) return;
        LegacyTalents = _pendingRebirth;
        LegacyTalents.RebasePracticeCalendar(CalendarYearAt(GameMonth));
        _pendingRebirth = null;
    }

    internal bool AssignCaptain(Team team, Employee employee)
    {
        if (!_teamMgr.SetCaptain(team, employee)) return false;
        string message = Loc.TrF("toast.captain_msg", employee.DisplayName, team.Name);
        if (!employee.CanMentor) message += "\n" + Loc.TrF("career.captain_mentoring_requirement", Employee.MinimumMentorLevel);
        ShowToast(Loc.Tr("toast.captain_set"), message, new Color(0.3f, 0.7f, 0.4f));
        return true;
    }

    private static string RetirementDecisionKey(Employee employee) => $"career/retirement/{employee.Id}";

    private bool CanPlanRetirement(Employee employee) => !_gameOver && _empMgr.Employees.Contains(employee) && employee.CanPlanRetirement(GameMonth);

    private bool SetRetirementPlan(Employee employee, RetirementPlan plan)
    {
        if (!Enum.IsDefined(plan) || !CanPlanRetirement(employee)) return false;
        employee.RetirementArrangement = plan;
        return true;
    }

    private void RefreshRetirementDecisions()
    {
        foreach (var employee in _empMgr.Employees.Where(CanPlanRetirement))
        {
            StudioEventOption Option(string key, RetirementPlan plan) =>
                new(Loc.Tr(key), () => SetRetirementPlan(employee, plan));
            EnqueueStudioEvent(new(null, null, DeskGold, [
                Option("career.retirement_rehire", RetirementPlan.Rehire),
                Option("career.retirement_adviser", RetirementPlan.Adviser),
                Option("career.retirement_on_time", RetirementPlan.OnTime)
            ], RetirementDecisionKey(employee), () => CanPlanRetirement(employee))
            {
                Important = true,
                Notice = new("career.retirement_plan_title", "career.retirement_plan_notice", People: [IndustryReplayPerson.Of(employee)])
            });
        }
    }

    private void CheckFounderRetirementSuccession()
    {
        if (!_gameOver && _empMgr.Employees.Any(employee => employee.IsFounder && employee.IsRetirementDue(GameMonth)))
            _legacySys.CheckRetirementSuccession();
    }

    internal void RetireDueStaff()
    {
        if (_gameOver) return;
        _empMgr.DropRetirementAgeCandidates();
        CheckFounderRetirementSuccession();
        bool completedFirstDay = _settledBusinessDays > _calendar.Start(GameMonth);
        var retired = _empMgr.Employees.Where(employee => employee.IsRetirementDepartureDue(GameMonth, completedFirstDay) &&
            (!employee.IsFounder || _legacySys.HasCompletedSuccession)).ToArray().Where(_empMgr.RetireEmployee).ToArray();
        RefreshRetirementDecisions();
        string[] names = retired.Select(TalentRosterName).ToArray();
        if (names.Length == 0 || _gameOver) return;
        ShowReplayNotice(new("career.retirement_title", "career.retirement_departed", People: retired.Select(IndustryReplayPerson.Of).ToArray()), DeskGold, important: true);
    }
}
