using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class EmployeeManager
{
    private void PayVoluntaryTrainingCompensation(Employee employee)
    {
        int due = employee.TrainingCompensation(_gm.GameMonth);
        if (due > 0) _res.EarnMoney(due, "staff.training_repayment", employee.DisplayName);
    }

    internal static double DirectedTrainingChance(Employee employee, SkillType skill) => skill == employee.Profession
        ? StaffPolicy.Current.TrainingMatchChance : StaffPolicy.Current.TrainingOtherChance;

    private void FinishDirectedTraining(Employee employee, SkillType specialty, int roll)
    {
        bool service = employee.TrainingWithService;
        employee.SelectedTrainingSkill = null;
        employee.TrainingWithService = false;
        int gained = (uint)roll / 4294967296d < DirectedTrainingChance(employee, specialty)
            ? employee.GrowTrainingTalent(specialty) : 0;
        bool grew = gained > 0;
        string message = Loc.TrF("training.no_growth", employee.DisplayName);
        if (grew)
        {
            message = Loc.TrF("talent.levels.training_exp", employee.DisplayName, specialty.Name(), gained);
            employee.AddMemory(message);
        }
        _gm.ShowToast(Loc.Tr("training.return"), message, grew ? WorkspaceUi.Accent : WorkspaceUi.Muted);
        if (service || employee.IsFounder) return;
        employee.TrainingPaySkill = specialty;
        _gm.RequestTrainingRaise(employee);
    }
}

public partial class GameManager
{
    private void ShowStaffTraining(IEnumerable<Employee> selection)
    {
        Employee[] employees = selection.Where(e => _empMgr.Employees.Contains(e) && e.CanTrain(GameMonth) &&
            e.TrainingCompensation(GameMonth) == 0 && e.PersonalLeaveDays == 0).Distinct().ToArray();
        if (employees.Length == 0) return;
        var panel = MakeWorkspaceWindow(Loc.Tr("menu.train"), new(520, 370), new(340, 250));
        var body = WorkspaceUi.Stack(8);
        AddScroll(panel).AddChild(body);
        var direction = new OptionButton();
        if (employees.Length > 1) direction.AddItem(Loc.Tr("staff.own_specialty"), 0);
        foreach (var specialty in Enum.GetValues<TalentAbility>())
            if (employees.Any(e => e.Talent.Ability(specialty).Level < e.Talent.F19AbilityLimit(specialty, e.IsFounder)))
                direction.AddItem(TalentProfile.AbilityLabel(specialty), (int)specialty + 1);
        if (direction.ItemCount == 0) { panel.QueueFree(); return; }
        if (employees.Length == 1)
        {
            int own = direction.GetItemIndex((int)ResourceManager.OwnTrainingAbility(employees[0]) + 1);
            direction.Select(Math.Max(0, own));
        }
        else direction.Select(0);
        body.AddChild(direction);
        var service = new CheckBox { Text = Loc.Tr("staff.training_service"), ButtonPressed = true, Visible = employees.Any(e => !e.IsFounder) };
        body.AddChild(service);
        var preview = WorkspaceUi.Text("");
        body.AddChild(preview);
        Button apply = null;
        apply = BusinessButton(body, Loc.Tr("menu.train"), () =>
        {
            var available = Plan();
            if (available.Length == 0 || (long)available.Length * ResourceManager.TrainingFee > _res.Money) { Preview(); return; }
            foreach (var row in available) _res.TrainEmployee(row.Staff, row.Skill, service.ButtonPressed);
            RefreshRosterWindows();
            panel.QueueFree();
        });
        apply.Name = "U07TrainingApply";
        direction.ItemSelected += _ => Preview();
        service.Toggled += _ => Preview();
        Preview();

        (Employee Staff, TalentAbility Skill)[] Plan()
        {
            int id = direction.GetSelectedId();
            return employees.Where(e => _empMgr.Employees.Contains(e) && e.CanTrain(GameMonth) && e.PersonalLeaveDays == 0 && e.TrainingCompensation(GameMonth) == 0)
                .Select(e => (Staff: e, Skill: id == 0 ? ResourceManager.OwnTrainingAbility(e) : (TalentAbility)(id - 1)))
                .Where(row => _res.PreviewTraining(row.Staff, row.Skill, service.ButtonPressed, checkFunds: false).Available).ToArray();
        }

        void Preview()
        {
            var candidates = Plan();
            long total = (long)candidates.Length * ResourceManager.TrainingFee;
            int selected = direction.GetSelectedId();
            string details = string.Join("\n", employees.Select(person =>
            {
                var ability = selected == 0 ? ResourceManager.OwnTrainingAbility(person) : (TalentAbility)(selected - 1);
                var quote = _res.PreviewTraining(person, ability, service.ButtonPressed);
                return $"{person.DisplayName} · {TalentProfile.AbilityLabel(ability)} {quote.Level}/{quote.Limit} · +{quote.GainOnSuccess} ({quote.Chance:P0}) · {Loc.TrF("status.training", quote.Months)} · ¥{quote.Fee:N0}" +
                    (quote.Reason == null ? "" : " · " + quote.Reason);
            }));
            string probabilities = string.Join(" / ", candidates.Select(row => _res.PreviewTraining(row.Staff, row.Skill, service.ButtonPressed).Chance)
                .Distinct().OrderDescending().Select(chance => chance.ToString("P0")));
            preview.Text = $"{candidates.Length} · ¥{total:N0} · {probabilities}\n{details}";
            if (service.Visible && service.ButtonPressed)
                preview.Text += "\n" + Loc.Tr("staff.training_repayment") + $" · {StaffPolicy.Current.TrainingServiceMonths} × {Loc.Tr("misc.month") } · ¥{ResourceManager.TrainingFee:N0}";
            if (total > _res.Money) preview.Text += "\n" + Loc.Tr("ui.insufficient_funds");
            apply.Disabled = candidates.Length == 0 || total > _res.Money;
        }
    }
}
