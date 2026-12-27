#if DEBUG
using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

public partial class GameManager
{
    internal void VerifyDmSurveyInterviewConsentRegression()
    {
        const string contractId = "interview-consent-regression";
        const string supplier = "interview-supplier";
        const string metric = "dm.survey.metric.demand";
        const string reportId = "interview-historical-report";
        string buyer = PlayerTechCompany;
        var authorization = new DmBusinessInterview(contractId, buyer, supplier, metric, 6);
        var terms = new DmSurveyTerms(new(metric, ["USA"]), DmSurveyMethod.Convenience, 0, 6, 0, 6, 7, 8, 6, 1, 1, 1, 1, 0);
        var observation = new DmSurveySample("buyer/software", DmBusinessInterviewConsent.Source, "buyer", "USA", metric, 0, 0, true,
            DmSurveyMethod.Convenience, "authorized_procurement_buyers", "consenting_signed_buyer", Category: "Software",
            Platform: "Computer", Audience: "organization", AuthorizedCompany: supplier, AuthorizedContract: contractId);
        var view = DmSurveySampling.Summarize(reportId, terms, [observation], 0);
        var fixture = new DmCoreState();
        fixture.Survey.Contracts.Add(contractId, new() {
            Id = contractId, Buyer = buyer, Supplier = supplier, Status = DmSurveyContractStatus.Signed,
            BuyerConfirmed = true, SupplierConfirmed = true,
            Periods = [new() { Terms = terms, Status = DmSurveyPeriodStatus.Sampling, Samples = [observation] }]
        });
        fixture.Survey.RecentSamples.AddRange([observation, observation with { EconomyId = "CAN" },
            observation with { AuthorizedCompany = "other-supplier" }]);
        fixture.Survey.Reports.Add(reportId, new(view, supplier, false, false, true, [observation]));
        fixture.Survey.Grants.Add(new(reportId, buyer, ["research"], 0, null, false, contractId));

        var original = Kernel.DynamicMarket;
        try
        {
            var withoutAuthorization = ReadLegacy(fixture);
            Kernel.DynamicMarket = withoutAuthorization;
            Check(!DmSurveySampleConsent(withoutAuthorization.Survey.Reports[reportId].Samples.Single()) && !CanRead(),
                "A legacy report lacking authorization became readable");
            DmBusinessInterviewConsent.Authorize(withoutAuthorization.Business, authorization, 1);
            Check(!CanRead(), "A new authorization adopted an unbound legacy report");

            fixture.Business.Interviews.Add(contractId, authorization);
            Kernel.DynamicMarket = ReadLegacy(fixture);
            var bound = DynamicMarket.Survey.Reports[reportId].Samples.Single();
            Check(bound.InterviewAuthorization.HasValue && CanRead() &&
                !GetDmSurveyReportsFor(buyer, "sales", 0).Any(r => r.Id == reportId) &&
                DynamicMarket.Survey.Contracts[contractId].Periods[0].Samples.Single() == bound &&
                DynamicMarket.Survey.RecentSamples[0] == bound &&
                DynamicMarket.Survey.RecentSamples.Skip(1).All(s => !DmSurveySampleConsent(s)),
                "Legacy evidence was lost, over-granted, or bound inconsistently");
            Check(DynamicMarket.Survey.Reports[reportId].View.PublishedMonth == 0 &&
                DynamicMarket.Survey.Reports[reportId].View.Estimate == view.Estimate, "Migration changed the frozen report");

            Kernel.DynamicMarket = RoundTrip(DynamicMarket);
            Check(CanRead() && DynamicMarket.Survey.Reports[reportId].Samples.Single() == bound,
                "Reading a second save changed the existing authorization");
            Check(DmBusinessInterviewConsent.Revoke(DynamicMarket.Business, contractId, 2) && !CanRead(),
                "Revoked evidence remained readable at its historical month");
            Kernel.DynamicMarket = RoundTrip(DynamicMarket);
            DmBusinessInterviewConsent.Authorize(DynamicMarket.Business, authorization, 2);
            long newId = DynamicMarket.Business.Interviews[contractId].Authorization.Value;
            Check(newId != bound.InterviewAuthorization && !CanRead() &&
                DynamicMarket.Survey.Contracts[contractId].Periods[0].Samples.All(s => !DmSurveySampleConsent(s)),
                "Same-month reauthorization restored in-progress or archived evidence");
            Check(!DmSurveySampleConsent(observation with { InterviewAuthorization = newId }) &&
                DmSurveySampleConsent(observation with { InterviewAuthorization = newId, ObservedMonth = 2, VisibleMonth = 2 }),
                "The replacement permission did not respect its effective month");
            var contract = DynamicMarket.Survey.Contracts[contractId];
            DmSurveyWorkPeriod(contract, contract.Periods[0], [], new(), 2, 0);
            Check(contract.Periods[0].Samples.Count == 0, "Monthly work retained a revoked observation");
            Kernel.DynamicMarket = RoundTrip(DynamicMarket);
            Check(!CanRead() && DynamicMarket.Business.InterviewAuthorizations[bound.InterviewAuthorization.Value].RevokedMonth == 2,
                "Revocation or historical access changed after saving the replacement permission");
            var sameMonth = observation with { InterviewAuthorization = newId, ObservedMonth = 2, VisibleMonth = 2 };
            DmBusinessInterviewConsent.Authorize(DynamicMarket.Business, authorization, 2);
            Check(DynamicMarket.Business.Interviews[contractId].Authorization == newId && DmSurveySampleConsent(sameMonth),
                "Repeating an active authorization changed its identity");
            Check(DmBusinessInterviewConsent.Revoke(DynamicMarket.Business, contractId, 2), "Same-month revocation failed");
            DmBusinessInterviewConsent.Authorize(DynamicMarket.Business, authorization, 2);
            Check(!DmSurveySampleConsent(sameMonth) && !CanRead(), "Reauthorization matched an earlier sample from the same month");
        }
        finally { Kernel.DynamicMarket = original; }

        bool CanRead() => GetDmSurveyReportsFor(buyer, "research", 0).Any(r => r.Id == reportId);
        static DmCoreState ReadLegacy(DmCoreState state)
        {
            var json = JsonSerializer.SerializeToNode(state, new JsonSerializerOptions
                { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull }).AsObject();
            var business = json[nameof(DmCoreState.Business)].AsObject();
            business.Remove(nameof(DmBusinessState.InterviewAuthorizations));
            business.Remove(nameof(DmBusinessState.InterviewAuthorizationSequence));
            return json.Deserialize<DmCoreState>();
        }

        static DmCoreState RoundTrip(DmCoreState state) => JsonSerializer.Deserialize<DmCoreState>(JsonSerializer.Serialize(state));
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
#endif
