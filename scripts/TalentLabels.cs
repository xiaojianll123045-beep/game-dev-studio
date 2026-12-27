using System.Linq;

internal sealed partial class TalentProfile
{
    internal string RankLabel => RankName(Rank);
    internal static string RankName(int rank) => Loc.Tr($"talent.levels.rank.{rank}");
    internal string PrimaryDomainLabel => DomainLabel(PrimaryDomain);
    internal static string DomainLabel(TalentDomain domain) => Loc.Tr($"talent.levels.domain.{(int)domain}");
    internal string SpecialtiesLabel => string.Join(" · ", new[] { PrimaryDomain, SecondaryDomain1, SecondaryDomain2 }
        .Where(domain => domain != TalentDomain.None).Distinct().Select(DomainLabel));

    internal static string AbilityLabel(TalentAbility ability) => (int)ability < 6
        ? ((SkillType)ability).Name() : Loc.Tr($"talent.levels.ability.{(int)ability}");

    internal static int AbilityBand(int level) => level switch { < 20 => 0, < 50 => 1, < 80 => 2, < 93 => 3, _ => 4 };
    internal static string BandLabel(int band) => Loc.Tr($"talent.levels.band.{band}");

    internal string AbilityDetails(TalentAbility ability)
    {
        var progress = Ability(ability);
        return Loc.TrF("talent.levels.detail", AbilityLabel(ability), progress.Level, progress.Experience);
    }
}
