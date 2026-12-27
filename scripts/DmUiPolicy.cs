using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed partial class DmUi
    {
        private static readonly string[] Presets = ["free", "low", "normal", "aggressive", "full", "custom"];
        private static readonly string[] Levels = ["unknown", "limited", "strong"];
        private static string Yes(bool value) => T(value ? "yes" : "no");

        private Func<DmAdvisorTopic[]> TopicEditor(Container body, DmAdvisorTopic[] topics)
        {
            var rows = new List<Func<DmAdvisorTopic>>();
            void Add(DmAdvisorTopic topic)
            {
                var card = WorkspaceUi.Card(body);
                var fields = Row(card);
                var metric = Input(fields, "question", topic.Metric);
                var economy = Input(fields, "country", topic.EconomyId);
                var category = Input(fields, "category", topic.Category);
                var platform = Input(fields, "platform", topic.PlatformId);
                var priority = Number(fields, "priority", topic.Priority);
                var samples = Number(fields, "sample", topic.MinimumEffectiveSamples);
                var cap = Amount(fields, "budget", topic.MaximumCents == long.MaxValue ? 0 : topic.MaximumCents);
                var level = topic.MinimumConfidence;
                Pick(fields, "confidence", Levels.Select(T).ToArray(), (int)level, i => level = (DmSurveyConfidence)i);
                var required = Check(fields, "minimum", topic.Required);
                var unlimited = Check(fields, "all", topic.MaximumCents == long.MaxValue);
                DmAdvisorTopic Read() => new(metric.Text.Trim(), Clean(economy.Text), Clean(category.Text), Clean(platform.Text),
                    required.ButtonPressed, (int)priority.Value, unlimited.ButtonPressed ? long.MaxValue : Cents(cap.Value), level, (int)samples.Value);
                rows.Add(Read);
                Button(fields, "remove", () => { rows.Remove(Read); card.GetParent().QueueFree(); });
            }
            Button(Row(body), "add", () => Add(new DmAdvisorTopic(MetricPrefix + Metrics[0])));
            foreach (var topic in topics) Add(topic);
            return () => rows.Select(read => read()).ToArray();
        }

        private void Manage(Container body)
        {
            var policy = game.GetDmAdvisorPolicy(company) ?? new DmAdvisorPolicy();
            var preset = policy.Preset;
            var settings = Row(body);
            Pick(settings, "preset", Presets.Select(T).ToArray(), (int)preset, i => preset = (DmAdvisorPreset)i);
            var budget = Amount(settings, "budget", policy.BudgetCents);
            var reserve = Amount(settings, "reserve", policy.ReserveCents);
            var interval = Number(settings, "frequency", policy.IntervalMonths, 1, 24);
            var suppliers = Input(settings, "renewal", string.Join(",", policy.RenewalSuppliers));
            var renew = Amount(settings, "limit", policy.MaximumRenewalCents);
            var delta = Amount(settings, "delta", policy.MaximumAmendmentDeltaCents);
            var toggles = Row(body);
            var enabled = Check(toggles, "enabled", policy.Enabled);
            var rush = Check(toggles, "rush", policy.AllowRush);
            var amendments = Check(toggles, "amend", policy.AllowAmendments);
            var narrower = Check(toggles, "narrow", policy.AllowNarrowerScope);
            WorkspaceUi.Heading(body, T("custom"), string.Join(" · ", Metrics.Select(m => MetricPrefix + m)));
            var editor = WorkspaceUi.Stack();
            body.AddChild(editor);
            var topics = TopicEditor(editor, policy.Topics);
            Preview(body, card =>
            {
                var proposal = policy with { Preset = preset, Enabled = enabled.ButtonPressed, BudgetCents = Cents(budget.Value),
                    ReserveCents = Cents(reserve.Value), IntervalMonths = (int)interval.Value, Topics = topics(),
                    RenewalSuppliers = Parts(suppliers.Text), MaximumRenewalCents = Cents(renew.Value), AllowRush = rush.ButtonPressed,
                    AllowAmendments = amendments.ButtonPressed, AllowNarrowerScope = narrower.ButtonPressed, MaximumAmendmentDeltaCents = Cents(delta.Value) };
                var plan = game.PreviewDmAdvisorPolicy(company, proposal);
                if (plan == null) { Text(card, T("failed"), WorkspaceUi.Warn); return; }
                WorkspaceUi.Heading(card, Join(T(Presets[(int)proposal.Preset]), Field("enabled", Yes(proposal.Enabled)), Field("version", policy.Version)));
                Text(card, Join(Field("budget", Money(proposal.BudgetCents)), Field("reserve", Money(proposal.ReserveCents)), Field("frequency", proposal.IntervalMonths)));
                Text(card, Join(Field("committed", Money(plan.CommittedCents)), Field("available", Money(plan.AvailableCents)), Field("planned", Money(plan.PlannedCents))));
                Text(card, Join(Field("renewal", string.Join(", ", proposal.RenewalSuppliers)), Field("limit", Money(proposal.MaximumRenewalCents)),
                    Field("amend", Yes(proposal.AllowAmendments)), Field("delta", Money(proposal.MaximumAmendmentDeltaCents)),
                    Field("narrow", Yes(proposal.AllowNarrowerScope)), Field("rush", Yes(proposal.AllowRush))));
                foreach (var t in plan.Topics)
                    Text(card, Join(t.Required ? T("minimum") : null, Display(t.Metric), t.EconomyId, t.PlatformId, t.Category,
                        T(Levels[(int)t.MinimumConfidence]), Field("sample", t.MinimumEffectiveSamples), Field("priority", t.Priority),
                        t.MaximumCents == long.MaxValue ? null : Field("budget", Money(t.MaximumCents)), plan.CoverageGaps.Contains(t) ? T("gaps") : null));
                foreach (var alert in plan.Alerts) Text(card, Field("warning", Display(alert)), WorkspaceUi.Warn);
                Button(Row(card), "confirm", () => Done(game.SetDmAdvisorPolicy(company, proposal, policy.Version), "manage"), true);
            });
        }
    }
}
