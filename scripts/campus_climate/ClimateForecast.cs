using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed record ClimateEstimate(double Monthly, double ElectricityKwh, double FuelKwh, double DistrictKwh, bool Comfortable, double Discomfort);

    private ClimateEstimate EstimateClimate(ClimateSpace[] spaces, IReadOnlySet<int> targetRooms,
        Dictionary<(int Room, string Group), ThermalEquipment> installed, int month,
        IReadOnlySet<(int Room,string Group)> stopped = null)
    {
        string region = spaces[0].Floor.Region;
        var people = spaces.ToDictionary(s => s.Id, s => HeatBook.Rooms.GetValueOrDefault(s.Id)?.People ?? s.Capacity);
        var air = spaces.ToDictionary(s => s.Id, s => HeatBook.Rooms.GetValueOrDefault(s.Id) is { } prior ? prior.NightAir ?? prior.Air : HeatRules.Initial);
        var weather = Weather(region, month);
        stopped ??= StoppedClimateSlots(spaces[0].Building);
        var usage = new ClimateUsage();
        double discomfort = 0;
        for (int day = 1; day <= _calendar.MonthLength(month); day++)
        {
            var result = SolveClimateDay(spaces, installed, people, air, month, weather.At(day), usage, stopped);
            foreach (var (id, temperature) in result)
            {
                air[id] = temperature.Reading.NightAir ?? temperature.Reading.Air;
                if (targetRooms.Contains(id)) discomfort += temperature.Reading.Stress;
            }
        }
        return new(usage.Heating + usage.Maintenance + usage.Cooling + usage.Electricity + usage.FuelCost,
            usage.Kwh, usage.FuelKwh, usage.DistrictKwh, discomfort < 0.000001, discomfort);
    }

    private Dictionary<(int Room, string Group), ThermalEquipment> ClimateInstalled(int building) => HeatBook.Assets
        .Where(a => a.Building == building && a.Retired == null)
        .ToDictionary(a => (a.Room, ThermalData.Equipment[a.Item].Group), a => ThermalData.Equipment[a.Item]);

    private HashSet<(int Room,string Group)> StoppedClimateSlots(int building) => HeatBook.Assets
        .Where(a => a.Building == building && a.Retired == null && a.Stopped)
        .Select(a => (a.Room, ThermalData.Equipment[a.Item].Group)).ToHashSet();

    private ClimateEstimate EstimateClimateChoice(ClimateSpace room, ClimateSpace[] building, string scope, string group, ThermalEquipment equipment)
    {
        var installed = ClimateInstalled(room.Building);
        var slot = (scope == "building" ? 0 : room.Id, group);
        if (equipment == null) installed.Remove(slot);
        else installed[slot] = equipment;
        var stopped = StoppedClimateSlots(room.Building);
        if (ActiveClimateAsset(room, scope, group)?.Item != equipment?.Id) stopped.Remove(slot);
        return EstimateClimate(building, scope == "building" ? building.Select(s => s.Id).ToHashSet() : new HashSet<int> { room.Id }, installed, GameMonth, stopped);
    }
}
