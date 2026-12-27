using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed partial class CampusEstate
{
    [JsonInclude,JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] internal CampusLandRegister Construction {get;set;}
    internal IEnumerable<CampusTitle> Sites(string region=null) => Construction?.Held(region)??Enumerable.Empty<CampusTitle>();
    partial void ReserveLegacySlot(string region,CampusRules rules,ref int slot,IReadOnlySet<int?> used) {
        if(Construction==null)return;
        var lots=Construction.Held(region).Select(s=>s.Boundary).ToArray();
        while(true){var ring=CampusBoundary.Box(slot*(rules.FloorWidth+4d),0,rules.FloorWidth,rules.FloorDepth);
            if(!used.Contains(slot)&&!lots.Any(lot=>CampusBoundary.Overlap(lot,ring)))return;slot=checked(slot+1);}
    }
    internal bool HasOperatingConstruction(int site,int building) => Construction?.HasOperatingCapacity(site,building)==true;
    partial void IncludeBuiltAssets(CampusRules r,int month,string region,int kind,ref double value) {
        foreach(var site in Sites(region)) value+=kind switch {0=>site.Book(month),1=>site.Depreciation(month),_=>site.Land*(1-site.SoldLandShare)+site.HeldAssets().Where(a=>a.Life==r.ShellLife).Sum(a=>a.Book(month))};
    }
    partial void IncludeFloorFacilities(CampusFloor floor,CampusRules r,CampusFacilityAccess access,ref CapacityTotals totals) {
        if(floor.TitleId==0)return;
        var site=Sites(floor.Region).FirstOrDefault(s=>s.Id==floor.TitleId);if(site?.Available!=true)return;
        AddOperatingRooms(site,floor.PlanLevel,r,access,ref totals);
    }
    internal static CampusSpatial ConstructionSiteStats(CampusTitle site,CampusRules rules,CampusFacilityAccess access,int people) {
        var sums=new CapacityTotals();if(site.Available)AddOperatingRooms(site,null,rules,access,ref sums);return SpatialTotals(rules,sums,people,0,people);
    }
    private static void AddOperatingRooms(CampusTitle site,int? level,CampusRules r,CampusFacilityAccess access,ref CapacityTotals totals) {
        foreach(var room in site.Facts.Rooms.Where(rm=>level==null || rm.Level==level)) {
            if(site.PrivateRoom(room))continue;
            totals.BuildingUpkeep+=room.Monthly;
            if(!site.Usable(room)||!access.Allows(room.Kind))continue;
            switch(room.Use) {
                case "Office": totals.Seats+=room.Capacity;break;
                case "Lab": totals.LabUnits+=room.Capacity;totals.Lab+=r.LabWeight*(1-Math.Exp(-room.Capacity/r.LabScale))*(1+NetworkRating(site)*.1);break;
                case "Collaboration":totals.Collaboration+=(int)Math.Min(room.Area,room.Capacity*r.CollabAreaPerHead);break;
                case "Amenity":totals.Amenities+=room.Capacity;totals.AmenityRooms++;break;
            }
            totals.Comfort+=room.Capacity*room.Effect;
        }
    }
    internal static double NetworkRating(CampusTitle site)=> Math.Min(1,site.Facts.Rooms.Where(r=>r.Kind=="network_room" && site.Usable(r)).Sum(r=>r.Network)/4);

}

public partial class GameManager
{
    private static readonly Lazy<CampusBuildRules> ConstructionConfig=new(()=>CampusBuildRules.Load(FileAccess.GetFileAsString("res://scripts/campus_construction_rules.json")));
    internal static CampusBuildRules BuildRules=>ConstructionConfig.Value;
    // §7 may replace the regional quote with its last published land and lease observations.
    partial void ReadConstructionMarket(string region,ref double landPerM2,ref double monthlyRentPerM2);
    private (double Land,double Rent) ConstructionMarket(string region) {
        double index=CampusLandIndex(region), land=CR.LandPerArea*index,rent=CR.LeasePerArea*index;
        ReadConstructionMarket(region,ref land,ref rent);return (land,rent);
    }
    internal double LandQuote(string region,string location,CampusPoint[] ring) => CampusBoundary.Area(ring)*ConstructionMarket(region).Land*BuildRules.Sites[location];
    internal CampusTitle BuyConstructionSite(string region,string location,string division,CampusPoint[] points,CampusTier tier) {
        var ring=CampusBoundary.Ring(points);
        var former=FindConstructionResale(region,ring);
        var title = PrepareConstructionSite(region, location, division, ring, tier, out var book, former);
        int next = checked(book.NextId + 1);
        if(former!=null) {
            if(former.SoldLevels.Count>0)throw new CampusPlanError("lien");
            if(Estate.NextId+(long)former.Facts.Floors.Length>=int.MaxValue)throw new CampusPlanError("floor");
            title.Layout=former.Layout.Copy();title.Facts=former.Facts;
            foreach(var group in former.Assets.GroupBy(a=>a.Key[..a.Key.LastIndexOf('@')])) {
                var sample=group.First().Value;
                double cost=group.Sum(a=>a.Value.Book(GameMonth));
                title.Assets.Add(Batch(group.Key)+GameMonth,new(sample.Spec,group.Sum(a=>a.Value.Quantity),cost,GameMonth,sample.Life){Commissioned=GameMonth});
            }
        }
        if (!PayCampus(title.Land+title.Assets.Values.Sum(a=>a.Book(GameMonth)))) throw new CampusPlanError("cash");
        if(former!=null)former.Retired=true;
        RegisterConstructionSite(book, title, next);
        if(former!=null)SyncConstructionFloors(title);
        Estate.GeometryChanged(); CampusChanged(); return title;
    }
    private CampusTitle FindConstructionResale(string region,CampusPoint[] ring) => Estate.Construction?.Titles
        .LastOrDefault(s=>s.Region==region && s.Sold && !s.Retired && s.Facts.HostLease==null && s.Boundary.SequenceEqual(ring));
    private double ConstructionPurchaseQuote(string region, string location, CampusPoint[] boundary) {
        var ring = CampusBoundary.Ring(boundary);
        RequireConstructionLandAccess(region, ring);
        CheckConstructionLandArea(ring);
        string zone = CampusParcelLocation(region, ring, location);
        var former = FindConstructionResale(region, ring);
        CheckConstructionSiteAvailability(region, ring, resale: former);
        return LandQuote(region, zone, ring) + (former?.HeldAssets().Sum(a => a.Book(GameMonth)) ?? 0);
    }
    private CampusTitle PrepareConstructionSite(string region, string location, string division, CampusPoint[] points,
        CampusTier tier, out CampusLandRegister book, CampusTitle resale = null) {
        if(!EmpireRules.Value.Regions.Any(r=>r.Id==region)||!BuildRules.Sites.ContainsKey(location)||!ConstructionOwner(division,region))throw new CampusPlanError("owner");
        var ring=CampusBoundary.Ring(points);RequireConstructionLandAccess(region,ring);CheckConstructionLandArea(ring);location=CampusParcelLocation(region,ring,location);book=Estate.Construction??new();
        CheckConstructionSiteAvailability(region, ring, resale: resale);
        double price = LandQuote(region, location, ring);
        if (!double.IsFinite(price) || price <= 0) throw new CampusPlanError("price");
        return new CampusTitle { Id=book.NextId, Region=region, Location=location, Division=division, Boundary=ring,
            Land=price, LastClose=GameMonth, Start=GameMonth, Tier=(int)tier };
    }
    private void RegisterConstructionSite(CampusLandRegister book, CampusTitle title, int next) {
        book.NextId = next; book.Titles.Add(title); Estate.Construction = book;
        RecordConstructionLand(title);
    }
    private void CheckConstructionSiteAvailability(string region, CampusPoint[] boundary, CampusTitle first = null,
        CampusTitle second = null, CampusTitle resale = null) {
        // Vacant sales leave only a historical title. Existing third-party buildings still require a purchase.
        bool occupied = Estate.Construction?.Titles.Any(s => s.Region == region && s != first && s != second && s != resale &&
            (!s.Sold || !s.Retired && s.Facts.HostLease == null && s.Facts.Floors.Length > 0) &&
            CampusBoundary.Overlap(s.Boundary, boundary)) == true;
        bool acquired = Acquisition.Subsidiaries.Any(company => company.Estate?.Sites(region).Any(site =>
            !site.StarterGarage && !site.Sold && CampusBoundary.Overlap(site.Boundary, boundary)) == true);
        if (occupied || acquired || LegacyConstructionLots(region).Any(plot => CampusBoundary.Overlap(plot, boundary)))
            throw new CampusPlanError("overlap");
    }
    private IEnumerable<CampusPoint[]> LegacyConstructionLots(string region) {
        foreach(var g in Estate.Floors.Where(f=>f.TitleId==0 && f.Region==region).GroupBy(f=>f.Building).OrderBy(g=>g.Key).Select((g,i)=>(Slot:g.First().Parcel??i,Group:g)))
            yield return CampusBoundary.Box(g.Slot*(CR.FloorWidth+4d),0,CR.FloorWidth,CR.FloorDepth);
    }
    private bool ConstructionOwner(string owner,string region)=>owner=="Studio" || Empire.Divisions.Any(d=>CampusOwner(d)==owner && d.Hubs.Contains(region));
    private static bool SameFacts(CampusBuildFacts a,CampusBuildFacts b)=>JsonSerializer.Serialize(a)==JsonSerializer.Serialize(b);
    private static string Batch(string key)=>key+"@";
    private static int Life(CampusRules rules,string type)=>type=="shell"?rules.ShellLife:type=="equipment"?rules.EquipmentLife:rules.FitoutLife;
    internal double SubmitConstruction(CampusTitle site,CampusBuildPlan expected,CampusBuildPlan draft,bool preview=false) =>
        SubmitConstructionCore(site, expected, draft, preview, null, null);
    private double SubmitConstructionCore(CampusTitle site,CampusBuildPlan expected,CampusBuildPlan draft,bool preview,
        CampusLandRegister purchase,int? duration) => SubmitConstructionCore(site,expected,draft,preview,purchase,duration,out _,out _);
    private string ConstructionQuoteLabel(CampusTitle site,CampusBuildPlan expected,CampusBuildPlan plan) {
        double cost=SubmitConstructionCore(site,expected,plan,true,null,null,out double salvage,out int months);
        string label = Loc.TrF("campus_build.quote",cost)+" · "+Loc.Tr("cashbook.other_income")+" "+Loc.TrF("campus_build.quote",salvage)+" · "+
            Loc.TrF("fin.month_suffix",months);
        if (months > 0 && !site.StarterGarage) label += "\n" + ConstructionStaffingPreview(site, expected, plan);
        var present = CampusLiftAttendance();
        double worst = plan.Levels.Select(l => l.Building).Distinct()
            .SelectMany(b => EstimateBuildingLiftWaits(site, plan, b, present).Values)
            .Select(w => w.Seconds).DefaultIfEmpty().Max();
        if (double.IsPositiveInfinity(worst)) label += "\n" + CampusLiftWaitText(CampusPackageERules.Current.Traffic, worst);
        return label;
    }
    private double SubmitConstructionCore(CampusTitle site, CampusBuildPlan expected, CampusBuildPlan draft,
        bool preview, CampusLandRegister purchase, int? duration,out double salvage,out int months,bool managed=false) {
        if((purchase == null && !Estate.Sites().Contains(site))||site.Let||site.Rentals.Any(r=>r.Level==0)||!ReferenceEquals(site.Layout,expected)||site.Division==CampusEstate.Vacant)throw new CampusPlanError("changed");
        if (purchase != null && draft.Levels.Count == 0) throw new CampusPlanError("floor");
        int next = purchase == null ? 0 : checked(purchase.NextId + 1);
        // Deep ownership prevents callers retaining a mutable blueprint from changing a purchased building.
        var candidate=JsonSerializer.Deserialize<CampusBuildPlan>(JsonSerializer.Serialize(draft));
        if(site.StarterGarage) CheckStarterGaragePlan(site,candidate);
        var facts=CampusConstructionProjection.Compile(candidate,site.Boundary,BuildRules,CR,WorldTechnology.IsAvailable,out var missingEntrance,site.Layout);
        if (purchase == null && StudioConstructionBlocked(site, candidate))
            throw new CampusPlanError("changed", Loc.Tr("indoor_studio.build_forbidden"));
        candidate.LastLevel=Math.Max(expected.LastLevel,candidate.Levels.Select(f=>f.Id).DefaultIfEmpty().Max());
        candidate.LastSpace=Math.Max(expected.LastSpace,candidate.Spaces.Select(f=>f.Id).DefaultIfEmpty().Max());
        candidate.LastOpening=Math.Max(expected.LastOpening,candidate.Openings.Select(f=>f.Id).DefaultIfEmpty().Max());
        CheckConstructionPlanning(candidate,facts,site.Boundary,site.Location,site.Layout);
        CheckLeaseEdits(site,candidate,facts);
        if(site.Work>0)throw new CampusPlanError("work");
        var (buildings,rooms) = CampusConstructionJob.Scope(site.Layout,candidate);
        if(missingEntrance is {} room && (buildings.Count>0 || rooms.Count>0)) {
            string destination=Loc.TrF("campus_build.error.egress_target",BuildStorey(room.Storey),room.Room);
            throw new CampusPlanError("ingress",Loc.Tr("workplace.route.campus_entrance")+" ↛ "+destination);
        }
        var old=site.Facts.Parts.ToDictionary(p=>p.Key,StringComparer.Ordinal);var assets=new SortedDictionary<string,CampusAsset>(site.Assets,StringComparer.Ordinal);
        double cost=purchase == null ? 0 : site.Land,index=CampusLandIndex(site.Region);
        double removedBook = 0, fireCost = 0, fireRemovedBook = 0;
        var fireParts = managed ? candidate.Terminals.Except(expected.Terminals)
            .Select(t => $"t/{t.Space}/{t.Kind}/{t.Tier}")
            .Concat(candidate.Openings.Except(expected.Openings).Where(e => e.Kind == "fire_door").Select(e => $"e/{e.Id}"))
            .ToHashSet(StringComparer.Ordinal) : null;
        foreach(var part in facts.Parts) {
            old.Remove(part.Key,out var prior);double kept=prior?.Spec==part.Spec?Math.Min(prior.Quantity,part.Quantity):0;
            bool fire = fireParts?.Contains(part.Key) == true;
            if(prior!=null && kept<prior.Quantity)Retain(part.Key,prior.Quantity==0?0:kept/prior.Quantity,fire);
            double units=part.Quantity-kept;if(units<=0 || part.BasePrice==0)continue;
            double amount=units*part.BasePrice*index;cost+=amount;if(fire)fireCost+=amount;string key=Batch(part.Key)+GameMonth;
            assets.TryGetValue(key,out var entry);assets[key]=new(part.Spec,units+(entry?.Quantity??0),amount+(entry?.Cost??0),GameMonth,Life(CR,part.Life));
        }
        foreach(var key in old.Keys)Retain(key,0);
        void Retain(string key,double fraction,bool fire=false) {
            foreach(var k in assets.Keys.Where(k=>k.StartsWith(Batch(key),StringComparison.Ordinal)).ToArray()) {
                var batch=assets[k];
                double retired = batch.Book(GameMonth)*(1-fraction);
                removedBook += retired;
                if (fire) fireRemovedBook += retired;
                if(fraction<=0)assets.Remove(k);else assets[k]=batch with{Quantity=batch.Quantity*fraction,Cost=batch.Cost*fraction};
            }
        }
        // The insurance flood path gives a prepaid one-month closure for an involuntary write-off.
        bool floodWriteOff=duration==1 && purchase==null && cost==0 && removedBook>0 && buildings.Count==0;
        if(!floodWriteOff) {
            cost += removedBook * (ConstructionPolicy.DemolitionFeeRate ?? 0);
            fireCost += fireRemovedBook * (ConstructionPolicy.DemolitionFeeRate ?? 0);
        }
        salvage = floodWriteOff?0:removedBook * (ConstructionPolicy.SalvageRate ?? 0);
        if(!double.IsFinite(cost)||cost<0)throw new CampusPlanError("price");
        if((long)Estate.NextId+facts.Floors.Count(l=>!site.Facts.Floors.Any(f=>f.Id==l.Id))>=int.MaxValue)throw new CampusPlanError("floor");
        bool newHeritage=facts.Rooms.Any(r=>r.Kind=="heritage")&&!site.Facts.Rooms.Any(r=>r.Kind=="heritage");
        if(facts.Rooms.Count(r=>r.Kind=="heritage")>1||newHeritage&&(Estate.HeritageFloor!=0||Estate.Sites().Any(s=>s.Facts.Rooms.Any(r=>r.Kind=="heritage"))))throw new CampusPlanError("heritage");
        if(newHeritage && facts.Rooms.Where(r=>r.Kind=="heritage").Any(r=>!Estate.HasOperatingConstruction(site.Id,facts.Floors.First(f=>f.Id==r.Level).Building)))throw new CampusPlanError("heritage");
        // Refinish a small occupied garage in one fit-out cycle, without closing the legacy office.
        var stages=site.StarterGarage ? (SameDraft(expected,candidate)?new int[3]:[0,0,1]) :
            floodWriteOff?[0,0,1]:CampusConstructionJob.Schedule(site.Facts,facts,buildings,rooms,BuildRules.StageMonths,ConstructionPolicy,duration);
        months=stages.Sum();
        if(preview)return cost;
        double upfront = months==0 ? cost : purchase==null ? 0 : site.Land;
        double? managedFireShare = managed && cost > 0 ? Math.Clamp(fireCost / cost, 0, 1) : null;
        if (upfront > 0) {
            int revision = _res.CashbookRevision;
            if (!PayCampus(upfront)) throw new CampusPlanError("cash");
            if (managedFireShare is double share && _res.CashbookRevision != revision)
                RecordManagedConstructionPayment(site.Id, share, -(double)_res.Cashbook[^1].Amount);
        }
        if(months>0 && !floodWriteOff) {
            site.Job=new() { PreviousLayout=site.Layout,PreviousFacts=site.Facts,PreviousAssets=site.Assets,
                Buildings=buildings,Rooms=rooms,Stages=stages,ContractCost=cost-upfront,RemainingCost=cost-upfront,Salvage=salvage,ManagedFireShare=managedFireShare };
            if(!site.StarterGarage) MoveConstructionWorkers(site,facts,site.Job);
        } else if(salvage>0)ReceiveDivisionCash(salvage,"division_sale");
        site.Layout=candidate;site.Facts=facts;site.Assets=assets;
        site.Notices.RemoveAll(n=>!facts.Rooms.Any(r=>r.Id==n.Space));site.Start=GameMonth;
        site.Work=months;
        if (purchase != null) RegisterConstructionSite(purchase, site, next);
        if (site.Work==0 && !site.StarterGarage) InspectConstruction(site);
        SyncConstructionFloors(site);
        Estate.GeometryChanged();CampusChanged();return cost;
    }
    private void RequireCampusExpansion()
    {
        if (InStarterGarage) throw new CampusPlanError("starter_garage");
    }
    private void RequireTitle(CampusTitle s){if(s==null||s.StarterGarage||!Estate.Sites().Contains(s))throw new CampusPlanError("changed");}
    private void ConstructionRights(CampusTitle s,string action) {
        if(s?.StarterGarage!=true)RequireTitle(s);
        else if(!Estate.Sites().Contains(s))throw new CampusPlanError("changed");
        if(s.StarterGarage && action is not ("pause" or "resume" or "cancel_work"))throw new CampusPlanError("changed");
        switch(action) {
            case "mortgage":MortgageConstructionSite(s,ConstructionMortgageLimit(s),5);break;
            case "repay":RepayConstructionMortgage(s,s.Lien);break;
            case "let":
                if(s.Let) {s.Let=false;break;}
                ChangeConstructionRental(s,0,0,1);break;
            case "sell":
                if(s.Facts.HostLease!=null||s.LetLevels.Count>0||s.Let||s.Lien>0||s.Work>0||s.Rentals.Count>0||s.SoldLevels.Count>0)
                    throw new CampusPlanError("lien");
                ReceiveDivisionCash(ConstructionMark(s)*(CampusDistress?CR.DistressDiscount:CR.LeasebackDiscount),"division_sale");
                s.Sold=true;break;
            case "pause":
            case "resume":
                if(s.Job==null || s.Job.Paused==(action=="pause"))throw new CampusPlanError("work");
                s.Job.Paused=action=="pause";break;
            case "cancel_work":CancelConstructionWork(s);break;
            case "accelerate":{
                var job=s.Job;
                if(!CanAccelerateConstruction(s))throw new CampusPlanError("work");
                double charge=ConstructionAccelerationPrice(s);
                if(!PayCampusClosureExpense(s,s.FloodClosure,charge,"construction",out double debit))throw new CampusPlanError("cash");
                s.Accelerations.Add(new(GameMonth,s.Work,debit));
                if(job!=null)job.Accelerated++;
                if(--s.Work==0)CompleteConstructionWork(s);
                break;}
            default:throw new CampusPlanError("changed");
        }
        SyncConstructionFloors(s);Estate.GeometryChanged();CampusChanged();
    }
}
