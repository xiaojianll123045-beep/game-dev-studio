using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private void U02Commission(Container parent, U02DeskState state, Action draw, Action<bool> act)
    {
        var card = WorkspaceUi.Card(parent); WorkspaceUi.Heading(card, U02Text("commission"));
        var platforms = ListCommissionPlatforms(RivalPlayer);
        var studios = _competitor.OperatingStudios.Where(s => OriginalPartyEligible(s.Name) && PopulationPublishesGames(s.Name)).ToArray();
        var orders = ListOriginalProducts(RivalPlayer);
        if ((studios.Length == 0 || platforms.Length == 0) && orders.Length == 0) { U02Line(card, Loc.Tr("fix.f16.unavailable")); return; }
        var studio = studios.Length == 0 ? null : DistributionPick(card, Loc.Tr("ui.company_name"), studios, studios.FirstOrDefault(s => s.Name == state.U02Studio), s => s.Name, s => { state.U02Studio = s.Name; draw(); });
        var title = new LineEdit { Name = "U02OriginalTitle", Text = state.U02Title, PlaceholderText = Loc.Tr("devmenu.project_name") }; card.AddChild(title);
        title.TextChanged += text => state.U02Title = text;
        if (platforms.Length > 0 && studio != null)
        {
            var model = DistributionPick(card, Loc.Tr("dev.platform"), platforms, platforms.FirstOrDefault(p => p.ProductId == state.U02CommissionModel), p => p.Name, p => { state.U02CommissionModel = p.ProductId; draw(); });
            DistributionPick(card, Loc.Tr("devmenu.genre_select"), Enum.GetValues<GameGenre>(), state.U02Genre, g => g.Name(), g => { state.U02Genre = g; draw(); });
            DistributionPick(card, state.U02Genre.Name(), Enum.GetValues<GameTheme>(), state.U02Theme, t => t.Name(), t => { state.U02Theme = t; draw(); });
            OriginalProductOrder order = null;
            var submit = U02Button(card, "", () => act(StartOriginalProduct(order)));
            submit.Name = "U02StartOriginal";
            void Quote()
            {
                var q = PreviewOriginalProduct(RivalPlayer, studio.Name, state.U02Title, state.U02Genre, state.U02Theme, OriginalProductAgreement.PlatformCommission, model);
                order = q.Order; submit.Disabled = q.Reason != null; submit.Text = q.Reason ?? $"{Loc.Tr("ui.confirm")} · {Loc.Tr("ui.your_company")} ¥{order.SponsorCost:N0} · {studio.Name} ¥{order.DeveloperCost:N0}\n{Loc.Tr("devmenu.royalty")} {order.SponsorRevenueShare:P0} · {TargetDate(order.TargetMonth)} · {DistributionText("timed")} {order.ExclusiveMonths} {Loc.Tr("devmenu.months_unit")}";
            }
            title.TextChanged += _ => Quote(); Quote();
        }
        foreach (var o in orders)
        {
            var row = WorkspaceUi.Card(parent);
            WorkspaceUi.Heading(row, o.Title, $"{o.Contractor} · {o.Milestones}/3 · {TargetDate(o.TargetMonth)} · {Loc.Tr("devmenu.royalty")} {o.SponsorRevenueShare:P0}");
            if (o.Closed == null)
            {
                int month = GameMonth;
                var cancel = PreviewOriginalCancellation(RivalPlayer, o.Id);
                U02Button(row, $"{Loc.Tr("ui.cancel")} · ¥{cancel.SunkCost:N0} / ¥{cancel.ReleasedCommitment:N0}", () => act(CancelOriginalProduct(RivalPlayer, o.Id, month)), cancel.Reason);
                if (studio == null) continue;
                var outgoing = o.Producer == RivalPlayer ? o.Contractor : o.Producer;
                var takeover = PreviewOriginalTakeover(RivalPlayer, o.Id, outgoing, studio.Name);
                U02Button(row, $"{Loc.Tr("corp.takeover")} · {studio.Name} · ¥{takeover.Quote?.ProducerCost:N0} / ¥{takeover.Quote?.ContractorCost:N0}", () => act(TakeOverOriginalProduct(RivalPlayer, outgoing, takeover.Quote)), takeover.Reason);
            }
            if (!o.Delivered || studio == null) continue;
            void Disposition(string label, Func<OriginalDispositionRequest> request)
            {
                OriginalDispositionQuote quote = null;
                var button = U02Button(row, "", () => {
                    if (!SignOriginalDisposition(RivalPlayer, quote)) { act(false); return; }
                    bool signed = true;
                    foreach (var party in OriginalDispositionParties(quote).Where(p => p != RivalPlayer))
                        signed &= AcceptAiOriginalDisposition(party, quote);
                    act(signed);
                });
                void Update() { var q = PreviewOriginalDisposition(request()); quote = q.Quote; button.Disabled = q.Reason != null; button.TooltipText = q.Reason ?? ""; button.Text = $"{label} · {studio.Name} · ¥{(quote?.Order?.SponsorCost ?? quote?.Price ?? 0):N0}"; }
                title.TextChanged += _ => Update(); Update();
            }
            Disposition(U02Text("assignment"), () => new(o.Id, OriginalDispositionKind.Assignment, studio.Name));
            Disposition(Loc.Tr("devmenu.sequel"), () => new(o.Id, OriginalDispositionKind.Sequel, RivalPlayer, state.U02Title, Contractor: studio.Name));
            foreach (var target in ListOriginalPortTargets(o.Id).Prepend(null))
                Disposition(Loc.Tr("dev.port_label") + " · " + (target?.Name ?? Platform.PC.Name()), () => new(o.Id, OriginalDispositionKind.Port, RivalPlayer, state.U02Title, target, studio.Name));
        }
    }
}
