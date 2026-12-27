using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

public sealed record DmBusinessInterview(string ContractId, string BuyerId, string RecipientId, string Metric, int ThroughMonth,
    long? Authorization = null, int? FromMonth = null, int? RevokedMonth = null);

public partial class GameManager
{
    // Player-owned procurement evidence may be released to one signed survey provider and one question.
    internal bool DmBusinessAuthorizeInterview(string contractId, string metric, int throughMonth)
    {
        if (!HasIndustryCampaign || _closingMonth || ModDecisionReadOnly || _gameOver || string.IsNullOrEmpty(contractId) ||
            metric is not ("dm.survey.metric.service" or "dm.survey.metric.demand") || throughMonth < GameMonth ||
            !DynamicMarket.Survey.Contracts.TryGetValue(contractId, out var contract) || contract.Buyer != PlayerTechCompany ||
            contract.Status != DmSurveyContractStatus.Signed || !contract.BuyerConfirmed || !contract.SupplierConfirmed ||
            !contract.Periods.Any(period => !period.Terminal && period.Terms.Scope.Metric == metric &&
                period.Terms.Method == DmSurveyMethod.Convenience && throughMonth <= period.Terms.ObserveThrough)) return false;
        DmBusinessInterviewConsent.Authorize(DynamicMarket.Business,
            new(contractId, PlayerTechCompany, contract.Supplier, metric, throughMonth), GameMonth);
        return true;
    }

    internal bool DmBusinessRevokeInterview(string contractId) => HasIndustryCampaign && !_closingMonth && !ModDecisionReadOnly &&
        !_gameOver && !string.IsNullOrEmpty(contractId) &&
        DynamicMarket.Survey.Contracts.TryGetValue(contractId, out var contract) && contract.Buyer == PlayerTechCompany &&
        DmBusinessInterviewConsent.Revoke(DynamicMarket.Business, contractId, GameMonth);

    private void DmBusinessSample(DmBusinessState state, DmBusinessLicense row, int month, string metric, bool positive)
    {
        if (state.Interviews.Count == 0) return;
        string measure = "dm.survey.metric." + metric;
        foreach (var consent in state.Interviews.Values.OrderBy(value => value.ContractId, StringComparer.Ordinal))
        {
            if (consent.Metric != measure || consent.BuyerId != row.BuyerId || !DmBusinessInterviewConsent.Covers(consent, month) ||
                !DynamicMarket.Survey.Contracts.TryGetValue(consent.ContractId, out var contract) ||
                contract.Status != DmSurveyContractStatus.Signed || contract.Buyer != consent.BuyerId ||
                contract.Supplier != consent.RecipientId) continue;
            string cluster = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"dm-business|{DynamicMarketMonth.Seed}|{consent.ContractId}|{row.BuyerId}")));
            var sample = new DmSurveySample($"{cluster}/{row.Quote.Category}", DmBusinessInterviewConsent.Source,
                cluster, row.Quote.EconomyId, measure, month, month, positive, DmSurveyMethod.Convenience,
                "authorized_procurement_buyers", "consenting_signed_buyer", Category: row.Quote.Category, Platform: "Computer",
                Audience: "organization", AuthorizedCompany: consent.RecipientId, MayPublish: false, AuthorizedContract: consent.ContractId,
                InterviewAuthorization: consent.Authorization);
            if (contract.Periods.Any(period => !period.Terminal && DmSurveySampling.Matches(period.Terms, sample)))
                DynamicMarketMonth.PermittedSurveySamples.Add(sample);
        }
    }
}
