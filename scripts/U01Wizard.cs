using System.Collections.Generic;
using System.Linq;
using Godot;

internal sealed partial class NewGameWorkflow
{
    internal void U01Sdk(Container row, string id, System.Action refresh)
    {
        if (id == GameManager.BallySystemId)
        {
            var bally = game.ConsoleKitModels().FirstOrDefault(m => m.SystemId == id);
            if (bally == null) row.AddChild(WorkspaceUi.Text(Loc.Tr("fix.f01.unavailable")));
            else game.AddConsoleKitOffer(row, bally, "U01Sdk_" + id, refresh);
            if (!game.HasPlatformSdk(GameManager.PlayerTechCompany, game.SystemSdkTarget(id, 0))) return;
        }
        const string prefix = "isa-model/";
        if (id.StartsWith(prefix, System.StringComparison.Ordinal) &&
            int.TryParse(id[prefix.Length..], out int productId) && game.ResolveOwnTarget(productId) is { } model &&
            GameManager.IsConsoleKitModel(model))
        {
            game.AddConsoleKitOffer(row, model, "U01Sdk_" + id.Replace("/", "_"), refresh);
            return;
        }
        var target = game.WizardSdkTargets([id]).SingleOrDefault();
        if (target == null) return;
        var quote = game.PreviewPlatformSdk(GameManager.PlayerTechCompany, target);
        if (quote.Terms == null) return;
        if (quote.HasAccess)
        {
            if (target.Kind != PlatformSdkTargetKind.System || game.TechAvailability.IsSystemDeployedBy(GameManager.PlayerTechCompany, id)) return;
            var deployment = game.PreviewSoftwareSystemDeployment(id);
            var deploy = WorkspaceUi.ActionButton(Loc.Tr("industry.tech.toolchain") + " · " + Loc.TrF("ui.money", deployment.Cost) + " · " +
                Loc.TrF("industry.date", game.CalendarYearAt(deployment.ReadyMonth), deployment.ReadyMonth % 12 + 1), () => {
                if (game.PreviewSoftwareSystemDeployment(id) == deployment) game.TryDeploySoftwareSystem(id);
                refresh();
            });
            deploy.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            deploy.Disabled = !deployment.CanDeploy;
            row.AddChild(deploy);
            if (deployment.DisabledReason != null) row.AddChild(WorkspaceUi.Text(deployment.DisabledReason));
            return;
        }
        var button = WorkspaceUi.ActionButton(Loc.Tr("ui.buy") + " · " + Loc.Tr("tech.sdk") + " · " + quote.Name + " · " + Loc.TrF("ui.money", quote.Due), () => {
            game.TryBuyPlatformSdk(quote);
            refresh();
        });
        button.Name = "U01Sdk_" + id.Replace("/", "_");
        button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        button.Disabled = !quote.CanBuy;
        row.AddChild(button);
        if (quote.Terms != null) row.AddChild(WorkspaceUi.Text($"{game.U01SdkSeller(quote)} · {Loc.Tr("tech.sdk")} ¥{quote.Terms.KitPrice:N0} + {Loc.Tr("r2.u01.program")} ¥{quote.Terms.ProgramFee:N0}"));
        if (quote.Reason != null) row.AddChild(WorkspaceUi.Text(quote.Reason));
    }

    internal void U01Engine(Container form, NewGameDraft draft)
    {
        if (!game.IsExternalEngineId(draft.EngineId)) return;
        var quote = game.PreviewEnginePurchase(draft.EngineId, FindTeam(draft)?.Members.Count ?? 1);
        form.AddChild(WorkspaceUi.Text($"{Loc.Tr("r2.u01.license")} · ¥{quote.Upfront:N0} · ¥{quote.Monthly:N0}/{Loc.Tr("devmenu.months_unit")} · {quote.Offer?.Terms.Royalty:P0} " + quote.Reason));
    }

    internal System.Action<Container, string, NewGameTargetArchitectures> U01Reach(NewGameDraft draft)
    {
        // Calculate only on expansion. The same OS can have different selected ISAs on successive draws.
        return (form, id, target) =>
        {
            if (!game.HasIndustryCampaign || target == null) return;
            var text = WizardIsaText.Current;
            var toggle = new CheckButton { Text = Loc.Tr("r2.u01.reach"), AutowrapMode = TextServer.AutowrapMode.WordSmart };
            form.AddChild(toggle);
            var totals = WorkspaceUi.Text("", 13); totals.Hide(); form.AddChild(totals);
            toggle.Toggled += on =>
            {
                totals.Visible = on;
                if (!on) return;
                using var scope = BeginPreview();
                var output = new List<string>();
                void Add(string title, string isaId = null)
                {
                    var rows = ReadTargetReach(draft, id, isaId);
                    if (rows.Count == 0) return;
                    string Delta(double a, double b) => $"{a:N0} → {b:N0} ({b - a:+#,0;-#,0;0})";
                    output.Add($"{title} · {Delta(rows.Sum(r => r.Before.Total), rows.Sum(r => r.After.Total))}");
                    output.Add($"{text.Native} · {Delta(rows.Sum(r => r.Before.Native), rows.Sum(r => r.After.Native))}");
                    output.Add($"{text.Compatibility} · {Delta(rows.Sum(r => r.Before.Compatibility), rows.Sum(r => r.After.Compatibility))}");
                    if (isaId == null) output.AddRange(rows.Select(r => $"{GameManager.U01RegionName(r.Region)} · {Delta(r.Before.Total, r.After.Total)}"));
                }
                Add(technology.PlatformFor(id).Name());
                foreach (var arch in target.Architectures.Where(a => a.CanSelect))
                    Add("ISA · " + NewGameWizard.PublicText(arch.IsaName), arch.IsaId);
                totals.Text = output.Count == 0 ? text.NoNativeBuild : string.Join("\n", output);
            };
        };
    }

    internal void U01Middleware(Container form, NewGameDraft draft, System.Action refresh)
    {
        var offers = game.MiddlewareOffers();
        if (offers.Count == 0) return;
        form.AddChild(WorkspaceUi.Text(Loc.Tr("r2.u01.middleware")));
        foreach (var offer in offers)
        {
            bool selected = draft.MiddlewareIds.Contains(offer.Id);
            var ids = selected ? draft.MiddlewareIds.ToArray() : draft.MiddlewareIds.Append(offer.Id).ToArray();
            var quote = game.QuoteMiddleware(ids, draft.SystemIds, offers);
            string kind = Loc.Tr(offer.Capability switch { "audio" => "review.audio", "net" => "review.network", "3d" => "comp.physics_play", _ => "r2.u01.interface" });
            var check = new CheckBox { Text = $"{kind}{(offer.Seller.StartsWith("history/") ? "" : " · " + offer.Seller)} · ¥{(offer.Seller == GameManager.PlayerTechCompany ? 0 : offer.Price):N0} · {Loc.Tr("r2.u01.work")} −{offer.WorkReduction:P1}",
                Disabled = !selected && !quote.Allowed, ButtonPressed = selected, AutowrapMode = TextServer.AutowrapMode.WordSmart };
            check.Name = "U01Component_" + offer.Id.Replace("/", "_");
            global::Theme.StyleToggle(check);
            form.AddChild(check);
            if (quote.Reason != null) form.AddChild(WorkspaceUi.Text(quote.Reason));
            check.Toggled += on => { if (on) draft.MiddlewareIds.Add(offer.Id); else draft.MiddlewareIds.Remove(offer.Id); refresh(); };
        }
    }
}
