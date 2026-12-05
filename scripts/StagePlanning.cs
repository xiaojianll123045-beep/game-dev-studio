using Godot;
using System;
using System.Linq;

public enum PlanTarget { Marketing, FinalDevelopment, Polish, Concept }

public sealed class ProjectStagePlan
{
    public PlanTarget Target { get; set; }
    public int WorkDone { get; set; }
    // Each unit of completed concept work carries the level of the person who did it.
    public float? EarnedFunWork { get; set; }
    public int ConceptQualityWork { get; set; }
    // 0 is unassigned, -1 is the contractor. Staff IDs start at 1.
    public int PlannerId { get; set; }
    // The tentative choice survives roster and window refreshes until the player confirms it.
    public int CandidateId { get; set; }
    internal string Title => Loc.Tr(Target switch {
        PlanTarget.Concept => "stage_plan.concept", PlanTarget.Marketing => "stage_plan.marketing", PlanTarget.FinalDevelopment => "stage_plan.final_dev", _ => "stage_plan.polish"
    });
}

public partial class GameProject
{
    public ProjectStagePlan StagePlan { get; set; }
    public float ConceptFunBonus { get; set; }
    public int ConceptApprovedDay { get; set; }
    public float ProductionFunEarned { get; set; }
    internal const float ProductionFunLimit = 4f;
    internal float EffectiveGameplayScore => Mathf.Min(MaxScore, GameplayScore + (StagePlan?.Target == PlanTarget.Concept
        ? GameDevManager.ConceptFunEarned(this) : ConceptFunBonus));

    internal float PreviewGameplayGain(float points)
    {
        if (points <= 0 || IsReleased || (ConceptFunBonus <= 0 && Phase != DevPhase.ConceptPlanning)) return points;
        if (Phase == DevPhase.ConceptPlanning) return 0;
        return Math.Max(0, Math.Min(points * .15f, Math.Min(ProductionFunLimit - ProductionFunEarned, MaxScore - EffectiveGameplayScore)));
    }

    internal float AdjustGameplay(float points)
    {
        float before = GameplayScore;
        GameplayScore += PreviewGameplayGain(points);
        float change = GameplayScore - before;
        if (ConceptFunBonus > 0 && !IsReleased && change > 0) ProductionFunEarned += change;
        return change;
    }
}

public partial class GameDevManager
{
    internal static int PlanningWork(GameProject p) => p.StagePlan?.Target == PlanTarget.Concept
        ? 24 + (int)Math.Round(Math.Clamp(p.Scale, 0f, 1f) * 24)
        : 36 + (int)Math.Round(Math.Clamp(p.Scale, 0f, 1f) * 48);

    private static Team ProductionTeam(GameProject p) => Services.TeamManager.Teams.Find(t => t.CurrentProject == p);

    internal static int PlannerSkill(GameProject p, Employee e)
    {
        if (p.StagePlan?.Target == PlanTarget.Concept)
            return e?.PlanningLevel ?? 5;
        if (e == null) return 5;
        if (e.PlanningLevel > 0) return (e.PlanningLevel + 1) / 2;
        return Math.Clamp(1 + (e.GetSkillLevel(SkillType.Program) + e.GetSkillLevel(SkillType.Art)) / 6
            + Math.Min(2, e.ProjectsCompleted / 3) + (e.Trait is EmployeeTrait.Mentor or EmployeeTrait.Genius ? 1 : 0), 1, 5);
    }

    private static int PlanningRate(GameProject p, Employee e) => p.StagePlan?.Target == PlanTarget.Concept
        ? 4 + (int)Math.Round(.8f * ConceptLevel(e)) : 2 + 2 * PlannerSkill(p, e);
    private static float ConceptLevel(Employee e) => e == null ? 5 : e.PlanningLevel * ProjectLeads.Energy(e);
    private static float EarnedWork(ProjectStagePlan plan) => plan.EarnedFunWork ?? 6f * (plan.ConceptQualityWork + plan.WorkDone);
    internal static int PlanningDays(GameProject p, Employee e) => (int)Math.Ceiling((PlanningWork(p) - p.StagePlan.WorkDone) / (double)PlanningRate(p, e));
    internal static float ConceptFunEarned(GameProject p) => EarnedWork(p.StagePlan) / PlanningWork(p);
    internal static float ConceptFunQuote(GameProject p, Employee e) => ConceptFunEarned(p) +
        (12f + 2.4f * ConceptLevel(e)) * (PlanningWork(p) - p.StagePlan.WorkDone) / PlanningWork(p);
    internal static int PlanningFee(GameProject p) => (PlanningWork(p) - p.StagePlan.WorkDone) * 300;

    internal bool CanPlan(GameProject p, Employee e) => e != null && WorkingThisMonth(e) &&
        Services.EmployeeManager.Employees.Contains(e) &&
        (p.StagePlan?.Target != PlanTarget.Concept || ProductionTeam(p)?.Members.Contains(e) == true) &&
        !Projects.Any(other => other != p && other.StagePlan?.PlannerId == e.Id && other.StagePlan.WorkDone < PlanningWork(other)) &&
        !Services.TeamManager.Teams.Any(t => t.Members.Contains(e) && t.Task != TeamTask.None && t.CurrentProject != p);

    internal bool AvailableForPlanning(GameProject p, Employee employee) => CanPlan(p, employee) && employee.SickDays == 0 && !Services.TeamManager.IsOnTeamVacation(employee);

    private void RequestStagePlan(GameProject p, PlanTarget target, Employee preferred = null)
    {
        if (p.StagePlan is { } existing)
        {
            if (existing.Target == target && existing.WorkDone >= PlanningWork(p)) CompleteStagePlan(p, target);
            return;
        }
        p.StagePlan = new() { Target = target };
        string message = preferred != null && AssignStagePlanner(p, p.StagePlan, preferred)
            ? Loc.TrF("stage_plan.started", p.StagePlan.Title, preferred.DisplayName)
            : Loc.TrF("stage_plan.needed", p.StagePlan.Title);
        p.DevLog.Add(message);
        _gm.ShowToast(p.Name, message, Theme.AccentDark);
        _gm.MarkHUDDirty();
    }

    internal bool AssignStagePlanner(GameProject p, ProjectStagePlan quote, Employee employee)
    {
        if (quote == null || p?.StagePlan != quote || quote.PlannerId != 0 || p.IsReleased || !Projects.Contains(p)) return false;
        if (employee != null && !AvailableForPlanning(p, employee)) return false;
        quote.PlannerId = employee?.Id ?? -1;
        if (employee == null)
        {
            int fee = PlanningFee(p);
            if (!_res.SpendMoney(fee, "stage_planning", p.Name)) { quote.PlannerId = 0; return false; }
            p.DevelopmentCost += fee;
            p.RecordExternalDevelopment();
        }
        quote.CandidateId = 0;
        _gm.MarkHUDDirty();
        return true;
    }

    internal bool UnassignConceptPlanner(GameProject project, ProjectStagePlan plan)
    {
        if (project.StagePlan != plan || plan.Target != PlanTarget.Concept || plan.PlannerId <= 0) return false;
        plan.PlannerId = 0;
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
                if (employee.SickDays > 0 || Services.TeamManager.IsOnTeamVacation(employee)) continue;
                if (!employee.IsFounder) proj.RecordExternalDevelopment();
            }
            int work = Math.Min(PlanningWork(proj) - plan.WorkDone, PlanningRate(proj, employee));
            if (plan.Target == PlanTarget.Concept) plan.EarnedFunWork = EarnedWork(plan) + work * (12f + 2.4f * ConceptLevel(employee));
            plan.WorkDone += work;
            if (plan.WorkDone < PlanningWork(proj)) continue;
            proj.DevLog.Add(Loc.TrF("stage_plan.done", plan.Title));
            // A refactor or playtest can reopen production work after planning was booked.
            if ((plan.Target == PlanTarget.Marketing && proj.DevProgress < .9f) || (plan.Target == PlanTarget.Polish && proj.DevProgress < 1f))
                continue;
            CompleteStagePlan(proj, plan.Target);
        }
    }

    private void CompleteStagePlan(GameProject proj, PlanTarget target)
    {
        if (target == PlanTarget.Concept)
        {
            proj.ConceptFunBonus = ConceptFunEarned(proj);
            proj.StagePlan = null;
            proj.ConceptApprovedDay = _gm.SettledBusinessDays;
            proj.DevLog.Add(Loc.TrF("stage_plan.fun_awarded", proj.ConceptFunBonus));
            BeginProduction(proj);
            _gm.MarkHUDDirty();
            return;
        }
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
            proj.DevProgress = Mathf.Max(proj.DevProgress, 0.9f);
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
        bool concept = plan.Target == PlanTarget.Concept;
        WorkspaceUi.Heading(card, plan.Title, Loc.Tr(concept ? "stage_plan.concept_hint" : "stage_plan.hint"));
        var status = WorkspaceUi.Text("", 14);
        card.AddChild(status);
        var progress = WorkspaceUi.Progress(0);
        card.AddChild(progress);
        var staff = new OptionButton { Name = "StagePlanner", FitToLongestItem = false };
        GameManager.StyleBusinessPicker(staff);
        WorkspaceUi.ButtonStyle(staff);
        staff.AddThemeFontSizeOverride("font_size", 13);
        card.AddChild(staff);
        var lastRoster = Array.Empty<(int id, string name, int skill, bool available)>();
        int quotedWork = -1;
        Button assign = null, outsource = null, reassign = null;
        assign = WorkspaceUi.ActionButton(Loc.Tr("stage_plan.assign_staff"), () => {
            if (staff.Selected > 0 && staff.GetSelectedId() == plan.CandidateId &&
                Staff.Employees.Find(e => e.Id == plan.CandidateId) is { } employee)
                _devMgr.AssignStagePlanner(project, plan, employee);
            Refresh();
        }, primary: true);
        assign.Name = "AssignStagePlan";
        card.AddChild(assign);
        outsource = WorkspaceUi.ActionButton("", () => {
            _devMgr.AssignStagePlanner(project, plan, null);
            Refresh();
        });
        outsource.Name = "OutsourceStagePlan";
        card.AddChild(outsource);
        if (concept)
        {
            reassign = WorkspaceUi.ActionButton(Loc.Tr("stage_plan.reassign"), () => {
                _devMgr.UnassignConceptPlanner(project, plan);
                Refresh();
            });
            card.AddChild(reassign);
        }

        void Refresh()
        {
            if (reassign != null) reassign.Visible = project.StagePlan == plan && plan.PlannerId > 0;
            if (project.StagePlan != plan || plan.PlannerId != 0)
            {
                staff.Hide(); assign.Hide(); outsource.Hide();
                if (project.StagePlan != plan) return;
                var owner = Staff.Employees.Find(e => e.Id == plan.PlannerId);
                string name = plan.PlannerId < 0 ? Loc.Tr("stage_plan.contractor") : (owner?.DisplayName ?? "");
                status.Text = plan.WorkDone >= GameDevManager.PlanningWork(project) ? Loc.Tr("stage_plan.wait_build") :
                    Loc.TrF("stage_plan.eta", name, GameDevManager.PlanningDays(project, owner));
                if (owner != null && (owner.SickDays > 0 || _teamMgr.IsOnTeamVacation(owner))) status.Text = Loc.TrF("stage_plan.on_leave", name);
                if (concept) status.Text += "\n" + Loc.TrF("stage_plan.fun_quote", GameDevManager.ConceptFunQuote(project, owner));
            }
            else
            {
                staff.Show(); assign.Show(); outsource.Show();
                var roster = Staff.Employees.Select(e => (employee: e, available: _devMgr.AvailableForPlanning(project, e)))
                    .Where(row => row.available || row.employee.Id == plan.CandidateId)
                    .Select(row => (id: row.employee.Id, name: row.employee.DisplayName, skill: GameDevManager.PlannerSkill(project, row.employee), row.available))
                    .OrderByDescending(row => row.skill).ThenBy(row => row.id).ToArray();
                var candidate = roster.FirstOrDefault(row => row.id == plan.CandidateId);
                plan.CandidateId = candidate.id;
                status.Text = candidate.id > 0 && !candidate.available ? Loc.TrF("stage_plan.unavailable", candidate.name) :
                    Loc.Tr(roster.Length == 0 ? "stage_plan.no_staff" : concept ? "stage_plan.concept_staff" : "stage_plan.skill_hint");
                if (concept && candidate.available)
                    status.Text += "\n" + Loc.TrF("stage_plan.fun_quote", GameDevManager.ConceptFunQuote(project, Staff.Employees.Find(e => e.Id == candidate.id)));
                if (!staff.GetPopup().Visible && (staff.ItemCount == 0 || !roster.SequenceEqual(lastRoster) || quotedWork != plan.WorkDone))
                {
                    staff.Clear();
                    staff.AddItem(Loc.Tr("stage_plan.assign"), 0);
                    foreach (var (id, name, skill, available) in roster)
                    {
                        var employee = Staff.Employees.Find(e => e.Id == id);
                        staff.AddItem(available ? Loc.TrF("stage_plan.candidate", name, skill, GameDevManager.PlanningDays(project, employee)) : name, id);
                        staff.SetItemDisabled(staff.ItemCount - 1, !available);
                    }
                    lastRoster = roster;
                    quotedWork = plan.WorkDone;
                }
                if (!staff.GetPopup().Visible && staff.GetSelectedId() != candidate.id) staff.Select(staff.GetItemIndex(candidate.id));
                staff.TooltipText = staff.Text;
                staff.Disabled = roster.Length == 0;
                assign.Disabled = !candidate.available || staff.GetSelectedId() != candidate.id;
                int fee = GameDevManager.PlanningFee(project);
                outsource.Text = Loc.TrF("stage_plan.outsource", fee, GameDevManager.PlanningDays(project, null));
                if (concept) outsource.Text += " · " + Loc.TrF("stage_plan.fun_quote", GameDevManager.ConceptFunQuote(project, null));
                outsource.Disabled = _res.Money < fee;
            }
            if (concept && project.StagePlan == plan)
                status.Text += "\n" + Loc.TrF("stage_plan.fun_progress", project.EffectiveGameplayScore, GameDevManager.ConceptFunEarned(project));
            progress.Value = (double)plan.WorkDone / GameDevManager.PlanningWork(project) * 100;
        }
        staff.ItemSelected += index => {
            if (project.StagePlan != plan || plan.PlannerId != 0) return;
            plan.CandidateId = staff.GetItemId((int)index);
            Refresh();
        };
        Refresh();
        var timer = new Timer { WaitTime = .35, Autostart = true };
        timer.Timeout += Refresh;
        card.AddChild(timer);
    }
}
