using System;
using System.Linq;
using Godot;

public partial class Employee
{
    internal static readonly SkillType[] CareerSkills = Enum.GetValues<SkillType>();
    private static readonly float[] EfficiencyCurve = { .5f, .75f, 1f, 1.4f, 1.8f, 2.4f, 3f, 4f, 5f, 6.5f, 8f };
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
        Skills.TryGetValue(skill, out var info);
        info.Level = level;
        info.Efficiency = EfficiencyCurve[level];
        Skills[skill] = info;
    }

    internal void GainCareerLevel(SkillType skill)
    {
        int previousPeak = GetHighestLevel();
        int level = Math.Min(10, GetSkillLevel(skill) + 1);
        SetSkill(skill, level);
        if (TalentRank == 0 || level <= previousPeak) return;
        int rank = level >= SpecialtyRange(4).Min ? 4 : level >= SpecialtyRange(3).Min ? 3 : level >= SpecialtyRange(2).Min ? 2 : 1;
        int advance = rank - CurrentTalentRank;
        if (advance <= 0) return;
        PromotedTalentRank = rank;
        if (MatchedPayRank > 0)
        {
            int oldBand = MatchedPayRank;
            MatchedPayRank = Math.Min(4, oldBand + advance);
            Salary += StartingPay(MatchedPayRank) - StartingPay(oldBand);
        }
    }

    internal void RollSpecialty(int rank, bool zero, RandomNumberGenerator rng)
    {
        var range = SpecialtyRange(rank);
        int primary = zero ? 10 : rng.RandiRange(range.Min, range.Max);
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
        foreach (var invalid in Skills.Keys.Where(skill => !Enum.IsDefined(skill)).ToArray()) Skills.Remove(invalid);
        _preferredRole = Enum.IsDefined((SkillType)role) ? (SkillType)role : Profession;
        foreach (var skill in CareerSkills)
        {
            int level = GetSkillLevel(skill);
            SetSkill(skill, currentScale ? level : level * 2);
        }
        if (!currentScale && (IsZeroTalent || TalentRank > 0))
            SetSkill(_preferredRole, Math.Max(GetHighestLevel(), IsZeroTalent ? 10 : SpecialtyRange(TalentRank).Max));
        CareerTarget = Enum.IsDefined((SkillType)target) && target != (int)Profession ? (SkillType)target : null;
    }

    internal void ChooseCareer(SkillType target)
    {
        if (!Enum.IsDefined(target)) return;
        if (GetSkillLevel(target) == GetHighestLevel()) { _preferredRole = target; CareerTarget = null; }
        else CareerTarget = target;
    }

    internal int GrowthWeight(SkillType skill)
    {
        if (GetSkillLevel(skill) >= 10) return 0;
        if (skill == Profession) return 60;
        if (skill == CareerTarget) return 24;
        return CareerTarget.HasValue ? 4 : 8;
    }

    internal void GrowCareerSkill()
    {
        int available = CareerSkills.Sum(GrowthWeight);
        if (available == 0) return;
        int roll = new Random(unchecked(Id * 73856093 + MonthsEmployed * 19349663)).Next(available);
        var previous = Profession;
        foreach (var skill in CareerSkills)
        {
            roll -= GrowthWeight(skill);
            if (roll >= 0) continue;
            _preferredRole = previous;
            GainCareerLevel(skill);
            if (CareerTarget == Profession) CareerTarget = null;
            _preferredRole = Profession;
            LastGrowthSkill = skill;
            AddMemory(Loc.TrF("career.grew", skill.Name(), GetSkillLevel(skill), JobTitle));
            break;
        }
    }
}
