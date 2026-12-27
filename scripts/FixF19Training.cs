using System;
using System.Linq;

internal sealed record F19TrainingQuote(int Fee, int Months, double Chance, int Level, int Limit,
    int GainOnSuccess, int ServiceMonths, string Reason)
{
    internal bool Available => Reason == null;
}

public partial class ResourceManager
{
    internal static TalentAbility OwnTrainingAbility(Employee employee) => employee.Talent.PrimaryDomain == TalentDomain.Game
        ? (TalentAbility)employee.Profession
        : TalentProgression.Abilities(employee.Talent.PrimaryDomain).Where(a => a != TalentAbility.Program)
            .MaxBy(a => employee.Talent.Ability(a).Level);

    internal F19TrainingQuote PreviewTraining(Employee employee, TalentAbility ability, bool serviceAgreement,
        bool checkFunds = true)
    {
        var skill = employee?.Talent.Ability(ability) ?? default;
        int cap = employee == null ? 0 : employee.Talent.F19AbilityLimit(ability, employee.IsFounder);
        string reason = employee == null || !Enum.IsDefined(ability) || !Services.EmployeeManager.Employees.Contains(employee) ||
            employee.PersonalLeaveDays > 0 || employee.TrainingCompensation(_gm.GameMonth) > 0 ? Loc.Tr("fix.f19.training_unavailable") :
            employee.TrainingLeaveMonths > 0 ? Loc.TrF("menu.training_in_progress", employee.TrainingLeaveMonths) :
            employee.TrainingCooldown(_gm.GameMonth) > 0 ? Loc.TrF("menu.train_cooldown", employee.TrainingCooldown(_gm.GameMonth)) :
            skill.Level >= cap ? Loc.Tr("fix.f19.ability_limit") :
            checkFunds && Money < TrainingFee ? Loc.Tr("ui.insufficient_funds") : null;
        return new(TrainingFee, 1, F19TrainingChance(employee, ability), skill.Level, cap,
            F19TrainingGain(skill.Level, cap), serviceAgreement && employee is { IsFounder: false } ? StaffPolicy.Current.TrainingServiceMonths : 0, reason);
    }

    internal static double F19TrainingChance(Employee employee, TalentAbility ability) =>
        employee != null && (employee.Talent.PrimaryDomain == TalentDomain.Game
            ? ability == (TalentAbility)employee.Profession
            : TalentProgression.Abilities(employee.Talent.PrimaryDomain).Contains(ability))
        ? StaffPolicy.Current.TrainingMatchChance : StaffPolicy.Current.TrainingOtherChance;

    internal static int F19ApplyTraining(Employee employee, TalentAbility ability, int roll)
    {
        if ((uint)roll / 4294967296d >= F19TrainingChance(employee, ability)) return 0;
        var skill = employee.Talent.Ability(ability);
        int levels = F19TrainingGain(skill.Level, employee.Talent.F19AbilityLimit(ability, employee.IsFounder));
        int experience = 0;
        for (int level = skill.Level; level < skill.Level + levels; level++)
            experience += TalentProgression.ExperienceToNext(level);
        employee.Talent.GrantExperience(ability, experience, employee.IsFounder);
        employee.SyncGameSkills();
        return experience;
    }

    internal static int F19TrainingGain(int level, int cap) => Math.Clamp(cap - level, 0, level < 20 ? 3 : level < 50 ? 2 : 1);
}

public partial class EmployeeManager
{
    private void FinishAbilityTraining(Employee employee, TalentAbility ability, int roll)
    {
        bool service = employee.TrainingWithService;
        employee.TrainingWithService = false;
        employee.Hr.TrainingAbility = null;
        employee.SelectedTrainingSkill = null;
        int experience = ResourceManager.F19ApplyTraining(employee, ability, roll);
        string message = experience > 0
            ? Loc.TrF("talent.levels.training_exp", employee.DisplayName, TalentProfile.AbilityLabel(ability), experience)
            : Loc.TrF("training.no_growth", employee.DisplayName);
        if (experience > 0) employee.AddMemory(message);
        _gm.ShowToast(Loc.Tr("training.return"), message, experience > 0 ? WorkspaceUi.Accent : WorkspaceUi.Muted);
        if (service || employee.IsFounder) return;
        employee.TrainingPaySkill = (int)ability < 6 ? (SkillType)ability : employee.Profession;
        _gm.RequestTrainingRaise(employee);
    }
}
