using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private sealed record CampusLightingRules(Dictionary<string,double> Watts, double HoursPerDay, double DaylightWeight, double AreaPerFixture);
    private sealed record CampusMoraleRules(double CampusBonus, double RoomLightWeight, double NeutralLight);
    private sealed record CampusEnvironmentRules(CampusLightingRules CampusLighting, CampusMoraleRules CampusComfortMorale, CampusAirRules CampusAirQuality);
    private static readonly Lazy<CampusEnvironmentRules> CampusEnvironment = new(() =>
        JsonSerializer.Deserialize<CampusEnvironmentRules>(FileAccess.GetFileAsString("res://scripts/campus_construction_rules.json"))
        ?? throw new JsonException("Missing campus environment rules"));

    private (IndustryCampaignData Campaign, int Close, Dictionary<int,float> Deltas) _campusComfort;

    private float CampusComfortSatisfaction(Employee employee)
    {
        if (!HasIndustryCampaign || _workplace == null || employee.IsFounder) return 0;
        if (_campusComfort.Campaign != Industry || _campusComfort.Close != GameMonth)
            _campusComfort = (Industry, GameMonth, CaptureCampusComfort());
        return _campusComfort.Deltas.GetValueOrDefault(employee.Id);
    }

    private Dictionary<int,float> CaptureCampusComfort()
    {
        var deltas = new Dictionary<int,float>();
        var morale = CampusEnvironment.Value.CampusComfortMorale;
        var titles = Estate.Sites().ToDictionary(s => -s.Id);
        var employees = _empMgr.Employees.Where(e => !e.IsFounder && GameDevManager.WorkingThisMonth(e)).ToArray();
        foreach (var group in employees.Where(e => _workplace.People.GetValueOrDefault(e.Id) is { Home: false, Occupied: not null })
            .GroupBy(e => _workplace.People[e.Id].Campus))
        {
            double comfort = WorkplaceSiteStats(group.Key).Amenity * morale.CampusBonus;
            var site = titles.GetValueOrDefault(group.Key);
            var garage = group.Key == 1 && InStarterGarage ? StarterGarageTitle : null;
            var light = garage != null ? RoomLighting(garage) : site == null ? null : RoomLighting(site);
            foreach (var employee in group)
            {
                int room = garage != null && _workplace.People[employee.Id].Occupied.Value is { Floor: 1, Room: 0 }
                    ? 1 : garage == null ? _workplace.People[employee.Id].Occupied.Value.Room : 0;
                double roomDelta = light != null && light.TryGetValue(room, out double level)
                    ? (level - morale.NeutralLight) * morale.RoomLightWeight : 0;
                deltas[employee.Id] = (float)(comfort + roomDelta);
            }
        }
        return deltas;
    }

    private static Dictionary<int,double> RoomLighting(CampusTitle site)
    {
        var lighting = CampusEnvironment.Value.CampusLighting;
        var facts = site.StarterGarage ? GarageFactsInService(site) : site.Facts;
        var plan = site.StarterGarage ? GarageInService(site) : site.Layout;
        var fixtures = facts.Terminals.Where(t => lighting.Watts.ContainsKey(t.Kind)).ToLookup(t => t.Space);
        var floors = facts.Floors.ToDictionary(f => f.Id);
        var plans = plan.Levels.ToDictionary(f => f.Id);
        var rooms = plan.Spaces.ToDictionary(r => r.Id);
        return facts.Rooms.Where(r => site.StarterGarage || site.Usable(r)).ToDictionary(r => r.Id, r => {
            var floor = floors[r.Level];
            double daylight = floor.Storey >= 0 && ClimateExteriorWall(rooms[r.Id].Outline, plans[r.Level].Outline)
                ? floor.Daylight * lighting.DaylightWeight : 0;
            double fixtureLight = fixtures[r.Id].Sum(t => t.Count * BuildRules.Items[t.Kind].Light) * lighting.AreaPerFixture / r.Area;
            return Math.Clamp(daylight + fixtureLight, 0, 1);
        });
    }

    private static (double Monthly, double Watts) CampusLightingLoad(CampusTitle site, bool operatingOnly)
    {
        var power = CampusEnvironment.Value.CampusLighting.Watts;
        var facts = site.StarterGarage ? GarageFactsInService(site) : site.Facts;
        var rooms = facts.Rooms.Where(r => site.StarterGarage || (operatingOnly ? site.Usable(r) : site.Available && !site.PrivateRoom(r))).Select(r => r.Id).ToHashSet();
        double monthly = 0, watts = 0;
        foreach (var fixture in facts.Terminals)
        {
            if (!power.TryGetValue(fixture.Kind, out double ratedWatts) || !rooms.Contains(fixture.Space)) continue;
            monthly += fixture.Count * BuildRules.Items[fixture.Kind].Monthly * BuildRules.Tiers[fixture.Tier].Factor;
            watts += fixture.Count * ratedWatts;
        }
        return (monthly, watts);
    }

    private void SettleCampusLighting()
    {
        // Close on the installed stock before this month's construction advance commissions new rooms.
        int service = Math.Max(0, GameMonth - 1);
        double hours = CampusEnvironment.Value.CampusLighting.HoursPerDay * _calendar.MonthLength(service);
        foreach (var site in Estate.Sites().Where(s => s.Available).OrderBy(s => s.Id))
        {
            double kwh = CampusLightingLoad(site, operatingOnly: true).Watts * hours / 1000;
            if (kwh <= 0) continue;
            double tariff = ThermalData.Regions[site.Region].Electricity;
            ReadClimateEnergyPrice(site.Region, service, ref tariff);
            double bill = kwh * tariff;
            if (bill <= 0) continue;
            if (!PayDivisionCash(bill, "lighting_electricity")) Empire.Arrears += bill;
            else PostEconomy(GameMonth, "player", "campus-lighting", site.Id.ToString(CultureInfo.InvariantCulture), EconomyArea(site.Region),
                new WorldEconomy.FactorBill(WorldEconomy.Factor.ElectricityKwh, (decimal)kwh, (decimal)bill));
        }
    }
}
