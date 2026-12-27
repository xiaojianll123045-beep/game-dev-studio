using System;

internal static class DmUnitSurveyClassification
{
    internal const string Purchased = "dm.survey.metric.hardware_purchased";
    internal const string PaymentBlocked = "dm.survey.metric.hardware_payment_blocked";
    internal const string Stockout = "dm.survey.metric.hardware_stockout";
    internal const string Category = "hardware";
    internal const string Frame = "dm.survey.frame.checkout_followup";
    internal const string Eligibility = "dm.survey.eligibility.consenting_checkout_households";

    internal static bool IsMetric(string metric) => metric is Purchased or PaymentBlocked or Stockout;

    internal static bool Supports(DmSurveyTerms terms) => terms?.Scope != null &&
        IsMetric(terms.Scope.Metric) && terms.Method == DmSurveyMethod.Convenience &&
        terms.Scope.Platform is null or nameof(Platform.PC) && terms.Scope.Category is null or Category &&
        terms.Scope.Audience is null or "household";

    // Terminal outcome for the same product, market and currency within one delivery window.
    internal static DmUnitMarketOutcome? Prefer(DmUnitMarketOutcome? existing, DmUnitMarketOutcome next) => next switch
    {
        DmUnitMarketOutcome.Purchased => next,
        DmUnitMarketOutcome.Stockout when existing != DmUnitMarketOutcome.Purchased => next,
        DmUnitMarketOutcome.WalletBlocked when existing == null => next,
        _ => existing
    };

    internal static bool? Answer(string metric, DmUnitMarketOutcome? observed)
    {
        if (observed == null || !IsMetric(metric)) return null;
        return observed switch
        {
            DmUnitMarketOutcome.Purchased => metric == Purchased,
            DmUnitMarketOutcome.WalletBlocked => metric == PaymentBlocked,
            DmUnitMarketOutcome.Stockout => metric == Stockout,
            _ => null
        };
    }
}
