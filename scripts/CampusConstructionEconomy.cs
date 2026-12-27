using System;
using System.Linq;
using WorldEconomy;

public partial class GameManager
{
    // Pre-basis saves already identify surveyed parcels on their paid vouchers. Legacy office leases use a different document.
    private decimal RecordedLocationPremium(System.Collections.Generic.IEnumerable<Voucher> vouchers, int period, string region, string kind) {
        if (Estate.Construction == null) return 0;
        var area = EconomyArea(region);
        var factor = kind == "land" ? Factor.LandM2 : Factor.LeaseM2Month;
        var titles = Estate.Construction.Titles.Where(t => t.Region == region).ToDictionary(t => "campus/" + t.Id);
        decimal premium = 0;
        foreach (var voucher in vouchers) {
            if (voucher.Area != area || voucher.Id.Close != period || voucher.Id.Actor != "player" || voucher.Id.Business != kind ||
                voucher.Entry is not FactorBill bill || bill.Factor != factor || !titles.TryGetValue(voucher.Id.Document, out var title)) continue;
            premium += bill.Gross - bill.Gross / (decimal)BuildRules.Sites[title.Location];
        }
        return premium;
    }
    partial void ReadConstructionMarket(string region, ref double landPerM2, ref double monthlyRentPerM2) {
        var close = EconomicRegion(region);
        if (close == null) return;
        int period = Industry.Economy.Published.Next.Closed;
        foreach (var observation in close.Factors) {
            if (observation.Quantity <= 0 || observation.UnitPrice is not > 0) continue;
            string kind = observation.Factor switch { Factor.LandM2 => "land", Factor.LeaseM2Month => "lease", _ => null };
            if (kind == null) continue;
            var adjustment = Estate.Construction?.MarketBasis.Find(r => r.Close == period && r.Region == region && r.Kind == kind);
            decimal premium = adjustment?.Premium ?? RecordedLocationPremium(Industry.Economy.Published.Applied, period, region, kind);
            decimal regional = (observation.Gross - premium) / observation.Quantity;
            if (regional <= 0) continue;
            if (kind == "land") landPerM2 = (double)regional;
            else monthlyRentPerM2 = (double)regional;
        }
    }
    private void PostConstructionFactor(CampusTitle site, string kind, double area, double amount) {
        if (!HasIndustryCampaign) return;
        bool land = kind == "land";
        int period = land ? KernelNextBookMonth : GameMonth;
        decimal gross = (decimal)amount;
        decimal premium = gross - gross / (decimal)BuildRules.Sites[site.Location];
        var rows = Estate.Construction.MarketBasis;
        int index = rows.FindIndex(r => r.Close == period && r.Region == site.Region && r.Kind == kind);
        decimal previous = index >= 0 ? rows[index].Premium : RecordedLocationPremium(EBook.Pending, period, site.Region, kind);
        decimal total = previous + premium;
        PostEconomy(period, "player", kind, "campus/" + site.Id, EconomyArea(site.Region),
            new FactorBill(land ? Factor.LandM2 : Factor.LeaseM2Month, (decimal)area, gross));
        // The economic voucher keeps the actual amount paid. Only the next regional quote removes the local premium.
        var basis = new CampusMarketBasis(period, site.Region, kind, total);
        if (index >= 0) rows[index] = basis;
        else rows.Add(basis);
    }
    private void CheckLeaseEdits(CampusTitle site,CampusBuildPlan candidate,CampusBuildFacts facts) {
        foreach(var f in facts.Floors){var old=site.Facts.Floors.FirstOrDefault(x=>x.Id==f.Id);if(old!=null && old.Building!=f.Building || old==null && f.Id<=site.Layout.LastLevel)throw new CampusPlanError("floor",f.Id.ToString());}
        foreach(var r in facts.Rooms){var old=site.Facts.Rooms.FirstOrDefault(x=>x.Id==r.Id);if(old!=null && old.Level!=r.Level || old==null && r.Id<=site.Layout.LastSpace)throw new CampusPlanError("room",r.Id.ToString());}
        if(facts.Edges.Any(e=>e.Id<=site.Layout.LastOpening&&!site.Facts.Edges.Any(o=>o.Id==e.Id)))throw new CampusPlanError("opening");
        if(site.Layout.HostLease!=null && candidate.HostLease!=site.Layout.HostLease || candidate.HostLease!=null && site.Land!=0)throw new CampusPlanError("lease");
        if(site.Layout.HostLease is {} host) {
            // The landlord retains the shell and the agreed floor area throughout the lease.
            var existing = site.Layout.Levels.Single(f=>f.Id==host.Level);
            var proposed = candidate.Levels.Single(f=>f.Id==host.Level);
            if(System.Text.Json.JsonSerializer.Serialize(existing)!=System.Text.Json.JsonSerializer.Serialize(proposed))throw new CampusPlanError("lease");
        }
        var rentedRooms=site.Rentals.Where(r=>r.Room!=0).Select(r=>r.Room).ToHashSet();
        if(rentedRooms.Count>0) {
            string Snapshot(CampusBuildPlan plan)=>System.Text.Json.JsonSerializer.Serialize(new { rooms=plan.Spaces.Where(r=>rentedRooms.Contains(r.Id)),
                floors=plan.Levels.Where(l=>plan.Spaces.Any(r=>r.Level==l.Id && rentedRooms.Contains(r.Id))),
                doors=plan.Openings.Where(e=>rentedRooms.Contains(e.From)||rentedRooms.Contains(e.To)),terminals=plan.Terminals.Where(t=>rentedRooms.Contains(t.Space)) });
            if(Snapshot(site.Layout)!=Snapshot(candidate))throw new CampusPlanError("lease");
        }
        var privateFloors=site.PrivateLevels().Concat(site.Rentals.Where(r=>r.Room==0 && r.Level>0).Select(r=>r.Level)).ToHashSet();
        if(privateFloors.Count==0)return;
        foreach(int id in privateFloors) {
            if(!Equals(site.Facts.Floors.First(f=>f.Id==id),facts.Floors.FirstOrDefault(f=>f.Id==id)))throw new CampusPlanError("lease");
            var old=site.Facts.Rooms.Where(r=>r.Level==id).Select(r=>r.Id).ToHashSet();
            if(!old.SetEquals(facts.Rooms.Where(r=>r.Level==id).Select(r=>r.Id)))throw new CampusPlanError("lease");
            var options=CampusBuildRules.Json;
            string Saved(CampusBuildPlan p)=>System.Text.Json.JsonSerializer.Serialize(new {floor=p.Levels.First(l=>l.Id==id),rooms=p.Spaces.Where(r=>old.Contains(r.Id)),doors=p.Openings.Where(e=>old.Contains(e.From)||old.Contains(e.To)),devices=p.Terminals.Where(t=>old.Contains(t.Space))},options);
            if(Saved(site.Layout)!=Saved(candidate))throw new CampusPlanError("lease");
        }
        var reachable=CampusEgress.Reachable(facts,privateFloors,new System.Collections.Generic.HashSet<int>());
        if(facts.Rooms.Any(r=>r.Staffed&&!privateFloors.Contains(r.Level)&&!reachable.Contains(r.Id)))throw new CampusPlanError("egress");
    }
}
