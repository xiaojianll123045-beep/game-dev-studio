public sealed record L3RivalCommissionTerms(string RegionId, string WorkId);

public partial class GameManager
{
    private const string L3RivalArtSector = "art";

    private bool L3QueueRivalArt(AIStudio buyer, long serial, string workId, long fee, int duration)
    {
        string regionId = StudioOfficeRegion(buyer);
        if (regionId == null || Industry.Background?.CanBuyService(regionId, L3RivalArtSector, fee) != true)
            return false;

        int due = GameMonth + duration;
        var order = new CommissionOrder(CommissionService.Art, fee, GameMonth, due, due);
        Industry.F17RivalCommissions.Add(new(buyer.Name, serial, order) { BackgroundTerms = new(regionId, workId) });
        EcoOrderTrace(EmpireKind.Games, "backgroundQueued", buyer.Name);
        return true;
    }

    private void L3SettleRivalArt(FixF17RivalCommission contract, int slot, bool buyerReady)
    {
        var order = contract.Order;
        if (order.Cancelled != null) order.F17Failed = true;
        if (!order.B07AwaitingDelivery) return;
        var terms = contract.BackgroundTerms;
        if (!buyerReady)
        {
            order.F17Failed = true;
            return;
        }

        var (buyer, game, monthsUntil) = _competitor.UpcomingReleases[slot];
        if (CompetitorAI.GetRivalWorkId(buyer, game) != terms.WorkId)
        {
            order.F17Failed = true;
            return;
        }
        if (GameMonth < order.Scheduled) return;

        // Both postings run synchronously inside month close. A declined sale never touches the buyer wallet.
        if (!F17CanFundNewRivalCommission(buyer, order.Fee))
        {
            order.F17Failed = true;
            EcoOrderTrace(EmpireKind.Games, "fundsRejected", contract.Buyer);
            return;
        }
        if (Industry.Background?.TryBuyService(terms.RegionId, L3RivalArtSector, order.Fee) != true)
        {
            order.F17Failed = true;
            EcoOrderTrace(EmpireKind.Games, "backgroundRejected", contract.Buyer);
            return;
        }

        buyer.PostCash(-order.Fee, StudioCashKind.Contract, "commission/" + terms.WorkId, exact: -order.Fee);
        if (game.ProductionCost == null)
        {
            game.ProductionCost = 0;
            _competitor.UpcomingReleases[slot] = (buyer, game, monthsUntil);
        }
        F17ApplyRivalCommission(slot, order.Fee);
        order.Received = GameMonth;
        EcoOrderTrace(EmpireKind.Games, "backgroundDelivered", contract.Buyer);
    }
}
