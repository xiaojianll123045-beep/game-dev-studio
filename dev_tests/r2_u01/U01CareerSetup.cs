using System.Linq;

public partial class GameManager
{
    internal GameProject U01ReviewPort(GameProject source)
    {
        var studio = _competitor.Studios.First(s => s.IsOperating && !ControlsCorporateStudio(s));
        var company = PopulationCompany(studio.Name);
        if (company != null) BindTierOne(company, studio);
        if (!MarketRivals.Firms.Any(f => f.Name == studio.Name)) AddRival(studio, "platform", "patent", GameMonth / 3, 2000);
        var firm = MarketRivals.Firms.First(f => f.Name == studio.Name);
        int quarter = firm.ModelQuarter;
        firm.ShippedModels[quarter] = new(GameMonth, 100000);
        firm.ModelBlueprints[quarter] = new() { Form = IndustryDevice.Home, FirmwareLock = true, Architecture = 4 };
        firm.Sdk = .9;
        firm.Performance = 100;
        var target = RivalTargets().FirstOrDefault(t => t.Maker == studio.Name && t.ModelQuarter == quarter);
        if (target == null) return null;
        string owner = RivalTechCompany(studio.Name);
        var policy = PreviewF05RegionPolicy(target, owner, HomeRegion, PlayerTechCompany);
        SetF05RegionPolicy(owner, policy, true, null);
        var sdk = PreviewPlatformSdk(PlayerTechCompany, ModelSdkTarget(target));
        if (!sdk.HasAccess && !TryBuyPlatformSdk(sdk)) return null;
        var port = new GameProject { Name = "Orion Console", Platform = target.Platform,
            Blueprint = new DesignBlueprint().ForTarget(target), DevProgress = 1, Phase = DevPhase.ReadyToRelease,
            PostRelease = PostReleaseType.Port, BaseProject = source };
        _devMgr.Projects.Add(port);
        return port;
    }
}
