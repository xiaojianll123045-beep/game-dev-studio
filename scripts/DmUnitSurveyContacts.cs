using System;
using System.Collections.Generic;
using System.Linq;

public enum DmUnitSurveyReply { Silent, Refused, Agreed }

public sealed record DmUnitSurveyContact(string Contract, int Period, string Metric, int Month,
    string Source, long Slot, DmUnitSurveyReply Reply);

internal static class DmUnitSurveyContacts
{
    internal static long Cost(DmUnitSurveyContact[] contacts, long unitCost) => checked((contacts?.Length ?? 0) * unitCost);

    internal static DmUnitSurveyHousehold[] Excluded(DmSurveyState state, DmSurveyContract contract, DmSurveyPeriod period, int month)
    {
        string metric = period.Terms.Scope.Metric;
        var blocked = state.CheckoutResponses.Values.Where(r => r.Revoked ||
                r.ContractId == contract.Id && r.Period == period.Index && r.Metric == metric)
            .Select(r => new DmUnitSurveyHousehold(r.HouseholdSource, r.HouseholdSlot)).ToHashSet();
        foreach (var group in state.CheckoutContacts.Where(c => c.Contract == contract.Id && c.Period == period.Index && c.Metric == metric)
                     .GroupBy(c => new DmUnitSurveyHousehold(c.Source, c.Slot)))
            if (group.Skip(1).Any() || group.Any(c => c.Reply != DmUnitSurveyReply.Silent || (long)month < (long)c.Month + 2))
                blocked.Add(group.Key);
        return blocked.ToArray();
    }

    internal static bool Valid(DmSurveyState state) => state.CheckoutContacts != null && state.CheckoutContacts.All(c =>
        c != null && c.Month >= 0 && c.Slot >= 0 && DmSurveySampling.Text(c.Source) && DmUnitSurveyClassification.IsMetric(c.Metric) &&
        Enum.IsDefined(c.Reply) && state.Contracts.TryGetValue(c.Contract ?? "", out var contract) &&
        c.Period >= 0 && c.Period < contract.Periods.Count) &&
        state.CheckoutContacts.GroupBy(c => (c.Contract, c.Period, c.Metric, c.Source, c.Slot)).All(group =>
        {
            var attempts = group.OrderBy(c => c.Month).ToArray();
            return attempts.Length == 1 || attempts.Length == 2 && attempts[0].Reply == DmUnitSurveyReply.Silent &&
                (long)attempts[1].Month >= (long)attempts[0].Month + 2;
        });
}
