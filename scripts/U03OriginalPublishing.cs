using System.Text.Json.Serialization;

public sealed partial record OriginalProductOrder
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool U03PlayerPublishing { get; init; }

    // A replacement producer assumes the former producer's remaining commitments.
    internal bool U03UsesPlayerPublisher => U03PlayerPublishing && Producer == EmpireFrame.Player && Contractor != EmpireFrame.Player;
}

public partial class GameManager
{
    internal bool U03SignOriginal(OriginalProductOrder quote, bool playerPublishes)
    {
        if (!playerPublishes) return StartOriginalProduct(quote);
        if (quote?.Sponsor != EmpireFrame.Player || !ModAPI.IsFeatureEnabled(ModAPI.Features.PublishingSystem) || !StartOriginalProduct(quote)) return false;
        Industry.OriginalProductOrders[^1] = Industry.OriginalProductOrders[^1] with { U03PlayerPublishing = true };
        return true;
    }

    private void U03BindOriginalPublisher(OriginalProductOrder order)
    {
        if (!order.U03UsesPlayerPublisher) return;
        long serial = order.PendingWorkSerial.Value;
        // The developer's SKU owns the sales evidence. Publishing and recoupment follow the same
        // ledger as any other third-party release, with production already paid at the milestones.
        var terms = new FixF17PublishingQuote(order.Contractor, 0, 0, (float)order.SponsorRevenueShare, null);
        _devMgr.PublishedProjects.Add(new GameDevManager.PublishedProject {
            ContractSerial = ++_devMgr.PublishedGameCount, WorkSerial = serial, StudioName = order.Contractor,
            GameName = order.Title, Theme = order.Theme, Genre = order.Genre, ReleaseMonth = GameMonth,
            IsPublished = true, RoyaltyRate = terms.PublisherShare, Funding = FixF17PublishingAccount.Sign(terms)
        });
        _devMgr.IsPublisher = true;
    }
}
