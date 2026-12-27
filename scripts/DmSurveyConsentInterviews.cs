using System;
using System.Collections.Generic;
using System.Linq;

internal static class DmBusinessInterviewConsent
{
    internal const string Source = "authorized_procurement_interview";

    internal static bool Covers(DmBusinessInterview consent, int month) => consent.Authorization.HasValue &&
        consent.RevokedMonth == null && (consent.FromMonth == null || month >= consent.FromMonth) && month <= consent.ThroughMonth;

    internal static void Authorize(DmBusinessState state, DmBusinessInterview terms, int month)
    {
        if (state.Interviews.TryGetValue(terms.ContractId, out var existing) && Covers(existing, month) &&
            MatchesTerms(existing, terms) && existing.ThroughMonth == terms.ThroughMonth) return;

        // A contract has one collection permission at a time. Previously authorized evidence
        // keeps its own permission until that permission is revoked explicitly.
        Add(state, terms with { FromMonth = month });
    }

    private static void Add(DmBusinessState state, DmBusinessInterview terms)
    {
        long id = checked(state.InterviewAuthorizationSequence + 1);
        var authorization = terms with { Authorization = id };
        state.InterviewAuthorizations.Add(id, authorization);
        state.Interviews[terms.ContractId] = authorization;
        state.InterviewAuthorizationSequence = id;
    }

    internal static bool Revoke(DmBusinessState state, string contractId, int month)
    {
        bool removed = state.Interviews.Remove(contractId);
        var active = state.InterviewAuthorizations.Values.Where(a => a.ContractId == contractId && a.RevokedMonth == null).ToArray();
        foreach (var authorization in active)
            state.InterviewAuthorizations[authorization.Authorization.Value] = authorization with { RevokedMonth = month };
        return removed || active.Length > 0;
    }

    private static bool MatchesTerms(DmBusinessInterview a, DmBusinessInterview b) =>
        a.ContractId == b.ContractId && a.BuyerId == b.BuyerId && a.RecipientId == b.RecipientId && a.Metric == b.Metric;

    private static bool IsInterview(DmSurveySample sample) => sample.SourceId == Source &&
        sample.Frame == "authorized_procurement_buyers" && sample.Eligibility == "consenting_signed_buyer" &&
        sample.Audience == "organization" && sample.Platform == "Computer" &&
        sample.Method == DmSurveyMethod.Convenience && !sample.MayPublish;

    private static bool MatchesSample(DmBusinessInterview authorization, DmSurveySample sample) =>
        IsInterview(sample) && authorization.ContractId == sample.AuthorizedContract &&
        authorization.RecipientId == sample.AuthorizedCompany && authorization.Metric == sample.Metric &&
        sample.ObservedMonth >= 0 && sample.ObservedMonth <= authorization.ThroughMonth;

    internal static bool Allows(DmBusinessState state, DmSurveySample sample)
    {
        if (sample == null) return false;
        if (sample.InterviewAuthorization is not long id)
            return sample.SourceId != Source && sample.AuthorizedContract == null;
        return state.InterviewAuthorizations.TryGetValue(id, out var authorization) &&
            Covers(authorization, sample.ObservedMonth) && MatchesSample(authorization, sample);
    }

    internal static void MigrateLegacy(DmBusinessState business, DmSurveyState survey)
    {
        var legacy = business.Interviews.Values.Where(a => a.Authorization == null)
            .OrderBy(a => a.ContractId, StringComparer.Ordinal).ToArray();
        if (legacy.Length == 0) return;
        var migrated = new Dictionary<string, (DmBusinessInterview Authorization, DmSurveyContract Contract)>(StringComparer.Ordinal);
        foreach (var authorization in legacy)
        {
            if (!survey.Contracts.TryGetValue(authorization.ContractId, out var contract) ||
                !DmSurveySampling.Text(authorization.BuyerId) || contract.Buyer != authorization.BuyerId ||
                contract.Supplier != authorization.RecipientId ||
                !contract.BuyerConfirmed || !contract.SupplierConfirmed ||
                contract.Status is not (DmSurveyContractStatus.Signed or DmSurveyContractStatus.Closed))
            {
                business.Interviews.Remove(authorization.ContractId);
                continue;
            }
            // Old saves have no lower bound. Bind only samples supported by the saved agreement.
            Add(business, authorization);
            migrated.Add(contract.Id, (business.Interviews[contract.Id], contract));
        }

        DmSurveySample Bind(DmSurveySample sample)
        {
            if (sample?.AuthorizedContract == null || sample.InterviewAuthorization.HasValue ||
                !migrated.TryGetValue(sample.AuthorizedContract, out var evidence) || !MatchesSample(evidence.Authorization, sample)) return sample;
            bool matches = evidence.Contract.Periods.Any(p => p.Terms.Scope != null && DmSurveySampling.Matches(p.Terms, sample) ||
                p.History.Any(v => v?.Terms?.Scope != null && DmSurveySampling.Matches(v.Terms, sample)));
            return matches ? sample with { InterviewAuthorization = evidence.Authorization.Authorization } : sample;
        }

        survey.RecentSamples = survey.RecentSamples.ConvertAll(Bind);
        foreach (var department in survey.Departments.Values) department.InternalSamples = department.InternalSamples.ConvertAll(Bind);
        foreach (var contract in survey.Contracts.Values)
            foreach (var period in contract.Periods) period.Samples = period.Samples.ConvertAll(Bind);
        foreach (var (id, report) in survey.Reports.ToArray())
            survey.Reports[id] = report with { Samples = Array.ConvertAll(report.Samples, Bind) };
    }
}
