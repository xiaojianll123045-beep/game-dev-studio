using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string DeliveryText(string zh, string en) => Loc.UiText(zh, en);
    private int DeliveryLimit(OutsourceTask task) => task.MaximumDuration > 0 ? task.MaximumDuration :
        task.OpeningService != null || task.GarageScrolling || IsEmergencyContract(task) ? task.Duration :
        task.Duration + Math.Max(1, FixF17Balance.Value.VendorDelayLimit);

    private float DeliveryOutput(Team team, OutsourceTask task)
    {
        int days = WorkMonthDays;
        float attendance = team.Members.Sum(e => team.ProductionAttendance(e, days));
        if (attendance <= 0) return 0;
        float skill = team.ProductionSkill(task.RequiredSkill, days);
        if (task.LocalizationTarget is string language)
        {
            float expertise = LanguageServiceExpertise(team, language, days);
            if (expertise <= 0) return 0;
            skill += expertise;
        }
        float capacity = task.RequiredLevel > 0 ? skill / task.RequiredLevel : attendance + skill / 10f;
        float share = ExecutiveDeliveryShare(team, task);
        return Math.Clamp(capacity, 0, 2) * team.MonthlyWorkShare(days) * share;
    }

    private int DeliveryEstimate(Team team, OutsourceTask task) =>
        Math.Max(1, (int)Math.Ceiling(task.Duration / Math.Max(.01f, DeliveryOutput(team, task)) - .0001));

    private bool AdvanceDeliveryProject(OutsourceTask task, Team team)
    {
        float rate = DeliveryOutput(team, task);
        _sharedThisClose.Remove(task);
        task.MonthsSpent++;
        task.F17WorkDone = Math.Min(task.Duration, task.F17WorkDone + rate);
        int left = task.MaximumDuration - task.MonthsSpent;
        team.OutsourceMonthsRemaining = Math.Max(0, Math.Min(left, rate > 0 ?
            (int)Math.Ceiling((task.Duration - task.F17WorkDone) / rate) : left));
        return left <= 0 || task.F17WorkDone + .0001f >= task.Duration;
    }

    private string DeliverySchedule(Team team, OutsourceTask task)
    {
        string eta = task.EstimatedDuration > 0 ? task.EstimatedDuration.ToString() :
            team == null || DeliveryOutput(team, task) <= 0 ? "—" : DeliveryEstimate(team, task).ToString();
        int limit = DeliveryLimit(task);
        return string.Format(StoreDeliveryText.Current.Schedule, eta, limit);
    }

    internal void AddDeliveryTerms(Container entry, OutsourceTask task)
    {
        void Line(string text) => entry.AddChild(WorkspaceUi.Text(text, 13, WorkspaceUi.Muted));
        var team = task.AssignedTeam;
        if (task.Accepted && task.EstimatedDuration == 0)
        {
            Line(Loc.TrF("devmenu.in_progress", task.MonthsSpent, task.Duration));
            return;
        }
        var terms = StoreDeliveryText.Current;
        Line($"{task.RequiredSkill.Name()} {Loc.Tr("encyclopedia.level")} {task.RequiredLevel}  ·  {DeliverySchedule(team, task)}");
        float deposit = team?.CurrentContract?.DepositPaid ?? OutsourceContract.DepositFor(task.Reward);
        float balance = task.Reward - deposit;
        Line(string.Format(terms.Payment, deposit, balance));
        int rate = OutsourceContract.LatePercent;
        Line(string.Format(terms.Late, rate));
        if (team?.CurrentContract is not {} contract) return;
        float progress = task.F17WorkDone / task.Duration;
        float remaining = contract.FinalPaymentAfterDelay(task.MonthsSpent - task.EstimatedDuration);
        Line($"{team.Name} · {progress:P0} · {string.Format(terms.Elapsed, task.MonthsSpent)} · {terms.Balance} ¥{remaining:N0}");
        entry.AddChild(new ProgressBar { Value = progress * 100, ShowPercentage = false, CustomMinimumSize = new(0, 8) });
    }

    private static string DeliveryReceipt(OutsourceContract contract, OutsourceTask task, float paid)
    {
        float cut = contract.FinalPayment - paid;
        var terms = StoreDeliveryText.Current;
        return $"{contract.Name} · {string.Format(terms.Elapsed, task.MonthsSpent)} · {terms.Balance} +¥{paid:N0} · {terms.Deduction} ¥{cut:N0}";
    }
}
