using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    // Keep the clicked region and selected commissioning id local to each open window.
    private void OpenCampusWindow(string id)
    {
        if (!CanUseDeskWindows || !HasIndustryCampaign) return;
        _campusToolsCollapsed=true;SetCampusToolsVisibility();
        if (id is "fab" or "chip") { OpenCampusSilicon(id == "fab"); return; }
        if (id == "cloud") { OpenCampusPower(_campusRegion); return; }
        OpenCampusExhibit(id == "archive" ? "event/campus.garage" : id);
    }

    private static string CampusRegionName(string id)
    {
        string key = "campus.region." + id;
        return Loc.HasKey(key) ? Loc.Tr(key) : DistributionRegionName(id);
    }

    private VBoxContainer CampusWindowBody(string title, string name)
    {
        var window = MakeWorkspaceWindow(title, new(700, 530), new(360, 285), name);
        window.Name = name;
        IndustryWorkspaceTheme.Apply(window);
        var scroll = AddScroll(window);
        scroll.HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled;
        scroll.FollowFocus = true;
        var body = WorkspaceUi.Stack();
        scroll.AddChild(body);
        return body;
    }

    private static void WatchCampusWindow(Control body, Func<bool> changed, Action redraw)
    {
        var timer = new Timer { WaitTime = .4, Autostart = true };
        timer.Timeout += () => {
            if (body.IsVisibleInTree() && !WorkspaceUi.HasPendingButtonPress(body) && changed()) redraw();
        };
        body.GetParent().AddChild(timer);
    }

    private void OpenCampusSilicon(bool fab)
    {
        string title = fab ? Loc.TrF("campus.window.wafer.title", Loc.Tr("industry.tech.metric.yield")) :
            Loc.TrF("campus.window.die.title", Loc.Tr("industry.gov.area.architecture"));
        var body = CampusWindowBody(title, fab ? "CampusWafer" : "CampusDie");
        var picker = new OptionButton { Name = "CampusBlueprint", FitToLongestItem = false };
        StyleBusinessPicker(picker);
        body.AddChild(picker);
        var sheet = WorkspaceUi.Stack(); body.AddChild(sheet);
        string regionId = _campusRegion;
        IndustryHardwareLine[] LocalLines() => Hardware.Lines.Where(line =>
            (LatestFactoryReceipt([line])?.Region ?? EngineeringFabRegion) == regionId).ToArray();
        var lines = fab ? LocalLines() : [];
        bool Eligible(IndustryHardwareProduct p) => !p.Retired && (fab || p.FirstSale == null || p.RespinDue > 0);
        int selected = (fab ? Hardware.Products.LastOrDefault(p => Eligible(p) && lines.Any(l => HardwareLineAvailable(l, p.Blueprint))) :
            Hardware.Products.FirstOrDefault(Eligible))?.Id ?? 0;
        (int Month, int Count, int Lines, int Lang, string Name, IndustryHardwareBlueprint Board) stamp = default;
        var selectedProduct = Hardware.Products.Find(p => p.Id == selected);
        (int, int, int, int, string, IndustryHardwareBlueprint) Stamp() =>
            (GameMonth, Hardware.Products.Count, Hardware.Lines.Count, Loc.CurrentLang, Hardware.DraftName, selectedProduct?.Blueprint ?? Hardware.Draft);
        void Draw()
        {
            picker.Clear();
            string draft = Loc.Tr("campus.window.draft");
            picker.AddItem(string.IsNullOrWhiteSpace(Hardware.DraftName) ? draft : draft + " · " + Hardware.DraftName, 0);
            foreach (var product in Hardware.Products.Where(Eligible)) picker.AddItem(product.Name, product.Id);
            int index = picker.GetItemIndex(selected);
            picker.Select(Math.Max(0, index));
            selected = picker.GetSelectedId();
            selectedProduct = Hardware.Products.Find(p => p.Id == selected);
            var b = selectedProduct?.Blueprint ?? Hardware.Draft;
            var design = selectedProduct == null ? EngineeringDraft(b) : b;
            if (fab) lines = LocalLines();
            var localLine = lines.FirstOrDefault(l => HardwareLineAvailable(l, b));
            bool cross = selectedProduct?.CrossArchitecture ?? HardwareCross(PreviousHardware(b), b);
            var q = HardwareQuoteForBid(b, localLine?.Efficiency ?? HardwareEfficiency(b), cross, b.Bid, localLine);
            stamp = (GameMonth, Hardware.Products.Count, Hardware.Lines.Count, Loc.CurrentLang, Hardware.DraftName, b with { });
            WorkspaceUi.Clear(sheet);
            if (fab) {
                bool own = localLine != null;
                WorkspaceUi.Heading(sheet, Loc.Tr("campus.window.utilization"),
                    Hardware.Lines.Count == 0 ? Loc.Tr("campus.window.no_lines") : $"{Engineering.Utilization:P1}");
                int capacity = lines.Sum(l => l.Capacity);
                WorkspaceUi.Heading(sheet, CampusRegionName(regionId), capacity > 0 ?
                    $"{lines.Sum(l => (long)l.LastBuilt + l.LastRented) / (double)capacity:P1}" : "—");
                foreach (var line in lines) sheet.AddChild(WorkspaceUi.Text(
                    $"P{line.Process} · " + Loc.Tr("campus.window.line_output") +
                    $"   {line.LastBuilt:N0} / {line.LastRented:N0} / {line.Capacity:N0}", 14));
                DrawEngineeringWafer(sheet, design, own ? q.Wafer : q.Foundry, own);
            } else {
                string status = selectedProduct == null ? draft : selectedProduct.RespinDue > 0 ? Loc.Tr("campus.window.respin") :
                    selectedProduct.LaunchMonth > GameMonth ? Loc.Tr("campus.window.developing") : Loc.Tr("campus.window.awaiting_shipment");
                WorkspaceUi.Heading(sheet, picker.GetItemText(picker.Selected), status + " · " + HwChoice(b.Form));
                if (selectedProduct != null) sheet.AddChild(WorkspaceUi.Text(HardwareText("pending", CalendarYearAt(selectedProduct.LaunchMonth), selectedProduct.LaunchMonth % 12 + 1)));
                DrawEngineeringDie(sheet, design, q.Wafer.Chiplets);
                foreach (var module in HardwareEngineeringPhysics.Layout(design).Modules.Where(m => m.Area > 0))
                    sheet.AddChild(WorkspaceUi.Text(IndustryArchiveThumbnail.ModuleName(module.Id) + $"   {module.Area:N2} mm²", 14));
                sheet.AddChild(WorkspaceUi.ActionButton(HardwareText("page.design"), () => { _hardwarePage = "design"; ShowIndustryDesk("hardware"); }));
            }
        }
        picker.ItemSelected += index => { selected = picker.GetItemId((int)index); Draw(); };
        Draw();
        WatchCampusWindow(body, () => !picker.GetPopup().Visible && Stamp() != stamp, Draw);
    }

    private void OpenCampusPower(string regionId)
    {
        var region = EmpireRules.Value.Regions.First(r => r.Id == regionId);
        var body = CampusWindowBody(Loc.Tr("campus.window.data_center") + " · " + CampusRegionName(regionId), "CampusPower");
        var metrics = WorkspaceUi.Card(body);
        (double Free, double Rival, double MW, double Load, double Clients, int Language) State() =>
            (Empire.FreeSitePower(region), Empire.CloudRivalMW.GetValueOrDefault(regionId), Empire.CloudMW, Empire.CloudLoad, Empire.CloudClients, Loc.CurrentLang);
        var previous = State();
        void Draw()
        {
            previous = State();
            WorkspaceUi.Clear(metrics);
            WorkspaceUi.Heading(metrics, CampusRegionName(regionId), Loc.Tr("campus.window.grid") + $"   {region.Grid:N1} MW");
            double allocated = region.Grid - previous.Rival - previous.Free;
            metrics.AddChild(WorkspaceUi.Text(Loc.Tr("campus.window.local_quota") + $"   {allocated:N1} MW · PUE {region.Pue:F2}"));
            metrics.AddChild(WorkspaceUi.Text(Loc.Tr("campus.window.other_quota") + $"   {previous.Rival:N1} / {previous.Free:N1} MW"));
            WorkspaceUi.Heading(metrics, Loc.Tr("campus.window.cloud_load"), $"{previous.Load:P1}");
            metrics.AddChild(WorkspaceUi.Progress(previous.Load));
            metrics.AddChild(WorkspaceUi.Text(Loc.Tr("campus.window.network_usage") + $"   {previous.MW:N1} MW / {previous.Clients:N0}"));
        }
        Draw();
        body.AddChild(WorkspaceUi.ActionButton(Loc.Tr("campus.window.cloud_operations"), () => ShowEmpireDesk("cloud", EmpireKind.Cloud)));
        WatchCampusWindow(body, () => State() != previous, Draw);
    }
}
