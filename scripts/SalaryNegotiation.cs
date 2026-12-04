using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

[Flags]
internal enum PayReason { None = 0, Fatigue = 1, Skill = 2, Morale = 4, Debt = 8, Rival = 16, Training = 32 }

internal sealed record SalaryRequest(float Current, float Target, float Minimum, PayReason Reasons, string Rival)
{
    internal bool Valid => float.IsFinite(Current) && Current >= 0 && float.IsFinite(Target) &&
        float.IsFinite(Minimum) && Current < Minimum && Minimum <= Target && Reasons != PayReason.None;

    private static float SkillSalary(int level) => 5000 + level * 5000 + Math.Max(0, level - 3) * 5000;

    private static int PayLevel(Employee staff) => staff.MatchedPayRank > 0 ? staff.MatchedPayRank : (staff.GetHighestLevel() + 1) / 2;

    internal static PayReason MonthlyReasons(Employee staff)
    {
        var reasons = PayReason.None;
        if (staff.Fatigue >= 80) reasons |= PayReason.Fatigue;
        if (staff.Satisfaction < 30) reasons |= PayReason.Morale;
        int skill = PayLevel(staff);
        if (skill >= 4 && staff.Salary < SkillSalary(skill)) reasons |= PayReason.Skill;
        return reasons;
    }

    internal static SalaryRequest Quote(Employee staff, PayReason reasons, string rival, float outsidePay)
    {
        reasons |= MonthlyReasons(staff);
        int level = PayLevel(staff);
        float fatigue = Math.Clamp((staff.Fatigue - 70) / 30, 0, 1);
        float morale = Math.Clamp((40 - staff.Satisfaction) / 40, 0, 1);
        float premium = .08f + .12f * fatigue + .15f * morale + .035f * Math.Max(0, level - 3);
        float target = staff.Salary + Math.Max(500, staff.Salary * premium);
        if (reasons.HasFlag(PayReason.Skill)) target = Math.Max(target, SkillSalary(level));
        if (reasons.HasFlag(PayReason.Rival)) target = Math.Max(target, outsidePay);
        target = MathF.Ceiling(target / 100) * 100;
        float requiredShare = .65f + .15f * morale + .10f * fatigue + (reasons.HasFlag(PayReason.Rival) ? .10f : 0);
        float minimum = Math.Min(target, MathF.Ceiling((staff.Salary + (target - staff.Salary) * requiredShare) / 100) * 100);
        return new(staff.Salary, target, minimum, reasons, rival);
    }
}

public partial class Employee
{
    internal SalaryRequest PendingRaise { get; set; }
    internal int NextPayReviewMonth { get; set; }
}

public partial class GameManager
{
    internal bool OfferStaffRetention(Employee staff, PayReason reasons = PayReason.Morale, string rival = null, float outsidePay = 0)
    {
        if (_gameOver || staff == null || staff.IsFounder || !_empMgr.Employees.Contains(staff) || staff.PendingRaise != null ||
            reasons == PayReason.None || (!reasons.HasFlag(PayReason.Rival) && (GameMonth < staff.NextPayReviewMonth || staff.ConsideringOffer))) return false;
        var quote = SalaryRequest.Quote(staff, reasons, rival, outsidePay);
        if (!quote.Valid) return false;
        staff.PendingRaise = quote;
        QueueSalaryRequest(staff, quote);
        return true;
    }

    internal void RequestTrainingRaise(Employee staff)
    {
        if (staff.TrainingPaySkill == null || staff.PendingRaise != null || staff.IsFounder || !_empMgr.Employees.Contains(staff)) return;
        var quote = SalaryRequest.Quote(staff, PayReason.Training, null, 0);
        staff.PendingRaise = quote;
        QueueSalaryRequest(staff, quote);
    }

    private void RestoreStaffRetention()
    {
        foreach (var staff in _empMgr.Employees.Where(e => !e.IsFounder))
        {
            if (staff.PendingRaise is { Valid: true } quote) QueueSalaryRequest(staff, quote);
            else if (staff.TrainingPaySkill != null) RequestTrainingRaise(staff);
            else if (_restoredEventMonths.ContainsKey($"resignation:{staff.Id}")) OfferStaffRetention(staff);
        }
    }

    private void QueueSalaryRequest(Employee staff, SalaryRequest quote)
    {
        bool Current() => ReferenceEquals(staff.PendingRaise, quote) && _empMgr.Employees.Contains(staff);
        var reasons = new List<string>();
        foreach (var (flag, key) in new[] { (PayReason.Fatigue, "fatigue"), (PayReason.Skill, "skill"), (PayReason.Morale, "morale"), (PayReason.Debt, "debt") })
            if (quote.Reasons.HasFlag(flag)) reasons.Add(Loc.Tr("pay_request." + key));
        if (quote.Reasons.HasFlag(PayReason.Rival)) reasons.Add(Loc.TrF("pay_request.rival", quote.Rival));
        bool training = quote.Reasons.HasFlag(PayReason.Training);
        string name = staff.DisplayName;
        if (training && staff.TrainingPaySkill is {} skill) reasons.Insert(0, Loc.TrF("training.gained", name, skill.Name(), staff.GetSkillLevel(skill)));
        string message = string.Join("\n", reasons);
        int? custom = null;
        void BuildOffer(VBoxContainer content)
        {
            var card = WorkspaceUi.Card(content);
            var figures = new BoxContainer();
            figures.AddThemeConstantOverride("separation", 10);
            card.AddChild(figures);
            void FitFigures() => figures.Vertical = figures.Size.X < 370;
            figures.Resized += FitFigures;
            FitFigures();
            void AddFigure(string label, string value, Color color)
            {
                var column = WorkspaceUi.Stack(2);
                figures.AddChild(column);
                column.AddChild(WorkspaceUi.Text(Loc.Tr(label), 13, WorkspaceUi.Muted));
                column.AddChild(WorkspaceUi.Text(value, 19, color));
            }
            AddFigure("pay_request.current", $"¥{quote.Current:N0}", WorkspaceUi.Ink);
            AddFigure("pay_request.target", $"¥{quote.Target:N0}", WorkspaceUi.Accent);
            AddFigure("pay_request.increase", $"+¥{quote.Target - quote.Current:N0}", WorkspaceUi.Ink);

            var form = WorkspaceUi.Stack(5);
            content.AddChild(form);
            form.AddChild(WorkspaceUi.Text(Loc.Tr("pay_request.custom"), 15));
            form.AddChild(WorkspaceUi.Text(Loc.Tr("pay_request.enter"), 13, WorkspaceUi.Muted));
            var input = new LineEdit { Name = "SalaryRaiseAmount",
                VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.Number };
            StyleBusinessInput(input);
            form.AddChild(input);
            var total = WorkspaceUi.Text("", 14, WorkspaceUi.Muted);
            total.Name = "SalaryOfferedPay";
            form.AddChild(total);
            void UpdateAmount(string text)
            {
                custom = int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int amount) ? amount : null;
                total.Text = custom.HasValue ? Loc.TrF("pay_request.offer_total", staff.Salary + amount) : "";
                total.Visible = custom.HasValue;
            }
            input.TextChanged += UpdateAmount;
            UpdateAmount(input.Text);
        }
        bool Settle(float offeredSalary)
        {
            if (!Current()) return false;
            bool stays = offeredSalary >= quote.Minimum;
            staff.PendingRaise = null;
            if (training) staff.TrainingPaySkill = null;
            staff.NextPayReviewMonth = GameMonth + 6;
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
                staff.Loyalty = Math.Min(100, staff.Loyalty + 10);
                ShowToast(Loc.Tr("pay_request.accepted"), Loc.TrF("pay_request.new_salary", name, staff.Salary), DeskTeal);
            }
            else if (training)
            {
                staff.Satisfaction = Math.Max(0, staff.Satisfaction - 10);
                ShowToast(Loc.Tr("training.return"), Loc.TrF("training.refused", name), DeskGold);
            }
            else
            {
                _empMgr.FireEmployee(staff);
                if (!_empMgr.Employees.Contains(staff))
                {
                    if (quote.Reasons.HasFlag(PayReason.Rival))
                    {
                        if (staff.IsLegendary) _competitor.HandleDefection(staff, quote.Rival);
                        else if (_competitor.Studios.FirstOrDefault(s => s.IsOperating && s.Name == quote.Rival) is { } rival) rival.EmployeeCount++;
                    }
                    if (!_gameOver) ShowImportantEvent(Loc.Tr("evt.resign_gone"), Loc.TrF("pay_request.departure", name, offeredSalary), Theme.Danger);
                }
            }
            if (quote.Reasons.HasFlag(PayReason.Rival) && staff.HoldingGrudge)
            {
                staff.HoldingGrudge = false;
                if (_empMgr.Employees.Find(e => e.Id == staff.GrudgeTargetId) is { } other) other.IsGrudgeTarget = false;
            }
            if (!training && staff.TrainingPaySkill != null) RequestTrainingRaise(staff);
            MarkHUDDirty();
            return true;
        }
        var options = new List<StudioEventOption> {
            new(Loc.Tr("pay_request.agree"), () => Settle(quote.Target)),
            new(Loc.Tr("pay_request.submit"), () => custom is int amount && Settle(staff.Salary + amount), () => custom.HasValue)
        };
        if (training) options.Add(new(Loc.Tr("training.decline"), () => Settle(staff.Salary)));
        string eventKey = training ? $"training-pay:{staff.Id}" : $"resignation:{staff.Id}";
        AddStudioEvent(eventKey, Current, Loc.TrF("pay_request.title", name), message, DeskGold, options.ToArray(),
            important: true, buildForm: BuildOffer);
    }
}
