using System;
using System.Collections.Generic;
using System.Linq;

public sealed record F24OsOemSale(string Product, PressureMarketKey Market, string Buyer, decimal Price, int Month, double UnitFee);

public partial class IndustryCampaignData
{
    public List<F24OsOemSale> F24OsOemSales { get; set; } = new();
}

public partial class GameManager
{
    private F24OsOemSale F24OsOemOwner(string product, PressureMarketKey market) => HasIndustryCampaign
        ? Industry.F24OsOemSales.Find(s => s.Product == product && s.Market == market) : null;

    public F24OsOemSale PreviewCareerOsDivestiture(string system, PressureMarketKey market, string buyer)
    {
        if (!HasIndustryCampaign || _closingMonth || _gameOver || ModDecisionReadOnly || market?.ProductClass != "system" ||
            OsProjects.FindProduct(system) is not { } product || !PlayerPressureId(product.CompanyId) || product.License.UnitFee <= 0 ||
            PressureStudio(buyer) is not { } studio || !CanOfferRivalTechnology(studio) || F24OsOemOwner(system, market) != null) return null;
        var pending = Pressure.Cases.Find(c => c.OwnerId == product.CompanyId && c.Market == market && c.ReviewUntil == null &&
            c.EnforcementEnabled && c.Deadline > GameMonth && c.Products?.Contains(system) == true);
        if (pending == null || Pressure.MarketMonths.Any(m => m.Month == F24ObservedMarketMonth && m.Snapshot.Market == market &&
            PressureLegalId(m.Snapshot.OwnerId) == PressureLegalId(buyer) && m.Snapshot.Share > .5)) return null;
        // The appraised asset is the existing regional OEM royalty stream for one OS.
        decimal price = decimal.Round((decimal)product.License.UnitFee * Industry.F24BundleExposure
            .Where(e => e.Product == system && e.Owner == product.CompanyId && e.Market == market && e.Hardware == null &&
                e.Month > GameMonth - FixF24Regulation.Rules.CleanMonths).Sum(e => (decimal)e.Units), 2);
        string recipient = CompetitorAI.IndustryStudioId(studio);
        return price > 0 && F24AvailableCash(recipient, price) >= price ? new(system, market, recipient, price, GameMonth, product.License.UnitFee) : null;
    }

    public bool TryCareerOsDivestiture(string system, PressureMarketKey market, string buyer)
    {
        var sale = PreviewCareerOsDivestiture(system, market, buyer);
        if (sale == null) return false;
        var undo = IndustryKernelMonthUndo.Begin(this);
        try {
            if (!TransferF24LicenseFee(sale.Buyer, PlayerTechCompany, market, sale.Price, operatingRevenue: false) ||
                !AdoptPlatformPressureRemedy(PlayerTechCompany, market)) {
                undo.Restore();
                return false;
            }
            Industry.F24OsOemSales.Add(sale);
            return true;
        }
        catch { undo.Restore(); throw; }
        finally { undo.Release(); }
    }

    private string F24OsRoyaltyRecipient(OsProduct product, OsDistributionChannel channel, PressureMarketKey market) =>
        (channel == OsDistributionChannel.Oem ? F24OsOemOwner(product.Id, market)?.Buyer : null) ?? product.CompanyId;
}
