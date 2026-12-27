using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private sealed record TalentCovenantPolicy(int Months, double MonthlyReplacement);
    private static readonly Lazy<Dictionary<string, TalentCovenantPolicy>> TalentCovenantPolicies = new(() =>
        JsonSerializer.Deserialize<Dictionary<string, TalentCovenantPolicy>>(
            Godot.FileAccess.GetFileAsString("res://scripts/fix_f20_noncompete.json"))
        ?? throw new JsonException("Missing talent covenant policies"));

    private TalentCovenantPolicy CovenantPolicy(string region) =>
        TalentCovenantPolicies.Value.GetValueOrDefault(region ?? "") ?? TalentCovenantPolicies.Value["default"];

    private string TalentWorkRegion(Employee employee) => EcoOfficeEmployeeRegion(employee.Id) ??
        (_workplace?.People.GetValueOrDefault(employee.Id) is {} assignment
            ? _workSites.GetValueOrDefault(assignment.Campus, HomeRegion) : HomeRegion);

    private string TalentEmployerRegion(string employer) => employer == TalentMarket.Player ? HomeRegion :
        TalentStudio(employer) is {} studio ? StudioOfficeRegion(studio) ?? HomeRegion : null;

    private bool TalentEmployerHasBusiness(string employer, TalentMarketDomain domain)
    {
        if (employer == TalentMarket.Player) {
            if (domain == TalentMarketDomain.Games) return true;
            if (domain == TalentMarketDomain.Software && SoftwareWorkbenchProjects().Length > 0) return true;
            if (!HasIndustryCampaign) return false;
            if (Empire.Divisions.Any(d => AssetTalentDomain(d.Kind) == domain)) return true;
            return domain switch {
                TalentMarketDomain.Languages => LanguageResearch.Projects.Any(p => p.CompanyId == ProductResearchCompany),
                TalentMarketDomain.Systems => OsProjects.Projects.Any(p => p.CompanyId == ProductResearchCompany),
                TalentMarketDomain.Hardware => Hardware.Products.Count > 0,
                _ => false
            };
        }
        if (TalentStudio(employer) is not {} rival) return false;
        if (domain == TalentMarketDomain.Games && (rival.Releases.Any() || _competitor.UpcomingReleases.Any(r => r.studio == rival)))
            return true;
        return domain == (HasIndustryCampaign ? RivalHiringDomain(FindRivalFirm(employer)) : TalentMarketDomain.Games);
    }

    private static TalentNonCompete IncumbentCovenant(TalentApplicant person, string employer, string region) =>
        person.NonCompete ?? (person.NonCompeteUntil >= 0 && person.NonCompeteSalary > 0 && region != null
            ? new(employer, person.Domain, region, person.NonCompeteSalary) : null);

    private TalentNonCompete PlayerTalentCovenant(Employee employee) => employee.Hr.NonCompete ??
        (employee.Hr.NonCompeteUntil >= 0 && employee.Hr.NonCompeteSalary > 0
            ? new(TalentMarket.Player, AutomationTalentDomain(employee), TalentWorkRegion(employee), employee.Hr.NonCompeteSalary)
            : null);

    private TalentNonCompete CovenantForDeparture(TalentNonCompete term, string company, int month)
    {
        if (term == null) return null;
        if (term.Until >= 0) return term.Until > month ? term : null;
        if (term.Employer != company) return null;
        var policy = CovenantPolicy(term.Region);
        if (policy.Months <= 0 || !TalentEmployerHasBusiness(company, term.Domain)) return null;
        int cost = (int)Math.Min(int.MaxValue, Math.Ceiling(term.Salary * policy.Months * policy.MonthlyReplacement));
        bool paid = company == TalentMarket.Player ? PayMarketFee(cost) :
            TalentStudio(company) is {} studio && PayRivalMarketFee(studio, cost);
        return paid ? term with { Until = month + policy.Months } : null;
    }

    private TalentApplicant ReleaseMarketIncumbent(TalentApplicant person, string employer, int month)
    {
        if (HasIndustryCampaign && person.Contract?.StartsWith("scientist/", StringComparison.Ordinal) == true &&
            MarketRivals.Scientists.Find(s => s.Employer == employer && "scientist/" + s.Name == person.Contract) is {} scientist) {
            scientist.MarketPersonId = person.Id;
            scientist.Employer = "";
        }
        return person with {
            NonCompete = CovenantForDeparture(IncumbentCovenant(person, employer, TalentEmployerRegion(employer)), employer, Math.Min(GameMonth, month)),
            NonCompeteUntil = -1, NonCompeteSalary = 0
        };
    }

    private bool CanJoinTalentEmployer(TalentNonCompete term, string target, TalentMarketDomain job, int month) =>
        term == null || term.Until >= 0 && term.Until <= month || term.Employer == target || term.Domain != job ||
        term.Region != TalentEmployerRegion(target) || CovenantPolicy(term.Region).Months <= 0 ||
        term.Employer != TalentMarket.Player && TalentStudio(term.Employer) == null ||
        !TalentEmployerHasBusiness(target, job);

    private bool CanRecruitMarketApplicant(TalentApplicant person, string target, TalentMarketDomain job, int month)
    {
        return (!HasIndustryCampaign || !MarketRivals.Scientists.Any(s => person.Id > 0 && s.MarketPersonId == person.Id)) &&
            CanJoinTalentEmployer(ApplicantCovenant(person, month), target, job, month);
    }

    private TalentNonCompete ApplicantCovenant(TalentApplicant person, int month) => person.NonCompete ??
        (person.NonCompeteUntil > month && person.Origin != null && TalentEmployerRegion(person.Origin) is {} region
            ? new(person.Origin, person.Domain, region, person.NonCompeteSalary, person.NonCompeteUntil) : null);

    private bool LegacyTalentTransferAllowed(AIStudio source, string contract)
    {
        if (!HasIndustryCampaign || contract == null || Recruitment.Roster(source.Name).FirstOrDefault(p => p.Contract == contract) is not {} person)
            return true;
        return TalentReleaseFee(person, source.Name, TalentMarket.Player) == 0;
    }

    internal readonly record struct TalentCovenantReleasePreview(int Fee, string Reason)
    {
        internal bool Available => Reason == null;
    }

    internal TalentCovenantReleasePreview PreviewTalentCovenantRelease(long personId) => QuoteTalentCovenantRelease(personId, null);
    internal bool TryReleaseTalentCovenant(long personId) => ReleaseTalentCovenant(personId, null);

    private TalentCovenantReleasePreview QuoteTalentCovenantRelease(long personId, AIStudio buyer)
    {
        var person = Recruitment.Applicants.FirstOrDefault(p => p.Id == personId);
        string employer = buyer?.Name ?? TalentMarket.Player;
        if (person == null || _gameOver || buyer == null && ModDecisionReadOnly || ApplicantCovenant(person, GameMonth) is not {} term ||
            CanJoinTalentEmployer(term, employer, person.Domain, GameMonth)) return new(0, Loc.Tr("climate.unavailable"));
        int fee = (int)Math.Min(int.MaxValue, Math.Ceiling(TalentHrRules.NonCompetePenalty(term.Salary)));
        return new(fee, (buyer == null ? (double)_res.Money : (double)buyer.Wallet.Available) < fee ? Loc.Tr("ui.insufficient_funds") : null);
    }

    private bool ReleaseTalentCovenant(long personId, AIStudio buyer)
    {
        var quote = QuoteTalentCovenantRelease(personId, buyer);
        if (!quote.Available) return false;
        var person = Recruitment.Applicants.First(p => p.Id == personId);
        string beneficiary = ApplicantCovenant(person, GameMonth).Employer;
        if (!(buyer == null ? PayMarketFee(quote.Fee) : PayRivalMarketFee(buyer, quote.Fee))) return false;
        CreditTalentReleaseFee(beneficiary, quote.Fee);
        return Recruitment.ClearApplicantCovenant(personId);
    }

    private int TalentReleaseFee(TalentApplicant person, string employer, string target)
    {
        var term = IncumbentCovenant(person, employer, TalentEmployerRegion(employer));
        if (CanJoinTalentEmployer(term, target, person.Domain, GameMonth)) return 0;
        return (int)Math.Min(int.MaxValue, Math.Ceiling(TalentHrRules.NonCompetePenalty(term.Salary)));
    }

    private TalentApplicant PrepareRivalMarketHire(TalentHire hire)
    {
        var person = hire.Person with { Name = hire.Person.Name ?? MarketPersonName(hire.Person), Contract = MarketContract(hire.Person.Id) };
        if (person.NonCompete is { Until: var until } && (until < 0 || until > GameMonth)) return person;
        string region = TalentEmployerRegion(hire.Company);
        if (person.Rank < TalentMarket.SearchMinRank || region == null || CovenantPolicy(region).Months <= 0 ||
            !TalentEmployerHasBusiness(hire.Company, person.Domain)) return person;
        return person with { NonCompete = new(hire.Company, person.Domain, region, person.Salary),
            NonCompeteUntil = -1, NonCompeteSalary = 0, Satisfaction = Math.Max(0, person.Satisfaction - 12) };
    }

    private void CreditTalentReleaseFee(string beneficiary, double fee)
    {
        if (beneficiary == TalentMarket.Player) _res.EarnMoney((float)fee, "salary");
        else TalentStudio(beneficiary)?.PostCash(fee, StudioCashKind.Payroll, "noncompete", exact: (decimal)fee);
    }

    internal readonly record struct TalentNonCompetePreview(int Months, double DepartureCompensation, double ReleaseFee, string Reason, string Region = null)
    {
        internal bool Available => Reason == null;
    }

    internal TalentNonCompetePreview PreviewTalentNonCompete(Employee employee)
    {
        if (employee == null || employee.IsFounder || _gameOver || ModDecisionReadOnly || !_empMgr.Employees.Contains(employee) ||
            PlayerTalentCovenant(employee) is {} term && (term.Until < 0 || term.Until > GameMonth))
            return new(0, 0, 0, Loc.Tr("climate.unavailable"));
        string region = TalentWorkRegion(employee);
        var policy = CovenantPolicy(region);
        if (policy.Months == 0 || !TalentEmployerHasBusiness(TalentMarket.Player, AutomationTalentDomain(employee)))
            return new(0, 0, 0, Loc.Tr("climate.unavailable"));
        return new(policy.Months, Math.Ceiling(employee.Salary * policy.Months * policy.MonthlyReplacement),
            TalentHrRules.NonCompetePenalty(employee.Salary), null, region);
    }

    internal bool SignTalentNonCompete(Employee employee)
    {
        if (!PreviewTalentNonCompete(employee).Available) return false;
        employee.Hr.NonCompete = new(TalentMarket.Player, AutomationTalentDomain(employee), TalentWorkRegion(employee), employee.Salary);
        employee.Hr.NonCompeteUntil = -1;
        employee.Hr.NonCompeteSalary = 0;
        employee.ChangeDepartureIntent(12);
        return true;
    }

    internal double TalentCompetitionPenalty(Employee employee, string buyer = null)
    {
        var term = PlayerTalentCovenant(employee);
        return term != null && (buyer == null || !CanJoinTalentEmployer(term, buyer, AutomationTalentDomain(employee), GameMonth))
            ? TalentHrRules.NonCompetePenalty(term.Salary) : 0;
    }
}
