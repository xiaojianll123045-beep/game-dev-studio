using System;
using System.Linq;
using System.Collections.Generic;
using Godot;

public sealed partial class OsVersion
{
    public bool U05StoreClosed { get; set; }
}

public partial class GameManager
{
    private static string U05Text(string key) => Loc.Tr("r2.u05." + key);
    private string U05Date(int month) => $"{CalendarYearAt(month):0000}-{month % 12 + 1:00}";
    private static OptionButton U05Picker(Container parent, IEnumerable<string> labels, string caption)
    {
        var choice = new OptionButton
        {
            AccessibilityName = caption,
            FitToLongestItem = false,
            CustomMinimumSize = new(200, 0),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        foreach (var label in labels)
        {
            choice.AddItem(label);
            choice.GetPopup().SetItemTooltip(choice.ItemCount - 1, label);
        }
        choice.ClipText = true;
        choice.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        choice.TooltipText = choice.Text;
        choice.ItemSelected += _ => choice.TooltipText = choice.Text;
        choice.Disabled = choice.ItemCount == 0;
        parent.AddChild(choice);
        return choice;
    }

    private static SpinBox U05Number(Container parent, string label, double value, double max, double step = 1)
    {
        var row = parent as HFlowContainer;
        if (row == null) { row = WorkspaceUi.Actions(); parent.AddChild(row); }
        var caption = WorkspaceUi.Text(label);
        caption.AutowrapMode = TextServer.AutowrapMode.Off;
        row.AddChild(caption);
        var field = new SpinBox
        {
            MinValue = 0,
            MaxValue = max,
            Step = step,
            Value = value,
            AccessibilityName = label,
            CustomMinimumSize = new(145, 0)
        };
        row.AddChild(field);
        return field;
    }

    private static CheckBox U05Check(Container parent, string label, bool value)
    {
        var check = new CheckBox
        {
            Text = label,
            ButtonPressed = value
        };
        parent.AddChild(check);
        return check;
    }

    private void U05Action(Container panel, Action<Action> act, Func<(bool Allowed, string Summary)> preview, Func<bool> apply, params Control[] inputs)
    {
        var summary = WorkspaceUi.Text("");
        panel.AddChild(summary);
        (bool Allowed, string Summary) displayed = default;
        var button = WorkspaceUi.ActionButton(Loc.Tr("ui.confirm"), () => act(() =>
        {
            var fresh = preview();
            if (CanStartPlayerProductResearch && fresh.Allowed && fresh == displayed)
                apply();
        }), true);
        panel.AddChild(button);
        void Refresh()
        {
            var quote = CanStartPlayerProductResearch ? preview() : (Allowed: false, Summary: Loc.Tr("fix.f12.unavailable"));
            displayed = quote;
            summary.Text = quote.Summary;
            button.Disabled = !quote.Allowed;
            button.TooltipText = quote.Summary;
        }

        foreach (var input in inputs)
        {
            if (input is SpinBox number)
                number.ValueChanged += _ => Refresh();
            else if (input is OptionButton choice)
                choice.ItemSelected += _ => Refresh();
            else if (input is CheckBox check)
                check.Toggled += _ => Refresh();
        }

        Refresh();
    }

    private void U05SoftwareStore(Container parent, SoftwareRelease release, Action<Action> act)
    {
        var store = U05Check(parent, Loc.Tr("industry.commerce.store"), release.ProductLine.AllowOsStore != false);
        U05Action(parent, act, () => U05Quote(PreviewPlayerSoftwareStore(release.Plan.DesktopId, store.ButtonPressed)),
            () => TrySetPlayerSoftwareStore(release.Plan.DesktopId, store.ButtonPressed), store);
    }

    private static (bool, string) U05Quote(FixF12OsActionQuote q) => (q.Available, q.Available ? $"¥{q.Fee:N2}" + (q.PersonYears > 0 ? $" · {q.PersonYears:0.###} {U05Text("years")}" : "") : q.DisabledReason);
    private void U05Version(Container parent, Action<Action> act, OsProduct os, OsVersion v)
    {
        if (!os.HasFirstPartyAccess(ProductResearchCompany)) return;
        var disclosure = U05Check(parent, $"{os.Name} {v.Number} · {Loc.Tr("industry.tab.governance")}", false);
        var settings = new VBoxContainer
        {
            Visible = false
        };
        parent.AddChild(settings);
        var section = U05Picker(settings, new[] { Loc.Tr("development.release_price.manage"), Loc.Tr("industry.commerce.store"), Loc.Tr("tech.sdk"), U05Text("patch"), Loc.Tr("fix.f12.certification_cash"), U05Text("port"), U05Text("compat"), U05Text("export") }, os.Name + " · " + v.Number);
        section.Name = "U05Section";
        disclosure.Name = "U05VersionDetails";
        var body = new VBoxContainer();
        settings.AddChild(body);
        void Draw()
        {
            WorkspaceUi.Clear(body);
            int m = v.Major;
            string id = os.Id;
            switch (section.Selected)
            {
                case 0:
                    var offer = ReadOsOffer(id, m);
                    var sales = U05Picker(body, new[] { U05Text("auto"), Loc.Tr("misc.sales"), U05Text("off") }, Loc.Tr("misc.sales"));
                    sales.Select(v.AcceptsNewLicenses switch
                    {
                        true => 1,
                        false => 2,
                        _ => 0
                    });
                    var flags = WorkspaceUi.Actions();
                    body.AddChild(flags);
                    var pre = U05Check(flags, U05Text("pre"), offer.FirstParty);
                    var open = U05Check(flags, Loc.Tr("industry.open_source.title"), offer.OpenSource);
                    var fees = new List<(CheckBox Enabled, SpinBox Price)>();
                    foreach (var (name, fee) in new[]
                    {
                        ("OEM", offer.OemFee),
                        (U05Text("retail"), offer.RetailFee),
                        (Loc.Tr("devmenu.upgrade_btn"), offer.UpgradeFee),
                        (U05Text("seats"), offer.EnterpriseSeatFee)
                    })
                    {
                        var row = WorkspaceUi.Actions();
                        body.AddChild(row);
                        var enabled = U05Check(row, name, fee.HasValue);
                        var price = U05Number(row, "¥", fee ?? 0, FixF12OsRules.Balance.MaximumFee, .01);
                        price.Editable = enabled.ButtonPressed;
                        enabled.Toggled += on => price.Editable = on;
                        fees.Add((enabled, price));
                    }

                    double? Fee(int i) => fees[i].Enabled.ButtonPressed ? fees[i].Price.Value : null;
                    FixF12OsOffer Offer() => new(pre.ButtonPressed, Fee(0), Fee(1), Fee(2), Fee(3), open.ButtonPressed);
                    bool? Sale() => sales.Selected switch
                    {
                        1 => true,
                        2 => false,
                        _ => null
                    };
                    U05Action(body, act, () =>
                    {
                        var q = PreviewPlayerOsOffer(id, m, Offer(), Sale());
                        return (q.Available, q.Available ? $"{U05Date(GameMonth)} · {U05Text("retail")} {Fee(1)?.ToString("N2") ?? "—"} · {U05Text("seats")} {Fee(3)?.ToString("N2") ?? "—"}" : q.DisabledReason);
                    }, () => TrySetPlayerOsOffer(id, m, Offer(), Sale()), fees.SelectMany(f => new Control[] { f.Enabled, f.Price }).Concat(new Control[] { pre, open, sales }).ToArray());
                    foreach (var r in OsProjects.RegionalMarketMonths.Values.OrderBy(r => r.Region).ThenBy(r => r.Form))
                    {
                        double sold = r.Adoptions.Where(a => a.SystemId == id && a.MajorVersion == m).Sum(a => a.Units);
                        if (sold > 0)
                            body.AddChild(WorkspaceUi.Text($"{U05Date(r.Month)} · {r.Region} · {r.Form switch {3 => Loc.Tr("ui.server"), 4 => U05Text("embedded"), _ => U05Text("retail")}} · {sold:N0}"));
                    }

                    foreach (var a in OsProjects.EnterpriseAgreements.Where(a => a.SystemId == id && a.MajorVersion == m && a.EndMonth > GameMonth))
                        body.AddChild(WorkspaceUi.Text($"{a.Region} · {a.Seats:N0} × ¥{a.AnnualSeatFee:N2} · {U05Date(a.EndMonth)}"));
                    foreach (var a in OsProjects.OemAgreements.Where(a => a.SystemId == id && a.MajorVersion == m && a.EndMonth > GameMonth))
                        body.AddChild(WorkspaceUi.Text($"OEM · {a.BuyerId} · {a.HardwareId} · {a.MarketKey?.Split('/')[0] ?? "—"} · ¥{a.UnitFee:N2} · {U05Date(a.EndMonth)}"));
                    break;
                case 1:
                    var terms = v.StoreTerms;
                    var balance = FixF12OsRules.Balance;
                    var trading = U05Check(body, Loc.Tr("industry.commerce.store"), !v.U05StoreClosed && (terms != null || os.SoftwareStoreOpenedMonth.HasValue));
                    var rate = U05Number(body, Loc.Tr("industry.report.store") + " (%)", 100 * (terms?.Commission ?? FixF08SoftwareTerms.Balance.StoreRate), 100 * balance.StoreMaximumCommission, .01);
                    var reach = U05Number(body, U05Text("reach") + " (%)", 100 * (terms?.Reach ?? 1), 100, .01);
                    FixF12OsStoreTerms Store() => trading.ButtonPressed ? new(rate.Value / 100, reach.Value / 100) : null;
                    U05Action(body, act, () =>
                    {
                        var q = PreviewPlayerOsStore(id, m, Store());
                        var cost = trading.ButtonPressed && os.SoftwareStoreOpenedMonth == null && !OpeningSoftwareStore(id) ? PreviewSoftwareStoreFor(os, SoftwarePlayerOwner).Cost : 0;
                        return (q.Available, q.Available ? $"{U05Date(GameMonth)} · ¥{cost:N0} · {rate.Value:0.##}% × {reach.Value:0.##}%" : q.DisabledReason);
                    }, () => TrySetPlayerOsStore(id, m, Store()), trading, rate, reach);
                    foreach (var r in OsProjects.LastAppStoreReceipts.Where(r => r.SystemId == id && r.MajorVersion == m))
                        body.AddChild(WorkspaceUi.Text($"{r.Region} · {r.ApplicationId} · ¥{r.Gross:N0} → ¥{r.Commission:N0}"));
                    break;
                case 2:
                    var target = new PlatformSdkTarget(PlatformSdkTargetKind.System, id, m);
                    var current = PreviewPlatformSdkOffer(ProductResearchCompany, target, new(0, 0)).Previous ?? new(0, 0);
                    var accepting = U05Check(body, Loc.Tr("tech.tag.sdk"), current.AcceptingDevelopers);
                    int max = FixF01SdkBalance.Settings.MaxComponentPrice;
                    var kit = U05Number(body, "SDK · ¥", current.KitPrice, max);
                    var program = U05Number(body, U05Text("program") + " · ¥", current.ProgramFee, max);
                    PlatformSdkOfferChange Change() => PreviewPlatformSdkOffer(ProductResearchCompany, target, new((int)kit.Value, (int)program.Value, accepting.ButtonPressed));
                    U05Action(body, act, () =>
                    {
                        var c = Change();
                        return (CanStartPlayerProductResearch && c.CanApply, c.Reason ?? $"¥{c.Proposed.Total:N0}");
                    }, () => TrySetPlatformSdkOffer(Change()), accepting, kit, program);
                    foreach (var r in PlatformSdkReceipts(ProductResearchCompany).Where(r => r.Target == target))
                        body.AddChild(WorkspaceUi.Text($"{U05Date(r.Month)} · {r.Buyer} · ¥{r.KitPrice + r.ProgramFee:N0}"));
                    break;
                case 3:
                    body.AddChild(WorkspaceUi.Text($"{Loc.Tr("insurance.offer.security")} {v.SecurityAt(GameMonth):0.0} / 100 (−{v.SecurityExposure:0.0}) · {v.Number} · {(v.LastMaintenanceMonth >= 0 ? U05Date(v.LastMaintenanceMonth) : "—")}"));
                    var py = U05Number(body, U05Text("years") + " / " + Loc.Tr("misc.month"), v.Maintenance?.MonthlyPersonYears ?? OsProjectState.DefaultPlayerMaintenance(PlayerOsFirstReleaseEffort(os), OsProjectRules.CostPerPersonYear((double)PlayerResearchWage())).MonthlyPersonYears, Math.Max(100000, v.Maintenance?.MonthlyPersonYears ?? 0), .001);
                    U05Action(body, act, () => U05Quote(PreviewPlayerOsMaintenance(id, m, py.Value)), () => TrySetPlayerOsMaintenance(id, m, py.Value), py);
                    break;
                case 4:
                    var pol = v.CertificationPolicy;
                    var lab = U05Check(body, Loc.Tr("mod.enabled"), pol?.Open ?? true);
                    var automatic = U05Check(body, U05Text("auto"), pol?.Fee == null);
                    var certFee = U05Number(body, Loc.Tr("ui.price") + " · ¥", pol?.Fee ?? 0, FixF12OsRules.Balance.MaximumFee, .01);
                    FixF12CertificationPolicy Policy() => new(lab.ButtonPressed, automatic.ButtonPressed ? null : certFee.Value);
                    U05Action(body, act, () => U05Quote(PreviewPlayerDriverCertificationPolicy(id, m, Policy())), () => TrySetPlayerDriverCertificationPolicy(id, m, Policy()), lab, automatic, certFee);
                    break;
                case 5:
                    var apps = F05SoftwarePortCandidates().ToArray();
                    var app = U05Picker(body, apps.Select(a => a.Plan.Name), U05Text("port"));
                    F05SoftwarePortQuote Port() => PreviewF05SoftwarePort(id, m, app.Selected >= 0 ? apps[app.Selected].Plan.DesktopId : null);
                    F05SoftwarePortContract shown = null;
                    U05Action(body, act, () =>
                    {
                        var q = Port();
                        shown = q.Contract;
                        return (q.CanSign, q.DisabledReason ?? $"¥{shown.Cost:N0} · {U05Text("deposit")} ¥{shown.Deposit:N0} · {U05Text("day")} {shown.DueDay}");
                    }, () => TrySignF05SoftwarePort(id, m, shown.Work, shown), app);
                    break;
                case 6:
                    var systems = OsProjects.Products.Where(p => p.Id != id).SelectMany(p => p.Versions.Select(ver => (p.Id, ver.Major, Label: p.Name + " · " + ver.Number))).Concat(TechHistoryCatalog.Current.Systems.Where(s => TechAvailability.IsSystemAvailable(s.Id) && OsProjects.FindProduct(s.Id) == null).Select(s => (s.Id, 0, Loc.Tr(s.NameKey)))).ToArray();
                    var system = U05Picker(body, systems.Select(s => s.Item3), U05Text("compat"));
                    var selected = () => system.Selected >= 0 ? systems[system.Selected] : default;
                    U05Action(body, act, () => U05Quote(PreviewPlayerOsCompatibility(id, m, selected().Item1, selected().Item2)), () => TryStartPlayerOsCompatibility(id, m, selected().Item1, selected().Item2), system);
                    break;
                case 7:
                    var langs = U05Languages().ToArray();
                    var technology = new WizardTechnology(this);
                    var engines = TechHistoryCatalog.Current.EngineVersions.Where(e => TechAvailability.IsOpeningEngineVersionAvailable(e.Id))
                        .Select(e => (e.Id, Label: Loc.Tr(e.NameKey)))
                        .Concat(langs.SelectMany(l => technology.SoftwareEngines(l.Id).Where(e => e.Id != null &&
                            OsExportEngineSupports(e.Id, l.Id, CalendarYearAt(GameMonth)))).Select(e => (e.Id, e.Label)))
                        .DistinctBy(e => e.Id).ToArray();
                    var engine = U05Picker(body, engines.Select(e => e.Label), U05Text("export"));
                    var lang = U05Picker(body, langs.Select(l => l.Name), Loc.Tr("newgame.ui.language"));
                    string Engine() => engine.Selected >= 0 ? engines[engine.Selected].Id : null;
                    string Lang() => lang.Selected >= 0 ? langs[lang.Selected].Id : null;
                    U05Action(body, act, () => U05Quote(PreviewPlayerOsEngineExport(id, m, Engine(), Lang())), () => TryStartPlayerOsEngineExport(id, m, Engine(), Lang()), engine, lang);
                    break;
            }
        }

        section.ItemSelected += _ => Draw();
        disclosure.Toggled += on =>
        {
            settings.Visible = on;
            if (on)
                Draw();
        };
    }

    private IEnumerable<(string Id, string Name)> U05Languages() => TechAvailability.AvailableLanguageIds.OrderBy(LanguageResearchName).Select(id => (id, LanguageOverviewUi.Name(this, id)));
}
