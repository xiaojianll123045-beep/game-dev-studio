using Godot;
using System;
using System.Linq;

/// <summary>Place furniture on the live office floor, using the studio camera.</summary>
public partial class OfficeBuildEditor : CanvasLayer
{
    private RoomManager _rooms;
    private ResourceManager _funds;
    private EmployeeManager _staff;
    private Camera3D _camera;
    private Node3D _world, _ghost;
    private MeshInstance3D _cursor;
    private StandardMaterial3D _cursorPaint;
    private Control _floor;
    private PanelContainer _sidebar, _top;
    private VBoxContainer _items;
    private OptionButton _category;
    private Button _allTab, _functionalTab, _decorTab, _manage, _sell, _turn;
    private Label _resources, _selection, _message;
    private OfficeItem _chosen;
    private Vector2I? _picked, _hover;
    private int _facing;
    private string[] _categories;
    private enum Section { All, Furniture, Decor }
    private Section _section;
    private ScrollContainer _catalogueScroll;
    private GameManager _game;
    private Vector2? _floorPointer;
    private bool _orbiting;
    private Vector2? _rightDown;
    internal bool MenuOpen => _category?.GetPopup().Visible == true || _contextMenu?.Visible == true;
    private Action _close;
    private static bool En => Loc.CurrentLang != 0;
    private static string T(string zh, string en) => Loc.UiText(zh, en);
    private static string Title(OfficeItem item) => item.CatalogAsset?.DisplayName ?? Loc.UiText(item.Zh, item.En);

    public void Open(RoomManager rooms, ResourceManager funds, EmployeeManager staff, Action close)
    {
        (_rooms, _funds, _staff, _close) = (rooms, funds, staff, close);
        _world = new Node3D { Name = "BuildTools" };
        AddChild(_world);
        _game = GetParent<GameManager>();
        _camera = GetViewport().GetCamera3D();
        BuildGrid();
        _floor = new Control { Name = "OfficeBuildFloor", MouseFilter = Control.MouseFilterEnum.Stop };
        AddChild(_floor);
        _floor.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _game.TouchContext.Bind(_floor, FloorInput, rightDrag: true);
        _floor.MouseExited += () => { _floorPointer = null; Hover(null); };
        BuildContextTools();
        BuildPanels();
        MoveChild(_contextMenu, -1);
        _rooms.LayoutChanged += RefreshLayoutTools;
        RefreshLayoutTools();
        SetSection(Section.All);
        SizeSidebar();
        _floor.Resized += SizeSidebar;
        _floor.Resized += HideContextMenu;
    }

    private static PanelContainer Surface(Color color, int gap)
    {
        var p = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop };
        var style = Theme.Panel(color, null, 9);
        style.ContentMarginLeft = style.ContentMarginRight = gap;
        style.ContentMarginTop = style.ContentMarginBottom = gap;
        p.AddThemeStyleboxOverride("panel", style);
        return p;
    }

    private void BuildPanels()
    {
        _top = Surface(WorkspaceUi.Ink, 9);
        AddChild(_top);
        _top.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        _top.OffsetLeft = 12; _top.OffsetRight = -12; _top.OffsetTop = 10; _top.OffsetBottom = 60;
        var bar = new HBoxContainer(); _top.AddChild(bar);
        _resources = WorkspaceUi.Text("", 16, new Color("e2f3e8"));
        _resources.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        bar.AddChild(_resources);
        var cameraHelp = WorkspaceUi.Text(DisplayServer.IsTouchscreenAvailable()
            ? T("长按家具 · 单指拖动旋转视角", "Hold furniture for options · Drag to orbit")
            : T("右键家具 · 拖动旋转视角 · 滚轮缩放", "Right-click furniture · Right-drag to orbit · Scroll to zoom"), 12, new Color("bcd4ca"));
        cameraHelp.AutowrapMode = TextServer.AutowrapMode.Off;
        bar.AddChild(cameraHelp);
        var done = WorkspaceUi.ActionButton(T("完成建造", "Finish building"), () => _close(), primary: true);
        done.Name = "ExitOfficeBuilder";
        done.TooltipText = T("返回工作室（Esc）", "Return to studio (Esc)");
        bar.AddChild(done);

        _sidebar = Surface(WorkspaceUi.Paper, 12);
        AddChild(_sidebar);
        _sidebar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.LeftWide);
        _sidebar.OffsetLeft = 12; _sidebar.OffsetTop = 72; _sidebar.OffsetBottom = -12;
        var stack = WorkspaceUi.Stack(7); _sidebar.AddChild(stack);
        stack.AddChild(WorkspaceUi.Text(T("办公室建造", "Office builder"), 19));
        var tabs = new HBoxContainer(); stack.AddChild(tabs);
        _allTab = Tool(tabs, T("全部", "All"), () => SetSection(Section.All));
        _functionalTab = Tool(tabs, T("功能家具", "Furniture"), () => SetSection(Section.Furniture));
        _decorTab = Tool(tabs, T("纯装饰", "Décor"), () => SetSection(Section.Decor));
        _category = new OptionButton(); Theme.StyleOptionButton(_category); stack.AddChild(_category);
        _category.ItemSelected += _ => RefreshCatalogue();
        _catalogueScroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        stack.AddChild(_catalogueScroll);
        var catalogue = WorkspaceUi.Stack(7);
        _catalogueScroll.AddChild(catalogue);
        _game.AddWindowGuide(catalogue, "office");
        _items = WorkspaceUi.Stack(4);
        catalogue.AddChild(_items);
        stack.AddChild(new HSeparator());
        _selection = WorkspaceUi.Text("", 14);
        _selection.Name = "OfficeFurnitureDetails";
        stack.AddChild(_selection);
        var actions = new HBoxContainer(); stack.AddChild(actions);
        _manage = Tool(actions, T("整理家具", "Arrange"), Arrange);
        _turn = Tool(actions, T("旋转 R", "Rotate R"), Rotate);
        _sell = WorkspaceUi.ActionButton("", Sell, caution: true); stack.AddChild(_sell);
        _message = WorkspaceUi.Text("", 13, WorkspaceUi.Muted); stack.AddChild(_message);
    }

    private static Button Tool(Container row, string text, Action click)
    {
        var b = WorkspaceUi.ActionButton(text, click);
        b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(b);
        return b;
    }

    private bool InSection(OfficeItem item) => _section switch
    {
        Section.Furniture => item.Id == OfficeFurniture.WorkstationId || item.Effect != OfficeEffect.None,
        Section.Decor => item.Id != OfficeFurniture.WorkstationId && item.Effect == OfficeEffect.None,
        _ => true
    };

    private void SetSection(Section section)
    {
        _section = section;
        _categories = OfficeFurniture.Items.Where(InSection).Select(i => i.Category).Distinct().ToArray();
        _category.Clear();
        _category.AddItem(T("所有分类", "All categories"));
        foreach (var category in _categories) _category.AddItem(OfficeFurniture.CategoryName(category, En));
        _category.Select(0);
        WorkspaceUi.ButtonStyle(_allTab, section == Section.All);
        WorkspaceUi.ButtonStyle(_functionalTab, section == Section.Furniture);
        WorkspaceUi.ButtonStyle(_decorTab, section == Section.Decor);
        RefreshCatalogue();
    }

    private void RefreshCatalogue()
    {
        WorkspaceUi.Clear(_items);
        _catalogueScroll.ScrollVertical = 0;
        var category = _category.Selected > 0 ? _categories[_category.Selected - 1] : null;
        var group = OfficeFurniture.Items.Where(i => InSection(i) && (category == null || i.Category == category)).ToList();
        foreach (var item in group)
        {
            var price = SupporterCosmetics.IsDecoration(item.Id) ? T("支持包装饰", "Supporter décor") : $"¥{item.Price:N0}";
            var button = WorkspaceUi.ActionButton($"{Title(item)}\n{price}", () => Choose(item));
            button.Alignment = HorizontalAlignment.Left; button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            button.Name = "Item_" + item.Id;
            button.Icon = OfficeFurniture.CreateThumbnail(item);
            button.AddThemeConstantOverride("icon_max_width", 42);
            button.AddThemeConstantOverride("h_separation", 10);
            button.TooltipText = Effect(item);
            _items.AddChild(button);
        }
        Choose(group[0]);
    }

    private void Choose(OfficeItem item)
    {
        _chosen = item; _picked = null; _facing = 0;
        SetGhost(item); RefreshControls();
    }

    private void Arrange()
    {
        _chosen = null; _picked = null; _facing = 0;
        SetGhost(null); RefreshControls();
    }

    private void SetGhost(OfficeItem item)
    {
        if (IsInstanceValid(_ghost)) { _ghost.Hide(); _ghost.QueueFree(); }
        _ghost = item == null ? null : OfficeFurniture.CreateModel(item);
        if (_ghost != null) { _world.AddChild(_ghost); _ghost.Hide(); }
        UpdateCursor();
    }

    private static string Effect(OfficeItem item)
    {
        if (item.Id == OfficeFurniture.WorkstationId) return T("一套桌椅和电脑，可供一名员工入座。", "Desk, computer and chair for one employee.");
        if (GameManager.ExhibitHint(item.Id, En) is string hint) return hint;
        if (item.Effect == OfficeEffect.None) return T("纯装饰", "Decorative only");
        string rule = item.Effect switch
        {
            OfficeEffect.Satisfaction => T($"每点加成每月恢复{Employee.MonthlySatisfactionPerOfficePoint}点满意度。\n仅对普通员工生效。", Loc.InlineFormat($"Each point restores {Employee.MonthlySatisfactionPerOfficePoint} staff satisfaction per month, excluding the founder.")),
            OfficeEffect.Recovery => T("每点让空闲员工的每月疲劳恢复量 +1%。", "Each point adds 1% to idle staff’s monthly fatigue recovery."),
            OfficeEffect.Programming => T("每点让稳定性、线上服务产出及员工程序分 +1%。", "Each point adds 1% to stability, online services and staff programming scores."),
            OfficeEffect.Art => T("每点让视觉模块产出及员工美术分 +1%。", "Each point adds 1% to visual work and staff art scores."),
            OfficeEffect.Audio => T("每点让音频模块产出 +1%。", "Each point adds 1% to audio work."),
            OfficeEffect.Design => T("每点让核心玩法和剧情模块产出 +1%。", "Each point adds 1% to gameplay and story work."),
            OfficeEffect.Research => T("每点让 AI 研发效率 +1%，降低词元费用，费用向上取整。", "Each point adds 1% to AI research efficiency. Token cost rounds up."),
            OfficeEffect.Inspiration => T($"每点每月为全公司增加 {ResourceManager.MonthlyInspirationPerOfficePoint} 灵感。", Loc.InlineFormat($"Each point gives the studio {ResourceManager.MonthlyInspirationPerOfficePoint} inspiration per month.")),
            _ => string.Empty
        };
        return OfficeFurniture.EffectName(item.Effect, En) + $" +{item.Points}" + T(" 点", " pts") + "\n" + rule;
    }

    private void RefreshControls(string feedback = null)
    {
        var selected = _picked.HasValue ? RoomManager.PlacedItem(_rooms.FurnitureAt(_picked.Value)?.Id) : _chosen;
        _resources.Text = T($"资金  ¥{_funds.Money:N0}     员工 / 工位  {_staff.Employees.Count}/{_rooms.TotalCapacity}", Loc.InlineFormat($"Funds  ¥{_funds.Money:N0}     Staff / seats  {_staff.Employees.Count}/{_rooms.TotalCapacity}"));
        _selection.Text = selected == null ? T("整理家具", "Arrange furniture") : Title(selected) + " · " + Effect(selected);
        if (selected != null && selected.Effect != OfficeEffect.None)
            _selection.Text += "\n" + T($"当前加成 {_rooms.FurniturePoints(selected.Effect)}/{RoomManager.FurnitureEffectCap} 点", Loc.InlineFormat($"Active bonus {_rooms.FurniturePoints(selected.Effect)}/{RoomManager.FurnitureEffectCap} pts"));
        _turn.Disabled = selected == null;
        _sell.Visible = _picked.HasValue;
        if (_picked.HasValue) _sell.Text = SupporterCosmetics.IsDecoration(selected.Id) ? T("收起装饰", "Remove decoration") : T($"回收　¥{selected.Price / 2:N0}", Loc.InlineFormat($"Sell　¥{selected.Price / 2:N0}"));
        bool occupied = _picked is { } cell && _rooms.DeskOccupied(_rooms.FurnitureAt(cell));
        _sell.Disabled = occupied && !_rooms.CanRemoveFurniture(_rooms.FurnitureAt(_picked.Value));
        if (_sell.Disabled) _sell.Text = T("使用中 · 可搬移", "Occupied · movable");
        _message.Text = feedback ?? (SupporterCosmetics.IsDecoration(_chosen?.Id) ? T("点击空格即可免费摆放。", "Click an empty tile to place at no cost.") : _chosen != null ? T("点空格摆放，每件按标价扣款。", "Click an empty tile to buy and place.") : _picked.HasValue ? T("点击空格搬移，或旋转、回收所选家具。", "Click an empty tile to move, or rotate or sell the selection.") : T("点击地块上的家具进行整理。", "Select a furnished tile to arrange it."));
        foreach (var button in _items.GetChildren().OfType<Button>()) WorkspaceUi.ButtonStyle(button, _chosen != null && button.Name == "Item_" + _chosen.Id);
        WorkspaceUi.ButtonStyle(_manage, _chosen == null);
        UpdateCursor();
    }

    private void Rotate()
    {
        if (_chosen == null && !_picked.HasValue) return;
        _facing = (_facing + 1) & 3;
        if (_picked is { } cell) _rooms.MoveFurniture(cell, cell, _facing);
        UpdateCursor();
    }

    private void Sell()
    {
        if (_picked is not { } cell) return;
        bool cosmetic = SupporterCosmetics.IsDecoration(_rooms.FurnitureAt(cell)?.Id);
        if (!_rooms.SellFurniture(cell)) { RefreshControls(T("请先摆一个空工位安置这名员工。", "Place a spare workstation for this employee first.")); return; }
        Arrange();
        _message.Text = cosmetic ? T("装饰已收起。", "Decoration removed.") : T("已回收，半价返还到资金。", "Sold for half the purchase price.");
    }

    public void HandleShortcuts(InputEvent input)
    {
        if (_contextMenu.Visible && input is InputEventMouseButton { Pressed: true } click && !_contextMenu.GetGlobalRect().HasPoint(click.Position))
        {
            HideContextMenu();
            if (click.ButtonIndex == MouseButton.Left) GetViewport().SetInputAsHandled();
            return;
        }
        if (input is not InputEventKey key) return;
        if (key.Keycode is not (Key.Escape or Key.R or Key.Space)) return;
        GetViewport().SetInputAsHandled();
        if (!key.Pressed || key.Echo) return;
        if (_contextMenu.Visible) { HideContextMenu(); return; }
        if (key.Keycode == Key.Escape) _close();
        if (key.Keycode == Key.R) Rotate();
    }

    private void FloorInput(InputEvent input)
    {
        if (input is InputEventMouse mouse) _floorPointer = mouse.Position;
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Right } right)
        {
            if (right.Pressed) { _rightDown = right.Position; _orbiting = false; }
            else
            {
                if (!_orbiting && _rightDown is { } start && start.DistanceTo(right.Position) < 5 &&
                    FurnitureUnderPointer(right.Position) is { } target) ShowContextMenu(target, right.Position);
                _rightDown = null;
                _orbiting = false;
            }
            UpdateHoverAfterCameraMove();
            return;
        }
        if (_rightDown is { } origin && input is InputEventMouseMotion drag)
        {
            if (!drag.ButtonMask.HasFlag(MouseButtonMask.Right)) { _rightDown = null; _orbiting = false; }
            else if (_orbiting || drag.Position.DistanceTo(origin) >= 5)
            {
                _orbiting = true;
                _game.OrbitOfficeCamera(drag.Relative);
            }
        }
        if (input is InputEventMouseButton { Pressed: true } wheel)
        {
            if (wheel.ButtonIndex == MouseButton.WheelUp) _game.ZoomOfficeCamera(-1);
            if (wheel.ButtonIndex == MouseButton.WheelDown) _game.ZoomOfficeCamera(1);
        }
        UpdateHoverAfterCameraMove();
        if (_orbiting) return;
        if (input is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) return;
        if (input.Device == InputEvent.DeviceIdEmulation && _floorPointer is { } at &&
            _crowdingBadges.Values.Any(b => b.Visible && b.GetRect().HasPoint(at))) return;
        if (_hover is not { } cell) { RefreshControls(T("请选择网格内的地面。", "Choose a tile inside the grid.")); return; }
        var placed = _rooms.FurnitureAt(cell);
        if (_chosen != null)
        {
            if (placed != null) { RefreshControls(T("此格已有家具。点「整理家具」可以搬移。", "Tile occupied. Use Arrange to move its furniture.")); return; }
            var built = _rooms.PlaceFurniture(_chosen.Id, cell, _facing);
            RefreshControls(built ? T($"已放置{Title(_chosen)}。", Loc.InlineFormat($"Placed {Title(_chosen)}.")) : T("资金不足。", "Insufficient funds."));
        }
        else if (placed != null)
        {
            _picked = cell; _facing = placed.Facing; SetGhost(RoomManager.PlacedItem(placed.Id)); RefreshControls();
        }
        else if (_picked is { } from && _rooms.MoveFurniture(from, cell, _facing))
        {
            _picked = cell; RefreshControls(T("已搬移。", "Moved."));
        }
    }

    private Vector2I? PickCell(Vector2 position)
    {
        var first = _rooms.CellCenter(Vector2I.Zero);
        var origin = _camera.ProjectRayOrigin(position);
        var direction = _camera.ProjectRayNormal(position);
        if (Mathf.Abs(direction.Y) < .001f) return null;
        float distance = (first.Y - origin.Y) / direction.Y;
        if (distance < 0) return null;
        var at = origin + direction * distance;
        var cell = new Vector2I(Mathf.FloorToInt(at.X - first.X + .5f), Mathf.FloorToInt(first.Z - at.Z + .5f));
        return _rooms.OnPlot(cell) ? cell : null;
    }

    internal void UpdateHoverAfterCameraMove()
    {
        var cell = !_orbiting && _floorPointer is { } point ? PickCell(point) : null;
        if (_hover != cell) Hover(cell);
        UpdateCrowdingOverlay();
    }

    private void SizeSidebar() => _sidebar.OffsetRight = Mathf.Clamp(_floor.Size.X * .23f, 250, 310);

    private void BuildGrid()
    {
        var grid = _rooms.GridSize;
        var start = _rooms.CellCenter(Vector2I.Zero) + new Vector3(-.5f, .018f, .5f);
        var mesh = new ImmediateMesh();
        var paint = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color("55746b") };
        mesh.SurfaceBegin(Mesh.PrimitiveType.Lines, paint);
        for (int x = 0; x <= grid.X; x++) { mesh.SurfaceAddVertex(start + new Vector3(x, 0, 0)); mesh.SurfaceAddVertex(start + new Vector3(x, 0, -grid.Y)); }
        for (int y = 0; y <= grid.Y; y++) { mesh.SurfaceAddVertex(start + new Vector3(0, 0, -y)); mesh.SurfaceAddVertex(start + new Vector3(grid.X, 0, -y)); }
        mesh.SurfaceEnd();
        _world.AddChild(new MeshInstance3D { Mesh = mesh });
        _cursorPaint = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha };
        _cursor = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(.96f, .012f, .96f) }, MaterialOverride = _cursorPaint, Visible = false };
        _world.AddChild(_cursor);
    }

    private void Hover(Vector2I? cell) { _hover = cell; UpdateCursor(); }

    private void UpdateCursor()
    {
        if (_cursor == null) return;
        bool inMenu = _contextMenu?.Visible == true;
        var target = inMenu ? _contextCell : _hover ?? _picked;
        _cursor.Visible = target.HasValue;
        if (_ghost != null) _ghost.Visible = false;
        if (target is not { } cell) return;
        var center = _rooms.CellCenter(cell);
        var empty = _rooms.FurnitureAt(cell) == null;
        bool valid = inMenu || (_chosen != null ? empty && _funds.Money >= _chosen.Price : _picked.HasValue || !empty);
        _cursor.Position = center + Vector3.Up * .032f;
        _cursorPaint.AlbedoColor = valid ? new Color(.18f,.76f,.50f,.72f) : new Color(.88f,.32f,.20f,.74f);
        if (!inMenu && _ghost != null && empty && _hover.HasValue)
        {
            _ghost.Position = center; _ghost.Rotation = new Vector3(0, _facing * Mathf.Pi / 2, 0); _ghost.Show();
        }
    }
}
