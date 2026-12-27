using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

public partial class GameManager
{
    internal static string TeamResearchLabel => Loc.Tr("ui.research_btn");
    internal bool CanOrderTeamResearch => !HasIndustryCampaign && !_gameOver && !_closingMonth && !ModDecisionReadOnly;
    internal bool OwnsResearchTeam(Team team) => _teamMgr.Teams.Contains(team);
    internal Team FindResearchTeam(string id) => _teamMgr.Teams.FirstOrDefault(team => team.DesktopId == id);

    internal void OpenTeamResearchFromDevMenu() => OpenDeskChild(ShowTeamResearchDesk, () => {
        _openPopup = new DevMenu(this);
        _openPopup.Show();
    });

    internal void ShowTeamResearchDesk() => OpenResearchTree();

    private void ShowResearchOrders()
    {
        if (!EraShowsApp("research")) return;
        var panel = MakeWorkspaceWindow(TeamResearchLabel, new(850, 590), new(390, 270));
        panel.Name = "TeamResearchDesk";
        var scroll = AddScroll(panel);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        var body = WorkspaceUi.Stack();
        scroll.AddChild(body);
        if (HasIndustryCampaign)
        {
            BuildResearchPortfolioDesk(body);
            return;
        }
        RegisterLesson(panel, "research", "tut.window.research");
        string selectedTech = null;
        string selectedTeam = null;
        string draftBudget = null;
        int displayedMonth = -1;
        void Render()
        {
            displayedMonth = GameMonth;
            WorkspaceUi.Clear(body);
            WorkspaceUi.Heading(body, Loc.Tr("research_portfolio.heading"));
            var active = _techMgr.TeamResearchOrders.ToArray();
            if (active.Length == 0) body.AddChild(WorkspaceUi.Text(Loc.Tr("ui.no_research")));
            foreach (var order in active)
            {
                if (FindResearchTeam(order.TeamId) is not { } team || !TechTreeData.AllTech.TryGetValue(order.TechId, out var info)) continue;
                var card = WorkspaceUi.Card(body);
                double progress = _techMgr.ResearchProgress.GetValueOrDefault(info.Id) / Math.Max(1d, info.RequiredManMonths);
                WorkspaceUi.Heading(card, Loc.TrF("status.researching", info.Name), $"{team.Name} · {progress:P1} · ¥{order.Budget:N0}");
                card.AddChild(WorkspaceUi.Progress(progress));
                var cancel = WorkspaceUi.ActionButton(Loc.Tr("ui.cancel"), () => {
                    _techMgr.CancelResearch(order.TechId);
                    Render();
                });
                cancel.Disabled = !CanOrderTeamResearch;
                card.AddChild(cancel);
            }

            var picker = WorkspaceUi.Card(body);
            var candidates = Enum.GetValues<TechBranch>().SelectMany(_techMgr.GetAvailableTech)
                .Where(info => info.RequiredManMonths > 0 && !active.Any(order => order.TechId == info.Id))
                .OrderBy(info => info.Branch).ThenBy(info => info.Level).ThenBy(info => info.Id, StringComparer.Ordinal).ToArray();
            if (candidates.Length == 0) return;
            var target = new OptionButton { Name = "TeamResearchTarget", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            foreach (var info in candidates) target.AddItem(info.Name);
            picker.AddChild(target);
            int targetIndex = Array.FindIndex(candidates, info => info.Id == selectedTech);
            target.Select(Math.Max(0, targetIndex));
            var details = WorkspaceUi.Stack();
            picker.AddChild(details);

            void TargetChanged(int index)
            {
                if (index < 0 || index >= candidates.Length) return;
                WorkspaceUi.Clear(details);
                var info = candidates[index];
                if (selectedTech != info.Id) draftBudget = null;
                selectedTech = info.Id;
                string skills = $"{info.PrimarySkill.Name()} {info.PrimarySkillLevel}";
                if (info.SecondarySkill is SkillType secondary) skills += $" / {secondary.Name()} {info.SecondarySkillLevel}";
                double progress = _techMgr.ResearchProgress.GetValueOrDefault(info.Id) / (double)info.RequiredManMonths;
                WorkspaceUi.Heading(details, info.Name, $"{skills} · {progress:P1}");
                if (!string.IsNullOrWhiteSpace(info.TagDescription)) details.AddChild(WorkspaceUi.Text(info.TagDescription));
                var teams = _teamMgr.Teams.Where(team => _techMgr.CanResearch(info.Id, team)).ToArray();
                if (teams.Length == 0)
                {
                    details.AddChild(WorkspaceUi.Text(Loc.Tr("research_portfolio.no_active_lead")));
                    return;
                }
                details.AddChild(WorkspaceUi.HintText(Loc.Tr("dev.assign_team"), Loc.Tr("manual.teams.purpose")));
                var teamPicker = new OptionButton { Name = "TeamResearchTeam", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                foreach (var team in teams) teamPicker.AddItem(team.Name);
                details.AddChild(teamPicker);
                teamPicker.Select(Math.Max(0, Array.FindIndex(teams, team => team.DesktopId == selectedTeam)));
                details.AddChild(WorkspaceUi.HintText(Loc.Tr("research_portfolio.monthly_amount"), Loc.Tr("tut.window.research.body")));
                var budget = new LineEdit { Name = "TeamResearchBudget", SelectAllOnFocus = true };
                details.AddChild(budget);
                var feedback = WorkspaceUi.Text("", color: WorkspaceUi.Warn);
                var start = WorkspaceUi.ActionButton(Loc.Tr("ui.research_btn"), () => {
                    if (long.TryParse(budget.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long amount) &&
                        teamPicker.Selected >= 0 && _techMgr.StartResearch(info.Id, teams[teamPicker.Selected], amount)) Render();
                    else feedback.Text = Loc.Tr("research_portfolio.invalid_plan");
                }, primary: true);
                start.Name = "StartTeamResearch";
                details.AddChild(start);
                details.AddChild(feedback);
                void SelectTeam(int teamIndex)
                {
                    if (selectedTeam != teams[teamIndex].DesktopId) draftBudget = null;
                    selectedTeam = teams[teamIndex].DesktopId;
                    budget.Text = draftBudget ?? TechManager.DefaultTeamResearchBudget(teams[teamIndex]).ToString(CultureInfo.InvariantCulture);
                }
                budget.TextChanged += text => draftBudget = text;
                teamPicker.ItemSelected += value => SelectTeam((int)value);
                SelectTeam(teamPicker.Selected);
            }
            target.ItemSelected += index => TargetChanged((int)index);
            TargetChanged(target.Selected);
        }
        Render();
        var refresh = new Timer { WaitTime = .4, Autostart = true };
        panel.AddChild(refresh);
        refresh.Timeout += () => {
            if (displayedMonth != GameMonth && IsTopManagementPanel(panel) && !WorkspaceUi.HasPendingButtonPress(body) &&
                panel.GetViewport().GuiGetFocusOwner() is not LineEdit) Render();
        };
    }
}
