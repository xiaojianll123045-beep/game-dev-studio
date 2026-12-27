using System;
using System.Collections.Generic;
using System.Text.Json;

internal sealed record HardwarePeripheralProfile(double ReferenceCost, double ReferenceWatts, double ElectronicsShare, double WorkflowGain);
internal sealed record HardwarePeripheralCatalog(Dictionary<string, HardwarePeripheralProfile> Parts);

internal static class HardwarePeripherals
{
    private static readonly Lazy<HardwarePeripheralCatalog> Catalog = new(() => JsonSerializer.Deserialize<HardwarePeripheralCatalog>(
        Godot.FileAccess.GetFileAsString("res://scripts/world_tech/hardware_peripherals.json")));

    private static HardwarePeripheralProfile Profile(string id) => Catalog.Value.Parts[id];

    internal static (double Cost, double Watts) Quote(string id, IndustryHardwareBlueprint board, double costFactor, double memoryPrice)
    {
        var part = Profile(id);
        double electronics = part.ElectronicsShare;
        // The controller follows the board's physical process and component market. Mechanical and display loads remain.
        double process = 1 + Math.Log(board.PhysicalProcessGrade);
        return (part.ReferenceCost * ((1 - electronics) + electronics * costFactor * memoryPrice / process),
            part.ReferenceWatts * ((1 - electronics) + electronics / process));
    }

    internal static double WorkflowGain(string id) => Profile(id).WorkflowGain;
}
