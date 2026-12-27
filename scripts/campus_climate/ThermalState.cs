using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed record ClimateRegion(double[] Monthly, double Dryness, double Electricity, bool South);
internal sealed record WeatherRules(double HeatFrom, double ColdBelow, double SnowBelow, double Chance, double SnowShare,
    double HeatDelta, double ColdDelta, double SnowDelta, int LeadDays, int MinDays, int MaxDays, double Variation);
internal sealed record ClimateEnvelope(string Site, double Wall, double Window, double Roof, double Insulation);
internal sealed record ThermalRules(double Low, double High, double Initial, double HeatTarget, double CoolTarget,
    double CapacityPerArea, double ConductancePerArea, double WallShare, double WindowShare, double RoofShare,
    double StaffGainKw, double Hours, double OperatingHours, double MaxKwPerArea, double ReliefPerSeat,
    double StressDegrees, double CrowdWeight, double AreaPerPerson, double MaxCrowd, double SatisfactionLoss,
    double SatisfactionStressThreshold, double MildSatisfactionExposureWeight, double RecoveryLoss, double OutputLoss, double SickChance, int SickExposureDays, int SickMinDays, int SickMaxDays,
    double InsulationMaxMm, double InsulationResistancePerMm, double InsulationCostPerM2Mm, double BareTerminal, double CoatBelow, double CoatReliefDegrees, double NaturalVentilationConductancePerArea, double NightSetbackDegrees, int LeafStart, int LeafEnd, ClimateEnvelope Legacy, WeatherRules Weather);
internal sealed record ThermalEquipment(string Id, string Group, string Scope, string Energy, string Tech,
    double Purchase, double Install, double Maintenance, double UnitRate, double Kw, double Efficiency,
    double Relief, double ResearchCost, int Life, bool Outdoor, string Route);
internal static class ThermalData
{
    private const string Root = "res://scripts/campus_climate/";
    internal static T Read<T>(string file) => JsonSerializer.Deserialize<T>(Godot.FileAccess.GetFileAsString(Root + file))
        ?? throw new JsonException("Missing climate resource " + file);
    internal static readonly ThermalRules Rules = Read<ThermalRules>("thermal_rules.json");
    internal static readonly Dictionary<string, ClimateRegion> Regions = Read<Dictionary<string, ClimateRegion>>("climate_regions.json");
    internal static readonly Dictionary<string, ThermalEquipment> Equipment = (Godot.FileAccess.FileExists(Root + "thermal_equipment.json") ? Read<ThermalEquipment[]>("thermal_equipment.json") : Array.Empty<ThermalEquipment>()).ToDictionary(s => s.Id, StringComparer.Ordinal);
}
internal readonly record struct ClimateSeat(int Floor, int Ordinal);
internal sealed record RegionWeatherMonth(int Period, double Normal, string Event, double Delta, int From, int Through)
{
    internal double At(int day) => Normal + (day >= From && day <= Through ? Delta : 0);
}
public sealed record ClimateAsset(int Id, int Building, int Room, string Item, int Opened, double Basis, int Life)
{
    // Retirement is recognized at the next financial close, including the unamortized basis.
    public int? Retired { get; set; }
    public bool Stopped { get; set; }
    internal double Book(int month) => month < Opened || Retired <= month ? 0 : CampusFloor.Value(Basis, Opened, month, Life);
}
public sealed class ClimateRoomReading
{
    public double Air { get; set; }
    public double Felt { get; set; }
    public double? NightAir { get; set; }
    public double Stress { get; set; }
    public int People { get; set; }
    public int SickStarts { get; set; }
}
public sealed class ClimateUsage
{
    public double Heating { get; set; }
    public double Maintenance { get; set; }
    public double MaintenancePaid { get; set; }
    public double FuelPaid { get; set; }
    public double Cooling { get; set; }
    public double Electricity { get; set; }
    public double Kwh { get; set; }
    public double FuelKwh { get; set; }
    public double DistrictKwh { get; set; }
    public double FuelCost { get; set; }
    public double DeliveredHeat { get; set; }
    public double DeliveredCold { get; set; }
    public double Unpaid { get; set; }
    public double HeatingPaid { get; set; }
    public double CoolingPaid { get; set; }
    public double ElectricityPaid { get; set; }
}
public sealed class ThermalRoomMonth
{
    public int Days {get;set;}
    public double AirSum {get;set;}
    public double HeatKwh {get;set;}
    public double ColdKwh {get;set;}
    public double StaffStressDays {get;set;}
    public int SickStarts {get;set;}
}
public sealed record CampusClimateInvoice(string Region, ClimateUsage Usage);

public sealed class ThermalPeriod
{
    public int Service { get; set; } = -1;
    public int FromDay { get; set; }
    public int ThroughDay { get; set; }
    public Dictionary<int,ThermalRoomMonth> Rooms {get;set;} = new();
    public Dictionary<int,double> Exposure { get; set; } = new();
    public Dictionary<int,double> SatisfactionExposure { get; set; } = new();
    public Dictionary<int,int> SickStarts { get; set; } = new();
    public Dictionary<int,int> SickAttendance { get; set; } = new();
    public Dictionary<string,double> GroupLostDays { get; set; } = new();
    public Dictionary<string,ClimateUsage> Regions { get; set; } = new(); // Legacy saved service periods.
    public Dictionary<int,CampusClimateInvoice> Campuses { get; set; } = new();

    internal ClimateUsage CampusUsage(int campus, string region)
    {
        if (!Campuses.TryGetValue(campus, out var invoice))
            Campuses.Add(campus, invoice = new(region, new()));
        return invoice.Usage;
    }
}
// The estate save converter preserves the installation's serial when its footprint is moved or restored.
public sealed record ClimateDailyExposure(int Day, double Stress);

public enum ClimateSchedule { AllDay, WorkHours, NightSetback }

public sealed record ClimateTemperatureTargets(double Winter, double Summer);

public sealed class CampusClimateState
{
    public int ResearchClose { get; set; } = -1;
    public double ResearchCredit { get; set; }
    public Dictionary<int, RivalClimateResearch> RivalResearch { get; set; } = new();
    public Dictionary<int, RivalClimateResearchOrder> PendingRivalResearch { get; set; } = new();
    public ClimateTemperatureTargets CompanyTargets { get; set; }
    public Dictionary<int,ClimateTemperatureTargets> RoomTargets { get; set; } = new();
    public bool ManagedPurchaseLifecycle { get; set; }
    public Dictionary<int,ClimateSchedule> BuildingSchedules { get; set; } = new();
    public Dictionary<int,ClimateSchedule> RoomSchedules { get; set; } = new();
    public int NextRoom { get; set; } = 2;
    public int NextAsset { get; set; } = 1;
    public List<ClimateAsset> Assets { get; set; } = new();
    public Dictionary<int,ClimateRoomReading> Rooms { get; set; } = new();
    public ThermalPeriod Current { get; set; } = new();
    public ThermalPeriod Last { get; set; } = new();
    public Dictionary<int,int> SickUntil { get; set; } = new();
    public Dictionary<int,List<ClimateDailyExposure>> StaffHeatHistory { get; set; } = new();
    public Dictionary<int,List<ClimateDailyExposure>> GroupHeatHistory { get; set; } = new();
    public Dictionary<int,Dictionary<int,int>> GroupSickUntil { get; set; } = new();
    [JsonInclude] internal Dictionary<string,RegionWeatherMonth[]> Forecasts { get; private set; } = new();
    internal double Book(int month) => Assets.Sum(a => a.Book(month));
    internal double Depreciation(int close) => Assets.Where(a => a.Opened < close).Sum(a => a.Book(close - 1) - a.Book(close));
    private static bool ValidTargets(ClimateTemperatureTargets targets) => targets == null ||
        double.IsFinite(targets.Winter) && double.IsFinite(targets.Summer) && targets.Winter <= targets.Summer;
    internal void Validate(CampusEstate estate, int month)
    {
        if (!double.IsFinite(ResearchCredit) || ResearchCredit < 0 || ResearchClose > month || NextRoom < 2 || NextAsset < 1 || Assets == null || Rooms == null || Current == null || Last == null ||
            Forecasts == null || BuildingSchedules == null || RoomSchedules == null ||
            BuildingSchedules.Concat(RoomSchedules).Any(s => s.Key == 0 || !Enum.IsDefined(s.Value)) || StaffHeatHistory == null || GroupHeatHistory == null || RoomTargets == null || !ValidTargets(CompanyTargets) || RoomTargets.Any(r => r.Key == 0 || r.Value == null || !ValidTargets(r.Value)) || SickUntil == null || GroupSickUntil == null || Last.Service >= month || Current.Service > month)
            throw new JsonException("Invalid campus climate clock");
        var ids = estate.Floors.SelectMany(f => f.Rooms).Select(i => i.ClimateRoomId).Where(id => id != 0).ToArray();
        if (ids.Any(id => id < 2 || id >= NextRoom) || ids.Distinct().Count() != ids.Length ||
            Assets.Any(a => a == null || a.Id <= 0 || a.Id >= NextAsset || a.Building == 0 ||
                !ThermalData.Equipment.ContainsKey(a.Item) || a.Opened > month || a.Opened < 0 || a.Basis < 0 || a.Life < 1 || a.Retired < a.Opened) ||
            Assets.Where(a => a.Retired == null).GroupBy(a => (a.Building,a.Room,ThermalData.Equipment[a.Item].Group)).Any(g => g.Count()>1) ||
            Assets.Select(a => a.Id).Distinct().Count() != Assets.Count || Rooms.Any(r => r.Key == 0 || r.Value == null || !double.IsFinite(r.Value.Air + r.Value.Felt)))
            throw new JsonException("Invalid climate installation or room");
        foreach (var p in new[] {Current, Last})
            if (p.Rooms == null || p.Exposure == null || p.SatisfactionExposure == null || p.SickStarts == null || p.SickAttendance == null || p.GroupLostDays == null || p.Regions == null || p.Campuses == null || p.FromDay > p.ThroughDay ||
                p.Regions.Any(r => !ThermalData.Regions.ContainsKey(r.Key) || r.Value == null || r.Value.Kwh < 0 || r.Value.Electricity < 0) ||
                p.Campuses.Values.Any(c => c == null || c.Region == null || !ThermalData.Regions.ContainsKey(c.Region) || c.Usage == null || c.Usage.Kwh < 0 || c.Usage.Electricity < 0))
                throw new JsonException("Invalid climate service period");
        foreach (var (region, pair) in Forecasts)
            if (!ThermalData.Regions.ContainsKey(region) || pair is not {Length: 2} || pair.Any(w => w == null || w.Event is not ("normal" or "heat" or "cold" or "snow")) || pair[0].Period + 1 != pair[1].Period)
                throw new JsonException("Invalid weather forecast");
    }
}
public partial class IndustryCampaignData
{
    public CampusClimateState Climate { get; set; } = new();
}
