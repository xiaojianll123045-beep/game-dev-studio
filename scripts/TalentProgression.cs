using System;
using System.Collections.Generic;
using System.Linq;

internal enum TalentDomain { None = -1, Game = 0, Software = 1, Language = 2, System = 3, Hardware = 4 }

// IDs are persisted. The six game abilities share their IDs with SkillType.
internal enum TalentAbility
{
    Program = 0, Art = 1, Audio = 2, Network = 3, AI = 4, Planning = 5,
    SoftwareArchitecture = 6, Interaction = 7, Compatibility = 8, DataSecurity = 9,
    LanguageDesign = 10, Compiler = 11, Runtime = 12, Documentation = 13,
    Kernel = 14, DriverFirmware = 15, InterfacesGraphics = 16, Protocols = 17,
    Microarchitecture = 18, InstructionSet = 19, HardwareValidation = 20, BoardSystems = 21, ProcessYield = 22
}

internal readonly record struct TalentAbilityProgress(int Level, int Experience);
internal readonly record struct TalentRankProgress(int Grade, int Step, int Progress)
{
    internal int Rank => Grade * 3 + Step;
}

internal static class TalentProgression
{
    internal const int MaximumRank = 20;
    internal const int MaximumLevel = 100;
    internal const int MaximumProgress = 999;

    private static readonly IReadOnlyList<TalentAbility>[] DomainAbilities =
    {
        Array.AsReadOnly(new[] { TalentAbility.Program, TalentAbility.Art, TalentAbility.Audio, TalentAbility.Network, TalentAbility.AI, TalentAbility.Planning }),
        Array.AsReadOnly(new[] { TalentAbility.Program, TalentAbility.SoftwareArchitecture, TalentAbility.Interaction, TalentAbility.Compatibility, TalentAbility.DataSecurity }),
        Array.AsReadOnly(new[] { TalentAbility.Program, TalentAbility.LanguageDesign, TalentAbility.Compiler, TalentAbility.Runtime, TalentAbility.Documentation }),
        Array.AsReadOnly(new[] { TalentAbility.Program, TalentAbility.Kernel, TalentAbility.DriverFirmware, TalentAbility.InterfacesGraphics, TalentAbility.Protocols }),
        Array.AsReadOnly(new[] { TalentAbility.Microarchitecture, TalentAbility.InstructionSet, TalentAbility.HardwareValidation, TalentAbility.BoardSystems, TalentAbility.ProcessYield })
    };

    internal static IReadOnlyList<TalentAbility> Abilities(TalentDomain domain) =>
        domain is >= TalentDomain.Game and <= TalentDomain.Hardware ? DomainAbilities[(int)domain] : Array.Empty<TalentAbility>();

    internal static bool IsNonGameAbility(TalentAbility ability) =>
        ability is >= TalentAbility.SoftwareArchitecture and <= TalentAbility.ProcessYield;

    internal static bool ValidSpecializations(TalentDomain primary, TalentDomain secondary1, TalentDomain secondary2) =>
        primary is >= TalentDomain.Game and <= TalentDomain.Hardware &&
        secondary1 is >= TalentDomain.None and <= TalentDomain.Hardware &&
        secondary2 is >= TalentDomain.None and <= TalentDomain.Hardware &&
        primary != secondary1 && primary != secondary2 &&
        (secondary2 == TalentDomain.None || secondary2 != secondary1);

    // Numeric §4.1–4.3. The last Master step includes level 92, and remains open at the achievement gate.
    private static readonly int[] RankStarts = { 0, 7, 14, 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, 75, 80, 84, 88, 93 };
    private static readonly int[] GradeStarts = { 0, 20, 35, 50, 65, 80, 93, 101 };
    private static readonly int[] BasePay = { 3000, 5000, 8500, 14000, 24000, 60000, 96000 };
    private static readonly double[] Output = { .50, .70, .90, 1.15, 1.45, 1.90, 2.50 };
    private static readonly double[] Defects = { 1.50, 1.20, 1.00, .85, .70, .55, .40 };
    private static readonly double[] Scarcity = { 1, 1, 1, 1.05, 1.12, 1.25, 1.50 };
    private static readonly int[] StockScaleTenths = { 2, 4, 7, 10, 15, 20, 30 };

    internal static TalentRankProgress Evaluate(int level, int industryAchievements, int experience = 0, int maxRank = MaximumRank)
    {
        level = Math.Clamp(level, 0, MaximumLevel);
        int rank = level >= 93 && industryAchievements > 0
            ? 18 + Math.Min(2, industryAchievements - 1)
            : Math.Min(17, Array.FindLastIndex(RankStarts, start => start <= level));
        int cappedRank = Math.Min(rank, Math.Clamp(maxRank, 0, MaximumRank));
        int progress;
        if (cappedRank < rank || rank >= 18) progress = cappedRank < rank || rank == MaximumRank ? MaximumProgress : 0;
        else
        {
            double fraction = Math.Clamp(experience, 0, MaximumProgress) / (double)ExperienceToNext(level);
            double span = RankStarts[rank + 1] - RankStarts[rank];
            progress = Math.Clamp((int)((level - RankStarts[rank] + fraction) / span * 1000), 0, MaximumProgress);
        }
        return new(cappedRank / 3, cappedRank % 3, progress);
    }

    // Numeric §4.2. XP is awarded as integer points; half-point level thresholds round up.
    internal static int ExperienceToNext(int level) => (120 + 11 * Math.Clamp(level, 0, MaximumLevel) + 1) / 2;

    internal static double OutputMultiplier(int rank) => Output[rank / 3] * SmallStep(rank);
    internal static double DefectMultiplier(int rank) => Defects[rank / 3];
    internal static double ScarcityMultiplier(int rank) => Scarcity[rank / 3];
    private static double SmallStep(int rank) => 1 + .06 * (rank % 3);

    internal static double EffectivePersonMonths(int rank, int level, double attendance, double efficiency) =>
        (.5 + .5 * Math.Clamp(level, 0, MaximumLevel) / MaximumLevel) * OutputMultiplier(rank) * attendance * efficiency;

    internal static double MarketPay(int rank, int level, double regionalIndex)
    {
        int grade = rank / 3;
        double mid = (GradeStarts[grade] + GradeStarts[grade + 1] - 1) / 2d;
        double halfWidth = mid - GradeStarts[grade];
        double ability = Math.Clamp(.85 + .3 * (level - mid) / halfWidth, .7, 1.15);
        return BasePay[grade] * SmallStep(rank) * ability * ScarcityMultiplier(rank) * regionalIndex;
    }

    // Numeric §4.4, integer headcount under the stated per-domain upper bound.
    internal static int StockLimit(int grade, int year)
    {
        int scale = StockScaleTenths[Math.Clamp((year - 1960) / 10, 0, StockScaleTenths.Length - 1)];
        return grade switch { 5 => 3 * scale / 10, 6 => scale / 10, _ => int.MaxValue };
    }
}

internal sealed partial class TalentProfile
{
    private readonly Dictionary<TalentAbility, TalentAbilityProgress> _abilities = new();
    private TalentRankProgress _rank;
    private Dictionary<(int Month, TalentAbility Ability), double> _founderPractice;
    private Dictionary<TalentAbility, double> _founderAnnualPractice;
    private int _lastFounderPracticeCloseMonth = -1;
    private int _founderPracticeYear;
    private int _lastFounderGrowthYear;
    internal bool FounderSpecializationsChanged { get; private set; }
    internal int Grade => _rank.Grade;
    internal int Step => _rank.Step;
    internal int Rank => _rank.Rank;
    internal int PromotionProgress => _rank.Progress;
    internal int IndustryAchievements { get; set; }
    internal int PotentialThousandths { get; set; } = 1000;
    internal TalentDomain PrimaryDomain { get; set; } = TalentDomain.Game;
    internal TalentDomain SecondaryDomain1 { get; set; } = TalentDomain.None;
    internal TalentDomain SecondaryDomain2 { get; set; } = TalentDomain.None;
    private TalentAbilityProgress PrimaryAbility => TalentProgression.Abilities(PrimaryDomain)
        .Select(Ability).OrderByDescending(a => a.Level).ThenByDescending(a => a.Experience).FirstOrDefault();
    internal int PrimaryLevel => PrimaryAbility.Level;

    internal TalentAbilityProgress Ability(TalentAbility ability) => _abilities.GetValueOrDefault(ability);
    internal void SetAbility(TalentAbility ability, int level, int exp = 0)
    {
        if (!Enum.IsDefined(ability)) return;
        level = Math.Clamp(level, 0, TalentProgression.MaximumLevel);
        exp = level == TalentProgression.MaximumLevel ? 0 : Math.Clamp(exp, 0, TalentProgression.MaximumProgress);
        if (level == 0 && exp == 0) _abilities.Remove(ability);
        else _abilities[ability] = new(level, exp);
    }

    internal void EvaluateRank(int maxRank = TalentProgression.MaximumRank)
    {
        var primary = PrimaryAbility;
        _rank = TalentProgression.Evaluate(primary.Level, IndustryAchievements, primary.Experience, maxRank);
    }

    internal bool HasDomain(TalentDomain domain) => domain != TalentDomain.None &&
        (domain == PrimaryDomain || domain == SecondaryDomain1 || domain == SecondaryDomain2);

    internal bool CanChangeFounderSpecializations(TalentDomain primary, TalentDomain secondary1, TalentDomain secondary2) =>
        !FounderSpecializationsChanged && TalentProgression.ValidSpecializations(primary, secondary1, secondary2) &&
        (primary, secondary1, secondary2) != (PrimaryDomain, SecondaryDomain1, SecondaryDomain2) &&
        (primary != PrimaryDomain || secondary1 != SecondaryDomain2 || secondary2 != SecondaryDomain1);

    internal bool ConfirmFounderSpecializations(TalentDomain primary, TalentDomain secondary1, TalentDomain secondary2)
    {
        if (!CanChangeFounderSpecializations(primary, secondary1, secondary2)) return false;
        (PrimaryDomain, SecondaryDomain1, SecondaryDomain2) = (primary, secondary1, secondary2);
        FounderSpecializationsChanged = true;
        EvaluateRank();
        return true;
    }

    internal void RecordFounderPractice(TalentAbility ability, int month, double weight)
    {
        if (month <= _lastFounderPracticeCloseMonth || !Enum.IsDefined(ability) || !double.IsFinite(weight) || weight <= 0) return;
        var key = (month, ability);
        var practice = _founderPractice ??= new();
        practice[key] = Math.Min(1, practice.GetValueOrDefault(key) + weight);
    }

    internal TalentAbility? SettleFounderPractice(int year, int closingMonth, Func<double, double> chance, double growthRoll, double abilityRoll)
    {
        if (year <= 0 || year < _founderPracticeYear || closingMonth <= _lastFounderPracticeCloseMonth) return null;
        if (year != _founderPracticeYear)
        {
            _founderPracticeYear = year;
            _founderAnnualPractice?.Clear();
        }
        _lastFounderPracticeCloseMonth = closingMonth;
        if (_founderPractice == null || _founderPractice.Count == 0) return null;
        _founderAnnualPractice ??= new();
        var closed = _founderPractice.Where(row => row.Key.Month <= closingMonth).OrderBy(row => row.Key.Ability).ToArray();
        var eligible = new List<(TalentAbility Ability, double Weight)>();
        foreach (var row in closed)
        {
            _founderPractice.Remove(row.Key);
            if (row.Key.Month != closingMonth) continue;
            var ability = row.Key.Ability;
            double annual = _founderAnnualPractice.GetValueOrDefault(ability) + row.Value;
            _founderAnnualPractice[ability] = annual;
            if (annual >= .75 && Ability(ability).Level < F19AbilityLimit(ability, founder: true))
                eligible.Add((ability, annual * row.Value));
        }
        double total = eligible.Sum(row => row.Weight);
        if (_lastFounderGrowthYear == year || total <= 0 || growthRoll >= chance(total)) return null;

        _lastFounderGrowthYear = year;
        double pick = abilityRoll * total;
        foreach (var row in eligible)
        {
            pick -= row.Weight;
            if (pick < 0) return GrowFounderAbility(row.Ability);
        }
        return GrowFounderAbility(eligible[^1].Ability);
    }

    private TalentAbility GrowFounderAbility(TalentAbility ability)
    {
        var current = Ability(ability);
        int nextLevel = current.Level + 1;
        int experience = nextLevel >= F19AbilityLimit(ability, founder: true)
            ? 0 : Math.Min(current.Experience, TalentProgression.ExperienceToNext(nextLevel) - 1);
        SetAbility(ability, nextLevel, experience);
        EvaluateRank();
        return ability;
    }

    internal double OutputMultiplier => TalentProgression.OutputMultiplier(Rank);
    internal double DefectMultiplier => TalentProgression.DefectMultiplier(Rank);
    internal double EffectivePersonMonths(TalentAbility ability, double attendance, double efficiency) =>
        TalentProgression.EffectivePersonMonths(Rank, Ability(ability).Level, attendance, efficiency);

    internal void Grow(TalentAbility ability, double attendance, double efficiency, bool hasRelevantMentor, bool founder = false)
    {
        if (attendance <= 0 || efficiency <= 0) return;
        double points = 100 * Math.Clamp(attendance, 0, 1) * efficiency * Math.Clamp(PotentialThousandths, 700, 1400) / 1000 *
            (hasRelevantMentor ? 1.25 : 1);
        GrantExperience(ability, (int)Math.Round(Math.Clamp(points, 0, int.MaxValue), MidpointRounding.AwayFromZero), founder);
    }

    internal bool HasSpecializationFor(TalentAbility ability) => TalentProgression.Abilities(PrimaryDomain).Contains(ability) ||
        TalentProgression.Abilities(SecondaryDomain1).Contains(ability) || TalentProgression.Abilities(SecondaryDomain2).Contains(ability);

    internal int F19AbilityLimit(TalentAbility ability, bool founder = false) =>
        (founder && TalentProgression.IsNonGameAbility(ability) || HasSpecializationFor(ability)) ? TalentProgression.MaximumLevel : 19;

    internal void GrantExperience(TalentAbility ability, int points, bool founder = false)
    {
        if (!Enum.IsDefined(ability) || points <= 0) return;
        var current = Ability(ability);
        // Talent §3.2 limits talents outside their specializations to low levels (§4.1 Junior ends at 19).
        int limit = F19AbilityLimit(ability, founder);
        if (current.Level >= limit) return;
        int level = current.Level;
        long remaining = (long)current.Experience + points;
        while (level < limit && remaining >= TalentProgression.ExperienceToNext(level))
            remaining -= TalentProgression.ExperienceToNext(level++);
        SetAbility(ability, level, level == limit ? 0 : (int)remaining);
    }
}
