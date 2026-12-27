using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    internal CampusTitle LeaseConstructionFloor(string region,string location,string division,CampusPoint[] contour,int number,int hostStoreys,double height,CampusTier tier,int years=1) {
        var ring=CampusBoundary.Ring(contour);
        var plan=new CampusBuildPlan{HostLease=new(1,hostStoreys,1),LastLevel=1,LastSpace=1};
        plan.Levels.Add(new(1,1,number-1,height,ring));
        CampusPoint[] lobby=null;
        foreach(var (a,b) in CampusBoundary.Edges(ring)) {
            double dx=b.X-a.X,dz=b.Z-a.Z,len=Math.Sqrt(dx*dx+dz*dz);if(len<1)continue;
            double x=(a.X+b.X)/2,z=(a.Z+b.Z)/2;dx/=len;dz/=len;
            var doorA=new CampusPoint(x-dx*.5,z-dz*.5);var doorB=new CampusPoint(x+dx*.5,z+dz*.5);
            var strip=new[]{doorA,doorB,new CampusPoint(doorB.X-dz*1.5,doorB.Z+dx*1.5),new CampusPoint(doorA.X-dz*1.5,doorA.Z+dx*1.5)};
            if(CampusBoundary.Covers(ring,strip)){lobby=strip;break;}
        }
        if(lobby==null)throw new CampusPlanError("lease");plan.Spaces.Add(new(1,1,"corridor",lobby,0));
        SubmitConstructionLease(region, location, division, ring, tier, plan, 0, false, out var site, years);
        return site;
    }
    // Presets pass the complete fitout to the same transaction as the manual lease entry point.
    internal double SubmitConstructionLease(string region, string location, string division, CampusPoint[] contour,
        CampusTier tier, CampusBuildPlan plan, int duration, bool preview, out CampusTitle site,int years=1) {
        RequireCampusExpansion();
        if (!ConstructionOwner(division, region) || !BuildRules.Sites.ContainsKey(location) ||
            !EmpireRules.Value.Regions.Any(r => r.Id == region)) throw new CampusPlanError("owner");
        if (plan.HostLease == null || years is <1 or >5 || duration < 0 || duration > BuildRules.StageMonths.Sum()) throw new CampusPlanError("lease");
        var ring = CampusBoundary.Ring(contour);
        location=CampusParcelLocation(region,ring,location);
        var register = Estate.Construction ?? new CampusLandRegister();
        CheckConstructionSiteAvailability(region, ring);
        site = new CampusTitle { Id = register.NextId, Region = region, Location = location, Division = division,
            Boundary = ring, Tier = (int)tier, Start = GameMonth, LastClose = GameMonth };
        var floor=plan.Levels.Single(f=>f.Id==plan.HostLease.Level);
        site.HostLeaseRent=(CampusBoundary.Area(floor.Outline)-floor.Voids.Sum(CampusBoundary.Area))*ConstructionMarket(region).Rent*BuildRules.Sites[location];
        site.HostLeaseEnds=checked(GameMonth+years*12);
        return SubmitConstructionCore(site, site.Layout, plan, preview, register, duration);
    }
    internal double ChangeConstructionFloorLet(CampusTitle site,int level,bool let,bool preview=false) {
        RequireTitle(site);
        if(level==0 || site.Rentals.Any(r=>r.Level==level && r.Room==0)==let)throw new CampusPlanError("lease");
        return ChangeConstructionRental(site,level,0,CampusLeaseTerms.LegacyRemainingYears,preview);
    }
    internal double ConstructionFloorRent(CampusTitle site,CampusFloorFact floor) =>floor.Area*ConstructionMarket(site.Region).Rent*BuildRules.Sites[site.Location];
    private void SettleFloorLeases(CampusTitle site) {
        if(site.Facts.HostLease is {} lease){
            if(site.HostLeaseEnds>0 && GameMonth>=site.HostLeaseEnds && site.Work==0) {
                site.Rentals.Clear();
                site.Sold=true;SyncConstructionFloors(site);return;
            }
            var floor=site.Facts.Floors.Single(f=>f.Id==lease.Level);double rent=site.HostLeaseRent>0?site.HostLeaseRent:ConstructionFloorRent(site,floor);
            if(!PayCampusClosureExpense(site,site.FloodClosure,rent,"rent",out _))Empire.Arrears+=rent;else PostConstructionFactor(site,"lease",floor.Area,rent);}
        // Legacy floor lets are settled here until migration converts them to Rentals.
        if (!site.Let && !site.Rentals.Any(rental => rental.Level == 0))
        {
            foreach (var floor in site.Facts.Floors.Where(floor => site.LetLevels.Contains(floor.Id)))
            {
                if (!site.Rentals.Any(rental => rental.Level == floor.Id))
                    CollectConstructionRent(site, floor.Area);
            }
        }
    }
    private void CollectConstructionRent(CampusTitle site, double area) {
        double rent = area * ConstructionMarket(site.Region).Rent * BuildRules.Sites[site.Location];
        ReceiveDivisionCash(rent, "rent_income");
        PostConstructionFactor(site, "lease", area, rent);
    }
    private void ReleaseConstructionLease(CampusTitle site) {
        RequireTitle(site);if(site.Facts.HostLease==null||site.Work>0||site.LetLevels.Count>0||site.Rentals.Count>0||site.HostLeaseEnds>GameMonth)throw new CampusPlanError("lease");
        site.Sold=true;SyncConstructionFloors(site);CampusChanged();
    }
}
