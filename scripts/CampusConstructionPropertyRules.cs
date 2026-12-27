using System;
using System.Collections.Generic;
using System.Linq;


public partial class GameManager
{
    private static CampusZone[] ConstructionZones(string region) => ConstructionPolicy.Zones.GetValueOrDefault(region) ?? [];

    private static string CampusParcelLocation(string region,CampusPoint[] boundary,string previous)
    {
        EnsureCampusZoning(region);
        var zones=ConstructionZones(region);
        if(zones.Length==0)return previous;
        var matches=zones.Where(z=>CampusBoundary.Covers(z.Boundary,boundary)).Select(z=>z.Location).ToArray();
        if(matches.Length!=1 || !BuildRules.Sites.ContainsKey(matches[0]))throw new CampusPlanError("zone");
        return matches[0];
    }

    private static void CheckConstructionPlanning(CampusBuildPlan plan,CampusBuildFacts facts,CampusPoint[] ring,string location,CampusBuildPlan prior=null)
    {
        var limits=ConstructionPolicy.ZoneLimits.GetValueOrDefault(location);
        double ratio=facts.Floors.Where(f=>f.Storey>=0).Sum(f=>f.Area)/CampusBoundary.Area(ring);
        bool structural=prior==null || CampusConstructionJob.Scope(prior,plan).Buildings.Count>0;
        if(structural && limits?.FloorAreaRatio is double maxRatio && ratio>maxRatio)throw new CampusPlanError("floor_area_ratio",$"{maxRatio:N2}");
        if(structural && limits?.MaxHeight is double maxHeight && facts.Floors.Where(f=>f.Storey>=0).GroupBy(f=>f.Building).Any(g=>g.Sum(f=>f.Height)>maxHeight))
            throw new CampusPlanError("building_height",$"{maxHeight:N2} m");
        CheckRoomClearHeights(plan, facts, prior, ConstructionPolicy.ClearHeight, BuildRules.ClearHeightLayers);
    }

    internal static void CheckRoomClearHeights(CampusBuildPlan plan, CampusBuildFacts facts, CampusBuildPlan prior,
        IReadOnlyDictionary<string, double> minima, CampusClearHeightLayers layers)
    {
        var levels = plan.Levels.ToDictionary(f => f.Id);
        var spaces = plan.Spaces.ToDictionary(r => r.Id);
        var oldLevels = prior?.Levels.ToDictionary(f => f.Id);
        var oldSpaces = prior?.Spaces.ToDictionary(r => r.Id);
        foreach (var room in facts.Rooms)
        {
            var floor = levels[room.Level];
            var space = spaces[room.Id];
            // Keep existing rooms eligible for unrelated work, but recheck changes that affect clear height.
            if (oldLevels != null && oldLevels.TryGetValue(floor.Id, out var oldFloor) &&
                oldFloor.Height == floor.Height && oldFloor.Structure == floor.Structure &&
                oldSpaces.TryGetValue(room.Id, out var oldRoom) && oldRoom.Level == room.Level &&
                oldRoom.Kind == room.Kind && oldRoom.Ceiling == space.Ceiling)
                continue;

            double height = layers.NetHeight(floor, space);
            if (minima.TryGetValue(room.Kind, out double minimum))
            {
                if (height + 1e-9 < minimum)
                    throw new CampusPlanError("clear_height", $"#{room.Id} · {height:0.00#} m < {minimum:0.00#} m");
            }
            else if (room.Use == "Office" && height <= 1)
                throw new CampusPlanError("clear_height", $"#{room.Id} · {height:0.00#} m ≤ {1:0.00#} m");
        }
    }

    private void SettleConstructionLandTax(CampusTitle site)
    {
        if ((site.Job?.PreviousFacts.Floors.Length??site.Facts.Floors.Length)!=0 || site.Land<=0 ||
            ConstructionPolicy.AnnualLandTaxRate is not >0) return;
        if(site.LandAssessmentYear!=IndustryYear) {
            site.LandAssessmentYear=IndustryYear;
            site.AssessedLandTax=LandQuote(site.Region,site.Location,site.Boundary)*ConstructionPolicy.AnnualLandTaxRate.Value;
        }
        AccrueConstruction(site.AssessedLandTax/12,"land");
    }

    private double ConstructionMark(CampusTitle site) => LandQuote(site.Region,site.Location,site.Boundary)*(1-site.SoldLandShare)+
        site.HeldAssets().Sum(a=>a.Book(GameMonth));

    private double ConstructionMortgageLimit(CampusTitle site)
    {
        var terms=CapitalQuote(0);
        double rate=ConstructionPolicy.ZoneLimits.GetValueOrDefault(site.Location)?.MortgageLimit??BuildRules.Mortgage;
        return terms.Stop?0:Math.Max(0,Math.Min(ConstructionMark(site)*rate,terms.Credit-IndustryCompanyDebt));
    }

    internal void MortgageConstructionSite(CampusTitle site,double amount,int years)
    {
        RequireTitle(site);
        if(site.Facts.HostLease!=null || site.Work>0 || site.Lien>0 || !double.IsFinite(amount) || amount<=0 ||
            amount>ConstructionMortgageLimit(site) || years<1 || years>(int.MaxValue-GameMonth)/12 ||
            !float.IsFinite(_res.Money+(float)amount) || _res.Money+(float)amount==_res.Money)throw new CampusPlanError("lien");
        int term=years*12;
        ReceiveDivisionCash(amount,"loan");
        site.Lien=amount;site.LienRate=CapitalQuote(0).Rate;
        site.LienInstallment=amount/term;site.LienMatures=GameMonth+term;site.LienStarts=GameMonth;
        CampusChanged();
    }

    internal void RepayConstructionMortgage(CampusTitle site,double amount)
    {
        RequireTitle(site);
        if(!double.IsFinite(amount) || amount<=0 || amount>site.Lien)throw new CampusPlanError("lien");
        if(!PayDivisionCash(amount,"loan_repay"))throw new CampusPlanError("cash");
        ReduceConstructionLien(site,amount);
        CampusChanged();
    }

    private static void ReduceConstructionLien(CampusTitle site,double amount)
    {
        site.Lien=Math.Max(0,site.Lien-amount);
        if(site.Lien>0)return;
        site.LienRate=site.LienInstallment=0;site.LienMatures=site.LienStarts=0;
    }

    private void SettleConstructionMortgage(CampusTitle site)
    {
        if(site.Lien<=0 || site.LienStarts>=GameMonth)return;
        AccrueConstruction(site.Lien*site.LienRate/12,"interest");
        if(site.LienMatures==0)return; // Old interest-only mortgages retain their original terms.
        double principal=GameMonth>=site.LienMatures?site.Lien:Math.Min(site.Lien,site.LienInstallment);
        if(principal>0 && PayDivisionCash(principal,"loan_repay"))ReduceConstructionLien(site,principal);
    }
}
