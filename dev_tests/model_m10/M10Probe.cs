using Godot;
using System;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Collections.Generic;
public partial class M10Probe : Control
{
    private static readonly (string Id,Action<OfficeFurnitureModels> Draw)[] Recipes = {
        ("staff_workstation", m => m.Workstation()),
        ("team_mailbox", m => m.Mailbox()),
        ("snack_cart", m => m.SnackCart()),
        ("jukebox", m => m.Jukebox()),
        ("claw_machine", m => m.ClawMachine()),
        ("water_cooler", m => m.WaterCooler()),
        ("tea_stand", m => m.TeaStand()),
        ("lounge_chair", m => m.Armchair()),
        ("espresso_bar", m => m.EspressoBar()),
        ("parts_drawers", m => m.PartsDrawers()),
        ("debug_terminal", m => m.DebugTerminal()),
        ("build_rack", m => m.BuildRack()),
        ("test_bench", m => m.TestBench()),
        ("pigment_cart", m => m.PigmentCart()),
        ("studio_easel", m => m.Easel()),
        ("light_table", m => m.LightTable()),
        ("pen_display", m => m.PenDisplay()),
        ("mic_stand", m => m.Microphone()),
        ("monitor_speaker", m => m.MonitorSpeaker()),
        ("synth_keys", m => m.Synthesizer()),
        ("tape_deck", m => m.TapeDeck()),
        ("token_table", m => m.TokenTable()),
        ("pin_board", m => m.PinBoard()),
        ("map_table", m => m.MapTable()),
        ("prototype_press", m => m.ProofingPress()),
        ("archive_shelf", m => m.ArchiveShelf()),
        ("microscope", m => m.Microscope()),
        ("sample_carousel", m => m.SampleCarousel()),
        ("compute_cluster", m => m.ComputeCluster()),
        ("reading_stand", m => m.Lectern()),
        ("orrery", m => m.Orrery()),
        ("arcade_cabinet", m => m.Arcade()),
        ("film_projector", m => m.FilmProjector()),
        ("cactus", m => m.Cactus()),
        ("bamboo", m => m.Bamboo()),
        ("bonsai", m => m.Bonsai()),
        ("aloe", m => m.Aloe()),
        ("sunflower", m => m.Sunflower()),
        ("mushroom_log", m => m.MushroomLog()),
        ("topiary", m => m.Topiary()),
        ("reed_bowl", m => m.ReedBowl()),
        ("cone_lamp", m => m.ConeLamp()),
        ("paper_lantern", m => m.PaperLantern()),
        ("tripod_lamp", m => m.TripodLamp()),
        ("beacon_lamp", m => m.Beacon()),
        ("striped_mat", m => m.StripedMat()),
        ("checker_mat", m => m.CheckerMat()),
        ("round_rug", m => m.RoundRug()),
        ("fringe_runner", m => m.FringeRunner()),
        ("studio_cup", m => m.Trophy()),
        ("pixel_heart", m => m.PixelHeart()),
        ("model_rocket", m => m.Rocket()),
        ("desk_globe", m => m.Globe()),
        ("paper_boat", m => m.PaperBoat()),
        ("cat_figure", m => m.CatFigure()),
        ("mountain_diorama", m => m.MountainDiorama()),
        ("film_slate", m => m.FilmSlate()),
        ("milk_crate", m => m.Crate()),
        ("suitcase_stack", m => m.Suitcases()),
        ("umbrella_rack", m => m.UmbrellaStand()),
        ("coat_tree", m => m.CoatTree()),
        ("record_bin", m => m.RecordBin()),
        ("parcel_stack", m => m.Parcels()),
        ("step_stool", m => m.StepStool()),
        ("folding_screen", m => m.FoldingScreen()),
    };
    private async Task Frame() => await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
    public override async void _Ready(){
        GetTree().CreateTimer(240).Timeout += () => GetTree().Quit(2);
        try {
            var prefix=OS.GetEnvironment("M10_STAGE");
            var folder=Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"),"../../reports/M10/截图"));
            var view=new CampusView(); AddChild(view); view.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            var ids=Recipes.Select(r=>r.Id).Concat(OfficeComputerCatalog.Data.Models.Select(m=>"pc-"+m.Id)).Concat(CampusFacilityCatalog.All.Select(f=>f.ArtId)).ToArray();
            view.M10Arrange(ids); await Frame(); await Frame();
            // Page across the display with the production lens, pitch, yaw and LOD.
            var points=new List<string>();
            for(int page=0;page<4;page++) {
                view.M10Default(page); await Frame(); await Frame();
                for(int index=0;index<ids.Length;index++) { var pt=view.M10Project(index); points.Add($"{index}\t{page}\t{pt.X}\t{pt.Y}"); }
                using var actual=view.M10Photo();
                actual.SavePng(Path.Combine(folder,prefix+"-默认"+(page+1)+".png"));
            }
            for(int page=0;page<4;page++) {
                view.M10Default(page,true); await Frame(); await Frame();
                using var floor=view.M10Photo();
                floor.SavePng(Path.Combine(folder,prefix+"-施工"+(page+1)+".png"));
            }
            File.WriteAllLines(Path.Combine(folder,prefix+"-定位.tsv"),points);
            for(int i=-1;i<ids.Length;i++){
                view.M10Aim(i); await Frame(); await Frame();
                using var image=view.M10Photo(); string id=i<0?"总览":ids[i].Replace('/','-');
                if(image.SavePng(Path.Combine(folder,prefix+"-"+id+".png"))!=Error.Ok)throw new IOException(id);
            }
            view.M10Aim(-1); for(int i=0;i<30;i++)await Frame(); var start=Time.GetTicksUsec();
            for(int i=0;i<180;i++)await Frame();
            GD.Print($"M10 FPS={180000000.0/(Time.GetTicksUsec()-start):F2} INSTANCES={view.M10Count()}");
            view.Hide(); var grid=new GridContainer{Columns=13};AddChild(grid);
            foreach(var r in Recipes)grid.AddChild(new TextureRect{Texture=OfficeFurnitureThumbnail.Render(r.Draw),CustomMinimumSize=new(86,100),StretchMode=TextureRect.StretchModeEnum.KeepAspectCentered});
            await Frame();await Frame(); using var icons=GetViewport().GetTexture().GetImage(); icons.SavePng(Path.Combine(folder,prefix+"-图标.png"));
            if(prefix=="后2") {
                grid.Hide();
                GlobalSettings.EnsureLoaded(); GlobalSettings.IndustryCareerStarted=GlobalSettings.NewGame=true;
                GlobalSettings.LoadGame=false; GlobalSettings.CustomSavePath=""; StudioSaveLibrary.ActivePath=null;
                GlobalSettings.AutoSaveEnabled=false; GlobalSettings.TutorialCompleted=true;
                var game=GD.Load<PackedScene>("res://scenes/main.tscn").Instantiate<GameManager>();
                game.EnableIndustryHeadless();game.SetIndustryReplaySeed(42);game.Founder.HasCreated=true;game.Paused=true;
                AddChild(game);
                for(int i=0;i<200 && game.Engines.Count==0;i++)await Frame();
                var campus=new CampusBuildViewport();AddChild(campus);campus.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
                game.M10CareerScene(campus,false);await Frame();await Frame();
                using var play=campus.M10Photo();play.SavePng(Path.Combine(folder,prefix+"-实景开局.png"));
                game.M10CareerScene(campus,true);await Frame();await Frame();
                using var floorPhoto=campus.M10Photo();floorPhoto.SavePng(Path.Combine(folder,prefix+"-实景施工.png"));
            }
            GetTree().Quit();
        } catch(Exception ex){GD.PushError(ex.ToString());GetTree().Quit(1);}
    }
}
internal partial class CampusView {
    private Vector3 M10Pos(int i)=>new((i%10-4.5f)*3.2f,0,(i/10-4.5f)*3.4f);
    internal void M10Arrange(string[] ids){
        SetProcess(false);
        _frames[_front]=new(2020,2000,[],false,0,1,false,false,false,false,false,false,false,0,[],[],[],[],"",[],false,[],false,false,[],0);
        Box(0,.07f,0,36,.16f,36,"b7ad95");
        for(int i=0;i<ids.Length;i++){
            var p=M10Pos(i);var id=ids[i]; var prop=new CampusProp(id=="staff_workstation"?"desk":id,p.X,p.Z,0){VisualId=id};
            if(id.StartsWith("pc-"))prop=prop with{ComputerSeat="1",ComputerModel=id[3..],FlatDisplay=id is "pc-thin" or "pc-clamshell"};
            Furniture(prop);
        }
        MakeBatches();
    }
    internal void M10Aim(int i){_camera.HOffset=0;var target=i<0?Vector3.Zero:M10Pos(i)+Vector3.Up*.9f;_camera.Size=i<0?36:2.65f; _camera.Position=target+new Vector3(.49f,i<0?1.35f:.72f,1)*40;_camera.LookAt(target);}
    internal void M10Default(int page,bool survey=false) {
        _zoom=_targetZoom=StartingDistance(_snapshot); _lod=DetailLevel(_zoom);
        _pan=_targetPan=Vector3.Zero; if(survey) LocateSurvey(); else PlaceCamera();
        var aim=M10Pos(page%2*5+22+page/2*50);
        var focus=_camera.ProjectRayOrigin(new Vector2(640,360));
        var dir=_camera.ProjectRayNormal(new Vector2(640,360));
        _camera.Position+=aim-(focus-dir*(focus.Y/dir.Y));
    }
    internal Vector2I M10Project(int i)=>(Vector2I)_camera.UnprojectPosition(M10Pos(i)+Vector3.Up*.77f);
    internal Image M10Photo()=>_world.GetTexture().GetImage();
    internal int M10Count()=>_model.GetChildren().OfType<MultiMeshInstance3D>().Sum(m=>m.Multimesh.InstanceCount);
}

public partial class GameManager {
    internal void M10CareerScene(CampusBuildViewport view,bool construction) {
        var snapshot=CampusSnapshot(); view.Present(snapshot);
        if(!construction)return;
        var site=EnsureStarterGarageTitle();
        view.LocateSurvey();
        view.ShowPlan(site,site.Layout,site.Layout.Levels.First(),_roomMgr.CampusGaragePlacements().ToArray());
    }
}
