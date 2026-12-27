using System;
using System.Linq;

public partial class GameManager
{
    private OfficeComputerBuild NewOfficeBuild(string model) =>
        new(model, PC.AssemblyStandard(model, part => OfficePartAvailable(part, model))) { HardwareParts = true };

    private bool OfficePartAvailable(ComputerPart part, string model) => PC.Eligible(part, model) &&
        WorldTechnology.IsAvailable(part.Tech) && (part.Id switch {
            "gpu" => AcceleratorTechnology(IndustryAccelerator.Graphics) is not string technology || WorldTechnology.IsAvailable(technology),
            "hdd" or "pcdisk" => HardwareMediumAvailable(IndustryMedium.Disk),
            "ssd" => HardwareMediumAvailable(IndustryMedium.SolidState),
            _ => true
        });

    private bool ValidOfficeAssembly(OfficeComputerBuild build) => PC.Valid(build, WorldTechnology.IsAvailable) &&
        (!build.HardwareParts || build.Parts.All(id => OfficePartAvailable(PC.Part(id), build.Model)));

    private OfficeComputerBuild OfficeAssemblyPreset(string model, string role, int preset)
    {
        var standard = NewOfficeBuild(model);
        if (preset == 1) return standard;
        if (preset == 0)
        {
            string[] core = standard.Parts.Where(id => PC.Part(id).Group is "cpu" or "ram" or "board" or "power" or "case" or "input").ToArray();
            return standard with { Parts = core };
        }
        int index = Array.IndexOf(PC.Roles, role);
        return UpgradeBuilds(PC.Model(model), role).Select(Assembly)
            .OrderByDescending(offer => PC.Work(offer.Build, offer.Quote.Performance)[index])
            .ThenByDescending(offer => offer.Quote.Performance).ThenBy(offer => offer.Price)
            .FirstOrDefault()?.Build ?? standard;
    }
}
