using Godot;
using System;

internal partial class CampusView
{
    private const string BlueprintDrag="campus/blueprint";
    private Func<Vector2,bool,CampusDropPreview> _placeBlueprint;
    private CampusDropOutline _dropOutline;
    private (float Zoom,Vector3 Pan,float TargetZoom,Vector3 TargetPan)? _beforeBlueprintDrag;

    internal Variant BeginBlueprintDrag(Func<Vector2,bool,CampusDropPreview> check,Rect2 target,bool showSite)
    {
        _placeBlueprint=check;
        _beforeBlueprintDrag=(_zoom,_pan,_targetZoom,_targetPan);
        _zoom=_targetZoom=showSite?24:Mathf.Clamp(_zoom,20,30);_pan=Vector3.Zero;PlaceCamera();
        var center=Ground(Size*new Vector2(.50f,.37f));
        _pan=_targetPan=new Vector3(target.GetCenter().X-center.X,0,target.GetCenter().Y-center.Z);PlaceCamera();
        if(_dropOutline==null){
            // The embedded world has its own viewport. Receive desktop GUI drags on a sibling in the source viewport.
            _dropOutline=new CampusDropOutline {Name="CampusBlueprintDrop",MouseFilter=MouseFilterEnum.Stop};
            AddSibling(_dropOutline);_dropOutline.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            _dropOutline.SetDragForwarding(default,Callable.From<Vector2,Variant,bool>(_CanDropData),Callable.From<Vector2,Variant>(_DropData));
            TreeExiting+=()=>{if(IsInstanceValid(_dropOutline))_dropOutline.QueueFree();};
        }
        _dropOutline.Pointer=null;_dropOutline.Points=[];_dropOutline.Show();_dropOutline.QueueRedraw();
        if(showSite)ShowDrop(new(target,false,""));
        return BlueprintDrag;
    }
    private void ShowDrop(CampusDropPreview drop)
    {
        var a=drop.Area.Position;var b=drop.Area.End;
        Vector2 Project(float x,float z)=>_camera.UnprojectPosition(new(x,.25f,z));
        _dropOutline.Points=[Project(a.X,a.Y),Project(b.X,a.Y),Project(b.X,b.Y),Project(a.X,b.Y)];
        _dropOutline.Caption=drop.Caption;_dropOutline.Valid=drop.Valid;_dropOutline.Show();_dropOutline.QueueRedraw();
    }
    private bool IsBlueprint(Variant data)=>_inspection && _placeBlueprint!=null && data.VariantType==Variant.Type.String && data.AsString()==BlueprintDrag;
    public override bool _CanDropData(Vector2 atPosition,Variant data)
    {
        if(!IsBlueprint(data))return false;
        var p=Ground(_dropOutline.Pointer??atPosition);var drop=_placeBlueprint(new(p.X,p.Z),false);ShowDrop(drop);return drop.Valid;
    }
    public override void _DropData(Vector2 atPosition,Variant data)
    {
        if(!IsBlueprint(data))return;
        var p=Ground(_dropOutline.Pointer??atPosition);_placeBlueprint(new(p.X,p.Z),true);
    }
    public override void _Notification(int what)
    {
        if(what!=NotificationDragEnd || _placeBlueprint==null)return;
        _placeBlueprint=null;_dropOutline?.Hide();
        if(_beforeBlueprintDrag is {} previous){(_zoom,_pan,_targetZoom,_targetPan)=previous;_beforeBlueprintDrag=null;PlaceCamera();}
    }
}

internal readonly record struct CampusDropPreview(Rect2 Area,bool Valid,string Caption);
internal partial class CampusDropOutline : Control
{
    internal Vector2? Pointer;
    // Use the GUI event's viewport coordinates, including when the OS cursor is captured or the window is scaled.
    public override void _Input(InputEvent input)
    {
        if(IsVisibleInTree() && input is InputEventMouse mouse)Pointer=GetGlobalTransformWithCanvas().AffineInverse()*mouse.Position;
    }
    internal Vector2[] Points=[];
    internal bool Valid;
    internal string Caption="";
    public override void _Draw()
    {
        if(Points.Length!=4)return;
        var color=Valid?new Color("5ce1ab"):new Color("f79577");
        DrawColoredPolygon(Points,new Color(color,.25f));DrawPolyline([..Points,Points[0]],color,2,true);
        if(Caption.Length==0)return;
        var pos=(Points[0]+Points[2])*.5f;var font=GetThemeDefaultFont();
        var textSize=font.GetStringSize(Caption,fontSize:16);pos.X=Mathf.Clamp(pos.X-textSize.X/2,4,Math.Max(4,Size.X-textSize.X-8));
        DrawRect(new Rect2(pos-new Vector2(4,17),textSize+new Vector2(8,5)),new Color(.08f,.12f,.13f,.92f));DrawString(font,pos,Caption,fontSize:16);
    }
}
