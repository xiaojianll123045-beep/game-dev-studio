using System;

public partial class GameManager
{
    private bool VentureGrowthAttempt(AIStudio studio, double minimumCost, double available, int salt)
    {
        if (!double.IsFinite(minimumCost) || minimumCost <= 0 || !double.IsFinite(available) || available < minimumCost)
            return false;
        double profit = studio.LastQuarterProfit;
        double cashHeadroom = Math.Clamp((available / minimumCost - 1) / 4, 0, 1);
        double performance = double.IsFinite(profit) ? Math.Clamp(profit / minimumCost, -1, 1) : 0;
        // A loss lowers the chance rather than blocking recovery from proven unmet demand.
        double chance = .30 + .35 * cashHeadroom + .25 * performance;
        return VentureDraw(studio, GameMonth, salt) < chance;
    }
}
