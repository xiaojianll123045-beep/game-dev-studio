#if DEBUG
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

public partial class Office2dSmoke : Node
{
    private SceneTree _tree;
    private GameManager _game => (GameManager)_tree.CurrentScene;
    private RoomManager Rooms => _game.GetNode<RoomManager>("RoomManager");
    private readonly List<string> _unexpected = new();
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static void Require(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
    private static void Call(object target, string method, params object[] args) => target.GetType().GetMethod(method, Private).Invoke(target, args);
    private T Find<T>(string name) where T : Node => _game.FindChildren(name, "", true, false).OfType<T>().First(n => n.IsInsideTree() && !n.IsQueuedForDeletion());
    private static void Press(Button button) { Require(!button.Disabled && button.IsVisibleInTree(), "Unavailable: " + button.Name); button.EmitSignal(BaseButton.SignalName.Pressed); }
    private async Task Frames(int count = 4) { while (count-- > 0) await ToSignal(_tree, SceneTree.SignalName.ProcessFrame); }
    private async Task WaitFor(Func<bool> ready, string phase)
    {
        for (int i = 0; i < 600 && !ready(); i++) await Frames(1);
        Require(ready(), phase);
    }
    private void Observe(Node n)
    {
        if (n is Node3D or SubViewport or SubViewportContainer or WorldEnvironment) _unexpected.Add(n.GetPath() + " " + n.GetClass());
    }
    private void Pass(string phase)
    {
        Require(_unexpected.Count == 0, string.Join(", ", _unexpected));
        Require(_tree.Root.GetCamera3D() == null, "active camera");
        GD.Print("OFFICE2D PASS " + phase);
    }
    private async Task Menu()
    {
        Require(_tree.ChangeSceneToFile("res://scenes/menu.tscn") == Error.Ok, "menu scene");
        await WaitFor(() => _tree.CurrentScene is MenuManager, "menu load");
        await Frames();
    }
    private async Task Career(string action, params object[] args)
    {
        Call(_tree.CurrentScene, action, args);
        await WaitFor(() => _tree.CurrentScene is GameManager && !StudioCareerBoot.Active(_tree), action);
        await Frames();
        _game.Paused = true;
    }
    private void CheckOld(float cash, int seats)
    {
        Require(!_game.HasIndustryCampaign && Rooms.CurrentTier == HouseTier.SmallOffice, "2025 office tier");
        Require(_game.ResMgr.Money == cash && Rooms.TotalCapacity == seats, $"old funds/seats {_game.ResMgr.Money}/{Rooms.TotalCapacity}");
        Require(Rooms.PurchasedBonusRooms.SetEquals(new[] { BonusRoom.ArtStudio }), "legacy bonus rooms");
        Require(Rooms.FurnitureAt(new(1, 0)) is { Id: "launch_night_B11", Facing: 3 } && Rooms.FurniturePoints(OfficeEffect.Satisfaction) == 1, "stored furniture");
        Require(Rooms.TotalMonthlyRent == Rooms.RentWithTalent(13000), "old rent");
        var assigned = JsonNode.Parse(Rooms.SerializeFurniture()).AsArray().Where(p => p["EmployeeId"] != null).Select(p => (int)p["EmployeeId"]).Order();
        Require(assigned.SequenceEqual(_game.GetNode<EmployeeManager>("EmployeeManager").Employees.Select(e => e.Id).Order()), "all staff assigned");
    }
    private static string WriteSlot(JsonObject data, string name)
    {
        string path = StudioSaveLibrary.Folder + name + ".json";
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(StudioSaveLibrary.Folder));
        SaveFileIO.WriteAtomic(path, data.ToJsonString());
        return path;
    }
    public override void _Ready() => Callable.From(Run).CallDeferred();
    private async void Run()
    {
        try
        {
            _tree = GetTree();
            // Keep the observer alive while exercising the normal menu scene transitions.
            _tree.CurrentScene = null;
            Require(Path.GetFullPath(OS.GetUserDataDir()).StartsWith(Path.GetFullPath(ProjectSettings.GlobalizePath("res://.godot/office2d-check")), StringComparison.OrdinalIgnoreCase), "isolated profile required");
            _tree.NodeAdded += Observe;
            GlobalSettings.EnsureLoaded();
            GlobalSettings.CampusQuality = 0;
            GlobalSettings.MusicEnabled = GlobalSettings.SoundEnabled = false;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.AutoSaveEnabled = false;
            await Menu();
            Pass("main menu");
            await Career("OnNewGame");
            Press(_game.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text == "▶ " + Loc.Tr("founder.start")));
            await Frames(10);
            if (_game.FindChild("DeclineTutorial", true, false) is Button decline && decline.IsVisibleInTree()) Press(decline);
            _game.GetNode<TutorialManager>("TutorialManager").LoadProgress(-1, true);
            _game.CloseAll();
            await Frames();
            Require(_game.HasIndustryCampaign && Rooms.TotalCapacity == 2, "new career");
            Call(_game, "OpenOfficeBuilder");
            Press(Find<Button>("OpenOfficePlan"));
            Press(Find<Button>("Item_staff_workstation"));
            float funds = _game.ResMgr.Money;
            Press(Find<Button>("Tile_0_0"));
            Require(Rooms.TotalCapacity == 3 && _game.ResMgr.Money == funds - OfficeFurniture.Find(OfficeFurniture.WorkstationId).Price, "2D purchase");
            Press(Find<Button>("ExitOfficeBuilder"));
            _game.CloseAll();
            Pass("1980 new game / founder / capacity window / tile purchase");

            var data = JsonNode.Parse((string)typeof(GameManager).GetMethod("BuildSaveJson", Private).Invoke(_game, null)).AsObject();
            string industry = WriteSlot(data, "industry");
            data.Remove("industryCampaign");
            data.Remove("replaySimulation");
            data.Remove("business"); // Predates the dated business ledger and workstation layout.
            data["meta"].AsObject().Remove("CampaignStartYear");
            data["meta"].AsObject().Remove("CampaignKind");
            const float cash = 421234;
            data["meta"]["Money"] = cash;
            data["outsourceOffers"] = new JsonArray();
            if (data["employees"].AsArray().Count == 1)
            {
                var second = data["employees"][0].DeepClone();
                second["id"] = 2; second["name"] = "Rin";
                data["employees"].AsArray().Add(second);
            }
            var office = data["room"].AsObject();
            office.Remove("WorkstationLayout");
            office["Tier"] = (int)HouseTier.SmallOffice;
            office["BonusRooms"] = new JsonArray((int)BonusRoom.ArtStudio);
            office["Furniture"] = JsonNode.Parse("""[{"Id":"team_mailbox","X":0,"Y":0,"Facing":1},{"Id":"launch_night_B11","X":1,"Y":0,"Facing":3}]""");
            var desktop = data["studioDesktop"];
            desktop["OfficeOpen"] = true;
            desktop["OfficeVisible"] = true;
            desktop["CompactOffice"] = true;
            string old = WriteSlot(data, "legacy");
            await Menu();
            await Career("LoadSave", old);
            CheckOld(cash, 7);
            Require(Find<DragPanel>("OfficeWindow").IsVisibleInTree(), "compact office restored");
            Require(OfficeFurniture.Find("launch_night_B11") == null, "inactive pack");
            Pass("menu load / pre-workstation save / inactive DLC / compact office");
            Press(Find<Button>("OfficeLayoutAction"));
            Press(Find<Button>("Tile_0_0"));
            Press(Find<Button>("Tile_2_0"));
            Require(Rooms.FurnitureAt(new(2,0)) is { Id: "team_mailbox", Facing: 1 }, "move");
            var editor = Find<OfficeBuildEditor>("OfficeBuildLayer");
            editor.HandleShortcuts(new InputEventKey { Pressed = true, Keycode = Key.R });
            Require(Rooms.FurnitureAt(new(2,0)).Facing == 2, "rotate");
            Press(editor.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.IsVisibleInTree() && b.Name == "SellOfficeItem"));
            Require(_game.ResMgr.Money == cash + 1000 && Rooms.FurniturePoints(OfficeEffect.Satisfaction) == 0, "resale");
            Press(Find<Button>("ExitOfficeBuilder"));
            await Frames();
            Press(Find<Button>("OfficeLayoutAction"));
            var seat = JsonNode.Parse(Rooms.SerializeFurniture()).AsArray().First(p => p["EmployeeId"] != null);
            var occupied = Find<Button>($"Tile_{seat["X"]}_{seat["Y"]}");
            occupied.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Right });
            Press(Find<Button>("ManageOccupant"));
            var staffMenu = Find<PopupMenu>("_ctxMenu");
            Require(staffMenu.Visible && staffMenu.ItemCount > 3, "occupied tile opens staff operations");
            staffMenu.Hide();
            float movingFunds = _game.ResMgr.Money;
            Require(Rooms.MoveToBiggerHouse() && Rooms.TotalCapacity == 7 && Rooms.CurrentTier == HouseTier.MediumOffice &&
                _game.ResMgr.Money == movingFunds - HouseData.Data[HouseTier.MediumOffice].MoveCost, "upgrade price and capacity");
            Pass("legacy layout / move / rotate / sale / staff actions / office expansion");
            Require(_game.ApplySaveSlot(old, false), "in-game load");
            await Frames();
            CheckOld(cash, 7);
            string migrated = StudioSaveLibrary.Folder + "migrated.json";
            Require(_game.ApplySaveSlot(migrated, true), "resave");
            string savedLayout = Rooms.SerializeFurniture();
            await Menu();
            DlcManager.EnableDlc(SupporterCosmetics.Wardrobe);
            Require(SupporterCosmetics.Furniture.Count == 0 && SupporterCosmetics.OutfitAt(15).Id == "P16" && SupporterCosmetics.OutfitAt(16).Id == "P01", "wardrobe only");
            DlcManager.DisableDlc(SupporterCosmetics.Wardrobe);
            DlcManager.EnableDlc(SupporterCosmetics.LaunchNight);
            Require(SupporterCosmetics.Furniture.Count == 64 && SupporterCosmetics.OutfitAt(28).Id == "P01", "launch night only");
            DlcManager.EnableDlc(SupporterCosmetics.Wardrobe);
            DlcManager.EnableDlc("company_governance");
            DlcManager.EnableDlc("console_foundry");
            DlcManager.EnableDlc("franchise_legacy");
            StudioSaveLibrary.RecordOpen(migrated);
            await Career("OnContinue");
            CheckOld(cash, 7);
            LoadStagedCosmetics();
            Require(_game.IsCorporateSession && _game.FoundryAvailable && _game.FranchiseAvailable, "legacy management DLC registered");
            Require(Rooms.SerializeFurniture() == savedLayout && SupporterCosmetics.Furniture.Count == 64 && SupporterCosmetics.OutfitAt(27).Id == "P28", "DLC layout round trip");
            Press(Find<Button>("OfficeLayoutAction"));
            CheckAllDecor();
            var tile = Find<Button>("Tile_1_0");
            tile.EmitSignal(Control.SignalName.GuiInput, new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Right, Position = new(2, 2) });
            var action = Find<PanelContainer>("OfficeFurnitureMenu").FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.IsVisibleInTree() && b.Text == GameManager.ExhibitHint("launch_night_B11", Loc.CurrentLang != 0));
            Press(action);
            Require(Find<TextureRect>("PortraitPreview").Texture.GetSize() == new Vector2(960,540), "2D portrait");
            var save = _game.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.IsVisibleInTree() && (b.Text == "保存合影" || b.Text == Loc.Inline("Save photo")));
            Press(save);
            var png = Directory.GetFiles(ProjectSettings.GlobalizePath("user://supporter_photos"), "*.png").Single();
            using var image = Image.LoadFromFile(png);
            Require(image.GetSize() == new Vector2I(960, 540) && image.GetData().Distinct().Count() > 32, "saved roster portrait pixels");
            Pass("continue / enabled supporter packs / saved seats and currency / 2D portrait PNG");
            _game.CloseAll();
            await Frames();
            await CheckPortraitMod();
            Require(_game.ApplySaveSlot(industry, false), "return to industry slot");
            await Frames(8);
            Require(_game.HasIndustryCampaign && Rooms.TotalCapacity == 3 && _game.ResMgr.Money == funds - 2500, "industry round trip");
            Pass("in-session reload from DLC legacy to industry");
            GD.Print("OFFICE2D ALL PASS");
            _tree.Quit();
        }
        catch (Exception ex) { GD.PushError(ex.ToString()); _tree.Quit(1); }
    }
}
#endif
