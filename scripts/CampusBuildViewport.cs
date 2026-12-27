using Godot;
using System;
using System.Linq;

internal partial class CampusView
{
    private (CampusTitle Site, CampusBuildPlan Plan, CampusLevelPlan Level, CampusProp[] Props, Transform3D Survey)? _planPreview;
    internal bool ShowingPlan => _planPreview.HasValue;

    protected void PresentPlan(CampusTitle site, CampusBuildPlan plan, CampusLevelPlan level, CampusProp[] props, Transform3D survey)
    {
        if (this is CampusBuildViewport map) map.ShowStudioConflict(null,default);
        _planPreview = (site, plan, level, props, survey);
        _lod = DetailLevel(_zoom);
        DrawDraft(site, plan, level, props);
        SetSurveyTransform(survey);
    }

    // Blueprint camera and pointer both use the title's original metre coordinates.
    internal void DrawDraft(CampusTitle title, CampusBuildPlan draft, CampusLevelPlan level, CampusProp[] furniture)
    {
        foreach (Node n in _model.GetChildren()) { _model.RemoveChild(n); n.QueueFree(); }
        foreach (var pieces in _instances.Values) pieces.Clear(); foreach(var c in _custom.Values)c.Parts.Clear();
        _frame=Transform3D.Identity;
        _planStudios = null;
        var ring=title.Boundary;
        float x=(float)ring.Min(p=>p.X), z=(float)ring.Min(p=>p.Z), w=(float)ring.Max(p=>p.X)-x, d=(float)ring.Max(p=>p.Z)-z;
        // The active site floor and its furniture stay in the campus world.
        var outlinePoints=ring.Select(p=>new Vector2((float)p.X,(float)p.Z)).ToArray();
        int[] triangles=Geometry2D.TriangulatePolygon(outlinePoints);
        if(triangles.Length>0) {
            using var surface=new SurfaceTool();surface.Begin(Mesh.PrimitiveType.Triangles);
            foreach(int index in triangles) {
                surface.SetNormal(Vector3.Up);
                surface.AddVertex(new(outlinePoints[index].X,-.02f,outlinePoints[index].Y));
            }
            _model.AddChild(new MeshInstance3D {Mesh=surface.Commit(),MaterialOverride=new StandardMaterial3D {
                AlbedoColor=new Color("b8aa8a"),CullMode=BaseMaterial3D.CullModeEnum.Disabled }});
        }
        if(level!=null) {
            var spaces=draft.Spaces.Where(s=>s.Level==level.Id).ToArray();var ids=spaces.Select(s=>s.Id).ToHashSet();
            DrawSurvey(new(level,spaces,draft.Openings.Where(o=>ids.Contains(o.From)).ToArray(),draft.Terminals.Where(t=>ids.Contains(t.Space)).ToArray(),[],0){Garage=title.StarterGarage,SurveyCoordinates=true});
            DrawPlanStudios(title,level);
            if(title.StarterGarage) { foreach(var prop in furniture) Furniture(prop with{X=x+prop.X,Z=z+prop.Z});_frame=Transform3D.Identity; }
        }
        void GridLine(float at,bool vertical) {
            var hits=new System.Collections.Generic.List<float>();
            foreach(var edge in CampusBoundary.Edges(ring)) {
                double lo=vertical?edge.A.X:edge.A.Z,hi=vertical?edge.B.X:edge.B.Z;
                if((lo>at)==(hi>at))continue;
                double t=(at-lo)/(hi-lo);
                hits.Add((float)(vertical?edge.A.Z+t*(edge.B.Z-edge.A.Z):edge.A.X+t*(edge.B.X-edge.A.X)));
            }
            hits.Sort();
            for(int j=1;j<hits.Count;j+=2) {
                float length=hits[j]-hits[j-1],mid=(hits[j]+hits[j-1])/2;
                if(length<.012f)continue;
                if(vertical)Box(at,.037f,mid,.012f,.009f,length,"9a9f8c");
                else Box(mid,.037f,at,length,.009f,.012f,"9a9f8c");
            }
        }
        for(int i=1;i<w;i++)GridLine(x+i,true);
        for(int i=1;i<d;i++)GridLine(z+i,false);
        foreach(var e in CampusBoundary.Edges(ring)) Beam(new((float)e.A.X,.06f,(float)e.A.Z),new((float)e.B.X,.06f,(float)e.B.Z),.045f,.045f,Brass);
        MakeBatches(); _palette.Upload();
    }
    internal void SetSurveyTransform(Transform3D value)=>_model.Transform=value;
    internal Camera3D DraftCamera=>_camera;
    internal SubViewport DraftWorld=>_world;
    internal void InitDraftLight(){Material=null;_light.BackgroundColor=new("c8d0bd");_light.AmbientLightEnergy=.38f;_sun.LightEnergy=.78f;_sun.LightColor=new Color("ffe8c7");_sun.RotationDegrees=new(-42,-38,0);_sun.ShadowOpacity=.74f;}
}

internal partial class CampusBuildViewport : CampusView
{
    internal Action<Vector2,int> Pointer; // hover, press, release
    private Node3D surveyRoot=new();
    private Transform3D survey=Transform3D.Identity;
    internal void BindSite(CampusTitle site,CampusLevelPlan level){var ring=level?.Outline??site.Boundary;float x=(float)ring.Min(p=>p.X),z=(float)ring.Min(p=>p.Z);float w=(float)ring.Max(p=>p.X)-x,d=(float)ring.Max(p=>p.Z)-z;
        float scale=site.StarterGarage?1:Math.Min(22/w,13/d);var origin=site.StarterGarage?new Vector3(-x,0,-z):new Vector3(12-(x+w/2)*scale,0,7-(z+d/2)*scale);survey=new(Basis.Identity.Scaled(Vector3.One*scale),origin);surveyRoot.Transform=survey;}
    internal void ShowPlan(CampusTitle site,CampusBuildPlan plan,CampusLevelPlan level,CampusProp[] props){BindSite(site,level);PresentPlan(site,plan,level,props,survey);}

    private MeshInstance3D marker,outline;
    private StandardMaterial3D stroke;
    private StandardMaterial3D tint;
    public override void _Ready(){base._Ready();FocusMode=FocusModeEnum.All;DraftWorld.AddChild(surveyRoot);
        MouseExited+=()=>ShowStudioConflict(null,default);
        tint=new(){Transparency=BaseMaterial3D.TransparencyEnum.Alpha,ShadingMode=BaseMaterial3D.ShadingModeEnum.Unshaded,NoDepthTest=true,RenderPriority=10};
        marker=new(){Mesh=new BoxMesh(),MaterialOverride=tint,Visible=false}; surveyRoot.AddChild(marker);
        var wire=new ImmediateMesh();wire.SurfaceBegin(Mesh.PrimitiveType.Lines);
        for(int axis=0;axis<3;axis++)foreach(float a in new[]{-.5f,.5f})foreach(float b in new[]{-.5f,.5f}) {
            Vector3 Corner(float t)=>axis==0?new(t,a,b):axis==1?new(a,t,b):new(a,b,t);
            wire.SurfaceAddVertex(Corner(-.5f));wire.SurfaceAddVertex(Corner(.5f));
        }wire.SurfaceEnd();stroke=new(){NoDepthTest=true,ShadingMode=BaseMaterial3D.ShadingModeEnum.Unshaded,RenderPriority=12};outline=new(){Mesh=wire,MaterialOverride=stroke};marker.AddChild(outline);}
    internal void ToggleCamera()=>ToggleCampusAngle();
    internal Vector2 PixelAt(CampusPoint p,float h=0)=>DraftCamera.UnprojectPosition(survey*new Vector3((float)p.X,h,(float)p.Z));
    internal CampusPoint Ground(Vector2 pixel,bool snap=true){var o=DraftCamera.ProjectRayOrigin(pixel);var d=DraftCamera.ProjectRayNormal(pixel);var hit=survey.AffineInverse()*(o-d*(o.Y/d.Y));return snap?new(Math.Round(hit.X*2)/2,Math.Round(hit.Z*2)/2):new(hit.X,hit.Z);}
    internal void Mark(CampusPoint p,float h,Vector3 size,float yaw,bool valid,bool selected=false){if(roomGhost!=null)roomGhost.Visible=false;marker.Visible=true;marker.Position=new((float)p.X,h,(float)p.Z);marker.Scale=size;marker.Rotation=new(0,yaw,0);stroke.AlbedoColor=new Color(selected?"80551e":valid?"165b3c":"782a22");tint.AlbedoColor=new Color(selected?"d49a35aa":valid?"16804b99":"c4413abb");}
    private Node3D roomGhost;
    private readonly MeshInstance3D[] preview=new MeshInstance3D[10];
    private readonly Label3D[] dimensions=new Label3D[3];
    internal void RoomMark(CampusPoint a,CampusPoint b,float height,CampusPoint[] doors,bool valid){
        if(roomGhost==null){roomGhost=new();surveyRoot.AddChild(roomGhost);var mesh=new BoxMesh();
            for(int i=0;i<preview.Length;i++){preview[i]=new(){Mesh=mesh,MaterialOverride=i<4?tint:stroke};roomGhost.AddChild(preview[i]);}
            for(int i=0;i<3;i++){dimensions[i]=new(){Billboard=BaseMaterial3D.BillboardModeEnum.Enabled,NoDepthTest=true,FontSize=40,OutlineSize=8,PixelSize=.024f};roomGhost.AddChild(dimensions[i]);}}
        Mark(a,0,Vector3.One,0,valid);marker.Visible=false;roomGhost.Visible=true;
        float x=(float)Math.Min(a.X,b.X),z=(float)Math.Min(a.Z,b.Z),w=Math.Max(.04f,(float)Math.Abs(a.X-b.X)),d=Math.Max(.04f,(float)Math.Abs(a.Z-b.Z));
        void Piece(int i,float px,float h,float pz,float sx,float sy,float sz){preview[i].Visible=true;preview[i].Position=new(px,h,pz);preview[i].Scale=new(sx,sy,sz);}
        for(int i=0;i<2;i++){Piece(i,x+w/2,height/2,z+i*d,w,height,.16f);Piece(i+2,x+i*w,height/2,z+d/2,.16f,height,d);}
        Piece(4,x+w/2,.1f,z+d+.55f,w,.035f,.035f);Piece(5,x+w+.55f,.1f,z+d/2,.035f,.035f,d);Piece(6,x+w+.3f,height/2,z,.035f,height,.035f);
        for(int i=7;i<10;i++)preview[i].Visible=false;
        if(doors.Length>0){var door=doors[0];bool horizontal=Math.Abs(door.Z-z)<.01||Math.Abs(door.Z-z-d)<.01;for(int i=0;i<2;i++)Piece(7+i,(float)door.X+(horizontal?i-.5f:0),1,(float)door.Z+(horizontal?0:i-.5f),.09f,2,.09f);Piece(9,(float)door.X,2,(float)door.Z,horizontal?1:.1f,.09f,horizontal?.1f:1);}
        void Dim(int i,float px,float h,float pz,float v){dimensions[i].Position=new(px,h,pz);dimensions[i].Text=$"{v:0.#} m";}
        Dim(0,x+w/2,.35f,z+d+.55f,w);Dim(1,x+w+.55f,.35f,z+d/2,d);Dim(2,x+w+.3f,height+.35f,z,height);
    }
    private Label _studioConflict;
    internal void ShowStudioConflict(Rect2? bounds, Vector2 pixel)
    {
        if (bounds is not {} box)
        {
            if (_studioConflict?.Visible == true) { _studioConflict.Hide(); marker.Visible=false; }
            return;
        }
        if (_studioConflict == null)
        {
            _studioConflict = WorkspaceUi.Text("",14,Colors.White);
            _studioConflict.MouseFilter=MouseFilterEnum.Ignore;
            _studioConflict.AutowrapMode=TextServer.AutowrapMode.Off;
            _studioConflict.AddThemeStyleboxOverride("normal",global::Theme.Panel(new Color("962a25")));
            AddChild(_studioConflict);
        }
        _studioConflict.Text=Loc.Tr("indoor_studio.build_forbidden");
        _studioConflict.Position=new Vector2(Math.Min(pixel.X+12,Math.Max(0,Size.X-_studioConflict.Size.X)),Math.Max(0,pixel.Y-42));
        _studioConflict.Show();
        surveyRoot.Transform=Transform3D.Identity;
        var c=box.GetCenter();
        Mark(new(c.X,c.Y),.08f,new(box.Size.X,.16f,box.Size.Y),0,false);
    }
    internal void ClearMark(){_studioConflict?.Hide();marker.Visible=false;if(roomGhost!=null)roomGhost.Visible=false;}
    public override void _GuiInput(InputEvent ev){
        if (StudioPointer != null && CanProcessCameraInput?.Invoke() != false && ev is InputEventMouseButton click)
        {
            if (click.ButtonIndex == MouseButton.Right && click.Pressed) { CancelStudio?.Invoke(); AcceptEvent(); return; }
            if (click.ButtonIndex == MouseButton.Left) {
                if (!click.Pressed && !click.Canceled) StudioPointer(click.Position, true);
                AcceptEvent(); return;
            }
        }
        if(Pointer!=null){if(ev is InputEventMouseButton {ButtonIndex:MouseButton.Left} b){GrabFocus();Pointer.Invoke(b.Position,b.Pressed?1:2);AcceptEvent();return;}
            if(ev is InputEventMouseMotion m && (m.ButtonMask&(MouseButtonMask.Right|MouseButtonMask.Middle))==0){Pointer.Invoke(m.Position,0);AcceptEvent();return;}}
        base._GuiInput(ev);
    }
}
