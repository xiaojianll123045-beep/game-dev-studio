using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

[Flags]
internal enum PayReason { None = 0, Fatigue = 1, Skill = 2, Morale = 4, Debt = 8, Rival = 16, Training = 32, Health = 64 }

internal sealed record SalaryRequest(float Current, float Target, float Minimum, PayReason Reasons, string Rival)
{
    public float? OutsideSalary { get; init; }
    internal bool Valid => float.IsFinite(Current) && Current >= 0 && float.IsFinite(Target) &&
        float.IsFinite(Minimum) && Current < Minimum && Minimum <= Target && Reasons != PayReason.None;

    internal bool Accepts(float offeredSalary) => offeredSalary >= Minimum;
    internal string Reaction(float offeredSalary) => Accepts(offeredSalary) ? "pay_request.accepted" :
        Reasons.HasFlag(PayReason.Training) ? "staff.training_decline_stays" : "staff.departure_risk";

    private static int PayLevel(Employee staff) => staff.Talent.Grade;

    internal static PayReason MonthlyReasons(Employee staff, float marketPay)
    {
        var reasons = PayReason.None;
        if (staff.Fatigue >= 80) reasons |= PayReason.Fatigue;
        if (staff.Satisfaction < 30) reasons |= PayReason.Morale;
        var rules = StaffPolicy.Current;
        if (staff.SickWorkdaysThisMonth >= rules.SickDaysForDepartureConcern && staff.Satisfaction <= rules.SickDepartureSatisfactionCeiling)
            reasons |= PayReason.Health;
        if (staff.Salary < marketPay * StaffPolicy.Current.UnderpaidFraction) reasons |= PayReason.Skill;
        return reasons;
    }

    internal static SalaryRequest Quote(Employee staff, PayReason reasons, string rival, float outsidePay, float marketPay)
    {
        reasons |= MonthlyReasons(staff, marketPay);
        int level = PayLevel(staff);
        float fatigue = Math.Clamp((staff.Fatigue - 70) / 30, 0, 1);
        float morale = Math.Clamp((40 - staff.Satisfaction) / 40, 0, 1);
        float premium = .08f + .12f * fatigue + .15f * morale + .035f * Math.Max(0, level - 3);
        float target = staff.Salary + Math.Max(500, staff.Salary * premium);
        if (reasons.HasFlag(PayReason.Skill)) target = Math.Max(target, marketPay);
        if (reasons.HasFlag(PayReason.Rival)) target = Math.Max(target, outsidePay);
        target = MathF.Ceiling(target / 100) * 100;
        float requiredShare = .65f + .15f * morale + .10f * fatigue + (reasons.HasFlag(PayReason.Rival) ? .10f : 0);
        float minimum = Math.Min(target, MathF.Ceiling((staff.Salary + (target - staff.Salary) * requiredShare) / 100) * 100);
        return new(staff.Salary, target, minimum, reasons, rival) { OutsideSalary = outsidePay > 0 ? outsidePay : null };
    }
}

public partial class Employee
{
    internal SalaryRequest PendingRaise { get; set; }
    internal int LastPayProposalMonth { get; set; } = -1;
    internal int NextPayReviewMonth => LastPayProposalMonth < 0 ? 4 : LastPayProposalMonth + 3;
    internal bool CanProposeRaise(int month) => !IsFounder && PendingRaise == null && month >= NextPayReviewMonth && MonthsEmployed >= 3;
}

public partial class GameManager
{
    internal bool OfferStaffRetention(Employee staff, PayReason reasons = PayReason.Morale, string rival = null, float outsidePay = 0)
    {
        if (_gameOver || staff == null || staff.IsFounder || staff.PendingRaise != null || !_empMgr.Employees.Contains(staff) ||
            reasons == PayReason.None ||
            (reasons & (PayReason.Rival | PayReason.Training)) == 0 && !staff.CanProposeRaise(GameMonth) ||
            (reasons.HasFlag(PayReason.Rival) ? !staff.CanLeaveVoluntarily : staff.ConsideringOffer)) return false;
        return QueueStaffSalaryQuote(staff, GameMonth, reasons, rival, outsidePay);
    }

    internal bool RestorePetitionSalaryQuote(Employee staff, int month) => staff.PendingRaise == null && !staff.ConsideringOffer &&
        QueueStaffSalaryQuote(staff, month, PayReason.Morale);

    private bool QueueStaffSalaryQuote(Employee staff, int month, PayReason reasons, string rival = null, float outsidePay = 0)
    {
        if (staff.TrainingPaySkill != null && !reasons.HasFlag(PayReason.Rival)) reasons |= PayReason.Training;
        var quote = SalaryRequest.Quote(staff, reasons, rival, outsidePay, StaffMarketPay(staff));
        if (!quote.Valid) return false;
        staff.LastPayProposalMonth = month;
        staff.PendingRaise = quote;
        QueueSalaryRequests(staff.LastPayProposalMonth);
        if (reasons.HasFlag(PayReason.Rival))
            RecordInboxItem(InboxEventKind.TalentPoaching, StaffInboxId(staff), staff.DisplayName, detail: rival);
        else if (reasons.HasFlag(PayReason.Morale) && !reasons.HasFlag(PayReason.Training))
            RecordInboxItem(InboxEventKind.TalentDepartureIntent, StaffInboxId(staff), staff.DisplayName);
        return true;
    }

    internal void RequestTrainingRaise(Employee staff)
    {
        if (staff.TrainingPaySkill != null) OfferStaffRetention(staff, PayReason.Training);
    }

    private void RestoreStaffRetention()
    {
        foreach (var staff in _empMgr.Employees.Where(e => !e.IsFounder))
        {
            if (staff.PendingRaise is { Valid: true } quote)
            {
                // Older saves recorded the proposal date on the inbox event, even before an answer.
                string key = quote.Reasons.HasFlag(PayReason.Training) ? $"training-pay:{staff.Id}" : $"resignation:{staff.Id}";
                if (_restoredEventMonths.TryGetValue(key, out int proposed)) staff.LastPayProposalMonth = proposed;
                else if (staff.LastPayProposalMonth < 0) staff.LastPayProposalMonth = GameMonth;
                QueueSalaryRequests(staff.LastPayProposalMonth);
            }
            else if (staff.TrainingPaySkill != null) RequestTrainingRaise(staff);
            else if (_restoredEventMonths.ContainsKey($"resignation:{staff.Id}")) OfferStaffRetention(staff);
        }
    }

    private bool SettleSalaryRequest(Employee staff, SalaryRequest quote, float offeredSalary, bool nonCash = false)
    {
        if (!ReferenceEquals(staff.PendingRaise, quote) || !_empMgr.Employees.Contains(staff) ||
        (IndustryPayRaiseLocked && offeredSalary > staff.Salary)) return false;
        bool training = quote.Reasons.HasFlag(PayReason.Training);
        string name = staff.DisplayName;
        bool rivalOffer = quote.Reasons.HasFlag(PayReason.Rival);
        bool stays = nonCash || quote.Accepts(offeredSalary);
        if (stays) staff.Hr.ReviewSince = -1;
        if (stays && offeredSalary > staff.Salary) staff.LastVoluntaryRaiseMonth = GameMonth;
        float signedSalary = quote.OutsideSalary ?? (staff.OfferAmount > 0 ? staff.OfferAmount : quote.Target);
        float deposit = staff.ConsideringOffer && staff.TargetCompanyName == quote.Rival ? staff.OfferAmount * .1f : 0;
        staff.PendingRaise = null;
        if (!training)
        {
            ResolveInboxItem(InboxEventKind.TalentPoaching, StaffInboxId(staff));
            ResolveInboxItem(InboxEventKind.TalentDepartureIntent, StaffInboxId(staff));
        }
        if (training) staff.TrainingPaySkill = null;
        if (!training)
        {
            staff.ConsideringOffer = false;
            staff.OfferCountdown = 0;
            staff.OfferAmount = 0;
            staff.TargetCompanyName = null;
        }
        if (stays)
        {
            staff.Salary = Math.Max(staff.Salary, offeredSalary);
            staff.Satisfaction = Math.Min(100, staff.Satisfaction + (offeredSalary >= quote.Target ? 25 : 12));
            staff.ChangeDisposition(true, 10, "pay_request.accepted");
            if (!nonCash) ShowToast(Loc.Tr("pay_request.accepted"), Loc.TrF("pay_request.new_salary", name, staff.Salary), DeskTeal);
        }
        else if (training)
        {
            staff.ChangeDisposition(true, -StaffPolicy.Current.RefusedRaiseLoyalty, "training.decline");
            staff.Satisfaction = Math.Max(0, staff.Satisfaction - 10);
            ShowToast(Loc.Tr("training.return"), Loc.TrF("training.refused", name), DeskGold);
        }
        else
        {
            staff.ChangeDisposition(true, -StaffPolicy.Current.RefusedRaiseLoyalty, "evt.salary_refuse");
            staff.ChangeDepartureIntent(10);
            bool moved = false;
            if (rivalOffer && WinsTalentPoaching(staff, signedSalary)) {
                var employer = RivalStudio(quote.Rival);
                if (HasIndustryCampaign) {
                    moved = TrySettleIndustryPoachingDeparture(staff, employer, quote.Rival, signedSalary, deposit);
                } else if (employer != null) moved = _empMgr.TransferEmployee(staff, () => {
                    if (staff.IsRetirementDue(GameMonth) || !ReferenceEquals(employer,RivalStudio(quote.Rival))) return false;
                    var scientist = HasIndustryCampaign ? MarketRivals.Scientists.Find(s => s.Employer == RivalPlayer && s.EmployeeId == staff.Id) : null;
                    float fee = scientist != null ? ScientistSigningFee(true, false) : EmployeeManager.GetHireCost(staff.GetHighestLevel());
                    int compensation = staff.TrainingCompensation(GameMonth);
                    float penalty = (float)TalentCompetitionPenalty(staff, employer.Name);
                    float balance = Math.Max(0, fee - deposit) + compensation + penalty;
                    if (!float.IsFinite(balance) || !TryBookStudioHire(employer, 1, balance, employer.QuotedSalary(signedSalary, StaffDepartment(staff)))) return false;
                    employer.PostCash(-balance, StudioCashKind.Payroll, "recruit/" + staff.Id);
                    if (penalty > 0) CreditTalentReleaseFee(PlayerTalentCovenant(staff).Employer, penalty);
                    if (compensation > 0) _res.EarnMoney(compensation, "staff.training_repayment", staff.DisplayName);
                    employer.SignStaff(scientist != null ? "scientist/" + scientist.Name : "poached/" + staff.Id, signedSalary, StaffDepartment(staff));
                    return true;
                });
                if (moved && !HasIndustryCampaign && staff.IsLegendary) _competitor.AnnounceDefection(staff, employer);
            }
            if (moved) {
                RecordInboxItem(InboxEventKind.TalentDeparted, StaffInboxId(staff), name);
            }
        }
        if (quote.Reasons.HasFlag(PayReason.Rival) && staff.HoldingGrudge)
        {
            staff.HoldingGrudge = false;
            if (_empMgr.Employees.Find(e => e.Id == staff.GrudgeTargetId) is { } other) other.IsGrudgeTarget = false;
        }
        if (rivalOffer) ResolveInboxItem(InboxEventKind.TalentPoaching, staff.Id.ToString());
        if (stays) ResolveInboxItem(InboxEventKind.TalentDepartureIntent, staff.Id.ToString());
        MarkHUDDirty();
        return true;
    }

    private Employee[] PendingSalaryGroup(int month) => _empMgr.Employees
        .Where(staff => staff.LastPayProposalMonth == month && staff.PendingRaise != null).ToArray();

    private void QueueSalaryRequests(int month)
    {
        string key = $"salary-review:{month}";
        AddStudioEvent(key, () => PendingSalaryGroup(month).Length > 0, Loc.Tr("evt.salary_title"), "", DeskGold,
            [], important: PendingSalaryGroup(month).Any(e => e.PendingRaise.Reasons.HasFlag(PayReason.Training)), buildForm: content => BuildSalaryGroup(content, month, key));
    }

    private void BuildSalaryGroup(VBoxContainer content, int month, string key)
    {
        var rows = new List<(Employee Staff, Control Row)>();
        var approveAll = BusinessButton(content, Loc.Tr("staff.approve_all"), () =>
        {
            foreach (var staff in PendingSalaryGroup(month))
                SettleSalaryRequest(staff, staff.PendingRaise, staff.PendingRaise.Target);
            Refresh();
        });
        approveAll.Disabled = IndustryPayRaiseLocked;
        var watch = new Godot.Timer { WaitTime = .25, Autostart = true };
        content.AddChild(watch);
        watch.Timeout += () => {
            if (content.IsVisibleInTree()) approveAll.Disabled = IndustryPayRaiseLocked;
        };
        foreach (var staff in PendingSalaryGroup(month))
        {
            var quote = staff.PendingRaise;
            var card = WorkspaceUi.Card(content);
            rows.Add((staff, card));
            card.AddChild(WorkspaceUi.Text(staff.DisplayName, 17));
            foreach (var (flag, reason) in new[] { (PayReason.Fatigue, "fatigue"), (PayReason.Skill, "skill"),
                (PayReason.Morale, "morale"), (PayReason.Debt, "debt"), (PayReason.Health, "health") })
                if (quote.Reasons.HasFlag(flag)) card.AddChild(WorkspaceUi.Text(Loc.Tr("pay_request." + reason), 13));
            if (quote.Reasons.HasFlag(PayReason.Rival)) card.AddChild(WorkspaceUi.Text(Loc.TrF("pay_request.rival", quote.Rival), 13));
            card.AddChild(WorkspaceUi.Text($"{Loc.Tr("pay_request.current")} ¥{quote.Current:N0} · {Loc.Tr("pay_request.target")} ¥{quote.Target:N0}", 14));
            var agree = BusinessButton(card, Loc.Tr("pay_request.agree"), () => Settle(quote.Target));
            agree.Disabled = IndustryPayRaiseLocked;
            BusinessButton(card, Loc.Tr(quote.Reasons.HasFlag(PayReason.Training) ? "training.decline" : "evt.salary_refuse"),
                () => Settle(staff.Salary));
            var counter = WorkspaceUi.Stack(4);
            counter.Visible = false;
            BusinessButton(card, Loc.Tr("pay_request.submit"), () => counter.Visible = !counter.Visible);
            card.AddChild(counter);
            float bandWidth = Math.Max(1000, StaffPolicy.RoundWage(quote.Target * .05f));
            float low = MathF.Floor(quote.Minimum / bandWidth) * bandWidth;
            counter.AddChild(WorkspaceUi.Text($"{Loc.Tr("staff.minimum_range")} · ¥{low:N0}–¥{low + bandWidth:N0}", 14));
            var input = new LineEdit { Name = "SalaryRaiseAmount", Text = ((int)quote.Target).ToString(CultureInfo.InvariantCulture),
                VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.Number };
            StyleBusinessInput(input);
            counter.AddChild(input);
            var quick = new HFlowContainer();
            counter.AddChild(quick);
            Label reaction = null;
            Button submit = null;
            foreach (int percent in new[] { 80, 90, 100 })
            {
                quick.AddChild(Theme.CreateButton(percent + "%", () =>
                {
                    input.Text = ((int)StaffPolicy.RoundWage(quote.Target * percent / 100)).ToString(CultureInfo.InvariantCulture);
                    Preview();
                }));
            }
            reaction = WorkspaceUi.Text("", 14);
            counter.AddChild(reaction);
            submit = BusinessButton(counter, Loc.Tr("pay_request.submit"), () =>
            {
                if (TryStaffAmount(input.Text, out int pay) && pay >= staff.Salary) Settle(pay);
            });
            input.TextChanged += _ => Preview();
            watch.Timeout += () => {
                if (!card.IsVisibleInTree()) return;
                if (!ReferenceEquals(staff.PendingRaise, quote) || !_empMgr.Employees.Contains(staff))
                {
                    card.Hide();
                    return;
                }
                agree.Disabled = IndustryPayRaiseLocked;
                if (counter.Visible) Preview();
            };
            Preview();
            if (staff.Hr.ReviewSince >= 0 && !quote.Reasons.HasFlag(PayReason.Rival))
                BusinessButton(card, Loc.Tr("talent_hr.let_go"), () => { _empMgr.FireEmployee(staff); Refresh(); });
            var team = _teamMgr.TeamOf(staff);
            if (team != null && !staff.IsCaptain && (quote.Reasons & (PayReason.Skill | PayReason.Morale | PayReason.Rival)) != 0)
                BusinessButton(counter, Loc.Tr("menu.set_captain"), () =>
                {
                    if (AssignCaptain(team, staff)) Settle(staff.Salary, nonCash: quote.Reasons.HasFlag(PayReason.Skill) || staff.Ambition >= 50);
                });
            if ((quote.Reasons & (PayReason.Fatigue | PayReason.Morale | PayReason.Health)) != 0)
            {
                BusinessButton(counter, Loc.Tr("interface.team.vacation_take"), () =>
                {
                    if (SchedulePersonalLeave(staff, StaffPolicy.Current.RetentionRestDays)) Settle(staff.Salary, nonCash: true);
                });
                BusinessButton(counter, Loc.Tr("staff.reduce_overtime"), () =>
                {
                    if (SettleSalaryRequest(staff, quote, staff.Salary, nonCash: true))
                        staff.NoOvertimeThroughDay = BusinessDay + StaffPolicy.Current.RetentionReducedOvertimeDays - 1;
                    Refresh();
                });
            }

            void Settle(float pay, bool nonCash = false)
            {
                SettleSalaryRequest(staff, quote, pay, nonCash);
                Refresh();
            }

            void Preview()
            {
                bool valid = TryStaffAmount(input.Text, out int pay) && pay >= staff.Salary;
                submit.Disabled = !valid || IndustryPayRaiseLocked && pay > staff.Salary;
                reaction.Text = !valid ? "" : Loc.Tr(quote.Reaction(pay));
            }
        }

        void Refresh()
        {
            foreach (var row in rows) row.Row.Visible = row.Staff.PendingRaise != null && _empMgr.Employees.Contains(row.Staff);
            if (PendingSalaryGroup(month).Length == 0) RemoveStudioEvent(key);
        }
    }
}
