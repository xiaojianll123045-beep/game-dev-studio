#if DEBUG
using Godot;
using System;
using System.Reflection;
using System.Text.Json;
public partial class WorldPlacementSmoke : Node
{
    public override async void _Ready()
    {
        try {
            GlobalSettings.TutorialCompleted = GlobalSettings.NewGame = true;
            GlobalSettings.WindowGuidesEnabled = GlobalSettings.LoadGame = GlobalSettings.AutoSaveEnabled = false;
            var gm = GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
            gm.Founder.HasCreated = true;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GetTree().Root.AddChild(gm);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await gm.WorldTest();
            GetTree().Quit();
        }catch(Exception ex){ GD.Print("WORLD_FAIL "+ex); GetTree().Quit(1); }
    }
}
public partial class GameManager
{
    internal async System.Threading.Tasks.Task WorldTest()
    {
        async System.Threading.Tasks.Task Wait()=>await ToSignal(GetTree().CreateTimer(.45),SceneTreeTimer.SignalName.Timeout);
        await Wait(); Paused=true; _res.Money=500000;
        var view=_campusView; var cam=(view as CampusBuildViewport)?.DraftCamera;
        GD.Print($"WORLD before {view} {cam} {HasIndustryCampaign}");
        OpenOfficePlan(); await Wait();
        if(!OfficeBuilding || cam==null || _campusView!=view || !view.IsVisibleInTree()) throw new Exception("world");
        var chair=(Button)_officeEditor.FindChild("Item_staff_workstation",true,false);
        chair.EmitSignal(BaseButton.SignalName.Pressed);
        var pos=view.GetGlobalTransformWithCanvas()*cam.UnprojectPosition(new Vector3(3,0,1.41f));
        void Click(){foreach(bool down in new[]{true,false})GetViewport().PushInput(new InputEventMouseButton{Position=pos,GlobalPosition=pos,ButtonIndex=MouseButton.Left,Pressed=down},true);}
        var count=_roomMgr.FurnitureCount; var money=_res.Money;
        GetViewport().PushInput(new InputEventMouseMotion{Position=pos,GlobalPosition=pos},true);await Wait();
        GD.Print($"WORLD point={pos} hover={GetViewport().GuiGetHoveredControl()} count={count}");
        GetViewport().GetTexture().GetImage().SavePng("res://.godot/inspire-1436/world.png");
        Click(); await Wait();
        if(_roomMgr.FurnitureCount!=count+1 || _res.Money>=money || view.PresentedSite.Furniture.Length<count+1)throw new Exception("placement");
        var paid=_res.Money; Click();await Wait();
        if(_res.Money!=paid || !_roomMgr.UndoOfficeEdit() || _roomMgr.FurnitureCount!=count)throw new Exception("overlap/undo");
        CloseOfficeBuilder(); await Wait();
        if(_campusView!=view || ((CampusBuildViewport)view).DraftCamera!=cam)throw new Exception("camera");
        GD.Print("WORLD_PASS same camera, purchased, overlap, undo");
    }
}
#endif