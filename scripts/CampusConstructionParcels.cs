using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private void RequireEditableParcel(CampusTitle site)
    {
        RequireTitle(site);
        if(site.Layout.HostLease!=null || site.Lien>0 || site.Work>0 || site.Let || site.LetLevels.Count>0 || site.SoldLevels.Count>0 || site.Rentals.Count>0)
            throw new CampusPlanError("lien");
    }

    private void CheckParcelOverlap(string region,CampusPoint[] boundary,CampusTitle first=null,CampusTitle second=null)
    {
        CheckConstructionLandArea(boundary);
        CheckConstructionSiteAvailability(region, boundary, first, second);
    }

    private CampusBuildFacts ParcelFacts(CampusTitle site,CampusBuildPlan plan,CampusPoint[] ring)
    {
        var facts=CampusConstructionProjection.Compile(plan,ring,BuildRules,CR,_=>true,out _,plan);
        CheckConstructionPlanning(plan,facts,ring,site.Location);
        return facts;
    }

    internal double ResizeConstructionSite(CampusTitle site,CampusPoint[] outline,bool preview=false)
    {
        RequireEditableParcel(site);
        var ring=CampusBoundary.Ring(outline);
        if(CampusParcelLocation(site.Region,ring,site.Location)!=site.Location)throw new CampusPlanError("boundary");
        CheckParcelOverlap(site.Region,ring,site);
        if(!CampusBoundary.Overlap(site.Boundary,ring))throw new CampusPlanError("boundary");
        ParcelFacts(site,site.Layout,ring);
        double oldArea = CampusBoundary.Area(site.Boundary);
        double newArea = CampusBoundary.Area(ring);
        double newPrice = LandQuote(site.Region, site.Location, ring);
        double difference = newPrice - LandQuote(site.Region, site.Location, site.Boundary);
        if (preview) return difference;
        double retainedArea = CampusParcelGeometry.SharedArea(site.Boundary, ring, oldArea, newArea);
        double newBasis = retainedArea / oldArea * site.Land + (newArea - retainedArea) / newArea * newPrice;
        if (difference > 0 && !PayCampus(difference)) throw new CampusPlanError("cash");
        if (difference < 0) ReceiveDivisionCash(-difference, "division_sale");
        site.Land = newBasis;
        site.Boundary=ring;site.LandAssessmentYear=-1;
        SyncConstructionFloors(site);CampusChanged();
        return difference;
    }

    internal CampusTitle SplitConstructionSite(CampusTitle site,CampusPoint[] first,CampusPoint[] second)
    {
        RequireEditableParcel(site);
        var a=CampusBoundary.Ring(first);
        var b=CampusBoundary.Ring(second);
        CheckParcelOverlap(site.Region,a,site);
        CheckParcelOverlap(site.Region,b,site);
        if(CampusBoundary.Overlap(a,b) || !CampusParcelGeometry.Join(a,b).SequenceEqual(site.Boundary) ||
            CampusParcelLocation(site.Region,a,site.Location)!=site.Location || CampusParcelLocation(site.Region,b,site.Location)!=site.Location)
            throw new CampusPlanError("boundary");
        var buildingIds=site.Layout.Levels.GroupBy(f=>f.Building).ToArray();
        bool Fits(CampusPoint[] ring,IGrouping<int,CampusLevelPlan> building) => building.All(f=>CampusBoundary.Covers(ring,f.Outline)) &&
            site.Layout.Awnings.Where(x=>x.Building==building.Key).All(x=>CampusBoundary.Covers(ring,x.Outline));
        var left=buildingIds.Where(g=>Fits(a,g)).Select(g=>g.Key).ToHashSet();
        var right=buildingIds.Where(g=>Fits(b,g)).Select(g=>g.Key).ToHashSet();
        if(left.Count+right.Count!=buildingIds.Length)throw new CampusPlanError("boundary");
        var firstPlan=ParcelLayout(site.Layout,left);
        var secondPlan=ParcelLayout(site.Layout,right);
        if(firstPlan.Openings.Count+secondPlan.Openings.Count!=site.Layout.Openings.Count)throw new CampusPlanError("bridge");
        var firstFacts=ParcelFacts(site,firstPlan,a);
        var secondFacts=ParcelFacts(site,secondPlan,b);
        var firstAssets=ParcelAssets(site.Assets,firstFacts);
        var secondAssets=ParcelAssets(site.Assets,secondFacts);
        if(firstAssets.Count+secondAssets.Count!=site.Assets.Count)throw new CampusPlanError("boundary");
        var register=Estate.Construction;
        int id=register.NextId,next=checked(id+1);
        double share=CampusBoundary.Area(b)/CampusBoundary.Area(site.Boundary);
        var created=new CampusTitle { Id=id,Region=site.Region,Location=site.Location,Division=site.Division,Land=site.Land*share,
            LandRecorded=true,Boundary=b,Tier=site.Tier,Management=site.Management,Layout=secondPlan,Facts=secondFacts,Assets=secondAssets,
            LastClose=site.LastClose,Start=GameMonth,FireCheckedMonth=site.FireCheckedMonth,FireAnnouncements=[..site.FireAnnouncements],
            Notices=site.Notices.Where(n=>secondFacts.Rooms.Any(r=>r.Id==n.Space)).ToList() };
        site.Land-=created.Land;site.Boundary=a;site.LandAssessmentYear=-1;site.Layout=firstPlan;site.Facts=firstFacts;site.Assets=firstAssets;
        site.Notices.RemoveAll(n=>!firstFacts.Rooms.Any(r=>r.Id==n.Space));
        register.NextId=next;register.Titles.Add(created);
        var moved=secondFacts.Floors.Select(f=>f.Id).ToHashSet();
        foreach(var floor in Estate.Floors.Where(f=>f.TitleId==site.Id && moved.Contains(f.PlanLevel)))floor.TitleId=id;
        RemapConstructionOccupants(site.Id,created.Id,secondFacts.Rooms.Select(r=>r.Id).ToHashSet(),0);
        SyncConstructionFloors(site);SyncConstructionFloors(created);CampusChanged();
        return created;
    }

    internal void MergeConstructionSites(CampusTitle site,CampusTitle other)
    {
        RequireEditableParcel(site);RequireEditableParcel(other);
        if(site==other || site.Region!=other.Region || site.Location!=other.Location || site.Division!=other.Division)
            throw new CampusPlanError("boundary");
        var merged=CampusParcelGeometry.Join(site.Boundary,other.Boundary);
        CheckParcelOverlap(site.Region,merged,site,other);
        var plan=site.Layout.Copy();
        int level=plan.NextLevel-1, room=plan.NextSpace-1, opening=plan.NextOpening-1;
        int building=plan.Levels.Select(f=>f.Building).DefaultIfEmpty().Max();
        int awning=plan.Awnings.Select(a=>a.Id).DefaultIfEmpty().Max();
        int shaft=plan.Openings.Select(o=>o.ShaftId).DefaultIfEmpty().Max();
        checked {
            plan.Levels.AddRange(other.Layout.Levels.Select(f=>f with {Id=f.Id+level,Building=f.Building+building}));
            plan.Spaces.AddRange(other.Layout.Spaces.Select(r=>r with {Id=r.Id+room,Level=r.Level+level}));
            plan.Openings.AddRange(other.Layout.Openings.Select(o=>o with {Id=o.Id+opening,From=o.From+room,
                To=o.To==0?0:o.To+room,ShaftId=o.ShaftId==0?0:o.ShaftId+shaft}));
            plan.Terminals.AddRange(other.Layout.Terminals.Select(t=>t with {Space=t.Space+room}));
            plan.Awnings.AddRange(other.Layout.Awnings.Select(a=>a with {Id=a.Id+awning,Building=a.Building+building}));
            plan.LastLevel=Math.Max(plan.LastLevel,other.Layout.LastLevel+level);
            plan.LastSpace=Math.Max(plan.LastSpace,other.Layout.LastSpace+room);
            plan.LastOpening=Math.Max(plan.LastOpening,other.Layout.LastOpening+opening);
        }
        var facts=ParcelFacts(site,plan,merged);
        var assets=new SortedDictionary<string,CampusAsset>(site.Assets,StringComparer.Ordinal);
        var parts=facts.Parts.ToDictionary(p=>p.Key);
        foreach(var (key,asset) in other.Assets) {
            var bits=key.Split('/');
            int suffix=bits[1].IndexOf('@');
            int old=int.Parse(suffix<0?bits[1]:bits[1][..suffix]);
            int offset=bits[0] switch { "f"=>level,"r" or "t"=>room,"e"=>opening,"shaft"=>shaft,"awning"=>awning,_=>throw new CampusPlanError("changed") };
            bits[1]=checked(old+offset).ToString()+(suffix<0?"":bits[1][suffix..]);
            string remapped=string.Join('/',bits);
            var part=parts[remapped[..remapped.LastIndexOf('@')]];
            assets.Add(remapped,asset with {Spec=part.Spec});
        }
        var moved=Estate.Floors.Where(f=>f.TitleId==other.Id).ToArray();
        foreach(var floor in moved) { floor.TitleId=site.Id;floor.PlanLevel+=level; }
        site.Boundary=merged;site.Land+=other.Land;site.LandAssessmentYear=-1;site.Layout=plan;site.Facts=facts;site.Assets=assets;
        site.Notices.AddRange(other.Notices.Select(n=>n with {Space=n.Space+room}));
        RemapConstructionOccupants(other.Id,site.Id,other.Facts.Rooms.Select(r=>r.Id).ToHashSet(),room);
        other.Sold=true;other.Retired=true;
        SyncConstructionFloors(site);SyncConstructionFloors(other);CampusChanged();
    }

    private static CampusBuildPlan ParcelLayout(CampusBuildPlan source,HashSet<int> buildings)
    {
        var levels=source.Levels.Where(f=>buildings.Contains(f.Building)).ToList();
        var ids=levels.Select(f=>f.Id).ToHashSet();
        var rooms=source.Spaces.Where(r=>ids.Contains(r.Level)).ToList();
        var spaces=rooms.Select(r=>r.Id).ToHashSet();
        return source with {Levels=levels,Spaces=rooms,Awnings=source.Awnings.Where(a=>buildings.Contains(a.Building)).ToList(),
            Openings=source.Openings.Where(o=>spaces.Contains(o.From) && (o.To==0 || spaces.Contains(o.To))).ToList(),
            Terminals=source.Terminals.Where(t=>spaces.Contains(t.Space)).ToList()};
    }

    private static SortedDictionary<string,CampusAsset> ParcelAssets(SortedDictionary<string,CampusAsset> source,CampusBuildFacts facts)
    {
        var parts=facts.Parts.Select(p=>p.Key).ToHashSet(StringComparer.Ordinal);
        return new(source.Where(a=>parts.Contains(a.Key[..a.Key.LastIndexOf('@')])).ToDictionary(),StringComparer.Ordinal);
    }
}
