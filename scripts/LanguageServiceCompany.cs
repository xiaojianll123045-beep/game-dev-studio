using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public sealed record TranslationOwner(string TeamId = null, string Vendor = null);

public partial class Employee
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int TranslationMonthKey { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int TranslationHours { get; set; }
}

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LanguageServiceProvider { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, TranslationOwner> TranslationOwners { get; set; }
}

public partial class GameManager
{
    // One shared quarter-time budget per employee, including multilingual staff on several titles.
    internal int EcoTranslationHours(Employee person) =>
        person.TranslationMonthKey == GameMonth + 1 ? person.TranslationHours : 0;

    internal static int EcoTranslationAllocation(int remainingAttendanceHours, int spent, int requested) =>
        Math.Clamp((remainingAttendanceHours + spent) / 4 - spent, 0, Math.Max(0, requested));

    internal void EcoAllocateTranslationHours(int daysPerMonth)
    {
        if (!HasIndustryCampaign || daysPerMonth <= 0) return;
        var queue = CommissionProjects().SelectMany(game => game.Commissions)
            .Where(o => o.B07AwaitingDelivery && !EcoLocalizationReady(o))
            .OrderBy(o => o.Signed).ThenBy(o => o.Scheduled);
        foreach (var order in queue)
        {
            var terms = order.Localization;
            var team = _teamMgr.Teams.FirstOrDefault(t => t.DesktopId == terms.Scope.Owner.TeamId);
            if (team == null) continue;
            foreach (var member in team.Members)
            {
                if (terms.CompletedHours >= terms.StaffHours) break;
                if (!ServiceLanguages(member).Contains(terms.Scope.Language)) continue;
                int spent = EcoTranslationHours(member);
                int scheduled = Math.Max(0, daysPerMonth - team.VacationDaysThisMonth);
                int available = (int)Math.Round(team.ProductionAttendance(member, daysPerMonth) * scheduled * 8);
                int take = EcoTranslationAllocation(available, spent, terms.StaffHours - terms.CompletedHours);
                if (take <= 0) continue;
                member.TranslationMonthKey = GameMonth + 1;
                member.TranslationHours = spent + take;
                terms.CompletedHours += take;
            }
        }
    }

    // Regional profiles list the primary language first. A job in a region does not grant every minority language.
    private string[] ServiceLanguages(CareerExperience career, string region) =>
        (career?.History ?? []).Select(job => job.Region).Append(career?.OriginRegion).Append(region)
            .Where(id => !string.IsNullOrEmpty(id)).Distinct(StringComparer.Ordinal)
            .Select(id => GameLocalizationLanguages(id).FirstOrDefault()).Where(code => code != null)
            .Distinct(StringComparer.Ordinal).ToArray();

    internal string[] ServiceLanguages(Employee employee) =>
        ServiceLanguages(employee.Hr.Career, HasIndustryCampaign ? TalentWorkRegion(employee) : "NA");

    internal string[] ServiceLanguages(TalentApplicant person) =>
        ServiceLanguages(person.Career, CareerApplicantRegion(person));

    private static string ServiceLanguageLabel(string code)
    {
        int index = Array.IndexOf(Loc.LangNames, code);
        return index < 0 ? code : Loc.LangLabels[index];
    }

    private static string RecruitmentLanguageLine(string[] codes) =>
        TalentT("掌握语言", "Languages") + " · " + string.Join(" / ", codes.Select(ServiceLanguageLabel));

    private void OfferLanguageServiceContract()
    {
        if (!HasIndustryCampaign || !Founder.HasCreated || TeachingFirstContract ||
            OpeningSnapshot?.ServicesOnly == true && !WorldTechnology.IsAvailable("device.Desktop")) return;
        var languages = RegionalMarket.Regions.SelectMany(id => GameLocalizationLanguages(id)).Distinct().ToArray();
        if (languages.Length == 0) return;
        string target = languages[GameMonth % languages.Length];
        OutsourceTaskPool.RemoveAll(task => !task.Accepted && task.LocalizationTarget != null);
        F17PublishNamedOutsource(new() {
            Name = Loc.Tr("industry.outsourcing.localization") + " · " + ServiceLanguageLabel(target),
            Description = Loc.Tr("industry.outsourcing.localization"), LocalizationTarget = target,
            Duration = 1, Remaining = 1, RequiredSkill = SkillType.Program, RequiredLevel = 1,
            Reward = F17ServiceFee(CommissionService.Localization), Difficulty = FixF17Balance.Value.NamedWorkDifficulty
        });
    }

    private float LanguageServiceExpertise(Team team, string language, int days) =>
        team.Members.Where(e => ServiceLanguages(e).Contains(language))
            .Sum(e => team.ProductionAttendance(e, days) * (1 + e.GetSkillLevel(SkillType.Planning)));

    internal TranslationOwner SavedTranslationOwner(string language) =>
        Industry.TranslationOwners?.GetValueOrDefault(language);

    private bool TranslationOwnerAvailable(string language, TranslationOwner owner) => owner switch
    {
        null => true,
        { TeamId: string id, Vendor: null } => _teamMgr.Teams.Any(team => team.DesktopId == id &&
            team.Members.Any(e => ServiceLanguages(e).Contains(language))),
        { TeamId: null, Vendor: string vendor } => CommissionMarketProviders().Contains(vendor),
        _ => false
    };

    internal bool SaveTranslationOwner(string language, TranslationOwner owner)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || _gameOver || !Loc.LangNames.Contains(language) ||
            !TranslationOwnerAvailable(language, owner)) return false;
        if (owner == null) Industry.TranslationOwners?.Remove(language);
        else (Industry.TranslationOwners ??= new(StringComparer.Ordinal))[language] = owner;
        return true;
    }
}
