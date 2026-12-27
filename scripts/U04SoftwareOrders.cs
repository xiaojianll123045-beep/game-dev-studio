using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private void U04FormatFields(VBoxContainer parent, SoftwareProject plan, WizardTechnology.Option[] languages)
    {
        var page = U04Section(parent, Loc.Tr("software.line.update.FormatCompatibility"), "Format");
        var line = plan.ProductLine;
        var entry = new LineEdit { Text = string.IsNullOrWhiteSpace(line.FormatId) ? "software/" + plan.DesktopId : line.FormatId };
        StyleBusinessInput(entry);
        page.AddChild(entry);
        entry.TextChanged += text => line.FormatId = text.Trim();
        foreach (var row in languages.Where(r => r.Enabled))
            U04Check(page, row.Label, line.ExtensionLanguages.Contains(row.Id), on => {
                if (on) line.ExtensionLanguages.Add(row.Id); else line.ExtensionLanguages.Remove(row.Id);
            });
        foreach (var region in RegionalMarket.Regions)
            U04Check(page, DistributionRegionName(region), line.ComplianceRegions.Contains(region), on => {
                if (on) line.ComplianceRegions.Add(region); else line.ComplianceRegions.Remove(region);
            });
    }

    private void U04Tenders(VBoxContainer parent, SoftwareProject plan, Func<SoftwareAdaptationTarget[]> routes)
    {
        var page = U04Section(parent, Loc.Tr("hud.contracts"), "Tenders");
        var regions = RegionalMarket.Regions.ToArray();
        string region = HomeRegion;
        SoftwareCustomTender[] offers = [];
        SoftwareCustomTender tender = null;
        Action refresh = () => { };
        SoftwareLocalizedPick(page, Loc.Tr("economy_finance.region"), regions.Select(DistributionRegionName).ToArray(), Array.IndexOf(regions, region),
            i => { region = regions[i]; refresh(); });
        var picker = SoftwareLocalizedPick(page, Loc.Tr("hud.contracts"), [], -1, i => { tender = offers[i]; refresh(); });
        var info = BusinessLabel(page, "", "");
        var apply = BusinessButton(page, Loc.Tr("dev.take_contract"), () => {
            if (TryStartF09CustomOrder(plan, tender, new WizardTechnology(this).SoftwareMatrix(plan.ProductLine.EngineId), routes(), SoftwareAdaptationSize(plan))) ShowSoftwareProduction(plan);
            else refresh();
        });
        refresh = () => {
            if (!page.Visible) return;
            offers = ReadF09CustomTenders(region, (SoftwareCategory)plan.Genre).ToArray();
            picker.Clear();
            foreach (var order in offers) picker.AddItem(U04SystemName(order.System));
            int i = Math.Max(0, Array.IndexOf(offers, tender));
            tender = offers.ElementAtOrDefault(i);
            if (tender != null) picker.Select(i);
            var quote = PreviewF09CustomOrder(plan, tender, new WizardTechnology(this).SoftwareMatrix(plan.ProductLine.EngineId), routes(), SoftwareAdaptationSize(plan));
            apply.Disabled = !quote.CanApply;
            info.Text = tender == null ? quote.DisabledReason : $"{U04SystemName(tender.System)} · ≥ {tender.MinimumScope + 1} · " +
                string.Join(", ", SoftwareFeatures.Where((_, index) => (tender.RequiredFeatures & 1 << index) != 0).Select(SoftwareName)) +
                $" · {tender.ExtensionLanguage} · {(tender.RequiresCompliance ? DistributionRegionName(region) : "")}\n{U04Month(tender.DueMonth)} · ¥{tender.Fee:N0} · −¥{tender.Bond:N0} · ≥ {tender.MinimumQuality}/100 · ≤ {tender.MaximumBugs} ⚠\n" +
                U04Milestones(quote) + (quote.CanApply ? "" : "\n" + quote.DisabledReason);
        };
        page.VisibilityChanged += refresh;
        BusinessDaily(refresh);
    }

    private static string U04Milestones(SoftwareCustomQuote quote) => string.Join(" · ", quote.Milestones.Select(m =>
        $"{(m.Accepted ? "✓ " : "")}{m.Progress:N0}%: −¥{m.DeliveryCost:N0} / +¥{m.AcceptancePayment:N0}"));

    private void U04TeamRoutes(SoftwareProject draft, SoftwareRelease source, SoftwareProject shelf = null)
    {
        var page = BusinessPage(draft.Name, draft.Name);
        Action refresh = () => { };
        U04PlanRoutes(page, null, draft, () => refresh(), out var routes, false);
        var quote = BusinessLabel(page, "", "");
        var apply = BusinessButton(page, Loc.Tr("ui.confirm"), () => {
            if (shelf != null ? TryReworkLegacySoftwareShelf(shelf, draft.ProductLine, routes()) : TryScheduleSoftwareTeamOrder(draft, source, routes())) ShowSideSoftwareDesk();
            else refresh();
        });
        refresh = () => {
            if (shelf != null)
            {
                var offer = PreviewLegacySoftwareShelf(shelf, draft.ProductLine, routes());
                apply.Disabled = offer.BlockReason != null || _side.Jobs.Count >= 6;
                quote.Text = offer.BlockReason ?? $"{offer.Estimate.MainProjectMonths:N1} {Loc.Tr("ui.month_unit")}";
            }
            else
            {
                var offer = PreviewSoftwareTeamOrder(draft, source, routes());
                apply.Disabled = offer.BlockReason != null;
                quote.Text = offer.BlockReason ?? $"¥{offer.Materials:N0} · {offer.PersonDays:N1} {U04Text("persondays")}";
            }
        };
        refresh();
        BusinessDaily(refresh);
    }

    private void U04PortProgress(VBoxContainer parent, SoftwareProject plan)
    {
        if (plan?.ProductLine?.IndependentPorts.Count is not > 0) return;
        var page = U04Section(parent, Loc.Tr(ProjectAdaptationRules.IndependentRewriteOptionKey), "PortStaff");
        foreach (var port in plan.ProductLine.IndependentPorts)
        {
            var workers = port.Workers.ToHashSet();
            var info = BusinessLabel(page, "", "");
            Action refresh = () => { };
            foreach (var employee in _empMgr.Employees.Where(SoftwareStaffAvailable))
            {
                int id = SidePersonId(employee);
                U04Check(page, employee.DisplayName, workers.Contains(id), on => { if (on) workers.Add(id); else workers.Remove(id); refresh(); });
            }
            var apply = BusinessButton(page, Loc.Tr("set.apply"), () => { TryAssignSoftwarePortStaff(plan, port.System.SystemId, workers); refresh(); });
            refresh = () => {
                var current = plan.ProductLine.IndependentPorts.FirstOrDefault(p => p.System == port.System);
                string reason = PreviewSoftwarePortStaff(plan, port.System.SystemId, workers);
                info.Text = $"{U04SystemName(port.System)} · {current?.RemainingPersonMonths ?? 0:N1} {U04Text("personmonths")} · {current?.Workers.Count ?? 0} → {workers.Count}" + (reason == null ? "" : "\n" + reason);
                apply.Disabled = reason != null || current.Workers.SetEquals(workers);
            };
            refresh(); BusinessDaily(refresh);
        }
    }
}
