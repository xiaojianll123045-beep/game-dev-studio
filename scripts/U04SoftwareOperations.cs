using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static CheckBox U04Check(VBoxContainer page, string text, bool value, Action<bool> change)
    {
        var check = new CheckBox { Text = text, ButtonPressed = value, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        Theme.StyleToggle(check, DeskInk);
        page.AddChild(check);
        check.Toggled += on => change(on);
        return check;
    }

    private Action U04Operations(VBoxContainer page, SoftwareRelease release)
    {
        var line = release.ProductLine;
        var root = page;
        page = U04Section(root, U04Text("operations"), "Operations");
        var terms = ReadF09OperatingTerms(release);
        Action refresh = () => { };
        if (release.Plan.Mode == SoftwareMode.Subscription)
            SoftwareNumber(page, Loc.Tr("ui.price"), Loc.Tr("ui.price"), ProductPricing.Min, ProductPricing.Max, terms.MonthlyPrice,
                value => { terms = terms with { MonthlyPrice = value }; refresh(); });
        var support = new[] { Loc.Tr("dev.polish_standard"), "SLA II", "SLA III" };
        SoftwareLocalizedPick(page, "SLA", support, (int)terms.Support, i => { terms = terms with { Support = (SoftwareSupportTier)i }; refresh(); });
        U04Check(page, Loc.Tr("hud.contracts") + " · B2B", terms.AcceptEnterprise, on => { terms = terms with { AcceptEnterprise = on }; refresh(); });
        U04Check(page, U04Text("site"), terms.AcceptSites, on => { terms = terms with { AcceptSites = on }; refresh(); });
        var forecast = BusinessLabel(page, "", "");
        var schedule = BusinessButton(page, Loc.Tr("set.apply"), () => { TryScheduleF09OperatingChange(release, terms); refresh(); });
        var contracts = BusinessLabel(page, "", "");
        page = U04Section(root, U04Text("priority"), "Policy");
        int priority = release.F06MaintenancePriority, threshold = release.F06AutoRepairThreshold;
        SoftwareLocalizedPick(page, U04Text("priority"), new[] { Loc.Tr("mod_risk.low"), Loc.Tr("mod_risk.medium"), Loc.Tr("mod_risk.high") }, priority,
            i => { priority = i; refresh(); });
        SoftwareNumber(page, U04Text("threshold"), U04Text("threshold"), 0, int.MaxValue, threshold, i => { threshold = i; refresh(); });
        bool all = false;
        U04Check(page, U04Text("all"), false, on => { all = on; refresh(); });
        SoftwareRelease[] Selected() => all ? _software.Library.Where(r => r.ProductLine?.Retired != true).ToArray() : new[] { release };
        var policy = BusinessLabel(page, "", "");
        var apply = BusinessButton(page, Loc.Tr("set.apply"), () => {
            foreach (var title in Selected())
                if (SetSoftwareMaintenancePriority(title, priority)) SetSoftwareAutoRepairThreshold(title, threshold);
            refresh();
        });
        page = U04Section(root, U04Text("importer"), "Importer");
        var sources = SoftwareMarketCatalog().Select(p => p.Release.Plan).Where(p => p.Genre == release.Plan.Genre &&
            !string.IsNullOrEmpty(p.ProductLine?.FormatId) && p.ProductLine.FormatId != release.Plan.ProductLine.FormatId)
            .DistinctBy(p => p.ProductLine.FormatId).OrderBy(p => p.Name).ToArray();
        string format = sources.FirstOrDefault()?.ProductLine.FormatId;
        SoftwareLocalizedPick(page, U04Text("importer"), sources.Select(p => p.Name + " · " + p.ProductLine.FormatId).ToArray(), sources.Length == 0 ? -1 : 0,
            i => { format = sources[i].ProductLine.FormatId; refresh(); });
        var importer = BusinessButton(page, U04Text("importer"), () => { if (TryBuildSoftwareImporter(release, format)) ShowSoftwareRelease(release); else refresh(); });
        var importQuote = BusinessLabel(page, "", "");
        var oem = U04Preinstall(U04Section(root, U04Text("preinstall"), "OEM"), release);
        var outlets = U04Outlets(U04Section(root, U04Text("channel"), "Outlets"), release);
        refresh = () => {
            var quote = PreviewF09OperatingChange(release, terms);
            forecast.Text = (release.Plan.Mode == SoftwareMode.Subscription ? $"¥{release.Plan.MonthlyPrice} · " : "") + $"{support[(int)release.F09Support]} → {U04Month(quote.EffectiveMonth)}";
            if (release.F09PendingOperatingChange is { } pending) forecast.Text += $" · ✓ ¥{pending.Terms.MonthlyPrice} · {support[(int)pending.Terms.Support]}";
            forecast.Text += "\n" + (quote.CanApply ? string.Join("\n", quote.Regions.Select(r =>
                $"{DistributionRegionName(r.Region)} · {r.Subscribers:N0} × ¥{r.OldPrice:N0} → ¥{r.NewPrice:N0} · {U04Text("churn")} {r.EstimatedCancellation:P1}\nSLA {r.Service.ActualAvailability:P1}/{r.Service.TargetAvailability:P1} · {U04Text("support")} ¥{r.Service.SupportCost:N0} · {U04Text("hosting")} ¥{r.Service.HostingCost:N0}")) : quote.DisabledReason);
            schedule.Disabled = !quote.CanApply || terms == ReadF09OperatingTerms(release);
            schedule.TooltipText = quote.DisabledReason;
            contracts.Text = string.Join("\n", ReadF09SoftwareContracts(release).Select(c =>
                $"{DistributionRegionName(c.Region)} · {c.Seats:N0} ({c.Sites} × {c.SeatsPerSite}) · {U04Month(c.StartMonth)} → {U04Month(c.EndMonth)} · ¥{c.Total:N0} · {c.Discount:P0} · SLA {(int)c.MinimumSupport + 1} · ⚠ ¥{c.BreachCharge:N0} · {(c.System == null ? "" : U04SystemName(c.System))} {c.ExtensionLanguage} {c.RequiredFormat}"));
            contracts.Visible = contracts.Text.Length > 0;
            var titles = Selected();
            var estimate = PreviewSoftwareMaintenance(release, SoftwareUpdate.Stability);
            policy.Text = $"{titles.Length} × {U04Text("priority")} {priority} · {U04Text("threshold")} {threshold}\n" +
                (estimate.BlockedReason ?? $"{estimate.PersonDays:N1} {U04Text("persondays")} → {estimate.EarliestDay} d");
            apply.Disabled = !titles.Any(r => r.ProductLine?.Retired != true && (r.F06MaintenancePriority != priority || r.F06AutoRepairThreshold != threshold));
            var tool = PreviewSoftwareImporter(release, format);
            importer.Disabled = tool.BlockReason != null;
            importQuote.Text = tool.BlockReason ?? $"{tool.Days} d · ¥{tool.Cost:N0}";
            if (line.ImportFormats.Count > 0) importQuote.Text += "\n✓ " + string.Join(", ", line.ImportFormats);
            oem(); outlets();
        };
        return refresh;
    }

    private Action U04Preinstall(VBoxContainer page, SoftwareRelease release)
    {
        Action refresh = () => { };
        var systems = release.ProductLine.SupportedSystems.ToArray();
        var system = systems.FirstOrDefault();
        SoftwareLocalizedPick(page, "OEM · OS", systems.Select(U04SystemName).ToArray(), system == null ? -1 : 0, i => { system = systems[i]; refresh(); });
        var hardware = FixF10HardwareOwners();
        var models = hardware.Keys.OrderBy(id => id).ToArray();
        string model = null, region = HomeRegion;
        SoftwareLocalizedPick(page, "OEM", models.Prepend("OS").ToArray(), 0, i => { model = i == 0 ? null : models[i - 1]; refresh(); });
        var regions = RegionalMarket.Regions.ToArray();
        SoftwareLocalizedPick(page, Loc.Tr("economy_finance.region"), regions.Select(DistributionRegionName).ToArray(), Array.IndexOf(regions, region), i => { region = regions[i]; refresh(); });
        int months = 1, fee = 0;
        bool trial = false, exclusive = false;
        SoftwareNumber(page, Loc.Tr("ui.month_plural"), Loc.Tr("ui.month_plural"), 1, FixF10SoftwareBalance.Current.PreinstallMaxMonths, months, i => { months = i; refresh(); });
        SoftwareNumber(page, Loc.Tr("ui.price"), Loc.Tr("ui.price"), 0, ProductPricing.Max, fee, i => { fee = i; refresh(); });
        U04Check(page, U04Text("trial"), false, on => { trial = on; refresh(); });
        U04Check(page, Loc.Tr("industry.target.ai.exclusive"), false, on => { exclusive = on; refresh(); });
        FixF10PreinstallTerms Terms() => new(model != null ? hardware[model] : system != null ? FixF10OsOwner(OsProjects.FindProduct(system.SystemId)) : null,
            system, model, region, months, fee, trial, exclusive);
        var info = BusinessLabel(page, "", "");
        var sign = BusinessButton(page, Loc.Tr("ui.confirm"), () => { TrySignSoftwarePreinstall(release, Terms()); refresh(); });
        return refresh = () => {
            var quote = PreviewSoftwarePreinstall(release, Terms());
            sign.Disabled = quote.BlockReason != null;
            info.Text = quote.BlockReason ?? $"{Terms().BuyerId} · {U04Month(quote.StartMonth)} → {U04Month(quote.EndMonth - 1)} · {quote.ReferenceShipments:N0} × ¥{fee} ≤ ¥{quote.MaxInvoice:N0}";
            foreach (var c in release.ProductLine.PreinstallContracts) info.Text += $"\n{U04SystemName(c.Terms.System)} · {DistributionRegionName(c.Terms.Region)} · {c.Covered:N0} · ¥{c.LicenseReceipts + c.ConversionReceipts:N0}";
        };
    }
}
