using System;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string EngineeringLabel(string zh, string en) => Loc.UiText(zh, en);
    private static string EngineeringErrorText(string key) => key switch {
        "engineering.tier" => EngineeringLabel("须先在供应链页投产所选晶圆线。", "Commission the selected wafer line in Supply first."),
        "engineering.mask_pending" => Loc.Tr("industry.hw.mask_pending"),
        "engineering.risk" => EngineeringLabel("风险试产需要定制 ASIC。", "Risk production requires a custom ASIC."),
        "engineering.os" => EngineeringLabel("当前内核或插件缺少已启用的依赖项或硬件支持。", "Required OS plug-ins or hardware capabilities are missing."),
        "engineering.noDies" => EngineeringLabel("该工作点没有可交付的旗舰芯片。请调整频率、冗余或制程。", "No shippable flagship dies at this operating point. Adjust frequency, redundancy or process."),
        "engineering.reticle" => EngineeringLabel("单曝光场上限 858 mm²。拆分 Chiplet 需要 12″ 先进封装。", "Reticle limit is 858 mm². Chiplets require 12″ advanced packaging."),
        "engineering.photonics" => EngineeringLabel("硅光对准工艺尚无法装入掌机或轻薄终端。", "Photonics alignment is not yet qualified for portable devices."),
        _ => HardwareText(key) };
    private static string EngineeringTier(int t) => t switch { 0 => "6″", 1 => "8″", 2 => "12″", _ => "12″ · " + EngineeringLabel("先进封装", "Advanced package") };
    private static HSlider EngineeringSlider(Container card, string id, string title, int first, int last, int current, Func<int,string> format, Action<int> write)
    {
        var text = WorkspaceUi.Text(title + "   " + format(current)); card.AddChild(text);
        var slider = new HSlider { Name = id, MinValue = first, MaxValue = Math.Max(first, last), Step = 1, Value = current, Editable = last > first, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        slider.ValueChanged += value => { text.Text = title + "   " + format((int)value); write((int)value); };
        card.AddChild(slider); return slider;
    }
    private static void EngineeringToggle(Container card, string title, bool current, Action<bool> write)
    {
        var check = new CheckButton { Text = title, ButtonPressed = current };
        Theme.StyleToggle(check, WorkspaceUi.Ink); check.Toggled += write.Invoke; card.AddChild(check);
    }
    private static void EngineeringAction(Container card, string title, Action action, bool enabled = true)
    {
        var button = WorkspaceUi.ActionButton(title, action); button.Disabled = !enabled; card.AddChild(button);
    }
    private void EngineeringSliders(Container card, IndustryHardwareBlueprint b, Action refresh)
    {
        EngineeringSlider(card, "Redundancy", EngineeringLabel("可修复区冗余", "Repairable-area redundancy"), 0, 3, b.SpareGroups,
            n => $"{n * 5}%", n => { b.SpareGroups = n; refresh(); });
        if (b.Asic) {
            var tools = PlayerMaskVerification();
            card.AddChild(WorkspaceUi.Text(Loc.TrF("industry.hw.mask_risk", tools.EdaMaturity, tools.FormalCoverage, tools.FailureChance(b.Architecture))));
        }
        var standardTapeout = b with { Asic = true, RiskProduction = false };
        int monthsSaved = EngineeringLaunchLead(standardTapeout) - EngineeringLaunchLead(standardTapeout with { RiskProduction = true });
        EngineeringSlider(card, "RiskProduction", EngineeringLabel("风险试产", "Risk production"), 0, 1, b.RiskProduction ? 1 : 0,
            n => n == 0 ? EngineeringLabel("常规验证", "Qualified") : Loc.TrF("ui.months_earlier", monthsSaved), n => { b.RiskProduction = n > 0; refresh(); });
        EngineeringSlider(card, "WaferPackage", EngineeringLabel("已投产晶圆线与封装", "Commissioned wafer and package"), 0, Engineering.InstalledTier, b.FabTier, EngineeringTier, n => { b.FabTier = n; refresh(); });
        if (Engineering.InstalledTier < 3) card.AddChild(WorkspaceUi.Text(EngineeringLabel("在供应链页查看年度机台供给、提交报价和安装到货机台。", "Open Supply to review annual equipment availability, submit a bid and commission delivered tools."), 13));
        EngineeringToggle(card, Loc.Tr("ui.die_binning"), b.Binning, value => { b.Binning = value; refresh(); });
        EngineeringToggle(card, "Chiplet", b.Chiplet, value => { b.Chiplet = value; refresh(); });
    }
    private void EngineeringDiagrams(Container card, IndustryHardwareBlueprint b, IndustryHardwareQuote quote, bool own)
    {
        var wafer = own ? quote.Wafer : quote.Foundry;
        var rows = WorkspaceUi.Actions(); card.AddChild(rows);
        var waferBox = WorkspaceUi.Stack(); waferBox.CustomMinimumSize = new(210,0); rows.AddChild(waferBox);
        var dieBox = WorkspaceUi.Stack(); dieBox.CustomMinimumSize = new(210,0); rows.AddChild(dieBox);
        DrawEngineeringWafer(waferBox, b, wafer, own);
        DrawEngineeringDie(dieBox, b, wafer.Chiplets);
    }
    private static void DrawEngineeringWafer(Container waferBox, IndustryHardwareBlueprint b, HardwareEngineeringWafer wafer, bool own)
    {
        WorkspaceUi.Heading(waferBox, Loc.Tr("industry.tech.metric.yield") + " · " + EngineeringTier(b.FabTier), own ? Loc.Tr("campus.window.own_fab") : Loc.Tr("campus.window.foundry"));
        HardwareEngineeringCharts.Wafer(waferBox, wafer);
        waferBox.AddChild(WorkspaceUi.Text(Loc.Tr("campus.window.bin_legend"), 13));
        waferBox.AddChild(WorkspaceUi.Text($"{wafer.Flagship:P1} / {wafer.Cut:P1} / {wafer.Scrap:P1}\n{wafer.Cols} × {wafer.Cols}  ·  N = {wafer.Dies}\nD₀ = {wafer.Defects:F3} / cm²", 14));
        waferBox.AddChild(WorkspaceUi.Text($"Y(Murphy) {wafer.FixedYield:P1} × Y(Poisson) {wafer.RepairYield:P1}   ·   " + Loc.TrF("campus.window.wafer_credit", U06Cash(wafer.Credit))));
    }
    private static void DrawEngineeringDie(Container dieBox, IndustryHardwareBlueprint b, int chiplets)
    {
        var die = HardwareEngineeringPhysics.Layout(b);
        WorkspaceUi.Heading(dieBox, Loc.Tr("industry.gov.area.architecture") + $" · {die.Total:F1} mm²", $"{b.NodeNm} nm · {chiplets} × {die.Total / chiplets:F1} mm²");
        HardwareEngineeringCharts.Die(dieBox, die);
        dieBox.AddChild(WorkspaceUi.Text(Loc.Tr("campus.window.die_areas") + $"\n{die.Fixed:F1} / {die.Repairable:F1} / {die.Spare:F1} mm²\n" + Loc.Tr("campus.window.rom_legend"), 14));
    }
    private void EngineeringSupply(VBoxContainer sheet)
    {
        var e = Engineering; var card = WorkspaceUi.Card(sheet);
        void Redraw() => ShowIndustryDesk("hardware");
        WorkspaceUi.Heading(card, EngineeringLabel("上游设备与晶圆长约", "Equipment and wafer contracts"), EngineeringTier(e.InstalledTier));
        DrawEquipmentAuctions(card);
        int next = e.InstalledTier + 1;
        if (next <= 3) EngineeringAction(card, EngineeringLabel("扩产", "Commission") + $" {EngineeringTier(next)}  ¥{HardwareEngineeringBalance.At("capex", next):N0}", () => { EngineeringExpand(); Redraw(); },
            _res.Money >= HardwareEngineeringBalance.At("capex", next) && CanCommissionEquipment(next));
        card.AddChild(WorkspaceUi.Text(EngineeringLabel("上月稼动率 / 新增月折旧", "Last utilization / monthly expansion depreciation") + $"  {e.Utilization:P0} / ¥{EngineeringDepreciation:N0}"));
        card.AddChild(WorkspaceUi.Text($"{Loc.Tr("industry.competition.pact.design_win")} · {e.DesignWinBuyer} · {U06Count(e.DesignWinUnits)} · {Loc.Tr("news.revenue")} ¥{e.DesignWinReceipts:N0}"));
        foreach (var part in Hardware.Products.Where(p => !p.Retired && p.FirstSale != null && p.Blueprint.Form is IndustryDevice.Coprocessor or IndustryDevice.GraphicsCard or IndustryDevice.BaseStation)) {
            bool eligible = TryQuoteDesignWin(part, out var buyer, out _);
            bool hasSecondSource = eligible && DesignWinSecondSource(buyer) != null;
            foreach (bool second in new[] { false, true }) EngineeringAction(card, part.Name + " · " + (second ? EngineeringLabel("含第二供应源授权", "License a second source") : EngineeringLabel("独家供货", "Single source")),
                () => { EngineeringSignDesignWin(part, second); Redraw(); }, eligible && (!second || hasSecondSource));
        }
        if (e.ContractEnd > GameMonth) card.AddChild(WorkspaceUi.Text($"{U06Text("contract")} · {EngineeringDate(e.ContractStart)} — {EngineeringDate(e.ContractEnd - 1)} · ¥{e.ContractUnit:N2}"));
        card.AddChild(WorkspaceUi.Text(EngineeringLabel("尚欠长约款", "Unpaid contract settlement") + $" ¥{e.ContractArrears:N2}"));
        var foundries = RegionalFoundries();
        foreach (var contract in e.FoundryCommitments.Where(c => c.OwnerId == null || c.OwnerId == PlayerTechCompany))
            card.AddChild(WorkspaceUi.Text($"{Loc.Tr("opening.area."+contract.Region)} · {(contract.ChipId == null ? Hardware.Products.Find(p=>p.Id==contract.Product)?.Name : HardwareDevelopment.Chips.Find(c => c.Id == contract.ChipId)?.Spec.Name)} · " +
                $"{EngineeringDate(contract.Start)} — {EngineeringDate(contract.End-1)} · {HardwareText("units",contract.Units)} × ¥{contract.LockedUnitPrice:N2}"));
        foreach (var chip in HardwareDevelopment.Chips.Where(c => c.Spec.OwnerId == PlayerTechCompany && (c.PublishedMonth.HasValue || c.TapeoutDueMonth.HasValue))) U06ChipContract(card,chip,Redraw);
        foreach (var p in Hardware.Products.Where(p => !p.Retired)) DrawFoundryCommitmentOffer(card,p,foundries,Redraw);
    }
    private string EngineeringDate(int month) => $"{CalendarYearAt(month)}-{month % 12 + 1:00}";
    private void EngineeringArchive(VBoxContainer sheet)
    {
        var products = Hardware.Products.Where(p => p.FirstSale != null).OrderByDescending(p => p.FirstSale.Month).ToArray();
        if (products.Length == 0) { sheet.AddChild(WorkspaceUi.Text(EngineeringLabel("首批交付后生成硬件档案。", "The first shipment creates a hardware archive card."))); return; }
        var filter = HardwareEngineeringPicker(); sheet.AddChild(filter); filter.AddItem(EngineeringLabel("全部年代", "All decades"));
        var decades = products.Select(p => CalendarYearAt(p.FirstSale.Month) / 10 * 10).Distinct().ToArray(); foreach (int d in decades) filter.AddItem(d.ToString());
        var forms = HardwareEngineeringPicker(); sheet.AddChild(forms); forms.AddItem(EngineeringLabel("全部产品线", "All product lines")); foreach (var form in Enum.GetValues<IndustryDevice>()) forms.AddItem(HwChoice(form));
        var list = WorkspaceUi.Stack(); sheet.AddChild(list);
        void Fill() {
            WorkspaceUi.Clear(list);
            foreach (var p in products.Where(p => (filter.Selected == 0 || CalendarYearAt(p.FirstSale.Month) / 10 * 10 == decades[filter.Selected - 1]) && (forms.Selected == 0 || (int)p.Blueprint.Form == forms.Selected - 1))) {
                var card = WorkspaceUi.Card(list); WorkspaceUi.Heading(card, p.Name, EngineeringDate(p.FirstSale.Month) + " · " + HwChoice(p.Blueprint.Form));
                HardwareEngineeringCharts.Die(card, HardwareEngineeringPhysics.Layout(p.Blueprint), 92);
                card.AddChild(WorkspaceUi.Text((p.FirstSale.NetCash >= 0 ? EngineeringLabel("首批交付实现正现金流", "Launch shipments generated positive cash flow") : EngineeringLabel("首批投入超过回款", "Launch outlays exceeded receipts")) + $" · {p.ShippedUnits:N0}"));
                DrawHardwareReceipt(card, p.FirstSale);
            }
        }
        filter.ItemSelected += _ => Fill(); forms.ItemSelected += _ => Fill(); Fill();
    }
}
