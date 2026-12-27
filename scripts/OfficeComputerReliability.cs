using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;

internal sealed record OfficeComputerReliability(double WearReferenceYears, double AgeRiskScale, double PersonalRepairMonths,
    double MaximumRecommendedInletCelsius, double ThermalActivationElectronVolts)
{
    internal static readonly Lazy<OfficeComputerReliability> Config = new(() =>
        JsonSerializer.Deserialize<OfficeComputerReliability>(Json.Stringify(
            GD.Load<Json>("res://assets/office_computer_reliability.json").Data)));

    internal double MonthlyRisk(double baseline, int ageMonths, double? roomAir)
    {
        double wear = Math.Max(0, ageMonths) / (12 * WearReferenceYears) * AgeRiskScale;
        const double kelvinOffset = 273.15;
        const double boltzmannElectronVolts = 8.617333262e-5;
        double reference = MaximumRecommendedInletCelsius + kelvinOffset;
        double operating = Math.Max(roomAir ?? MaximumRecommendedInletCelsius, MaximumRecommendedInletCelsius) + kelvinOffset;
        double thermalAcceleration = Math.Exp(ThermalActivationElectronVolts / boltzmannElectronVolts * (1 / reference - 1 / operating));
        return Math.Clamp(baseline * (1 + wear) * thermalAcceleration, 0, 1);
    }
}

public partial class GameManager
{
    private Dictionary<long, double> ComputerRoomTemperatures()
    {
        var temperatures = new Dictionary<long, double>();
        if (!HasIndustryCampaign) return temperatures;
        var rooms = ClimateSpaces().ToDictionary(space => space.Seat, space => space.Id);
        foreach (var (seat, location) in _workSeats)
        {
            string socket = WorkplaceSocket(seat);
            var company = CurrentComputer(socket);
            var device = ComputerAtWorkstation(socket);
            var climateSeat = new ClimateSeat(seat.Floor, seat.Floor == 1 && seat.Room == 0 ? -1 : location.Installation);
            if (!rooms.TryGetValue(climateSeat, out int room)) continue;
            double air;
            if (HeatBook.Last.Service == GameMonth - 1 && HeatBook.Last.Rooms.GetValueOrDefault(room) is { Days: > 0 } month)
                air = month.AirSum / month.Days;
            else if (HeatBook.Rooms.TryGetValue(room, out var reading)) air = reading.Air;
            else continue;
            if (device != null) temperatures[device.Id] = air;
            if (company == null) continue;
            temperatures[company.Id] = air;
            // Shared hosts have no separate room assignment in the office layout.
            if (company.Host != 0) temperatures.TryAdd(company.Host, air);
        }
        return temperatures;
    }

    private double ComputerFailureRisk(ComputerAsset asset, IReadOnlyDictionary<long, double> temperatures) =>
        OfficeComputerReliability.Config.Value.MonthlyRisk(asset.Failure, asset.ServiceMonths ?? GameMonth - asset.Month,
            temperatures.TryGetValue(asset.Id, out double air) ? air : null);
}
