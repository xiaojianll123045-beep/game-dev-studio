using System;
using System.Collections.Generic;
using System.Linq;

// Issued by a trusted household channel, scoped to one shopping episode and one question.
internal sealed record DmUnitSurveyOptIn(string ContractId, int Period, int Version, string Recipient, string Metric,
    int Month, string Economy, string Region, string Product, string Currency, string HouseholdSource, long HouseholdSlot,
    string VendorId = null);

internal readonly record struct DmUnitSurveyMarketEvent(DmUnitMarketQuote Quote, DmUnitMarketOutcome Outcome,
    DmCountryHouseholdSpan Households, int Month = -1);

internal static class DmUnitSurveyCollection
{
    internal static (DmUnitSurveyResponse[] Responses, int Invited, int Refused, int Silent, DmUnitSurveyContact[] Contacts) Invite(
        IReadOnlyList<DmUnitSurveyMarketEvent> events, DmSurveyContract contract, DmSurveyPeriod period,
        int month, ulong seed, int limit, int skip = 0, IEnumerable<DmUnitSurveyHousehold> excluded = null)
    {
        if (limit <= 0 || month < 0 || events == null || contract?.Periods == null || period == null || period.Index < 0 ||
            period.Index >= contract.Periods.Count || !ReferenceEquals(contract.Periods[period.Index], period) ||
            !DmUnitSurveyClassification.Supports(period.Terms)) return ([], 0, 0, 0, []);
        var eligible = events.Where(row => row.Month == month && row.Quote is { } quote &&
            row.Households is { Start: >= 0, Count: > 0 } span && span.Start <= long.MaxValue - span.Count &&
            DmSurveySampling.Text(span.SourceId) && DmSurveySampling.Text(quote.VendorId) &&
            DmSurveySampling.Text(quote.ProductId) && DmSurveySampling.Text(quote.Currency) &&
            quote.EconomyId != null && quote.Region != null && EconomicRegionCatalog.CanonicalEconomy(quote.EconomyId) == quote.EconomyId &&
            EconomicRegionCatalog.ForEconomy(quote.EconomyId) == quote.Region && Enum.IsDefined(row.Outcome) &&
            DmUnitSurveyConsent.CanCollect(contract, period, month, contract.Supplier, quote.EconomyId)).ToArray();
        if (eligible.Length == 0) return ([], 0, 0, 0, []);
        string wave = DmUnitSurveySampling.Key(contract.Id, contract.Supplier, period.Terms.Scope.Metric,
            FormattableString.Invariant($"{period.Index}/{period.Version}/{month}"));
        var households = DmUnitSurveySampling.Draw(eligible, seed, wave, skip, limit, excluded);
        var options = DmUnitSurveySampling.Match(eligible, households);
        var responses = new List<DmUnitSurveyResponse>(households.Length);
        var contacts = new List<DmUnitSurveyContact>(households.Length);
        int refused = 0, silent = 0;
        foreach (var household in households)
        {
            var choices = options[household];
            var row = choices[DmUnitSurveySampling.Stream(seed, "checkout-household-sku", wave, household).Next(choices.Length)];
            var reply = DmUnitSurveyConsent.Reply(seed, wave, household);
            contacts.Add(new(contract.Id, period.Index, period.Terms.Scope.Metric, month, household.Source, household.Slot, reply));
            if (reply == DmUnitSurveyReply.Silent) { silent++; continue; }
            if (reply == DmUnitSurveyReply.Refused) { refused++; continue; }
            var quote = row.Quote;
            var optIn = new DmUnitSurveyOptIn(contract.Id, period.Index, period.Version, contract.Supplier, period.Terms.Scope.Metric,
                month, quote.EconomyId, quote.Region, quote.ProductId, quote.Currency, household.Source, household.Slot, quote.VendorId);
            if (Collect(optIn, contract, month, [row]) is { } response) responses.Add(response);
        }
        return (responses.ToArray(), contacts.Count, refused, silent, contacts.ToArray());
    }

    private static DmUnitSurveyResponse Collect(DmUnitSurveyOptIn optIn, DmSurveyContract contract,
        int month, IEnumerable<DmUnitSurveyMarketEvent> events)
    {
        if (optIn == null || contract == null || contract.Id != optIn.ContractId || month != optIn.Month ||
            optIn.Period < 0 || optIn.Period >= contract.Periods.Count || optIn.HouseholdSlot < 0 ||
            !DmSurveySampling.Text(optIn.HouseholdSource) || !DmSurveySampling.Text(optIn.Product) ||
            !DmSurveySampling.Text(optIn.Currency) || !DmSurveySampling.Text(optIn.VendorId) || optIn.Economy == null ||
            EconomicRegionCatalog.CanonicalEconomy(optIn.Economy) != optIn.Economy ||
            optIn.Region == null || EconomicRegionCatalog.ForEconomy(optIn.Economy) != optIn.Region) return null;
        var period = contract.Periods[optIn.Period];
        if (period.Index != optIn.Period || period.Version != optIn.Version ||
            !DmUnitSurveyConsent.CanCollect(contract, period, month, optIn.Recipient, optIn.Economy) ||
            period.Terms.Scope.Metric != optIn.Metric) return null;

        DmUnitMarketOutcome? observed = null;
        foreach (var row in events)
        {
            var quote = row.Quote;
            var span = row.Households;
            if (row.Month != month || quote == null || span == null || quote.EconomyId != optIn.Economy ||
                quote.VendorId != optIn.VendorId ||
                quote.Region != optIn.Region || quote.ProductId != optIn.Product || quote.Currency != optIn.Currency ||
                span.SourceId != optIn.HouseholdSource || optIn.HouseholdSlot < span.Start || optIn.HouseholdSlot >= span.End) continue;
            observed = DmUnitSurveyClassification.Prefer(observed, row.Outcome);
            if (observed == DmUnitMarketOutcome.Purchased) break;
        }
        if (DmUnitSurveyClassification.Answer(optIn.Metric, observed) is not bool positive) return null;
        return new(null, contract.Id, period.Index, period.Version, optIn.Recipient, optIn.Metric, optIn.Economy,
            month, null, positive, HouseholdSource: optIn.HouseholdSource, HouseholdSlot: optIn.HouseholdSlot,
            Region: optIn.Region, VendorId: optIn.VendorId, Product: optIn.Product, Currency: optIn.Currency);
    }
}
