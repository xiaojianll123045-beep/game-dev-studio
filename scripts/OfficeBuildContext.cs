using Godot;
using System.Collections.Generic;
using System.Linq;

public partial class OfficeBuildEditor
{
    private PanelContainer _contextMenu, _crowdingTip;
    private Button _copyAction, _deleteAction;
    private Vector2I _contextCell;
    private readonly Dictionary<Vector2I, Label> _crowdingBadges = new();
    private readonly List<(Vector2I Cell, MeshInstance3D Part, Aabb Bounds)> _pickMeshes = new();
    private Transform3D? _lastWarningView;
    private Vector2? _lastWarningPointer;
    private Vector2 _lastWarningSize;

    private void BuildContextTools()
    {
        _contextMenu = Surface(WorkspaceUi.Paper, 5);
        _contextMenu.Name = "OfficeFurnitureMenu";
        _contextMenu.CustomMinimumSize = new Vector2(112, 0);
        AddChild(_contextMenu);
        var actions = WorkspaceUi.Stack(2);
        _contextMenu.AddChild(actions);
        _copyAction = WorkspaceUi.ActionButton(T("复制", "Copy"), () => {
            var source = _rooms.FurnitureAt(_contextCell);
            HideContextMenu();
            if (OfficeFurniture.Find(source?.Id) is not { } item) return;
            Choose(item);
            _facing = source.Facing;
            RefreshControls(T($"点空格放置副本，每件 ¥{item.Price:N0}。", Loc.InlineFormat($"Click an empty tile to place a copy for ¥{item.Price:N0}.")));
        });
        actions.AddChild(_copyAction);
        actions.AddChild(WorkspaceUi.ActionButton(T("旋转", "Rotate"), () => {
            if (SelectContextFurniture()) Rotate();
        }));
        _deleteAction = WorkspaceUi.ActionButton(T("删除", "Delete"), () => {
            if (SelectContextFurniture()) Sell();
        }, caution: true);
        actions.AddChild(_deleteAction);
        _contextMenu.Hide();

        _crowdingTip = Surface(new Color("ffe7a1"), 8);
        _crowdingTip.Name = "DeskCrowdingTip";
        _crowdingTip.MouseFilter = Control.MouseFilterEnum.Ignore;
        _floor.AddChild(_crowdingTip);
        var tip = WorkspaceUi.Text(T(
            $"工位太密集\n周围八格内至少有{RoomManager.CrowdedDeskNeighbors}张其他工位。\n普通员工每月额外损失{RoomManager.CrowdedDeskMonthlyLoss}点满意度。\n挪开几张桌子，留出过道。",
            Loc.InlineFormat($"Crowded workstation\nAt least {RoomManager.CrowdedDeskNeighbors} other desks occupy adjacent tiles.\nStaff here lose {RoomManager.CrowdedDeskMonthlyLoss} extra satisfaction per month.\nThe founder is exempt. Leave an aisle between desks.")), 13, new Color("4d3718"));
        tip.MouseFilter = Control.MouseFilterEnum.Ignore;
        _crowdingTip.AddChild(tip);
        void SizeTip()
        {
            var font = tip.GetThemeFont("font");
            int fontSize = tip.GetThemeFontSize("font_size");
            float longest = tip.Text.Split('\n').Max(line => font.GetStringSize(line, fontSize: fontSize).X);
            float padding = _crowdingTip.GetThemeStylebox("panel").GetMinimumSize().X;
            _crowdingTip.CustomMinimumSize = new Vector2(Mathf.Min(Mathf.Ceil(longest) + padding + 2, Mathf.Min(360, _floor.Size.X)), 0);
            _crowdingTip.ResetSize();
        }
        _floor.Resized += SizeTip;
        _crowdingTip.MinimumSizeChanged += _crowdingTip.ResetSize;
        _crowdingTip.Resized += PositionCrowdingTip;
        SizeTip();
        _crowdingTip.Hide();
    }

    private void ShowContextMenu(Vector2I cell, Vector2 pointer)
    {
        var placed = _rooms.FurnitureAt(cell);
        if (placed == null) return;
        _contextCell = cell;
        _copyAction.Disabled = OfficeFurniture.Find(placed.Id) == null;
        _deleteAction.Disabled = !_rooms.CanRemoveFurniture(placed);
        _deleteAction.TooltipText = _deleteAction.Disabled ? T("先摆一个空工位安置这名员工。", "Place a spare workstation for this employee first.") :
            T($"删除并回收 ¥{RoomManager.PlacedItem(placed.Id).Price / 2:N0}。", Loc.InlineFormat($"Remove for ¥{RoomManager.PlacedItem(placed.Id).Price / 2:N0}."));
        _contextMenu.Show();
        _contextMenu.ResetSize();
        _contextMenu.Position = FitOverlay(pointer + new Vector2(-3, 3) - _contextMenu.Size, _contextMenu.Size);
        _crowdingTip.Hide();
        UpdateCursor();
    }

    private void HideContextMenu()
    {
        _contextMenu.Hide();
        UpdateCursor();
    }

    private bool SelectContextFurniture()
    {
        HideContextMenu();
        if (_rooms.FurnitureAt(_contextCell) is not { } placed) return false;
        _chosen = null;
        _picked = _contextCell;
        _facing = placed.Facing;
        SetGhost(RoomManager.PlacedItem(placed.Id));
        RefreshControls();
        return true;
    }

    private Vector2 FitOverlay(Vector2 at, Vector2 size) => at.Clamp(Vector2.Zero, (_floor.Size - size).Max(Vector2.Zero));

    private void RefreshLayoutTools()
    {
        HideContextMenu();
        _pickMeshes.Clear();
        foreach (var (cell, model) in _rooms.FurnitureModels)
        {
            if (model is MeshInstance3D single) AddPart(cell, single);
            else foreach (var part in model.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>()) AddPart(cell, part);
        }
        void AddPart(Vector2I cell, MeshInstance3D mesh)
        {
            if (mesh.Mesh != null && mesh.IsVisibleInTree()) _pickMeshes.Add((cell, mesh, mesh.GlobalTransform * mesh.GetAabb()));
        }

        var crowded = _rooms.CrowdedDesks().Select(d => d.Key).ToHashSet();
        foreach (var cell in _crowdingBadges.Keys.Where(cell => !crowded.Contains(cell)).ToArray())
        {
            var badge = _crowdingBadges[cell];
            _crowdingBadges.Remove(cell);
            badge.Hide(); badge.QueueFree();
        }
        foreach (var cell in crowded)
        {
            if (_crowdingBadges.ContainsKey(cell)) continue;
            var badge = WorkspaceUi.Text("!", 24, new Color("ffd451"));
            badge.Name = $"CrowdedDesk_{cell.X}_{cell.Y}";
            badge.AutowrapMode = TextServer.AutowrapMode.Off;
            badge.HorizontalAlignment = HorizontalAlignment.Center;
            badge.VerticalAlignment = VerticalAlignment.Center;
            badge.AddThemeConstantOverride("outline_size", 5);
            badge.AddThemeColorOverride("font_outline_color", new Color("493516"));
            badge.Size = new Vector2(24, 30);
            badge.MouseFilter = Control.MouseFilterEnum.Ignore;
            _floor.AddChild(badge);
            _crowdingBadges.Add(cell, badge);
        }
        _floor.MoveChild(_crowdingTip, -1);
        _lastWarningView = null;
        UpdateCrowdingOverlay();
    }

    private Vector2I? FurnitureUnderPointer(Vector2 pointer)
    {
        var start = _camera.ProjectRayOrigin(pointer);
        var end = start + _camera.ProjectRayNormal(pointer) * _camera.Far;
        float nearest = float.PositiveInfinity;
        Vector2I? result = null;
        foreach (var (cell, part, bounds) in _pickMeshes)
        {
            if (!bounds.IntersectsSegment(start, end)) continue;
            var shape = part.Mesh.GenerateTriangleMesh();
            if (shape == null) continue;
            using var hit = shape.IntersectSegment(part.ToLocal(start), part.ToLocal(end));
            if (!hit.TryGetValue("position", out var local)) continue;
            float distance = start.DistanceSquaredTo(part.ToGlobal(local.AsVector3()));
            if (distance < nearest) { nearest = distance; result = cell; }
        }
        if (result.HasValue) return result;
        return PickCell(pointer) is { } floorCell && _rooms.FurnitureAt(floorCell) != null ? floorCell : null;
    }

    private void UpdateCrowdingOverlay()
    {
        var pointer = _orbiting || _contextMenu.Visible ? null : _floorPointer;
        var view = _camera.GetCameraTransform();
        bool cameraMoved = view != _lastWarningView || _floor.Size != _lastWarningSize;
        if (!cameraMoved && pointer == _lastWarningPointer) return;
        _lastWarningView = view;
        _lastWarningSize = _floor.Size;
        _lastWarningPointer = pointer;
        bool hovered = false;
        foreach (var (cell, badge) in _crowdingBadges)
        {
            if (cameraMoved)
            {
                var above = _rooms.CellCenter(cell) + Vector3.Up * 1.65f;
                badge.Visible = !_camera.IsPositionBehind(above);
                if (badge.Visible) badge.Position = _camera.UnprojectPosition(above) - badge.Size / 2;
            }
            if (badge.Visible && pointer is { } pos && badge.GetRect().HasPoint(pos)) hovered = true;
        }
        if (!hovered && pointer is { } point && _crowdingBadges.Count > 0)
            hovered = FurnitureUnderPointer(point) is { } cell && _crowdingBadges.ContainsKey(cell);
        _crowdingTip.Visible = hovered;
        if (hovered) PositionCrowdingTip();
    }

    private void PositionCrowdingTip()
    {
        if (_crowdingTip.Visible && _floorPointer is { } pointer)
            _crowdingTip.Position = FitOverlay(pointer + new Vector2(16, 14), _crowdingTip.Size);
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_rooms)) _rooms.LayoutChanged -= RefreshLayoutTools;
    }
}
