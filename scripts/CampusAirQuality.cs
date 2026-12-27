using System;
using System.Linq;

public partial class GameManager
{
    private sealed record CampusAirRules(double RoomHeight, double InfiltrationAch, double WindowAch,
        double ExhaustM3h, double RecoveryM3h, double FilterCleanAirM3h, double OutdoorM3hPerPerson, double MaxDailySickChance);

    private readonly record struct CampusCleanAir(double Exhaust, double Recovery, double Filter);

    private ILookup<int,CampusTerminal> OperatingCampusAirTerminals(ClimateSpace room) => Estate.Sites(room.Floor.Region)
        .FirstOrDefault(s => s.Id == -room.Seat.Floor)?.Facts.Terminals
        .Where(t => t.Kind is "exhaust" or "recovery" or "filter").ToLookup(t => t.Space);

    private static CampusCleanAir CampusRoomCleanAir(ILookup<int,CampusTerminal> terminals, int room)
    {
        if (terminals == null) return default;
        double exhaust = 0, recovery = 0, filter = 0;
        var rules = CampusEnvironment.Value.CampusAirQuality;
        foreach (var terminal in terminals[room])
        {
            double count = terminal.Count * BuildRules.Tiers[terminal.Tier].Factor;
            switch (terminal.Kind)
            {
                case "exhaust": exhaust += rules.ExhaustM3h * count; break;
                case "recovery": recovery += rules.RecoveryM3h * count; break;
                case "filter": filter += rules.FilterCleanAirM3h * count; break;
            }
        }
        return new(exhaust, recovery, filter);
    }

    // Outdoor air addresses stale air. Recirculating filtration only adds particle removal.
    private static (double FreshAir, double CleanAir) CampusAirQuality(double area, int people, bool windowsOpen, CampusCleanAir equipment)
    {
        if (people <= 0) return (1, 1);
        var rules = CampusEnvironment.Value.CampusAirQuality;
        double outdoor = area * rules.RoomHeight * (windowsOpen ? rules.WindowAch : rules.InfiltrationAch)
            + equipment.Exhaust + equipment.Recovery;
        double demand = people * rules.OutdoorM3hPerPerson;
        return (Math.Clamp(outdoor / demand, 0, 1), Math.Clamp((outdoor + equipment.Filter) / demand, 0, 1));
    }

    private static double CampusAirSickRisk(double cleanAir) =>
        (1 - cleanAir) * CampusEnvironment.Value.CampusAirQuality.MaxDailySickChance;

    private static double CombinedRoomSickRisk(double heat, double air) => heat + (1 - heat) * air;
}
