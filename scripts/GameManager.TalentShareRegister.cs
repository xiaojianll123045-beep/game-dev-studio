using System;
using System.Linq;

public partial class GameManager
{
    internal int NextTalentShareholderId => TalentHr.EquityAwards.Select(award => award.Person + 1).DefaultIfEmpty(2).Max();

    private int TalentVotingShares => TalentHr.EquityAwards.Sum(award => award.OutstandingShares);
    internal int EmployeeVotingShares(int person) => TalentHr.EquityAwards.Where(award => award.Person == person)
        .Sum(award => award.OutstandingShares);

    private void SettleTalentShareRegister()
    {
        var awards = TalentHr.EquityAwards;
        for (int index = 0; index < awards.Count; index++)
        {
            var award = awards[index];
            int elapsed = award.VestingElapsed(GameMonth);
            if (elapsed == 0) continue;
            if (award.PromisedShares == 0)
            {
                int promised = CompanyFinanceRules.NewShares(IssuerShares, award.Percent / 100d);
                if (promised == 0) continue;
                award = award with { PromisedShares = promised };
            }
            int vested = (int)((long)award.PromisedShares * elapsed / TalentHrRules.EquityVestingMonths);
            int issue = vested - award.IssuedShares;
            if (issue > 0 && issue <= int.MaxValue - IssuerShares)
            {
                int previous = IssuerShares;
                _devMgr.SharesOutstanding += issue;
                award = award with { IssuedShares = vested };
                if (_devMgr.IsListed) _devMgr.SharePrice = IssuerClampPrice(Math.Round((double)IssuerPrice * previous / IssuerShares)) / 100f;
                _companyListNeedRebuild = true;
            }
            awards[index] = award;
        }

    }

    private void CreditTalentDividends(long total)
    {
        var awards = TalentHr.EquityAwards;
        for (int i = 0; i < awards.Count; i++)
        {
            var award = awards[i];
            if (award.OutstandingShares <= 0) continue;
            decimal cents = decimal.Floor((decimal)total * 100m * award.OutstandingShares / IssuerShares);
            awards[i] = award with { Dividends = award.Dividends + cents / 100m };
        }
    }
}
