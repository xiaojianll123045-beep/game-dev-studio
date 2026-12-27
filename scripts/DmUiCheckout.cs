using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private sealed partial class DmUi
    {
        private static readonly string[] CheckoutQuestions = [DmUnitSurveyClassification.Purchased,
            DmUnitSurveyClassification.PaymentBlocked, DmUnitSurveyClassification.Stockout];

        private static string CheckoutLabel(string metric) => UnitMarketText(metric switch
        {
            DmUnitSurveyClassification.Purchased => "paid",
            DmUnitSurveyClassification.PaymentBlocked => "blocked",
            DmUnitSurveyClassification.Stockout => "stockout",
            _ => "sales"
        });

        private static bool CheckoutScope(DmSurveyScope s) => DmUnitSurveyClassification.IsMetric(s.Metric) &&
            s.Category == DmUnitSurveyClassification.Category && s.Platform == nameof(Platform.PC) && s.Audience == "household";

        private static bool CheckoutResult(DmSurveyReportView r) => CheckoutScope(r.Scope) && !r.Public &&
            r.Method == DmSurveyMethod.Convenience && r.RespondentsOnly && r.Respondents > 0 && r.EffectiveSamples > 0 &&
            r.Estimate is >= 0 and <= 1 && r.Sources is [DmUnitSurveyConsent.Source] &&
            r.Frames is [DmUnitSurveyClassification.Frame] && r.Eligibility is [DmUnitSurveyClassification.Eligibility];

        // Intersect with the authorized report list. A contract by itself never grants access.
        private DmSurveyReportView[] SignedReports(DmSurveyReportView[] reports)
        {
            if (!reports.Any(r => DmUnitSurveyClassification.IsMetric(r.Scope.Metric))) return reports;
            var periods = game.GetDmSurveyContracts(company).Where(c => c.BuyerConfirmed && c.SupplierConfirmed &&
                c.Status is DmSurveyContractStatus.Signed or DmSurveyContractStatus.Closed)
                .SelectMany(c => c.Periods).Where(p => p.Status == DmSurveyPeriodStatus.Accepted && p.ReportId != null &&
                    p.Terms.Method == DmSurveyMethod.Convenience && CheckoutScope(p.Terms.Scope))
                .ToLookup(p => p.ReportId, p => p.Terms);
            return reports.Where(r => !DmUnitSurveyClassification.IsMetric(r.Scope.Metric) ||
                !r.Public && CheckoutScope(r.Scope) && r.Method == DmSurveyMethod.Convenience &&
                (r.Sources.Length == 0 || r.Sources is [DmUnitSurveyConsent.Source]) && periods[r.Id].Any(t =>
                    t.Scope.Metric == r.Scope.Metric && t.Scope.Economies.SequenceEqual(r.Scope.Economies) &&
                    t.ObserveFrom == r.ObserveFrom && t.ObserveThrough == r.ObserveThrough &&
                    t.StartMonth <= r.ObserveThrough && r.ObserveThrough <= r.PublishedMonth &&
                    r.PublishedMonth <= t.DeliveryMonth)).ToArray();
        }

        private static string CheckoutDescription() => Join(Field("source", Display(DmUnitSurveyConsent.Source)),
            Field("frame", Display(DmUnitSurveyClassification.Frame)),
            Field("eligibility", Display(DmUnitSurveyClassification.Eligibility)));

        private void CheckoutRequest(Container body, DmSurveyReportView prior = null)
        {
            var card = WorkspaceUi.Card(body);
            var editor = WorkspaceUi.Stack();
            var header = Row(card);
            Text(header, Join(UnitMarketText("sales"), UnitMarketText("households"), nameof(Platform.PC)));
            Button(header, "request", () => editor.Visible = !editor.Visible);
            editor.Visible = false;
            card.AddChild(editor);
            Text(editor, Join(Method(DmSurveyMethod.Convenience), T("respondentsOnly")), WorkspaceUi.Muted);
            Text(editor, CheckoutDescription(), WorkspaceUi.Muted);
            var row = Row(editor);
            int question = prior == null ? 0 : Array.IndexOf(CheckoutQuestions, prior.Scope.Metric);
            Pick(row, "question", CheckoutQuestions.Select(CheckoutLabel).ToArray(), question, i => question = i);
            var economies = EconomicRegionCatalog.ActiveIds.Where(id => region == null || id == region)
                .SelectMany(EconomicRegionCatalog.Economies).Select(e => e.Code).Where(e => country == null || e == country)
                .Distinct().Order(StringComparer.Ordinal).ToArray();
            if (economies.Length == 0) { Text(editor, T("unknown")); return; }
            string initial = prior?.Scope.Economies.FirstOrDefault() ?? DefaultAreas().FirstOrDefault();
            int market = Math.Max(0, Array.IndexOf(economies, initial));
            Pick(row, "country", economies, market, i => market = i);
            int now = game.GameMonth;
            var start = MonthInput(row, "start", now + 1, now);
            var through = MonthInput(row, "through", now + 1, now);
            var delivery = MonthInput(row, "deadline", now + 2, now);
            var samples = Number(row, "sample", 1, 1, 100000);
            var budget = Amount(row, "budget", 100000);
            Preview(editor, preview =>
            {
                if (start() > through() || through() > delivery() || delivery() > now + 118 || Cents(budget.Value) <= 0)
                {
                    Text(preview, T("failed"), WorkspaceUi.Warn);
                    return;
                }
                var scope = new DmSurveyScope(CheckoutQuestions[question], [economies[market]],
                    DmUnitSurveyClassification.Category, nameof(Platform.PC), "household");
                var terms = new DmSurveyTerms(scope, DmSurveyMethod.Convenience, start(), through(), start(), delivery(),
                    delivery() + 1, delivery() + 2, delivery(), (int)samples.Value, 1, 1, Cents(budget.Value), 0);
                Terms(preview, terms);
                string id = "research-" + Guid.NewGuid().ToString("N");
                Button(Row(preview), "submit", () => Done(game.GameMonth == now &&
                    (prior == null || Authorized().Any(r => r.Id == prior.Id)) &&
                    game.RequestDmSurvey(company, id, [terms]), "contracts"), true);
            });
        }
    }
}
