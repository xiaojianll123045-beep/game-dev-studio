using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static readonly Lazy<int> SoftwareDateAuditUnit = new(() => {
        using var balance = System.Text.Json.JsonDocument.Parse(FileAccess.GetFileAsString("res://scripts/industry_crisis/balance_config.json"));
        return Math.Max(1, balance.RootElement.GetProperty("y2k").GetProperty("SoftwareEmployeesPerAuditUnit").GetInt32());
    });

    internal static double SoftwareDateAudit(IndustryDateAsset asset, int year, int staff) =>
        DateRules.AuditQuote(asset, year) * Math.Max(1, Math.Ceiling(staff / (double)SoftwareDateAuditUnit.Value));

    internal static long SoftwareDateClaim(IndustryDateAsset asset) => DateRules.Claim(asset);
}

public sealed partial class EmpireState
{
    public int CloudStage {get;set;} public string CloudRegion {get;set;}="NA";
    public double Oversell {get;set;}=1; public double CloudClients {get;set;} public double LastCloudSales {get;set;}
    public double LastCloudCost {get;set;} public double LastSla {get;set;} public double CloudDiscount {get;set;}
    public Dictionary<string,double> CloudRivalMW { get; set; } = new();
    internal double FreeSitePower(EmpireRegion region) => region.Grid - CloudRivalMW.GetValueOrDefault(region.Id) -
        Assets.Count(a => a.Kind == EmpireKind.Cloud && a.Region == region.Id && a.Class == EmpireAssetClass.Datacenter) * 18 * region.Pue;
    public int DisruptionUntil {get;set;}=-1; public double CloudLoad {get;set;} public double CloudMW {get;set;}
    public int SecurityIncident {get;set;}=-1; public int Defect {get;set;}=-1; public double MicrocodePerformance {get;set;}=1;
    public int EmbargoStart {get;set;}=-1; public bool RegionLock {get;set;} public double RegionalPrice {get;set;}=1;
    public Dictionary<string,double> RegionPrices {get;set;}=new();
    public double PriceIn(string id)=>RegionPrices.GetValueOrDefault(id,RegionalPrice);
    public double GrayShare(EmpireFrame f,EmpireRegion r){
        if(RegionLock)return 0;
        double local=PriceIn(r.Id),cheapest=f.Rules.Regions.Min(source=>PriceIn(source.Id));
        return Math.Clamp(r.Gray*(1-cheapest/local),0,.65);
    }
    public Dictionary<string,EmpireRegionMarket> Markets {get;set;}=new();
    public static double RetailCost(double fraction,double retail) => .22*Math.Clamp(fraction,0,1)*Math.Max(0,retail)+1800000*Math.Clamp(fraction,0,1);
    internal static bool CanAuditSoftwareDate(EmpireFrame frame, EmpireSoftware product) =>
        IndustryDateRules.AuditWindow(frame.Year) && SoftwareDateAsset(frame, product) != null;

    private static IndustryDateAsset SoftwareDateAsset(EmpireFrame frame, EmpireSoftware product)
    {
        var definition = frame.Rules.Products.FirstOrDefault(row => row.Id == product.Id);
        if (product.Audited || product.Frozen || product.Launch >= frame.Month ||
            frame.SoftwareDateDigits?.Invoke(product.Id) != 2 || definition is not { Y2k: > 0 }) return null;
        return new(definition.Family == "Industrial" ? "plc" : "billing", product.Id, product.Id, product.Launch, 2);
    }

    internal static double SoftwareDateAuditQuote(EmpireFrame frame, EmpireSoftware product, int staff) =>
        SoftwareDateAsset(frame, product) is {} asset ? GameManager.SoftwareDateAudit(asset, frame.Year, staff) : 0;

    public static double Y2kExposure(EmpireFrame frame, EmpireSoftware product) =>
        frame.Year <= 1999 && SoftwareDateAsset(frame, product) is {} asset
            ? GameManager.SoftwareDateClaim(asset) : 0;
    public bool ActiveHook(EmpireFrame f,string hook) => SoftwareHookGrade(f.Rules, hook) > 0;
    public bool PrototypeReady(EmpireFrame f, EmpirePrototype prototype) =>
        prototype.IsAvailable(f.IsTechnologyAvailable) && PrototypeInputsReady(f, prototype);

    private bool PrototypeInputsReady(EmpireFrame f, EmpirePrototype a) => Has(EmpireKind.Software) && a.Family switch {
        "Industrial" => f.Architecture>=2 && f.Compiler,
        "Internet" => f.Broadband,
        "Infrastructure" when a.Hook=="inference" => f.Tensor && CloudStage>=2,
        "Infrastructure" when a.Hook=="container" => ActiveHook(f,"isolation") && f.Isolation,
        _ => true };

    internal static readonly string[] SharedSoftwareResearch =
        ["testing_v1", "network.fixed_broadband", "commerce.digital_payments", "media.Digital", "tools.game_mod_kit"];

    internal static bool IsSoftwareResearchTechnology(EmpireScenario rules, string id) =>
        SharedSoftwareResearch.Contains(id) || rules.Products.Any(product => product.RequiredTech == id);

    internal IEnumerable<string> SoftwareResearchCandidates(EmpireFrame frame)
    {
        if (Find(EmpireKind.Software) is not {} division) yield break;
        foreach (string id in SharedSoftwareResearch.Concat(frame.Rules.Products.Where(product =>
                     PrototypeInputsReady(frame, product)).Select(product => product.RequiredTech)).Distinct(StringComparer.Ordinal))
            if (division.Route?.TechnologyId != id && frame.CanResearchTechnology?.Invoke(id) == true) yield return id;
    }

    internal static double SoftwareLaunchCost(EmpirePrototype prototype) => prototype.Price * 120;

    public bool Launch(EmpireFrame f,string id,string region) => Launch(f, id, region, Find(EmpireKind.Software), null);

    internal bool Launch(EmpireFrame f, string id, string region, EmpireDivision division, EmpireDivisionDirection direction)
    {
        var a=f.Rules.Products.FirstOrDefault(a=>a.Id==id);
        if(a==null || Products.Any(p=>p.Id==id) || !f.Rules.Regions.Any(r=>r.Id==region) || !PrototypeReady(f,a) ||
            division == null || Available(f, division)<3 || direction?.SoftwareModel is {} model && !ModelReady(f, model) ||
            !f.Pay(SoftwareLaunchCost(a),"software")) return false;
        PendingOpex+=SoftwareLaunchCost(a);
        var grade = f.SoftwareTechnologyGrade?.Invoke(a.RequiredTech);
        Products.Add(new() { Id = id, Region = region, Launch = f.Month,
            ProductName = direction?.Name(f.Year, division.Success, ""), Model = direction?.SoftwareModel ?? EmpireModel.License,
            PriceFactor = direction?.PriceFactor ?? 1, LastPrice = direction?.PriceFactor ?? 1,
            TechRestorationGrade = grade is > 0 ? grade : null, AwaitingTechnologyShipment = grade is > 0 });
        Note(f.Month,EmpireSeverity.Chronicle,"launch",id); return true;
    }
    public bool ModelReady(EmpireFrame f,EmpireModel model) => model switch {
        EmpireModel.License=>true, EmpireModel.Oem=>Has(EmpireKind.OS)&&f.OemReady,
        EmpireModel.Freemium=>f.Broadband&&f.Payments, EmpireModel.OpenCore=>f.Broadband,
        EmpireModel.Index=>f.Broadband&&CloudStage>0, EmpireModel.SaaS=>f.Broadband&&f.Payments,
        EmpireModel.WebApps=>ActiveHook(f,"web")&&f.Compiler, EmpireModel.Creators=>ActiveHook(f,"network")&&ActiveHook(f,"audience"),
        EmpireModel.MaaS=>ActiveHook(f,"inference")&&f.Tensor, _=>false };
    public double TransitionQuote(EmpireFrame f,EmpireSoftware p,EmpireModel next)
    {
        double ratio=f.TotalRevenue<=0?0:Math.Clamp(f.PhysicalRevenue/f.TotalRevenue,0,1);
        return RetailCost(ratio,f.PhysicalRevenue)*(next==EmpireModel.License?0:.5)+(next switch{
            EmpireModel.Index or EmpireModel.MaaS=>150000,EmpireModel.Oem=>50000,EmpireModel.WebApps=>32000,_=>5000});
    }
    public bool Transition(EmpireFrame f,EmpireSoftware p,EmpireModel next)
    {
        if(!Products.Contains(p)||p.Model==next||!ModelReady(f,next)||f.Month<p.CliffUntil) return false;
        double quote=TransitionQuote(f,p,next); if(!f.Pay(quote,"publishing")) return false;
        PendingOpex+=quote; p.Model=next;
        if(next is EmpireModel.SaaS or EmpireModel.OpenCore or EmpireModel.MaaS){p.CliffUntil=f.Month+15; p.CliffCut=.41*(f.Listed?1:.5); StandingDelta-=f.Listed?2:1;}
        Note(f.Month,EmpireSeverity.Brief,"transition",p.Id,quote); return true;
    }
    public bool EndSupport(EmpireFrame f,EmpireSoftware p,bool notice)
    {
        if(!Products.Contains(p)) return false;
        if(notice){ if(p.Notice>=0 || !f.Pay(12000,"software")) return false; p.Notice=f.Month; p.Migration=true; PendingOpex+=12000; }
        else { double penalty=p.Notice>=0 && f.Month-p.Notice>=12 && p.Migration?.35:1;
            StandingDelta-=5*penalty; LockIn=Math.Max(0,LockIn-.09*penalty); Products.Remove(p); }
        Note(f.Month,EmpireSeverity.Chronicle,notice?"eol_notice":"eol",p.Id); return true;
    }
    public bool CanExpandCloud(EmpireFrame f,string region,int stage)
    {
        if(!Has(EmpireKind.Cloud) || stage<1 || stage>3 || stage<CloudStage || stage>CloudStage+1 || !f.Broadband || f.IdleServers<=0 && !f.ShippedServer) return false;
        var site=f.Rules.Regions.FirstOrDefault(r=>r.Id==region);
        if(site==null || 18*site.Pue>FreeSitePower(site)) return false;
        if(stage>=2 && (!f.Isolation || !f.VirtualHardware || !ActiveHook(f,"isolation"))) return false;
        return stage<3 || ActiveHook(f,"container") && Assets.Any(a=>a.Kind==EmpireKind.Cloud && a.Class==EmpireAssetClass.Datacenter && a.Region!=region);
    }
    public bool ExpandCloud(EmpireFrame f,string region,int stage)
    {
        if(!CanExpandCloud(f,region,stage)) return false;
        double cost=stage switch{1=>80000,2=>180000,_=>420000}; if(!f.Pay(cost,"division_capex")) return false;
        Assets.Add(new(EmpireKind.Cloud,EmpireAssetClass.Datacenter,cost*.70,f.Month,region));
        Assets.Add(new(EmpireKind.Cloud,EmpireAssetClass.Gpu,cost*.30,f.Month,region));
        PendingCapex+=cost; CloudStage=stage; CloudRegion=region;
        Note(f.Month,EmpireSeverity.Chronicle,"capacity",region,stage); return true;
    }
    public bool BuyPlant(EmpireFrame f,EmpireDivision d,EmpireAssetClass cls,string region)
    {
        if(!Divisions.Contains(d) || d.Kind!=EmpireKind.Fab || cls is not (EmpireAssetClass.Shell or EmpireAssetClass.Equipment or EmpireAssetClass.Packaging)) return false;
        var r=f.Rules.Regions.FirstOrDefault(x=>x.Id==region);
        bool tool = cls is EmpireAssetClass.Equipment or EmpireAssetClass.Packaging;
        if(r==null || tool && (f.TradeRisk(r.Id)>=.60 || f.ProcureEquipment==null)) return false;
        double cost=cls switch{EmpireAssetClass.Shell=>800000,EmpireAssetClass.Equipment=>500000,_=>180000};
        if(tool) {
            var result=f.ProcureEquipment(cls,region,cost);
            if(result!=EmpireEquipmentResult.Installed) return result==EmpireEquipmentResult.Submitted;
        } else if(!f.Pay(cost,"division_capex")) return false;
        Assets.Add(new(d.Kind,cls,cost,f.Month,region,d.Id)); PendingCapex+=cost;
        d.Labs=Math.Min(1,d.Labs+.10); return true;
    }
    public bool ResolveDefect(EmpireFrame f,bool recall)
    {
        return f.ResolveHardwareIncident?.Invoke(recall) ?? false;
    }
    public static double Tariff(int year,EmpireRegion r)=>Math.Clamp(r.Risk,0,1);
    public static double Tam(EmpireRegion r,double year){
        if (r.OpeningMarketUnits is double opening) return opening;
        if (r.DecadeMarkets is { Length: 8 } market) {
            // Scenario mods can replace the original 1980, 2000 and 2030 totals. Rescale the
            // intermediate samples between the same endpoints, including a flat historical series.
            double Sample(int i) {
                if (i <= 2) return market[i] / market[2] * r.Tam[0];
                int lo = i <= 4 ? 2 : 4, hi = i <= 4 ? 4 : 7, anchor = i <= 4 ? 0 : 1;
                double fraction = market[hi] == market[lo] ? (double)(i - lo) / (hi - lo) :
                    (market[i] - market[lo]) / (market[hi] - market[lo]);
                return r.Tam[anchor] + (r.Tam[anchor + 1] - r.Tam[anchor]) * fraction;
            }
            double decade = Math.Clamp((year - 1960) / 10, 0, 7);
            int left = (int)decade;
            return 1e6 * (Sample(left) + (Sample(Math.Min(left + 1, 7)) - Sample(left)) * (decade - left));
        }
        int start=year<2000?1980:2000, index=start==1980?0:1;
        double t=Math.Clamp((year-start)/(index==0?20d:30),0,1); t=t*t*(3-2*t);
        return 1e6*(r.Tam[index]+(r.Tam[index+1]-r.Tam[index])*t); }
    private List<(EmpireSoftware Product, EmpirePrototype Definition, EmpireRegion Region)> MaintainSoftwareMonth(EmpireFrame f,
        EmpireDivision unit, ref double opex)
    {
        var active = new List<(EmpireSoftware, EmpirePrototype, EmpireRegion)>();
        int maintained = unit?.Staff ?? 0;
        foreach (var product in Products.OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            var definition = f.Rules.Products.FirstOrDefault(p => p.Id == product.Id);
            var region = f.Rules.Regions.FirstOrDefault(r => r.Id == product.Region);
            product.LastSales = product.LastCosts = product.Churned = product.FreshContracts = 0;
            product.Frozen = definition == null || region == null || maintained < product.Locked;
            if (product.Frozen) { product.Users *= .96; continue; }
            double upkeep = 150 + product.Users * (definition.Family == "Internet" ? .85 : .25) +
                (product.Model is EmpireModel.Index or EmpireModel.Creators or EmpireModel.MaaS ? 1200 : 0);
            if (!f.Pay(upkeep, "software")) { product.Frozen = true; product.Users *= .94; continue; }
            maintained -= product.Locked;
            opex += upkeep;
            product.LastCosts = upkeep;
            active.Add((product, definition, region));
        }
        return active;
    }

    internal void SoftwareMonth(EmpireFrame f, ref double sales, ref double opex)
    {
        var unit = Find(EmpireKind.Software);
        var active = MaintainSoftwareMonth(f, unit, ref opex);
        // Settle the outage from this month's opening cloud load before applying any customer churn.
        bool cloudOutage = CloudMonth(f, ref sales, ref opex);
        foreach (var (p, a, r) in active)
        {
            bool affected = cloudOutage && p.Region == CloudRegion &&
                p.Model is EmpireModel.Index or EmpireModel.SaaS or EmpireModel.WebApps or EmpireModel.Creators or EmpireModel.MaaS;
            double reach=(1+.07*(p.Architectures-1)+.045*(p.Apis-1)+.06*(p.Compliance-1))*SoftwareEffect(0, 1, p.ImplementationGrade);
            double churn=.001+(p.PriceFactor>p.LastPrice*1.2?.12:0)+(affected?.08:0)+Math.Max(0,p.CodeDebt-.45)*.05;
            double demand=reach*(a.Family=="Enterprise"?f.EnterpriseReach:1)*Tam(r,f.Year+(f.Month%12)/12d)*.000003*f.RegionalDemand(r.Id)*r.Power;
            double offer=1/(1+Math.Exp(Math.Clamp(1.4*(p.PriceFactor-1)-LockIn+.4*p.CodeDebt,-30,30)));
            double newClients=Math.Min(Math.Max(0,Tam(r,f.Year)*.03-p.Users),demand*offer*(p.Model is EmpireModel.Freemium or EmpireModel.OpenCore?2.8:1));
            if(a.Family is "Enterprise" or "Industrial"){
                // Contracts renew in twelve staggered cohorts. SLA and major price shocks can break contracts mid-term.
                double technologyGap=Math.Max(0,p.CodeDebt-.45);
                // Renewal churn uses the calibrated rule in IndustryKernelRules instead of
                // magic constants, so B2B retention has one documented source of truth.
                double priceHike=Math.Max(0,p.PriceFactor/p.LastPrice-1);
                double slaLoss=affected?1:0;
                double calibrated=GameManager.KernelRules.RetainedAccounts(p.Users,priceHike,slaLoss,technologyGap);
                double lost=Math.Min(p.Users,Math.Max(0,p.Users-calibrated));
                double rivalLoss=p.RivalCustomers*.012/12;
                double contestable=demand+lost+rivalLoss;
                double competition=a.Family=="Enterprise" ? f.EnterpriseBidCompetition : 0;
                double win=1/(1+Math.Exp(Math.Clamp(1.8*(p.PriceFactor-1)+technologyGap-LockIn-.3*unit.Knowledge+competition,-24,24)));
                newClients=Math.Min(Math.Max(0,Tam(r,f.Year)*.03-(p.Users-lost)),contestable*win);
                p.RivalCustomers=Math.Min(Tam(r,f.Year)*.03,Math.Max(0,p.RivalCustomers-rivalLoss+contestable-newClients));
                p.Churned=lost;p.FreshContracts=newClients;p.Users+=newClients-lost;
            } else {p.Churned=p.Users*churn; p.FreshContracts=newClients;p.Users=Math.Max(0,p.Users*(1-churn)+newClients);}
            if(p.PriceFactor>p.LastPrice*1.2 && a.Family is "Industrial" or "Enterprise") f.UnilateralTerms?.Invoke(a.Hook);
            p.LastPrice=p.PriceFactor;
            double bill=p.Model switch{EmpireModel.License=>newClients*a.Price+p.Users*a.Price*.007, EmpireModel.Freemium=>p.Users*.05*a.Price/8,
                EmpireModel.OpenCore=>p.Users*a.Price*.035, EmpireModel.MaaS=>Math.Min(p.Users,CloudClients+80)*a.Price*.18,
                EmpireModel.Creators or EmpireModel.Index=>p.Users*a.Price*.09,_=>p.Users*a.Price/12};
            if(p.Model==EmpireModel.License) bill*=1-r.Piracy;
            bill*=PriceIn(r.Id)*(1-GrayShare(f,r));
            if(f.Month<p.CliffUntil) bill*=1-p.CliffCut;
            if(a.Hook=="tapeout" && EmbargoStart>=0) bill*=f.Month<EmbargoStart+36?.70:.82;
            p.LastSales=bill*p.PriceFactor; sales+=p.LastSales;
            if (p.LastSales > 0 && p.AwaitingTechnologyShipment && f.ShipSoftwareTechnology != null)
            {
                f.ShipSoftwareTechnology(p, a.RequiredTech);
                p.AwaitingTechnologyShipment = false;
            }
            if(a.Hook is "format" or "workflow" or "transactions" && Has(EmpireKind.OS))LockIn=Math.Min(1,LockIn+.001*p.ImplementationGrade);
            if (f.Year == 1999 && f.Month % 12 == 0 && SoftwareDateAsset(f, p) != null)
                Note(f.Month, EmpireSeverity.Urgent, "y2k", p.Id);
            if (f.Month > 0 && f.Year == 2000 && f.Month % 12 == 0 && SoftwareDateAsset(f, p) is {} asset)
            {
                double liability = GameManager.SoftwareDateClaim(asset);
                Arrears += liability;
                opex += liability;
            }
        }
    }
    private bool CloudMonth(EmpireFrame f,ref double sales,ref double costs)
    {
        HostingOrders.RemoveAll(o => o.Until<=f.Month);
        foreach(var order in HostingOrders) order.LastPaid=0;
        LastCloudSales=LastCloudCost=LastSla=CloudMW=CloudLoad=0; if(CloudStage==0)return false;
        double machines=Math.Min(100,Math.Max(0,f.IdleServers-Products.Where(p=>!p.Frozen).Sum(p=>p.Users)*.0002));
        foreach(var r in f.Rules.Regions){int sites=Assets.Count(a=>a.Kind==EmpireKind.Cloud && a.Class==EmpireAssetClass.Datacenter && a.Region==r.Id);
            double mw=Math.Min(r.Grid,sites*18*r.Pue); CloudMW+=mw; machines+=mw/r.Pue*4;}
        double slots=machines*(CloudStage==1?1:CloudStage==2?32:48); double limit=slots*(CloudStage==1?1:Oversell);
        double demand=(CloudClients*.997+limit*.08*f.RegionalDemand(CloudRegion))*(1+.25*CloudDiscount);
        CloudClients=Math.Min(limit,demand); CloudLoad=CloudClients/Math.Max(1,slots);
        LastCloudCost=(CloudMW*80+CloudClients*(CloudStage==1?18:1.1))*(f.EfficientServer?.68:1);
        bool failed=!f.Pay(LastCloudCost,"server"); costs+=LastCloudCost; if(failed)Arrears+=LastCloudCost;
        bool outage = CloudClients > 0 && (failed || CloudLoad > 1.18 &&
            Draw(f.Seed, f.Month, 29) < Math.Min(1, CloudLoad - 1) || DisruptionUntil == f.Month);
        if(outage){
            LastSla=CloudClients*20; Arrears+=LastSla; costs+=LastSla; CloudClients*=.70; StandingDelta-=3;
            DisruptionUntil = Math.Max(DisruptionUntil, f.Month);
            Note(f.Month,EmpireSeverity.Brief,"outage",CloudRegion,LastSla);}
        LastCloudSales=failed?0:CloudClients*(CloudStage==1?34:CloudStage==2?8:12)*(1-CloudDiscount);
        if(f.RentToRivals!=null && (LastCloudSales>0 || HostingOrders.Count>0)){double b2b=LastCloudSales*.25;LastCloudSales+=f.RentToRivals(b2b)-b2b;}
        sales+=LastCloudSales;
        return outage;
    }
}
