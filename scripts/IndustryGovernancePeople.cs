using System;
using System.Linq;
using System.Collections.Generic;
using Godot;
using System.Text.Json;

public sealed record IndustrySpinoutOrder(int SignedMonth, int InvestorId, int LeadId, int[] Peers, string Name,
    double Knowledge, double Performance);

public partial class IndustryCampaignData
{
    public IndustrySpinoutOrder SpinoutOrder { get; set; }
}

public partial class GameManager
{
    internal bool IndustrySchedulesPoaching => IndustryEmployerPolicies;
    internal bool IndustryCanRecruitChief => (!HasIndustryCampaign || Empire.Scar < .75 || GameMonth >= Empire.ScarUntil) && (!IndustryEmployerPolicies || (GameMonth >= Gov.HiringEmbargoUntil && Gov.EmployerStanding >= 40));
    private bool IndustryTalentMarketOpen => HasIndustryCampaign && MarketRivals.Scientists.Count > 0;
    private bool CanSponsorIndustryTalentResearch => IndustryTalentMarketOpen && !_gameOver &&
        MarketRivals.DonationYear != IndustryYear && MarketRivals.PriorityHires < 2 && GovernanceCash >= 65_000;
    private bool TrySponsorIndustryTalentResearch() => CanSponsorIndustryTalentResearch && SponsorIndustryResearch();

    private bool CanHireRivalScientist(IndustryRivalScientist scientist) => IndustryTalentMarketOpen && !_gameOver &&
        IndustryCanRecruitChief && _roomMgr.FreeWorkstations > 0 && MarketRivals.Scientists.Contains(scientist) &&
        AvailableScientist(scientist) && GovernanceCash >= ScientistOffer(scientist);
    private bool TryHireRivalScientist(IndustryRivalScientist scientist) =>
        CanHireRivalScientist(scientist) && HireRivalScientist(scientist);

    private F22EquityPreview GovernanceVentureQuote => PreviewPlayerCompanyEquity(CompanyEquityRound.Venture, .20d);
    private bool AcceptGovernanceCapital() => TrySubmitPlayerCompanyEquity(CompanyEquityRound.Venture, .20d);

    private int MandateDeliveries(string mandate) => _devMgr.CompletedProjects.Concat(_devMgr.Projects).Distinct().Count(p =>
        p.IsReleased && (mandate == "sequel" ? GameDevManager.IsSequelProject(p) : p.PostRelease == PostReleaseType.SkinDLC ||
        CommerceMicrotransactions(p)));

    private void TickGovernanceBoard()
    {
        if (!IndustryBoard)
        {
            Gov.BoardObserved = false;
            Gov.Mandate = "";
            return;
        }
        if (Gov.BoardObserved && GameMonth < Gov.MandateDue) return;
        if (Gov.BoardObserved)
        {
            bool met = MandateDeliveries(Gov.Mandate) > Gov.MandateReleaseCount;
            Gov.MandateResult = met ? 1 : -1;
            if (!met) Gov.EnforcedUntil = GameMonth + 3;
        }
        EnforceLeadershipBoard();
        bool sequel = _devMgr.CompletedProjects.Any(p => p.Sales > 0 && p.OriginalReleaseMonth < GameMonth &&
            GameDevManager.CanCreatePostRelease(PostReleaseType.Sequel, p));
        bool monetize = DigitalStoreAvailable && _devMgr.CompletedProjects.Any(p => OwnTitle(p) && p.IsReleased &&
            p.Sales > 0 && p.OriginalReleaseMonth < GameMonth &&
            (CommerceMicrotransactions(p) && F18NetworkGamesAvailable ||
                GameDevManager.CanCreatePostRelease(PostReleaseType.SkinDLC, p)));
        string next = monetize && (!sequel || Gov.Mandate == "sequel") ? "monetize" : sequel ? "sequel" : "";
        Gov.Mandate = next;
        if (next.Length == 0)
        {
            Gov.BoardObserved = false;
            return;
        }
        Gov.MandateReleaseCount = MandateDeliveries(Gov.Mandate);
        Gov.MandateStart = GameMonth;
        Gov.MandateDue = GameMonth + 3;
        Gov.BoardObserved = true;
        QueueIndustryInbox(new("board", Gov.MandateDue, Gov.Mandate));
    }

    private void LockIndustryFlight(IndustryDepartment? department = null)
    {
        if (ReadIndustryFlight(department) is not {} risk) return;
        Gov.LastFlightMonth = GameMonth;
        Gov.Flight = risk;
    }

    private IndustryFlightRisk ReadIndustryFlight(IndustryDepartment? department = null)
    {
        if (Gov.Flight != null || GameMonth - Gov.LastFlightMonth < 9) return null;
        var rival = _competitor.Studios.Where(s => HasPoachingDemand(s) && CanPlanIndustryStudioActions(s)).MaxBy(s => s.Money);
        if (rival == null) return null;
        var eligible = _empMgr.Employees.Where(e => e.CanReceivePoachingOffer(GameMonth) && !e.ConsideringOffer && e.PendingRaise == null &&
            (department == null || Gov.Charter != IndustryCharter.Divisions || StaffDepartment(e) == department));
        var risk = RankedPoachingTargets(eligible, rival.Name, GameMonth).FirstOrDefault();
        if (risk == null || TalentHrRules.AiPoachingChance(TalentAiLevel) <= 0) return null;
        if (_devMgr.IsListed && Empire.OutstandingSbc>0 && Empire.Strike>_devMgr.SharePrice && RivalDraw(MarketRivals.Seed,GameMonth,"campus:"+risk.Id,10000)/10000.0 < Math.Min(.15, CR.Retention * CampusStats(null,"NA").Amenity)) return null;
        int quarters = 2 + RivalDraw(MarketRivals.Seed, GameMonth, risk.Id.ToString(), 3);
        int market = MarketWage(HeadhunterPlayerCandidate(risk), StudioOfficeRegion(rival) ?? HomeRegion);
        return new(risk.Id, GameMonth, GameMonth + 3 * quarters, rival.Name, (float)MaxTalentPoachingQuote(market, TalentAiLevel));
    }

    private void AccumulateIndustryEliteService(Employee[] staff)
    {
        var veterans = Gov.EliteService;
        var elite = staff.Where(e => EmployeeIndustryPolicy(e) == IndustryPolicy.Elite).ToArray();
        foreach (int id in veterans.Keys.Except(elite.Select(e => e.Id)).ToArray()) veterans.Remove(id);
        foreach (var e in elite) veterans[e.Id] = Math.Min(36, veterans.GetValueOrDefault(e.Id) + 1);
    }

    private readonly record struct SpinoutPeerClose(int Id, float Interest);
    private readonly record struct SpinoutLeadClose(int Id, double Interest, string NameStem, IReadOnlyList<SpinoutPeerClose> Peers);
    private readonly record struct IndustrySpinoutClose(int Month, int Seed, int SeedCash,
        IReadOnlyList<SpinoutLeadClose> Leads, IReadOnlySet<string> StudioNames, IReadOnlyList<PopulationInvestorClose> Investors);

    private bool EligibleIndustryFounder(Employee employee) => employee.CanLeaveVoluntarily && !employee.IsRetirementDue(GameMonth) &&
        !employee.RaiseProtectionActive(GameMonth) && employee.PendingRaise == null && !employee.ConsideringOffer &&
        Gov.Flight?.EmployeeId != employee.Id && Industry.PoachingOrder?.EmployeeId != employee.Id &&
        (employee.Hr.MarketPersonId == 0 || Recruitment.CanBePlayerEmployee(employee.Hr.MarketPersonId)) &&
        !MarketRivals.Scientists.Any(s => s.Employer == RivalPlayer && s.EmployeeId == employee.Id) &&
        employee.TrainingCompensation(GameMonth) == 0 && PlayerTalentCovenant(employee) is not { Until: -1 } &&
        !(PlayerTalentCovenant(employee) is { } term && term.Until > GameMonth) &&
        float.IsFinite(employee.Salary) && employee.Salary is > 0 and < int.MaxValue;

    private float IndustryFounderInterest(Employee employee)
    {
        float wageGap = Math.Max(0, 1 - employee.Salary / Math.Max(1, StaffMarketPay(employee)));
        return employee.DepartureIntent + 35 * wageGap + 4 * employee.Hr.CareerPressure + .2f * employee.Ambition;
    }

    private IndustrySpinoutClose? ReadIndustrySpinoutClose()
    {
        int month = GameMonth;
        if (month <= 0 || month % 3 != 0 || !HasIndustryCampaign ||
            !ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem)) return null;
        var leads = new List<SpinoutLeadClose>();
        foreach (var lead in _empMgr.Employees) {
            var career = PlayerCareer(lead);
            if (!EligibleIndustryFounder(lead) || career.MonthsWorked < 24 || career.Knowledge < 10 || !lead.CanMentor ||
                !(lead.IsCaptain || lead.Ambition >= 50) || _teamMgr.TeamOf(lead) is not {} team) continue;
            float interest = IndustryFounderInterest(lead);
            if (interest < 35) continue;
            var peers = team.Members.Where(e => e != lead && EligibleIndustryFounder(e) && PlayerCareer(e).MonthsWorked >= 12)
                .Select(e => new SpinoutPeerClose(e.Id, IndustryFounderInterest(e))).Where(e => e.Interest >= 25).ToArray();
            if (peers.Length != 0) leads.Add(new(lead.Id, interest + 15 * career.Knowledge / CareerExperience.KnowledgeLimit,
                team.Name + " · " + lead.DisplayName, peers));
        }
        if (leads.Count == 0) return null;
        var names = _competitor.Studios.Select(s => s.Name).Concat(Population.Archive.Select(c => c.Name)).ToHashSet(StringComparer.Ordinal);
        return new(month, MarketRivals.Seed, PopRules.SeedCash, leads, names, ReadPopulationInvestors());
    }

    private static IndustrySpinoutOrder DraftIndustrySpinout(IndustrySpinoutClose close)
    {
        if (SelectPopulationInvestor(close.Investors, close.SeedCash) is not int investorId) return null;
        foreach (var lead in close.Leads.OrderByDescending(e => e.Interest).ThenBy(e => e.Id)) {
            double probability = Math.Clamp((lead.Interest - 30) / 160, .03, .40);
            if (RivalDraw(close.Seed, close.Month, "spin/" + lead.Id, 10000) >= probability * 10000) continue;
            var peers = lead.Peers.OrderByDescending(e => e.Interest).ThenBy(e => e.Id).Take(2).Select(e => e.Id).ToArray();
            string name = lead.NameStem;
            for (int suffix = 2; close.StudioNames.Contains(name); suffix++) name = lead.NameStem + " " + suffix;
            return new(close.Month, investorId, lead.Id, peers, name, 0, 0);
        }
        return null;
    }

    internal void ApplyIndustrySpinout()
    {
        var order = Industry.SpinoutOrder;
        Industry.SpinoutOrder = null;
        if (order == null || order.SignedMonth != GameMonth - 1 || !HasIndustryCampaign ||
            !ModAPI.IsFeatureEnabled(ModAPI.Features.EmployeeSystem) ||
            PopulationById(order.InvestorId) is not { InRestructuring: false } investor || !CanExecuteDiplomacyOrder(investor.Id) ||
            RivalStudio(investor.Name) is not {} sponsor || ControlsCorporateStudio(sponsor) ||
            _empMgr.Employees.FirstOrDefault(e => e.Id == order.LeadId) is not {} lead ||
            _teamMgr.TeamOf(lead) is not {} team) return;
        var founders = team.Members.Where(e => Array.IndexOf(order.Peers, e.Id) >= 0).Prepend(lead).OrderBy(e => e.Id).ToArray();
        var identities = founders.Select(e => e.Hr.MarketPersonId).Where(id => id > 0).ToArray();
        if (founders.Length != 1 + order.Peers.Length || identities.Distinct().Count() != identities.Length ||
            !founders.All(EligibleIndustryFounder)) return;

        AIStudio studio = null;
        TalentApplicant[] profiles = null;
        bool Incorporate()
        {
            if (!founders.All(e => EligibleIndustryFounder(e) && _teamMgr.TeamOf(e) == team) ||
                !ReferenceEquals(sponsor, RivalStudio(investor.Name)) || !CanExecuteDiplomacyOrder(investor.Id) ||
                !CanFinancePopulationVenture(sponsor)) return false;
            string region = TalentWorkRegion(lead);
            var openingOffice = new AIStudio().QuoteOffice(region, founders.Length, GameMonth);
            decimal wages = founders.Sum(e => (decimal)e.Salary + (decimal)F19SocialInsurance(e.Salary, region, GameMonth));
            if (!CareerMobility.CanFundStartup(RivalResearchAvailableCash(sponsor), PopRules.SeedCash, (decimal)openingOffice.MoveCost,
                    wages + (decimal)openingOffice.AdditionalRent)) return false;
            profiles = founders.Select(e => MarketEmployeeSnapshot(e, TalentMarket.Player)).ToArray();
            var knowledge = CareerMobility.StartupKnowledge(profiles.Select(p => p.Career), PopRules.InheritMin);
            var wave = new CompetitorIncubator(0, EmpireKind.Games, GameMonth, founders.Length, knowledge, 0);
            studio = FundPopulationStartup(EmpireKind.Games, wave, order.Name, founders.Length, sponsor, officeRegion: region);
            if (studio == null) return false;
            studio.SignOffices(openingOffice);
            return true;
        }
        void RegisterFounders()
        {
            for (int i = 0; i < founders.Length; i++) {
                var employee = founders[i];
                var profile = profiles[i];
                var staff = Recruitment.RegisterStaff(studio.Name, Recruitment.BeginCareerJob(studio.Name, profile, GameMonth));
                string contract = MarketContract(staff.Id);
                Recruitment.UpdateIncumbent(studio.Name, staff with { Contract = contract });
                studio.RegisterStaffContract(contract, employee.Salary, ContractDepartment(staff.Domain), 1);
                Gov.EliteService.Remove(employee.Id);
                MarketRivals.ProcessStaff.Remove(employee.Id);
            }
            studio.Reputation = 40 + 4 * lead.GetHighestLevel();
            RefreshMarketEmployment(studio);
            (Industry.CareerSpinouts ??= new()).Add(new(GameMonth, studio.Name, founders.Length, PopRules.SeedCash));
        }
        if (!_empMgr.TransferFoundingTeam(founders, Incorporate, RegisterFounders)) return;
        _competitor.PushNews("🏢", Loc.TrF("news.defection_title", lead.DisplayName, studio.Name), string.Join(" · ", founders.Select(e => e.DisplayName)), DeskGold);
    }

    private static void ValidateIndustrySpinout(IndustryCampaignData state)
    {
        if (state.CareerSpinouts is {} receipts && (receipts.Any(row => row == null || row.Month <= 0 || row.Month > state.LastMonth ||
                row.Founders is < 2 or > 3 || row.Capital <= 0 || string.IsNullOrWhiteSpace(row.Company) ||
                !state.Population.Active.Any(company => company.Name == row.Company && company.Founded == row.Month && company.ParentId == 0 &&
                    company.Funding?.Cash == row.Capital) && !state.Population.Archive.Any(company => company.Name == row.Company &&
                    company.Founded == row.Month && company.ParentId == 0)) ||
            receipts.Select(row => row.Company).Distinct(StringComparer.Ordinal).Count() != receipts.Count))
            throw new JsonException("Invalid employee spinout receipts");
        if (state.SpinoutOrder is not {} order) return;
        if (order.SignedMonth != state.LastMonth || order.SignedMonth % 3 != 0 || order.InvestorId <= 0 ||
            order.InvestorId > state.CompanyRegister.Companies.Count || order.LeadId < 0 || order.Peers is not { Length: >= 1 and <= 2 } ||
            order.Peers.Any(id => id < 0 || id == order.LeadId) || order.Peers.Distinct().Count() != order.Peers.Length ||
            string.IsNullOrWhiteSpace(order.Name) || !double.IsFinite(order.Knowledge) || order.Knowledge is < 0 or > 1 ||
            !double.IsFinite(order.Performance) || order.Performance < 0) throw new JsonException("Invalid queued employee spinout");
    }

    private void TickIndustryTalent()
    {
        if (!IndustryEmployerPolicies) return;
        if (Gov.Flight is { } risk)
        {
            var employee = _empMgr.Employees.FirstOrDefault(e => e.Id == risk.EmployeeId);
            if (employee == null || !employee.CanReceivePoachingOffer(GameMonth) || !HasPoachingDemand(RivalStudio(risk.Rival)) ||
                PoolBarsDirectedSolicitation(risk.Rival, TalentMarket.Player) || employee.Salary >= risk.Offer) Gov.Flight = null;
            else if (GameMonth >= risk.DueMonth && !employee.ConsideringOffer && employee.PendingRaise == null)
            {
                var studio = RivalStudio(risk.Rival);
                var lead = ReadTalentPoachingLeads(new[] { employee }, studio.Name, GameMonth).FirstOrDefault();
                if (lead.Person == null) { Gov.Flight = null; return; }
                int market = MarketWage(HeadhunterPlayerCandidate(employee), StudioOfficeRegion(studio) ?? HomeRegion);
                if (SubmitIncomingTalentPoaching(studio, employee, risk.Offer, market, _ => 0, 1, lead.ReferenceWage, lead.OutreachFee))
                    Gov.Flight = null;
            }
        }
    }

    private bool RetainIndustryEmployee()
    {
        if (Gov.Flight is not { } offer || IndustryPayRaiseLocked || _gameOver) return false;
        var e = _empMgr.Employees.FirstOrDefault(e => e.Id == offer.EmployeeId);
        if (e == null || !e.CanReceivePoachingOffer(GameMonth) || e.ConsideringOffer || e.PendingRaise != null) return false;
        e.Salary = Math.Max(e.Salary, offer.Offer);
        e.ChangeDisposition(true, 10, "pay_request.accepted");
        Gov.Flight = null;
        return true;
    }

    private bool GovernanceDelegationOpen => IndustryGovernanceOpen && Gov.Charter == IndustryCharter.Divisions;
    private bool CanSetGovernanceDelegation(string work) => GovernanceDelegationOpen && Gov.DelegatedWork != work &&
        work is "" or "sequel" or "dlc" or "port";

    private bool SetGovernanceDelegation(string work)
    {
        if (!CanSetGovernanceDelegation(work)) return false;
        Gov.DelegatedWork = work;
        DelegateGovernanceWork();
        return true;
    }

    private void DelegateGovernanceWork()
    {
        if (!GovernanceDelegationOpen || Gov.ApprovedYear != IndustryYear ||
            (Gov.MonthlyPlan[3] <= 0 && Kernel.Budget.Remaining[3] <= 0 && Gov.EffectiveMonth[3] <= 0) || Gov.LastDelegationYear == IndustryYear || Gov.DelegatedWork == "") return;
        var type = Gov.DelegatedWork switch { "sequel" => PostReleaseType.Sequel, "port" => PostReleaseType.Port, _ => PostReleaseType.SkinDLC };
        StartDelegatedProduction(type);
    }

    private bool StartDelegatedProduction(PostReleaseType type)
    {
        var source = _devMgr.CompletedProjects.Where(p => GameDevManager.CanCreatePostRelease(type, p)).OrderByDescending(p => p.Revenue).FirstOrDefault();
        var crew = _teamMgr.Teams.FirstOrDefault(t => _devMgr.CanTakeProject(t) && t.Captain != null);
        if (source == null || crew == null || GameDevManager.GetPostReleaseCost(type, source) > GovernanceCash - Gov.CashReserve) return false;
        var project = _devMgr.CreatePostReleaseContent(source, type);
        if (project == null) return false;
        Gov.LastDelegationYear = IndustryYear;
        Gov.DelegatedProjects.Add(project.DesktopId);
        _devMgr.StartDevelopment(project, crew);
        RecordIndustryMilestone("governance-delegate-" + IndustryYear, "industry.gov.history.delegate", crew.Name, project.Name);
        return true;
    }

    private void AdvanceGovernanceProjects()
    {
        foreach (var id in Gov.DelegatedProjects.ToArray())
        {
            var project = _devMgr.Projects.FirstOrDefault(p => p.DesktopId == id && !p.IsReleased);
            if (project == null) { Gov.DelegatedProjects.Remove(id); continue; }
            if (IsManaged(project)) continue;
            var crew = _teamMgr.Teams.FirstOrDefault(t => t.CurrentProject == project);
            if (crew != null && project.StagePlan is { PlannerId: 0 } plan)
            {
                var planner = crew.Members.Where(e => _devMgr.AvailableForPlanning(project, e))
                    .OrderByDescending(e => GameDevManager.PlannerSkill(project, e)).FirstOrDefault();
                if (planner != null) _devMgr.AssignStagePlanner(project, plan, planner);
            }
            // Completing the polish plan releases the crew before the game can ship.
            if (GameDevManager.NeedsPlaytestReview(project)) _devMgr.TryApplyPlaytest(project, PlaytestChoice.Keep);
            if (_devMgr.CanReleaseNow(project)) _devMgr.TryLaunchProject(project, crew);
        }
    }
}
