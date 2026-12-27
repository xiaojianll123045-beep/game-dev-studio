using System;
using System.Linq;

public partial class TeamManager
{
    internal sealed record TeamContractExitPreview(Team Reassignment, float Refund, float TrustLoss);

    internal TeamContractExitPreview PreviewTeamContractExit(Team team)
    {
        if (team?.CurrentContract is not { DeliveryTask: null } contract) return new(null, 0, 0);
        var replacement = Teams.FirstOrDefault(candidate => candidate != team &&
            CanTakeContract(candidate, contract.PrimarySkill, contract.MinSkillLevel));
        return replacement != null ? new(replacement, 0, 0) :
            new(null, contract.DepositPaid ?? OutsourceContract.DepositFor(contract.Payment),
                F06Development.Rules.ContractCancellationTrustLoss);
    }

    private void SettleContractOnTeamDisband(Team team)
    {
        if (team.CurrentContract is not { DeliveryTask: null } contract) return;
        var terms = PreviewTeamContractExit(team);
        if (terms.Reassignment is { } replacement)
        {
            replacement.Task = TeamTask.Outsource;
            replacement.CurrentContract = contract;
            replacement.OutsourceMonthsRemaining = team.OutsourceMonthsRemaining;
        }
        else _gm.CancelPrepaidContract(contract.Name, terms.Refund, terms.TrustLoss);
    }
}

public partial class GameManager
{
    private sealed record F06ContractRefund(string Contract, float Balance);

    private float F06ContractRefundDue => _account.F06Refunds.Sum(refund => refund.Balance);

    internal void CancelPrepaidContract(string name, float refund, float trustLoss)
    {
        if (refund > 0) _account.F06Refunds.Add(new(name, refund));
        _devMgr.PlayerTrust = Math.Max(0, _devMgr.PlayerTrust - trustLoss);
        _devMgr.TrustHistory.Add(_devMgr.PlayerTrust);
        _devMgr.RefreshContractTrust();
        PayF06ContractRefunds();
    }

    private void PayF06ContractRefunds()
    {
        while (!_gameOver && _account.F06Refunds.Count > 0 && _res.Money > 0)
        {
            var current = _account.F06Refunds[0];
            float amount = Math.Min(current.Balance, _res.Money);
            if (!_res.SpendMoney(amount, "outsource", current.Contract, "fix.f06.contract_refund")) return;
            if (amount == current.Balance) _account.F06Refunds.RemoveAt(0);
            else _account.F06Refunds[0] = current with { Balance = current.Balance - amount };
        }
    }
}
