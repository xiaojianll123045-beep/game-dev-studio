using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager
{
    private static string U07Text(string key) => Loc.Tr("r2.u07." + key);

    private string U07Employees(int[] ids) => string.Join(", ", _empMgr.Employees.Where(e => ids.Contains(e.Id)).Select(e => e.DisplayName));

    private void U07LeanDesk(VBoxContainer body, DragPanel panel)
    {
        WorkspaceUi.Heading(body, Loc.Tr("talent_hr.lean_management"));
        var mode = new OptionButton { Name = "U07LeanMode" };
        mode.AddItem(Loc.Tr("set.fps_off"));
        mode.AddItem(U07Text("reassign"));
        mode.AddItem(U07Text("close"));
        mode.Select(TalentHr.LeanManagement ? TalentHr.F19PositionsClosed ? 2 : 1 : 0);
        body.AddChild(mode);
        var summary = WorkspaceUi.Text("");
        body.AddChild(summary);
        var apply = BusinessButton(body, Loc.Tr("ui.confirm"), null);
        apply.Name = "U07LeanApply";
        F19ManagementQuote Quote() => PreviewLeanManagement(mode.Selected != 0, mode.Selected == 2);
        void Preview()
        {
            var q = Quote();
            summary.Text = $"{U07Employees(q.Supervisors)}\n{Loc.Tr("staff.severance")} ¥{q.Severance:N0} · {Loc.Tr("panel.col_salary")} + {Loc.Tr("fix.f19.social_insurance")} −¥{q.MonthlyPayrollSavings:N0}\n" +
                $"{Loc.Tr("computer.seat")} −{q.ReleasedSeats} · {U07Text("reassign")} {q.ReassignedStaff} · {U07Text("friction")} +{q.AdditionalFriction:P0}\n{q.Reason}";
            apply.Disabled = !q.Available;
        }
        void Execute()
        {
            if (!TryLeanManagement(mode.Selected != 0, mode.Selected == 2)) { Preview(); return; }
            RefreshRosterWindows();
            CloseManagementPanel(panel);
            Callable.From(OpenTalentHrDesk).CallDeferred();
        }
        apply.Pressed += () =>
        {
            Preview();
            if (apply.Disabled) return;
            if (mode.Selected != 2) { Execute(); return; }
            var quote = Quote();
            var dialog = new ConfirmationDialog { Title = U07Text("close"), DialogText = summary.Text,
                OkButtonText = Loc.Tr("ui.confirm"), CancelButtonText = Loc.Tr("ui.cancel"), Exclusive = true };
            dialog.GetLabel().AutowrapMode = TextServer.AutowrapMode.WordSmart;
            panel.AddChild(dialog);
            dialog.Confirmed += () => { var current = Quote(); if (current.Supervisors.SequenceEqual(quote.Supervisors) && current.Severance == quote.Severance) Execute(); else Preview(); };
            dialog.VisibilityChanged += () => { if (!dialog.Visible) dialog.QueueFree(); };
            dialog.PopupCenteredClamped(new Vector2I(420, 230), .9f);
        };
        mode.ItemSelected += _ => Preview();
        Preview();
    }

    private void U07EquityRegister(Container body)
    {
        if (TalentHr.EquityAwards.Count == 0) return;
        var button = new CheckButton { Text = Loc.Tr("industry.gov.listing") };
        var records = WorkspaceUi.Stack();
        body.AddChild(button);
        body.AddChild(records);
        records.Hide();
        button.Toggled += visible =>
        {
            records.Visible = visible;
            if (!visible) return;
            WorkspaceUi.Clear(records);
            foreach (var group in TalentHr.EquityAwards.GroupBy(award => award.Person))
            {
                string name = _empMgr.Employees.FirstOrDefault(e => e.Id == group.Key)?.DisplayName ??
                    _empMgr.Departures.LastOrDefault(e => e.Id == group.Key)?.DisplayName ?? $"#{group.Key}";
                WorkspaceUi.Heading(records, name, $"{U07Text("outstanding")} {EmployeeVotingShares(group.Key):N0}");
                foreach (var award in group)
                {
                    string left = award.Left < 0 ? "" : $" · {Loc.Tr("monthly_inbox.TalentDeparted")} {ServiceLifeDate(award.Left)}";
                    records.AddChild(WorkspaceUi.Text($"{ServiceLifeDate(award.Month)} · {Loc.Tr("talent_hr.grant_equity")} {award.PromisedShares:N0} · {U07Text("vested")} {award.IssuedShares:N0}\n{Loc.Tr("cashbook.tx.dividend")} ¥{award.Dividends:N2}{left}"));
                }
            }
        };
    }

    private void U07DispatchDesk(Container parent, GameProject project)
    {
        var plan = ReadGameDispatchPlan(project);
        var fold = WorkspaceUi.Stack();
        var toggle = new CheckButton { Name = "U07PlanFold", Text = U07Text("target"), ButtonPressed = false };
        parent.AddChild(toggle);
        parent.AddChild(fold);
        fold.Hide();
        toggle.Toggled += visible => fold.Visible = visible;
        var enabled = new CheckBox { Name = "U07PlanEnable", Text = U07Text("target"), ButtonPressed = plan.TargetMonth.HasValue };
        fold.AddChild(enabled);
        var date = new SpinBox { Name = "U07Date", MinValue = 0, MaxValue = int.MaxValue, Value = plan.TargetMonth ?? GameMonth };
        fold.AddChild(date);
        fold.AddChild(WorkspaceUi.Text(U07Text("priority")));
        var priority = new SpinBox { Name = "U07Priority", MinValue = 0, MaxValue = int.MaxValue, Value = plan.Priority };
        fold.AddChild(priority);
        var summary = WorkspaceUi.Text("");
        fold.AddChild(summary);
        int? Target() => enabled.ButtonPressed ? (int)date.Value : null;
        var apply = BusinessButton(fold, Loc.Tr("ui.confirm"), null);
        apply.Name = "U07PlanApply";
        string Date(int? month) => month.HasValue ? ServiceLifeDate(month.Value) : "—";
        void Preview()
        {
            var q = PreviewGameDispatch(project, Target(), (int)priority.Value);
            date.Editable = enabled.ButtonPressed;
            summary.Text = $"{U07Text("target")} {Date(Target())}\n{U07Text("preorder")} {Date(q.PreorderMonth)}\n{U07Text("effective")} {Date(q.EffectiveMonth)} · ¥{q.Cost:N0}\n{q.Block}";
            apply.Disabled = q.Block != null || q.Plan == ReadGameDispatchPlan(project);
        }
        enabled.Toggled += _ => Preview();
        date.ValueChanged += _ => Preview();
        priority.ValueChanged += _ => Preview();
        apply.Pressed += () => { SetGameDispatchPlan(project, Target(), (int)priority.Value); Preview(); };
        Preview();
    }

    private void U07StaffingDesk(Container parent, ProductCrewDemand demand, Employee[] people, Action refresh)
    {
        var card = WorkspaceUi.Card(parent);
        WorkspaceUi.Heading(card, demand.Name, U07Text("next"));
        var automatic = new CheckBox { Name = "U07StaffAuto", Text = Loc.Tr("world_economy.division.automatic"), ButtonPressed = !Automation.ProductStaffTargets.ContainsKey(demand.Id) };
        card.AddChild(automatic);
        var baseline = PreviewProductStaffing(demand.Id, null);
        var count = new SpinBox { Name = "U07StaffCount", MinValue = 1, MaxValue = Math.Max(1, _empMgr.Employees.Count), Value = Automation.ProductStaffTargets.GetValueOrDefault(demand.Id, baseline.Slots) };
        card.AddChild(count);
        var summary = WorkspaceUi.Text("");
        card.AddChild(summary);
        var apply = BusinessButton(card, Loc.Tr("ui.confirm"), null);
        apply.Name = "U07StaffApply";
        int? Target() => automatic.ButtonPressed ? null : (int)count.Value;
        void Preview()
        {
            count.Editable = !automatic.ButtonPressed;
            var q = PreviewProductStaffing(demand.Id, Target());
            summary.Text = $"{Loc.Tr("world_economy.division.automatic")} {baseline.Slots} · {Loc.Tr("corp.target")} {q.Slots}\n{U07Employees(q.People)}\n{Loc.Tr("ui.capacity")} {q.DeliveryShare:0.##} · ¥{q.Cost:N0}\n{q.Block}";
            apply.Disabled = q.Block != null;
        }
        automatic.Toggled += _ => Preview();
        count.ValueChanged += _ => Preview();
        apply.Pressed += () => { if (SetProductStaffTarget(demand.Id, Target())) refresh(); else Preview(); };
        Preview();
        if (people.Length == 0) return;
        WorkspaceUi.Heading(card, U07Text("rotate"));
        var person = new OptionButton { Name = "U07Trainee" };
        var role = new OptionButton { Name = "U07Role" };
        foreach (var e in people) person.AddItem(e.DisplayName);
        foreach (var ability in demand.Roles.Distinct()) role.AddItem(TalentProfile.AbilityLabel(ability), (int)ability);
        if (role.ItemCount == 0) return;
        card.AddChild(person);
        card.AddChild(role);
        var progress = WorkspaceUi.Text("");
        card.AddChild(progress);
        var start = BusinessButton(card, U07Text("rotate"), null);
        start.Name = "U07Rotate";
        TalentAbility Ability() => (TalentAbility)role.GetSelectedId();
        void Rotation()
        {
            var q = PreviewProductRotation(people[person.Selected], demand.Id, Ability());
            progress.Text = $"{Loc.Tr("trait.mentor")} · {_empMgr.Employees.FirstOrDefault(e => e.Id == q.Mentor)?.DisplayName ?? "—"}\n{Loc.Tr("misc.month")} {q.CompletedMonths}/{q.RequiredMonths} · {Loc.Tr("encyclopedia.level")} {q.Level}/{q.RequiredLevel}\n{q.Reason}";
            start.Disabled = !q.Available;
        }
        person.ItemSelected += _ => Rotation();
        role.ItemSelected += _ => Rotation();
        start.Pressed += () => { if (TryStartProductRotation(people[person.Selected], demand.Id, Ability())) refresh(); else Rotation(); };
        Rotation();
    }
}
