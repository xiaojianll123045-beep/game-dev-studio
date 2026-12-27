using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

public enum OriginalDispositionKind { Assignment, Sequel, Port }

public sealed record OriginalDispositionRequest(string SourceId, OriginalDispositionKind Kind, string Recipient,
    string Title = null, IndustryStudioPlatform Target = null, string Contractor = null);

public sealed record OriginalDispositionQuote(OriginalDispositionRequest Request, string Owner, string CoOwner, double Price,
    OriginalProductOrder Order, int Month);

public sealed record OriginalDispositionConsent(OriginalDispositionQuote Quote, string Signer);

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<OriginalDispositionConsent> OriginalDispositionConsents { get; set; }
}

public partial class GameManager
{
    internal OriginalProductOrder[] ListOriginalProducts(string company) => !HasIndustryCampaign ? [] :
        (Industry.OriginalProductOrders ?? []).Where(r => r.RightsOwner == company || r.CoOwner == company ||
            r.Producer == company || r.Contractor == company).ToArray();

    internal string[] ListOriginalDispositionSigners(OriginalDispositionQuote quote) => !HasIndustryCampaign || quote == null ? [] :
        (Industry.OriginalDispositionConsents ?? []).Where(c => c.Quote == quote && c.Quote.Month == GameMonth).Select(c => c.Signer).ToArray();

    internal IndustryStudioPlatform[] ListOriginalPortTargets(string id)
    {
        if (!HasIndustryCampaign || FindOriginalProduct(id) is not { Delivered: true } source) return [];
        var model = source.Platform ?? source.PortTarget;
        return DesignTargets.Where(p => !p.Retired && !IndustryCommercialEdition(p.Blueprint)).Select(SignOwnTarget).Concat(RivalTargets())
            .Where(t => IndustryHardwareDesign.IsPlatform(t.Specification.Form) && ActualTargetLaunch(t) is int launched && launched <= GameMonth &&
                (t.Own || !Population.Archive.Exists(c => c.Name == t.Maker)))
            .Select(QuoteOriginalPlatform).Where(p => !SameOriginalModel(p, model)).Distinct().ToArray();
    }

    private static bool SameOriginalModel(IndustryStudioPlatform a, IndustryStudioPlatform b) => a != null && b != null &&
        a.ProductId == b.ProductId && (a.ProductId > 0 || a.Maker == b.Maker && a.Quarter == b.Quarter);

    private bool OriginalRightsEstate(string name) => Population.LegacyHistory.ContainsKey(name) || Population.Archive.Exists(c => c.Name == name);

    internal (OriginalDispositionQuote Quote, string Reason) PreviewOriginalDisposition(OriginalDispositionRequest request)
    {
        if (!HasIndustryCampaign || _gameOver || ModDecisionReadOnly || request == null ||
            !Enum.IsDefined(request.Kind) || !OriginalPartyEligible(request.Recipient) ||
            FindOriginalProduct(request.SourceId) is not { Delivered: true } source || source.Agreement == OriginalProductAgreement.LicensedPort)
            return (null, Loc.Tr("fix.f16.unavailable"));

        bool assignment = request.Kind == OriginalDispositionKind.Assignment;
        if ((!OriginalPartyEligible(source.RightsOwner) && !(assignment && OriginalRightsEstate(source.RightsOwner))) ||
            source.CoOwner != null && !OriginalPartyEligible(source.CoOwner) && !(assignment && OriginalRightsEstate(source.CoOwner)))
            return (null, Loc.Tr("fix.f16.unavailable"));

        if (assignment) {
            if (request.Title != null || request.Target != null || request.Contractor != null ||
                source.CoOwner == null && request.Recipient == source.RightsOwner) return (null, Loc.Tr("fix.f16.unavailable"));
            double stake = Math.Ceiling((source.SponsorCost + source.DeveloperCost) * F16Development.Value.AssignmentPriceShare);
            double price = source.CoOwner != null && request.Recipient != source.CoOwner && request.Recipient != source.RightsOwner ? 2 * stake : stake;
            var quote = new OriginalDispositionQuote(request, source.RightsOwner, source.CoOwner, price, null, GameMonth);
            return (quote, OriginalPartyCash(request.Recipient) >= price ? null : Loc.Tr("fix.f16.insufficient_cash"));
        }

        bool port = request.Kind == OriginalDispositionKind.Port;
        if (string.IsNullOrWhiteSpace(request.Title) ||
            source.ExclusiveMonths > 0 && GameMonth < (long)source.Closed.Value + source.ExclusiveMonths ||
            port && (request.Target == null ? source.Platform == null : !ListOriginalPortTargets(source.Id).Contains(request.Target)) ||
            !port && request.Target != null) return (null, Loc.Tr("fix.f16.unavailable"));

        string title = GameTitles.LimitName(request.Title.Trim());
        var competing = (Industry.OriginalProductOrders ?? []).Where(r => r.Closed == null || r.Delivered || r.Signed == GameMonth);
        if (competing.Any(r => r.SourceId == source.Id && (port ? r.Agreement == OriginalProductAgreement.LicensedPort &&
            (SameOriginalModel(r.PortTarget, request.Target) || r.PortTarget == null && request.Target == null) : r.Title == title)))
            return (null, Loc.Tr("fix.f16.unavailable"));

        bool playerSelfLicense = source.RightsOwner == RivalPlayer && request.Recipient == RivalPlayer;
        string contractor = playerSelfLicense ? request.Contractor : request.Recipient;
        string publisher = contractor == RivalPlayer ? source.RightsOwner : contractor;
        if (playerSelfLicense != (request.Contractor != null) || !OriginalPublisherEligible(publisher) ||
            !OriginalPublisherHasTitleSlot(publisher, title) || competing.Any(r => r.ReleasePublisher == publisher && r.Title == title))
            return (null, Loc.Tr("fix.f16.unavailable"));

        var rules = F16Development.Value;
        double work = port ? Math.Max(1, Math.Ceiling(rules.ProductManMonths * rules.PortWorkShare *
            (request.Target?.PortCost ?? IndustryTech.PortingCostMultiplier))) : rules.ProductManMonths;
        double total = Math.Ceiling(work * TechRoadmap.Balance.BudgetUnit);
        double sponsorCost = playerSelfLicense ? Math.Ceiling(total * rules.CommissionSponsorShare) : 0;
        int due = checked(GameMonth + FixF16Rules.ProjectMonths(work, rules.ProductTeam));
        var order = new OriginalProductOrder(source.RightsOwner, contractor, publisher, title, source.Genre, source.Theme,
            port ? OriginalProductAgreement.LicensedPort : OriginalProductAgreement.LicensedSequel, null, GameMonth, due,
            sponsorCost, total - sponsorCost, playerSelfLicense ? rules.CommissionSponsorShare : rules.DerivativeLicenseShare, 0, work, 0) {
                SourceId = source.Id, PortTarget = request.Target, AssignedOwner = port ? null : request.Recipient,
                CoLicensor = source.CoOwner, CoLicenseShare = source.CoOwner == null ? 0 : rules.DerivativeLicenseShare / 2
            };
        var offer = new OriginalDispositionQuote(request with { Title = title }, source.RightsOwner, source.CoOwner, 0, order, GameMonth);
        if (!OriginalCapacityAvailable(contractor, order.DeveloperWork)) return (offer, Loc.Tr("fix.f16.no_capacity"));
        double sponsorBudget = contractor == order.Sponsor ? total : sponsorCost;
        return (offer, OriginalPartyCash(order.Sponsor) >= sponsorBudget && OriginalPartyCash(contractor) >= order.DeveloperCost ?
            null : Loc.Tr("fix.f16.insufficient_cash"));
    }

    private static IEnumerable<string> OriginalDispositionParties(OriginalDispositionQuote quote) =>
        new[] { quote.Owner, quote.CoOwner, quote.Request.Recipient, quote.Request.Contractor }.Where(n => n != null).Distinct();

    internal bool SignOriginalDisposition(string actor, OriginalDispositionQuote signed) =>
        !_closingMonth && actor == RivalPlayer && ApplyOriginalDispositionSignature(actor, signed);

    internal bool AcceptAiOriginalDisposition(string actor, OriginalDispositionQuote signed) => HasIndustryCampaign && !_closingMonth &&
        actor != null && actor != RivalPlayer && AiAcceptsOriginalDisposition(actor, signed) && ApplyOriginalDispositionSignature(actor, signed);

    private bool AiAcceptsOriginalDisposition(string actor, OriginalDispositionQuote signed) => signed?.Request != null &&
        (OriginalRightsEstate(actor) && signed.Request.Kind == OriginalDispositionKind.Assignment && actor != signed.Request.Recipient ||
        OriginalPartyEligible(actor) && (signed.Request.Recipient != actor || signed.Price <= OriginalPartyCash(actor) * F16Development.Value.ProductCashRisk) &&
            (signed.Order?.Contractor != actor || signed.Order.DeveloperCost <= OriginalPartyCash(actor) * F16Development.Value.ProductCashRisk));

    private bool ApplyOriginalDispositionSignature(string actor, OriginalDispositionQuote signed)
    {
        if (signed?.Request == null || signed.Month != GameMonth || !OriginalDispositionParties(signed).Contains(actor)) return false;
        var (quote, reason) = PreviewOriginalDisposition(signed.Request);
        if (quote != signed || reason != null) return false;
        var signatures = Industry.OriginalDispositionConsents ??= [];
        if (signatures.Any(c => c.Quote == quote && c.Signer == actor)) return false;
        if (OriginalDispositionParties(quote).Any(p => p != actor && !signatures.Any(c => c.Quote == quote && c.Signer == p))) {
            signatures.Add(new(quote, actor));
            return true;
        }
        if (quote.Order != null) Industry.OriginalProductOrders.Add(quote.Order);
        else {
            var buyer = quote.Request.Recipient;
            if (!DipExpense(buyer, (float)quote.Price, "software", quote.Request.SourceId, StudioCashKind.Contract)) return false;
            var source = FindOriginalProduct(quote.Request.SourceId);
            var sellers = new[] { quote.Owner, quote.CoOwner }.Where(p => p != null && p != buyer).ToArray();
            foreach (var seller in sellers) CreditOriginalRights(seller, quote.Price / sellers.Length, source.Id, operating: false);
            Industry.OriginalProductOrders[Industry.OriginalProductOrders.IndexOf(source)] = source with { AssignedOwner = buyer };
        }
        signatures.RemoveAll(c => c.Quote == quote || quote.Order == null && c.Quote.Request.SourceId == quote.Request.SourceId);
        return true;
    }

    private void PlanAiOriginalDerivatives()
    {
        foreach (var source in (Industry.OriginalProductOrders ?? []).Where(r => r.Delivered && r.SourceId == null &&
            r.RightsOwner != RivalPlayer && r.CoOwner != RivalPlayer && (long)r.Closed.Value + F16Development.Value.DerivativePlanningAge <= GameMonth).ToArray()) {
            if (Industry.OriginalProductOrders.Any(r => r.SourceId == source.Id && (r.Closed == null || r.Delivered))) continue;
            var producer = PortResearchPartners().FirstOrDefault(s => s.Name == source.RightsOwner && PopulationPublishesGames(s.Name));
            if (producer == null) continue;
            var title = GameTitles.LimitName(source.Title + " 2");
            var (quote, reason) = PreviewOriginalDisposition(new(source.Id, OriginalDispositionKind.Sequel, producer.Name, title));
            if (reason != null || !OriginalDispositionParties(quote).All(p => AiAcceptsOriginalDisposition(p, quote))) continue;
            foreach (string actor in OriginalDispositionParties(quote)) ApplyOriginalDispositionSignature(actor, quote);
        }
    }
}
