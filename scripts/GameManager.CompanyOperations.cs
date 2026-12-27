using System;
using System.Collections.Generic;
using System.Linq;

public partial class IndustryCampaignData
{
    public CompanyOperatingState CompanyOperations { get; set; } = new();
}

public partial class GameManager
{
    private CompanyOperatingState OperatingCompany => Industry.CompanyOperations;
    private int CompanyRosterCount => _empMgr.Employees.Count + Empire.Divisions.Sum(d => d.Staff);
    internal CompanyScale CurrentCompanyScale => CompanyOperatingRules.Scale(CompanyRosterCount);
    internal static CompanyScale RivalCompanyScale(AIStudio studio) => CompanyOperatingRules.Scale(studio.EmployeeCount);

    // Keep the five existing housing definitions available as campus presets without duplicating their prices.
    internal static (int Seats, decimal FitoutCost, decimal MonthlyRent) CompanyCampusPreset(HouseTier tier)
    {
        var preset = HouseData.Data[tier];
        return (preset.Capacity, (decimal)preset.MoveCost, (decimal)preset.MonthlyRent);
    }

    internal void CloseCompanyAdministrativeCosts()
    {
        if (!HasIndustryCampaign || OperatingCompany.LastAdministrativeMonth >= GameMonth) return;
        var company = OperatingCompany;
        bool restructuring = CompanyOperatingRiskStage() == 2;
        if (!restructuring) company.RestructuringStartedMonth = -1;
        else if (company.RestructuringStartedMonth < 0) company.RestructuringStartedMonth = GameMonth;
        int duration = restructuring ? GameMonth - company.RestructuringStartedMonth + 1 : 0;
        var wages = CurrentRegionalWageIndex(HomeRegion);
        decimal administration = CompanyOperatingRules.AdministrativeCosts(CompanyRosterCount, wages, _devMgr.IsListed, duration);
        company.AdministrativeDue += AccrueCompanyAdministration(0, HomeEconomy ?? HomeRegion, GameMonth, administration);
        company.LastAdministrativeMonth = GameMonth;
    }

    internal decimal RivalCompanyAdministration(AIStudio studio)
    {
        if (!HasIndustryCampaign) return 0;
        int id = Industry.CompanyRegister.Find(IndustryReplay.StudioKey(studio.Name));
        return QuoteRivalCompanyAdministration(studio, id, StudioOfficeRegion(studio) ?? HomeRegion);
    }

    private decimal QuoteRivalCompanyAdministration(AIStudio studio, int id, string region)
    {
        var finance = GetCompanyFinance(id);
        // The current restructuring phase lasts at most six months (数值稿 §6.3).
        int restructuring = finance.Phase == CompanyFinancePhase.Restructuring ? 1 : 0;
        return CompanyOperatingRules.AdministrativeCosts(studio.EmployeeCount,
            CurrentRegionalWageIndex(region), studio.IsListed, restructuring);
    }

    // Quoting remains independent of this payroll-only entry point.
    internal decimal AccrueRivalCompanyAdministration(AIStudio studio, int month)
    {
        if (!HasIndustryCampaign) return 0;
        int id = CompetitorCompanyId(studio.Name);
        string office = StudioOfficeRegion(studio);
        decimal bill = QuoteRivalCompanyAdministration(studio, id, office ?? HomeRegion);
        return AccrueCompanyAdministration(id, office ?? "unknown", month, bill);
    }

    private void PayCompanyAdministrativeCosts()
    {
        if (!HasIndustryCampaign || _gameOver || StudioDue > 0 || OperatingCompany.AdministrativeDue <= 0) return;
        var company = OperatingCompany;
        decimal paid = _res.AvailableForBank(company.AdministrativeDue);
        if (_res.PostExactCorporateCash(-paid, "company_administration", "company.operations.administration"))
            company.AdministrativeDue -= paid;
    }

    private int CompanyOperatingRiskStage()
    {
        return GetCompanyFinance().Phase switch
        {
            CompanyFinancePhase.Restructuring => 2,
            CompanyFinancePhase.Default => 1,
            CompanyFinancePhase.Liquidation => 0,
            _ => _account.Defaults > 0 ? 1 : 0
        };
    }

    internal void ObserveCompanyInsuranceRisk()
    {
        if (!HasIndustryCampaign) return;
        var company = OperatingCompany;
        int current = CompanyOperatingRiskStage();
        if (current > 0)
        {
            company.InsuranceRiskStage = current;
            company.InsuranceRecoveryMonth = -1;
        }
        else if (company.InsuranceRiskStage > 0 && company.InsuranceRecoveryMonth < 0)
            company.InsuranceRecoveryMonth = GameMonth;
    }

    private decimal CompanyInsuranceLoading(int month)
    {
        if (!HasIndustryCampaign) return 1m;
        int current = CompanyOperatingRiskStage();
        var company = OperatingCompany;
        int elapsed = company.InsuranceRiskStage == 0 ? 24 : company.InsuranceRecoveryMonth < 0 ? 0 : month - company.InsuranceRecoveryMonth;
        return CompanyOperatingRules.InsuranceLoading(current == 1, current == 2, elapsed, company.InsuranceRiskStage == 2);
    }

    private int CompanyCampusEquipmentSlots(int campus) => WorkplaceFloors.Where(f => WorkplaceCampus(f) == campus && !f.Transferred)
        .Sum(f => f.Rooms.Count(room => room.Room.Use == CampusUse.Lab));

    internal bool BuyCompanyEquipment(int campus, CompanyEquipmentKind kind, string route)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || _gameOver || !_workSites.ContainsKey(campus) || !Enum.IsDefined(kind) ||
            OperatingCompany.Equipment.Count(a => a.Campus == campus) >= CompanyCampusEquipmentSlots(campus)) return false;
        var spec = CompanyOperatingRules.Equipment(kind);
        int id = checked(OperatingCompany.LastEquipmentId + 1);
        if (!_res.PostExactCorporateCash(-spec.Price, "company_equipment", "company.operations.equipment." + kind)) return false;
        _res.MonthlyCapitalOutflow += spec.Price;
        var pending = Kernel.Finance.Pending;
        pending.DivisionCapex = (pending.DivisionCapex ?? Empire.PendingCapex) + spec.Price;
        OperatingCompany.Equipment.Add(new(id, campus, (int)kind, route, GameMonth, null));
        OperatingCompany.LastEquipmentId = id;
        return true;
    }

    internal bool SellCompanyEquipment(int id)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || _gameOver || OperatingCompany.Equipment.Find(a => a.Id == id) is not { } asset) return false;
        decimal proceeds = asset.ObsoleteMonth.HasValue ? asset.Spec.Price * CompanyEquipmentSpec.SalvageRate : asset.Book(GameMonth);
        if (!_res.PostExactCorporateCash(proceeds, "stock", "company.operations.equipment_disposal")) return false;
        Kernel.Finance.Pending.DisposalProceeds += (double)proceeds;
        OperatingCompany.Equipment.Remove(asset);
        return true;
    }

    internal void MarkCompanyEquipmentObsolete(string route)
    {
        if (!HasIndustryCampaign || string.IsNullOrWhiteSpace(route)) return;
        var equipment = OperatingCompany.Equipment;
        for (int i = 0; i < equipment.Count; i++)
            if (equipment[i].Route == route && equipment[i].ObsoleteMonth == null)
                equipment[i] = equipment[i] with { ObsoleteMonth = GameMonth };
    }

    // The calling product line supplies its assigned maintenance headcount and requested work for the month.
    internal int CompanyEquipmentCapacity(int campus, CompanyEquipmentKind kind, decimal maintenanceStaff)
    {
        if (!HasIndustryCampaign || maintenanceStaff <= 0 || !_workSites.ContainsKey(campus)) return 0;
        var spec = CompanyOperatingRules.Equipment(kind);
        int active = OperatingCompany.Equipment.Where(a => a.Campus == campus && a.ObsoleteMonth == null)
            .OrderBy(a => a.Id).Take(CompanyCampusEquipmentSlots(campus)).Count(a => a.Kind == (int)kind);
        return checked((int)Math.Min(active, decimal.Floor(maintenanceStaff / spec.MaintenanceStaff)) * spec.Capacity);
    }

    private decimal CompanyEquipmentBook(int month) => OperatingCompany.Equipment.Sum(a => a.Book(month));
    private decimal CompanyEquipmentDepreciation(int month) => OperatingCompany.Equipment.Sum(a => a.Book(month - 1) - a.Book(month));
    private decimal CompanyEquipmentCollateral(int month) => CompanyEquipmentBook(month) * 0.35m; // 数值稿 §6.4

    private string CompanyEquipmentInsuranceSite(int campus)
    {
        var floor = WorkplaceFloors.FirstOrDefault(f => WorkplaceCampus(f) == campus && !f.Transferred);
        if (floor?.Id == 1) return "studio";
        if (floor == null) return InsuranceCampusId(campus);
        return floor.TitleId > 0 ? InsuranceCampusId(floor.TitleId) : FormattableString.Invariant($"floor/{floor.Id}");
    }

    private decimal CompanyEquipmentInsuranceValue(string id) => !HasIndustryCampaign ? 0 :
        OperatingCompany.Equipment.Where(a => CompanyEquipmentInsuranceSite(a.Campus) == id).Sum(a => a.Book(GameMonth));

    private void AddCompanyEquipmentInsuranceSites(Dictionary<string, InsuranceSite> sites)
    {
        if (!HasIndustryCampaign) return;
        foreach (var group in OperatingCompany.Equipment.GroupBy(a => CompanyEquipmentInsuranceSite(a.Campus)))
            if (sites.TryGetValue(group.Key, out var site))
                sites[group.Key] = site with { ComputerValue = site.ComputerValue + group.Sum(a => a.Book(GameMonth)) };
    }

    internal bool ConfigureCompanyTestFleet(int campus, decimal maintenanceStaff, IEnumerable<CompanyTestTarget> targets)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || targets == null || maintenanceStaff < 0) return false;
        var coverage = targets.Distinct().ToArray();
        if (Array.Exists(coverage, t => t == null || !Enum.TryParse<Platform>(t.Platform, out var platform) || !Enum.IsDefined(platform) || string.IsNullOrWhiteSpace(t.Hardware)) ||
            coverage.Length > CompanyEquipmentCapacity(campus, CompanyEquipmentKind.TestFleet, maintenanceStaff)) return false;
        OperatingCompany.TestFleets[campus] = new(maintenanceStaff, coverage);
        return true;
    }

    internal float CompanyBugFixFactor(Team team, GameProject project)
    {
        if (!HasIndustryCampaign || team == null || project == null || _workplace == null) return 1;
        var hardware = project.PlatformTarget is { } target ? target.Name : project.Platform.ToString();
        var combination = new CompanyTestTarget(project.Platform.ToString(), hardware);
        var campuses = team.Members.Select(e => _workplace.People.GetValueOrDefault(e.Id)?.Campus).OfType<int>().Distinct();
        bool covered = campuses.Any(campus => OperatingCompany.TestFleets.TryGetValue(campus, out var fleet) &&
            fleet.Targets.Take(CompanyEquipmentCapacity(campus, CompanyEquipmentKind.TestFleet, fleet.MaintenanceStaff)).Contains(combination));
        return (float)CompanyOperatingRules.TestFleetProgressMultiplier(covered);
    }

    private Employee[] CompanyCampusEmployees(int campus) => _empMgr.Employees.Where(employee =>
        _workplace.People.GetValueOrDefault(employee.Id)?.Campus == campus).OrderBy(employee => employee.Id).ToArray();

    internal bool ScheduleCompanyCampusMove(int origin, int destination, int dueMonth)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || _gameOver || _workplace == null || origin == destination || dueMonth <= GameMonth ||
            !_workSites.ContainsKey(origin) || !_workSites.ContainsKey(destination) ||
            OperatingCompany.Moves.Any(move => move.Origin == origin || move.Destination == destination)) return false;
        var employees = CompanyCampusEmployees(origin);
        if (employees.Length == 0 || employees.Count(e => !_workplace.People[e.Id].Home) > WorkplaceVacancies(destination)) return false;
        decimal rent = (decimal)WorkplaceFloors.Where(f => WorkplaceCampus(f) == destination && !f.Transferred).Sum(f => f.MonthlyRent(CR, dueMonth));
        bool cross = WorkRegion(origin) != WorkRegion(destination);
        var (fee, deposit) = CompanyOperatingRules.MovePrice(employees.Length, rent, cross);
        if (_res.AvailableForBank(fee + deposit) < fee + deposit) return false;
        _res.PostExactCorporateCash(-fee, "campus_relocation", "company.operations.relocation");
        _res.PostExactCorporateCash(-deposit, "campus_deposit", "company.operations.deposit");
        _res.MonthlyCapitalOutflow += (float)deposit;
        OperatingCompany.Moves.Add(new(origin, destination, dueMonth, cross, deposit));
        return true;
    }

    internal float CompanyCampusDevelopmentFactor(Team team)
    {
        if (!HasIndustryCampaign || _workplace == null || team?.Members.Count is not > 0) return 1;
        return (float)team.Members.Average(e => CompanyCampusDevelopmentFactor(_workplace.People.GetValueOrDefault(e.Id)?.Campus));
    }

    private bool CanCompleteCompanyCampusMove(CompanyCampusMove move, Employee[] employees) =>
        _workSites.ContainsKey(move.Origin) && _workSites.ContainsKey(move.Destination) &&
        employees.Count(e => !_workplace.People[e.Id].Home) <= WorkplaceVacancies(move.Destination);

    internal double CompanyCampusDevelopmentFactor(int? campus) => !HasIndustryCampaign || !campus.HasValue || _workplace == null ? 1 :
        OperatingCompany.Moves.Where(move => move.Origin == campus && move.DueMonth <= GameMonth &&
            CanCompleteCompanyCampusMove(move, CompanyCampusEmployees(campus.Value)))
            .Select(move => CompanyOperatingRules.MoveProgressMultiplier(move.CrossRegion)).DefaultIfEmpty(1).Min();

    internal void CloseCompanyCampusOperations()
    {
        if (!HasIndustryCampaign || _workplace == null) return;
        foreach (var move in OperatingCompany.Moves.Where(m => m.DueMonth <= GameMonth).ToArray())
        {
            var employees = CompanyCampusEmployees(move.Origin);
            if (!CanCompleteCompanyCampusMove(move, employees) ||
                !WorkplaceMove(employees, move.Destination, keepSeat: false)) continue;
            double from = CurrentRegionalWageIndex(WorkRegion(move.Origin));
            double to = CurrentRegionalWageIndex(WorkRegion(move.Destination));
            foreach (var employee in employees.Where(e => e.CanLeaveVoluntarily))
                if (IndustryReplay.For("month").NextDouble() < CompanyOperatingRules.MoveDepartureProbability(
                    move.CrossRegion, from, to, employee.AgeYears(GameMonth))) _empMgr.FireEmployee(employee);
            foreach (var team in _teamMgr.Teams.Where(t => _workplace.Teams.GetValueOrDefault(t.DesktopId) == move.Origin))
                _workplace.Teams[team.DesktopId] = move.Destination;
            OperatingCompany.CampusDeposits[move.Destination] = OperatingCompany.CampusDeposits.GetValueOrDefault(move.Destination) + move.Deposit;
            OperatingCompany.Moves.Remove(move);
        }
    }
}
