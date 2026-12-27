using System;
using System.Linq;

public partial class GameManager
{
    private (DmUnitSurveyResponse[] Responses, int Invited, int Refused, int Silent, DmUnitSurveyContact[] Contacts) CollectDmCheckoutFollowUp(
        DmSurveyContract contract, DmSurveyPeriod period, int month, ulong seed, int limit)
    {
        if (limit <= 0 || DynamicMarketMonth is not { } active || active.Month != month ||
            !ReferenceEquals(DmSurveyFind(contract.Id), contract)) return ([], 0, 0, 0, []);
        var plan = DmSurveyDepartmentFor(contract.Supplier)?.Plan;
        if (plan == null || !plan.Methods.Contains(DmSurveyMethod.Convenience)) return ([], 0, 0, 0, []);
        var rows = ReadCheckoutRuns(active, contract, period, period.Version, contract.Supplier, null, limit)
            .Where(row => plan.Economies.Contains(row.Quote.EconomyId, StringComparer.Ordinal)).ToArray();
        return DmUnitSurveyCollection.Invite(rows, contract, period, month, seed, limit,
            excluded: DmUnitSurveyContacts.Excluded(DmSurveyBook, contract, period, month));
    }

    // Only the game-owned household channel may issue this action for an authenticated household.
    internal bool RevokeDmCheckoutFollowUp(DmUnitSurveyHousehold household, string evidenceId)
    {
        if (!CanRunDmSurveyCommand) return false;
        bool revoked = false;
        ExecuteDmSurveyCommand(() => revoked = DmUnitSurveyConsent.Revoke(DmSurveyBook, household, evidenceId, GameMonth));
        return revoked;
    }
}
