using System;
using System.Linq;

public partial class GameManager
{
    private bool CanDivestTo(string name) => MarketRivals.Firms.Find(f => f.Name == name) is { } firm && IndependentRival(firm) &&
        (Hardware.Lines.Count > 0 && PopulationCanAcquire(name,EmpireKind.Fab) || Distribution.Accounts > 0 || Distribution.Entitlements > 0);

    private bool DivestRivalBusiness(string complainant)
    {
        if (!CanDivestTo(complainant)) return false;
        var recipient = MarketRivals.Firms.Find(f => f.Name == complainant);
        if (PopulationCanAcquire(complainant,EmpireKind.Fab) && Hardware.Lines.MaxBy(l => l.Process) is { } line)
        {
            var buyer = RivalStudio(complainant);
            float appraisal = (float)Math.Min(Math.Max(0, buyer.Money), IndustryHardwareFactory.LinePrice(0, line.Process) * .75);
            Hardware.Lines.Remove(line);
            recipient.DivestedLines.Add(line);
            IndustryMonthlyDepreciation = (float)IndustryHardwareMonthlyDepreciation;
            buyer.PostCash(-(appraisal), StudioCashKind.Investment, "player-factory-line");
            SellCapitalEquipment(line.CapitalId, appraisal, "stock", buyer.Name, RivalPrefix + "income.divest");
        }
        else
        {
            double accounts = Distribution.Accounts * .4, rights = Distribution.Entitlements * .4;
            Distribution.Accounts -= accounts;
            Distribution.Entitlements -= rights;
            recipient.DistributionAccounts += accounts;
            recipient.DistributionEntitlements += rights;
        }
        return true;
    }

}
