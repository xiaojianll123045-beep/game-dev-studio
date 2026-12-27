using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed partial class DmUi
    {
        private int sortIndex, salesMonths = 6;
        private DmAdvisorDemand demand = DmAdvisorDemand.PayableOrders;
        private static readonly string[] Sorts = ["demand", "serviceable", "profit", "chance"];
        private static readonly string[] Actions = ["observe", "pilot", "request", "prepare", "defer"];
        private static readonly string[] Constraints = ["empty", "noPlan", "channel", "capacity", "window", "reserve", "risk"];
        private static string Range(DmAdvisorRange? value, string format = "N0", decimal scale = 1)
        {
            if (value is not { } band) return T("unknown");
            string low = (band.Low / scale).ToString(format), high = (band.High / scale).ToString(format);
            return low == high ? low : low + " – " + high;
        }

        private int? Rank(DmAdvisorRow r) => sortIndex switch
        {
            0 => r.DemandRank, 1 => r.ServiceRank, 2 => r.ProfitRank, _ => r.ProbabilityRank
        };

        private void Advice(Container body)
        {
            var options = Row(body);
            Geography(options);
            var scopes = game.GetDmAdvisorRanking(company, null).Rows.Select(r => r.Scope).ToArray();
            if (!scopes.Any(s => s.PlatformId == platform)) platform = null;
            if (!scopes.Any(s => s.Category == category)) category = null;
            Filter(options, "platform", scopes.Select(s => s.PlatformId), platform, v => platform = v);
            Filter(options, "category", scopes.Select(s => s.Category), category, v => category = v);
            var sort = Row(body);
            Pick(sort, "sort", Sorts.Select(T).ToArray(), sortIndex, i => { sortIndex = i; Go(page); });
            Pick(sort, "demand", [T("people"), T("intent"), T("payable")], (int)demand, i => { demand = (DmAdvisorDemand)i; Go(page); });
            var months = Number(sort, "months", salesMonths, 1, 120);
            Button(sort, "recalculate", () => { salesMonths = (int)months.Value; Go(page); });
            var query = new DmAdvisorQuery(country, region, platform, category, demand, salesMonths);
            var ranking = game.GetDmAdvisorRanking(company, null, query);
            Text(body, Field("cutoff", Date(ranking.ClosedMonth)), WorkspaceUi.Muted);
            var reports = Authorized().ToLookup(r => r.Id);
            foreach (var r in Slice(body, ranking.Rows.OrderBy(r => Rank(r) ?? int.MaxValue).ToArray()))
            {
                var card = WorkspaceUi.Card(body);
                var s = r.Scope;
                WorkspaceUi.Heading(card, Join(Rank(r) is int rank ? $"#{rank}" : "—", T(Actions[(int)r.Action]),
                    s.EconomyId, s.RegionId, s.PlatformId, s.Category), string.Join(" · ", r.Constraints.Select(c => T(Constraints[(int)c]))));
                Text(card, Join(Field("demand", Range(r.Demand)), Field("serviceable", Range(r.ServiceableDemand)),
                    Field("profit", Range(r.ExpectedProfitCents, "N2", 100))));
                Text(card, Join(T("risk"), Field("chance", Range(r.ProfitProbability, "P1")),
                    Field("cash", Range(r.LowestCashCents, "N2", 100)), Field("downside", Range(r.DownsideProfitCents, "N2", 100))));
                Text(card, Join(r.ReleaseMonth is int start ? Field("release", Date(start)) : null,
                    r.LastUsefulMonth is int last ? Field("latest", Date(last)) : null,
                    r.WorstPaybackMonths is int payback ? Field("payback", payback) : null,
                    r.LandedUnitPriceCents is long price ? Field("price", Money(price)) : null));
                var links = Row(card);
                Button(links, "request", () =>
                {
                    var check = game.RecheckDmAdvisorOpportunity(company, null, query, r);
                    if (check.Current == null || check.NeedsConfirmation)
                    {
                        notice = "recalculate";
                        Draw();
                        return;
                    }
                    country = s.EconomyId; region = s.RegionId; platform = s.PlatformId; category = s.Category;
                    BeginRequest(null);
                });
                Button(links, "evidence", () => Toggle(r.Id), expanded == r.Id);
                Links(links, "review");
                if (expanded != r.Id) continue;
                if (r.Evidence.Count == 0) Text(card, Field("confidence", T("unknown")));
                foreach (var citation in r.Evidence)
                {
                    Text(card, Join(Display(citation.Source), Field("window", Date(citation.ObservedMonth)), Field("visible", Date(citation.VisibleMonth))));
                    foreach (var report in reports[citation.Id])
                    {
                        var proof = WorkspaceUi.Card(card, rail: Grade(report));
                        Text(proof, Field("confidence", Confidence(report)));
                        Detail(proof, report);
                    }
                }
            }
        }
    }
}
