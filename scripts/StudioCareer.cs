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
    private static StudioLegacy _finishedStudio;
    internal static bool CanRebirthFromEnding => _finishedStudio != null;
    private int _studioRateIndex = 3;
    private Panel _talentTreeWindow;
    private Panel _rebirthConfirmationWindow;
    internal StudioLegacy LegacyTalents { get; private set; } = new();
    public float StudioTimeRate => StudioClockRates[_studioRateIndex];
    internal int StudioMinuteOfDay => StudioCalendar.MinuteOfMonth(GameMonth, MonthProgress) % MinutesPerDay;

    internal static bool SupportsStudioRate(float rate) => Array.IndexOf(StudioClockRates, rate) >= 0;

    internal void SetStudioMultiplier(float rate)
    {
        int index = Array.IndexOf(StudioClockRates, rate);
        if (index >= 0) SetStudioRate(index);
    }

    internal void SetStudioRate(int index)
    {
        _studioRateIndex = Mathf.Clamp(index, 0, StudioClockRates.Length - 1);
        UpdateStudioClockBar();
    }

    private void TickStudioCareer(double delta)
    {
        if (LegacyTalents.Advance(delta))
            ShowToast(Loc.Tr("legacy.point_earned"), Loc.TrF("legacy.available", LegacyTalents.Available), DeskTeal);
        AdvanceStudioTime((float)delta * BaseMonthSpeed * StudioTimeRate);
    }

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
        var progress = WorkspaceUi.Progress(0);
        progress.Name = "NextTalentPoint";
        progress.MaxValue = StudioLegacy.SecondsPerPoint;
        var clock = WorkspaceUi.Text("", 13, DeskMuted);
        summary.AddChild(balance);
        summary.AddChild(ManualLink("talents"));
        summary.AddChild(progress);
        summary.AddChild(clock);
        summary.AddChild(WorkspaceUi.Text(Loc.Tr("legacy.earn_rule"), 13));

        var branches = new List<(StudioLegacy.Branch Branch, string Key, Label CurrentBonus, Button[] Tiers)>();
        foreach (var branch in Enum.GetValues<StudioLegacy.Branch>())
        {
            string key = "legacy.branch." + branch.ToString().ToLowerInvariant();
            var card = WorkspaceUi.Card(body, WorkspaceUi.Paper, rail: DeskGold);
            WorkspaceUi.Heading(card, Loc.Tr(key));
            var current = WorkspaceUi.Text("", 13, DeskTeal);
            current.Name = "Bonus_" + branch;
            card.AddChild(current);
            var buttons = new Button[StudioLegacy.MaxRank];
            branches.Add((branch, key, current, buttons));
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

        var rebirth = WorkspaceUi.Card(body, WorkspaceUi.Soft, rail: DeskTeal);
        WorkspaceUi.Heading(rebirth, Loc.Tr("legacy.rebirth"), Loc.Tr("legacy.rebirth_help"));
        var openRebirth = WorkspaceUi.ActionButton(Loc.Tr("legacy.rebirth_open"), () => ShowRebirthConfirmation());
        openRebirth.Name = "OpenRebirthConfirmation";
        rebirth.AddChild(openRebirth);

        void Update()
        {
            var legacy = LegacyTalents;
            balance.Text = Loc.TrF("legacy.balance", legacy.Generation, legacy.Available);
            int remaining = legacy.SecondsUntilNext;
            progress.Value = legacy.Complete ? StudioLegacy.SecondsPerPoint : StudioLegacy.SecondsPerPoint - remaining;
            clock.Text = legacy.Complete ? Loc.Tr("legacy.all_earned") : Loc.TrF("legacy.next_point", remaining / 60, remaining % 60);
            foreach (var (branch, key, current, buttons) in branches)
            {
                int unlocked = legacy.Rank(branch);
                string Bonus(int rank) => Loc.TrF(key + ".bonus", StudioLegacy.Bonus(branch, rank));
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
        WorkspaceUi.Heading(keep, Loc.Tr("legacy.rebirth_keep"), Loc.Tr("legacy.rebirth_kept_details"));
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
            if (BeginRebirth(GetTree(), LegacyTalents)) return;
            status.Text = Loc.Tr("legacy.rebirth_error");
            scroll.EnsureControlVisible(status);
        }, caution: true);
        confirm.Name = "ConfirmRebirth";
        actions.AddChild(confirm);
    }

    internal static bool RebirthFromEnding(SceneTree tree) => _finishedStudio != null && BeginRebirth(tree, _finishedStudio);

    private static bool BeginRebirth(SceneTree tree, StudioLegacy previous)
    {
        bool wasNew = GlobalSettings.NewGame, wasLoading = GlobalSettings.LoadGame;
        GlobalSettings.NewGame = true;
        GlobalSettings.LoadGame = false;
        _pendingRebirth = previous.NextGeneration();
        if (tree.ChangeSceneToFile("res://scenes/main.tscn") == Error.Ok) return true;
        _pendingRebirth = null;
        GlobalSettings.NewGame = wasNew;
        GlobalSettings.LoadGame = wasLoading;
        return false;
    }

    private void StartLegacyGeneration()
    {
        if (_pendingRebirth == null) return;
        LegacyTalents = _pendingRebirth;
        _pendingRebirth = null;
    }

    private void RetireDueStaff()
    {
        string[] names = _empMgr.RetireDueEmployees().Select(TalentRosterName).ToArray();
        if (names.Length == 0 || _gameOver) return;
        var people = string.Join(Loc.Tr("career.name_separator"), names.Take(5));
        if (names.Length > 5) people = Loc.TrF("career.more_retired", people, names.Length);
        if (_empMgr.Employees.Count == 0)
            CheckEmptyOfficeEnding(Loc.TrF("career.last_retirement", people));
        else
            ShowImportantEvent(Loc.Tr("career.retirement_title"), Loc.TrF("career.retirement_notice", people), DeskGold);
    }
}
