using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private void U04VerifyLockMessages()
    {
        var system = SoftwareCurrentSystem("PDP");
        var wizard = new WizardTechnology(this);
        var project = new SoftwareProject { Genre = (int)SoftwareCategory.SystemTools, ProductLine = new() { LanguageId = "ASM", RequiredSystemPermission = 3 } };
        string expected = Loc.TrF("software.line.system_permission", U04SystemName(system), U04Text("api3"));
        string preview = PreviewSoftwareToolPermission(project, 3, new[] { system });
        var row = SoftwareSystems(wizard, project.ProductLine).First(s => s.Id == system.SystemId);
        if (row.Enabled || row.Reason != expected || preview != expected || expected.Contains("{0}")) throw new InvalidOperationException(expected);
        foreach (var key in new[] { ProjectAdaptationRules.LanguageUnsupportedKey, ProjectAdaptationRules.EngineUnsupportedKey, ProjectAdaptationRules.EngineLanguageUnsupportedKey })
        {
            string language = Loc.Tr("tech_history.language.asm"), engine = "Atlas Engine 2", target = U04SystemName(system);
            string first = key == ProjectAdaptationRules.LanguageUnsupportedKey ? language : engine;
            string second = key == ProjectAdaptationRules.EngineLanguageUnsupportedKey ? language : target;
            string reason = wizard.U04SoftwareRow(project.ProductLine, system.SystemId, target, key, engine).Reason;
            if (reason != Loc.TrF(key, first, second)) throw new InvalidOperationException(reason);
            GD.Print($"U04 LOCK {key} {reason}");
        }
        GD.Print("U04 PERMISSION " + expected);
    }

    private void U04SeedMarket()
    {
        var os = new OsProduct { Id = "AtlasOS", Name = "Atlas OS", CompanyId = PlayerTechCompany, License = new(OsLicensePolicy.Retail, 20), Architecture = OsArchitecture.Preemptive };
        os.Versions.Add(new() { Major = 1, ReleasedMonth = GameMonth, Quality = new(60, 60, 60, 60, 60) });
        OsProjects.Products.Add(os);
        TechAvailability.PublishSystem(PlayerTechCompany, os.Id);
        HardwareDevelopment.HardwareSystemSales.Add(new(GameMonth, os.Id, 1, "Atlas 100", IndustryDevice.Desktop, HomeRegion, 200, 2) { MemoryMb = 16 });
        HardwareDevelopment.HardwareSystemSales.Add(new(GameMonth, "PDP", 0, "Atlas 200", IndustryDevice.Desktop, HomeRegion, 500, 4) { MemoryMb = 16 });
    }

    private string U04DraftState() => System.Text.Json.JsonSerializer.Serialize(_software.Draft?.ProductLine);
}
