using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private static bool RentalIncludes(CampusRental rental,CampusSpaceFact room) =>
        rental.Level==0 || rental.Level==room.Level && (rental.Room==0 || rental.Room==room.Id);

    private static bool CanEndConstructionRental(CampusTitle site, CampusRental rental, int month) =>
        !rental.Active || month >= rental.Ends ||
        (rental.Level == 0 && rental.Room == 0 && site.Facts.Floors.Length > 0 &&
            CampusLeaseTerms.CanReturnLegacy(rental.Starts, month));

    internal double ChangeConstructionRental(CampusTitle site,int level,int room,int years,bool preview=false)
    {
        RequireTitle(site);
        var existing=site.Rentals.Find(r=>r.Level==level && r.Room==room);
        if(existing!=null) {
            if(!CanEndConstructionRental(site,existing,GameMonth))throw new CampusPlanError("lease",existing.Ends.ToString());
            if(!preview){site.Rentals.Remove(existing);SyncConstructionFloors(site);CampusChanged();}return 0;
        }
        if(site.Work>0 || site.Let || site.Rentals.Any(r=>r.Level==0) || years is <1 or >5 || site.Facts.HostLease!=null && level==0 ||
            level!=0 && (site.LetLevels.Contains(level) || site.SoldLevels.Contains(level)))throw new CampusPlanError("lease");
        double area,rent;
        if(level==0) {
            if(room!=0 || site.Facts.Floors.Length!=0 || ConstructionPolicy.AnnualVacantLandRentRate is not >0)throw new CampusPlanError("lease");
            area=CampusBoundary.Area(site.Boundary);
            rent=LandQuote(site.Region,site.Location,site.Boundary)*ConstructionPolicy.AnnualVacantLandRentRate.Value/12;
        } else {
            var floor=site.Facts.Floors.FirstOrDefault(f=>f.Id==level)??throw new CampusPlanError("floor");
            area=room==0?floor.Area:site.Facts.Rooms.FirstOrDefault(r=>r.Id==room && r.Level==level && r.Kind!="corridor")?.Area
                ?? throw new CampusPlanError("room");
            rent=area*ConstructionMarket(site.Region).Rent*BuildRules.Sites[site.Location];
        }
        if(site.Rentals.Any(r=>r.Level==level && (r.Room==0 || room==0)))throw new CampusPlanError("lease");
        double vacancy=(double)(EconomicRegion(site.Region)?.Vacancy??0);
        int mean=ConstructionPolicy.HighVacancyMeanMonths;
        double threshold=ConstructionPolicy.HighVacancyThreshold??1;
        int average=CampusLeaseTerms.MeanWait(vacancy,threshold,mean);
        int wait=1+RivalDraw(MarketRivals.Seed,GameMonth,$"campus/{site.Id}/lease/{level}/{room}",CampusLeaseTerms.WaitRange(average));
        if(site.HostLeaseEnds>0 && (long)GameMonth+wait+12*years>site.HostLeaseEnds)throw new CampusPlanError("lease");
        var offer=new CampusRental(level,room,checked(GameMonth+wait),0,rent,area){Years=years};
        CheckPrivateEgress(site,site.PrivateLevels().Concat(room==0 && level!=0?[level]:Array.Empty<int>()).ToHashSet(),
            site.SealedRooms().Concat(room==0?Array.Empty<int>():[room]).ToHashSet());
        if(!preview){site.Rentals.Add(offer);CampusChanged();}return rent;
    }

    private void SettleConstructionRentals(CampusTitle site, Action<CampusRental> settle = null)
    {
        foreach(var rental in site.Rentals.ToArray()) {
            if(rental.Active) {
                if(GameMonth>=rental.Ends){site.Rentals.Remove(rental);continue;}
            } else {
                if(GameMonth<rental.Starts || site.Work>0)continue;
                if(site.HostLeaseEnds>0 && (long)GameMonth+12*rental.Years>site.HostLeaseEnds) {site.Rentals.Remove(rental);continue;}
                var levels=site.PrivateLevels().Concat(rental.Room==0 && rental.Level!=0?[rental.Level]:Array.Empty<int>()).ToHashSet();
                var sealedRooms=site.SealedRooms().Concat(rental.Room==0?Array.Empty<int>():[rental.Room]).ToHashSet();
                try { CheckPrivateEgress(site,levels,sealedRooms); } catch(CampusPlanError) {continue;}
                int i=site.Rentals.IndexOf(rental);
                site.Rentals[i]=rental with {Starts=GameMonth,Ends=checked(GameMonth+rental.Years*12)};
            }
            if (settle == null) {
                ReceiveDivisionCash(rental.Rent,"rent_income");
                PostConstructionFactor(site,"lease",rental.Area,rental.Rent);
            } else {
                settle(rental);
            }
        }
    }

    private static void CheckPrivateEgress(CampusTitle site,IReadOnlySet<int> levels,IReadOnlySet<int> sealedRooms)
    {
        var reached=CampusEgress.Reachable(site.Facts,levels,sealedRooms);
        var isolated=site.Facts.Rooms.FirstOrDefault(r=>r.Staffed && !levels.Contains(r.Level) && !sealedRooms.Contains(r.Id) &&
            !site.BlockedRooms.Contains(r.Id) && !reached.Contains(r.Id));
        if(isolated!=null)throw new CampusPlanError("egress",isolated.Id.ToString());
    }

    internal double SellConstructionFloors(CampusTitle site,IReadOnlySet<int> levels,bool includeLand,bool preview=false)
    {
        RequireTitle(site);
        if(levels.Count==0 || site.Layout.HostLease!=null || site.Lien>0 || site.Work>0 || site.Let || site.Rentals.Any(r=>r.Level==0) ||
            levels.Any(id=>site.Facts.Floors.All(f=>f.Id!=id) || site.PrivateLevels().Contains(id) || site.Rentals.Any(r=>r.Level==id)))
            throw new CampusPlanError("lease");
        var privateLevels=site.PrivateLevels().Concat(levels).ToHashSet();
        CheckPrivateEgress(site,privateLevels,site.SealedRooms());
        var before=site.HeldAssets().Sum(a=>a.Book(GameMonth));
        site.SoldLevels.UnionWith(levels);
        double assets=before-site.HeldAssets().Sum(a=>a.Book(GameMonth));
        double share=includeLand?Math.Min(1-site.SoldLandShare,site.Facts.Floors.Where(f=>levels.Contains(f.Id)).Sum(f=>f.Area)/site.Facts.Floors.Sum(f=>f.Area)):0;
        if(preview)site.SoldLevels.ExceptWith(levels);
        else site.SoldLandShare+=share;
        double proceeds=(assets+LandQuote(site.Region,site.Location,site.Boundary)*share)*(CampusDistress?CR.DistressDiscount:CR.LeasebackDiscount);
        if(preview)return proceeds;
        if(proceeds>0)ReceiveDivisionCash(proceeds,"division_sale");
        SyncConstructionFloors(site);CampusChanged();return proceeds;
    }
}
