using System;
using System.Linq;

public sealed record OriginalTakeoverQuote(OriginalProductOrder Order, OriginalProductContinuation Continuation,
    double ProducerCost, double ContractorCost, double ProducerWork, double ContractorWork, long Deadline, int Month);

public partial class GameManager
{
    private OriginalProductOrder FindOriginalProduct(string id) => Industry.OriginalProductOrders?.Find(r => r.Id == id);

    private bool OriginalPublisherEligible(string name) => name != RivalPlayer && OriginalPartyEligible(name) && PopulationPublishesGames(name);

    private bool OriginalPublisherHasTitleSlot(string publisher, string title) => RivalStudio(publisher) is {} studio &&
        !studio.Releases.Any(g => g.Name == title) && !_competitor.UpcomingReleases.Any(g => g.studio == studio && g.game.Name == title);

    private bool OriginalProductionEligible(OriginalProductOrder order) => (order.SponsorCost == 0 || OriginalPartyEligible(order.Producer)) &&
        OriginalPartyEligible(order.Contractor) && OriginalPublisherEligible(order.ReleasePublisher);

    private bool OriginalCanShip(OriginalProductOrder order) => (order.Platform ?? order.PortTarget) is not {} model ||
        OriginalTargetCanShip(model) && (order.Platform == null || !OriginalCommissionOpenAccess(model));

    private bool OriginalTargetCanShip(IndustryStudioPlatform model) => StudioSalesTarget(model) is {} target &&
        ActualTargetLaunch(target) is int launched && launched <= GameMonth &&
        (target.Own || !Population.Archive.Exists(c => c.Name == model.Maker));

    private bool OriginalCommissionOpenAccess(IndustryStudioPlatform model) => model.ProductId > 0 ? IndustryRivalAccessOrder : DipOpenAccess(model.Maker);

    private bool OriginalPartyExited(string name) => name != RivalPlayer &&
        (RivalStudio(name) is not { IsOperating: true } studio || ControlsCorporateStudio(studio) || FindRivalFirm(name)?.Parent is { Length: > 0 });

    private bool OriginalStepInAllowed(OriginalProductOrder order, string outgoing)
    {
        if (OriginalPartyExited(outgoing) || order.ReleasePublisher == outgoing && !PopulationPublishesGames(outgoing)) return true;
        if (GameMonth < order.TargetMonth) return false;
        bool producer = outgoing == order.Producer;
        double work = producer ? order.SponsorWork - order.SponsorProgress : order.DeveloperWork - order.DeveloperProgress;
        double cost = producer ? order.SponsorCost : order.DeveloperCost;
        return work > 0 && OriginalMonthlyWork(order, outgoing, Industry.OriginalProductOrders) <= 0 ||
            OriginalPartyCash(outgoing) < StageAmount(cost, order.Milestones + 1);
    }

    private static double AcceptedOriginalWork(double progress, double total, int milestones) =>
        Math.Min(progress, total * milestones / 3);

    internal (OriginalTakeoverQuote Quote, string Reason) PreviewOriginalTakeover(string actor, string id, string outgoing, string replacement)
    {
        if (!HasIndustryCampaign || _gameOver || ModDecisionReadOnly || string.IsNullOrEmpty(replacement) ||
            FindOriginalProduct(id) is not { Closed: null } order || GameMonth > order.Deadline(F16Development.Value.GraceMonths) ||
            actor == outgoing || actor != order.Producer && actor != order.Contractor || !OriginalPartyEligible(actor) ||
            outgoing != order.Producer && outgoing != order.Contractor || !OriginalStepInAllowed(order, outgoing) ||
            replacement == actor || replacement == outgoing || !OriginalPartyEligible(replacement) ||
            order.Platform != null && outgoing == order.Producer)
            return (null, Loc.Tr("fix.f16.unavailable"));

        string producer = outgoing == order.Producer ? replacement : order.Producer;
        string contractor = outgoing == order.Contractor ? replacement : order.Contractor;
        string publisher = contractor == RivalPlayer ? producer : contractor;
        if (!OriginalPublisherEligible(publisher) || !OriginalPublisherHasTitleSlot(publisher, order.Title) ||
            Industry.OriginalProductOrders.Any(r => r.Id != id && r.Closed == null && r.ReleasePublisher == publisher && r.Title == order.Title))
            return (null, Loc.Tr("fix.f16.unavailable"));

        double producerWork = order.SponsorWork - (outgoing == order.Producer ?
            AcceptedOriginalWork(order.SponsorProgress, order.SponsorWork, order.Milestones) : order.SponsorProgress);
        double contractorWork = order.DeveloperWork - (outgoing == order.Contractor ?
            AcceptedOriginalWork(order.DeveloperProgress, order.DeveloperWork, order.Milestones) : order.DeveloperProgress);
        var continuation = new OriginalProductContinuation(producer, contractor, publisher, GameMonth);
        var quote = new OriginalTakeoverQuote(order, continuation,
            Math.Floor(order.SponsorCost) - Math.Floor(order.SponsorCost * order.Milestones / 3),
            Math.Floor(order.DeveloperCost) - Math.Floor(order.DeveloperCost * order.Milestones / 3),
            producerWork, contractorWork, Math.Max(order.TargetMonth, GameMonth) + (long)F16Development.Value.GraceMonths, GameMonth);
        if (!OriginalCapacityAvailable(replacement, outgoing == order.Producer ? producerWork : contractorWork))
            return (quote, Loc.Tr("fix.f16.no_capacity"));
        return (quote, OriginalPartyCash(producer) >= quote.ProducerCost && OriginalPartyCash(contractor) >= quote.ContractorCost ?
            null : Loc.Tr("fix.f16.insufficient_cash"));
    }

    internal bool TakeOverOriginalProduct(string actor, string outgoing, OriginalTakeoverQuote signed) =>
        !_closingMonth && signed is { Order: not null, Continuation: not null } &&
        (actor == RivalPlayer || signed.Continuation.Producer == RivalPlayer || signed.Continuation.Contractor == RivalPlayer) &&
        ApplyOriginalTakeover(actor, outgoing, signed);

    private bool ApplyOriginalTakeover(string actor, string outgoing, OriginalTakeoverQuote signed)
    {
        if (signed is not { Order: not null, Continuation: not null } || signed.Month != GameMonth) return false;
        string replacement = outgoing == signed.Order.Producer ? signed.Continuation.Producer : signed.Continuation.Contractor;
        var (quote, reason) = PreviewOriginalTakeover(actor, signed.Order.Id, outgoing, replacement);
        if (quote != signed || reason != null) return false;
        var orders = Industry.OriginalProductOrders;
        int index = orders.IndexOf(quote.Order);
        var order = quote.Order;
        orders[index] = order with {
            Continuation = quote.Continuation,
            PendingWorkSerial = quote.Continuation.Publisher == order.ReleasePublisher ? order.PendingWorkSerial : null,
            SponsorProgress = outgoing == order.Producer ? AcceptedOriginalWork(order.SponsorProgress, order.SponsorWork, order.Milestones) : order.SponsorProgress,
            DeveloperProgress = outgoing == order.Contractor ? AcceptedOriginalWork(order.DeveloperProgress, order.DeveloperWork, order.Milestones) : order.DeveloperProgress
        };
        return true;
    }

    private void TryAiOriginalTakeover(OriginalProductOrder order)
    {
        if (order.Producer == RivalPlayer || order.Contractor == RivalPlayer) return;
        string outgoing = OriginalStepInAllowed(order, order.Contractor) ? order.Contractor :
            OriginalStepInAllowed(order, order.Producer) ? order.Producer : null;
        if (outgoing == null) return;
        string actor = outgoing == order.Producer ? order.Contractor : order.Producer;
        foreach (var studio in PortResearchPartners()) {
            var (quote, reason) = PreviewOriginalTakeover(actor, order.Id, outgoing, studio.Name);
            if (reason == null && ApplyOriginalTakeover(actor, outgoing, quote)) break;
        }
    }
}
