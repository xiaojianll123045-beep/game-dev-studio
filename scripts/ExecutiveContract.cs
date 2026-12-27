using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private bool ExecutiveShortOffer(OutsourceTask task) => task is
        { Duration: 1 or 2, F17Client: null, LocalizationTarget: null, Remaining: > 0 } && F17OrdinaryDelivery(task);

    private bool CanSignExecutiveContract(Team team, OutsourceTask task) => ExecutiveShortOffer(task) &&
        _teamMgr.CanShareContract(team, task) && _devMgr.Projects.Contains(team.CurrentProject) &&
        DeliveryOutput(team, task) > 0 && DeliveryEstimate(team, task) <= DeliveryLimit(task);

    // A milestone can release the team between development and delivery in the same close.
    private readonly HashSet<OutsourceTask> _sharedThisClose = new();
    private int _sharedCloseMonth = -1;

    private float ExecutiveDeliveryShare(Team team, OutsourceTask task) =>
        _sharedThisClose.Contains(task) || (ProducerAvailable && team.CurrentProject != null) ? .5f : 1f;

    private bool AdvanceExecutiveContract(Team team)
    {
        if (!ProducerAvailable || team.CurrentProject == null ||
            team.CurrentContract?.DeliveryTask is not { EstimatedDuration: > 0 } task || task.AssignedTeam != team) return false;
        if (_sharedCloseMonth != GameMonth)
        {
            _sharedThisClose.Clear();
            _sharedCloseMonth = GameMonth;
        }
        if (!_sharedThisClose.Add(task)) return true;
        // Use normal module work, milestones, marketing and stage gates exactly once.
        team.Task = TeamTask.DevelopGame;
        try
        {
            _devMgr.ProcessMonthlyDev(team, .5f);
        }
        finally
        {
            if (team.CurrentContract?.DeliveryTask == task) team.Task = TeamTask.Outsource;
        }
        return true;
    }

    private void RestoreExecutiveContractTeam(Team team)
    {
        if (ProducerAvailable && GameDevManager.CanChangeCrew(team.CurrentProject) &&
            _devMgr.Projects.Contains(team.CurrentProject))
            team.Task = TeamTask.DevelopGame;
        else
        {
            if (ProducerAvailable) team.CurrentProject = null;
            team.Task = TeamTask.None;
        }
    }

    internal void FillExecutiveContract(VBoxContainer body)
    {
        if (!ProducerAvailable || !ModAPI.IsFeatureEnabled(ModAPI.Features.OutsourceSystem)) return;
        ExecText(body, DeliveryText("在研团队 · 承接短单", "Side contracts for development teams"), true);
        ExecText(body, DeliveryText("普通短单限 1–2 团队月。主项目和短单各用 50% 工时，工资照付。交付或到期后自动恢复研发。",
            "Standard jobs of 1–2 team-months only. Each project gets 50% capacity at full payroll. Development resumes at full speed on delivery or expiry."));
        foreach (var team in _teamMgr.Teams)
        {
            if (team.CurrentProject == null || team.CurrentContract?.DeliveryTask is not {} job) continue;
            ExecText(body, $"{team.CurrentProject.Name} + {ContractOfferTitle(job)}", true);
            AddDeliveryTerms(body, job);
        }

        bool any = false;
        foreach (var task in OutsourceTaskPool.Where(t => !t.Accepted && ExecutiveShortOffer(t)))
        {
            HFlowContainer row = null;
            foreach (var team in _teamMgr.Teams)
            {
                if (!CanSignExecutiveContract(team, task)) continue;
                var quote = PreviewOutsourceDelivery(team, task);
                if (quote.DisabledReason != null) continue;
                if (row == null)
                {
                    any = true;
                    ExecText(body, $"{ContractOfferTitle(task)} · ¥{task.Reward:N0}", true);
                    AddDeliveryTerms(body, task);
                    row = ExecRow(body);
                }
                var project = team.CurrentProject;
                int eta = DeliveryEstimate(team, task);
                ExecAction(row, $"{team.Name} · {project.Name} · " + Loc.TrF("loc.dynamic.8", eta), () =>
                {
                    if (team.CurrentProject == project && CanSignExecutiveContract(team, task) &&
                        DeliveryEstimate(team, task) == eta && SignOutsourceDelivery(team, task, quote))
                    {
                        MarkHUDDirty();
                        ShowToast(Loc.Tr("interface.contract.accepted"), Loc.TrF("workui.contract.deposit",
                            ContractOfferTitle(task), team.CurrentContract?.DepositPaid ?? 0), DeskMint);
                    }
                    else ShowToast(ContractOfferTitle(task), Loc.Tr("fix.f17.unavailable"), Theme.AccentDark);
                    ShowExecutiveDesk();
                });
            }
        }
        if (!any) ExecText(body, DeliveryText("暂无匹配短单。需要处于开发阶段且技能达标、半速能在期限内交付的团队。",
            "No matching jobs. Teams must be in production, meet the skill requirement and fit the deadline at half speed."));
    }
}
