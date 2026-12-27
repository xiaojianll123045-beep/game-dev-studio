using Godot;
using System;
using System.Linq;

public partial class DevMenu
{
    private static string U03Terms(FixF17PublishingQuote q) => string.Join(" · ",
        $"{U03Text("signing")} {U03Money(q.SigningPayment)}", $"{Loc.Tr("ach.cat_milestone")} {U03Money(q.MilestonePayment)}",
        Loc.TrF("deal.marketing", q.Promotion), Loc.TrF("deal.royalty", q.PublisherShare),
        Loc.TrF("automation.cost", q.TotalCommitment));

    private static void U03Account(Container body, string title, FixF17PublishingAccount a) => body.AddChild(WorkspaceUi.Text(
        $"{title} · {a.Counterparty}\n{U03Text("recoup")} {U03Money(a.Recouped)} / {U03Money(a.Recouped + a.Unrecouped)} · {Loc.Tr("ach.cat_milestone")} {U03Money(a.ReservedMilestone)} · {Loc.TrF("deal.royalty", a.PublisherShare)}"));

    internal static void U03ProjectLinks(GameManager gm, Container body, GameProject project, Action refresh)
    {
        if (project.IsReleased || !gm.HasIndustryCampaign) return;
        var engine = gm.Engines.FirstOrDefault(e => e.Name == project.EngineName);
        if (engine != null && project.EngineGeneration > 0 && engine.Generation > project.EngineGeneration)
        {
            var q = gm.PreviewEngineMigration(project, engine);
            U03Offer(body, () => new($"{engine.Name} · {project.EngineGeneration} → {engine.Generation} · +{U03Months(q.WorkMonths)}", q.Reason,
                () => gm.PreviewEngineMigration(project, engine) == q && gm.TryMigrateProjectEngine(project, engine)), refresh);
        }
        if (gm.ReadGamePublishingFinance(project) is {} account) { U03Account(body, project.Name, account); return; }
        U03Link(body, "Finance", U03Text("finance"), () => {
            var section = WorkspaceUi.Card(body);
            WorkspaceUi.Heading(section, U03Text("finance"));
            var publishers = gm.GamePublishingFinanciers();
            Action update = null;
            var picker = U03Pick(section, publishers, () => update?.Invoke());
            var mode = U03Pick(section, new[] { U03Text("light"), U03Text("finance") }, () => update?.Invoke());
            update = U03Offer(section, () => {
                string name = publishers.ElementAtOrDefault(picker.Selected);
                bool finance = mode.Selected == 1;
                var q = gm.PreviewGamePublishingFinance(project, name, finance);
                return new(U03Terms(q), q.DisabledReason, () => gm.SignGamePublishingFinance(project, name, finance, q));
            }, refresh);
            body.GetNode<Button>("U03Finance").Hide();
        });
    }

    private void U03PublishingOffers(Container body, GameDevManager.PublishedDeal deal)
    {
        Action update = null;
        var picker = U03Pick(body, new[] { U03Text("light"), U03Text("finance") }, () => update?.Invoke());
        update = U03Offer(body, () => {
            bool finance = picker.Selected == 1;
            var q = _devMgr.PreviewPublishingDeal(deal, finance);
            return new(U03Terms(q) + " · " + U03End(deal.DealMonth + FixF17Balance.Value.OfferMonths), q.DisabledReason,
                () => _devMgr.SignPublishingDeal(deal, finance, q));
        }, RenderPublishingCenter, Loc.Tr("development.publisher.sign"));
    }

    private void U03Outreach(CompetitorAI ai)
    {
        var studios = ai.Studios.Where(s => s.IsOperating && !s.IsAcquired && s.Releases.Count > 0)
            .OrderBy(s => _devMgr.PreviewPublishingOutreach(s).DisabledReason != null).ThenBy(s => s.Name).ToArray();
        Action update = null;
        var picker = U03Pick(_content, studios.Select(s => s.Name), () => update?.Invoke());
        update = U03Offer(_content, () => {
            var studio = studios.ElementAtOrDefault(picker.Selected);
            var q = _devMgr.PreviewPublishingOutreach(studio);
            return new($"{q.Title} · {Loc.TrF("automation.cost", q.Cost)} · {q.AcceptanceChance:P0}", q.DisabledReason, () => _devMgr.ProposePublishingOutreach(studio, q));
        }, RenderPublishingCenter, Loc.Tr("development.publisher.outreach"));
    }

    private void U03PartnershipLinks()
    {
        U03Link(_content, "Seed", U03Text("seed"), U03Seed);
        U03Link(_content, "Framework", U03Text("framework"), () => U03Framework());
        U03Link(_content, "Original", U03Text("original"), U03Original);
    }

    private void U03Seed() => U03Page("u03_seed", U03Text("seed"), RenderPublishingCenter, body => {
        var name = new LineEdit { PlaceholderText = Loc.Tr("insurance.site.studio"), MaxLength = 64 };
        body.AddChild(name);
        var update = U03Offer(body, () => {
            var q = _gm.PreviewStudioIncubation(name.Text);
            return new($"{Loc.Tr("ui.employee_count")} {q.Founders} · {Loc.TrF("automation.cost", q.Cost)} · {Loc.Tr("misc.your_shares")} {q.Shares}%", q.DisabledReason,
                () => _gm.FundStudioIncubation(q));
        }, () => U03Framework(name.Text.Trim()));
        name.TextChanged += _ => update();
    });

    private void U03Framework(string selected = null) => U03Page("u03_framework", U03Text("framework"), RenderPublishingCenter, body => {
        var studios = U03Studios().OrderBy(s => _gm.PreviewStudioFramework(s.Name).DisabledReason != null).ToArray();
        Action update = null;
        var picker = U03Pick(body, studios.Select(s => s.Name), () => update?.Invoke());
        if (selected != null) picker.Selected = Math.Max(0, Array.FindIndex(studios, s => s.Name == selected));
        var content = WorkspaceUi.Stack();
        body.AddChild(content);
        update = () => {
            WorkspaceUi.Clear(content);
            var name = studios.ElementAtOrDefault(picker.Selected)?.Name;
            if (name == null) { content.AddChild(WorkspaceUi.Text(Loc.Tr("fix.f17.unavailable"))); return; }
            void Refresh() => U03Framework(name);
            if (_gm.ReadStudioFramework(name) is {} accord && _gm.GameMonth < accord.EndsBefore)
            {
                var exit = _gm.PreviewStudioFrameworkExit(name);
                U03Offer(content, () => new($"{U03End(accord.EndsBefore)} · {U03Text("titles")} {accord.Delivered}/{accord.TargetTitles}\n{U03Text("firstlook")} {U03Months(accord.FirstLookMonths)} · {Loc.Tr("industry.report.refunds")} {U03Money(exit.Refund)}", exit.DisabledReason, () => _gm.ExitStudioFramework(exit)), Refresh, Loc.Tr("ui.cancel"));
            }
            else
            {
                var q = _gm.PreviewStudioFramework(name);
                U03Offer(content, () => new($"{U03End(q.EndsBefore)} · {U03Text("titles")} {q.TargetTitles}\n{U03Text("firstlook")} {U03Months(q.FirstLookMonths)} · {Loc.TrF("automation.cost", q.Retainer)}", q.DisabledReason, () => _gm.SignStudioFramework(q)), Refresh);
            }
        };
        update();
    });

    private void U03Original() => U03Page("u03_original", U03Text("original"), RenderPublishingCenter, body => {
        var partners = U03Studios();
        Action update = null;
        body.AddChild(WorkspaceUi.Text(Loc.Tr("industry.tech.negotiation.partner")));
        var partner = U03Pick(body, partners.Select(s => s.Name), () => update?.Invoke());
        var platforms = _gm.ListCommissionPlatforms(EmpireFrame.Player);
        var kind = U03Pick(body, new[] { U03Text("original") }.Concat(platforms.Select(p => p.Name)), () => update?.Invoke());
        var title = new LineEdit { PlaceholderText = U03Text("titles") };
        body.AddChild(title);
        var publisher = U03Pick(body, new[] { Loc.Tr("development.employee.developer"), _gm.Founder.CompanyName }, () => update?.Invoke());
        var genres = Enum.GetValues<GameGenre>();
        var themes = Enum.GetValues<GameTheme>();
        var genre = U03Pick(body, genres.Select(g => g.Name()), () => update?.Invoke());
        var theme = U03Pick(body, themes.Select(t => t.Name()), () => update?.Invoke());
        update = U03Offer(body, () => {
            var studio = partners.ElementAtOrDefault(partner.Selected);
            var (order, reason) = _gm.PreviewOriginalProduct(EmpireFrame.Player, studio?.Name, title.Text, genres[genre.Selected], themes[theme.Selected],
                kind.Selected == 0 ? OriginalProductAgreement.CoProduction : OriginalProductAgreement.PlatformCommission, platforms.ElementAtOrDefault(kind.Selected - 1));
            string details = order == null ? "" : $"{_gm.Founder.CompanyName} · {U03Money(order.SponsorCost)} · {U03Text("work")} {order.SponsorWork:N1} · {order.SponsorRevenueShare:P0}\n{studio.Name} · {U03Money(order.DeveloperCost)} · {U03Text("work")} {order.DeveloperWork:N1} · {1-order.SponsorRevenueShare:P0}\n{U03End(order.TargetMonth)}";
            bool playerPublishes = publisher.Selected == 1;
            if (order != null) details += "\n" + Loc.Tr("development.distribution.publisher") + " · " + (playerPublishes ? _gm.Founder.CompanyName : studio.Name);
            return new(details, reason ?? (playerPublishes && !ModAPI.IsFeatureEnabled(ModAPI.Features.PublishingSystem) ? Loc.Tr("fix.f17.unavailable") : null), () => _gm.U03SignOriginal(order, playerPublishes));
        }, U03Original);
        title.TextChanged += _ => update();
        foreach (var order in _gm.ListOriginalProducts(EmpireFrame.Player))
        {
            var card = WorkspaceUi.Card(body);
            WorkspaceUi.Heading(card, order.Title, $"{(order.U03UsesPlayerPublisher ? _gm.Founder.CompanyName : order.ReleasePublisher)} · {Loc.Tr("ach.cat_milestone")} {order.Milestones}/3 · {U03End(order.TargetMonth)}");
            if (order.Delivered) { U03Rights(card, order); continue; }
            if (order.Closed.HasValue) continue;
            U03Takeover(card, order);
            int month = _gm.GameMonth;
            var q = _gm.PreviewOriginalCancellation(EmpireFrame.Player, order.Id);
            U03Offer(card, () => new($"{Loc.TrF("automation.cost", q.SunkCost)} · −{U03Money(q.ReleasedCommitment)}", q.Reason, () => _gm.CancelOriginalProduct(EmpireFrame.Player, order.Id, month)), U03Original, Loc.Tr("ui.cancel"));
        }
    });
}
