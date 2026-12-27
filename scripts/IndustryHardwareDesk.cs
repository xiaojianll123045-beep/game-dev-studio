using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string HwChoice<T>(T value) where T : struct, Enum => HardwareText(typeof(T).Name + "." + value);
    private string FoundryBidText(IndustryHardwareBlueprint blueprint, IndustryBid bid, bool crossArchitecture)
    {
        var quote = HardwareQuoteForBid(blueprint, 1, crossArchitecture, bid);
        return HardwareText("IndustryBid." + bid, quote.FoundryInvoice, IndustryHardwareDesign.BidCapacity(bid),
            IndustryHardwareDesign.LeadMonths(bid) + FoundryEmbargoDelay);
    }

    private static OptionButton HardwareEngineeringPicker()
    {
        var picker = new OptionButton();
        StyleBusinessPicker(picker);
        picker.AddThemeColorOverride("font_disabled_color", DeskSlate);
        picker.GetPopup().AddThemeColorOverride("font_disabled_color", DeskSlate);
        return picker;
    }

    private static OptionButton HwPick<T>(Container parent, string label, IEnumerable<T> values, T current, Func<T, string> display, Action<T> change,
        Func<T, string> locked = null, Func<T, string> detail = null)
    {
        var row = WorkspaceUi.Actions();
        var caption = WorkspaceUi.Text(HardwareText(label));
        // Let the flow move the picker to the next line when the pair is too wide.
        caption.AutowrapMode = TextServer.AutowrapMode.Off;
        row.AddChild(caption);
        var picker = HardwareEngineeringPicker();
        var options = values.ToArray();
        foreach (var item in options) picker.AddItem(display(item));
        void RefreshAccess() {
            var descriptions = new List<string>();
            for (int index = 0; index < options.Length; index++) {
                var item = options[index];
                string reason = locked?.Invoke(item);
                string title = display(item);
                picker.SetItemText(index, reason == null ? title : title + " · " + reason);
                picker.SetItemDisabled(index, reason != null);
                string hint = reason ?? detail?.Invoke(item) ?? "";
                picker.SetItemTooltip(index, hint);
                if (hint.Length > 0) descriptions.Add(title + " · " + hint);
            }
            picker.AccessibilityDescription = picker.TooltipText = string.Join("\n", descriptions);
        }
        if (locked != null || detail != null) {
            RefreshAccess();
            picker.GetPopup().AboutToPopup += RefreshAccess;
        }
        picker.Disabled = options.Length == 0;
        if (options.Length > 0) picker.Select(Math.Max(0, Array.IndexOf(options, current)));
        picker.ItemSelected += i => { if (!picker.IsItemDisabled((int)i)) change(options[(int)i]); };
        row.AddChild(picker);
        parent.AddChild(row);
        return picker;
    }
    private static CheckButton HwToggle(Container parent, string key, bool current, Action<bool> change)
    {
        var toggle = new CheckButton { Text = HardwareText(key), ButtonPressed = current };
        Theme.StyleToggle(toggle, WorkspaceUi.Ink);
        toggle.Toggled += value => change(value);
        parent.AddChild(toggle);
        return toggle;
    }
    private const int HardwareRetailPriceMaximum = 10000;

    private static void HwPrice(Container parent, double current, Action<double> update, Func<double, string> validate = null)
    {
        var label = WorkspaceUi.Text(HardwareText("price", current));
        parent.AddChild(label);
        var row = new HBoxContainer();
        var slider = new HSlider { MinValue = 1, MaxValue = HardwareRetailPriceMaximum, Step = 1,
            Value = current, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var input = new SpinBox { MinValue = 1, MaxValue = HardwareRetailPriceMaximum, Step = 1, Value = current };
        void Apply(double value)
        {
            string reason = validate?.Invoke(value);
            if (!string.IsNullOrEmpty(reason)) {
                slider.SetValueNoSignal(current);
                input.SetValueNoSignal(current);
                label.Text = HardwareText("price", current) + " · " + reason;
                return;
            }
            current = value;
            slider.SetValueNoSignal(value);
            input.SetValueNoSignal(value);
            label.Text = HardwareText("price", value);
            update(value);
        }
        slider.ValueChanged += Apply;
        input.ValueChanged += Apply;
        row.AddChild(slider);
        row.AddChild(input);
        parent.AddChild(row);
    }

    private static void HwStockTarget(Container parent, IndustryHardwareProduct platform)
    {
        var input = new SpinBox { MinValue = 0, MaxValue = int.MaxValue, Step = 1, Value = platform.StockTarget };
        var row = new HBoxContainer();
        row.AddChild(WorkspaceUi.Text(HardwareText("buffer")));
        foreach (int target in new[] { 0, 25, 100, 300 })
            row.AddChild(WorkspaceUi.ActionButton(HardwareText("units", target), () => input.Value = target));
        parent.AddChild(row);
        input.ValueChanged += value => platform.StockTarget = (int)value;
        parent.AddChild(input);
    }
    private string _hardwarePage = "design";
    private int _hardwareCompare;
    private int _hardwareReport;
    private bool _hardwareLaunchReceipt;
    private void BuildIndustryHardware(VBoxContainer body)
    {
        if (!HardwareWorkshopReady) return;
        var tabs = WorkspaceUi.Actions();
        body.AddChild(tabs);
        var sheet = WorkspaceUi.Stack();
        body.AddChild(sheet);
        void Draw(string page) {
            _hardwarePage = page;
            WorkspaceUi.Clear(sheet);
            if (page == "factory") DrawHardwareLines(sheet);
            else if (page == "engineeringSupply") EngineeringSupply(sheet);
            else if (page == "engineeringProfiler") DrawHardwareEngineeringProfiler(sheet, null);
            else if (page == "engineeringArchive") EngineeringArchive(sheet);
            else if (page == "sales") DrawHardwareSales(sheet);
            else if (page == "hardwareResearch") BuildHardwareResearchProjects(sheet, () => Draw(page));
            else DrawHardwareDesign(sheet);
        }
        foreach (var page in new[] { "design", "sales", "factory" })
            tabs.AddChild(WorkspaceUi.ActionButton(HardwareText("page." + page), () => Draw(page)));
        tabs.AddChild(WorkspaceUi.ActionButton("OS / ABI", () => ShowIndustryDesk("os")));
        tabs.AddChild(WorkspaceUi.ActionButton(CrewText("硬件研发", "Hardware research", "أبحاث العتاد"), () => Draw("hardwareResearch")));
        foreach (var (id, title) in new[] { ("engineeringSupply", EngineeringLabel("供应链", "Supply")), ("engineeringProfiler", Loc.Tr("design.engineering.profiler")), ("engineeringArchive", EngineeringLabel("物理档案室", "Hardware archive")) })
        {
            var button = WorkspaceUi.ActionButton(title, () => Draw(id));
            button.Name = id;
            tabs.AddChild(button);
        }
        if (FoundryAvailable) tabs.AddChild(WorkspaceUi.ActionButton(HardwareText("foundry"), OpenFoundryFromMore));
        Draw(_hardwarePage);
    }

    private void DrawHardwareDesign(VBoxContainer sheet)
    {
        var b = Hardware.Draft;
        var editor = WorkspaceUi.Card(sheet);
        var preview = WorkspaceUi.Card(sheet, WorkspaceUi.Soft);
        var launch = WorkspaceUi.ActionButton(HardwareText("commission"), () => {
            if (CommissionHardware()) { _hardwarePage = "sales"; _hardwareReport = Hardware.Products[^1].Id; }
            ShowIndustryDesk("hardware");
        }, true);
        var name = new LineEdit { Text = Hardware.DraftName, PlaceholderText = HardwareText("name"), MaxLength = 60 };
        StyleBusinessInput(name);
        editor.AddChild(name);
        int compare = _hardwareCompare;
        OptionButton compatibility = null, tender = null;
        CheckButton workstation = null;
        Action refreshProfiler = null;
        void Refresh() {
            WorkspaceUi.Clear(preview);
            if (workstation != null) workstation.Visible = b.Form != IndustryDevice.BaseStation;
            var previous = PreviousHardware(b);
            if (compatibility != null) {
                compatibility.Disabled = b.Slim;
                var mode = b.Slim ? HardwareGeneration(previous)?.Blueprint.Compatibility ?? b.Compatibility : b.Compatibility;
                compatibility.Select((int)mode);
            }
            bool cross = HardwareCross(previous, b);
            if (tender != null)
                foreach (var bid in Enum.GetValues<IndustryBid>()) tender.SetItemText((int)bid, FoundryBidText(b, bid, cross));
            var q = HardwareQuote(b, HardwareEfficiency(b), cross);
            double productionCost = Hardware.Lines.Any(l => HardwareLineAvailable(l, b)) ? q.UnitBom : q.OutsourcedBom;
            double fatigue = HardwareLaunchFatigue(b, previous, GameMonth + EngineeringLaunchLead(b));
            var previewModel = new IndustryHardwareProduct { Id = Hardware.NextProductId, Blueprint = b, PredecessorId = previous?.Id ?? 0 };
            bool commercial = IndustryCommercialEdition(b);
            var offer = PlayerHardwareOffer("draft", b, q, HardwareLimits, fatigue, commercial ? 0 : ModelCatalog(previewModel));
            var shelf = ReadRivalRetailShelf().Where(sku => HardwareSegment(sku.Product.Blueprint) == HardwareSegment(b)).SelectMany(sku => sku.Offers()).ToList();
            foreach (var p in Hardware.Products.Where(p => !p.Retired && HardwareSegment(p.Blueprint) == HardwareSegment(b))) {
                var other = HardwareQuote(p.Blueprint, HardwareEfficiency(p.Blueprint), p.CrossArchitecture);
                var existing = PlayerHardwareOffer(RivalHardwareId(p), p.Blueprint, other, HardwareLimits, IndustryHardwareDesign.RemainingFatigue(p, GameMonth), commercial ? 0 : ModelCatalog(p));
                shelf.Add(existing);
                if (p.Blueprint.Binning && p.BinBook.Listed) shelf.Add(EngineeringCutOffer(existing, p, other));
            }
            shelf.Add(offer);
            if (b.Binning) shelf.Add(EngineeringCutOffer(offer, previewModel, q));
            var m = IndustryHardwareMarkets.Allocate(shelf, IndustryYear, GameMonth, MarketPeriodAt(GameMonth));
            var share = m.Shares["draft"];
            WorkspaceUi.Heading(preview, HardwareText("preview"));
            preview.AddChild(WorkspaceUi.Text(HardwareText("bom", q.IdealBom, q.Yield, q.Extras, q.UnitBom, q.OutsourcedBom)));
            preview.AddChild(WorkspaceUi.Text(HardwareText("power", q.Performance, q.Watts, q.Envelope.Watts, q.Volume, q.Envelope.Volume, q.DesignScale)));
            preview.AddChild(WorkspaceUi.Text(HardwareText("margin", q.Nre, q.Retail, q.Retail - productionCost, q.GuardPrice, q.Alpha, q.Beta), 14,
                q.Retail < q.GuardPrice || q.Retail < productionCost ? WorkspaceUi.Warn : WorkspaceUi.Ink));
            preview.AddChild(WorkspaceUi.Text(HardwareText("demand", share.Performance, share.Experience, m.Wait.Performance, m.Wait.Experience, fatigue, q.Retention)));
            if (UsesHouseholdDisplay(b) && q.Performance > TechRoadmap.Balance.StandardDisplayPerformance)
                preview.AddChild(WorkspaceUi.Text(HardwareText("display.reach", IndustryHdDisplayShare, HouseholdDisplayPerformance(q.Performance) / q.Performance)));
            if (HardwareSource(b) is {} source) preview.AddChild(WorkspaceUi.Text(HardwareText("source", source.Name, source.ShippedUnits, source.FirstShipmentBom)));
            if (Hardware.Products.FirstOrDefault(p => p.Id == compare) is {} refProduct) {
                var r = HardwareQuote(refProduct.Blueprint, HardwareEfficiency(refProduct.Blueprint), refProduct.CrossArchitecture);
                preview.AddChild(WorkspaceUi.Text(HardwareText("comparison", refProduct.Name, q.Performance - r.Performance, q.UnitBom - r.UnitBom, q.Watts - r.Watts, q.Retail - r.Retail)));
            }
            EngineeringDiagrams(preview, EngineeringDraft(b), q, Hardware.Lines.Any(l => HardwareLineAvailable(l, b)));
            int ownLead = IndustryHardwareDesign.LeadMonths(IndustryBid.Economy);
            int vendorLead = IndustryHardwareDesign.LeadMonths(b.Bid) + FoundryEmbargoDelay;
            int firstReceipt = Hardware.Lines.Any(l => HardwareLineAvailable(l, b)) ? Math.Min(ownLead, vendorLead) : vendorLead;
            preview.AddChild(WorkspaceUi.Text(EngineeringLabel("预计最早首批交付", "Earliest first delivery") + "  " + EngineeringDate(GameMonth + EngineeringLaunchLead(b) + firstReceipt)));
            var launchPrice = PreviewHardwareLaunchPrice(b,q);
            preview.AddChild(WorkspaceUi.Text(U06Text("floor") + " · " + U06Cash(launchPrice.Floor)));
            string error = HardwareDesignError(b, q, previous);
            if (error.Length == 0 && q.Nre > _res.Money) error = "locked.cash";
            if (error.Length == 0 && string.IsNullOrWhiteSpace(name.Text)) error = "locked.name";
            if (error.Length == 0 && Hardware.Products.Any(p => p.Name.Equals(name.Text.Trim(), StringComparison.OrdinalIgnoreCase))) error = "locked.duplicate";
            if (error.Length > 0) {
                string reason = !HardwareFormReady(b.Form) || !BaseStationInfrastructureReady(b) ? HardwareFormRequirement(b.Form) :
                    !HardwareMediumAvailable(b.Medium) ? HardwareMediumRequirement(b.Medium) : EngineeringErrorText(error);
                preview.AddChild(WorkspaceUi.Text(reason, 14, WorkspaceUi.Warn));
            }
            launch.Disabled = error.Length > 0 || AcquisitionBusinessBlockReason(EmpireKind.Hardware) != null;
            refreshProfiler?.Invoke();
        }
        if (b.OfficeBuild is {} computer) {
            editor.AddChild(WorkspaceUi.Text(PC.Model(computer.Model).Name + " · " + string.Join(" · ",computer.Parts.Select(id=>PC.Part(id).Name))));
            editor.AddChild(WorkspaceUi.ActionButton(PcText("none"),()=>{ b.OfficeBuild=null; ShowIndustryDesk("hardware"); }));
        }
        name.TextChanged += text => { Hardware.DraftName = text; Refresh(); };
        var companies = TopologyCompanyNames(out _);
        string Origin(string id) => WorldTechnology.FirstEvidence(id) is {} origin && WorldTechCatalog.BuiltIn.Find(id) is {} def
            ? TopologyEvidence(def, origin, companies) : null;
        void Select<T>(string label, T[] opts, T current, Action<T> write, Func<T, string> locked = null,
            Func<T, string> detail = null) where T : struct, Enum =>
            HwPick(editor, label, opts, current, HwChoice, val => { write(val); Refresh(); }, locked, detail);
        void Switch(string key, bool current, Action<bool> write) => HwToggle(editor, key, current, val => { write(val); Refresh(); });
        void TechSwitch(string id, bool current, Action<bool> write) {
            var toggle = HwToggle(editor, id, current, v => { write(v); Refresh(); });
            toggle.Disabled = !current && !WorldTechnology.IsAvailable(id);
            toggle.TooltipText = Origin(id) ?? TopologyText("requires", TopologyTitle(WorldTechCatalog.BuiltIn.Find(id)));
        }
        string ArchitectureRequirement(int tier) => tier == 2 ? "wide" :
            TechRoadmap.Walls.FirstOrDefault(wall => wall.Stage + 2 == tier) is {} requirement
                ? "industry.wall." + requirement.Id : "wide";
        string ArchitectureOrigin(int tier) => tier <= 1 ? null : Origin(ArchitectureRequirement(tier)) ?? Origin("wide");
        WorkspaceUi.Heading(editor, HardwareText("slot.form"));
        var peripherals = WorkspaceUi.Stack();
        Select("form", Enum.GetValues<IndustryDevice>(), b.Form, v => { b.Form = v; Compatibility(); },
            f => HardwareFormReady(f) ? null : HardwareFormRequirement(f), f => Origin("device." + f));

        void Compatibility() { WorkspaceUi.Clear(peripherals); if (b.Form == IndustryDevice.Peripheral) U06Peripheral(peripherals, Refresh); }
        editor.AddChild(peripherals); Compatibility();
        Switch("slim", b.Slim, v => b.Slim = v);
        WorkspaceUi.Heading(editor, HardwareText("slot.arch"));
        OptionButton memory = null;
        void RefreshMemoryTiers() {
            if (memory == null) return;
            memory.Clear();
            int tiers = HardwareEngineeringStack.MemoryTiers(b.Architecture);
            for (int i = 1; i <= tiers; i++)
                memory.AddItem(HardwareText("tier", i) + " · " + EngineeringMemoryText(HardwareEngineeringStack.MemoryKb(b with { Memory = i })));
            memory.Select(b.Memory <= tiers ? b.Memory - 1 : -1);
        }
        var architecture = HwPick(editor, "architecture", Enumerable.Range(1, 8), b.Architecture,
            tier => HardwareText("tier", tier), tier => {
                b.Architecture = tier;
                b.Memory = Math.Min(b.Memory, HardwareEngineeringStack.MemoryTiers(tier));
                RefreshMemoryTiers();
                Refresh();
            }, tier => tier <= HardwareLimits.Architecture ? null :
                TopologyText("requires", TopologyTitle(WorldTechCatalog.BuiltIn.Find(
                    WorldTechnology.IsAvailable("wide") ? ArchitectureRequirement(tier) : "wide"))),
            ArchitectureOrigin);
        if (b.Architecture > HardwareLimits.Architecture) architecture.Select(-1);
        TechSwitch("risc", b.Risc, v => b.Risc = v);
        Select("accelerator", Enum.GetValues<IndustryAccelerator>(), b.Accelerator, v => b.Accelerator = v,
            a => AcceleratorTechnology(a) is string id && !WorldTechnology.IsAvailable(id)
                ? TopologyText("requires", TopologyTitle(WorldTechCatalog.BuiltIn.Find(id))) : null,
            a => AcceleratorTechnology(a) is string id ? Origin(id) : null);
        EngineeringSlider(editor, "OperatingPoint", "V/f", 0, 2, b.Vf, n => new[] { "ECO", "STD", "OC" }[n], n => { b.Vf = n; Refresh(); });
        WorkspaceUi.Heading(editor, HardwareText("slot.process"));
        var processTiers = Enumerable.Range(1, HardwareLimits.Process);
        var masks = processTiers.Select(t => (Tier: t, Mask: (int?)null)).ToList();
        foreach (int tier in processTiers.Skip(1)) {
            int end = HardwareEngineeringBalance.DefaultMaskIndex(tier);
            for (int index = HardwareEngineeringBalance.DefaultMaskIndex(tier - 1) + 1; index < end; index++)
                masks.Add((tier, index));
        }
        var processPicker = HwPick<(int Tier, int? Mask)>(editor, "process", masks, (b.Process, b.IntermediateMaskIndex),
            item => HardwareText("tier", item.Tier) + $" · {HardwareEngineeringBalance.At("nodeNm", item.Mask ?? HardwareEngineeringBalance.DefaultMaskIndex(item.Tier)):0} nm",
            item => { (b.Process, b.IntermediateMaskIndex) = item; Refresh(); },
            item => item.Mask.HasValue && !b.Asic ? HardwareText("asic") : null);
        if (b.Process > HardwareLimits.Process) processPicker.Select(-1);
        TechSwitch("asic", b.Asic, v => {
            b.Asic = v;
            if (!v && b.IntermediateMaskIndex.HasValue) {
                b.IntermediateMaskIndex = null;
                processPicker.Select(masks.IndexOf((b.Process, null)));
            }
        });
        EngineeringSliders(editor, b, Refresh);
        WorkspaceUi.Heading(editor, HardwareText("slot.memory"));
        EngineeringSlider(editor, "MemoryBus", Loc.Tr("ui.dram_bandwidth"), 1, Math.Min(4, HardwareLimits.Process + 1), b.BusTier, n => $"×{n}", n => { b.BusTier = n; Refresh(); });
        var memoryRow = WorkspaceUi.Actions();
        memoryRow.AddChild(WorkspaceUi.Text(HardwareText("memory")));
        memory = HardwareEngineeringPicker();
        RefreshMemoryTiers();
        memory.ItemSelected += index => { b.Memory = (int)index + 1; Refresh(); };
        memoryRow.AddChild(memory);
        editor.AddChild(memoryRow);
        Select("medium", Enum.GetValues<IndustryMedium>().Where(m => m != IndustryMedium.Cassette).ToArray(), b.Medium, v => b.Medium = v,
            m => HardwareMediumAvailable(m) ? null : HardwareMediumRequirement(m),
            m => Origin("media." + m) ?? (MediumPrototypeTechnology(m) is string id ? Origin(id) : null));
        WorkspaceUi.Heading(editor, HardwareText("slot.compat"));
        EngineeringAction(editor, "OS / ABI · " + OsText("kernel." + b.Kernel), () => ShowIndustryDesk("os"));
        compatibility = HwPick(editor, "compatibility", Enum.GetValues<IndustryCompatibility>(), b.Compatibility, HwChoice,
            v => { b.Compatibility = v; Refresh(); },
            v => v == IndustryCompatibility.Translation && !WorldTechnology.IsAvailable("compiler")
                ? TopologyText("requires", TopologyTitle(WorldTechCatalog.BuiltIn.Find("compiler"))) : null);
        Switch("security", b.SecurityChip, v => b.SecurityChip = v);
        WorkspaceUi.Heading(editor, HardwareText("slot.pricing"));
        HwPrice(editor, b.Price, v => { b.Price = v; Refresh(); });
        Switch("firmware", b.FirmwareLock, v => b.FirmwareLock = v);
        workstation = HwToggle(editor, "workstation", b.Workstation, v => { b.Workstation = v; Refresh(); });
        Switch("bundle", b.LaunchBundle, v => b.LaunchBundle = v);
        tender = HwPick(editor, "tender", Enum.GetValues<IndustryBid>(), b.Bid, bid => FoundryBidText(b, bid, HardwareCross(PreviousHardware(b), b)), v => { b.Bid = v; Refresh(); });
        if (Hardware.Products.Count > 0) HwPick(editor, "compare", Hardware.Products.Select(p => p.Id).Prepend(0), compare,
            id => id == 0 ? HardwareText("none") : Hardware.Products.First(p => p.Id == id).Name, id => { compare = _hardwareCompare = id; Refresh(); });
        sheet.AddChild(launch);
        Refresh();
        refreshProfiler = BuildHardwareEngineeringProfiler(sheet, null);
    }

    private static string HardwareFormRequirement(IndustryDevice form) => form switch {
        IndustryDevice.BaseStation => Loc.UiText("需要基站技术、固定宽带或经验证的宽字长处理器。", "Requires base station technology, fixed broadband, or a qualified wide processor."),
        IndustryDevice.Handheld => Loc.UiText("先售出使用相同核心的家用机。", "Ship a home console with the same core first."),
        IndustryDevice.Desktop or IndustryDevice.Touch => Loc.UiText("需要已发布的通用图形操作系统和硬件抽象层。", "Publish a general-purpose graphical OS with a hardware abstraction layer."),
        _ => HardwareText("locked.tech")
    };
    private static string HardwareMediumRequirement(IndustryMedium medium) {
        string media = HwChoice(medium);
        string alternative = MediumPrototypeTechnology(medium) is string id ? TopologyTitle(WorldTechCatalog.BuiltIn.Find(id)) :
            Loc.UiText("固定宽带和客户端／服务器网络", "fixed broadband and client/server networking");
        return Loc.TrF("ui.prototype_requirement", media, alternative);
    }

    private void DrawHardwareLines(VBoxContainer sheet)
    {
        DrawHardwareCapacityPreview(sheet);
        var state = Hardware;
        foreach (var model in state.Products.Where(p => !p.Retired && !p.Runout)) U06Components(sheet,model,() => ShowIndustryDesk("hardware"));
        var header = WorkspaceUi.Card(sheet);
        WorkspaceUi.Heading(header, HardwareText("lines"), HardwareText("line.summary", state.LastRent, state.LastLineFees, state.DepreciationDue));
        void LineOffer(Container panel, IndustryHardwareLine existing = null) {
            int process = state.Draft.Process;
            var quote = existing == null ? QuoteNewHardwareLine(process) : PreviewHardwareLine(process, existing.CapitalId);
            string title = HardwareText(existing == null ? "buy.line" : "upgrade",process,quote.Cost);
            var button = WorkspaceUi.ActionButton(title,() => {
                if (existing == null ? BuyHardwareLine(process) : ScheduleHardwareLine(process, existing.CapitalId))
                    ShowIndustryDesk("hardware");
            });
            button.Disabled = !quote.Allowed; panel.AddChild(button);
            panel.AddChild(WorkspaceUi.Text(quote.OnlineMonth > 0 ? EngineeringDate(quote.OnlineMonth) + " · " + quote.Reason : quote.Reason));
        }
        LineOffer(header);
        header.AddChild(WorkspaceUi.Text(EngineeringLabel("自有线投片至入库（月）", "Own-line production lead (months)") + "  " + IndustryHardwareDesign.LeadMonths(IndustryBid.Economy)));
        foreach (var line in state.Lines) {
            var card = WorkspaceUi.Card(sheet);
            int index = state.Lines.IndexOf(line) + 1;
            WorkspaceUi.Heading(card, HardwareText("line.title", index, line.Process));
            card.AddChild(WorkspaceUi.Text(EngineeringLabel("月产能 / 已生产 / 已出租 / 月折旧", "Capacity / produced / rented / monthly depreciation") +
                $"   {line.Capacity} / {line.LastBuilt} / {line.LastRented} / ${line.Depreciation:N0}"));
            if (state.Draft.Process > line.Process) LineOffer(card,line);
            var expansion = WorkspaceUi.ActionButton(Loc.TrF("world_economy.foundry.expand", LineExpansionPrice(line)),
                () => { if (ExpandHardwareLine(line)) ShowIndustryDesk("hardware"); });
            expansion.Disabled = !CanExpandHardwareLine(line);
            card.AddChild(expansion);
            var tools = line.Tooling;
            double fee = .08 * IndustryHardwareFactory.LinePrice(0, line.Process);
            var retool = WorkspaceUi.ActionButton(HardwareText("retool", fee), () => { RetoolHardwareLine(line, tools); ShowIndustryDesk("hardware"); });
            void SelectTooling(IndustryTooling t) {
                tools = t;
                retool.Disabled = tools == line.Tooling || !HardwareToolingAvailable(t) || GameMonth < line.RetoolUntil || fee > _res.Money;
            }
            HwPick(card, "tooling", Enum.GetValues<IndustryTooling>(), tools, HwChoice, SelectTooling,
                t => HardwareToolingAvailable(t) ? null : !HardwareMediumAvailable(IndustryMedium.Disc)
                    ? HardwareMediumRequirement(IndustryMedium.Disc) : HardwareText("obsolete"));
            SelectTooling(tools);
            card.AddChild(WorkspaceUi.Text(HardwareText("line.tooling", HwChoice(line.Tooling), Math.Max(0, line.RetoolUntil - GameMonth))));
            if (line.Tooling == IndustryTooling.Disc && !OpticalLineInUse) card.AddChild(WorkspaceUi.Text(HardwareText("obsolete"), 14, WorkspaceUi.Warn));
            card.AddChild(retool);
            HwToggle(card, "rent", line.RentIdle, v => line.RentIdle = v);
        }
    }

    private void DrawHardwareReceipt(VBoxContainer card, IndustryHardwareSale s)
    {
        card.AddChild(WorkspaceUi.Text(HardwareText("receipt.month", CalendarYearAt(s.Month), s.Month % 12 + 1)));
        card.AddChild(WorkspaceUi.Text(HardwareText("pools", s.PerformancePool, s.PerformanceShare, s.PerformanceWait, s.ExperiencePool, s.ExperienceShare, s.ExperienceWait)));
        card.AddChild(WorkspaceUi.Text(HardwareText("attribution", s.NeutralOrders, s.PriceEffect, s.SdkEffect, s.FatigueEffect, s.Orders - s.CutOrders)));
        card.AddChild(WorkspaceUi.Text(HardwareText("shipping", s.Orders, s.Built, s.External, s.Units, s.Orders - s.Units)));
        card.AddChild(WorkspaceUi.Text(EngineeringLabel("本月新玩家 / 非玩家分流", "New players / non-player diversion") + $"  {s.Players:N0} / {s.Alpha:P1}\n" +
            EngineeringLabel("在网设备月附着率 / 盗版漏损 / 本月付费份数", "Monthly installed-base attach / piracy / paid copies") + $"  {s.Tie:F3} / {s.Beta:P1} / {s.PaidCopies:N0}"));
        var chart = WorkspaceUi.Stack(4);
        card.AddChild(chart);
        DrawIndustryReport(chart, HardwareText("cashflow.title"), HardwareText("write.down", s.WriteDown), [
            new(HardwareText("cash.production"), 0, -s.ProductionCost),
            new(HardwareText("cash.hardware"), -s.ProductionCost, s.HardwareGross - s.ProductionCost),
            new(HardwareText("cash.packin"), s.HardwareGross - s.ProductionCost, s.NetCash),
            new(HardwareText("net"), 0, s.NetCash, Total: true)]);
    }

    private void DrawHardwareSales(VBoxContainer sheet)
    {
        if (Hardware.Products.Count == 0) { sheet.AddChild(WorkspaceUi.Text(HardwareText("empty.sales"))); return; }
        var p = Hardware.Products.FirstOrDefault(x => x.Id == _hardwareReport) ?? Hardware.Products[^1];
        if (ConsoleDevice(p.Blueprint.Form))
            AddConsoleKitOffer(sheet, SignOwnTarget(p), "HardwareConsoleKit", () => ShowIndustryDesk("hardware"));
        else if (IndustryHardwareDesign.IsPlatform(p.Blueprint.Form))
            U02Button(sheet, U02Text("platform"), () => U02ShowDistribution(4, ModelSdkTarget(SignOwnTarget(p))));
        HwPick(sheet, "select.model", Hardware.Products, p, x => x.Name, x => { _hardwareReport = x.Id; ShowIndustryDesk("hardware"); });
        var card = WorkspaceUi.Card(sheet);
        WorkspaceUi.Heading(card, p.Name, HardwareText("stock", p.ShippedUnits, p.PlayerUnits, p.Inventory, p.InventoryValue, p.InTransit.Sum(l => l.Units)));
        EngineeringCutLedger(card, p);
        if (p.RespinDue > 0) {
            string stepping = p.PaidMaskRepairs < 26 ? $"{(char)('A' + p.PaidMaskRepairs)}0" : $"R{p.PaidMaskRepairs}";
            string notice = EngineeringLabel("A0 验证未通过。待支付重投费用和延期月数", "A0 validation failed. Pending respin charge and delay").Replace("A0", stepping, StringComparison.Ordinal);
            card.AddChild(WorkspaceUi.Text(notice + $"   ${p.RespinDue:N0} / {p.RespinMonths}", 14, WorkspaceUi.Warn));
        }
        if (!string.IsNullOrEmpty(p.ClearanceError)) card.AddChild(WorkspaceUi.Text(EngineeringErrorText(p.ClearanceError), 14, WorkspaceUi.Warn));
        U06Service(card,p.Id,() => ShowIndustryDesk("hardware"));
        U06RegionalReceipts(card,p);
        AddModelLibrary(card, p);
        DrawLaunchBundle(card, p);
        if (p.FirstSale != null) HwToggle(card, "launch.report", _hardwareLaunchReceipt, v => { _hardwareLaunchReceipt = v; ShowIndustryDesk("hardware"); });
        var s = _hardwareLaunchReceipt && p.FirstSale != null ? p.FirstSale : p.LastSale;
        if (s.Month > 0) DrawHardwareReceipt(card, s);
        else card.AddChild(WorkspaceUi.Text(HardwareText("pending", CalendarYearAt(p.LaunchMonth), p.LaunchMonth % 12 + 1)));
        if (p.Retired) { card.AddChild(WorkspaceUi.Text(HardwareText("retired"))); return; }
        DrawHardwarePreload(card, p);
        HwPrice(card, p.Blueprint.Price, v => SetHardwareRetailPrice(p.Id, v), v => PreviewHardwareRetailPrice(p.Id, v).Reason);
        HwToggle(card, "overflow", p.Overflow, v => p.Overflow = v);
        HwPick(card, "tender", Enum.GetValues<IndustryBid>(), p.Blueprint.Bid, bid => FoundryBidText(p.Blueprint, bid, p.CrossArchitecture), v => p.Blueprint.Bid = v);
        HwStockTarget(card, p);
        card.AddChild(WorkspaceUi.ActionButton(HardwareText("derive"), () => {
            // Preload targets and OEM agreements belong to the source model. Select again after registration.
            Hardware.Draft = p.Blueprint with { Preload = null }; Hardware.DraftName = ""; _hardwareCompare = p.Id; _hardwarePage = "design"; ShowIndustryDesk("hardware");
        }));
        var retire = WorkspaceUi.ActionButton(HardwareText("retire"), () => {
            p.Runout = true;
            if (p.Inventory == 0 && p.InTransit.Count == 0 && p.BinBook.Stock == 0 && p.BinBook.Pending.Count == 0) p.Retired = true;
            ShowIndustryDesk("hardware");
        });
        retire.Disabled = p.Runout;
        card.AddChild(retire);
    }
}
