using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private void U02Store(Container parent, CommerceMarket market, Action redraw)
    {
        var policy = FixF02GetStorePolicy();
        if (policy == null) return;
        var card = WorkspaceUi.Card(parent); WorkspaceUi.Heading(card, U02Text("review"));
        var labels = new[] { "annual", "listing", "certification", "resubmission", "duration", "defects", "capacity", "refund_units", "waiver_staff", "age" }.Select(k => U02Text(k)).ToArray();
        var values = new double[] { policy.Annual, policy.Listing, policy.Certification, policy.Resubmission, policy.Months, policy.MaxDefects, policy.ReviewsPerMonth, policy.RecoveryCopies, policy.WaiveListingUpToEmployees };
        var maxima = new double[] { 1_000_000, 1_000_000, 1_000_000, 1_000_000, 12, int.MaxValue, 100, 10_000_000, 1000 };
        var editors = values.Select((v,i) => U02Number(card, labels[i] + (i < 4 ? " · ¥" : ""), v, maxima[i], min: i is 4 or 6 ? 1 : 0)).ToArray();
        var age = policy.MaximumAge;
        var ages = new OptionButton(); U02Line(card, labels[9]); card.AddChild(ages);
        foreach (var a in Enum.GetValues<FixF02Age>()) ages.AddItem($"{(int)a}+", (int)a);
        ages.Select(ages.GetItemIndex((int)age));
        FixF02StorePolicy proposed = policy;
        var apply = U02Button(card, Loc.Tr("ui.confirm"), () => { if (policy == FixF02GetStorePolicy() && FixF02SetStorePolicy(proposed)) redraw(); });
        apply.Name = "U02SavePolicy"; editors[2].Name = "U02ReviewFee";
        void Update()
        {
            int V(int i) => (int)editors[i].Value;
            proposed = new(V(0), V(1), V(2), V(3), V(4), V(5), age, V(6), V(7), V(8));
            var reason = FixF02PreviewStorePolicy(proposed);
            apply.Disabled = reason != null || policy == proposed;
            apply.Text = reason ?? Loc.Tr("ui.confirm");
        }
        foreach (var editor in editors) editor.ValueChanged += _ => Update();
        ages.ItemSelected += _ => { age = (FixF02Age)ages.GetSelectedId(); Update(); }; Update();
        string Work(string owner, string id)
        {
            if (owner == F02Player) return _devMgr.ReleasedGameSources().FirstOrDefault(g => g.DesktopId == id)?.Name ?? Loc.Tr("sim.story.delisted");
            var studio = F02ChannelStudio(owner);
            return studio?.Releases.Where(g => CompetitorAI.GetRivalWorkId(studio, g) == id).Select(g => g.Name).FirstOrDefault() ?? Loc.Tr("sim.story.delisted");
        }
        var decisions = new[] { U02Text("approve"), U02Text("return"), U02Text("delist") };
        var statuses = new[] { U02Text("required"), U02Text("pending"), U02Text("approved"), U02Text("rejected"), U02Text("delisted") };
        foreach (var receipt in FixF02StoreApplications())
        {
            var q = receipt.Quote;
            var row = WorkspaceUi.Card(parent);
            WorkspaceUi.Heading(row, Work(q.Owner,q.Work), $"{F02ChannelStudio(q.Owner)?.Name ?? Loc.Tr("ui.your_company")} · {statuses[(int)receipt.At(GameMonth)]} · {TargetDate(q.DueMonth)} · #{q.Attempt}");
            var actions = WorkspaceUi.Actions(); row.AddChild(actions);
            foreach (var decision in Enum.GetValues<FixF02ReviewDecision>())
                U02Button(actions, decisions[(int)decision], () => { if (FixF02DecideStoreApplication(q.Owner, q.Build, decision)) redraw(); }, FixF02PreviewStoreDecision(q.Owner, q.Build, decision)).Name = "U02Store" + decision;
        }
        foreach (var r in FixF02StoreRecoveries()) U02Line(parent, $"{Work(r.Owner,r.Work)} · {labels[7]} {r.Copies:N0}/{r.CopiesRequired:N0} · ¥{(r.RefundedMonth.HasValue ? r.Fee : 0):N0}/¥{r.Fee:N0} · {(r.RefundedMonth is int m ? TargetDate(m) : "—")}");
        foreach (var g in market.Games.Select(g => g.Product))
        {
            var status = FixF02PreviewStoreApplication(g)?.Status;
            if (status is null or FixF02ReviewStatus.Approved) continue;
            bool relist = status == FixF02ReviewStatus.Delisted, rework = status == FixF02ReviewStatus.Rejected;
            var quote = FixF02PreviewStoreApplication(g, rework, relist);
            U02Button(parent, $"{g.Name} · {statuses[(int)status]} → {U02Text("review")} · ¥{quote.Total:N0} · {TargetDate(quote.DueMonth)}", () => { if (quote == FixF02PreviewStoreApplication(g, rework, relist) && FixF02SubmitStoreApplication(g, rework, relist) == null) redraw(); }, FixF02PreviewStoreSubmission(g, rework, relist));
        }
    }
}
