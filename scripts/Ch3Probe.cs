using System;
using System.Linq;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
public partial class Ch3Probe : Node
{
    async Task Frame()=>await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
    public override async void _Ready(){try{
        GlobalSettings.EnsureLoaded();GlobalSettings.Language=1;Loc.Init();GlobalSettings.IndustryCareerStarted=GlobalSettings.NewGame=true;GlobalSettings.LoadGame=false;GlobalSettings.CustomSavePath="";StudioSaveLibrary.ActivePath=null;GlobalSettings.TutorialCompleted=true;GlobalSettings.AutoSaveEnabled=GlobalSettings.WindowGuidesEnabled=GlobalSettings.ReportPopupsEnabled=false;GlobalSettings.SoundEnabled=GlobalSettings.MusicEnabled=false;
        var game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();game.EnableIndustryHeadless();game.SetIndustryReplaySeed(42);game.Founder.HasCreated=true;game.Paused=true;await Frame();GetTree().Root.AddChild(game);GetTree().CurrentScene=game;
        for(int i=0;i<180 && game.Engines.Count==0;i++)await Frame();game.Paused=true;game.GetNode<TutorialManager>("TutorialManager").SkipAll();game.ResMgr.SetCashDuringPlay(100_000_000,"cash_adjustment");game.ProbeChapter();await game.ProbeDrag(Frame);GD.Print("CH3_ALL_PASS");GetTree().Quit();
    }catch(Exception e){GD.PrintErr("CH3_FAIL "+e);GetTree().Quit(1);}}
}
internal partial class CampusView {internal Vector2 Pixel(Vector2 p)=>_camera.UnprojectPosition(new(p.X,0,p.Y));}
public partial class GameManager {
    private static void AssertCh(bool yes,string why){if(!yes)throw new Exception(why);}
    internal void ProbeChapter(){
        var home=Estate.Open(CR,"NA","Studio",GameMonth,1,true,PayCampus);home.Tier=CampusTier.ARCHITECT_FREEFORM;_campusFloor=home.Id;_campusPage=CampusShelf.Layout;_campusSnap=false;
        var bp=OfficialBlueprint("SINGLE_ROOM",CampusUse.Office);AssertCh(BlueprintSchema(bp,out var layouts),"official schema");var box=DropArea(bp,home,new(12,11),out var inside);var stamp=new RoomStamp((int)box.Position.X,(int)box.Position.Y);
        var start=_res.Money;AssertCh(inside && stamp==new RoomStamp(9,8) && PlaceBlueprintAt(bp,layouts,home,stamp,false,out var quoted) && quoted>0 && home.Rooms.Count==0 && _res.Money==start,"point and mutation-free quote");
        AssertCh(PlaceBlueprintAt(bp,layouts,home,stamp,true,out var price) && Math.Abs(start-_res.Money-price)<8 && home.Rooms.Count==1,"commit once");start=_res.Money;AssertCh(!PlaceBlueprintAt(bp,layouts,home,stamp,true,out _) && _res.Money==start,"occupied exact drop");
        box=DropArea(bp,home,new(17.6f,10),out _);AssertCh(box.Position.X==15,"neighbor edge magnet");
        var side=bp.Rooms[0] with {Outline=[new(0,6),new(6,6),new(3,0)]};var reflected=StampRoom(side,new(0,8),out _,out var mirror);AssertCh(mirror&&reflected.Fits(CR)&&reflected.Outline[0].Z==8,"polygon corridor mirror");
        _campusTool="place";_campusPiece="monitor";_campusAngle=17.25f;BuildOnCampus(new(2,2),new(2,2));AssertCh(CurrentInterior.Props.Single().Angle==17.25f,"single prop angle");BuildOnCampus(new(2,2),new(2,2));AssertCh(CurrentInterior.Props.Count==1,"collision");
        var slot=CampusFurniture(home)[0];_campusTool="replace";_campusPiece="sculpture";_campusAngle=31.37f;BuildOnCampus(new(slot.X,slot.Z),new(slot.X,slot.Z));AssertCh(CampusFurniture(home)[0].VisualId=="sculpture","replace auto-furniture");
        _blueprintScope=0;_blueprintRoom=0;var custom=MakeBlueprint(home);var dest=Estate.Open(CR,"NA","Studio",GameMonth,1,true,PayCampus);AssertCh(PlaceBlueprint(custom,dest,true,out _)&&CampusFurniture(dest)[0].VisualId=="sculpture","user blueprint replacement");
        _campusGallery=true;_campusTool="keyboard_wall";BuildOnCampus(new(4,4),new(4,4));_campusTool="hologram";BuildOnCampus(new(8,4),new(8,4));_campusTool="sculpture";BuildOnCampus(new(12,4),new(12,4));_campusTool="move";BuildOnCampus(new(8,4),new(8,13));AssertCh(CurrentInterior.GalleryProps.Count==3&&CurrentInterior.GalleryProps[1].Z==4,"gallery fixtures and reserved exhibits");_campusGallery=false;
        string json=JsonSerializer.Serialize(Industry);using var packed=JsonDocument.Parse(CampusPersistence.WriteCampaign(Industry));var loaded=CampusPersistence.ReadCampaign(packed.RootElement);var style=loaded.CampusInteriors[home.Id];var restored=GenerateCampusFurniture(loaded.Campus.Floors.Find(f=>f.Id==home.Id),style,[])[0];AssertCh(restored.VisualId=="sculpture"&&Math.Abs(restored.Angle-31.37f)<.001f,"read replacement");style.Props.Add(style.Props[0]);bool rejected=false;try{JsonSerializer.Deserialize<IndustryCampaignData>(JsonSerializer.Serialize(loaded));}catch(JsonException){rejected=true;}AssertCh(rejected,"read path rejects overlapping props");
        var floorBp=OfficialBlueprint("SINGLE_FLOOR",CampusUse.Office);AssertCh(!PlaceBlueprint(floorBp,home,true,out _),"occupied floor");var fresh=Estate.Open(CR,"NA","Studio",GameMonth,1,true,PayCampus);AssertCh(PlaceBlueprint(floorBp,fresh,true,out _),"floor stamp");
        var building=OfficialBlueprint("WHOLE_BUILDING",CampusUse.Office);int n=Estate.Floors.Count,bridges=Estate.Bridges.Count;start=_res.Money;AssertCh(PlaceBlueprint(building,home,false,out var shell)&&Estate.Floors.Count==n&&Estate.Bridges.Count==bridges&&_res.Money==start,"detached building");AssertCh(PlaceBlueprint(building,home,true,out var paid)&&shell==paid&&Estate.Floors.Count==n+2&&Estate.Bridges.Count>bridges&&Math.Abs(start-_res.Money-paid)<8,"atomic building bridge and charge");
        var invalid=building with {Floors=[building.Floors[0],new([new(CampusUse.Lab,0,0,99,5,1)],new())]};start=_res.Money;n=Estate.Floors.Count;AssertCh(!PlaceBlueprint(invalid,home,true,out _)&&start==_res.Money&&n==Estate.Floors.Count,"bad last floor rollback");
        var loan=Estate.Open(CR,"NA","Studio",GameMonth,1,false,PayCampus);AssertCh(!PlaceBlueprint(OfficialBlueprint("SINGLE_ROOM",CampusUse.Lab),loan,true,out _),"rented lab");
        var doors=CampusRoomEdges.For(bp.Rooms[0],[bp.Rooms[0],bp.Rooms[0] with {X=6}],6,8).Where(e=>e.Opening).ToArray();AssertCh(doors.Length==2 && doors.Any(e=>e.A.X==6&&e.B.X==6),"shared wall doorway");
        var cash=_res.Money;_res.SetCashDuringPlay(0,"cash_adjustment");int prior=home.Rooms.Count;AssertCh(!PlaceBlueprint(bp,home,true,out _)&&home.Rooms.Count==prior&&_res.Money==0,"unaffordable commit");_res.SetCashDuringPlay(cash,"cash_adjustment");
        _campusTool="wall";_campusPage=CampusShelf.Layout;_campusFloor=home.Id;_campusSnap=false;BuildOnCampus(new(17,1),new(21,2.25f));AssertCh(CurrentInterior.Walls.Count==1,"free diagonal wall tool");BuildOnCampus(new(18,0),new(18,4));AssertCh(CurrentInterior.Walls.Count==1,"crossing wall");BuildOnCampus(new(1,5),new(1,9));AssertCh(CurrentInterior.Walls.Count==1,"corridor wall");_campusTool="curve";BuildOnCampus(new(16,11),new(23,11));AssertCh(CurrentInterior.Walls.Count==7,"six connected arc segments");
        using var wallsPacked=JsonDocument.Parse(CampusPersistence.WriteCampaign(Industry));var wallsLoaded=CampusPersistence.ReadCampaign(wallsPacked.RootElement);AssertCh(wallsLoaded.CampusInteriors[home.Id].Walls.Count==7,"actual save/load freeform walls");
        GD.Print("CH3_DOMAIN_PASS placement, quote, atomic debit, edge snap, mirrored polygon, free props, replacement, gallery, load, leases, bridges, door geometry");
    }
    internal async Task ProbeDrag(Func<Task> frame){
        var canvas=new CanvasLayer {Layer=90};GetTree().Root.AddChild(canvas);var surface=new Control();canvas.AddChild(surface);surface.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _campusView=new CampusView();surface.AddChild(_campusView);_campusView.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);_campusView.SetInspection(true);
        var floor=Estate.Open(CR,"NA","Studio",GameMonth,1,true,PayCampus);_campusFloor=floor.Id;floor.Tier=CampusTier.BLUEPRINT_SNAP;_campusPage=CampusShelf.Blueprints;_campusView.Present(CampusSnapshot());
        // Use the real shelf factory and native viewport input for both library sources.
        var row=new HBoxContainer();surface.AddChild(row);row.Position=new(10,10);
        void Stub(Container c,string label,Action act,bool on){var b=new Button {Text=label,Disabled=!on};b.Pressed+=act;c.AddChild(b);}
        async Task Drag(bool custom,int scope=0,bool valid=true){
            if(scope>0 && valid){floor=Estate.Open(CR,"NA","Studio",GameMonth,1,true,PayCampus);_campusFloor=floor.Id;floor.Tier=CampusTier.BLUEPRINT_SNAP;_campusView.Present(CampusSnapshot());}
            var beforeRooms=floor.Rooms.Count;var beforeFloors=Estate.Floors.Count;var beforeCash=_res.Money;
            var world=scope==2 && valid?SiteCenter(SiteBuildings(floor).Length):scope>0?new Vector2(12,7):custom?new(15,3):new(9,3);
            foreach(var n in row.GetChildren()){row.RemoveChild(n);n.QueueFree();}
            _blueprintScope=scope;_blueprintPath=null;
            if(custom){_blueprintRoom=0;var saved=MakeBlueprint(floor);var dir=ProjectSettings.GlobalizePath(CampusLibrary);Directory.CreateDirectory(dir);_blueprintPath=Path.Combine(dir,"input-probe.campus_bp");System.IO.File.WriteAllText(_blueprintPath,JsonSerializer.Serialize(saved));}
            AddCampusBlueprints(row,floor,Stub);await frame();await frame();var source=row.GetChildren().OfType<Button>().Last();var from=source.GetGlobalRect().GetCenter();var vp=GetViewport();
            void Motion(Vector2 p,Vector2 relative,bool held){if(DisplayServer.GetName()!="headless")vp.WarpMouse(p);vp.PushInput(new InputEventMouseMotion {Position=p,GlobalPosition=p,Relative=relative,ButtonMask=held?MouseButtonMask.Left:0},true); }
            void Press(Vector2 p,bool down)=>vp.PushInput(new InputEventMouseButton{Position=p,GlobalPosition=p,ButtonIndex=MouseButton.Left,Pressed=down,ButtonMask=down?MouseButtonMask.Left:0},true);
            Motion(from,Vector2.Zero,false);Press(from,true);Motion(from+new Vector2(0,18),new(0,18),true);await frame();AssertCh(vp.GuiIsDragging(),"native drag did not begin "+from+" "+source.Text);var to=_campusView.Pixel(world); Motion(to,to-from,true);await frame();Motion(to+Vector2.One,Vector2.One,true);await frame();GD.Print("CH3_HOVER ",vp.GuiGetHoveredControl()?.Name," mode=",vp.GuiIsDragging()," data=",vp.GuiGetDragData()," vpmouse=",vp.GetMousePosition()," outline=",surface.GetNode<Control>("CampusBlueprintDrop").GetGlobalRect()," source=",source.GetGlobalRect()," root=",surface.GetGlobalRect());Press(to+Vector2.One,false);await frame();GD.Print("CH3_GUI_STATE ",vp.GuiGetDragData()," active=",vp.GuiIsDragging()," success=",vp.GuiIsDragSuccessful()," hovered=",vp.GuiGetHoveredControl()?.Name);
            bool success=vp.GuiIsDragSuccessful();AssertCh(success==valid,"native drop " + scope +" "+valid+" "+from+" -> "+to);
            if(!valid){AssertCh(_res.Money==beforeCash&&Estate.Floors.Count==beforeFloors&&floor.Rooms.Count==beforeRooms,"invalid release changed state");return;}
            AssertCh(scope==2?Estate.Floors.Count==beforeFloors+2:floor.Rooms.Count==beforeRooms+(scope==1?3:1),"placed scope "+scope);
        }
        await Drag(false);await Drag(false,0,false);await Drag(true);await Drag(false,1);await Drag(false,2);GD.Print("CH3_GUI_PASS official and saved rooms, occupied drop rejected, whole floor, whole building");
    }
}
