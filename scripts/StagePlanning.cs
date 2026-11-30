using Godot;
using System;
using System.Linq;

public enum PlanTarget { Marketing, FinalDevelopment, Polish }

public sealed class ProjectStagePlan
{
    public PlanTarget Target { get; set; }
    public int WorkDone { get; set; }
    // 0 is unassigned, -1 is the contractor. Staff IDs start at 1.
    public int PlannerId { get; set; }
    internal string Title => Loc.Tr(Target switch {
        PlanTarget.Marketing => "stage_plan.marketing", PlanTarget.FinalDevelopment => "stage_plan.final_dev", _ => "stage_plan.polish"
    });
}

public partial class GameProject
{
    public ProjectStagePlan StagePlan { get; set; }
}

public partial class GameDevManager
{
    internal static int PlanningWork(GameProject p) => 36 + (int)Math.Round(Math.Clamp(p.Scale, 0f, 1f) * 48);
    internal static int PlannerSkill(Employee e) => Math.Clamp(1 + (e.GetSkillLevel(SkillType.Program) + e.GetSkillLevel(SkillType.Art)) / 3
        + Math.Min(2, e.ProjectsCompleted / 3) + (e.Trait is EmployeeTrait.Mentor or EmployeeTrait.Genius ? 1 : 0), 1, 5);
    private static int PlanningRate(Employee e) => e == null ? 12 : 2 + 2 * PlannerSkill(e);
    internal static int PlanningDays(GameProject p, Employee e) => (int)Math.Ceiling((PlanningWork(p) - p.StagePlan.WorkDone) / (double)PlanningRate(e));
    internal static int PlanningFee(GameProject p) => (PlanningWork(p) - p.StagePlan.WorkDone) * 300;

    internal bool CanPlan(GameProject p, Employee e) => e != null && WorkingThisMonth(e) &&
        Services.EmployeeManager.Employees.Contains(e) &&
        !Projects.Any(other => other != p && other.StagePlan?.PlannerId == e.Id && other.StagePlan.WorkDone < PlanningWork(other)) &&
        !Services.TeamManager.Teams.Any(t => t.Members.Contains(e) && t.Task != TeamTask.None && t.CurrentProject != p);

    private void RequestStagePlan(GameProject p, PlanTarget target)
    {
        if (p.StagePlan is { } existing)
        {
            if (existing.Target == target && existing.WorkDone >= PlanningWork(p)) CompleteStagePlan(p, target);
            return;
        }
        p.StagePlan = new() { Target = target };
        p.DevLog.Add(Loc.TrF("stage_plan.needed", p.StagePlan.Title));
        _gm.ShowToast(p.Name, Loc.TrF("stage_plan.needed", p.StagePlan.Title), Theme.AccentDark);
        _gm.MarkHUDDirty();
    }

    internal bool AssignStagePlanner(GameProject p, ProjectStagePlan quote, Employee employee)
    {
        if (quote == null || p?.StagePlan != quote || quote.PlannerId != 0 || p.IsReleased || !Projects.Contains(p)) return false;
        if (employee != null && !CanPlan(p, employee)) return false;
        quote.PlannerId = employee?.Id ?? -1;
        if (employee == null)
        {
            int fee = PlanningFee(p);
            if (!_res.SpendMoney(fee, "stage_planning", p.Name)) { quote.PlannerId = 0; return false; }
            p.DevelopmentCost += fee;
            p.RecordExternalDevelopment();
        }
        _gm.MarkHUDDirty();
        return true;
    }

    internal void AdvanceStagePlanningDay()
    {
        foreach (var proj in Projects)
        {
            if (proj.IsReleased || proj.StagePlan is not { PlannerId: not 0 } plan) continue;
            if (plan.WorkDone >= PlanningWork(proj)) continue;
            Employee employee = null;
            if (plan.PlannerId > 0)
            {
                employee = Services.EmployeeManager.Employees.Find(e => e.Id == plan.PlannerId);
                if (!CanPlan(proj, employee)) { plan.PlannerId = 0; _gm.MarkHUDDirty(); continue; }
                if (!employee.IsFounder) proj.RecordExternalDevelopment();
            }
            plan.WorkDone += PlanningRate(employee);
            if (plan.WorkDone < PlanningWork(proj)) continue;
            plan.WorkDone = PlanningWork(proj);
            proj.DevLog.Add(Loc.TrF("stage_plan.done", plan.Title));
            // A refactor or playtest can reopen production work after planning was booked.
            if ((plan.Target == PlanTarget.Marketing && proj.DevProgress < .9f) || (plan.Target == PlanTarget.Polish && proj.DevProgress < 1f))
                continue;
            CompleteStagePlan(proj, plan.Target);
        }
    }

    private void CompleteStagePlan(GameProject proj, PlanTarget target)
    {
        proj.StagePlan = null;

        if (target == PlanTarget.Marketing)
        {
            proj.MarketingSprintStarted = true;
            proj.MarketingSprintMonths = 3 + Random.Shared.Next(3); // 3~5个月
            proj.MarketingSprintSpent = 0;
            proj.MarketingHype = 10f; // 基础期待值
            proj.Phase = DevPhase.Marketing;
            proj.DevLog.Add(Loc.TrF("dev.marketing_start", proj.MarketingSprintMonths));

            proj.MarketingStartMonth = _gm.GameMonth;
        }
        else if (target == PlanTarget.FinalDevelopment)
        {
            proj.Phase = DevPhase.Developing;
            proj.DevProgress = 0.9f; // 从90%继续
            proj.DevLog.Add(Loc.TrF("dev.marketing_done", proj.MarketingHype));
        }
        else
        {
            proj.DevProgress = 1f;
            proj.Phase = DevPhase.Polishing;
            proj.DevLog.Add(PlaytestText.Get("built", proj.MonthsSpent, proj.BugCount));
            _gm.GetNodeOrNull<TutorialManager>("TutorialManager")?.NotifyAction("project_polishing");
            // 释放团队，打磨不需要团队驻留
            var team = Services.TeamManager.Teams.Find(t => t.CurrentProject == proj);
            if (team != null)
            {
                if (team.Task == TeamTask.DevelopGame) team.Task = TeamTask.None;
                team.CurrentProject = null;
            }

            _gm.ShowPopup(Loc.Tr("dev.complete_title"), Loc.TrF("dev.complete_msg", proj.Name, proj.MonthsSpent, proj.BugCount, proj.BaseProgramScore, proj.BaseArtScore), new Color(0.3f, 0.8f, 0.3f));
        }
        _gm.MarkHUDDirty();
    }
}

public partial class GameDevPopup
{
    private void RenderStagePlan(GameProject project)
    {
        var plan = project.StagePlan;
        var card = WorkspaceUi.Card(_content, rail: WorkspaceUi.Accent);
        WorkspaceUi.Heading(card, plan.Title, Loc.Tr("stage_plan.hint"));
        var status = WorkspaceUi.Text("", 14);
        card.AddChild(status);
        var progress = WorkspaceUi.Progress(0);
        card.AddChild(progress);
        var staff = new OptionButton { Name = "StagePlanner", FitToLongestItem = false };
        Theme.StyleOptionButton(staff);
        card.AddChild(staff);
        var outsource = WorkspaceUi.ActionButton("", () => {
            _devMgr.AssignStagePlanner(project, plan, null);
            RenderStep3_Status();
        });
        outsource.Name = "OutsourceStagePlan";
        card.AddChild(outsource);
        var lastRoster = Array.Empty<(int id, string name, int skill)>();
        int quotedWork = -1;
        void Refresh()
        {
            if (project.StagePlan != plan || plan.PlannerId != 0)
            {
                staff.Hide(); outsource.Hide();
                if (project.StagePlan != plan) return;
                var owner = Staff.Employees.Find(e => e.Id == plan.PlannerId);
                string name = plan.PlannerId < 0 ? Loc.Tr("stage_plan.contractor") : Loc.DisplayName(owner?.Name ?? "");
                status.Text = plan.WorkDone >= GameDevManager.PlanningWork(project) ? Loc.Tr("stage_plan.wait_build") :
                    Loc.TrF("stage_plan.eta", name, GameDevManager.PlanningDays(project, owner));
            }
            else
            {
                staff.Show(); outsource.Show();
                var roster = Staff.Employees.Where(e => _devMgr.CanPlan(project, e)).OrderByDescending(GameDevManager.PlannerSkill)
                    .ThenBy(e => e.Id).Select(e => (id: e.Id, name: Loc.DisplayName(e.Name), skill: GameDevManager.PlannerSkill(e))).ToArray();
                status.Text = Loc.Tr(roster.Length == 0 ? "stage_plan.no_staff" : "stage_plan.skill_hint");
                if (!staff.GetPopup().Visible && (staff.ItemCount == 0 || !roster.SequenceEqual(lastRoster) || quotedWork != plan.WorkDone))
                {
                    staff.Clear();
                    staff.AddItem(Loc.Tr("stage_plan.assign"));
                    foreach (var (id, name, skill) in roster)
                    {
                        var employee = Staff.Employees.Find(e => e.Id == id);
                        staff.AddItem(Loc.TrF("stage_plan.candidate", name, skill, GameDevManager.PlanningDays(project, employee)), id);
                    }
                    staff.Select(0);
                    lastRoster = roster;
                    quotedWork = plan.WorkDone;
                }
                staff.Disabled = roster.Length == 0;
                int fee = GameDevManager.PlanningFee(project);
                outsource.Text = Loc.TrF("stage_plan.outsource", fee, GameDevManager.PlanningDays(project, null));
                outsource.Disabled = _res.Money < fee;
            }
            progress.Value = (double)plan.WorkDone / GameDevManager.PlanningWork(project) * 100;
        }
        staff.ItemSelected += index => {
            if (index > 0 && Staff.Employees.Find(e => e.Id == staff.GetItemId((int)index)) is { } e)
                _devMgr.AssignStagePlanner(project, plan, e);
            Refresh();
        };
        Refresh();
        var timer = new Timer { WaitTime = .35, Autostart = true };
        timer.Timeout += Refresh;
        card.AddChild(timer);
    }
}
