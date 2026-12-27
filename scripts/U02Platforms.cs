using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private void U02Platform(Container parent, U02DeskState state, Action draw, Action<bool> act)
    {
        var card = WorkspaceUi.Card(parent);
        var offers = ListPlatformSdkTargets().Select(t => PreviewPlatformSdk(PlayerTechCompany, t)).Where(q => q.Seller == PlayerTechCompany && q.Terms != null).ToArray();
        if (offers.Length == 0) { U02Line(card, Loc.Tr("fix.f01.unavailable")); return; }
        var offer = DistributionPick(card, Loc.Tr("dev.platform"), offers, offers.FirstOrDefault(q => q.Target == state.U02Target), q => q.Name,
            q => { state.U02Target = q.Target; draw(); });
        state.U02Target = offer.Target;
        var old = offer.Terms;
        var kit = U02Number(card, Loc.Tr("tech.sdk") + " · ¥", old.KitPrice, FixF01SdkBalance.Settings.MaxComponentPrice);
        var program = U02Number(card, U02Text("account") + " · ¥", old.ProgramFee, FixF01SdkBalance.Settings.MaxComponentPrice);
        var accepting = U02Check(card, U02Text("accepting"), old.AcceptingDevelopers);
        PlatformSdkOfferChange quote = null;
        var preview = WorkspaceUi.Text(""); card.AddChild(preview);
        var apply = U02Button(card, Loc.Tr("ui.confirm"), () => act(TrySetPlatformSdkOffer(quote)));
        kit.Name = "U02KitPrice"; apply.Name = "U02ApplySdk";
        void Update()
        {
            quote = PreviewPlatformSdkOffer(PlayerTechCompany, offer.Target, new((int)kit.Value, (int)program.Value, accepting.ButtonPressed));
            preview.Text = $"¥{old.KitPrice:N0} + ¥{old.ProgramFee:N0} → ¥{kit.Value:N0} + ¥{program.Value:N0} = ¥{quote.Proposed.Total:N0} · {U02Status(old.AcceptingDevelopers)} → {U02Status(accepting.ButtonPressed)}" + (quote.Reason == null ? "" : "\n" + quote.Reason);
            apply.Disabled = !quote.CanApply || quote.Proposed == old;
        }
        kit.ValueChanged += _ => Update(); program.ValueChanged += _ => Update(); accepting.Toggled += _ => Update(); Update();
        foreach (var r in PlatformSdkReceipts(PlayerTechCompany).Where(r => r.Target == offer.Target && r.Seller == PlayerTechCompany))
            U02Line(card, $"{TargetDate(r.Month)} · {HardwareCompanyStudio(r.Buyer)?.Name ?? r.Buyer} → {Loc.Tr("ui.your_company")} · {offer.Name} · ¥{r.KitPrice:N0} + ¥{r.ProgramFee:N0}");
        if (offer.Target.Kind != PlatformSdkTargetKind.PlayerModel || ResolveOwnTarget(offer.Target.Version) is not {} model) return;
        var rate = U02Number(card, Loc.Tr("devmenu.royalty_rate"), PublishedGameRoyalty(model) * 100, 100, .01);
        var royalty = PreviewGamePlatformRoyalty(model, rate.Value / 100);
        var change = U02Button(card, "", () => act(ApplyGamePlatformRoyalty(model, royalty)));
        rate.Name = "U02RoyaltyRate"; change.Name = "U02ApplyRoyalty";
        void Royalty()
        {
            royalty = PreviewGamePlatformRoyalty(model, rate.Value / 100);
            change.Text = royalty.Reason ?? $"{Loc.Tr("ui.confirm")} · {royalty.Published:P2} → {royalty.Proposed:P2}";
            change.Disabled = royalty.Reason != null || royalty.Proposed == royalty.Published;
        }
        rate.ValueChanged += _ => Royalty(); Royalty();
        foreach (var (_, game) in SignedStudioLibrary().Where(r => r.Game.Distribution.Model.ProductId == model.ProductId))
            U02Line(card, $"{game.Name} · {Loc.Tr("devmenu.royalty")} {game.Distribution.Model.Fee:P2}");
        if (model.Specification?.FirmwareLock == true) U02License(parent, model, state, draw, act);
    }
    private void U02License(Container parent, IndustryPlatformTarget model, U02DeskState state, Action draw, Action<bool> act)
    {
        var card = WorkspaceUi.Card(parent);
        WorkspaceUi.Heading(card, U02Text("license"));
        var companies = _competitor.OperatingStudios.ToArray();
        if (companies.Length == 0) { U02Line(card, Loc.Tr("fix.f05.target")); return; }
        var studio = DistributionPick(card, Loc.Tr("ui.company_name"), companies, companies.FirstOrDefault(s => s.Name == state.U02Company), s => s.Name, s => { state.U02Company = s.Name; draw(); });
        string company = RivalTechCompany(studio.Name);
        var region = DistributionPick(card, U02Text("channels"), RegionalMarket.Regions.ToArray(), state.U02Region ?? HomeRegion, U02Region, r => { state.U02Region = r; draw(); });
        var dev = PreviewF05DeveloperAccess(model.ProductId, company);
        string restriction = Loc.Tr("world_economy.antitrust.open");
        U02Button(card, U02Text("review") + " · " + U02Status(dev.ReviewRequired) + " → " + U02Status(!dev.ReviewRequired), () => act(SetF05DeveloperReview(model.ProductId, !dev.ReviewRequired)), dev.DisabledReason ?? (IndustryRivalAccessOrder && !dev.ReviewRequired ? restriction : null));
        void Decisions(string title, bool? current, Action<bool?> decide, string reason)
        {
            var row = WorkspaceUi.Actions(); card.AddChild(row); U02Line(row, title);
            foreach (bool? value in new bool?[] { null, true, false })
            {
                string text = value == null ? U02Text("inherit") : value.Value ? U02Text("approve") : Loc.Tr("popup.reject");
                var b = U02Button(row, (value == current ? "✓ " : "") + text, () => decide(value), reason ?? (IndustryRivalAccessOrder && value == false ? restriction : null));
                b.Name = "U02Permission" + (title == model.Name ? "Model" : "Region") + (value?.ToString() ?? "Default");
                b.Disabled |= value == current;
            }
        }
        Decisions(model.Name, dev.Decision, v => act(SetF05DeveloperAccess(dev, v)), dev.DisabledReason);
        var policy = PreviewF05RegionPolicy(model, PlayerTechCompany, region, company);
        Decisions(U02Region(region), policy.DeveloperPermission, v => act(SetF05RegionPolicy(PlayerTechCompany, policy, v, policy.PublisherFee)), policy.DisabledReason);
        var licensed = U02Check(card, U02Text("license"), policy.PublisherFee.HasValue);
        var fee = U02Number(card, Loc.Tr("devmenu.royalty_rate"), 100 * policy.PublisherFee.GetValueOrDefault(), 100, .01);
        double? Proposed() => licensed.ButtonPressed ? fee.Value / 100 : null;
        var apply = U02Button(card, "", () => act(SetF05RegionPolicy(PlayerTechCompany, policy, policy.DeveloperPermission, Proposed())), policy.DisabledReason);
        void Update() { fee.Editable = licensed.ButtonPressed; apply.Disabled = policy.DisabledReason != null || policy.PublisherFee == Proposed(); apply.Text = Loc.Tr("ui.confirm") + $" · {policy.PublisherFee?.ToString("P2") ?? "—"} → {Proposed()?.ToString("P2") ?? "—"}"; }
        licensed.Toggled += _ => Update(); fee.ValueChanged += _ => Update(); Update();
    }
}
