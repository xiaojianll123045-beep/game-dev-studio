using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed partial class DmUi
    {
        private string region, country, platform, category, audience, source;
        private int? compareMonth;
        private bool series, filters;
        private static string Join(params string[] values) => string.Join(" · ", values.Where(v => !string.IsNullOrWhiteSpace(v)));
        private static string Display(string value) => value switch
        {
            null or "" => "—",
            "household" => UnitMarketText("households"),
            DmUnitSurveyClassification.Category => T("hardware"),
            DmUnitSurveyConsent.Source or DmUnitSurveyClassification.Frame or DmUnitSurveyClassification.Eligibility =>
                Loc.HasKey(value) ? Loc.Tr(value) : T("unknown"),
            _ when DmUnitSurveyClassification.IsMetric(value) => CheckoutLabel(value),
            _ => Loc.HasKey(value) ? Loc.Tr(value) : value
        };
        private static string Method(DmSurveyMethod method) => T(method switch
        {
            DmSurveyMethod.Probability => "probability", DmSurveyMethod.Convenience => "convenience", _ => "feedback"
        });

        private void Filter(Container host, string key, IEnumerable<string> options, string current, Action<string> update,
            Func<string, string> label = null)
        {
            var values = options.Where(v => !string.IsNullOrEmpty(v)).Distinct().OrderBy(v => v, StringComparer.Ordinal).ToArray();
            var labels = values.Select(label ?? Display).Prepend(T(key == "region" ? "global" : "all")).ToArray();
            Pick(host, key, labels, Array.IndexOf(values, current) + 1, i => { update(i == 0 ? null : values[i - 1]); Go(page); });
        }

        private void Geography(Container row)
        {
            Filter(row, "region", EconomicRegionCatalog.ActiveIds, region, v => { region = v; country = null; }, EconomicRegionCatalog.Label);
            var codes = EconomicRegionCatalog.ActiveIds.Where(r => region == null || r == region)
                .SelectMany(EconomicRegionCatalog.Economies).Select(e => e.Code);
            Filter(row, "country", codes, country, v => country = v);
        }

        private bool Matches(DmSurveyScope scope) =>
            (country == null || scope.Economies.Contains(country)) &&
            (region == null || scope.Economies.Any(e => EconomicRegionCatalog.ForEconomy(e) == region)) &&
            (platform == null || scope.Platform == platform) && (category == null || scope.Category == category) &&
            (audience == null || scope.Audience == audience);

        private void ReportFilters(Container body, DmSurveyReportView[] reports)
        {
            var controls = Row(body);
            Button(controls, "filters", () => { filters = !filters; Draw(); }, filters);
            if (page != "shop") Links(controls, "brief", "monthly");
            if (page is "trends" or "competition")
            {
                Button(controls, "snapshot", () => { series = false; Go(page); }, !series);
                Button(controls, "series", () => { series = true; Go(page); }, series);
            }
            if (!reports.Any(r => r.Scope.Audience == audience)) audience = null;
            if (!reports.Any(r => r.Scope.Platform == platform)) platform = null;
            if (!reports.Any(r => r.Scope.Category == category)) category = null;
            if (!reports.Any(r => r.Sources.Contains(source))) source = null;
            int[] months = reports.Select(r => r.ObserveThrough).Distinct().OrderDescending().ToArray();
            if (!months.Contains(compareMonth ?? -1)) compareMonth = null;
            if (!filters)
            {
                Text(body, Join(region == null ? T("global") : EconomicRegionCatalog.Label(region), country, platform,
                    category == null ? null : Display(category), audience == null ? null : Display(audience), source == null ? null : Display(source)));
                return;
            }
            var row = Row(body);
            Geography(row);
            Filter(row, "platform", reports.Select(r => r.Scope.Platform), platform, v => platform = v);
            Filter(row, "category", reports.Select(r => r.Scope.Category), category, v => category = v);
            Filter(row, "segment", reports.Select(r => r.Scope.Audience), audience, v => audience = v);
            Filter(row, "source", reports.SelectMany(r => r.Sources), source, v => source = v);
            Pick(row, page == "shop" ? "window" : "compare", months.Select(Date).Prepend(T("all")).ToArray(),
                Array.IndexOf(months, compareMonth ?? -1) + 1, i => { compareMonth = i == 0 ? null : months[i - 1]; Go(page); });
        }

        private static string ScopeText(DmSurveyScope s) => Join(Display(s.Metric), string.Join(", ", s.Economies), s.Platform,
            s.Category == null ? null : Display(s.Category), s.Audience == null ? null : Display(s.Audience));
        // A report publishes one estimate for its entire scope. Coverage alone is not a local breakdown.
        private bool LocalFilter => page != "contracts" && (country != null || region != null);
        private string LocalLabel => country ?? EconomicRegionCatalog.Label(region);
        private bool InSelection(string economy) => (country == null || economy == country) &&
            (region == null || EconomicRegionCatalog.ForEconomy(economy) == region);
        private static bool Covered(DmSurveyReportView r, string economy) =>
            r.CoveredEconomies.Contains(economy) && !r.MissingEconomies.Contains(economy);

        private bool CanShowEstimate(DmSurveyReportView r)
        {
            if (DmUnitSurveyClassification.IsMetric(r.Scope.Metric) && !CheckoutResult(r)) return false;
            if (!LocalFilter) return true;
            var target = r.Scope.Economies;
            if (target.Length == 0 || r.MissingEconomies.Length != 0 || !target.All(e => InSelection(e) && Covered(r, e)) ||
                !r.CoveredEconomies.All(e => target.Contains(e))) return false;
            return country != null ? target.Length == 1 : EconomicRegionCatalog.Economies(region).All(e => target.Contains(e.Code));
        }

        private string LocalStatus(DmSurveyReportView r)
        {
            if (!LocalFilter) return T("unknown");
            var selected = r.Scope.Economies.Where(InSelection).ToArray();
            var covered = selected.Where(e => Covered(r, e)).ToArray();
            var missing = selected.Except(covered).ToArray();
            return Join(LocalLabel, T("unknown"), covered.Length > 0 ? Field("coverage", string.Join(", ", covered)) : null,
                missing.Length > 0 ? Field("gaps", string.Join(", ", missing)) : null);
        }

        private DmSurveyConfidence VisibleConfidence(DmSurveyReportView r) =>
            !CanShowEstimate(r) ? DmSurveyConfidence.Unknown : CheckoutScope(r.Scope) && r.Confidence == DmSurveyConfidence.Representative
                ? DmSurveyConfidence.Directional : r.Confidence;
        private string Confidence(DmSurveyReportView r) => T(VisibleConfidence(r) switch
        {
            DmSurveyConfidence.Representative => "strong", DmSurveyConfidence.Directional => "limited", _ => "unknown"
        });
        private Color Grade(DmSurveyReportView r) => VisibleConfidence(r) switch
        {
            DmSurveyConfidence.Representative => new Color("278658"), DmSurveyConfidence.Directional => new Color("d69b24"),
            _ => new Color("80888b")
        };

        private string Period(DmSurveyReportView r) => Date(r.ObserveFrom) + " – " + Date(r.ObserveThrough);
        private static string Estimate(DmSurveyReportView r) => r.Estimate is double value ? value.ToString("P1") : Display(r.Finding);

        private void Detail(Container card, DmSurveyReportView r)
        {
            Text(card, Field("region", string.Join(", ", r.Scope.Economies)), WorkspaceUi.Muted);
            Text(card, Join(Field("window", Period(r)), Field("visible", Date(r.PublishedMonth)), Field("method", Method(r.Method))));
            if (DmUnitSurveyClassification.IsMetric(r.Scope.Metric))
            {
                Text(card, T("respondentsOnly"), WorkspaceUi.Warn);
                if (!CanShowEstimate(r)) { Text(card, LocalStatus(r), WorkspaceUi.Muted); return; }
                Text(card, CheckoutDescription());
                Text(card, Join(Field("respondents", r.Respondents.Value.ToString("N0")),
                    Field("sample", r.EffectiveSamples.Value.ToString("N1")), Field("coverage", string.Join(", ", r.CoveredEconomies))));
                if (r.MissingEconomies.Length > 0) Text(card, Field("gaps", string.Join(", ", r.MissingEconomies)), WorkspaceUi.Warn);
                return;
            }
            if (!CanShowEstimate(r))
            {
                Text(card, LocalStatus(r), WorkspaceUi.Muted);
                return;
            }
            Text(card, Join(Field("access", T(r.Public ? "brief" : "authorized")), Field("source", string.Join(", ", r.Sources.Select(Display)))));
            Text(card, Join(Field("sample", r.EffectiveSamples?.ToString("N1") ?? "—"), Field("respondents", r.Respondents?.ToString("N0") ?? "—"),
                Field("coverage", r.Coverage.ToString("P1")), string.Join(", ", r.CoveredEconomies)));
            if (r.MissingEconomies.Length > 0) Text(card, Field("gaps", string.Join(", ", r.MissingEconomies)), WorkspaceUi.Warn);
            if (r.Lower is double low && r.Upper is double high) Text(card, Field("interval", $"{low:P1} – {high:P1}"));
            if (r.SamplingError is double error) Text(card, Field("error", $"±{error:P1}"));
            if (r.RespondentsOnly) Text(card, T("respondentsOnly"), WorkspaceUi.Warn);
            Text(card, Join(Field("frame", string.Join(", ", r.Frames.Select(Display))), Field("eligibility", string.Join(", ", r.Eligibility.Select(Display)))));
            Text(card, Join(Field("weighting", Display(r.Weighting)), r.PositiveWeight is double a && r.TotalWeight is double b ? $"{a:N1} / {b:N1}" : null,
                string.Join(", ", r.GeographyVersions)), WorkspaceUi.Muted);
        }

        private void ReportCard(Container body, DmSurveyReportView r, DmSurveyReportView[] visible)
        {
            var card = WorkspaceUi.Card(body, rail: Grade(r));
            bool show = CanShowEstimate(r);
            bool checkout = CheckoutScope(r.Scope);
            string title = checkout ? Join(T("respondentsOnly"), show ? Estimate(r) : LocalStatus(r)) :
                show ? Join(Display(r.Finding), r.Estimate?.ToString("P1")) : LocalStatus(r);
            WorkspaceUi.Heading(card, title, ScopeText(r.Scope));
            Text(card, Join(Field("confidence", Confidence(r)), Field("window", Period(r)), T(r.Public ? "brief" : "authorized")));
            if (r.Historical) Text(card, T("expiry"), WorkspaceUi.Warn);
            var actions = Row(card);
            if (!checkout) Button(actions, "request", () => BeginRequest(r.Id));
            Button(actions, "evidence", () => Toggle(r.Id), expanded == r.Id);
            if (expanded != r.Id) return;
            Detail(card, r);
            if (checkout) CheckoutRequest(card, r);
            if (!checkout && page == "library" && CanSell() && !r.Public)
            {
                var listing = Row(card);
                var price = Amount(listing, "price", 0);
                string offerId = Guid.NewGuid().ToString("N");
                Button(listing, "submit", () => Done(Authorized().Any(a => a.Id == r.Id) &&
                    game.ListDmSurveyReport(company, r.Id, offerId, Cents(price.Value), false), "library"));
            }
            // Compare only published observations with the same scope, method and geography version.
            if (!show) return;
            var prior = visible.FirstOrDefault(p => p.ObserveThrough < r.ObserveFrom && CanShowEstimate(p) &&
                (compareMonth == null || p.ObserveThrough == compareMonth) && p.Method == r.Method &&
                p.Scope.Metric == r.Scope.Metric && p.Scope.Platform == r.Scope.Platform && p.Scope.Category == r.Scope.Category &&
                p.Scope.Audience == r.Scope.Audience && p.Scope.Economies.SequenceEqual(r.Scope.Economies) &&
                p.CoveredEconomies.SequenceEqual(r.CoveredEconomies) && p.MissingEconomies.SequenceEqual(r.MissingEconomies) &&
                p.GeographyVersions.SequenceEqual(r.GeographyVersions) && p.Sources.SequenceEqual(r.Sources));
            if (prior != null) Text(card, Field("change", Join(Period(prior), Estimate(prior), "→", Estimate(r))));
        }

        private const string MetricPrefix = "dm.survey.metric.";
        private static readonly string[] Metrics = ["demand", "experience", "availability", "compatibility", "price", "service"];
        private DmSurveyReportView[] Authorized() => SignedReports(game.GetDmSurveyReports(company, null, game.GameMonth)
            .OrderByDescending(r => r.ObserveThrough).ThenByDescending(r => r.PublishedMonth).ToArray());

        private bool Relevant(DmSurveyReportView report)
        {
            string metric = report.Scope.Metric.Split('.').Last();
            return page switch
            {
                "reputation" or "product" => metric is "experience" or "service",
                "brand" => metric is "service" or "experience" && report.Scope.Category == null,
                "competition" or "rivals" => metric is "availability" or "price",
                "hardware" => metric is "compatibility" or "availability" || CheckoutScope(report.Scope),
                "software" => metric is "compatibility" or "service" || report.Scope.Category == "software",
                "consumers" => metric is "price" or "experience",
                "demand" => metric == "demand",
                "brief" => report.Public,
                "monthly" => !report.Public,
                _ => true
            };
        }

        private void Reports(Container body)
        {
            var all = Authorized();
            if (page == "opportunities") Links(Row(body), "advice", "overview", "demand", "consumers", "hardware", "software");
            if (page == "reputation") Links(Row(body), "brand", "product");
            if (page == "competition") Links(Row(body), "rivals", "trends");
            ReportFilters(body, all);
            if (page == "hardware") CheckoutRequest(body);
            var visible = all.Where(r => Relevant(r) && Matches(r.Scope) && (source == null || r.Sources.Contains(source))).ToArray();
            if (LocalFilter && visible.Length == 0) Text(body, Join(LocalLabel, T("unknown")), WorkspaceUi.Muted);
            if (visible.Length > 0)
            {
                Text(body, Join(Field("cutoff", Date(visible.Max(r => r.PublishedMonth))), Field("window", Period(visible[0])),
                    Field("source", string.Join(", ", visible[0].Sources.Select(Display)))), WorkspaceUi.Muted);
                if (visible.All(r => r.Public) && page == "opportunities") WorkspaceUi.Heading(body, T("brief"));
            }
            var results = page switch
            {
                "monthly" => visible.GroupBy(r => r.PublishedMonth).MaxBy(g => g.Key)?.ToArray() ?? [],
                "library" => visible,
                "trends" or "competition" when series => visible.Where(CanShowEstimate).OrderBy(r => r.ObserveThrough).ToArray(),
                _ => visible.DistinctBy(r => (r.Scope.Metric, r.Scope.Category, r.Scope.Platform, r.Scope.Audience,
                    string.Join(",", r.Scope.Economies), r.Public, string.Join(",", r.Sources))).ToArray()
            };
            if (visible.Length > 0 && results.Length == 0)
            {
                Text(body, LocalStatus(visible[0]), WorkspaceUi.Muted);
                return;
            }
            foreach (var report in Slice(body, results)) ReportCard(body, report, visible);
        }
    }
}
