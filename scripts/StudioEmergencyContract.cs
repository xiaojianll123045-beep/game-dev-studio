using System;
using System.Linq;
using System.Text.Json;
using Godot;

public partial class GameManager
{
    private sealed record EmergencyContractRules(double RewardPerAverageExpense, int WorkMonths,
        int RequiredProgrammingLevel, int ScheduleBufferMonths);

    private static readonly Lazy<EmergencyContractRules> EmergencyRules = new(() =>
        JsonSerializer.Deserialize<EmergencyContractRules>(FileAccess.GetFileAsString(
            "res://scripts/story_events/emergency_contract.json")));

    private float _emergencyContractQuote;

    private static bool IsEmergencyContract(OutsourceTask task) => task?.Description == EmergencyContractKey;

    private float EmergencyContractReward(int offeredMonth)
    {
        var expenses = _devMgr.MonthlyProfitLog.Where(row => row.month <= offeredMonth)
            .OrderByDescending(row => row.month).Take(3).Select(row => (double)row.expense).ToArray();
        if (expenses.Length < 3 && HasIndustryCampaign)
            expenses = Kernel.Finance.Statements.Where(row => row.Month <= offeredMonth)
                .OrderByDescending(row => row.Month).Take(3).Select(row => row.Income - row.Profit).ToArray();
        if (expenses.Length != 3) return 0;
        double quote = Math.Floor(expenses.Average() * EmergencyRules.Value.RewardPerAverageExpense);
        return double.IsFinite(quote) && quote > 0 && quote <= float.MaxValue ? (float)quote : 0;
    }

    private int EmergencyContractDeadline(int offeredMonth, int duration) =>
        offeredMonth + duration + EmergencyRules.Value.ScheduleBufferMonths;

    private string EmergencyContractTerms(int offeredMonth, int duration)
    {
        int due = EmergencyContractDeadline(offeredMonth, duration);
        return Loc.TrF("industry.crisis.delivery_deadline", CalendarYearAt(due - 1), (due - 1) % 12 + 1);
    }

    private bool EmergencyContractExpired(OutsourceTask task) => IsEmergencyContract(task) &&
        GameMonth + (task.Accepted ? 0 : task.Duration) > EmergencyContractDeadline(_lastEmergencyOfferMonth, task.Duration);

    private void ExpireEmergencyContracts(bool afterSettlement = false)
    {
        foreach (var task in OutsourceTaskPool.Where(task => EmergencyContractExpired(task) ||
            afterSettlement && IsEmergencyContract(task) && task.Accepted && task.Remaining > 0 &&
            GameMonth == EmergencyContractDeadline(_lastEmergencyOfferMonth, task.Duration)).ToArray())
        {
            if (task.AssignedTeam is { } team && team.CurrentContract?.DeliveryTask == task)
            {
                team.Task = TeamTask.None;
                team.CurrentContract = null;
                team.OutsourceMonthsRemaining = 0;
                ShowToast(task.Name, Loc.Tr("development.contract.failed"), DeskGold);
            }
            OutsourceTaskPool.Remove(task);
        }
    }

    private void QueueEmergencyDeliveryOffer(int offeredMonth)
    {
        var rules = EmergencyRules.Value;
        float reward = _emergencyContractQuote > 0 ? _emergencyContractQuote : EmergencyContractReward(offeredMonth);
        if (reward <= 0 || GameMonth > EmergencyContractDeadline(offeredMonth, rules.WorkMonths) - rules.WorkMonths)
            return;
        _emergencyContractQuote = reward;
        var task = new OutsourceTask { Name = Loc.Tr("popup.emergency_done"), Description = EmergencyContractKey,
            Reward = reward, RequiredSkill = SkillType.Program, RequiredLevel = rules.RequiredProgrammingLevel,
            Duration = rules.WorkMonths, Remaining = rules.WorkMonths };
        bool Available() => CanDeliverEmergencyContract() && !OutsourceTaskPool.Any(IsEmergencyContract) &&
            GameMonth <= EmergencyContractDeadline(offeredMonth, rules.WorkMonths) - task.Duration;
        QueueStudioEvent(EmergencyContractKey, Available, Loc.Tr("popup.emergency"),
            Loc.TrF("workui.contract.terms", task.RequiredSkill.Name(), task.RequiredLevel, task.Duration) + "\n" +
            EmergencyContractTerms(offeredMonth, task.Duration) + "\n" + Loc.TrF("workui.contract.reward", reward),
            DeskGold, new StudioEventOption(Loc.Tr("popup.accept_out"), () =>
            {
                if (!Available()) return false;
                OutsourceTaskPool.Add(task);
                TrimOutsourceOffers();
                return true;
            }), StudioOption(Loc.Tr("popup.reject"), () => _achMgr.TrackRejectedTask()));
    }
}
