using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed record CareerRegionalSupply(string Region, int Jobseekers, int Graduates, double WageIndex);
internal sealed record CareerStaffRow(int EmployeeId, string Name, int MonthsWorked, double Knowledge, int MarketWage, int Salary, int CareerPressure)
{
    internal CareerTenure[] History { get; init; } = [];
}
public sealed record CareerSpinoutReceipt(int Month, string Company, int Founders, int Capital);
internal sealed record CareerMobilitySummary(CareerRegionalSupply[] RegionalSupply, CareerStaffRow[] Staff, CareerSpinoutReceipt[] Spinouts);

public partial class GameManager
{
    internal CareerMobilitySummary ReadCareerMobility()
    {
        if (!HasIndustryCampaign || _empMgr == null) return new([], [], []);
        var specialized = MarketRivals.Scientists.Where(s => s.MarketPersonId > 0).Select(s => s.MarketPersonId).ToHashSet();
        var seekers = Recruitment.ActiveJobseekers(GameMonth).Where(p => !specialized.Contains(p.Id)).ToLookup(p => CareerApplicantRegion(p));
        var regions = OpeningRegionalRules.Regions.Select(area => new CareerRegionalSupply(area.Id,
            seekers[area.Id].Count(), seekers[area.Id].Count(p => p.Source == TalentSource.Graduate), CurrentRegionalWageIndex(area.Id))).ToArray();
        var staff = _empMgr.Employees.OrderBy(e => e.Id).Select(e => {
            var career = PlayerCareer(e);
            return new CareerStaffRow(e.Id, e.DisplayName, career.MonthsWorked, career.Knowledge,
                CareerWage(StaffMarketPay(e)), CareerWage(e.Salary), e.Hr.CareerPressure) { History = career.History.ToArray() };
        }).ToArray();
        return new(regions, staff, Industry.CareerSpinouts?.ToArray() ?? []);
    }

    private static int CareerWage(float salary) => (int)Math.Clamp((double)salary, 0, int.MaxValue);

    internal CareerExperience PlayerCareer(Employee employee)
    {
        var career = employee.Hr.Career ?? CareerExperience.Empty with { MonthsWorked = Math.Max(0, employee.MonthsEmployed) };
        int start = career.History.Length == 0 ? Math.Max(0, GameMonth - employee.MonthsEmployed) : GameMonth;
        return career.Join(TalentMarket.Player, TalentWorkRegion(employee), start);
    }

    internal void RecordPlayerCareerWork(Employee employee, double attendance, int? ability = null)
    {
        var career = employee.Hr.Career ?? CareerExperience.Empty with { MonthsWorked = Math.Max(0, employee.MonthsEmployed - 1) };
        int start = career.History.Length == 0 ? Math.Max(0, GameMonth - employee.MonthsEmployed) : GameMonth;
        employee.Hr.Career = career.Join(TalentMarket.Player, TalentWorkRegion(employee), start)
            .RecordWork(GameMonth, attendance, ability ?? employee.Talent.PrimaryLevel);
    }

    private TalentApplicant RecordRivalCareerWork(AIStudio studio, TalentApplicant person, double attendance, int ability)
    {
        var current = Recruitment.Roster(studio.Name).FirstOrDefault(p => p.Id == person.Id) ?? person;
        var employed = Recruitment.BeginCareerJob(studio.Name, current, GameMonth);
        return current with { Region = employed.Region, Career = employed.Career.RecordWork(GameMonth, attendance, ability) };
    }

    private string CareerApplicantRegion(TalentApplicant person) => EcoPoolRegion(person.Region) ??
        (person.Origin == null ? null : EcoPoolRegion(TalentEmployerRegion(person.Origin))) ?? HomeRegion;

    private CareerRegionWeight[] CareerRegionWeights()
    {
        var regions = EconomicRegionCatalog.ActiveIds;
        var workers = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var studio in _competitor.OperatingStudios) {
            string region = StudioOfficeRegion(studio) ?? HomeRegion;
            workers[region] = workers.GetValueOrDefault(region) + studio.EmployeeCount;
        }
        foreach (var employee in _empMgr.Employees) {
            string region = TalentWorkRegion(employee);
            workers[region] = workers.GetValueOrDefault(region) + 1;
        }
        // Schools and studios coexist. The baseline retains a pipeline in regions with no current operator.
        double baseline = Math.Max(EconomicRegionCatalog.LegacyIds.Count, workers.Values.Sum() * .25);
        var demand = regions.Select(r => Math.Max(0, EconomyDemand(r))).ToArray();
        double total = demand.Sum();
        return regions.Select((r, i) => {
            // Partition the legacy school baseline before adding each region’s actual employer demand.
            double schools = EconomicRegionCatalog.IsEmerging(r)
                ? EmpireRegionalEconomyData.PopulationShare(r, CalendarYearAt(GameMonth)) : 1;
            return new CareerRegionWeight(r, schools + workers.GetValueOrDefault(r) +
                baseline * (total > 0 ? demand[i] / total : schools / EconomicRegionCatalog.LegacyIds.Count));
        }).ToArray();
    }

    private double CareerEmployerOpportunity(AIStudio employer, TalentMarketDomain domain)
    {
        if (employer == null) {
            if (domain == TalentMarketDomain.Games)
                return _teamMgr.Teams.Any(t => t.CurrentProject is { IsReleased: false }) ? .8 : .2;
            return TalentEmployerHasBusiness(TalentMarket.Player, domain) ? .75 : .15;
        }
        return HasPoachingDemand(employer) || employer.Releases.Any(r => r.Sales > 0 && GameMonth - r.ReleaseMonth is >= 0 and < 24)
            ? .8 : .2;
    }
}

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<CareerSpinoutReceipt> CareerSpinouts { get; set; }
}
