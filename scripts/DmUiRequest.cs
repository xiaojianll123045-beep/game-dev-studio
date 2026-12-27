using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed partial class DmUi
    {
        private string originalReport;
        private void BeginRequest(string reportId)
        {
            originalReport = reportId;
            Go("request");
        }

        private string[] DefaultAreas() => country != null ? [country] : region != null ?
            EconomicRegionCatalog.Economies(region).Select(e => e.Code).ToArray() : company == PlayerTechCompany ? [game.HomeEconomy ?? EconomicRegionCatalog.DefaultEconomy(game.HomeRegion)] : [];

        private static string Work(DmSurveyWork work) => Join(Field("sampling", work.Sampling), Field("analysis", work.Analysis), Field("audit", work.Review));

        private void Terms(Container host, DmSurveyTerms terms)
        {
            Text(host, Join(ScopeText(terms.Scope), terms.DecisionUse, Method(terms.Method)));
            Text(host, Join(Field("window", Date(terms.ObserveFrom) + " – " + Date(terms.ObserveThrough)), Field("sample", terms.TargetEffectiveSamples),
                Field("coverage", terms.MinimumCoverage.ToString("P0")), terms.Method == DmSurveyMethod.Probability ? Field("error", terms.MaximumError.ToString("P1")) : null));
            Text(host, Join(Field("start", Date(terms.StartMonth)), Field("deadline", Date(terms.DeliveryMonth)), Field("latest", Date(terms.LastUsefulMonth)),
                Field("acceptBy", Date(terms.AcceptanceMonth)), Field("disputeBy", Date(terms.DisputeEndMonth))));
            Text(host, Join(Field("price", Money(terms.Price)), Field("deposit", Money(terms.Guarantee)), Field("cancel", Money(terms.CancellationLimit))));
        }

        private Func<int> MonthInput(Container host, string key, int value, int min = 0)
        {
            var month = Number(host, key, value, min, game.GameMonth + 120);
            var caption = WorkspaceUi.Text(Date((int)month.Value), color: WorkspaceUi.Muted);
            month.GetParent().AddChild(caption);
            month.ValueChanged += v => caption.Text = Date((int)v);
            return () => (int)month.Value;
        }

        private void Request(Container body, bool internalBrief)
        {
            var current = internalBrief ? game.GetDmSurveyDepartment(company)?.Plan : null;
            var previous = current?.MonthlyBrief;
            var report = !internalBrief && originalReport != null ? Authorized().FirstOrDefault(r => r.Id == originalReport) : null;
            if (report == null) originalReport = null;
            var scope = report?.Scope ?? previous?.Scope;
            var topic = Row(body);
            var possible = Metrics.Select(m => MetricPrefix + m).ToList();
            if (scope != null && !possible.Contains(scope.Metric)) possible.Add(scope.Metric);
            string metric = scope?.Metric ?? possible[0];
            Pick(topic, "question", possible.Select(Display).ToArray(), possible.IndexOf(metric), i => metric = possible[i]);
            var purpose = Input(topic, "purpose", previous?.DecisionUse);
            var countries = Input(topic, "country", string.Join(",", scope?.Economies ?? DefaultAreas()));
            var platformId = Input(topic, "platform", scope == null ? platform : scope.Platform);
            var categoryId = Input(topic, "category", scope == null ? category : scope.Category);
            var audienceId = Input(topic, "segment", scope == null ? audience : scope.Audience);
            var method = report?.Method ?? previous?.Method ?? DmSurveyMethod.PublicFeedback;
            Pick(topic, "method", Enum.GetValues<DmSurveyMethod>().Select(Method).ToArray(), (int)method, i => method = (DmSurveyMethod)i);
            int now = game.GameMonth;
            var dates = Row(body);
            var from = MonthInput(dates, "from", report?.ObserveFrom ?? now);
            var through = MonthInput(dates, "through", report?.ObserveThrough ?? now);
            var start = MonthInput(dates, "start", now, now);
            var deadline = MonthInput(dates, "deadline", now + 1, now);
            var latest = MonthInput(dates, "latest", now + 2, now);
            var accept = MonthInput(dates, "acceptBy", now + 2, now);
            var dispute = MonthInput(dates, "disputeBy", now + 3, now);
            var fields = Row(body);
            var samples = Number(fields, "sample", previous?.TargetEffectiveSamples ?? 1, 1, 100000);
            var coverage = Number(fields, "coverage", (previous?.MinimumCoverage ?? 1) * 100, 0, 100, 0.1);
            var error = Number(fields, "error", (previous?.MaximumError ?? 0.05) * 100, 0, 100, 0.1);
            coverage.Suffix = error.Suffix = "%";
            var price = Amount(fields, "budget", previous?.Price ?? 100000);
            var guarantee = Amount(fields, "deposit", previous?.Guarantee ?? 0);
            var periods = internalBrief ? null : Number(fields, "period", 1, 1, 24);
            DmSurveyTerms Read() => new(new(metric, Parts(countries.Text), Clean(categoryId.Text), Clean(platformId.Text), Clean(audienceId.Text)),
                method, from(), through(), start(), deadline(), accept(), dispute(), latest(), (int)samples.Value,
                method == DmSurveyMethod.Probability ? error.Value / 100 : 1, coverage.Value / 100, Cents(price.Value), Cents(guarantee.Value),
                DecisionUse: Clean(purpose.Text));
            if (internalBrief) { Department(body, current, Read); return; }
            Preview(body, card =>
            {
                var term = Read();
                var offers = Enumerable.Range(0, (int)periods.Value).Select(i =>
                {
                    int shift = i * Math.Max(1, term.AcceptanceMonth - term.StartMonth + 1);
                    return term with { ObserveFrom = term.ObserveFrom + shift, ObserveThrough = term.ObserveThrough + shift,
                        StartMonth = term.StartMonth + shift, DeliveryMonth = term.DeliveryMonth + shift,
                        AcceptanceMonth = term.AcceptanceMonth + shift, DisputeEndMonth = term.DisputeEndMonth + shift, LastUsefulMonth = term.LastUsefulMonth + shift };
                }).ToArray();
                foreach (var t in offers) Terms(card, t);
                string id = "research-" + Guid.NewGuid().ToString("N");
                Button(Row(card), "submit", () => Done((originalReport == null || Authorized().Any(r => r.Id == originalReport)) &&
                    game.RequestDmSurvey(company, id, offers), "contracts"), true);
            });
            foreach (var service in game.GetDmSurveyServices(now).Where(s => s.Supplier != company))
                Text(body, Join(service.Supplier, string.Join(", ", service.Economies), string.Join(", ", service.Methods.Select(Method)), Work(service.Available)));
        }

        private static Func<DmSurveyWork> WorkInputs(Container body, string key, DmSurveyWork work)
        {
            WorkspaceUi.Heading(body, T(key));
            var row = Row(body);
            var sampling = Number(row, "sampling", work.Sampling);
            var analysis = Number(row, "analysis", work.Analysis);
            var review = Number(row, "audit", work.Review);
            return () => new((int)sampling.Value, (int)analysis.Value, (int)review.Value);
        }

        private void Department(Container body, DmSurveyDepartmentPlan current, Func<DmSurveyTerms> brief)
        {
            var monthly = WorkInputs(body, "work", current?.MonthlyHours ?? new DmSurveyWork(80, 55, 25));
            var reserved = WorkInputs(body, "internal", current?.InternalHours ?? new DmSurveyWork(30, 20, 10));
            var row = Row(body);
            var staff = Input(row, "staff", string.Join(",", current?.StaffIds ?? []));
            var monthlyCost = Amount(row, "cost", current?.MonthlyCost ?? 0);
            var cost = Amount(row, "sample", current?.CostPerSample ?? 0);
            var sell = Check(row, "service", current?.SellsServices == true);
            var auto = Check(row, "manage", current?.AutoManage == true);
            Preview(body, card =>
            {
                var t = brief();
                var ids = Parts(staff.Text);
                var plan = new DmSurveyDepartmentPlan(monthly(), reserved(), (current?.Economies ?? []).Union(t.Scope.Economies).ToArray(),
                    (current?.Methods ?? []).Append(t.Method).Distinct().ToArray(), sell.ButtonPressed, current?.Specialist == true,
                    Cents(monthlyCost.Value), Cents(cost.Value), current?.SurveySkill ?? 1, current?.AnalysisSkill ?? 1, current?.ReviewSkill ?? 1,
                    t, current?.Buffer ?? 0, ids.Length > 0 ? ids : null, current?.Attendance ?? 1, auto.ButtonPressed);
                Terms(card, t);
                Text(card, Join(Field("work", Work(plan.MonthlyHours)), Field("internal", Work(plan.InternalHours)), Field("cost", Money(plan.MonthlyCost))));
                Button(Row(card), "confirm", () => Done(game.ConfigureDmSurveyDepartment(company, plan), "direction"), true);
            });
        }
    }
}
