using Godot;
using System;
using System.Linq;
using System.Text.Json;

public enum PlanTarget { Marketing, FinalDevelopment, Polish, Concept }

public sealed class ProjectStagePlan
{
    public PlanTarget Target { get; set; }
    public int WorkDone { get; set; }
    public double WorkCredit { get; set; }
    public int ContractorThroughDay { get; set; }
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
    internal float ProductionFunLimit
    {
        get
        {
            var rules = ProjectReleaseRules.Settings;
            float remaining = Math.Max(0, EstimatedMonths - MonthsSpent);
            // Completed production keeps its share of the schedule allowance. Waiting alone does not earn it.
            float completed = Math.Min(Math.Max(0, MonthsSpent), Math.Clamp(DevProgress, 0, 1) * Math.Max(0, EstimatedMonths));
            float potential = rules.ProductionFunBaselineCap + (remaining + completed) * rules.ProductionFunPerRemainingMonth *
                ProductionTeamGrades.Allowance(GameDevManager.ProductionTeam(this));
            return Math.Max(ProductionFunEarned, potential);
        }
    }

    private float ProductionExpertise => Services.GameDevManager?.ProductionGameplayExpertise(this) ?? 0;
    internal float EffectiveGameplayScore => Mathf.Min(MaxScore, GameplayScore + (StagePlan?.Target == PlanTarget.Concept
        ? GameDevManager.ConceptFunEarned(this) : ConceptFunBonus));

    internal float PreviewGameplayGain(float points)
    {
        if (points <= 0 || IsReleased || (ConceptFunBonus <= 0 && Phase != DevPhase.ConceptPlanning)) return points;
        if (Phase == DevPhase.ConceptPlanning) return 0;
        var rules = ProjectReleaseRules.Settings;
        float yield = rules.ProductionFunBaseYield + rules.ProductionFunExpertYield * ProductionExpertise;
        return Math.Max(0, Math.Min(points * yield, Math.Min(ProductionFunLimit - ProductionFunEarned, MaxScore - EffectiveGameplayScore)));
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

internal static class ProductionTeamGrades
{
    internal enum Grade { Unassigned, Bronze, Silver, Gold }

    private sealed record Rules(float SilverMinimum, float GoldMinimum, float BronzeAllowance, float SilverAllowance, float GoldAllowance);
    private static readonly Rules Settings = Load();

    private static Rules Load()
    {
        using var data = JsonDocument.Parse(FileAccess.GetFileAsString("res://assets/project_release_rules.json"));
        return data.RootElement.GetProperty("ProductionTeamGrades").Deserialize<Rules>()
            ?? throw new JsonException("Invalid production team grades");
    }

    internal static Grade Of(Team team)
    {
        if (team == null || team.Members.Count == 0) return Grade.Unassigned;
        // Rate the roster by each member's strongest trained discipline, independently of work speed.
        double skill = team.Members.Average(member => member.GetHighestLevel());
        return skill >= Settings.GoldMinimum ? Grade.Gold : skill >= Settings.SilverMinimum ? Grade.Silver : Grade.Bronze;
    }

    internal static float Allowance(Team team) => Of(team) switch
    {
        Grade.Gold => Settings.GoldAllowance,
        Grade.Silver => Settings.SilverAllowance,
        Grade.Bronze => Settings.BronzeAllowance,
        _ => 0
    };
}

public partial class GameDevManager
{
    internal const int MarketingSprintMinimum = 3, MarketingSprintMaximum = 5;

    internal static int PlanningWork(GameProject p) => PlanningWork(p.Scale, p.StagePlan?.Target);
    private static int PlanningWork(float scale, PlanTarget? target) => target == PlanTarget.Concept
        ? 24 + (int)Math.Round(Math.Clamp(scale, 0f, 1f) * 24)
        : 36 + (int)Math.Round(Math.Clamp(scale, 0f, 1f) * 48);

    internal static Team ProductionTeam(GameProject p) => Services.TeamManager?.Teams.Find(t => t.CurrentProject == p);

    internal float ProductionGameplayExpertise(GameProject project) => ProductionTeam(project) is { } crew
        ? Math.Clamp(CalculateTeamSpeed(crew) / ProjectReleaseRules.Settings.ProductionExpertCapacity, 0, 1) : 0;

    internal static int PlannerSkill(GameProject p, Employee e)
    {
        return PlannerSkill(p.StagePlan?.Target, e);
    }

    private static int PlannerSkill(PlanTarget? target, Employee e)
    {
        if (target == PlanTarget.Concept)
            return e?.PlanningLevel ?? 5;
        if (e == null) return 5;
        if (e.PlanningLevel > 0) return (e.PlanningLevel + 1) / 2;
        return Math.Clamp(1 + (e.GetSkillLevel(SkillType.Program) + e.GetSkillLevel(SkillType.Art)) / 6
            + Math.Min(2, e.ProjectsCompleted / 3) + (e.Trait is EmployeeTrait.Mentor or EmployeeTrait.Genius ? 1 : 0), 1, 5);
    }

    private static double PlanningWorkPerDay(PlanTarget? target, Employee e) => (target == PlanTarget.Concept
        ? 4 + (int)Math.Round(.8f * ConceptLevel(e)) : 2 + 2 * PlannerSkill(target, e)) * PlanningCapacity(e);

    private int ForecastPlanningDays(GameProject p, PlanTarget target, Team team)
    {
        var plan = p.StagePlan?.Target == target ? p.StagePlan : null;
        // Assume prompt assignment. Only concept auto-assigns the team's planner;
        // for a future/unassigned stage the contractor gives a reproducible baseline.
        var planner = plan?.PlannerId > 0 ? Services.EmployeeManager?.Employees.Find(e => e.Id == plan.PlannerId) :
            plan == null && target == PlanTarget.Concept ? team?.Planner : null;
        if (planner != null && (AwayFromPlanning(planner) || PlanningWorkPerDay(target, planner) <= 0 || _gm.IndustryInhousePlanningHeld))
            planner = null;
        return PlanningDays(p.Scale, target, plan, planner);
    }
    private static float ConceptLevel(Employee e) => e == null ? 5 : e.PlanningLevel * ProjectLeads.Energy(e);
    private static float EarnedWork(ProjectStagePlan plan) => plan.EarnedFunWork ?? 6f * (plan.ConceptQualityWork + plan.WorkDone);
    private static double PlanningCapacity(Employee employee) => employee == null ? 1 : (Services.GameManager?.IndustryPlanningShare(employee) ?? 1) * (Services.GameManager?.WorkplacePlanningRate(employee) ?? 1);
    internal static int PlanningDays(GameProject p, Employee e) => PlanningDays(p.Scale, p.StagePlan.Target, p.StagePlan, e);
    private static int PlanningDays(float scale, PlanTarget target, ProjectStagePlan plan, Employee e)
    {
        double remaining = PlanningWork(scale, target) - (plan?.WorkDone ?? 0) - (plan?.WorkCredit ?? 0);
        double workPerDay = PlanningWorkPerDay(target, e);
        return remaining <= 0 ? 0 : workPerDay <= 0 ? -1 : (int)Math.Min(int.MaxValue, Math.Ceiling(remaining / workPerDay));
    }
    internal static float ConceptFunEarned(GameProject p) => EarnedWork(p.StagePlan) / PlanningWork(p);
    internal static float ConceptFunQuote(GameProject p, Employee e) => ConceptFunEarned(p) +
        (12f + 2.4f * ConceptLevel(e)) * (float)(PlanningWork(p) - p.StagePlan.WorkDone - p.StagePlan.WorkCredit) / PlanningWork(p);
    internal static int PlanningFee(GameProject p) => (int)Math.Ceiling((PlanningWork(p) - p.StagePlan.WorkDone - p.StagePlan.WorkCredit) * 300);

    private bool CanHoldPlanningAssignment(GameProject p, Employee e) => e != null && !e.OnVacation &&
        Services.EmployeeManager.Employees.Contains(e) &&
        (p.StagePlan?.Target != PlanTarget.Concept || ProductionTeam(p)?.Members.Contains(e) == true) &&
        !Projects.Any(other => other != p && other.StagePlan?.PlannerId == e.Id && other.StagePlan.WorkDone < PlanningWork(other)) &&
        !Services.TeamManager.Teams.Any(t => t.Members.Contains(e) && t.Task != TeamTask.None && t.CurrentProject != p);

    internal static bool AwayFromPlanning(Employee employee) => !WorkingToday(employee) ||
        employee.SickDays > 0 || Services.TeamManager.IsOnTeamVacation(employee);

    internal bool AvailableForPlanning(GameProject p, Employee employee) =>
        CanHoldPlanningAssignment(p, employee) && !AwayFromPlanning(employee) && PlanningCapacity(employee) > 0;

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
        if (quote == null || p?.StagePlan != quote || quote.PlannerId != 0 || p.IsReleased || !Projects.Contains(p) ||
            p.Blueprint?.Prototype?.Phase == PrototypePhase.Review) return false;
        if (employee != null && !AvailableForPlanning(p, employee)) return false;
        quote.PlannerId = employee?.Id ?? -1;
        if (employee == null)
        {
            int fee = PlanningFee(p);
            if (!_res.SpendMoney(fee, "stage_planning", p.Name)) { quote.PlannerId = 0; return false; }
            p.DevelopmentCost += fee;
            if (quote.Target == PlanTarget.Polish && _gm.HasIndustryCampaign)
                quote.ContractorThroughDay = _gm.PolishClockDay;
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

    internal void AdvanceStagePlanningDay(int? livePolishDay = null)
    {
        foreach (var proj in Projects)
        {
            if (proj.IsReleased || proj.StagePlan is not { PlannerId: not 0 } plan) continue;
            bool outsourcedPolish = plan.Target == PlanTarget.Polish && plan.PlannerId < 0 && _gm.HasIndustryCampaign;
            if (livePolishDay.HasValue && !outsourcedPolish) continue;
            if (outsourcedPolish)
            {
                int day = livePolishDay ?? _gm.SettledBusinessDays;
                if (day <= plan.ContractorThroughDay) continue;
                plan.ContractorThroughDay = day;
            }
            if (plan.PlannerId > 0 && _gm.IndustryInhousePlanningHeld) continue;
            if (plan.WorkDone >= PlanningWork(proj)) continue;
            Employee employee = null;
            if (plan.PlannerId > 0)
            {
                employee = Services.EmployeeManager.Employees.Find(e => e.Id == plan.PlannerId);
                if (!CanHoldPlanningAssignment(proj, employee)) { plan.PlannerId = 0; _gm.MarkHUDDirty(); continue; }
                if (AwayFromPlanning(employee)) continue;
            }
            double remaining = PlanningWork(proj) - plan.WorkDone - plan.WorkCredit;
            double work = Math.Min(remaining, PlanningWorkPerDay(plan.Target, employee));
            if (work <= 0) continue;
            if (employee is { IsFounder: false }) proj.RecordExternalDevelopment();
            if (plan.Target == PlanTarget.Concept) plan.EarnedFunWork = EarnedWork(plan) + (float)work * (12f + 2.4f * ConceptLevel(employee));
            double credit = plan.WorkCredit + work;
            int whole = Math.Min(PlanningWork(proj) - plan.WorkDone, (int)Math.Floor(credit + 1e-9));
            plan.WorkDone += whole;
            plan.WorkCredit = Math.Max(0, credit - whole);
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
            if (proj.Blueprint?.Prototype is { Phase: not PrototypePhase.Production })
            {
                ReviewPrototype(proj);
                return;
            }
            proj.ConceptFunBonus = ConceptFunEarned(proj);
            proj.StagePlan = null;
            proj.ConceptApprovedDay = _gm.SettledBusinessDays;
            proj.DevLog.Add(StoreprodText.Text("stage_plan.fun_awarded", proj.ConceptFunBonus));
            BeginProduction(proj);
            _gm.MarkHUDDirty();
            return;
        }
        proj.StagePlan = null;

        if (target == PlanTarget.Marketing)
        {
            proj.MarketingSprintStarted = true;
            proj.MarketingSprintMonths = MarketingSprintMinimum + IndustryReplay.For("stage-planning").Next(MarketingSprintMaximum - MarketingSprintMinimum + 1);
            proj.MarketingSprintSpent = 0;
            proj.MarketingHype = 10f; // 基础期待值
            proj.Phase = IsSequelProject(proj) ? DevPhase.Developing : DevPhase.Marketing;
            if (!proj.CanReceiveDirection) _gm.RetireSprintPlanning(proj);
            proj.DevLog.Add(Loc.TrF("dev.marketing_start", proj.MarketingSprintMonths));

            proj.MarketingStartMonth = _gm.GameMonth;
            OfferMarketingTurn(proj);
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
            _gm.RetireSprintPlanning(proj);
            proj.DevLog.Add(PlaytestText.Get("built", proj.MonthsSpent, proj.BugCount));
            _gm.GetNodeOrNull<TutorialManager>("TutorialManager")?.NotifyAction("project_polishing");
            // 释放团队，打磨不需要团队驻留
            var team = Services.TeamManager.Teams.Find(t => t.CurrentProject == proj);
            if (team != null)
            {
                if (team.Task == TeamTask.DevelopGame) team.Task = TeamTask.None;
                team.CurrentProject = null;
            }

            _gm.ShowToast(Loc.Tr("dev.complete_title"), Loc.TrF("dev.complete_msg", proj.Name, proj.MonthsSpent, proj.BugCount, proj.BaseProgramScore, proj.BaseArtScore), new Color(0.3f, 0.8f, 0.3f));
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
        var actions = DecisionBar(project, "StagePlanActions", card);
        var hint = WorkspaceUi.Text("", 14, WorkspaceUi.Ink);
        hint.Name = "StagePlanHint";
        actions.AddChild(hint);
        var row = new HBoxContainer();
        actions.AddChild(row);
        var staff = new OptionButton { Name = "StagePlanner", FitToLongestItem = false,
            ClipText = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        GameManager.StyleBusinessPicker(staff);
        WorkspaceUi.ButtonStyle(staff);
        staff.AddThemeFontSizeOverride("font_size", 13);
        row.AddChild(staff);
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
        row.AddChild(assign);
        outsource = WorkspaceUi.ActionButton("", () => {
            _devMgr.AssignStagePlanner(project, plan, null);
            Refresh();
        });
        outsource.Name = "OutsourceStagePlan";
        outsource.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        actions.AddChild(outsource);
        if (concept)
        {
            reassign = WorkspaceUi.ActionButton(Loc.Tr("stage_plan.reassign"), () => {
                _devMgr.UnassignConceptPlanner(project, plan);
                Refresh();
            });
            reassign.Name = "ReassignStagePlan";
            reassign.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
            actions.AddChild(reassign);
        }

        void Refresh()
        {
            row.Visible = project.StagePlan == plan && plan.PlannerId == 0;
            hint.Visible = project.StagePlan == plan;
            if (reassign != null) reassign.Visible = project.StagePlan == plan && plan.PlannerId > 0;
            if (project.StagePlan != plan || plan.PlannerId != 0)
            {
                staff.Hide(); assign.Hide(); outsource.Hide();
                if (project.StagePlan != plan) return;
                var owner = Staff.Employees.Find(e => e.Id == plan.PlannerId);
                string name = plan.PlannerId < 0 ? Loc.Tr("stage_plan.contractor") : (owner?.DisplayName ?? "");
                int days = GameDevManager.PlanningDays(project, owner);
                status.Text = plan.WorkDone >= GameDevManager.PlanningWork(project) ? Loc.Tr("stage_plan.wait_build") :
                    days < 0 ? Loc.Tr("stage_plan.no_staff") : Loc.TrF("stage_plan.eta", name, days);
                if (owner != null && GameDevManager.AwayFromPlanning(owner)) status.Text = Loc.TrF("stage_plan.on_leave", name);
                hint.Text = plan.Title + " · " + status.Text;
                if (days >= 0 && plan.WorkDone < GameDevManager.PlanningWork(project))
                    hint.Text += "  " + (_gm.Paused
                        ? (_gm.HasIndustryCampaign ? Loc.Tr("tut.monthly.resume") : Loc.UiText("按空格继续。", "Press Space to continue."))
                        : Loc.Tr(concept ? "tut.spotlight.wait_concept" : "stage_plan.running"));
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
                hint.Text = plan.Title + " · " + (staff.Disabled ? Loc.Tr("stage_plan.no_staff") :
                    candidate.id > 0 && !candidate.available ? status.Text :
                    (candidate.id > 0 ? candidate.name : Loc.Tr("stage_plan.assign")) + " → " + assign.Text);
                if (outsource.Disabled) hint.Text += "  ·  " + Loc.Tr("ui.insufficient_funds");
            }
            if (concept && project.StagePlan == plan)
                status.Text += "\n" + Loc.TrF("stage_plan.fun_progress", project.EffectiveGameplayScore, GameDevManager.ConceptFunEarned(project));
            progress.Value = (plan.WorkDone + plan.WorkCredit) / GameDevManager.PlanningWork(project) * 100;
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
