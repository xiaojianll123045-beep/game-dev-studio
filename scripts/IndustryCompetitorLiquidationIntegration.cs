using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private bool PayCourtEquipment(CompetitorCourtLot lot,float price)
    {
        int life = lot.EndOfLife - GameMonth;
        return life > 0 && SpendEquipment(price,int.Parse(lot.Key,System.Globalization.CultureInfo.InvariantCulture), remainingLifeMonths: life);
    }
    internal bool CourtDefersClosure(AIStudio studio)
    {
        if (!HasIndustryCampaign || PopulationCompany(studio.Name) is not { Id: > 0 } company) return false;
        if (CourtFrozen(company.Id)) return true;
        if (CourtFirm(company.Id) is not {} f) return false;
        var c = Court.Companies.GetValueOrDefault(company.Id);
        return c?.Denials > 0 && CourtCredit(studio,f,c,0).Stop;
    }
    private IEnumerable<(string Maker, int ModelQuarter, string Name)> CourtPlatformTargets()
    {
        foreach (var lot in Court.Auctions.Where(a => a.Kind == CompetitorLotKind.Platform && a.Result == CompetitorLotResult.Sold)) {
            if (CourtJudgment(lot.Kind,lot.Key) != lot || lot.Winner > 0 && RivalStudio(CourtName(lot.Winner)) == null) continue;
            string[] parts = lot.Key.Split('/'); int origin = int.Parse(parts[0]), quarter = int.Parse(parts[1]);
            var f = MarketRivals.Firms.Find(f => CompetitorCompanyId(f.Name) == origin);
            if (f == null || IndependentRival(f) && f.ModelQuarter == quarter) continue;
            // RivalTargets resolves the purchased SKU through the same shipment and blueprint as any other port.
            yield return (f.Name, quarter, lot.Title);
        }
    }
}
