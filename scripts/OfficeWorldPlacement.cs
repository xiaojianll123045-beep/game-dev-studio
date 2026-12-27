using Godot;
using System.Linq;
using System.Collections.Generic;

internal partial class CampusView
{
    internal void AttachFurniturePreview(Node3D root) => _world.AddChild(root);
    internal Vector3 OfficePoint(Vector2 screen) => StudioGround(GetGlobalTransformWithCanvas().AffineInverse() * screen * _world.GetVisibleRect().Size / Size, 0);
    internal void EditCamera(InputEventMouse mouse)
    {
        if (mouse is InputEventMouseMotion motion)
        {
            if (motion.ButtonMask.HasFlag(MouseButtonMask.Middle)) { _yaw -= motion.Relative.X * .012f; PlaceCamera(); }
            if (motion.ButtonMask.HasFlag(MouseButtonMask.Right)) _pendingPanPixels += motion.Relative;
        }
        if (mouse is InputEventMouseButton {Pressed:true} click && click.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown)
            _targetZoom = Mathf.Clamp(_targetZoom * (click.ButtonIndex == MouseButton.WheelUp ? .85f : 1.18f), 4, 100);
    }
}

public partial class OfficeBuildEditor
{
    private CampusView _scene;
    private Node3D _ghost;
    private readonly Dictionary<string, Mesh> _models = new();
    private Vector2? _rightDown;
    private void AttachWorld()
    {
        _scene = _game.OfficeWorld;
        _ghost = new Node3D { Name = "FurniturePreview" };
        _scene.AttachFurniturePreview(_ghost);
        _floor.GuiInput += WorldInput;
        _floor.MouseExited += () => { if (IsInstanceValid(_ghost)) PreviewFurniture(null); };
    }
    private void DetachWorld()
    {
        if (IsInstanceValid(_ghost)) _ghost.QueueFree();
    }
    private Vector2I? WorldCell(Vector2 position)
    {
        if (!_scene.IsVisibleInTree() || _scene.Size.X < 1 || _scene.Size.Y < 1) return null;
        var p = _scene.OfficePoint(position);
        var grid = _rooms.GridSize;
        var c = new Vector2I(Mathf.FloorToInt((p.X-.10f)*grid.X/5.80f), Mathf.FloorToInt((p.Z-.14f)*grid.Y/5.08f));
        return _rooms.OnPlot(c) ? c : null;
    }
    private void WorldInput(InputEvent input)
    {
        if (input is not InputEventMouse mouse || _contextMenu.Visible) return;
        _scene.EditCamera(mouse);
        var pos = _floor.GetGlobalTransformWithCanvas() * mouse.Position;
        var cell = WorldCell(pos);
        if (_hoverCell != cell) PreviewFurniture(cell);
        if (input is not InputEventMouseButton click || click.Canceled) return;
        if (click.ButtonIndex == MouseButton.Right)
        {
            if (click.Pressed) _rightDown = pos;
            else if (_rightDown is {} down && down.DistanceTo(pos)<5 && cell is {} at) ShowContextMenu(at,pos);
        }
        if (click.Pressed && click.ButtonIndex == MouseButton.Left && cell is {} target) UseTile(target);
    }
    public override void _Process(double delta)
    {
        if (!Visible || !IsInstanceValid(_scene) || GetViewport().GuiGetHoveredControl()!=_floor) return;
        var next = WorldCell(GetViewport().GetMousePosition());
        if (next != _hoverCell) PreviewFurniture(next);
    }
    private bool PreviewFurniture(Vector2I? target)
    {
        _hoverCell = target;
        foreach (Node child in _ghost.GetChildren()) { _ghost.RemoveChild(child); child.QueueFree(); }
        _floor.TooltipText = "";
        if (_message == null) return false;
        _message.TooltipText = _message.Text = _defaultHint ?? "";
        if (target is not {} cell) return false;
        OfficePlacement[] before = [], after = [];
        if (_boxed.Length > 0 && _boxStart is {} anchor)
        {
            before = _boxed; var shift = cell-anchor;
            after = before.Select(p=>p with {X=p.X+shift.X,Y=p.Y+shift.Y}).ToArray();
        }
        else if (_chosen != null && !_choosingBox)
        {
            var size = OfficeFurniture.Size(_chosen.Id);
            after = [new OfficePlacement(_chosen.Id,cell.X,cell.Y,_facing){Width=size.X, Height=size.Y}];
        }
        else if (!_choosingBox && _picked is {} from && _rooms.FurnitureAt(cell)==null && _rooms.FurnitureAt(from) is {} picked)
        {
            before = [picked]; after = [picked with {X=cell.X,Y=cell.Y,Facing=_facing}];
        }
        bool blocked = after.Length>0 && (!_rooms.PreviewOfficeEdit(before,after) ||
            _chosen?.Id == OfficeFurniture.WorkstationId && !_rooms.CanPlaceWorkstationAt(cell) || _chosen?.Price > _funds.Money);
        if (blocked) _message.TooltipText = _message.Text = Loc.Tr("campus.blocked");
        if (after.Length==0)
        {
            _floor.TooltipText = WorldTip(cell);
            var start = _choosingBox ? _boxStart ?? cell : cell;
            DrawZone(new Rect2I(start.Min(cell),start.Max(cell)-start.Min(cell)+Vector2I.One), false);
        }
        foreach (var p in after)
        {
            DrawZone(p.Footprint,blocked);
            if (!CampusView.M10Recipes.TryGetValue(p.Id,out var recipe)) continue;
            if (!_models.TryGetValue(p.Id,out var mesh)) _models[p.Id]=mesh=OfficeFurnitureModels.Bake(recipe);
            var prop = _rooms.GarageCandidate(p);
            var node = new MeshInstance3D { Mesh=mesh, Position=new(prop.X,.17f*CampusPieces.FurnitureScale(prop).Y,prop.Z),
                RotationDegrees=new(0,prop.Angle,0), Scale=CampusPieces.FurnitureScale(prop)*new Vector3(1.18f,1.26f,1.18f),
                CastShadow=GeometryInstance3D.ShadowCastingSetting.Off };
            if(blocked) node.MaterialOverride = Tint(true);
            _ghost.AddChild(node);
        }
        return blocked;
    }
    private static StandardMaterial3D Tint(bool blocked) => new() { Transparency=BaseMaterial3D.TransparencyEnum.Alpha,
        ShadingMode=BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor=blocked?new Color("ff465caa"):new Color("24ffac88") };
    private void DrawZone(Rect2I rect,bool blocked)
    {
        var dx=5.8f/_rooms.GridSize.X; var dz=5.08f/_rooms.GridSize.Y;
        _ghost.AddChild(new MeshInstance3D { Mesh=new BoxMesh {Size=new(dx*rect.Size.X-.025f,.018f,dz*rect.Size.Y-.025f)},
            Position=new(.1f+dx*(rect.Position.X+rect.Size.X*.5f),.2f,.14f+dz*(rect.Position.Y+rect.Size.Y*.5f)),
            MaterialOverride=Tint(blocked),CastShadow=GeometryInstance3D.ShadowCastingSetting.Off });
    }
}