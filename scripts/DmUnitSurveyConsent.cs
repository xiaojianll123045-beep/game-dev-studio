using System;
using System.Collections.Generic;
using System.Linq;

public sealed record DmUnitSurveyResponse(string EvidenceId, string ContractId, int Period, int Version,
    string Recipient, string Metric, string EconomyId, int Month, string Subject, bool Positive, bool Revoked = false,
    string HouseholdSource = null, long HouseholdSlot = -1, string Region = null, string VendorId = null,
    string Product = null, string Currency = null, int? RevokedMonth = null, int InvitationAttempt = 0,
    bool ConsentOnly = false);

internal static class DmUnitSurveyConsent
{
    internal const string Source = "dm.survey.channel.checkout_followup";
    private const string SourcePrefix = Source + "/";

    internal static string DisplaySource(DmSurveySample sample) => IsCheckoutSample(sample) ? Source : sample.SourceId;

    // Game-owned household behavior. The sponsor cannot select replies or adjust this policy.
    // The reply stream has no access to the selected shopping outcome.
    internal static DmUnitSurveyReply Reply(ulong seed, string wave, DmUnitSurveyHousehold household)
    {
        int draw = DmUnitSurveySampling.Stream(seed, "checkout-household-reply", wave, household).Next(100);
        return draw < 25 ? DmUnitSurveyReply.Silent : draw < 50 ? DmUnitSurveyReply.Refused : DmUnitSurveyReply.Agreed;
    }

    internal static DmSurveySample ToSample(DmUnitSurveyResponse response) => new(response.Subject,
        SourcePrefix + response.EvidenceId, null, response.EconomyId, response.Metric, response.Month, response.Month,
        response.Positive, DmSurveyMethod.Convenience, DmUnitSurveyClassification.Frame, DmUnitSurveyClassification.Eligibility,
        Category: DmUnitSurveyClassification.Category, Platform: nameof(Platform.PC), Audience: "household",
        AuthorizedCompany: response.Recipient, AuthorizedContract: response.ContractId);

    internal static bool IsCheckoutSample(DmSurveySample sample) => sample != null &&
        (DmUnitSurveyClassification.IsMetric(sample.Metric) || sample.Frame == DmUnitSurveyClassification.Frame ||
         sample.SourceId?.StartsWith(SourcePrefix, StringComparison.Ordinal) == true);

    internal static bool Allows(DmSurveySample sample, IReadOnlyDictionary<string, DmUnitSurveyResponse> responses) =>
        sample?.SourceId?.StartsWith(SourcePrefix, StringComparison.Ordinal) == true &&
        responses.TryGetValue(sample.SourceId[SourcePrefix.Length..], out var response) &&
        response is { Revoked: false, RevokedMonth: null, ConsentOnly: false } && ToSample(response) == sample;

    // The trusted channel may submit a new voluntary consent. Earlier answers still occupy the period sample slot.
    internal static DmSurveySample[] Record(DmSurveyState state, IReadOnlyList<DmUnitSurveyResponse> responses, bool voluntary = false)
    {
        var captured = state.CheckoutResponses.Values.Select(RespondentKey).ToHashSet();
        var withdrawn = state.CheckoutResponses.Values.Where(r => r.Revoked)
            .Select(r => new DmUnitSurveyHousehold(r.HouseholdSource, r.HouseholdSlot)).ToHashSet();
        var issued = state.CheckoutResponses.Values.Select(InvitationKey).ToHashSet();
        var samples = new List<DmSurveySample>(responses.Count);
        foreach (var response in responses)
        {
            bool alreadyAnswered = captured.Contains(RespondentKey(response));
            if (issued.Contains(InvitationKey(response)) || !voluntary && (alreadyAnswered ||
                withdrawn.Contains(new(response.HouseholdSource, response.HouseholdSlot)))) continue;
            captured.Add(RespondentKey(response));
            issued.Add(InvitationKey(response));
            long next = checked(state.CheckoutResponseSequence + 1);
            string id = FormattableString.Invariant($"{next}");
            // Only internal records carry these sequence-based identities. Report DTOs show the fixed channel name.
            var authorized = response with { EvidenceId = id, Subject = "checkout/" + id, ConsentOnly = alreadyAnswered };
            state.CheckoutResponses.Add(id, authorized);
            state.CheckoutResponseSequence = next;
            if (!authorized.ConsentOnly) samples.Add(ToSample(authorized));
        }
        return samples.ToArray();
    }

    private static (string Contract, int Period, string Metric, string Source, long Slot) RespondentKey(DmUnitSurveyResponse r) =>
        (r.ContractId, r.Period, r.Metric, r.HouseholdSource, r.HouseholdSlot);

    private static (string Contract, int Period, int Version, int Month, string Source, long Slot, int Attempt) InvitationKey(DmUnitSurveyResponse r) =>
        (r.ContractId, r.Period, r.Version, r.Month, r.HouseholdSource, r.HouseholdSlot, r.InvitationAttempt);

    internal static bool MatchesPeriod(DmSurveyState state, DmSurveySample sample, DmSurveyContract contract, DmSurveyPeriod period) =>
        sample.SourceId?.StartsWith(SourcePrefix, StringComparison.Ordinal) == true &&
        state.CheckoutResponses.TryGetValue(sample.SourceId[SourcePrefix.Length..], out var response) &&
        response.ContractId == contract.Id && response.Recipient == contract.Supplier &&
        response.Period == period.Index && response.Version == period.Version;

    // Trusted household-channel entry point. Company sessions do not act for household slots.
    internal static bool Revoke(DmSurveyState state, DmUnitSurveyHousehold household, string evidenceId, int month)
    {
        if (evidenceId == null || !state.CheckoutResponses.TryGetValue(evidenceId, out var response) || response.Revoked ||
            response.HouseholdSource != household.Source || response.HouseholdSlot != household.Slot || month < response.Month) return false;
        state.CheckoutResponses[evidenceId] = response with { Revoked = true, RevokedMonth = month };
        return true;
    }

    internal static void ApplyWithdrawals(DmSurveyState state, int month, ulong seed)
    {
        // Let the game-owned channel simulate a household changing its mind at the next wave.
        foreach (var response in state.CheckoutResponses.Values.Where(r => !r.Revoked && r.Month == month - 1).ToArray())
        {
            var household = new DmUnitSurveyHousehold(response.HouseholdSource, response.HouseholdSlot);
            var wave = DmUnitSurveySampling.Key(response.ContractId, FormattableString.Invariant($"{response.Period}/{response.Version}/{month}"));
            if (DmUnitSurveySampling.Stream(seed, "checkout-household-withdrawal", wave, household).Next(100) == 0)
                Revoke(state, household, response.EvidenceId, month);
        }
    }

    internal static bool Valid(DmSurveyState state) => state.CheckoutResponseSequence >= 0 && state.CheckoutResponses != null &&
        state.CheckoutResponses.All(pair => pair.Value is { } r && pair.Key == r.EvidenceId &&
            long.TryParse(pair.Key, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long id) &&
            id > 0 && id <= state.CheckoutResponseSequence && r.Subject == "checkout/" + pair.Key &&
            state.Contracts.TryGetValue(r.ContractId ?? "", out var contract) && contract.Supplier == r.Recipient &&
            r.Period >= 0 && r.Period < contract.Periods.Count && r.Version > 0 && r.Version <= contract.Periods[r.Period].Version &&
            DmUnitSurveyClassification.IsMetric(r.Metric) && r.Month >= 0 && r.HouseholdSlot >= 0 && r.InvitationAttempt >= 0 &&
            DmSurveySampling.Text(r.HouseholdSource) && DmSurveySampling.Text(r.EconomyId) && DmSurveySampling.Text(r.Region) &&
            DmSurveySampling.Text(r.VendorId) && DmSurveySampling.Text(r.Product) && DmSurveySampling.Text(r.Currency) &&
            (r.Revoked ? r.RevokedMonth.HasValue && r.RevokedMonth >= r.Month : r.RevokedMonth == null)) &&
        state.CheckoutResponses.Values.Select(InvitationKey).Distinct().Count() == state.CheckoutResponses.Count &&
        state.CheckoutResponses.Values.Where(r => !r.ConsentOnly).GroupBy(RespondentKey).All(g => g.Count() == 1);

    internal static bool CanCollect(DmSurveyContract contract, DmSurveyPeriod period, int month, string recipient, string economy) =>
        contract is { Status: DmSurveyContractStatus.Signed, BuyerConfirmed: true, SupplierConfirmed: true } &&
        contract.Supplier == recipient && !string.IsNullOrWhiteSpace(recipient) && contract.Buyer != recipient &&
        (period.Index == 0 || period.Index > 0 && period.Index < contract.Periods.Count &&
            contract.Periods[period.Index - 1].Status == DmSurveyPeriodStatus.Accepted) &&
        period is { Terminal: false, Status: not (DmSurveyPeriodStatus.Delivered or DmSurveyPeriodStatus.Disputed) } &&
        period.Escrow > 0 && DmUnitSurveyClassification.Supports(period.Terms) &&
        month >= period.Terms.StartMonth && month >= period.Terms.ObserveFrom && month <= period.Terms.ObserveThrough &&
        period.Terms.Scope.Economies.Contains(economy, StringComparer.Ordinal);
}
