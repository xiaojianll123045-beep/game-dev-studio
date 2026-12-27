using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

public partial class GameManager
{
    private const string AutomationHiringKey = "studio";
    internal static TalentMarketDomain AutomationTalentDomain(Employee employee) =>
        employee.Talent.PrimaryDomain == TalentDomain.None ? TalentMarketDomain.Games : (TalentMarketDomain)employee.Talent.PrimaryDomain;

    private int AutomationStaffGap()
    {
        int staff = _empMgr.Employees.Count(e => !e.IsFounder);
        int signed = Recruitment.Pending.Count(h => h.Company == TalentMarket.Player);
        int retiring = _empMgr.Employees.Count(e => !e.IsFounder && e.IsRetirementDepartureDue(GameMonth + 1, completedFirstDay: true));
        return Math.Max(0, Math.Max(0, Automation.Recruitment.TargetEmployees) - staff - signed - InFlightAutomaticTalentOffers().Count() + retiring);
    }

    internal IReadOnlyDictionary<TalentMarketDomain, int> AutomationPoachingReservations() => InFlightAutomaticTalentOffers()
        .Select(offer => Recruitment.Roster(offer.Company).First(p => p.Id == offer.Person).Domain)
        .GroupBy(domain => domain).ToDictionary(group => group.Key, group => group.Count());

    internal (int WaitingToStart, double BudgetCommitted) AutomationRecruitingCommitments() =>
        (Recruitment.Pending.Count(h => h.Company == TalentMarket.Player), Automation.HiringCost);

    private int AutomationDomainSeatsRemaining(TalentMarketDomain domain, IReadOnlyDictionary<TalentMarketDomain, int> reservations)
    {
        int limit = Math.Max(0, Automation.Recruitment.DomainCaps.GetValueOrDefault(domain, int.MaxValue));
        return Math.Max(0, limit - _empMgr.Employees.Count(e => !e.IsFounder && AutomationTalentDomain(e) == domain) -
            Recruitment.Pending.Count(h => h.Company == TalentMarket.Player && h.Person.Domain == domain) - reservations.GetValueOrDefault(domain));
    }

    private void ClearAutomationRecruitInbox()
    {
        foreach (var kind in new[] { InboxEventKind.AutomationHiringShortage, InboxEventKind.AutomationWageCap, InboxEventKind.AutomationLayoffs })
            ResolveInboxItem(kind, AutomationHiringKey);
        Automation.HiringShortage = Automation.WageShortage = 0;
        Automation.Layoffs.Clear();
    }

    internal AutomationPreview AutomationRecruitPreview()
    {
        int count = AutomationStaffGap();
        if (count == 0) return new(0, 0);
        var rule = Automation.Recruitment;
        var reservations = AutomationPoachingReservations();
        var pool = B11RecruitCandidates(GameMonth + 1, rule.MinRank, rule.MaxRank).GroupBy(p => p.Domain)
            .ToDictionary(group => group.Key, group => group.Count());
        var domains = B11RecruitmentDomains(count).Select(domain => (pool.GetValueOrDefault(domain), AutomationDomainSeatsRemaining(domain, reservations)));
        double cash = HasIndustryCampaign ? Math.Min(GovernanceCash, _res.Money) : _res.Money;
        int possible = B11HiringRules.B11PreviewRecruitCount(count, Math.Min(AutomationState.Limit(rule.Budget), cash), domains);
        return new(possible, possible == 0 && Enum.GetValues<TalentMarketDomain>().All(d => AutomationDomainSeatsRemaining(d, reservations) == 0) ? 0 : null);
    }

    private bool PayAutomationRecruitment(int amount)
    {
        return Automation.B11TrySpendHiring(GameMonth, amount, () => amount == 0 ||
            (HasIndustryCampaign ? PayDivisionCash(amount, "salary") : _res.SpendMoney(amount, "salary")));
    }

    private void PrepareAutomationLayoffs()
    {
        var rule = Automation.Recruitment;
        var eligible = _empMgr.Employees.Where(e => !e.IsFounder).ToArray();
        int excess = rule.AllowLayoffs ? Math.Max(0, eligible.Length - Math.Max(0, rule.TargetEmployees)) : 0;
        Automation.Layoffs = eligible.OrderBy(e => e.MonthsEmployed).ThenBy(e => e.HighScoreProjects).ThenBy(e => e.ProjectsCompleted)
            .ThenBy(e => e.Id).Take(excess).Select(e => e.Id).ToList();
        UpdateAutomationInbox(InboxEventKind.AutomationLayoffs, Automation.Layoffs.Count > 0, AutomationHiringKey,
            Automation.Layoffs.Count.ToString(CultureInfo.CurrentCulture));
    }

    internal bool ConfirmAutomationLayoffs()
    {
        var automation = Automation;
        if (_closingMonth || !automation.RecruitEnabled || !automation.Recruitment.AllowLayoffs || automation.Layoffs.Count == 0) return false;
        var approved = automation.Layoffs.ToHashSet();
        var eligible = _empMgr.Employees.Where(e => !e.IsFounder).ToArray();
        int excess = Math.Max(0, eligible.Length - Math.Max(0, automation.Recruitment.TargetEmployees));
        var staff = eligible.Where(e => approved.Contains(e.Id)).OrderBy(e => e.MonthsEmployed).ThenBy(e => e.Id).Take(excess).ToArray();
        if (staff.Length == 0) { PrepareAutomationLayoffs(); return false; }
        var terms = EmployeeStaffingCosts.OrdinarySeveranceTerms;
        long quoted = staff.Sum(e => StaffDismissalCost(e, terms));
        if ((HasIndustryCampaign ? Math.Min(GovernanceCash, _res.Money) : _res.Money) < quoted) return false;
        int dismissed = 0;
        long paid = 0;
        foreach (var employee in staff)
        {
            long fee = StaffDismissalCost(employee, terms);
            if (!_empMgr.DismissEmployee(employee, terms)) break;
            dismissed++;
            paid += fee;
        }
        PrepareAutomationLayoffs();
        if (dismissed > 0) AutomationAction("layoff", count: dismissed, cost: paid);
        return dismissed > 0;
    }

    private void AttemptAutomationPoaching(TalentMarketDomain[] domains, int remaining, int premium)
    {
        var automation = Automation;
        var rule = automation.Recruitment;
        if (!HasIndustryCampaign || !rule.AllowPoaching || rule.Quality < 60 || automation.HiringShortage < 2 || remaining <= 0) return;
        foreach (var id in automation.Poaching.Keys.Where(id => !TalentHr.RivalOffers.Any(o => o.Person == id)).ToArray())
            automation.Poaching.Remove(id);
        double premiumCap = Math.Min((rule.WageCap - 100) / 100d, TalentHrRules.OfferPremium(TalentAiLevel));
        var candidates = _competitor.Studios.Where(s => s.IsOperating && !s.IsAcquired)
            .SelectMany(s => Recruitment.Roster(s.Name).Select(p => (Company: s.Name, Person: p)))
            .Where(x => domains.Contains(x.Person.Domain) && x.Person.Rank >= rule.MinRank && x.Person.Rank <= rule.MaxRank &&
                !automation.Poaching.ContainsKey(x.Person.Id))
            .OrderByDescending(x => x.Person.Ability).ThenBy(x => x.Person.Id).ThenBy(x => x.Company, StringComparer.Ordinal);
        foreach (var (company, person) in candidates)
        {
            int market = MarketWage(person);
            double offered = Math.Floor(market * (1 + Math.Min(premiumCap, premium / 100d)));
            if (offered <= person.Salary || offered >= int.MaxValue) continue;
            int searchWage = PlayerTalentSearchWage(person.Id);
            var quote = QuoteTalentedTransfer(company, person.Id, (float)offered, null, searchWage);
            if (!quote.Available) continue;
            double committed = quote.Commitment;
            if (committed > AutomationState.Limit(rule.Budget) - automation.HiringCost) continue;
            if (!TrySubmitTalentPoaching(company, person.Id, (float)offered, null, searchWage, automatic: true)) continue;
            automation.Poaching[person.Id] = company;
            AutomationAction("poach", company, 1, quote.Deposit + quote.OutreachFee);
            break;
        }
    }

    // The diplomacy/HR producer calls this only when there is a real external response.
    internal bool RecordAutomationPoachingResponse(long personId, string company)
    {
        if (!Automation.Poaching.TryGetValue(personId, out string source) || company != source) return false;
        RecordInboxItem(InboxEventKind.AutomationPoachingResponse, personId.ToString(CultureInfo.InvariantCulture), company);
        return true;
    }

    internal void ResolveAutomationPoachingResponse(long personId) =>
        ResolveInboxItem(InboxEventKind.AutomationPoachingResponse, personId.ToString(CultureInfo.InvariantCulture));

    internal void RunAutomationHiring()
    {
        var automation = Automation;
        if (automation.RecruitMonth >= GameMonth) return;
        automation.RecruitMonth = GameMonth;
        if (!automation.RecruitEnabled || !ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem)) return;
        automation.BeginMonth(GameMonth);
        PrepareAutomationLayoffs();
        var rule = automation.Recruitment;
        int gap = AutomationStaffGap();
        if (gap == 0)
        {
            automation.HiringShortage = automation.WageShortage = 0;
            UpdateAutomationInbox(InboxEventKind.AutomationHiringShortage, false, AutomationHiringKey, "");
            UpdateAutomationInbox(InboxEventKind.AutomationWageCap, false, AutomationHiringKey, "");
            return;
        }

        var reservations = AutomationPoachingReservations();
        var pool = B11RecruitCandidates(GameMonth, rule.MinRank, rule.MaxRank).GroupBy(p => p.Domain).ToDictionary(g => g.Key, g => g.Count());
        var domains = B11RecruitmentDomains(gap);
        int Cap(TalentMarketDomain d) => AutomationDomainSeatsRemaining(d, reservations);
        domains = domains.Where(d => Cap(d) > 0).ToArray();
        // 数值稿 §7.2: two consecutive missing months per five-point bid increase.
        int nextStreak = Math.Min(40, automation.HiringShortage + 1);
        int premium = Math.Min(rule.WageCap - 100, nextStreak / 2 * 5);
        int remaining = gap;
        bool capBlocked = false;
        foreach (var domain in domains)
        {
            if (remaining == 0) break;
            int want = Math.Min(remaining, Math.Min(Cap(domain), pool.GetValueOrDefault(domain)));
            if (want == 0) continue;
            double before = automation.HiringCost;
            int ready = TryAutomaticTalentRecruitment(domain, rule.MinRank, rule.MaxRank, want, rule.WageCap, PayAutomationRecruitment, premium);
            double spent = automation.HiringCost - before;
            if (ready > 0 || spent > 0) AutomationAction("recruit", count: ready, cost: spent);
            remaining -= ready;
            capBlocked |= ready < want && spent > 0 && premium == rule.WageCap - 100;
        }
        // A submitted offer does not close a vacancy until market clearing has signed it.
        automation.HiringShortage = nextStreak;
        bool atCap = remaining > 0 && premium == rule.WageCap - 100 && domains.Length > 0 &&
            (capBlocked || domains.All(d => pool.GetValueOrDefault(d) == 0));
        automation.WageShortage = atCap ? Math.Min(2, automation.WageShortage + 1) : 0;
        UpdateAutomationInbox(InboxEventKind.AutomationHiringShortage, automation.HiringShortage >= 3 && remaining > 0, AutomationHiringKey, remaining.ToString(CultureInfo.CurrentCulture));
        UpdateAutomationInbox(InboxEventKind.AutomationWageCap, atCap, AutomationHiringKey, rule.WageCap.ToString(CultureInfo.CurrentCulture));

        if (remaining > 0 && domains.Length > 0 && rule.CenterRank >= 15 && automation.HiringShortage >= 2 &&
            (automation.LastSearchMonth < 0 || GameMonth - automation.LastSearchMonth >= TalentMarket.SearchMonths))
        {
            double before = automation.HiringCost;
            if (TryCommissionTalentSearch(domains[0], rule.CenterRank, PayAutomationRecruitment))
            {
                automation.LastSearchMonth = GameMonth;
                AutomationAction("search", cost: automation.HiringCost - before);
            }
        }
        AttemptAutomationPoaching(domains, remaining, premium);
    }
}
