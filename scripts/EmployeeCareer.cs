using System;
using System.Linq;
using Godot;

public partial class Employee
{
    internal static readonly SkillType[] CareerSkills = Enum.GetValues<SkillType>();
    internal bool ImportedFiveLevelSkills { get; private set; }
    internal SkillType? LastGrowthSkill { get; set; }
    private SkillType _preferredRole;
    internal SkillType? CareerTarget { get; private set; }
    internal SkillType Profession => GetSkillLevel(_preferredRole) == GetHighestLevel() ? _preferredRole : CareerSkills.MaxBy(GetSkillLevel);
    internal string JobTitle => Loc.Tr("career.job." + Profession);
    internal static (int Min, int Max) SpecialtyRange(int rank) => rank switch
    {
        2 => (3, 4), 3 => (5, 6), 4 => (7, 9), _ => (1, 2)
    };

    internal void SetSkill(SkillType skill, int value)
    {
        int level = Math.Clamp(value, 0, 10);
        Talent.SetAbility((TalentAbility)skill, level * 10);
        SyncGameSkill(skill);
    }

    internal void GainCareerLevel(SkillType skill)
    {
        // Scripted rewards keep their entry point but grant a single new ability level.
        Talent.GrantExperience((TalentAbility)skill, TalentProgression.ExperienceToNext(Talent.Ability((TalentAbility)skill).Level));
        SyncGameSkill(skill);
    }

    internal void RollSpecialty(int rank, bool zero, RandomNumberGenerator rng)
    {
        var range = SpecialtyRange(rank);
        int primary = rng.RandiRange(range.Min, range.Max);
        var choices = CareerSkills.ToList();
        foreach (var skill in choices) SetSkill(skill, 0);
        _preferredRole = choices[rng.RandiRange(0, choices.Count - 1)];
        choices.Remove(_preferredRole);
        SetSkill(_preferredRole, primary);
        int count = primary > 2 ? rng.RandiRange(1, 2) : 0;
        for (int i = 0; i < count; i++)
        {
            var side = choices[rng.RandiRange(0, choices.Count - 1)];
            choices.Remove(side);
            SetSkill(side, rng.RandiRange(1, primary - 2));
        }
    }

    internal void RestoreCareer(bool currentScale, int role, int target)
    {
        ImportedFiveLevelSkills = !currentScale;
        _preferredRole = Enum.IsDefined((SkillType)role) ? (SkillType)role : Profession;
        CareerTarget = Enum.IsDefined((SkillType)target) && target != (int)Profession ? (SkillType)target : null;
    }

    internal void ChooseCareer(SkillType target)
    {
        if (!Enum.IsDefined(target)) return;
        if (GetSkillLevel(target) == GetHighestLevel()) { _preferredRole = target; CareerTarget = null; }
        else CareerTarget = target;
    }

}
