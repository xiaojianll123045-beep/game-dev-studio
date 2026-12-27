using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed partial class TalentProfile
{
    private static readonly JsonSerializerOptions SaveOptions = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    // Talent design §3.6. Use numeric IDs even for abilities and domains.
    internal string Save() => JsonSerializer.Serialize(new
    {
        grade = Grade, step = Step, progress = PromotionProgress,
        primary = (int)PrimaryDomain, secondary1 = (int)SecondaryDomain1, secondary2 = (int)SecondaryDomain2,
        potential = PotentialThousandths, industryAchievements = IndustryAchievements,
        abilities = _abilities.OrderBy(kv => kv.Key).ToDictionary(kv => (int)kv.Key,
            kv => new { level = kv.Value.Level, experience = kv.Value.Experience }),
        founderPractice = FounderSpecializationsChanged || _founderPracticeYear > 0 ||
            _founderPractice != null || _founderAnnualPractice != null ? new
        {
            specializationsChanged = FounderSpecializationsChanged,
            year = _founderPracticeYear,
            lastCloseMonth = _lastFounderPracticeCloseMonth,
            lastGrowthYear = _lastFounderGrowthYear,
            annual = _founderAnnualPractice?.OrderBy(row => row.Key).ToDictionary(row => (int)row.Key, row => row.Value),
            pending = _founderPractice?.OrderBy(row => row.Key.Month).ThenBy(row => row.Key.Ability)
                .Select(row => new { month = row.Key.Month, ability = (int)row.Key.Ability, weight = row.Value }).ToArray()
        } : null
    }, SaveOptions);

    internal void Restore(JsonElement row)
    {
        static int Number(JsonElement source, string key, int fallback = 0) =>
            source.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number)
                ? number : fallback;
        static TalentDomain Domain(int id, TalentDomain fallback) =>
            id >= (int)TalentDomain.Game && id <= (int)TalentDomain.Hardware ? (TalentDomain)id : fallback;

        PrimaryDomain = Domain(Number(row, "primary"), TalentDomain.Game);
        SecondaryDomain1 = Domain(Number(row, "secondary1", -1), TalentDomain.None);
        SecondaryDomain2 = Domain(Number(row, "secondary2", -1), TalentDomain.None);
        if (SecondaryDomain1 == PrimaryDomain) SecondaryDomain1 = TalentDomain.None;
        if (SecondaryDomain2 == PrimaryDomain || SecondaryDomain2 == SecondaryDomain1) SecondaryDomain2 = TalentDomain.None;
        PotentialThousandths = Math.Clamp(Number(row, "potential", 1000), 700, 1400);
        IndustryAchievements = Math.Max(0, Number(row, "industryAchievements"));
        _rank = new(Math.Clamp(Number(row, "grade"), 0, 6), Math.Clamp(Number(row, "step"), 0, 2),
            Math.Clamp(Number(row, "progress"), 0, TalentProgression.MaximumProgress));
        FounderSpecializationsChanged = false;
        _founderPracticeYear = 0;
        _lastFounderPracticeCloseMonth = -1;
        _lastFounderGrowthYear = 0;
        _founderAnnualPractice = null;
        _founderPractice = null;
        if (row.TryGetProperty("founderPractice", out var practice) && practice.ValueKind == JsonValueKind.Object)
        {
            FounderSpecializationsChanged = practice.TryGetProperty("specializationsChanged", out var changed) && changed.ValueKind == JsonValueKind.True;
            _founderPracticeYear = Math.Max(0, Number(practice, "year"));
            _lastFounderPracticeCloseMonth = Math.Max(-1, Number(practice, "lastCloseMonth", -1));
            _lastFounderGrowthYear = Math.Clamp(Number(practice, "lastGrowthYear"), 0, _founderPracticeYear);
            if (practice.TryGetProperty("annual", out var annual) && annual.ValueKind == JsonValueKind.Object)
            {
                _founderAnnualPractice = new();
                foreach (var field in annual.EnumerateObject())
                    if (int.TryParse(field.Name, out int ability) && Enum.IsDefined((TalentAbility)ability) && Weight(field.Value) is double weight)
                        _founderAnnualPractice[(TalentAbility)ability] = Math.Min(12, weight);
            }
            if (practice.TryGetProperty("pending", out var pending) && pending.ValueKind == JsonValueKind.Array)
            {
                _founderPractice = new();
                foreach (var entry in pending.EnumerateArray())
                    if (entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("weight", out var value) && Weight(value) is double weight)
                        RecordFounderPractice((TalentAbility)Number(entry, "ability", -1), Number(entry, "month", -1), weight);
            }
        }

        _abilities.Clear();
        if (!row.TryGetProperty("abilities", out var abilities) || abilities.ValueKind != JsonValueKind.Object) return;
        foreach (var field in abilities.EnumerateObject())
            if (int.TryParse(field.Name, out int id) && field.Value.ValueKind == JsonValueKind.Object)
                SetAbility((TalentAbility)id, Number(field.Value, "level"), Number(field.Value, "experience"));

        static double? Weight(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double weight) &&
            double.IsFinite(weight) && weight > 0 ? weight : null;
    }
}

public partial class Employee
{
    internal TalentProfile Talent { get; } = new();

    internal void RestoreTalentProfile(JsonElement row)
    {
        Talent.Restore(row);
        SyncGameSkills();
    }

    internal void SyncGameSkills()
    {
        foreach (var skill in CareerSkills) SyncGameSkill(skill);
    }

    private void SyncGameSkill(SkillType skill)
    {
        var ability = Talent.Ability((TalentAbility)skill);
        Skills[skill] = new SkillLevelInfo { Level = ability.Level / 10, Exp = ability.Experience,
            Efficiency = (float)Talent.EffectivePersonMonths((TalentAbility)skill, 1, 1) };
    }

    internal void RecordFounderPractice(TalentAbility ability, int month, double weight)
    {
        if (IsFounder) Talent.RecordFounderPractice(ability, month, weight);
    }

    internal bool GrowTalent(TalentAbility ability, double attendance, double efficiency, bool hasRelevantMentor)
    {
        int before = Talent.Ability(ability).Level;
        Talent.Grow(ability, attendance, efficiency, hasRelevantMentor, IsFounder);
        if (Enum.IsDefined((SkillType)ability)) SyncGameSkill((SkillType)ability);
        return Talent.Ability(ability).Level > before;
    }

    internal int GrowTrainingTalent(SkillType skill)
    {
        var ability = (TalentAbility)skill;
        var before = Talent.Ability(ability);
        bool leveled = GrowTalent(ability, 1, 1, false);
        var after = Talent.Ability(ability);
        if (leveled)
        {
            if (CareerTarget == Profession) ChooseCareer(Profession);
            LastGrowthSkill = skill;
        }
        int gained = after.Experience - before.Experience;
        for (int level = before.Level; level < after.Level; level++)
            gained += TalentProgression.ExperienceToNext(level);
        return gained;
    }
}
