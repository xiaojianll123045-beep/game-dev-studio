using System;
using System.Linq;
using Godot;

public partial class DevMenu
{
    private string U03Party(string id) => id == EmpireFrame.Player ? _gm.Founder.CompanyName : id;

    private void U03Takeover(Container card, OriginalProductOrder order)
    {
        var outgoing = order.Producer == EmpireFrame.Player ? order.Contractor : order.Producer;
        var parties = U03Studios().Where(s => s.Name != outgoing).Select(s => s.Name).ToArray();
        U03Link(card, "Replace", Loc.Tr("engine.staff.change"), () => U03Page("u03_original_takeover", order.Title, U03Original, body => {
            WorkspaceUi.Heading(body, outgoing + " →");
            Action update = null;
            var picker = U03Pick(body, parties, () => update?.Invoke());
            update = U03Offer(body, () => {
                var name = parties.ElementAtOrDefault(picker.Selected);
                var (q, reason) = _gm.PreviewOriginalTakeover(EmpireFrame.Player, order.Id, outgoing, name);
                return new(q == null ? "" : $"{U03Party(q.Continuation.Producer)} · {U03Money(q.ProducerCost)} · {U03Text("work")} {q.ProducerWork:N1}\n{U03Party(q.Continuation.Contractor)} · {U03Money(q.ContractorCost)} · {U03Text("work")} {q.ContractorWork:N1}\n{U03End((int)q.Deadline)}", reason, () => _gm.TakeOverOriginalProduct(EmpireFrame.Player, outgoing, q));
            }, U03Original);
        }));
    }

    private void U03Rights(Container card, OriginalProductOrder order)
    {
        U03Link(card, "Rights", Loc.Tr("industry.catalogue.license"), () => U03Page("u03_original_rights", order.Title, U03Original, body => {
            var others = U03Studios().Select(s => s.Name).ToArray();
            var parties = others.Prepend(EmpireFrame.Player).ToArray();
            var targets = _gm.ListOriginalPortTargets(order.Id);
            Action update = null;
            body.AddChild(WorkspaceUi.Text(string.Join(" · ", new[] { order.RightsOwner, order.CoOwner }.Where(s => s != null).Select(U03Party))));
            var kind = U03Pick(body, new[] { Loc.Tr("devmenu.buyout"), Loc.Tr("devmenu.sequel"), Loc.Tr("industry.catalogue.port") }, () => update?.Invoke());
            var recipient = U03Pick(body, parties.Select(U03Party), () => update?.Invoke());
            var contractor = U03Pick(body, others, () => update?.Invoke());
            var target = U03Pick(body, targets.Select(p => p.Name).Prepend("—"), () => update?.Invoke());
            var title = new LineEdit { PlaceholderText = U03Text("titles") };
            body.AddChild(title);
            update = U03Offer(body, () => {
                var mode = (OriginalDispositionKind)kind.Selected;
                var who = parties[recipient.Selected];
                title.Visible = mode != OriginalDispositionKind.Assignment;
                target.Visible = mode == OriginalDispositionKind.Port;
                contractor.Visible = title.Visible && who == EmpireFrame.Player && order.RightsOwner == who;
                var req = new OriginalDispositionRequest(order.Id, mode, who, title.Visible ? title.Text : null,
                    target.Visible ? targets.ElementAtOrDefault(target.Selected - 1) : null,
                    contractor.Visible ? others.ElementAtOrDefault(contractor.Selected) : null);
                var (q, reason) = _gm.PreviewOriginalDisposition(req);
                var signatures = _gm.ListOriginalDispositionSigners(q);
                var signers = new[] { q?.Owner, q?.CoOwner, who, req.Contractor }.Where(s => s != null).Distinct().ToArray();
                string details = q == null ? "" : (q.Order == null ? U03Money(q.Price) :
                    $"{U03Money(q.Order.SponsorCost)} + {U03Money(q.Order.DeveloperCost)} · {U03End(q.Order.TargetMonth)}") + "\n" +
                    string.Join(" · ", signers.Select(s => U03Party(s) + (signatures.Contains(s) ? " ✓" : " …")));
                return new(details, reason ?? (!signers.Contains(EmpireFrame.Player) ? Loc.Tr("fix.f16.unavailable") : null), () => {
                    if (!signatures.Contains(EmpireFrame.Player) && !_gm.SignOriginalDisposition(EmpireFrame.Player, q)) return false;
                    foreach (var party in signers.Where(s => s != EmpireFrame.Player && !signatures.Contains(s))) _gm.AcceptAiOriginalDisposition(party, q);
                    return true;
                });
            }, U03Original);
            title.TextChanged += _ => update();
        }));
    }
}
