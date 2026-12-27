using System;
using System.Linq;

public partial class GameManager
{
    internal CampusSpatial WorkplaceSiteStats(int site) {
        var floors=Estate.Floors.Where(f=>WorkplaceCampus(f)==site).ToArray();
        int people=CampusStaffAt(site);
        return Estate.Evaluate(CR,null,people,floors.Any(f=>f.Id==1)?_roomMgr.PhysicalDeskCount:0,campusHeadcount:people,facilityAccess:FacilityAccess,floorIds:floors.Select(f=>f.Id).ToArray());
    }
    internal int CampusStaffAt(int site) => _workplace==null ? 0 : WorkplaceStaff(null,null,site);
    private CampusSpatial WorkplaceSummary(string owner,string region) {
        var sites=Estate.Floors.Where(f=>region==null || region==f.Region).GroupBy(WorkplaceCampus);
        int seats=0,weight=0,crew=0; double lab=0,collab=0,amenity=0,upkeep=0,service=0,crowd=0;
        foreach(var site in sites) {
            int people=WorkplaceStaff(owner,region,site.Key);
            var owned=site.Where(f=>owner==null || f.Division==owner).ToArray();
            var local=WorkplaceSiteStats(site.Key);
            var costs=owner==null?local:Estate.Evaluate(CR,owner,people,owned.Any(f=>f.Id==1)?_roomMgr.PhysicalDeskCount:0,region,CampusStaffAt(site.Key),FacilityAccess,owned.Select(f=>f.Id).ToArray());
            seats+=costs.Seats; upkeep+=costs.Upkeep; service+=costs.AmenityUpkeep; crew+=people;
            if(people>0) { weight+=people; lab+=people*local.Lab; collab+=people*local.Collaboration; amenity+=people*local.Amenity; crowd+=people*local.Crowding; }
        }
        return new(seats,lab/Math.Max(1,weight),collab/Math.Max(1,weight),amenity/Math.Max(1,weight),crowd/Math.Max(1,crew),upkeep){AmenityUpkeep=service};
    }
}
