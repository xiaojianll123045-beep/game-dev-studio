using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private DragPanel _automationDesk;
    private static string AutoText(string key) => Loc.Tr("automation." + key);
    private static string AutoFormat(string key, params object[] args) => Loc.TrF("automation." + key, args);

    private Button _automationTeamsTab;

    internal void ShowAutomationDefaultTeams()
    {
        ShowAutomationDesk();
        _automationTeamsTab.ButtonPressed = true;
        _automationTeamsTab.GrabFocus();
    }

    internal void ShowAutomationDesk()
    {
        if (Alive(_automationDesk)) { RaiseManagementPanel(_automationDesk); return; }
        var panel = OpenCompanySheet(AutoText("title"), new(620, 650), new(320, 230), Vector2.Zero, out var root, out var scroll);
        _automationDesk = panel;
        panel.Name = "AutomationDesk";
        panel.SetMeta("desk_page_title", AutoText("title"));
        var tabs = WorkspaceUi.Actions();
        root.AddChild(tabs);
        var group = new ButtonGroup();
        var overview = new Button { Text = AutoText("title"), ToggleMode = true, ButtonGroup = group, ButtonPressed = true };
        var defaults = new Button { Text = AutoText("default_teams.tab"), ToggleMode = true, ButtonGroup = group };
        _automationTeamsTab = defaults;
        foreach (var tab in new[] { overview, defaults })
        {
            WorkspaceUi.ButtonStyle(tab);
            tab.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            tab.CustomMinimumSize = new(130, tab.CustomMinimumSize.Y);
            tab.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            tabs.AddChild(tab);
        }
        var body = WorkspaceUi.Stack();
        root.AddChild(body);
        var teams = WorkspaceUi.Stack();
        teams.Name = "AutomationDefaultTeams";
        teams.Hide();
        root.AddChild(teams);
        string selectedKind = DefaultTeamWorkKind.NewGame;
        var refreshTeams = BuildAutomationDefaultTeams(teams, kind =>
        {
            selectedKind = kind;
            RegisterAutomationTeamsGuide(teams, kind);
        });
        defaults.Toggled += selected =>
        {
            body.Visible = !selected;
            teams.Visible = selected;
            if (selected)
            {
                refreshTeams();
                RegisterAutomationTeamsGuide(teams, selectedKind);
            }
            else RegisterAutomationOverviewGuide(body);
            scroll.ScrollVertical = 0;
        };
        var build = WorkspaceUi.Card(body);
        AutomationSwitch(build, 0, "build", Automation.BuildEnabled, panel);
        var buildDescription = WorkspaceUi.Text("");
        build.AddChild(buildDescription);
        var current = Automation.DefaultSite;
        var buildSettings = AutomationFold(build, "build_settings");
        var sites = AutomationSites();
        var editor = WorkspaceUi.Stack();
        if (sites.Count == 0) DrawAutomationBuild(editor, Automation.DefaultSite);
        else
        {
            int selected = 0;
            void SelectSite(int index)
            {
                selected = index;
                WorkspaceUi.Clear(editor);
                current = AutomationSettings(sites[index].Id);
                DrawAutomationBuild(editor, current);
            }
            AutomationChoice(buildSettings, "site", sites.Select(s => s.Name).ToArray(), 0, SelectSite);
            SelectSite(0);
            if (sites.Count > 1) buildSettings.AddChild(WorkspaceUi.ActionButton(AutoText("apply_sites"), () =>
            {
                AutomationApplyBuildSettingsToAll(sites[selected].Id);
                SelectSite(selected);
            }));
        }
        buildSettings.AddChild(editor);
        var dispatch = WorkspaceUi.Card(body);
        AutomationSwitch(dispatch, 1, "dispatch", Automation.AssignEnabled, panel);
        var pins = WorkspaceUi.Text("");
        dispatch.AddChild(pins);
        BuildProductAssignmentDesk(dispatch);
        var hire = WorkspaceUi.Card(body);
        AutomationSwitch(hire, 2, "hire", Automation.RecruitEnabled, panel);
        var hireDescription = WorkspaceUi.Text("");
        hire.AddChild(hireDescription);
        DrawAutomationRecruit(AutomationFold(hire, "hire_settings"));

        var report = WorkspaceUi.Card(body);
        var summary = WorkspaceUi.Text("");
        report.AddChild(summary);
        var details = AutomationFold(report, "details");
        var lines = WorkspaceUi.Text("");
        details.AddChild(lines);
        var pending = WorkspaceUi.Text("");
        report.AddChild(pending);
        var tasks = WorkspaceUi.ActionButton(Loc.Tr("inbox.tasks"), ShowStudioTasks);
        report.AddChild(tasks);
        int[] displayedLayoffs = Array.Empty<int>();
        var layoffs = WorkspaceUi.ActionButton("", () =>
        {
            if (Automation.RecruitEnabled && Automation.Recruitment.AllowLayoffs && displayedLayoffs.Length > 0 &&
                displayedLayoffs.SequenceEqual(Automation.Layoffs)) ConfirmAutomationLayoffs();
        }, caution: true);
        report.AddChild(layoffs);
        void RefreshReport()
        {
            if (!panel.IsVisibleInTree()) return;
            if (teams.Visible)
            {
                if (!WorkspaceUi.HasPendingButtonPress(teams)) refreshTeams();
                return;
            }
            var month = Automation.Summary;
            string deskTarget = current.FollowStaff ? AutoText("follow_short") : AutoFormat("desk_target", current.TargetDesks);
            string tier = AutoText(current.Quality switch { AutomationQuality.Economy => "economy", AutomationQuality.High => "high", _ => "standard" });
            buildDescription.Text = AutoFormat("build_overview", deskTarget, tier);
            var recruitment = Automation.Recruitment;
            hireDescription.Text = AutoFormat("hire_overview", recruitment.TargetEmployees, recruitment.MinRank, recruitment.MaxRank);
            var commitments = AutomationRecruitingCommitments();
            var need = AutomationRecruitPreview();
            hireDescription.Text += $"\n{AutoText("hire")} {need.Count} · {U07Text("waiting")} {commitments.WaitingToStart} · {U07Text("committed")} ¥{commitments.BudgetCommitted:N0}";
            foreach (var reservation in AutomationPoachingReservations())
                hireDescription.Text += $"\n{MarketText("poach")} · {MarketDomainLabel(reservation.Key)} × {reservation.Value}";
            pins.Text = AutoFormat("pins", Automation.Pins.Count + Automation.ProductPins.Count, month.Assignments);
            summary.Text = AutoFormat("summary", month.Construction, month.Assignments, month.Arrivals);
            if (details.Visible) lines.Text = month.Actions.Count == 0 ? AutoText("empty") : string.Join("\n",
                month.Actions.Select(a => Loc.TrF(a.Key, a.Subject, a.Count, a.Cost)));
            var inbox = PendingInboxItems(InboxCategory.Automation).Select(InboxItemTitle).ToArray();
            pending.Text = inbox.Length == 0 ? AutoText("no_tasks") : AutoFormat("tasks", string.Join("\n", inbox));
            tasks.Visible = inbox.Length > 0;
            displayedLayoffs = Automation.Layoffs.ToArray();
            layoffs.Visible = Automation.RecruitEnabled && Automation.Recruitment.AllowLayoffs && displayedLayoffs.Length > 0;
            layoffs.Text = AutoFormat("confirm_layoffs", displayedLayoffs.Length);
        }
        details.VisibilityChanged += RefreshReport;
        var timer = new Timer { WaitTime = 1 };
        panel.AddChild(timer);
        timer.Timeout += RefreshReport;
        timer.Start();
        RefreshReport();
        RegisterAutomationOverviewGuide(body);
    }

    private Action BuildAutomationDefaultTeams(Container page, Action<string> workKindChanged)
    {
        var intro = WorkspaceUi.Card(page, WorkspaceUi.Soft);
        intro.AddChild(WorkspaceUi.Text(AutoText("default_teams.intro")));
        if (HasIndustryCampaign)
            intro.AddChild(WorkspaceUi.ActionButton(Loc.Tr("research_portfolio.heading"), () => ShowIndustryDesk("technology")));

        var kinds = WorkspaceUi.Actions();
        page.AddChild(kinds);
        var group = new ButtonGroup();
        string selected = DefaultTeamWorkKind.NewGame;
        var card = WorkspaceUi.Card(page, rail: WorkspaceUi.Accent);
        var title = WorkspaceUi.HintText("", AutoText("default_teams.intro"), UiTheme.Size("heading"));
        card.AddChild(title);
        var choices = WorkspaceUi.Actions();
        card.AddChild(choices);
        var priority = WorkspaceUi.Stack();
        card.AddChild(priority);
        var roster = Array.Empty<(string Id, string Name)>();
        var rows = Array.Empty<(string Id, string Text)>();
        string displayed = null;

        void Refresh()
        {
            var teams = _teamMgr.Teams;
            var ids = Automation.GetDefaultTeamIds(selected);
            var available = teams.Select(t => (Id: t.DesktopId, t.Name)).ToArray();
            bool changed = selected != displayed || !roster.SequenceEqual(available);
            if (changed)
            {
                displayed = selected;
                roster = available;
                title.Text = AutomationDefaultTeamCaption(selected);
                WorkspaceUi.Clear(choices);
                foreach (var team in roster)
                {
                    var toggle = new CheckButton { Text = team.Name, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
                        AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new(164, 36),
                        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                    Theme.StyleToggle(toggle, WorkspaceUi.Ink);
                    choices.AddChild(toggle);
                    toggle.Toggled += on =>
                    {
                        if (on != Automation.GetDefaultTeamIds(selected).Contains(team.Id))
                            Automation.ToggleDefaultTeam(selected, team.Id);
                        Refresh();
                    };
                }
            }
            var next = ids.Select(id => teams.Find(t => t.DesktopId == id)).Where(t => t != null)
                .Select(t => (Id: t.DesktopId, Text: AutoFormat("default_teams.team", t.Name, t.Members.Count,
                    t.Task == TeamTask.None ? Loc.Tr("dev.team_idle") : TeamManager.BusyTeamStatus(t)))).ToArray();
            if (!changed && rows.SequenceEqual(next)) return;
            rows = next;
            for (int i = 0; i < roster.Length; i++)
                choices.GetChild<CheckButton>(i).SetPressedNoSignal(ids.Contains(roster[i].Id));
            WorkspaceUi.Clear(priority);
            if (rows.Length == 0)
            {
                priority.AddChild(WorkspaceUi.Text(AutoText(roster.Length == 0 ? "default_teams.no_teams" : "default_teams.empty"),
                    color: WorkspaceUi.Muted));
                return;
            }
            var header = new HBoxContainer();
            priority.AddChild(header);
            var heading = WorkspaceUi.Text(AutoText("default_teams.priority"), color: WorkspaceUi.Accent);
            heading.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            header.AddChild(heading);
            header.AddChild(WorkspaceUi.ActionButton(Loc.Tr("sandbox.clear_all"), () =>
            {
                Automation.ClearDefaultTeams(selected);
                Refresh();
            }));
            for (int i = 0; i < rows.Length; i++)
            {
                var (id, text) = rows[i];
                var row = WorkspaceUi.Actions();
                priority.AddChild(row);
                var label = WorkspaceUi.Text($"{i + 1}.  {text}");
                label.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
                label.CustomMinimumSize = new(160, 0);
                label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                row.AddChild(label);
                var actions = new HBoxContainer();
                row.AddChild(actions);
                void AddAction(string symbol, string hint, bool disabled, Action click)
                {
                    var button = WorkspaceUi.ActionButton(symbol, () => { click(); Refresh(); });
                    button.TooltipText = button.AccessibilityName = hint;
                    button.Disabled = disabled;
                    actions.AddChild(button);
                }
                AddAction("↑", AutoText("default_teams.up"), i == 0, () => Automation.MoveDefaultTeam(selected, id, -1));
                AddAction("↓", AutoText("default_teams.down"), i == rows.Length - 1, () => Automation.MoveDefaultTeam(selected, id, 1));
                AddAction("×", Loc.Tr("campus.remove"), false, () => Automation.ToggleDefaultTeam(selected, id));
            }
        }
        foreach (string kind in DefaultTeamWorkKind.All)
        {
            var button = new Button { Text = AutomationDefaultTeamCaption(kind), ToggleMode = true, ButtonGroup = group,
                ButtonPressed = kind == selected, AutowrapMode = TextServer.AutowrapMode.WordSmart,
                CustomMinimumSize = new(155, 0), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            WorkspaceUi.ButtonStyle(button);
            kinds.AddChild(button);
            button.Toggled += on =>
            {
                if (!on) return;
                selected = kind;
                Refresh();
                workKindChanged(kind);
            };
        }
        return Refresh;
    }

    private void AutomationSwitch(Container card, int index, string key, bool enabled, DragPanel panel)
    {
        var toggle = AutomationToggle(card, key, enabled);
        toggle.Toggled += on =>
        {
            if (!on || index == 1 || (index == 0 ? Automation.BuildConfirmed : Automation.RecruitConfirmed))
            {
                SetAutomationEnabled(index, on);
                return;
            }
            // Keep the real and displayed switches off until this estimate is accepted.
            toggle.SetPressedNoSignal(false);
            var estimate = index == 0 ? AutomationBuildPreview() : AutomationRecruitPreview();
            string cost = estimate.Cost.HasValue ? AutoFormat("cost", estimate.Cost.Value) : AutoText("unknown_cost");
            var dialog = new ConfirmationDialog { Title = AutoText(key), Exclusive = true,
                DialogText = AutoFormat(index == 0 ? "preview_build" : "preview_hire", estimate.Count, cost),
                OkButtonText = AutoText("enable"), CancelButtonText = AutoText("cancel") };
            dialog.GetLabel().AutowrapMode = TextServer.AutowrapMode.WordSmart;
            panel.AddChild(dialog);
            dialog.Confirmed += () => { SetAutomationEnabled(index, true); toggle.SetPressedNoSignal(true); };
            dialog.VisibilityChanged += () => { if (!dialog.Visible) dialog.QueueFree(); };
            dialog.PopupCenteredClamped(new Vector2I(380, 180), .9f);
        };
    }

    private static CheckButton AutomationToggle(Container parent, string key, bool value)
    {
        var toggle = new CheckButton { Text = AutoText(key), ButtonPressed = value,
            AutowrapMode = TextServer.AutowrapMode.WordSmart };
        Theme.StyleToggle(toggle, WorkspaceUi.Ink);
        parent.AddChild(toggle);
        return toggle;
    }

    private static VBoxContainer AutomationFold(Container parent, string key)
    {
        var content = WorkspaceUi.Stack();
        var button = new Button { Text = AutoText(key), ToggleMode = true };
        WorkspaceUi.ButtonStyle(button);
        parent.AddChild(button);
        parent.AddChild(content);
        content.Hide();
        button.Toggled += expanded => content.Visible = expanded;
        return content;
    }

    private static void AutomationChoice(Container parent, string key, string[] labels, int selected, Action<int> change)
    {
        var label = AutoText(key);
        parent.AddChild(WorkspaceUi.Text(label));
        var choice = new OptionButton { AccessibilityName = label, FitToLongestItem = false,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis };
        foreach (string item in labels) choice.AddItem(item);
        choice.Select(selected);
        parent.AddChild(choice);
        choice.ItemSelected += index => change((int)index);
    }

    private static SpinBox AutomationNumber(Container parent, string key, double value, double max,
        Action<double> change, double step = 1, double min = 0)
    {
        string label = AutoText(key);
        parent.AddChild(WorkspaceUi.Text(label));
        var box = new SpinBox { AccessibilityName = label, MinValue = min, MaxValue = max, Step = step, Value = value };
        box.GetLineEdit().AccessibilityName = label;
        parent.AddChild(box);
        box.ValueChanged += change.Invoke;
        return box;
    }

    private static void AutomationBudget(Container parent, string key, double? amount, Action<double?> change)
    {
        var limited = AutomationToggle(parent, key, amount.HasValue);
        var editor = WorkspaceUi.Stack();
        parent.AddChild(editor);
        var box = AutomationNumber(editor, "budget", amount ?? 0, 9007199254740991d, value => change(value));
        editor.Visible = amount.HasValue;
        limited.Toggled += on => { editor.Visible = on; change(on ? box.Value : null); };
    }

    private static void DrawAutomationBuild(Container parent, AutomationBuildSettings rule)
    {
        var follow = AutomationToggle(parent, "follow", rule.FollowStaff);
        var fixedTarget = WorkspaceUi.Stack();
        parent.AddChild(fixedTarget);
        AutomationNumber(fixedTarget, "desks", rule.TargetDesks, int.MaxValue, v => rule.TargetDesks = (int)v);
        fixedTarget.Visible = !rule.FollowStaff;
        follow.Toggled += on => { rule.FollowStaff = on; fixedTarget.Visible = !on; };
        parent.AddChild(WorkspaceUi.Text(AutoText("facilities")));
        var presets = WorkspaceUi.Actions();
        parent.AddChild(presets);
        var ratios = WorkspaceUi.Stack();
        parent.AddChild(ratios);
        void DrawRatios()
        {
            WorkspaceUi.Clear(ratios);
            var r = rule.Facilities;
            AutomationNumber(ratios, "meeting", r.Meeting, int.MaxValue, v => r.Meeting = v, .01);
            AutomationNumber(ratios, "break", r.Break, int.MaxValue, v => r.Break = v, .01);
            AutomationNumber(ratios, "server", r.Server, int.MaxValue, v => r.Server = v, .01);
            AutomationNumber(ratios, "lab", r.Lab, int.MaxValue, v => r.Lab = v, .01);
        }
        foreach (var (template, key) in new[] { (AutomationTemplate.Economy, "economy"),
            (AutomationTemplate.Standard, "standard"), (AutomationTemplate.Comfort, "comfort") })
            presets.AddChild(WorkspaceUi.ActionButton(AutoText(key), () =>
            { rule.Facilities = AutomationFacilityRatios.For(template); DrawRatios(); }));
        DrawRatios();
        AutomationChoice(parent, "quality", new[] { AutoText("economy"), AutoText("standard"), AutoText("high") },
            (int)rule.Quality, v => rule.Quality = (AutomationQuality)v);
        AutomationBudget(parent, "build_cap", rule.Budget, v => rule.Budget = v);
        AutomationChoice(parent, "expand", new[] { AutoText("vacancies"), AutoText("shortage"), AutoText("never") },
            (int)rule.Expansion, v => rule.Expansion = (AutomationExpansion)v);
    }

    private void DrawAutomationRecruit(Container parent)
    {
        var rule = Automation.Recruitment;
        AutomationNumber(parent, "staff", rule.TargetEmployees, int.MaxValue, v => rule.TargetEmployees = (int)v);
        var label = WorkspaceUi.Text("");
        parent.AddChild(label);
        var quality = new HSlider { MinValue = 0, MaxValue = 100, Step = 1, Value = rule.Quality,
            AccessibilityName = AutoText("hire_quality") };
        parent.AddChild(quality);
        void DescribeQuality(int value)
        {
            label.Text = AutoFormat("range", value, rule.MinRank, rule.MaxRank);
        }
        DescribeQuality(rule.Quality);
        quality.ValueChanged += v => { rule.Quality = (int)v; DescribeQuality(rule.Quality); };
        AutomationNumber(parent, "wage", rule.WageLimitPercent, 200, v => rule.WageLimitPercent = (int)v, min: 100);
        AutomationToggle(parent, "layoffs", rule.AllowLayoffs).Toggled += on => rule.AllowLayoffs = on;
        AutomationBudget(parent, "hire_cap", rule.Budget, v => rule.Budget = v);
        AutomationToggle(parent, "poaching", rule.AllowPoaching).Toggled += on => rule.AllowPoaching = on;
    }
}
