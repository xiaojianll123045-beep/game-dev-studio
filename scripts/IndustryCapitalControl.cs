using System;

public partial class GameManager
{
    private bool CapitalControlled => _issuer.ControlShares > 0 && _issuer.ControlShares > IssuerShares / 2;
    private bool CanBuyCapitalControl(string bidder, double valuation) => !AcquisitionCareerStopped &&
        _devMgr.IsListed && !CapitalControlled && !GlobalSettings.MultiplayerCareerSaves &&
        ReadHostilePlayerAcquisition(bidder, CapitalDivisionValuation()) != null;

    private bool BuyCapitalControl(string bidder, double value)
    {
        var offer = Acquisition.Offer is { Hostile: true } signed && signed.Buyer == bidder
            ? signed : ReadHostilePlayerAcquisition(bidder, CapitalDivisionValuation());
        var quote = PreviewPlayerAcquisition(offer, true);
        if (quote == null || quote.Unavailable != null) return false;
        if (!ReferenceEquals(Acquisition.Offer, offer)) PublishPlayerAcquisition(offer);
        Acquisition.Due = true;
        return true;
    }

    private string CapitalControlText() => BusinessText("控股股东", "Controlling shareholder") +
        $"   {_issuer.ControlHolder}   {_issuer.ControlShares:N0} / {IssuerShares:N0} ({(double)_issuer.ControlShares/IssuerShares:P2})   ¥{_issuer.ControlPricePaid:N0}\n" +
        (_issuer.DelegatedControl ? BusinessText("事业部已托管", "Division operations delegated") : BusinessText("继续担任经营管理者", "Continuing as operating manager"));

    private bool SetCapitalDelegation(bool delegated)
    {
        if (!CapitalControlled || _issuer.DelegatedControl == delegated || _gameOver) return false;
        _issuer.DelegatedControl = delegated;
        foreach (var unit in Empire.Divisions) {
            unit.Auto = delegated;
            if (delegated) unit.Zoom = false;
        }
        return true;
    }
}
