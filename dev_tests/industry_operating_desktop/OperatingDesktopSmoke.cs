#if DEBUG
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

public partial class OperatingDesktopSmoke : Node
{
    private GameManager _game;
    private string _output;
    private const BindingFlags Methods = BindingFlags.Instance | BindingFlags.NonPublic;
    private async Task Frames(int count = 4)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
    private T Find<T>(string name) where T : Node => _game.FindChildren(name, "", true, false).OfType<T>().First(n => !n.IsQueuedForDeletion());
    private static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    private void Call(string name, params object[] args) => typeof(GameManager).GetMethod(name, Methods).Invoke(_game, args);
    private async Task Capture(string name)
    {
        await Frames(12);
        if (DisplayServer.GetName() == "headless") return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        Require(image.SavePng(Path.Combine(_output, name + ".png")) == Error.Ok, "capture " + name);
    }
    public override async void _Ready()
    {
        try
        {
            _output = ProjectSettings.GlobalizePath("res://.godot/design-rebuild-check");
            Directory.CreateDirectory(_output);
            GlobalSettings.EnsureLoaded();
            GlobalSettings.Language = 0;
            GlobalSettings.NewGame = true;
            GlobalSettings.LoadGame = false;
            GlobalSettings.TutorialCompleted = true;
            GlobalSettings.AutoSaveEnabled = GlobalSettings.WindowGuidesEnabled = GlobalSettings.ReportPopupsEnabled = false;
            GlobalSettings.SoundEnabled = GlobalSettings.MusicEnabled = false;
            _game = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            _game.Founder.HasCreated = true;
            _game.Founder.CompanyName = "星图工作室";
            await Frames(1);
            GetTree().Root.AddChild(_game);
            await Frames(20);
            _game.Paused = true;
            _game.CloseAll();
            var tutorial = _game.FindChild("DeclineTutorial", true, false) as Button;
            if (tutorial?.IsVisibleInTree() == true) tutorial.EmitSignal(BaseButton.SignalName.Pressed);
            _game.GetNode<TutorialManager>("TutorialManager").LoadProgress(-1, true);
            await Frames();
            var root = GetTree().Root;
            root.Mode = Window.ModeEnum.Windowed;
            root.Size = new(1280, 720);
            await Frames(8);
            Require(_game.GetNode("Building").GetChildCount() == 0, "office geometry allocated in 1980");
            Require(_game.FindChild("OfficeWindow", true, false) == null, "office viewport allocated");
            var board = Find<ScrollContainer>("IndustryOperatingDesk");
            Require(board.IsVisibleInTree() && !Find<GridContainer>("EngineeringReadout").IsVisibleInTree(), "first-session disclosure");
            await Capture("1980-desktop");
            IndustryCampaignData CurrentCampaign() => (IndustryCampaignData)typeof(GameManager).GetProperty("Industry", Methods).GetValue(_game);
            var holdings = CurrentCampaign().Hardware.Products;
            Require(_game.GameMonth == 0 && holdings.Count == 0, "OS opening test requires a newly founded studio without hardware");
            var industryIcon = _game.FindChildren("DeskIcon_*", "", true, false).OfType<StudioFileTile>()
                .Single(tile => tile.IsVisibleInTree() && tile.Text == Loc.Tr("industry.title"));
            var iconCenter = industryIcon.GetGlobalRect().GetCenter();
            using (var openIndustry = new InputEventMouseButton { Position = iconCenter, ButtonIndex = MouseButton.Left, Pressed = true, DoubleClick = true })
                GetViewport().PushInput(openIndustry, true);
            using (var release = new InputEventMouseButton { Position = iconCenter, ButtonIndex = MouseButton.Left })
                GetViewport().PushInput(release, true);
            await Frames();
            var chronicle = Find<DragPanel>("IndustryChronicle");
            var osTab = Find<Button>("IndustrySection_os");
            Require(chronicle.IsVisibleInTree() && osTab.IsVisibleInTree() && !osTab.Disabled &&
                chronicle.FindChild("IndustrySection_hardware", true, false) == null, "OS must open before the hardware tab unlocks");
            osTab.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames();
            var osTarget = Find<OptionButton>("OsReferenceHardware");
            Require(osTarget.IsVisibleInTree() && osTarget.ItemCount > 0, "founding OS lab has no reference machine");
            var scheduling = chronicle.FindChildren("*", "Button", true, false).OfType<Button>().Single(button => button.IsVisibleInTree() &&
                button.Text.StartsWith(Loc.Tr("industry.os.node.Timer"), StringComparison.Ordinal));
            Require(!scheduling.Disabled, "founding OS research is unavailable");
            await Capture("1980-os-lab");
            var cash = _game.GetNode<ResourceManager>("ResourceManager");
            float startingCash = cash.Money;
            scheduling.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames();
            var research = CurrentCampaign().Hardware.Engineering;
            int researchDue = research.ResearchDue;
            Require(research.ResearchId == "Timer" && researchDue > _game.GameMonth && holdings.Count == 0 &&
                startingCash - cash.Money == HardwareEngineeringBalance.Get("osResearchCost"), "founding OS research did not post its cost and due month");
            GD.Print($"FOUNDING OS DESKTOP ENTRY PASS month=0 owned=0 research=Timer due={researchDue} paid={startingCash - cash.Money}");
            _game.CloseAll();
            var contracts = Find<Button>("IndustryContractAction");
            contracts.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames();
            Require(Find<DragPanel>("ContractsBoard").IsVisibleInTree(), "contracts button did not open real board");
            _game.CloseAll();
            Find<Button>("IndustryProductionAction").EmitSignal(BaseButton.SignalName.Pressed);
            await Frames();
            Require(_game.UiLayer.FindChildren("*", "Panel", true, false).OfType<DragPanel>().Any(w => w.IsVisibleInTree()), "project wizard did not open");
            _game.CloseAll();
            double Inventory() => (double)typeof(GameManager).GetMethod("KernelInventory", Methods).Invoke(_game,null);
            double baseValue = Inventory();
            var sku = new IndustryHardwareProduct { Inventory = 2, InventoryValue = 100, InventoryUnitBom = 50 };
            sku.InTransit.Add(new IndustryHardwareLot(1, 4, 200));
            sku.BinBook.Stock = 10;
            sku.BinBook.Basis = 300;
            sku.BinBook.Pending.Add(new HardwareEngineeringBinLot(1, 20, 400));
            holdings.Add(sku);
            try { Require(Inventory() == baseValue + 1000, "company books omitted or duplicated bin inventory / transit"); }
            finally { holdings.Remove(sku); }
            GD.Print("FLAGSHIP AND BIN INVENTORY PASS");
            var rooms = _game.GetNode<RoomManager>("RoomManager");
            int seats = rooms.TotalCapacity;
            float funds = cash.Money;
            Require(rooms.OrderIndustryWorkstation() && rooms.TotalCapacity == seats + 1 && funds - cash.Money == OfficeFurniture.Find(OfficeFurniture.WorkstationId).Price, "workstation price or delivered seat");
            string save = (string)typeof(GameManager).GetMethod("BuildSaveJson", Methods).Invoke(_game, null);
            var doc = JsonNode.Parse(save).AsObject();
            // Early campaigns stored engineering research before the separate OS product ledger existed.
            var campaign = doc["industryCampaign"].AsObject();
            campaign.Remove("Kernel");
            campaign.Remove("Archive");
            campaign.Remove("OperatingSystem");
            string slot = Path.Combine(_output, "desktop-legacy-save.json");
            File.WriteAllText(slot, doc.ToJsonString());
            _game.CheckCompetitorCompanyRegister();
            _game.CheckDesktopFormatContracts();
            _game.CheckDesktopMaskRespins();
            Require((bool)typeof(GameManager).GetMethod("LoadGame", Methods, new[] { typeof(string) }).Invoke(_game, new object[] {slot}), "old-save migration");
            await Frames(6);
            Require(rooms.TotalCapacity == seats + 1 && _game.GetNode("Building").GetChildCount() == 0, "load changed capacity or spawned a model");
            var restoredResearch = CurrentCampaign().Hardware.Engineering;
            Require(restoredResearch.ResearchId == "Timer" && restoredResearch.ResearchDue == researchDue, "restoring career lost opening OS research");
            Require(CurrentCampaign().OperatingSystem is { LastMonth: -1, PendingLicensed: 0, Drivers.Count: 0 }, "legacy OS migration created contracts or royalties");
            GD.Print("LEGACY OS MIGRATION PASS research=Timer owned=0 contracts=0 pendingLicenses=0");
            _game.GameMonth = 9 * 12;
            _game.RecordIndustryMilestone("release:test-star-chart", "industry.release", "星图");
            Call("ShowIndustryDesk", "hardware");
            await Capture("1989-hardware");
            var window = Find<DragPanel>("IndustryChronicle");
            var content = Find<ScrollContainer>("IndustryPageScroll");
            var nav = Find<HFlowContainer>("IndustrySections");
            float navTop = nav.GlobalPosition.Y;
            content.ScrollVertical = 350;
            await Frames();
            Require(nav.IsVisibleInTree() && Mathf.IsEqualApprox(nav.GlobalPosition.Y, navTop), "section navigation scrolled away");
            window.Size = new(470, 355);
            await Frames();
            var picker = Find<OptionButton>("IndustrySectionPicker");
            Require(picker.IsVisibleInTree() && !nav.IsVisibleInTree(), "narrow-window navigation");
            int archive = Enumerable.Range(0, picker.ItemCount).Single(i => picker.GetItemMetadata(i).AsString() == "archive");
            picker.Select(archive);
            picker.EmitSignal(OptionButton.SignalName.ItemSelected, archive);
            await Capture("archive-compact");
            var pageCount = Find<Label>("ArchivePageCount");
            Require(pageCount.GetLineCount() == 1 && pageCount.Size.Y < 65, "archive page indicator wraps vertically");
            void SelectPage(string section)
            {
                int index = Enumerable.Range(0, picker.ItemCount).Single(i => picker.GetItemMetadata(i).AsString() == section);
                picker.Select(index);
                picker.EmitSignal(OptionButton.SignalName.ItemSelected, index);
            }
            SelectPage("rivals");
            await Frames();
            var competition = Find<OptionButton>("CompetitorSection");
            Require(competition.ItemCount == 5 && competition.IsVisibleInTree(), "rival navigation missing");
            for (int i = 1; i < competition.ItemCount; i++) {
                competition.Select(i);
                competition.EmitSignal(OptionButton.SignalName.ItemSelected, i);
                await Frames(2);
                Require(!content.GetHScrollBar().IsVisibleInTree(), "rival subpage overflow at " + i);
                if (i == 1) {
                    var company = Find<OptionButton>("CompetitorDirectoryFirm");
                    Require(company.ItemCount > 1 && company.IsVisibleInTree(), "no company register on rivalry desk");
                    company.Select(1);
                    company.EmitSignal(OptionButton.SignalName.ItemSelected, 1);
                    await Capture("competition-directory-compact");
                }
            }
            window.Size = new(920, 590);
            competition.Select(1);
            competition.EmitSignal(OptionButton.SignalName.ItemSelected, 1);
            await Capture("competition-directory");
            GD.Print("COMPETITION DESK PASS five pages narrow and wide");
            SelectPage("governance");
            var incorporate = content.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == Loc.Tr("industry.gov.incorporate"));
            incorporate.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames();
            void ChooseTier(string control, int[] expected, int value)
            {
                var picker = Find<OptionButton>(control);
                Require(Enumerable.Range(0, picker.ItemCount).Select(picker.GetItemId).SequenceEqual(expected), control + " tier choices");
                int index = picker.GetItemIndex(value);
                Require(!picker.IsItemDisabled(index), control + " requested tier disabled");
                picker.Select(index);
                picker.EmitSignal(OptionButton.SignalName.ItemSelected, index);
            }
            ChooseTier("LeadershipRigorProduction", [0, 50, 100], 100);
            ChooseTier("LeadershipQuotaProduction", [0, 15, 30], 30);
            var apply = Find<Button>("LeadershipApplyProduction");
            Require(!apply.Disabled, "unable to approve independent management settings");
            apply.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames();
            var actual = _game.LeadershipAxes(IndustryDepartment.Production);
            Require(actual.Rigor == 100 && actual.Quota == .30 && _game.LeadershipAxes(IndustryDepartment.Plant) == actual, "approved policy diverged from controls");
            var policySave = (string)typeof(GameManager).GetMethod("BuildSaveJson", Methods).Invoke(_game, null);
            var policy = JsonNode.Parse(policySave)["industryCampaign"]["Leadership"]["Departments"][0];
            Require((int)policy["Rigor"] == 100 && policy["Quota"].GetValue<double>() == .30, "approved policy lost in serialized game");
            Find<OptionButton>("LeadershipRigorProduction").GrabFocus();
            await Capture("leadership-policy");
            string policySlot = Path.Combine(_output, "leadership.json");
            File.WriteAllText(policySlot, policySave);
            Require((bool)typeof(GameManager).GetMethod("LoadGame", Methods, new[] { typeof(string) }).Invoke(_game, new object[] {policySlot}), "governance save read failed");
            Require(_game.LeadershipAxes(IndustryDepartment.Production) == actual, "governance policy changed on load");
            GD.Print("MANAGEMENT POLICY PASS");
            _game.CloseAll();
            GlobalSettings.CrtScanlines = true;
            await Frames();
            Require(Find<CanvasLayer>("IndustryMonitor").Visible, "display filters");
            GlobalSettings.Save();
            GlobalSettings.CrtScanlines = false;
            GlobalSettings.Load();
            Require(GlobalSettings.CrtScanlines, "filter settings lost on reload");
            await Capture("crt-scanlines");
            GlobalSettings.CrtScanlines = false;
            await Frames();
            Require(!Find<CanvasLayer>("IndustryMonitor").Visible, "display filters did not clear");
            GlobalSettings.Save();
            string config = ProjectSettings.GlobalizePath("user://settings_dev.json");
            var previousSettings = JsonNode.Parse(File.ReadAllText(config));
            previousSettings["PhosphorDisplay"] = true;
            File.WriteAllText(config, previousSettings.ToJsonString());
            GlobalSettings.Load();
            await Frames();
            Require(!Find<CanvasLayer>("IndustryMonitor").Visible, "retired monochrome preference affected the display");
            GlobalSettings.Save();
            Require(JsonNode.Parse(File.ReadAllText(config))["PhosphorDisplay"] == null, "legacy green filter written back");
            await Capture("desktop-fixed-colors");
            GD.Print("FIXED DESKTOP PALETTE PASS");
            // A studio that already shipped a GUI OS can adopt its own product without a change of palette.
            var os = JsonNode.Parse(policySave);
            var osState = os["industryCampaign"]["OperatingSystem"];
            osState["GuiKit"] = true;
            osState["Release"] = System.Text.Json.JsonSerializer.SerializeToNode(new IndustryOsRelease(HardwareEngineeringKernel.Balanced,
                HardwareEngineeringPlugin.Preempt | HardwareEngineeringPlugin.Hal, true, IndustryOsDistribution.Oem, 1, 108, 1));
            File.WriteAllText(policySlot, os.ToJsonString());
            Require((bool)typeof(GameManager).GetMethod("LoadGame", Methods, new[] { typeof(string) }).Invoke(_game, new object[] { policySlot }), "signed GUI OS save read");
            await Frames();
            Call("ShowIndustryDesk", "os");
            var brand = Find<LineEdit>("StudioOsBrandName");
            brand.Text = "星图 OS";
            brand.EmitSignal(LineEdit.SignalName.TextChanged, brand.Text);
            Find<Button>("ActivateStudioOsBrand").EmitSignal(BaseButton.SignalName.Pressed);
            _game.CloseAll();
            var start = Find<Button>("DesktopStart");
            for(int i = 0; start.Icon == null && i < 240; i++) await Frames(1);
            Require(start.Icon != null && start.TooltipText == "星图 OS" && !Find<CanvasLayer>("IndustryMonitor").Visible, "branded desktop did not preserve colors and show the published identity");
            await Capture("studio-os-desktop");
            GD.Print("PUBLISHED DESKTOP IDENTITY PASS");
            string brandSlot = "user://studios/desktop-brand-qa.json";
            var brandJson = (string)typeof(GameManager).GetMethod("BuildSaveJson", Methods).Invoke(_game, null);
            var brandPath = ProjectSettings.GlobalizePath(brandSlot);
            Directory.CreateDirectory(Path.GetDirectoryName(brandPath));
            File.WriteAllText(brandPath, brandJson);
            _game.QueueFree();
            await Frames(3);
            var menu = GD.Load<PackedScene>("res://scenes/menu.tscn").Instantiate<MenuManager>();
            GetTree().Root.AddChild(menu);
            GetTree().CurrentScene = menu;
            await Frames(3);
            typeof(MenuManager).GetMethod("LoadSave", Methods).Invoke(menu, new object[] { brandSlot });
            Label identity = null;
            for (int i=0; i<600; i++)
            {
                await Frames(1);
                identity = GetTree().Root.GetNodeOrNull<CanvasLayer>("StudioCareerStartup")?.FindChild("BootSystemName", true, false) as Label;
                if (identity?.Text == "星图 OS") break;
            }
            Require(identity?.Text == "星图 OS", "loading a signed career did not display its chosen system identity");
            await Capture("studio-os-boot");
            GD.Print("BRANDED MENU BOOT PASS");
            GD.Print("OPERATING DESKTOP PASS");
            GetTree().Quit();
        }
        catch (Exception e) { GD.PrintErr("OPERATING DESKTOP FAILED " + e); GetTree().Quit(1); }
    }
}
#endif
