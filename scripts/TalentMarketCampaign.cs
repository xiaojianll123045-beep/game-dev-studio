using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private readonly record struct MarketDemand(string Company, TalentMarketDomain Domain, int Low, int High, int Count,
        int WageCap, int Percent = 100, Func<int, bool> Budget = null, int Premium = 0, bool KeyVacancy = false,
        decimal? ProjectReserve = null, IReadOnlyDictionary<long, FundedSystemsQuote> ProjectCandidates = null,
        RivalProductKind? ResearchRole = null);
    private readonly record struct FundedSystemsQuote(int WageCap, decimal Reserve, int FirstBenefitMonth = 0);
    private readonly List<MarketDemand> _rivalTalentDemand = new();
    private readonly List<MarketDemand> _automaticTalentDemand = new();
    private TalentMarket _recruitment;
    internal TalentMarket Recruitment {
        get {
            _recruitment ??= new((ulong)(HasIndustryCampaign ? (uint)MarketRivals.Seed : (uint)CampaignStartYear));
            if (_recruitment.CanRecruitApplicant == null) {
                _recruitment.CanRecruitApplicant = CanRecruitMarketApplicant;
                _recruitment.ReleaseIncumbent = ReleaseMarketIncumbent;
                _recruitment.EmployerRegion = company => HasIndustryCampaign ? TalentEmployerRegion(company) ?? HomeRegion : null;
            }
            return _recruitment;
        }
    }

    private static TalentMarket ReadRecruitment(JsonElement root, Func<TalentMarket> recruitment = null)
    {
        var market = recruitment != null ? recruitment() : root.TryGetProperty("recruitmentMarket", out var value) ? TalentMarket.LoadElement(value) : null;
        var employed = new HashSet<long>();
        if (root.TryGetProperty("employees", out var employees)) foreach (var employee in employees.EnumerateArray()) {
            if (!employee.TryGetProperty("talentHr", out var hr) || !hr.TryGetProperty(nameof(TalentEmployeeHr.MarketPersonId), out var idValue)) continue;
            long id = idValue.GetInt64();
            if (id != 0 && (!employed.Add(id) || market == null || !market.CanBePlayerEmployee(id)))
                throw new JsonException("Recruitment identity is occupied by more than one employee or contract");
        }
        return market;
    }

    internal int MarketWage(TalentApplicant person, string area = null)
        => MarketWageAtIndex(person, CurrentRegionalWageIndex(area ?? HomeRegion));

    private int MarketWageAtIndex(TalentApplicant person, double regionalIndex)
    {
        double pay = Recruitment.MedianWage(person.Domain, person.Rank, GameMonth) is int median ? median :
            TalentProgression.MarketPay(person.Rank, person.Ability, 1);
        return Math.Max(1, (int)StaffPolicy.RoundWage((float)(pay * regionalIndex)));
    }

    internal void QueueRivalRecruitment(string company, TalentMarketDomain domain, int minRank, int maxRank, int count, int wageCap,
        bool keyVacancy = false)
    {
        if (count <= 0 || wageCap <= 0) return;
        _rivalTalentDemand.Add(new(company, domain, minRank, maxRank, count, wageCap, KeyVacancy: keyVacancy));
    }

    private bool QueueEcoResearchHire(AIStudio studio, RivalProductKind kind, int wageCap, decimal reserve = 0m)
    {
        if (wageCap <= 0 || reserve < 0 || !WorkforceEmployer(studio) || !EcoResearchFunded(studio)) return false;
        var domain = DomainFor(kind);
        if (Recruitment.Pending.Any(h => h.Company == studio.Name && h.Person.Domain == domain) ||
            _rivalTalentDemand.Any(d => d.Company == studio.Name && d.Domain == domain && d.ProjectReserve.HasValue)) return false;
        _rivalTalentDemand.Add(new(studio.Name, domain, 0, TalentProgression.MaximumRank, 1, wageCap,
            ProjectReserve: reserve, ResearchRole: kind));
        return true;
    }

    // The project planner verifies buyers, contribution and the extra non-payroll reserve before queuing this role.
    internal void QueueFundedRivalSystemsRecruitment(AIStudio studio, int wageCap, decimal projectReserve)
    {
        if (wageCap <= 0 || projectReserve < 0 || !WorkforceEmployer(studio)) return;
        _rivalTalentDemand.Add(new(studio.Name, TalentMarketDomain.Systems, 0, TalentProgression.MaximumRank, 1,
            wageCap, ProjectReserve: projectReserve));
    }

    private void QueueFundedRivalSystemsRecruitment(AIStudio studio, IReadOnlyDictionary<long, FundedSystemsQuote> candidates)
    {
        if (candidates.Count == 0 || !WorkforceEmployer(studio)) return;
        _rivalTalentDemand.Add(new(studio.Name, TalentMarketDomain.Systems, 0, TalentProgression.MaximumRank, 1,
            candidates.Values.Max(q => q.WageCap), ProjectReserve: candidates.Values.Min(q => q.Reserve), ProjectCandidates: candidates));
    }

    internal void QueueAutomaticRecruitment(TalentMarketDomain domain, int minRank, int maxRank, int count, int wagePercent,
        Func<int, bool> budget = null, int premiumPercent = 0) =>
        _automaticTalentDemand.Add(new(TalentMarket.Player, domain, minRank, maxRank, count, int.MaxValue, wagePercent, budget, premiumPercent));

    internal void TickAutomaticTalentRecruitment()
    {
        foreach (var demand in _automaticTalentDemand)
            TryAutomaticTalentRecruitment(demand.Domain, demand.Low, demand.High, demand.Count, demand.Percent, demand.Budget, demand.Premium);
        _automaticTalentDemand.Clear();
    }

    private bool PayMarketFee(int amount) => amount == 0 || _res.SpendMoney(amount, "salary");
    private static bool PayRivalMarketFee(AIStudio studio, int amount)
    {
        if (studio.Wallet.Available < amount) return false;
        studio.PostCash(-amount, StudioCashKind.Payroll, "recruitment", exact: -amount);
        return true;
    }

    private int MarketAttraction(TalentMarketDomain domain, int cap, AIStudio studio = null, string area = null)
    {
        // Numeric §4.4. Use reported product quality as the success score.
        double reputation = studio == null ? _devMgr.PlayerTrust : studio.Reputation;
        double success = domain == TalentMarketDomain.Games
            ? studio == null ? _devMgr.ReleasedGameSources().Select(p => (double)p.FinalScore).DefaultIfEmpty(0).Max()
                : studio.Releases.Any() ? reputation : 0
            : 0;
        string employer = studio == null ? PlayerTechCompany : RivalTechCompany(studio.Name);
        double tech = HasIndustryCampaign && Industry.OpenSourceNotices?.Any(n => n.Publisher == employer) == true ? 100 : 0;
        int basis = MarketWage(new(0, null, domain, 3, 20, 0, 0, 0, TalentSource.Opening), area ?? (studio == null ? HomeRegion : StudioOfficeRegion(studio)));
        double pay = Math.Clamp(100d * cap / basis, 0, 100);
        double stability = studio == null ? Math.Clamp(_res.Money - StudioDue > 0 ? 100 : 0, 0, 100)
            : studio.Money > 0 && studio.SeniorPayrollDue == 0 ? 100 : 0;
        if (studio == null && _empMgr.Departures.Any(d => d.Reason == DepartureReason.Dismissed && d.Month >= GameMonth - 2)) stability = 0;
        return (int)Math.Round(Math.Clamp(reputation, 0, 100) * .4 + Math.Clamp(success, 0, 100) * .2 + tech * .2 + pay * .1 + stability * .1);
    }

    private static TalentMarketDomain RivalHiringDomain(IndustryRivalFirm firm) => firm?.Asset switch {
        "compiler" => TalentMarketDomain.Languages,
        "os" => TalentMarketDomain.Systems,
        "software" => TalentMarketDomain.Software,
        "hardware" or "simd" or "arch" or "foundry" or "fab" => TalentMarketDomain.Hardware,
        _ => TalentMarketDomain.Games
    };

    private static IndustryDepartment ContractDepartment(TalentMarketDomain domain) => domain switch {
        TalentMarketDomain.Hardware => IndustryDepartment.Plant,
        TalentMarketDomain.Languages or TalentMarketDomain.Systems => IndustryDepartment.Research,
        _ => IndustryDepartment.Production
    };

    private AIStudio TalentStudio(string name) => _competitor == null ? null : TechReferencePath
        ? _competitor.Studios.FirstOrDefault(s => s.IsOperating && s.Name == name) : FindLiveRivalStudio(name);
    internal static string MarketContract(long id) => "market/" + id.ToString(CultureInfo.InvariantCulture);
    private void RefreshMarketEmployment(AIStudio studio)
    {
        if (HasIndustryCampaign && PopulationCompany(studio.Name) is {} company)
            SyncPopulationJobs(company, studio, FindRivalFirm(studio.Name));
    }

    private int TalentReleaseMonth => Recruitment.LastClose >= GameMonth ? GameMonth + 1 : GameMonth;

    private string MarketPersonName(TalentApplicant p)
    {
        if (!string.IsNullOrEmpty(p.Name)) return Loc.DisplayName(p.Name);
        using var rng = new Godot.RandomNumberGenerator { Seed = (ulong)p.Id * 0x9e3779b97f4a7c15UL };
        return EmployeeManager.GeneratePersonName(rng);
    }

    private TalentApplicant MarketEmployeeSnapshot(Employee person, string former, string contract = null)
    {
        var domain = person.Talent.PrimaryDomain;
        var options = TalentProgression.Abilities(domain);
        int specialty = options.Count == 0 ? 0 : Enumerable.Range(0, options.Count)
            .OrderByDescending(i => person.Talent.Ability(options[i]).Level).First();
        string region = HasIndustryCampaign ? TalentWorkRegion(person) : null;
        return new(person.Hr.MarketPersonId, person.Name, domain == TalentDomain.None ? TalentMarketDomain.Games : (TalentMarketDomain)domain,
            person.Talent.Rank, person.Talent.PrimaryLevel, CareerWage(person.Salary), GameMonth, GameMonth, TalentSource.Released,
            former, SerializeEmp(person), specialty, true, person.Hr.NonCompeteUntil,
            (int)person.Hr.NonCompeteSalary, person.Satisfaction, person.LastVoluntaryRaiseMonth < 0 ? -1 :
            person.LastVoluntaryRaiseMonth + StaffPolicy.Current.RaiseProtectionMonths, contract) {
                NonCompete = PlayerTalentCovenant(person), IsZero = person.IsZeroTalent, Region = region,
                Career = HasIndustryCampaign ? PlayerCareer(person).Leave(GameMonth) : person.Hr.Career
            };
    }

    private Employee MarketEmployee(TalentApplicant p) => BuildMarketEmployee(p, includeResearchAwards: true);

    private Employee BuildMarketEmployee(TalentApplicant p, bool includeResearchAwards)
    {
        Employee person;
        if (p.EmployeeSnapshot != null) {
            using var snapshot = JsonDocument.Parse(p.EmployeeSnapshot);
            person = DeserializeEmp(snapshot.RootElement);
            person.TeamName = null;
            person.IsCaptain = false;
            person.PendingRaise = null;
            person.ConsideringOffer = false;
            person.TrainingReturnDay = 0;
            person.TrainingLeaveMonths = 0;
            person.Friends.Clear();
            person.Rivals.Clear();
        }
        else {
            person = new Employee { Name = MarketPersonName(p) };
            person.Talent.PrimaryDomain = (TalentDomain)p.Domain;
            var abilities = TalentProgression.Abilities(person.Talent.PrimaryDomain);
            var ability = abilities[Math.Min(p.Specialty, abilities.Count - 1)];
            if ((int)ability < 6) person.SetSkill((SkillType)ability, p.Ability / 10);
            person.Talent.SetAbility(ability, p.Ability);
            if (p.Domain == TalentMarketDomain.Games) person.RestoreCareer(true, (int)ability, -1);
            if (p.Rank >= 18) person.Talent.IndustryAchievements = p.Rank - 17;
        }
        if (p.F19Work is { } work) F19RestoreRivalWork(person, work);
        person.ProjectsCompleted = (int)Math.Min(int.MaxValue, (long)person.ProjectsCompleted + p.F19ResearchProjects);
        if (includeResearchAwards)
            person.Talent.IndustryAchievements = (int)Math.Min(int.MaxValue, (long)person.Talent.IndustryAchievements + p.F19ResearchAchievements);
        RestoreDocumentedTalentResearch(person, p);
        person.Hr.NonCompete = p.NonCompete;
        if (p.NonCompete == null && p.NonCompeteUntil > GameMonth && p.Origin != null && TalentEmployerRegion(p.Origin) is {} region)
            person.Hr.NonCompete = new(p.Origin, p.Domain, region, p.NonCompeteSalary, p.NonCompeteUntil);
        person.Hr.NonCompeteUntil = -1;
        person.Hr.NonCompeteSalary = 0;
        person.Id = 0;
        person.Hr.MarketPersonId = p.Id > 0 ? p.Id : 0;
        if (p.Career != null) person.Hr.Career = p.Career;
        person.IsZeroTalent |= p.IsZero;
        person.Talent.EvaluateRank(p.Rank);
        person.Salary = p.Salary;
        person.RecruitmentOrigin = p.Origin;
        return person;
    }

    internal void ReleaseEmployeeToTalentMarket(Employee employee)
    {
        if (employee.IsFounder || employee.IsRetirementDue(GameMonth)) return;
        var person = MarketEmployeeSnapshot(employee, TalentMarket.Player);
        var released = Recruitment.AddReleased(ReleaseMarketIncumbent(person, TalentMarket.Player, GameMonth), TalentReleaseMonth);
        if (HasIndustryCampaign && MarketRivals.Scientists.Find(s => s.Employer == RivalPlayer && s.EmployeeId == employee.Id) is {} scientist)
            scientist.MarketPersonId = released.Id;
    }

    internal void RegisterPoachedTalent(string company, Employee employee, string contractSource = null) =>
        Recruitment.RegisterStaff(company, Recruitment.BeginCareerJob(company,
            MarketEmployeeSnapshot(employee, TalentMarket.Player, contractSource ?? "poached/" + employee.Id), GameMonth));

    // Pre-existing contracts already pay for these seats. Materialize an identity only when absent.
    private void ReconcileRecruitmentRoster(AIStudio studio, int count)
    {
        var staff = Recruitment.Roster(studio.Name);
        var contracted = studio.Payroll?.Contracts.Select(c => c.Source).ToHashSet(StringComparer.Ordinal);
        foreach (var person in staff.Where(p => p.Contract != null && contracted?.Contains(p.Contract) != true).ToArray())
            ReleaseUnmatched(person, "missing_payroll_contract");
        int known = staff.Count;
        if (known > count) {
            foreach (var person in staff.OrderBy(p => p.Contract != null).Take(known - count).ToArray())
                ReleaseUnmatched(person, "roster_excess");
        }
        if (known >= count) return;
        var domain = HasIndustryCampaign ? RivalHiringDomain(FindRivalFirm(studio.Name)) : TalentMarketDomain.Games;
        int pay = (int)RivalRegionalStartingPay(studio);
        for (int index = known; index < count; index++) {
            var person = Recruitment.AdoptIncumbent(studio.Name, GameMonth, domain, 3, pay);
            Recruitment.UpdateName(studio.Name, person, MarketPersonName(person));
        }

        void ReleaseUnmatched(TalentApplicant person, string reason) {
            bool released = Recruitment.ResignIncumbent(studio.Name, person.Id, TalentReleaseMonth, _ => true);
#if DEBUG
            if (released && person.Id == 1803 && TraceQaFounderDeparture(CompetitorCompanyId(studio.Name)))
                Godot.GD.Print("ECO_FOUNDER_DEPARTURE " + System.Text.Json.JsonSerializer.Serialize(new {
                    month = GameMonth, companyId = 100, stage = reason, personId = person.Id, person.Contract,
                    headcount = studio.EmployeeCount, availableMonth = TalentReleaseMonth
                }));
#endif
        }
    }

    internal void ReleaseRivalTalent(AIStudio studio)
    {
        ReconcileRecruitmentRoster(studio, studio.EmployeeCount);
        Recruitment.Release(studio.Name, TalentReleaseMonth);
    }

    internal void ReleaseRivalLayoffs(AIStudio studio, int cuts)
    {
        ReconcileRecruitmentRoster(studio, studio.EmployeeCount);
        Recruitment.Release(studio.Name, TalentReleaseMonth, count: cuts, beforeRelease: p => RemoveMarketSeat(studio, p));
    }

    private void SettleAcquiredTalent(AIStudio target, bool friendly)
    {
        ReconcileRecruitmentRoster(target, target.EmployeeCount);
        // A share acquisition preserves retained contracts with the now-controlled subsidiary.
        Recruitment.Release(target.Name, TalentReleaseMonth, acquisition: true, friendly: friendly,
            beforeRelease: p => RemoveMarketSeat(target, p));
        RefreshMarketEmployment(target);
    }

    // The acquisition has already settled retention. Only move individually signed R&D seats;
    // other payroll, anonymous headcount and existing subsidiary contracts are left in place.
    private int IntegrateAcquiredResearchStaff(AIStudio target, AIStudio buyer)
    {
        if (target == null || buyer == null || buyer == target || CourtFrozen(buyer.Name)) return 0;
        decimal cash = RivalResearchAvailableCash(buyer);
        int moved = 0;
        foreach (var person in F19SignedRivalRoster(target).Where(p => p.Domain is TalentMarketDomain.Languages or
                     TalentMarketDomain.Systems or TalentMarketDomain.Hardware or TalentMarketDomain.Software)
                 .OrderByDescending(p => p.Rank).ThenBy(p => p.Id)) {
            if (target.EmployeeCount <= 1) break;
            var rows = target.Payroll.Contracts;
            int index = rows.FindIndex(c => c.Source == (person.Contract ?? MarketContract(person.Id)) && c.Count == 1);
            if (index < 0) continue;
            var old = rows[index];
            var department = ContractDepartment(person.Domain);
            decimal reserve = 3m * (decimal)buyer.QuotedSalary(old.Salary, department);
            if (reserve > cash) continue;
            if (!Recruitment.ReassignIncumbent(target.Name, buyer.Name, person.Id, MarketContract(person.Id), p => {
                buyer.SignStaff(MarketContract(p.Id), old.Salary, department);
                target.ReleaseStaffSeat(rows, index);
                RemoveDepartedMarketProfile(target, p);
                return true;
            }, GameMonth)) continue;
            cash -= reserve;
            moved++;
        }
        if (moved > 0) { RefreshMarketEmployment(target); RefreshMarketEmployment(buyer); }
        return moved;
    }

    private static TalentMarketDomain AssetTalentDomain(EmpireKind kind) => kind switch {
        EmpireKind.Compiler => TalentMarketDomain.Languages,
        EmpireKind.OS => TalentMarketDomain.Systems,
        EmpireKind.Hardware or EmpireKind.Fab or EmpireKind.AdvancedPackaging or EmpireKind.ArchitectureLab => TalentMarketDomain.Hardware,
        EmpireKind.Games => TalentMarketDomain.Games,
        _ => TalentMarketDomain.Software
    };

    // Court divisions use aggregate seats for the player, so retain their identities under a
    // division roster rather than creating a second job in the player's desk-based studio.
    private int SettleAcquiredAssetTalent(AIStudio seller, AIStudio buyer, EmpireKind kind, int staff)
    {
        if (staff <= 0) return 0;
        ReconcileRecruitmentRoster(seller, seller.EmployeeCount);
        var domain = AssetTalentDomain(kind);
        var roster = Recruitment.Roster(seller.Name);
        var selected = roster.Where(p => p.Domain == domain).Reverse()
            .Concat(roster.Where(p => p.Domain != domain && p.Contract == null).Reverse())
            .Take(staff).Select(p => p.Id).ToHashSet();
        string owner = buyer?.Name ?? TalentMarket.Player + "/" + kind;
        int retained = 0;
        Recruitment.Release(seller.Name, TalentReleaseMonth, acquisition: true, buyer: owner,
            select: p => selected.Contains(p.Id), moveSeat: (p, keep) => {
                var rows = p.Contract == null ? null : seller.Payroll.Contracts;
                int index = rows?.FindIndex(c => c.Source == p.Contract) ?? -1;
                var old = index < 0 ? null : rows[index];
                seller.ReleaseStaffSeat(old == null ? null : rows, index);
                if (p.Contract != null) RemoveDepartedMarketProfile(seller, p);
                if (!keep) return p with { Contract = null };
                retained++;
                string contract = buyer == null ? null : MarketContract(p.Id);
                buyer?.SignStaff(contract, old?.Salary ?? p.Salary, old?.Department ?? ContractDepartment(domain));
                return p with { Contract = contract };
            });
        return retained;
    }

    private void RemoveDepartedMarketProfile(AIStudio studio, TalentApplicant person)
    {
        if (!HasIndustryCampaign || person.Contract == null) return;
        Industry.PoachedStaff?.RemoveAll(row => row.Studio == studio.Name && row.Contract == person.Contract);
        if (Industry.PoachedStaff?.Count == 0) Industry.PoachedStaff = null;
        if (person.Contract.StartsWith("scientist/", StringComparison.Ordinal) &&
            MarketRivals.Scientists.Find(s => s.Employer == studio.Name && "scientist/" + s.Name == person.Contract) is {} scientist)
            scientist.Employer = "";
    }

    private static bool HasMarketSeat(AIStudio studio, TalentApplicant person, bool allowLastSeat = false) =>
        studio.EmployeeCount > (allowLastSeat ? 0 : 1) &&
        (person.Contract == null || studio.Payroll?.Contracts.Any(c => c.Source == person.Contract) == true);

    internal static bool RemoveMarketSeat(AIStudio studio, TalentApplicant person) => ReleaseMarketSeat(studio, person, false);

    private static bool ReleaseMarketSeat(AIStudio studio, TalentApplicant person, bool allowLastSeat)
    {
        if (!HasMarketSeat(studio, person, allowLastSeat)) return false;
        var rows = person.Contract == null ? null : studio.Payroll.Contracts;
        studio.ReleaseStaffSeat(rows, rows?.FindIndex(c => c.Source == person.Contract) ?? -1);
        return true;
    }

    internal bool TryTransferRivalTalent(string company, long personId, int salary) =>
        TryTransferRivalTalent(company, personId, salary, null, PlayerTalentSearchWage(personId));

    private bool TryTransferRivalTalent(string company, long personId, int salary, AIStudio buyer, int searchWage, bool automatic = false, int releaseFeeCap = int.MaxValue)
    {
        if (PoolBarsDirectedSolicitation(buyer?.Name ?? TalentMarket.Player, company)) return false;
        var studio = TalentStudio(company);
        var p = Recruitment.Roster(company).FirstOrDefault(p => p.Id == personId);
        if (studio == null || p == null || p.Contract?.StartsWith("scientist/", StringComparison.Ordinal) == true || !HasMarketSeat(studio, p)) return false;
        string employer = buyer?.Name ?? TalentMarket.Player;
        int penalty = TalentReleaseFee(p, company, employer);
        if (penalty > releaseFeeCap) return false;
        long total = (long)TalentMarket.SuccessFee(searchWage) + penalty;
        if (total > int.MaxValue) return false;
        int fee = (int)total;
        var covenant = IncumbentCovenant(p, company, TalentEmployerRegion(company));
        if (!Recruitment.Transfer(company, buyer?.Name ?? TalentMarket.Player, personId, salary, GameMonth,
                () => (automatic && buyer == null ? Automation.B11TrySpendHiring(GameMonth, fee, () => PayMarketFee(fee)) :
                     buyer == null ? PayMarketFee(fee) : PayRivalMarketFee(buyer, fee)) && RemoveMarketSeat(studio, p),
                nextWorkday: true, automatic: automatic, prepare: person => person with {
                    NonCompete = penalty > 0 ? null : CovenantForDeparture(covenant, company, GameMonth), NonCompeteSalary = 0
                }, regionalIndex: CurrentRegionalWageIndex(TalentEmployerRegion(employer) ?? HomeRegion))) return false;
        RemoveDepartedMarketProfile(studio, p);
        if (penalty > 0) CreditTalentReleaseFee(covenant.Employer, penalty);
        RefreshMarketEmployment(studio);
        return true;
    }

    private bool StartMarketHire(TalentHire hire)
    {
        var p = hire.Person;
        if (hire.Company == TalentMarket.Player) {
            if ((_roomMgr.FreeWorkstations == 0 && !EcoOfficeHasOffer(p.Id)) ||
                _empMgr.Employees.Any(e => e.Hr.MarketPersonId == p.Id)) return false;
            var employee = MarketEmployee(p);
            employee.MonthsEmployed = 0;
            if (HasIndustryCampaign) employee.Hr.Career = Recruitment.BeginCareerJob(TalentMarket.Player, p, GameMonth).Career;
            if (_empMgr.HireAtPrice(employee, hire.SigningBonus) != EmployeeManager.DrawStatus.Ready) return false;
            if (HasIndustryCampaign) EcoOfficeOnHire(employee, p.Id);
            if (p.Origin != null && p.Origin != TalentMarket.Player) CreditTalentMarketHire(p.Origin, employee, personId: p.Id);
            if (hire.Automatic) TrackAutomationArrival(employee.Id);
            return true;
        }
        var studio = TalentStudio(hire.Company);
        if (studio == null || HasIndustryCampaign && CourtFrozen(CompetitorCompanyId(studio.Name))) return false;
        var department = ContractDepartment(p.Domain);
        if (hire.Automatic && !CanSettleRivalRecoveryHire(studio, p.Domain, p.Salary)) return false;
        // Fees were paid when bidding; never charge them again to start an existing contract.
        if (hire.ProjectReserve is decimal reserve && !CanFundSystemsOffer(studio, p.Salary, reserve, 0, p.Domain)) return false;
        if (!TryBookStudioHire(studio, 1, 0, studio.QuotedSalary(p.Salary, department))) return false;
        studio.SignStaff(MarketContract(p.Id), p.Salary, department, 1);
#if DEBUG
        if (p.Domain == TalentMarketDomain.Languages) Godot.GD.Print($"LANGUAGE HIRED month={GameMonth} company={studio.Name} person={p.Id}");
#endif
        RefreshMarketEmployment(studio);
        if (p.Origin != null && (p.EmployeeSnapshot != null || p.ResearchAccess != null))
            CreditTalentMarketHire(p.Origin, MarketEmployee(p), studio.Name, p.Id);
        return true;
    }

    private int MarketEmployment() => _empMgr.Employees.Count + (_competitor?.Studios.Where(s => s.IsOperating).Sum(s => s.EmployeeCount) ?? 0);
    private void UpdateTalentSupply()
    {
        if (Recruitment.LastSupply >= GameMonth) return;
        Recruitment.AdvanceRegionalSupply(GameMonth, CalendarYearAt(GameMonth), MonthInYear, MarketEmployment(), (domain, grade) =>
            _empMgr.Employees.Count(p => AutomationTalentDomain(p) == domain && (p.IsZeroTalent ? 6 : p.Talent.Grade) == grade),
            HasIndustryCampaign ? CareerRegionWeights() : null);
#if DEBUG
        if (HasIndustryCampaign && Environment.GetEnvironmentVariable("ECO_JOBS_TRACE") == "1") TraceEcoJobs();
#endif
    }

#if DEBUG
    private void TraceEcoJobs()
    {
        var scientists = MarketRivals.Scientists.Select(s => s.MarketPersonId).ToHashSet();
        var pool = Recruitment.Applicants.ToLookup(p => (CareerApplicantRegion(p), p.Domain));
        foreach (string area in EconomicRegionCatalog.ActiveIds) {
            var rows = new List<string>();
            foreach (var domain in Enum.GetValues<TalentMarketDomain>()) {
                int ready = 0, blocked = 0, reserved = 0, stale = 0, released = 0, grads = 0;
                foreach (var p in pool[(area, domain)]) {
                    if (p.Arrival > GameMonth || GameMonth - p.LastOffer >= TalentMarket.StaleMonths) stale++;
                    else if (scientists.Contains(p.Id)) reserved++;
                    else if (p.NonCompeteUntil > GameMonth || ApplicantCovenant(p, GameMonth) is {} term &&
                        (term.Until < 0 || term.Until > GameMonth)) blocked++;
                    else {
                        ready++;
                        if (p.Source == TalentSource.Released) released++;
                        if (p.Source == TalentSource.Graduate) grads++;
                    }
                }
                rows.Add($"{domain}:ready={ready},gap={Math.Max(0, PopRules.Founders-ready)},restricted={blocked},scientist={reserved},inactive={stale},ofReadyReleased={released},ofReadyGrads={grads}");
            }
            Godot.GD.Print($"ECO_JOBS month={GameMonth} area={area} {string.Join(" ", rows)}");
        }
    }
#endif

    internal void StartTalentMarketHires()
    {
        if (_recruitment == null || _gameOver || _recruitment.Pending.Count == 0) return;
        Recruitment.StartHires(GameMonth, StartMarketHire, PrepareRivalMarketHire);
        if (HasIndustryCampaign && Industry.OfficeNetwork is {} book) PruneEcoOfficeOffers(book);
    }

#if DEBUG
    private long _recoveryChecks, _recoverySkipped;
    private static readonly bool VerifyRecoveryQuotes = Environment.GetEnvironmentVariable("GDT_VERIFY_RECOVERY") == "1";
#endif
    internal void TickTalentMarket()
    {
        if (_competitor == null || Recruitment.LastClose >= GameMonth) return;
#if DEBUG
        long talentStart = System.Diagnostics.Stopwatch.GetTimestamp();
        long talentBytes = GC.GetAllocatedBytesForCurrentThread();
        void SampleTalent(string part) {
            if (RivalCloseSample == null) return;
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(talentStart);
            Godot.GD.Print($"HIRE month={GameMonth} part={part} ms={elapsed.TotalMilliseconds:F1} MiB={(GC.GetAllocatedBytesForCurrentThread()-talentBytes)>>20} pool={Recruitment.PoolSizeForTiming} demands={_rivalTalentDemand.Count} jobs={Recruitment.Jobs.Count} offers={Recruitment.Offers.Count}");
            talentStart=System.Diagnostics.Stopwatch.GetTimestamp(); talentBytes=GC.GetAllocatedBytesForCurrentThread();
        }
#endif
        foreach (var studio in _competitor.Studios.Where(s => s.IsOperating)) ReconcileRecruitmentRoster(studio, studio.EmployeeCount);
#if DEBUG
        SampleTalent("roster");
#endif
        UpdateTalentSupply();
#if DEBUG
        SampleTalent("supply");
#endif
        TalentApplicant[] playerStaff = HasIndustryCampaign && Recruitment.Searches.Any(s =>
                s.Company != TalentMarket.Player && s.Results == null && GameMonth >= s.Due)
            ? _empMgr.Employees.Where(CanPoachTalent).Select(HeadhunterPlayerCandidate).ToArray() : null;
        Recruitment.CloseSearches(GameMonth, playerStaff);
#if DEBUG
        SampleTalent("search");
        _recoveryChecks = _recoverySkipped = 0;
#endif
        var recovery = new HashSet<(string, TalentMarketDomain)>();
        if (HasIndustryCampaign)
            foreach (var studio in _competitor.OperatingStudios.OrderBy(s => s.Name, StringComparer.Ordinal))
                TryRecoverRivalWorkforce(studio, GameMonth, recovery);
#if DEBUG
        SampleTalent("recover");
        if (RivalCloseSample != null) Godot.GD.Print($"RECOVERY month={GameMonth} checks={_recoveryChecks} reused={_recoverySkipped} verify={VerifyRecoveryQuotes}");
#endif
        var projectJobs = new Dictionary<int, decimal>();
        foreach (var group in _rivalTalentDemand.Where(d => d.ProjectReserve.HasValue)
            .GroupBy(d => d.Company).OrderBy(g => g.Key, StringComparer.Ordinal)) {
            foreach (var demand in group.OrderBy(d => d.ProjectReserve).ThenByDescending(d => d.WageCap)) {
                if (recovery.Contains((demand.Company, demand.Domain))) continue;
                if (PostFundedSystemsOffer(demand, out decimal reserve) is not {} job) continue;
                projectJobs.Add(job.Id, reserve);
                recovery.Add((job.Company, job.Domain));
                break;
            }
        }
        var demands = _rivalTalentDemand.Where(d => !d.ProjectReserve.HasValue && !recovery.Contains((d.Company, d.Domain)))
            .GroupBy(d => (d.Company, d.Domain, d.Low, d.High)).Select(group => group.OrderByDescending(d => d.Count).First());
        foreach (var demand in demands.OrderBy(d => d.Company, StringComparer.Ordinal).ThenBy(d => d.Domain))
            ProcessRivalRecruitment(demand, (int)GlobalSettings.AiDecisionDifficulty);
        _rivalTalentDemand.Clear();
#if DEBUG
        SampleTalent("demands");
#endif
        ProcessCampusHiring();
#if DEBUG
        SampleTalent("campus");
#endif
        foreach (long id in Recruitment.Offers.Select(o => o.ApplicantId).Distinct().ToArray())
            if (Recruitment.Reveal(id) is { Name: null } person) Recruitment.NamePerson(id, MarketPersonName(person));
        var reservations = AutomationPoachingReservations();
        Recruitment.CloseOffers(GameMonth, (job, offer) => {
            if (job.Company == TalentMarket.Player) return _res.Money >= (long)offer.Salary + job.SigningBonus &&
                (!job.Automatic || Automation.RecruitEnabled && AutomationStaffGap() > 0 && AutomationDomainSeatsRemaining(job.Domain, reservations) > 0);
            return TalentStudio(job.Company) is {} studio && studio.Wallet.Available >= offer.Salary &&
                (!job.Automatic || CanSettleRivalRecoveryHire(studio, job.Domain, offer.Salary)) &&
                (!projectJobs.TryGetValue(job.Id, out decimal reserve) || CanFundSystemsOffer(studio, offer.Salary, reserve, 0, job.Domain));
        }, nextWorkday: true, projectReserve: job => projectJobs.TryGetValue(job.Id, out decimal reserve) ? reserve : null);
        if (HasIndustryCampaign && Industry.OfficeNetwork is {} book) PruneEcoOfficeOffers(book);
#if DEBUG
        SampleTalent("close");
#endif
    }

    private bool CanFundSystemsOffer(AIStudio studio, int salary, decimal reserve, int fees, TalentMarketDomain domain = TalentMarketDomain.Systems)
    {
        // The producer has already checked project return through the wage ceiling. Here the
        // existing payroll calculation uses only spendable cash after the project reserve.
        decimal cash = studio.Wallet.Available - reserve;
        return cash >= 0 && WorkforceRequiredCash(studio, new WorkforceOpportunity(3, cash, 0m),
            domain, salary, fees) is decimal required && required <= cash;
    }

#if DEBUG
    internal Action<AIStudio, int, long> EcoRecruitQuote;
    internal Action<AIStudio, TalentMarketDomain, decimal, int, int> EcoResearchRecruitment;
    internal Action<AIStudio, TalentVacancy, TalentOffer, decimal?> EcoPaidResearchRecruitment;
#endif

    private TalentVacancy PostFundedSystemsOffer(MarketDemand demand) => PostFundedSystemsOffer(demand, out _);

    private TalentVacancy PostFundedSystemsOffer(MarketDemand demand, out decimal selectedReserve)
    {
        selectedReserve = 0;
        if (demand.ProjectReserve is not decimal reserve || TalentStudio(demand.Company) is not {} studio ||
            !WorkforceEmployer(studio) || Recruitment.Pending.Any(h => h.Company == studio.Name &&
                h.Person.Domain == demand.Domain) || demand.ResearchRole.HasValue && !EcoResearchFunded(studio)) return null;
        const int fees = TalentMarket.PostingFee + TalentMarket.OfferFee;
        var area = StudioOfficeRegion(studio) ?? HomeRegion;
        int opening = GameMonth - TalentMarket.OfferMonths;
        // A verified project and covered payroll give this vacancy a credible career opportunity.
        int attraction = Math.Min(100, MarketAttraction(demand.Domain, demand.WageCap, studio) + 20);
        var preview = new TalentVacancy(0, studio.Name, demand.Domain, demand.Low, demand.High, 1, demand.WageCap,
            attraction, opening, false, true);
        var matches = Recruitment.Matches(preview, GameMonth);
#if DEBUG
        if (demand.ResearchRole == RivalProductKind.Language) Godot.GD.Print($"LANGUAGE MATCH month={GameMonth} company={studio.Name} pool={Recruitment.ApplicantsInDomain(demand.Domain).Count()} matches={matches.Count()}");
        if (EcoResearchRecruitment != null && demand.ResearchRole.HasValue) {
            var snapshot = matches.ToArray();
            EcoResearchRecruitment(studio, demand.Domain, reserve, demand.WageCap, snapshot.Length);
            matches = snapshot;
        }
#endif
        var candidates = matches
            .Where(person => demand.ProjectCandidates == null || demand.ProjectCandidates.ContainsKey(person.Id))
            .Where(person => demand.ResearchRole is not {} role || RivalResearchCanContribute(role, [person]))
            .Select(person => (Person: person, Market: MarketWage(person, area), Quote: demand.ProjectCandidates == null
                ? new FundedSystemsQuote(demand.WageCap, reserve) : demand.ProjectCandidates[person.Id]))
            .Select(candidate => (candidate.Person, candidate.Market, candidate.Quote, Salary: Math.Max(candidate.Market,
                Recruitment.QuoteOffer(preview, candidate.Person, candidate.Market))))
            .Where(candidate => candidate.Salary <= candidate.Quote.WageCap &&
                CanFundSystemsOffer(studio, candidate.Salary, candidate.Quote.Reserve, fees, demand.Domain))
            .OrderBy(candidate => CareerMobility.RelocationPremium(candidate.Person.Region, area, candidate.Person.Rank))
            .ThenByDescending(candidate => candidate.Person.Ability + Math.Min(10, (candidate.Person.Career?.Knowledge ?? 0) / 6))
            .ThenBy(candidate => candidate.Person.Id).FirstOrDefault();
        if (candidates.Person == null) return null;

        int accrued = 0;
        bool Stage(int fee) { accrued += fee; return accrued <= fees; }
        var job = Recruitment.Post(studio.Name, demand.Domain, demand.Low, demand.High, 1, demand.WageCap,
            attraction, opening, Stage, temporary: true);
        if (job == null) return null;
        var offer = Recruitment.Offer(job.Id, candidates.Person.Id, candidates.Salary, candidates.Market,
            GameMonth, Stage, CurrentRegionalWageIndex(area));
        if (offer?.State != TalentOfferState.Ready || accrued != fees || !PayRivalMarketFee(studio, accrued)) {
            Recruitment.CancelJob(job.Id, studio.Name);
            return null;
        }
        selectedReserve = candidates.Quote.Reserve;
#if DEBUG
        if (demand.ResearchRole == RivalProductKind.Language) Godot.GD.Print($"LANGUAGE OFFER month={GameMonth} company={studio.Name} person={candidates.Person.Id}");
        EcoRecruitQuote?.Invoke(studio, job.Id, candidates.Person.Id);
        EcoPaidResearchRecruitment?.Invoke(studio, job, offer, selectedReserve);
#endif
        RecordCompetitorRecruitment(studio.Name, demand.Domain.ToString(), 1);
        return job;
    }

    private void ProcessRivalRecruitment(MarketDemand demand, int level)
    {
        if (TalentStudio(demand.Company) is not {} studio || HasIndustryCampaign && CourtFrozen(CompetitorCompanyId(studio.Name))) return;
        if (demand.Low < 0 || demand.High > 20 || demand.Low > demand.High) return;
        int count = demand.Count - Recruitment.Pending.Count(h => h.Company == demand.Company && h.Person.Domain == demand.Domain);
        if (count <= 0) return;
        // Talent v2 §4.1 and numeric §8 priority/decision quality. No difficulty multiplier on market supply or fees.
        int cadence = level <= 2 ? 4 - level : 1;
        if ((GameMonth - studio.FoundedMonth) % cadence != 0) return;
        int attraction = MarketAttraction(demand.Domain, demand.WageCap, studio);
        string area = StudioOfficeRegion(studio) ?? HomeRegion;
        double wageIndex = CurrentRegionalWageIndex(area);
        var options = Recruitment.ApplicantsInDomain(demand.Domain).Where(p => p.Rank >= demand.Low && p.Rank <= demand.High &&
            p.Arrival <= GameMonth && Recruitment.CanJoin(p, demand.Company, demand.Domain, GameMonth) && attraction >= 30 + 10 * (p.Rank / 3) && MarketWageAtIndex(p, wageIndex) <= demand.WageCap);
        var targets = options.Select(p => (Person: p, Contested: level >= 4 && Recruitment.OffersForApplicant(p.Id).Count > 0))
            .OrderByDescending(candidate => candidate.Contested).ThenByDescending(candidate =>
                (level >= 3 ? candidate.Person.Ability + Math.Min(10, (candidate.Person.Career?.Knowledge ?? 0) / 6) : 0) -
                50 * CareerMobility.RelocationPremium(candidate.Person.Region, area, candidate.Person.Rank))
            .ThenBy(candidate => candidate.Person.Id).Take(count).ToArray();
        if (targets.Length == 0 && level >= 3 && demand.KeyVacancy) {
            // A critical vacancy can justify purchasing a release at the same price as the player.
            var blocked = Recruitment.ApplicantsInDomain(demand.Domain).Where(p => p.Rank >= demand.Low && p.Rank <= demand.High &&
                    p.Arrival <= GameMonth && attraction >= 30 + 10 * (p.Rank / 3) && MarketWageAtIndex(p, wageIndex) <= demand.WageCap &&
                    !Recruitment.CanJoin(p, studio.Name, demand.Domain, GameMonth))
                .OrderByDescending(p => p.Rank).ThenBy(p => p.Id).FirstOrDefault();
            if (blocked != null) {
                var release = QuoteTalentCovenantRelease(blocked.Id, studio);
                if (release.Available && release.Fee + (double)TalentMarket.PostingFee + TalentMarket.OfferFee + demand.WageCap <= (double)studio.Wallet.Available &&
                    ReleaseTalentCovenant(blocked.Id, studio)) targets = [(blocked, level >= 4 && Recruitment.OffersForApplicant(blocked.Id).Count > 0)];
            }
        }
        if (targets.Length == 0) {
            if ((level >= 3 || level == 2 && demand.KeyVacancy) && demand.High >= TalentMarket.SearchMinRank)
                RivalTalentSearch(demand, studio, area, level);
            return;
        }
        bool Pay(int fee) => PayRivalMarketFee(studio, fee);
        // AI submits during the close. The job is removed after this round.
        var job = Recruitment.Post(demand.Company, demand.Domain, demand.Low, demand.High, count, demand.WageCap,
            attraction, GameMonth - TalentMarket.OfferMonths, Pay, temporary: true);
        if (job == null) return;
        if (HasIndustryCampaign) RecordCompetitorRecruitment(studio.Name, demand.Domain.ToString(), count);
        foreach (var (p, contested) in targets) {
            int market = MarketWageAtIndex(p, wageIndex);
            int bid = (int)Math.Min(demand.WageCap, market * (0.70 + .08 * level));
            if (contested)
                bid = (int)Math.Min(demand.WageCap, Math.Max((long)bid, 1L + Recruitment.OffersForApplicant(p.Id).Max(o => o.Salary)));
            var offer = Recruitment.Offer(job.Id, p.Id, bid, market, GameMonth, Pay, wageIndex);
#if DEBUG
            if (offer != null) {
                EcoRecruitQuote?.Invoke(studio, job.Id, p.Id);
                EcoPaidResearchRecruitment?.Invoke(studio, job, offer, null);
            }
#endif
            if (offer?.State == TalentOfferState.Counter && level >= 3) Recruitment.AcceptCounter(job.Id, p.Id, GameMonth);
        }
    }

    private void RivalTalentSearch(MarketDemand demand, AIStudio studio, string area, int level)
    {
        int rank = Math.Max(demand.Low, TalentMarket.SearchMinRank);
        var existing = Recruitment.Searches.FirstOrDefault(s => s.Company == studio.Name && s.Domain == demand.Domain && s.Rank == rank);
        if (existing == null) {
            int reference = (int)(TalentMarket.BaseWage(rank) * CurrentRegionalWageIndex(area));
            Recruitment.Search(studio.Name, demand.Domain, rank, GameMonth, reference, fee => PayRivalMarketFee(studio, fee));
            return;
        }
        if (existing.Results == null) return;
        // Route search hits to the HR poaching order, which handles protection, the hold period and settlement.
        SubmitRivalHeadhunterCandidates(studio, existing, demand.WageCap, level);
        Recruitment.DismissSearch(existing.Id, studio.Name);
    }

    private static TalentApplicant HeadhunterPlayerCandidate(Employee staff) => new(-(long)staff.Id, staff.Name,
        staff.Talent.PrimaryDomain == TalentDomain.None ? TalentMarketDomain.Games : (TalentMarketDomain)staff.Talent.PrimaryDomain,
        staff.Talent.Rank, staff.Talent.PrimaryLevel, (int)staff.Salary, 0, 0, TalentSource.Opening);

    private void SubmitRivalHeadhunterCandidates(AIStudio buyer, TalentSearch search, int cap, int level)
    {
        var roster = Recruitment.SearchResults(search);
        var player = _empMgr.Employees.Where(e => search.Results.Contains(-(long)e.Id) && CanPoachTalent(e))
            .Select(e => (Company: TalentMarket.Player, Person: HeadhunterPlayerCandidate(e)));
        foreach (var (company, person) in player.Concat(roster)) {
            int market = MarketWage(person, StudioOfficeRegion(buyer));
            int wage = (int)Math.Min(cap, MaxTalentPoachingQuote(market, level));
            if (TrySubmitTalentPoaching(company, person.Id, wage, buyer, search.ReferenceWage)) break;
        }
    }

    internal bool TryCommissionTalentSearch(TalentMarketDomain domain, int rank, Func<int, bool> budget = null)
    {
        if (rank is < TalentMarket.SearchMinRank or > 20 || Recruitment.Searches.Any(s =>
                s.Company == TalentMarket.Player && s.Domain == domain && s.Rank == rank && s.Results == null)) return false;
        int reference = (int)(TalentMarket.BaseWage(rank) * CurrentRegionalWageIndex(HomeRegion));
        return Recruitment.Search(TalentMarket.Player, domain, rank, GameMonth, reference, budget ?? PayMarketFee) != null;
    }

    internal int TryAutomaticTalentRecruitment(TalentMarketDomain domain, int minRank, int maxRank, int count, int wagePercent,
        Func<int, bool> budget, int premiumPercent = 0)
    {
        var candidates = B11RecruitCandidates(GameMonth, minRank, maxRank).Where(p => p.Domain == domain)
            .OrderByDescending(p => p.Rank).ThenByDescending(p => p.Ability).ToArray();
        return PostAutomaticOffers(domain, minRank, maxRank, count, Math.Clamp(wagePercent, 0, 200),
            Math.Max(0, premiumPercent), budget ?? PayMarketFee, candidates, false);
    }

    private int PostAutomaticOffers(TalentMarketDomain domain, int minRank, int maxRank, int count, int wagePercent,
        int premium, Func<int, bool> pay, TalentApplicant[] candidates, bool graduates)
    {
        if (candidates.Length == 0 || count <= 0 || wagePercent <= 0) return 0;
        int cap = candidates.Max(p => (int)(MarketWage(p) * (wagePercent / 100d)));
        if (cap <= 0) return 0;
        int attraction = MarketAttraction(domain, cap);
        var eligible = candidates.Where(p => attraction >= 30 + 10 * (p.Rank / 3)).ToArray();
        if (eligible.Length == 0) return 0;
        var job = Recruitment.Post(TalentMarket.Player, domain, minRank, maxRank, count, cap, attraction, GameMonth, pay,
            graduates, temporary: true, automatic: !graduates);
        if (job == null) return 0;
        if (HasIndustryCampaign) RecordCompetitorRecruitment(RivalPlayer, domain.ToString(), count);
        int ready = 0;
        foreach (var p in eligible) {
            int wage = MarketWage(p);
            int limit = (int)(wage * (wagePercent / 100d));
            int initial = Math.Min(limit, (int)(wage * (1 + premium / 100d)));
            int expected = Recruitment.QuoteOffer(job, p, wage);
            int bid = Math.Max(initial, expected);
            if (bid > limit) continue;
            var offer = Recruitment.Offer(job.Id, p.Id, bid, wage, GameMonth,
                fee => pay(fee + Math.Max(0, bid - wage)), CurrentRegionalWageIndex(HomeRegion));
            if (offer == null) break;
            if (offer.State == TalentOfferState.Ready && ++ready == count) break;
        }
        return ready;
    }

    private void ProcessCampusHiring()
    {
        if (MonthInYear is not (6 or 7) || Recruitment.CampusQuota <= 0) return;
        var domain = Recruitment.CampusDomain;
        var graduates = Recruitment.ApplicantsInDomain(domain).Where(p => p.Source == TalentSource.Graduate)
            .OrderByDescending(p => p.Ability).ThenBy(p => p.Id).ToArray();
        PostAutomaticOffers(domain, 0, 3, Recruitment.CampusQuota, Recruitment.CampusWagePercent, 0, PayMarketFee, graduates, true);
    }
}
