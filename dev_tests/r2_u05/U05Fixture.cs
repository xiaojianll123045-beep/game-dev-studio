using System;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using Godot;

public partial class GameManager
{
    internal void U05SeedEcosystem(OsProduct os)
    {
        var version=os.LatestVersion;
        var vendor=new AIStudio { Name="Orion",Money=10000000,EmployeeCount=0 };
        _competitor.Studios.Add(vendor);
        var roster=(Dictionary<string,List<TalentApplicant>>)typeof(TalentMarket).GetField("_staff",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(Recruitment);
        roster[vendor.Name]=new(){new(7801,"Kit",TalentMarketDomain.Software,3,65,5000,0,0,default)};
        vendor.SignStaff("market/7801",5000,IndustryDepartment.Research,1);
        string vendorId=RivalTechCompany(vendor.Name);
        var deploy=typeof(TechAvailabilityState).GetMethod("AddLanguageDeployment",BindingFlags.Instance|BindingFlags.NonPublic);
        foreach(string owner in new[]{ProductResearchCompany,vendorId})deploy.Invoke(TechAvailability,new object[]{owner,"C",GameMonth});
        TechAvailability.RecordSystemDeployment(ProductResearchCompany,os.Id);
        if(!LanguageResearch.TryStartTool(new(){LanguageId="C",Component=LanguageToolComponent.PortBackend,TargetSystemId=os.Id},ProductResearchCompany,2020,1,out var backend))throw new Exception("C backend project");
        LanguageResearch.AdvanceMonth(backend.Id,2020,1,new(){TeamSize=20,EffectivePersonMonths=backend.RequiredPersonMonths*10,WeightedMonthlyWage=1000},(_,_)=>true);
        var app=new SoftwareProject{Name="Orion Notes",Genre=3,Progress=100,ProductLine=new(){LanguageId="C",Targets=new(){new("CP/M",0)}}};
        var release=new SoftwareRelease{Plan=app,ProductLine=new(){SupportedSystems=new(){new("CP/M",0)}}};
        _rivalProductResearch.SoftwareLibrary.Add(new(CompetitorAI.IndustryStudioId(vendor),release));
        var model=new IndustryHardwareProduct{Id=701,Name="Helios Station",ShippedUnits=10,Blueprint=new(){Form=IndustryDevice.Desktop}};
        Hardware.Products.Add(model);string hw=RivalHardwareId(model);
        version.Hardware.Add(new(hw,OsHardwareKind.HomeComputer,32,8388608,true));
        version.Drivers.Add(new(hw,ProductResearchCompany,OsDriverSource.HardwareMaker,80));
        var target=new PlatformSdkTarget(PlatformSdkTargetKind.System,os.Id,version.Major);
        if(!TrySetPlatformSdkOffer(PreviewPlatformSdkOffer(ProductResearchCompany,target,new(0,0))))throw new Exception("SDK setup");
        var entitlement=SoftwareSdkQuote(vendorId,new(os.Id,version.Major),vendor);
        if(!entitlement.HasAccess&&!TryBuyPlatformSdk(entitlement,vendor))throw new Exception("vendor SDK "+entitlement.Reason);
    }
    internal string U05SeedLanguageBusiness(string own)
    {
        _teamMgr = new TeamManager();
        _empMgr.Employees.Add(new Employee { Id=412,Salary=1200,Name="Kai" });
        var vendor=_competitor.Studios[0];
        var peer=new AIStudio { Name="Lyra",Money=10000000 }; _competitor.Studios.Add(peer);
        var hire=Recruitment.RegisterStaff(peer.Name,new(0,"Sen",TalentMarketDomain.Software,3,40,1200,0,0,default));
        peer.SignStaff("market/"+hire.Id,1200,IndustryDepartment.Research,1);
        string foreign="U05_EXTERN";
        string seller=CompetitorAI.IndustryStudioId(vendor);
        TechAvailability.PublishLanguage(seller,foreign);
        F11Commerce.Update(new(foreign,FixF11License.Open,true,true,new[]{new FixF11Release(1,0,0),new FixF11Release(2)}));
        var deploy=typeof(TechAvailabilityState).GetMethod("AddLanguageDeployment",BindingFlags.Instance|BindingFlags.NonPublic);
        deploy.Invoke(TechAvailability,new object[]{ProductResearchCompany,foreign,GameMonth});
        foreach(var studio in new[]{peer,vendor}) deploy.Invoke(TechAvailability,new object[]{CompetitorAI.IndustryStudioId(studio),own,GameMonth});
        TechAvailability.RecordSystemDeployment(ProductResearchCompany,"DOS");
        _devMgr.Projects.Add(new GameProject{Name="Aurora",WizardPlan=new(){LanguageId=own,SystemIds=["DOS"],F11LanguageMajor=1}});
        return foreign;
    }
    internal void U05SeedPeerCertificate(string language)
    {
        var peer=CompetitorAI.IndustryStudioId(_competitor.Studios[0]);
        TechAvailability.RecordSystemDeployment(peer,"DOS");
        if(!F11Certify(peer,language))throw new Exception("peer certification");
    }
    internal void U05TestSoftwareStore(Container page,Action<Action> act)
    {
        var release=new SoftwareRelease{Plan=new(){Name="Lumen Cloud",Mode=SoftwareMode.Subscription,ProductLine=new()},ProductLine=new()};
        _software.Library.Add(release);
        page.AddChild(WorkspaceUi.Text(release.Plan.Name));
        U05SoftwareStore(page,release,act);
    }
    internal bool U05TestSoftwareClosed()=>_software.Library.Last().ProductLine.AllowOsStore==false;
}
