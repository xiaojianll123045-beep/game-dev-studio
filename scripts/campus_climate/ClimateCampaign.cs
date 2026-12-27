using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private static ThermalRules HeatRules => ThermalData.Rules;
    private CampusClimateState HeatBook => Industry.Climate;
    private sealed record ClimateSpace(ClimateSeat Seat, int Id, CampusFloor Floor, int Area, int Capacity, CampusUse Use, string Facility)
    {
        internal int Building { get; init; } = Floor.Building;
        internal ClimateEnvelope Shell { get; init; }
        internal bool Operating { get; init; } = true;
        internal int Storey { get; init; }
        internal int PlanLevel { get; init; }
        internal bool OpensWindow { get; init; }
    }
    partial void AddConstructedClimateRooms(List<ClimateSpace> spaces);
    private int ClimateCampus(ClimateSpace space) => space.Floor.Id < 0 ? space.Floor.Id : WorkplaceCampus(space.Floor);

    private ClimateEnvelope ClimateShell(ClimateSpace s) => s.Shell ?? Envelope(s.Floor);
    // R3-D provides this hook in CampusLegacyHeat.cs. Unmodified floors use the legacy envelope.
    partial void ReadClimateEnvelope(CampusFloor floor, ref ClimateEnvelope envelope);
    partial void ReadClimateAttendance(int day, Dictionary<int, ClimateSeat> named, Dictionary<(ClimateSeat Seat,string Owner),int> groups, ref bool authoritative);
    partial void PostClimateEnergy(int close, string region, string site, ClimateUsage usage);
    partial void ReadClimateEnergyPrice(string region, int period, ref double electricity);
    private ClimateEnvelope Envelope(CampusFloor floor)
    {
        var envelope = HeatRules.Legacy;
        ReadClimateEnvelope(floor, ref envelope);
        return envelope;
    }
    // Independent keyed samples use the campaign replay generator. Previewing cannot advance a live stream.
    private Random ClimateRandom(string key) => new IndustryReplayState { Seed = Industry.Replay.DomainSeed("campus.climate/" + key) }.Get("draw");
    private RegionWeatherMonth Weather(string region, int month)
    {
        if (HeatBook.Forecasts.TryGetValue(region, out var pair))
            foreach (var saved in pair) if (saved.Period == month) return saved;
        var r = HeatRules.Weather;
        var rng = ClimateRandom(FormattableString.Invariant($"forecast/{region}/{month}"));
        double normal = ThermalData.Regions[region].Monthly[month % 12] + (rng.NextDouble() * 2 - 1) * r.Variation;
        string kind = "normal";
        if (rng.NextDouble() < r.Chance)
        {
            if (normal >= r.HeatFrom) kind = "heat";
            else if (normal <= r.ColdBelow) kind = normal <= r.SnowBelow && rng.NextDouble() < r.SnowShare ? "snow" : "cold";
        }
        int length = rng.Next(r.MinDays, r.MaxDays + 1);
        int first = rng.Next(1 + (month == 0 ? r.LeadDays : 0), _calendar.MonthLength(month) - length + 2);
        double delta = kind switch { "heat" => r.HeatDelta, "cold" => r.ColdDelta, "snow" => r.SnowDelta, _ => 0 };
        return new(month, normal, kind, delta, first, first + length - 1);
    }
    private void LockClimateForecasts(int month)
    {
        foreach (string region in ThermalData.Regions.Keys)
            if (!HeatBook.Forecasts.TryGetValue(region, out var pair) || pair[0].Period != month)
                HeatBook.Forecasts[region] = [Weather(region, month), Weather(region, month + 1)];
    }
    private bool LegacyRoomOpensWindow(CampusFloor floor, CampusRoom room)
    {
        var retrofit = LegacyRetrofit(floor);
        if (room.FacilityId is "garage_desk" or "server" || retrofit is { Window: not "casement" } or { Wall: "curtain" }) return false;
        var boundary = CampusFootprint.Boundary(room);
        bool HasBay(double x1, double z1, double x2, double z2) =>
            CampusFootprint.Shared(new(x1,z1), new(x2,z2), boundary).Any();
        var facade = Industry.CampusInteriors.GetValueOrDefault(floor.Id)?.Facade;
        // The workshop elevation has four sash windows on the north wall. The loading bay is solid.
        if (CalendarYearAt(floor.Opened) < 1990 && facade != "glass")
            return new[] { 0, 1, 2, 4 }.Any(bay => HasBay(2 + bay * 4.15 - 1.32, 0, 2 + bay * 4.15 + 1.32, 0));
        // ModernFloor draws glazed bays only on the north and west elevations. Fixed glazing does not open.
        return retrofit?.Window == "casement" && (HasBay(0, 0, CR.FloorWidth, 0) || HasBay(0, 0, 0, CR.FloorDepth));
    }
    // UI can resolve the same provisional IDs before the first business day without mutating a save.
    private List<ClimateSpace> ClimateSpaces(bool commit = false)
    {
        var result = new List<ClimateSpace>();
        int serial = HeatBook.NextRoom;
        foreach (var f in Estate.Floors.OrderBy(f => f.Id))
        {
            if (f.Division == CampusEstate.Vacant) continue;
            if (f.Id == 1)
            {
                var garage = InStarterGarage && StarterGarageTitle is {} title ? GarageFactsInService(title).Floors[0] : null;
                var shell = garage == null ? null : BuiltClimateEnvelope("urban", garage);
                result.Add(new(new(f.Id, -1), 1, f, garage == null ? Math.Max(1,_roomMgr.GridSize.X * _roomMgr.GridSize.Y) : (int)garage.Area,
                    _roomMgr.PhysicalDeskCount, CampusUse.Office, null) { Shell = shell, OpensWindow = garage?.Window == "casement" });
            }
            for (int i = 0; i < f.Rooms.Count; i++)
            {
                var slot = f.Rooms[i];
                int id = slot.ClimateRoomId;
                if (id == 0)
                {
                    id = checked(serial++);
                    if (commit) slot.ClimateRoomId = id;
                }
                result.Add(new(new(f.Id,i), id, f, slot.Room.Area, slot.Room.Capacity(CR), slot.Room.Use, slot.Room.FacilityId) {
                    OpensWindow = LegacyRoomOpensWindow(f, slot.Room) });
            }
        }
        if (commit) HeatBook.NextRoom = serial;
        AddConstructedClimateRooms(result);
        return result;
    }
    private (Dictionary<int,ClimateSeat> Named, Dictionary<(ClimateSeat Seat,string Owner),int> Groups) ClimateAttendance(List<ClimateSpace> spaces, int day, Employee[] scheduled)
    {
        var named = new Dictionary<int,ClimateSeat>();
        var groups = new Dictionary<(ClimateSeat Seat,string Owner),int>();
        bool authoritative = false;
        ReadClimateAttendance(day, named, groups, ref authoritative);
        if (authoritative) return (named, groups);
        var seatCounts = spaces.ToDictionary(s => s.Seat, s => s.Use == CampusUse.Office || s.Use == CampusUse.Lab ? s.Capacity : 0);
        var garageDesks = _roomMgr.ClimateGarageEmployees();
        var garage = spaces.Find(s => s.Id == 1);
        if (garage != null)
            foreach (var e in scheduled.Where(e => garageDesks.Contains(e.Id)))
            {
                named[e.Id] = garage.Seat;
                seatCounts[garage.Seat] = Math.Max(0,seatCounts[garage.Seat] - 1);
            }
        var studio = spaces.Where(s => s.Floor.Division == "Studio" && seatCounts[s.Seat] > 0).ToArray();
        int next = 0;
        foreach (var e in scheduled)
        {
            if (named.ContainsKey(e.Id)) continue;
            while (next < studio.Length && seatCounts[studio[next].Seat] == 0) next++;
            if (next >= studio.Length) break;
            named[e.Id] = studio[next].Seat;
            seatCounts[studio[next].Seat]--;
        }
        foreach (var division in Empire.Divisions)
        {
            int remaining = division.Staff;
            foreach (var space in spaces.Where(s => s.Floor.Division == division.Kind.ToString() && s.Floor.Region == division.Hub))
            {
                int n = Math.Min(remaining, seatCounts[space.Seat]);
                if (n > 0) groups[(space.Seat, division.Kind.ToString())] = n;
                remaining -= n;
            }
        }
        return (named, groups);
    }
    private void AdvanceClimateDay(int day)
    {
        if (!HasIndustryCampaign) return;
        int month = _calendar.MonthOf(day);
        if (HeatBook.Last.Service >= month) return;
        if (HeatBook.Current.Service != month) HeatBook.Current = new() { Service = month, FromDay = day };
        var period = HeatBook.Current;
        if (period.ThroughDay >= day) return;
        LockClimateForecasts(month);
        ForecastNotice(day,month);
        var spaces = ClimateSpaces(true);
        var liveRooms = spaces.Select(s => s.Id).ToHashSet();
        var buildings = spaces.Select(s => s.Building).Concat(Estate.Floors.Where(f => f.Division != CampusEstate.Vacant).Select(f => f.Building)).ToHashSet();
        foreach (var item in HeatBook.Assets.Where(a => a.Retired == null && (!buildings.Contains(a.Building) || a.Room != 0 && !liveRooms.Contains(a.Room))))
            item.Retired = month + 1;
        foreach (int id in HeatBook.Rooms.Keys.Where(k => !liveRooms.Contains(k)).ToArray()) HeatBook.Rooms.Remove(id);
        foreach (int id in HeatBook.RoomTargets.Keys.Where(k => !liveRooms.Contains(k)).ToArray()) HeatBook.RoomTargets.Remove(id);
        foreach (int id in HeatBook.RoomSchedules.Keys.Where(k => !liveRooms.Contains(k)).ToArray()) HeatBook.RoomSchedules.Remove(id);
        foreach (int id in HeatBook.BuildingSchedules.Keys.Where(k => !buildings.Contains(k)).ToArray()) HeatBook.BuildingSchedules.Remove(id);
        spaces.RemoveAll(s => !s.Operating);
        var onLeave = _teamMgr.Teams.Where(t=>t.OnTeamVacation).SelectMany(t=>t.Members).ToHashSet();
        var scheduled = _empMgr.Employees.Where(e=>GameDevManager.WorkingThisMonth(e) && !onLeave.Contains(e)).OrderBy(e=>e.Id).ToArray();
        var (named, groups) = ClimateAttendance(spaces, day, scheduled);
        var cohorts = groups.ToLookup(kv => kv.Key.Seat, kv => (kv.Key.Owner, kv.Value));
        foreach (var e in scheduled)
            if (e.SickDays > 0 && HeatBook.SickUntil.GetValueOrDefault(e.Id) >= day)
                period.SickAttendance[e.Id] = period.SickAttendance.GetValueOrDefault(e.Id) + 1;
        var people = scheduled.Where(e => named.ContainsKey(e.Id)).ToLookup(e => named[e.Id]);
        PruneClimateHistory(HeatBook.StaffHeatHistory, day);
        PruneClimateHistory(HeatBook.GroupHeatHistory, day);
        var active = HeatBook.Assets.Where(a => a.Retired == null).ToLookup(a => a.Building);
        foreach (var building in spaces.GroupBy(s => s.Building))
            RunClimateBuilding(building.ToArray(), active[building.Key].ToArray(), people, cohorts, period, day);
        period.ThroughDay = day;
        foreach (int id in HeatBook.SickUntil.Where(kv => kv.Value <= day).Select(kv => kv.Key).ToArray()) HeatBook.SickUntil.Remove(id);
        foreach (int id in HeatBook.GroupSickUntil.Keys.Where(id => !liveRooms.Contains(id)).ToArray()) HeatBook.GroupSickUntil.Remove(id);
    }
    private ThermalPeriod ClimateObserved => _closingMonth && _settledBusinessDays == _calendar.Start(GameMonth) && HeatBook.Last.Service == GameMonth - 1 && HeatBook.Last.Service >= 0 ? HeatBook.Last : HeatBook.Current;
    private double ClimateExposure(Employee employee)
    {
        if (!HasIndustryCampaign || employee.IsFounder) return 0;
        var p = ClimateObserved;
        return p.Service < 0 ? 0 : p.Exposure.GetValueOrDefault(employee.Id) / _calendar.MonthLength(p.Service);
    }
    private bool ClimateClosingAttendance(Employee e) => HasIndustryCampaign && _closingMonth && HeatBook.Last.Service == GameMonth - 1 &&
        HeatBook.Last.SickAttendance.GetValueOrDefault(e.Id) > 0 && HeatBook.SickUntil.GetValueOrDefault(e.Id) >= HeatBook.Last.ThroughDay;
    internal double ClimateWorkShare(Employee employee, bool includeAbsence = true)
    {
        if (!HasIndustryCampaign || employee.IsFounder) return 1;
        var p = ClimateObserved;
        if (p.Service < 0) return 1;
        int days = _calendar.MonthLength(p.Service);
        int absent = p.SickAttendance.GetValueOrDefault(employee.Id);
        var loss = ClimateLossDays(days, p.Exposure.GetValueOrDefault(employee.Id) * HeatRules.OutputLoss, absent);
        if (includeAbsence) return 1 - (loss.Direct + loss.Absence) / days;
        // Engine work has already removed all sick workdays. Restore only the overlapping climate penalty.
        var team = _teamMgr.TeamOf(employee);
        int scheduled = Math.Max(0, days - (team?.VacationDaysThisMonth ?? 0) - employee.PersonalLeaveWorkdays);
        int present = Math.Max(0, scheduled - employee.SickWorkdaysThisMonth);
        return present == 0 ? 1 : Math.Max(0, (present + absent - loss.Absence - loss.Direct) / present);
    }
    private static (double Direct, double Absence) ClimateLossDays(double scheduled, double direct, double sick)
    {
        double budget = scheduled * HeatRules.OutputLoss;
        double absence = Math.Min(budget, sick);
        return (Math.Min(budget - absence, direct), absence);
    }

    private string ClimateMonthLossSummary(ThermalPeriod period)
    {
        var loss = Industry.LastClimateLoss is { } saved && saved.Service == period.Service ? saved : MonthClimateLoss(period);
        return HF(loss.NamedOnly ? "loss_legacy" : "loss_days", loss.Direct, loss.Absence);
    }

    private ClimateMonthLoss MonthClimateLoss(ThermalPeriod period)
    {
        int days = _calendar.MonthLength(period.Service);
        double direct = 0, sick = 0;
        foreach (int id in period.Exposure.Keys.Union(period.SickAttendance.Keys))
        {
            var loss = ClimateLossDays(days, period.Exposure.GetValueOrDefault(id) * HeatRules.OutputLoss, period.SickAttendance.GetValueOrDefault(id));
            direct += loss.Direct;
            sick += loss.Absence;
        }
        var sickGroups = Industry.ClimateGroupSickDays.GetValueOrDefault(period.Service);
        foreach (var division in Empire.Divisions)
        {
            string owner = ClimateLossOwner(period, division);
            double total = period.GroupLostDays.GetValueOrDefault(owner);
            if (total == 0) continue;
            if (sickGroups == null) return new(period.Service, direct, sick, true);
            double absent = sickGroups.GetValueOrDefault(owner);
            var loss = ClimateLossDays((double)days * division.Staff, Math.Max(0, total - absent), absent);
            direct += loss.Direct;
            sick += loss.Absence;
        }
        return new(period.Service, direct, sick, false);
    }
    private float ClimateSatisfactionLoss(Employee employee)
    {
        if (!HasIndustryCampaign || employee.IsFounder) return 0;
        var period = ClimateObserved;
        return period.Service < 0 ? 0 : (float)(period.SatisfactionExposure.GetValueOrDefault(employee.Id) * HeatRules.SatisfactionLoss / _calendar.MonthLength(period.Service));
    }
    internal float ClimateRecovery(Employee employee) => (float)(1 - ClimateExposure(employee) * HeatRules.RecoveryLoss);
    private double ClimateDivisionShare(EmpireDivision division)
    {
        var p = ClimateObserved;
        if (p.Service < 0 || division.Staff == 0) return 1;
        double capacity = division.Staff * (double)_calendar.MonthLength(p.Service);
        return 1 - Math.Min(HeatRules.OutputLoss, p.GroupLostDays.GetValueOrDefault(ClimateLossOwner(p, division)) / capacity);
    }
    private string ClimateLossOwner(ThermalPeriod period, EmpireDivision division) =>
        period.GroupLostDays.ContainsKey(CampusOwner(division)) || Empire.Find(division.Kind) != division ? CampusOwner(division) : division.Kind.ToString();

    private void CloseClimateService()
    {
        if (CaptureClimateService() is { } service) PayClimateService(service);
    }

    private ThermalPeriod CaptureClimateService()
    {
        if (!HasIndustryCampaign || HeatBook.Last.Service >= GameMonth - 1 || HeatBook.Current.Service != GameMonth - 1) return null;
        var p = HeatBook.Current;
        HeatBook.Assets.RemoveAll(a => a.Retired < GameMonth);
        foreach (int month in Industry.ClimateGroupSickDays.Keys.Where(month => month < p.Service).ToArray())
            Industry.ClimateGroupSickDays.Remove(month);
        Industry.LastClimateLoss = MonthClimateLoss(p);
        HeatBook.Last = p;
        HeatBook.Current = new();
        return p;
    }

    private void PayClimateService(ThermalPeriod service)
    {
        foreach (var (region, bill) in service.Regions.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            SettleBill(region, region, bill);
        foreach (var (campus, invoice) in service.Campuses.OrderBy(kv => kv.Key))
            SettleBill(invoice.Region, FormattableString.Invariant($"campus/{campus}"), invoice.Usage);

        void SettleBill(string region, string site, ClimateUsage bill)
        {
            double Pay(double amount, string category)
            {
                if (amount <= 0) return 0;
                string id = FormattableString.Invariant($"climate/{GameMonth}/{site}/{category}");
                float cash = _res.Money;
                if (GovernanceCash >= amount && _res.SpendMoney((float)amount, category, id)) return (double)cash - _res.Money;
                bill.Unpaid += amount;
                Empire.Arrears += amount;
                return 0;
            }
            bill.FuelPaid = Pay(bill.FuelCost, "heating_fuel");
            bill.MaintenancePaid = Pay(bill.Maintenance, "heating_service");
            bill.HeatingPaid = Pay(bill.Heating, "heating");
            bill.CoolingPaid = Pay(bill.Cooling, "air_conditioning");
            bill.ElectricityPaid = Pay(bill.Electricity, "electricity");
            PostClimateEnergy(GameMonth, region, site, bill);
        }
    }
}
public sealed record ClimateMonthLoss(int Service, double Direct, double Absence, bool NamedOnly);

public partial class IndustryCampaignData
{
    public ClimateMonthLoss LastClimateLoss { get; set; }
    public Dictionary<int, Dictionary<string,double>> ClimateGroupSickDays { get; set; } = new();
}

public partial class RoomManager
{
    internal HashSet<int> ClimateGarageEmployees() => _furniture.Values.Where(f => f.Id == OfficeFurniture.WorkstationId && f.EmployeeId.HasValue).Select(f => f.EmployeeId.Value).ToHashSet();
}
