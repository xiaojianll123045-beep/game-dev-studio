using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed partial class DmUi
    {
        private bool CanSell() => game.GetDmSurveyDepartment(company) is { Suspended: false, Plan.SellsServices: true };

        private void Survey(Container body)
        {
            switch (page)
            {
                case "request": Request(body, false); break;
                case "direction": Request(body, true); break;
                case "shop": Shop(body); break;
                case "contracts": Contracts(body, false); break;
                case "service": if (CanSell()) Contracts(body, true); break;
                default:
                    Links(Row(body), "shop", "contracts", "library", "manage");
                    var policy = game.GetDmAdvisorPolicy(company);
                    Text(body, Join(T(Presets[(int)policy.Preset]), Field("budget", Money(policy.BudgetCents)),
                        Field("escrow", Money(game.DmSurveyRestrictedCash(company)))));
                    WorkspaceUi.Heading(body, T("log"));
                    foreach (var a in Slice(body, game.GetDmAdvisorActivity(company).Reverse().ToArray()))
                        Text(body, Join(Date(a.Month), Field("version", a.Version), Display(a.Reason), Money(a.Cents)),
                            a.Alert ? WorkspaceUi.Warn : WorkspaceUi.Ink);
                    break;
            }
        }

        private void Shop(Container body)
        {
            var offers = game.GetDmSurveyOffers(company, game.GameMonth);
            ReportFilters(body, offers.Select(o => o.Preview).ToArray());
            foreach (var offer in Slice(body, offers.Where(o => Matches(o.Preview.Scope) &&
                (compareMonth == null || o.Preview.ObserveThrough == compareMonth) &&
                (source == null || o.Preview.Sources.Contains(source))).ToArray()))
            {
                var r = offer.Preview;
                var card = WorkspaceUi.Card(body, rail: Grade(r));
                WorkspaceUi.Heading(card, Join(offer.Supplier, Money(offer.Price)), ScopeText(r.Scope));
                Text(card, Join(Period(r), Method(r.Method), Field("confidence", Confidence(r)), r.Historical ? T("expiry") : null));
                Button(Row(card), "buy", () => Toggle(offer.Id));
                if (expanded != offer.Id) continue;
                Detail(card, r);
                string transaction = Guid.NewGuid().ToString("N");
                Button(Row(card), "confirm", () => Done(game.GetDmSurveyOffers(company, game.GameMonth).Any(o =>
                    o.Id == offer.Id && o.Price == offer.Price && o.Preview.Id == r.Id) &&
                    game.BuyDmSurveyReport(company, offer.Id, transaction), "library"), true);
            }
        }

        private static readonly string[] ContractStatus = ["requested", "quoted", "signed", "closed"];
        private static readonly string[] PeriodStatus = ["scheduled", "sampling", "analysis", "audit", "delivered", "disputed", "accepted", "refunded", "cancelled"];
        private static string ContractReason(string code) => code switch
        {
            "delivery" => T("deadline"),
            "coverage" => T("coverage"),
            "precision" => T("precision"),
            "cash" => Loc.Tr("industry_model.history.shortfall"),
            "sample-frame" => Loc.HasKey("dm.survey.warning.sample_frame") ? Loc.Tr("dm.survey.warning.sample_frame") : T("frame"),
            "sampling-cost" => Join(T("sampling"), T("cost")),
            "lock" => T("escrow"),
            "accepted" => T("accepted"),
            "buyer-cancelled" => T("cancelled"),
            _ => !string.IsNullOrEmpty(code) && Loc.HasKey(code) ? Loc.Tr(code) : T("unknown")
        };

        private void Contracts(Container body, bool seller)
        {
            var list = seller ? game.GetDmSurveyRequests(company) : game.GetDmSurveyContracts(company);
            if (seller)
            {
                Links(Row(body), "direction", "contracts", "library");
                var dept = game.GetDmSurveyDepartment(company);
                Text(body, Field("committed", Work(dept.Hold)));
            }
            foreach (var c in Slice(body, list))
            {
                var card = WorkspaceUi.Card(body);
                WorkspaceUi.Heading(card, Join(T(ContractStatus[(int)c.Status]), c.Buyer, c.Supplier), Join(c.Id, Field("version", c.QuoteVersion)));
                var actions = Row(card);
                Button(actions, "details", () => Toggle(c.Id), expanded == c.Id);
                if (!seller) Button(actions, "review", () => ReviewContract(c.Id));
                foreach (var p in c.Periods.Where(p => p.Warning?.Risks is { Length: > 0 }))
                    Text(card, Join(T("warning"), Field("period", p.Index + 1), Date(p.Warning.EarliestDelivery), Work(p.Warning.RemainingWork),
                        string.Join(", ", p.Warning.Risks.Select(risk => risk == "cash" && c.Supplier == company
                            ? Join(ContractReason(risk), Money(p.Warning.CashShortfall)) : ContractReason(risk)))), WorkspaceUi.Warn);
                if (expanded != c.Id) continue;
                foreach (var p in c.Periods)
                {
                    Text(card, Join(Field("period", p.Index + 1), Field("version", p.Version), T(PeriodStatus[(int)p.Status]), Field("escrow", Money(p.Escrow))));
                    Terms(card, p.Terms);
                    if (c.Status == DmSurveyContractStatus.Signed) PeriodActions(card, c, p);
                }
                if (seller) Quote(card, c);
                else if (c.Status == DmSurveyContractStatus.Quoted)
                    Button(Row(card), "sign", () => Done(game.ConfirmDmSurvey(company, c.Id, c.QuoteVersion), "contracts"), true)
                        .Disabled = c.Buyer == company ? c.BuyerConfirmed : c.SupplierConfirmed;
                if (!seller) foreach (var entry in game.GetDmSurveyLedger(company).Where(l => l.ContractId == c.Id))
                    Text(card, Join(Date(entry.Month), ContractReason(entry.Reason), Money(c.Buyer == company ? entry.BuyerCash : entry.SupplierCash)));
            }
        }

        private void Quote(Container card, DmSurveyContractView contract)
        {
            var prices = contract.Periods.Select(p => Amount(Row(card), "price", p.Terms.Price)).ToArray();
            Preview(card, preview =>
            {
                var terms = contract.Periods.Select((p, i) => p.Terms with { Price = Cents(prices[i].Value) }).ToArray();
                foreach (var t in terms) Terms(preview, t);
                Button(Row(preview), "quote", () => Done(game.QuoteDmSurvey(company, contract.Id, terms), "contracts"));
            });
        }

        private void PeriodActions(Container card, DmSurveyContractView c, DmSurveyPeriodView p)
        {
            Text(card, Join(Field("work", Work(p.Completed)), "/", Work(p.Required)));
            if (game.GetDmSurveyDelivery(company, c.Id, p.Index) is { } delivery) Detail(card, delivery);
            if (p.Escrow <= 0 || p.Status == DmSurveyPeriodStatus.Disputed) return;
            if (c.Buyer == company)
            {
                var row = Row(card);
                if (p.Status == DmSurveyPeriodStatus.Delivered)
                    Button(row, "accept", () => Done(game.AcceptDmSurvey(company, c.Id, p.Index, p.Version), "contracts"));
                if (p.Status == DmSurveyPeriodStatus.Delivered || game.GameMonth >= p.Terms.DeliveryMonth)
                    Button(row, "dispute", () => Done(game.DisputeDmSurvey(company, c.Id, p.Index, p.Version), "contracts"));
                var confirm = Row(card);
                Button(row, "cancel", () => confirm.Visible = !confirm.Visible);
                Text(confirm, Field("cancel", Money(p.Terms.CancellationLimit)));
                Button(confirm, "confirm", () => Done(game.CancelDmSurvey(company, c.Id, p.Index, p.Version), "contracts"));
                confirm.Visible = false;
            }
            if (p.Status == DmSurveyPeriodStatus.Delivered) return;
            if (p.Amendment is { } proposal)
            {
                if (proposal.Result != null) { Text(card, Field("amend", Display(proposal.Result))); return; }
                foreach (int index in Enumerable.Range(0, proposal.Candidates.Length))
                {
                    Terms(card, proposal.Candidates[index]);
                    Button(Row(card), "confirm", () => Done(game.ConfirmDmSurveyAmendment(company, c.Id, p.Index,
                        proposal.OldVersion, proposal.Id, index), "contracts"));
                }
                Button(Row(card), "decline", () => Done(game.RejectDmSurveyAmendment(company, c.Id, p.Index, proposal.Id), "contracts"));
                return;
            }
            var edit = WorkspaceUi.Stack();
            Button(Row(card), "amend", () => edit.Visible = !edit.Visible);
            edit.Visible = false;
            card.AddChild(edit);
            var fields = Row(edit);
            var price = Amount(fields, "price", p.Terms.Price);
            var guarantee = Amount(fields, "deposit", p.Terms.Guarantee);
            var deadline = MonthInput(fields, "deadline", p.Terms.DeliveryMonth, game.GameMonth);
            var samples = Number(fields, "sample", p.Terms.TargetEffectiveSamples, 1, 100000);
            Preview(edit, preview =>
            {
                var t = p.Terms with { Price = Cents(price.Value), Guarantee = Cents(guarantee.Value), DeliveryMonth = deadline(),
                    TargetEffectiveSamples = (int)samples.Value, AcceptanceMonth = Math.Max(deadline(), p.Terms.AcceptanceMonth),
                    DisputeEndMonth = Math.Max(deadline(), p.Terms.DisputeEndMonth) };
                Terms(preview, t);
                Text(preview, Field("delta", Money(t.Price - p.Terms.Price)));
                string id = Guid.NewGuid().ToString("N");
                Button(Row(preview), "submit", () => Done(game.ProposeDmSurveyAmendment(company, c.Id, p.Index, p.Version,
                    id, [t], p.Terms.AcceptanceMonth), "contracts"));
            });
        }
    }
}
