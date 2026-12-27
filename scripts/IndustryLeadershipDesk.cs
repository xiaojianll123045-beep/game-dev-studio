using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string LeadershipText(string key, params object[] args) => Loc.TrF("industry.leadership." + key, args);
    private static OptionButton LeadershipTier(Container parent, string label, int current,
        (int Value, string Label)[] tiers, int min, int max)
    {
        var field = WorkspaceUi.Stack(2);
        field.CustomMinimumSize = new(144, 0);
        parent.AddChild(field);
        field.AddChild(WorkspaceUi.Text(label));
        var input = new OptionButton();
        foreach (var (value, text) in tiers)
        {
            input.AddItem(text, value);
            input.SetItemDisabled(input.ItemCount - 1, value < min || value > max);
        }
        int selected = input.GetItemIndex(current);
        input.Select(selected);
        // An off-tier save keeps its exact effective value until the player chooses a tier on this axis.
        if (selected < 0) input.Text = $"{current}%";
        field.AddChild(input);
        return input;
    }
    private void DrawLeadershipPolicy(VBoxContainer card, Action<Func<bool>> act)
    {
        if (IndustryBoard && ActiveIssuerCovenant == null) card.AddChild(WorkspaceUi.Text(LeadershipText("floor")));
        foreach (var d in Enum.GetValues<IndustryDepartment>())
        {
            if (LeadershipSlot(d) != (int)d) continue;
            var current = LeadershipAxes(d);
            WorkspaceUi.Heading(card, GT(Gov.Charter == IndustryCharter.Divisions ? "dept." + d : "company"));
            var fields = WorkspaceUi.Actions(); card.AddChild(fields);
            var rigor = LeadershipTier(fields, LeadershipText("rigor"), current.Rigor,
                [(0, BusinessText("低", "Low")), (50, BusinessText("中", "Medium")), (100, BusinessText("高", "High"))], LeadershipMinimumRigor, 100);
            var quotaField = WorkspaceUi.Stack(2);
            fields.AddChild(quotaField);
            quotaField.AddChild(WorkspaceUi.Text(LeadershipText("quota")));
            var quota = new SpinBox { MinValue = 0, MaxValue = LeadershipQuotaCap * 100, Step = .1,
                Value = current.Quota * 100, Suffix = "%" };
            quotaField.AddChild(quota);
            rigor.Name = "LeadershipRigor" + d;
            quota.Name = "LeadershipQuota" + d;
            var pay = new CheckBox { Name = "LeadershipPay" + d, Text = LeadershipText("pay"), ButtonPressed = current.PremiumPay, Disabled = IndustryPayRaiseLocked && !current.PremiumPay };
            pay.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            card.AddChild(pay);
            var preview = WorkspaceUi.Text(""); card.AddChild(preview);
            IndustryLeadershipAxes Draft() => current.WithTierSelection(rigor.GetSelectedId(), -1, pay.ButtonPressed) with { Quota = quota.Value / 100 };
            var apply = WorkspaceUi.ActionButton(LeadershipText("apply"), () => act(() => {
                var axes = Draft();
                return SetLeadershipAxes(d, axes.Rigor, axes.Quota, axes.PremiumPay);
            }));
            apply.Name = "LeadershipApply" + d;
            card.AddChild(apply);
            void Preview()
            {
                var axes = Draft();
                int trust = Gov.TrustMonths[LeadershipSlot(d)];
                trust = LeadershipTrustAfter(trust, current, axes);
                double available = _empMgr.Employees.Where(e => Gov.Charter != IndustryCharter.Divisions || StaffDepartment(e) == d)
                    .Sum(LeadershipNetShare);
                var people = EmpireExploration.SplitStaff(available, axes.Quota);
                var areas = IndustryGovernanceState.Areas.Where(a => a != "marketing" && (Gov.Charter != IndustryCharter.Divisions ||
                    (a == "product" ? IndustryDepartment.Production : a == "plant" ? IndustryDepartment.Plant : IndustryDepartment.Research) == d));
                var funds = EmpireExploration.Split(areas.Sum(IndustryBudgetAppropriation), axes.Quota);
                preview.Text = LeadershipText("preview", axes.Delivery, axes.PlantYield, axes.Research(trust), axes.Fatigue, trust) + "\n" +
                    string.Format(BusinessText("维护及已占用工时扣除后：交付 {0:N2} / 探索 {1:N2} 人月；拨款交付 ¥{2:N0} / 探索 ¥{3:N0}。探索免季度商业考核。", "After KTLO and reservations: {0:N2} delivery / {1:N2} protected staff-months; appropriation ¥{2:N0} delivery / ¥{3:N0} exploration. Exploration is exempt from quarterly commercial KPI."),
                        people.Delivery, people.Protected, funds.Delivery, funds.Protected);
                apply.Disabled = axes == current;
            }
            rigor.ItemSelected += _ => Preview(); quota.ValueChanged += _ => Preview(); pay.Toggled += _ => Preview(); Preview();
        }
        card.AddChild(WorkspaceUi.Text(Leadership.LastExpected > 0 ? LeadershipText("kpi", Leadership.LastEarned / Leadership.LastExpected, Leadership.LastEarned, Leadership.LastExpected) : LeadershipText("kpi.empty")));
        card.AddChild(WorkspaceUi.Text(LeadershipText("conflict", _empMgr.Employees.Where(e => e.GetHighestLevel() >= 5).Sum(LeadershipResearchShare),
            _side.Jobs.Where(j => !j.Paused).Sum(j => j.Allocation.Values.Sum()) / 100d, Leadership.Placements.Count * 2 * IndustryLeadershipState.SeatHours / 100d)));
    }
    private void DrawLeadershipTalent(VBoxContainer body, Action<Func<bool>> act)
    {
        if (!IndustryEmployerPolicies) return;
        var card = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(card, LeadershipText("mentoring"), LeadershipText("terms", IndustryLeadershipState.SeatHours, IndustryLeadershipState.TrainingFee, IndustryLeadershipState.TrainingMonths));
        card.AddChild(WorkspaceUi.Text(LeadershipText("review", LeadershipReviewCorrection)));
        foreach (var pair in Leadership.Placements)
        {
            var mentor = LeadershipEmployee(pair.Mentor); var junior = LeadershipEmployee(pair.Junior);
            if (mentor == null || junior == null) continue;
            bool ready = GovernanceCash >= IndustryLeadershipState.TrainingFee && LeadershipTrainingHours(mentor, true) && LeadershipTrainingHours(junior, true);
            card.AddChild(WorkspaceUi.Text(LeadershipText("active", mentor.DisplayName, junior.DisplayName, pair.PaidMonths, IndustryLeadershipState.TrainingMonths, LeadershipText(ready ? "ready" : "wait"))));
            GovernanceButton(card, LeadershipText("release"), () => act(() => Leadership.Placements.Remove(pair)));
        }
        var people = _empMgr.Employees.OrderBy(e => e.Id).ToArray();
        var mentors = people.Where(e => LeadershipSenior(e) && !Leadership.Assigned(e.Id) && LeadershipTrainingHours(e, false)).ToArray();
        if (mentors.Length == 0) { card.AddChild(WorkspaceUi.Text(LeadershipText("nopair"))); return; }
        card.AddChild(WorkspaceUi.Text(LeadershipText("mentor")));
        var teachers = new OptionButton(); card.AddChild(teachers);
        foreach (var e in mentors) teachers.AddItem(LeadershipText("level", e.DisplayName, e.GetSkillLevel(SkillType.Program)), e.Id);
        card.AddChild(WorkspaceUi.Text(LeadershipText("junior")));
        var juniors = new OptionButton(); card.AddChild(juniors);
        var start = WorkspaceUi.ActionButton(LeadershipText("pair"), () => act(() => StartLeadershipPlacement(teachers.GetSelectedId(), juniors.GetSelectedId())));
        card.AddChild(start);
        var empty = WorkspaceUi.Text(LeadershipText("nopair")); card.AddChild(empty);
        void RefreshStart() => start.Disabled = !CanStartLeadershipPlacement(teachers.GetSelectedId(), juniors.GetSelectedId());
        void RefreshJuniors()
        {
            juniors.Clear();
            var mentor = LeadershipEmployee(teachers.GetSelectedId());
            foreach (var e in people.Where(e => CanPairLeadership(mentor, e))) juniors.AddItem(LeadershipText("level", e.DisplayName, e.GetSkillLevel(SkillType.Program)), e.Id);
            empty.Visible = juniors.ItemCount == 0;
            RefreshStart();
        }
        teachers.ItemSelected += _ => RefreshJuniors();
        juniors.ItemSelected += _ => RefreshStart();
        RefreshJuniors();
    }
    private void DrawLeadershipIntel(Container detail, IndustryRivalFirm firm)
    {
        if (!CanFollowLeadershipIntel(firm)) return;
        var card = WorkspaceUi.Stack(6);
        detail.AddChild(card);
        DrawLeadershipIntelDetails(card, firm);
    }
    private void DrawLeadershipIntelDetails(VBoxContainer detail, IndustryRivalFirm firm)
    {
        int jobs = IndustryLeadershipState.SignalFee("jobs"), expo = IndustryLeadershipState.SignalFee("expo");
        // Older language packs describe four sources. Display the two current fee lines in those packs.
        string rates = Loc.Tr("industry.leadership.rates").Contains("{2")
            ? $"{RivalText("channel.jobs")} ¥{jobs:N0}　{RivalText("channel.expo")} ¥{expo:N0}"
            : LeadershipText("rates", jobs, expo);
        WorkspaceUi.Heading(detail, LeadershipText("coverage"), rates);
        var state = Leadership; int month = GameMonth;
        if (state.Coverage.Length > 0) detail.AddChild(WorkspaceUi.Text(LeadershipText("watching", state.Coverage)));
        bool following = state.Coverage == firm.Name;
        GovernanceButton(detail, LeadershipText(following ? "stop" : "follow", firm.Name), () => {
            if (month != GameMonth || !CanFollowLeadershipIntel(firm) || !ReferenceEquals(state, Leadership)) return;
            state.Coverage = following ? "" : firm.Name;
            WorkspaceUi.Clear(detail);
            DrawLeadershipIntelDetails(detail, firm);
        });
        foreach (var s in state.Signals.AsEnumerable().Reverse().Where(s => s.Firm == firm.Name && s.Source is "jobs" or "expo").Take(8))
        {
            string topic = IntelTopicName(s.Subject == "acquire" ? "corporate" : s.Subject, "move");
            detail.AddChild(WorkspaceUi.Text(LeadershipText("receipt", RivalDate(s.Quarter), RivalText("channel." + s.Source), topic, s.Cost)));
            string facts = s.Source == "expo" ? LeadershipText("expo", s.Low, s.High, RivalDate(s.Due)) : LeadershipText("jobs", s.Hiring, RivalDate(s.Due));
            detail.AddChild(WorkspaceUi.Text(facts));
            if (s.Resolved >= 0)
            {
                string date = RivalDate(s.Resolved), move = RivalText("move." + s.Outcome);
                string outcome = Loc.Tr("industry.leadership.outcome").Contains("{2") ? $"{date} · {move}" : LeadershipText("outcome", date, move);
                detail.AddChild(WorkspaceUi.Text(outcome));
            }
        }
    }
}

