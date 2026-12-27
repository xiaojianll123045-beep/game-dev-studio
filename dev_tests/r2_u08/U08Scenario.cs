using System.Linq;

public partial class GameManager
{
    internal GameProject U08SeedOperations()
    {
        RegisterOpeningMarketRivals();var peer=_competitor.OperatingStudios.First();
        RecordFoundryDeliveryClaim(PlayerTechCompany,peer.Name,"AT-01",25000);RecordFoundryDeliveryClaim(peer.Name,PlayerTechCompany,"AT-02",40000);
        Empire.CloudClients=100000;Empire.CloudRegion="EU";
        foreach(var id in new[]{"network.fixed_broadband","media.Digital","commerce.digital_payments","virt"})WorldTechnology.Record(new(id,null,WorldTechEvidenceKind.Snapshot,"opening_snapshot",GameMonth,"u08/"+id));
        WorldTechnology.Record(new("physics_v1",PlayerTechCompany,WorldTechEvidenceKind.Actual,"probe-research",GameMonth,"u08/physics"));
        var project=new GameProject{Name="Meridian Arena",DesktopId="u08-arena",OnlineServices=true,IsReleased=true,OriginalReleaseMonth=GameMonth,MonthsOnMarket=1,Genre=GameGenre.FPS,PriceModel=PriceModel.Free,AdIntensity=.5f};
        project.SetBookedUnits(120000);_devMgr.Projects.Add(project);_devMgr.CompletedProjects.Add(project);
        _serverMgr.CurrentTier=ServerTier.Cloud;_res.Money=0;GameMonth++;_serverMgr.MonthlyTick();_res.Money=10000000;
        Distribution.Accounts=Distribution.Entitlements=10000;foreach(var channel in new[]{"store","cloud"})Distribution.Trials[channel]=new(){Joined=0,Started=0,Proven=0,Customers=5000};
        return project;
    }
}
