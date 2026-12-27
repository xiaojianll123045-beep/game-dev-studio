using Godot;
using System;
using System.Linq;

/// <summary>Edit the saved office layout on a two-dimensional tile grid.</summary>
public partial class OfficeBuildEditor : CanvasLayer
{
    private RoomManager _rooms;
    private ResourceManager _funds;
    private EmployeeManager _staff;
    private Control _floor;
    private PanelContainer _sidebar, _top;
    private VBoxContainer _items;
    private OptionButton _category;
    private Button _allTab, _functionalTab, _decorTab, _manage, _sell, _turn;
    private Label _resources, _selection, _message;
    private OfficeItem _chosen;
    private Vector2I? _picked;
    private int _facing;
    private Button _undo, _boxSelect;
    private Vector2I? _boxStart;
    private OfficePlacement[] _boxed = [];
    private bool _choosingBox;
    private string[] _categories;
    private enum Section { All, Furniture, Decor }
    private Section _section;
    private ScrollContainer _catalogueScroll;
    private GameManager _game;
    private Action _close;
    private static bool En => Loc.CurrentLang != 0;
    private static string T(string zh, string en) => Loc.UiText(zh, en);
    private static string Title(OfficeItem item) => item.Id switch {
        OfficeFurniture.WorkstationId => StoreofficeText.Current.Desk,
        OfficeFurniture.FireExtinguisherId => Loc.Tr("campus_build.item.extinguisher"),
        OfficeFurniture.AccessControlId => Loc.Tr("campus_build.item.access"),
        _ => OfficeFurniture.ExtraRoom(item.Id)?.Name() ?? item.CatalogAsset?.DisplayName ?? StoreofficeText.FurnitureName(item)
    };

    public void Open(RoomManager rooms, ResourceManager funds, EmployeeManager staff, Action close)
    {
        (_rooms, _funds, _staff, _close) = (rooms, funds, staff, close);
        _game = GetParent<GameManager>();
        _floor = new Control { Name = "OfficeBuildFloor" };
        AddChild(_floor);
        _floor.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        AttachWorld();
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
        _resources.AutowrapMode = TextServer.AutowrapMode.Off;
        _resources.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        _resources.ClipText = true;
        _resources.MouseFilter = Control.MouseFilterEnum.Pass;
        _resources.VerticalAlignment = VerticalAlignment.Center;
        bar.AddChild(_resources);
        var help = WorkspaceUi.Text(DisplayServer.IsTouchscreenAvailable()
            ? T("长按家具查看操作", "Hold furniture for options")
            : StoreofficeText.Current.Options, 12, new Color("bcd4ca"));
        help.AutowrapMode = TextServer.AutowrapMode.Off;
        help.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        help.ClipText = true;
        help.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        help.VerticalAlignment = VerticalAlignment.Center;
        help.MouseFilter = Control.MouseFilterEnum.Pass;
        help.TooltipText = help.Text;
        bar.AddChild(help);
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
        _catalogueScroll = new ScrollContainer { FollowFocus = true, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = Control.SizeFlags.ExpandFill };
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
        _turn = Tool(actions, StoreofficeText.Rotate, Rotate);
        _undo = Tool(actions, Loc.Tr("campus_build.action.undo"), () => {
            if (_rooms.UndoOfficeEdit()) Arrange(); else RefreshControls(Loc.Tr("campus.blocked"));
        });
        _boxSelect = Tool(stack, Loc.Tr("office_edit.box_select"), () => {
            Arrange();
            _choosingBox = true;
            RefreshControls();
        });
        _sell = WorkspaceUi.ActionButton("", Sell, caution: true);
        _sell.Name = "SellOfficeItem";
        stack.AddChild(_sell);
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
            button.Icon = SupporterCosmetics.Thumbnail(item.CatalogAsset);
            button.AddThemeConstantOverride("icon_max_width", 42);
            button.AddThemeConstantOverride("h_separation", 10);
            button.TooltipText = Effect(item);
            _items.AddChild(button);
        }
        Arrange();
    }

    private void Choose(OfficeItem item)
    {
        if (OfficeFurniture.ExtraRoom(item.Id) is { } type)
        {
            _game.PlaceStudioFromOffice(type);
            return;
        }
        ClearBox();
        _chosen = item; _picked = null; _facing = 0;
        RefreshControls();
    }

    private void Arrange() => Arrange(null);

    private void Arrange(string feedback)
    {
        ClearBox();
        _chosen = null; _picked = null; _facing = 0;
        RefreshControls(feedback);
    }

    private void ClearBox()
    {
        _choosingBox = false;
        _boxStart = null;
        _boxed = [];
    }

    private static string Effect(OfficeItem item)
    {
        if (OfficeFurniture.ExtraRoom(item.Id) is { } room) return Loc.Tr("indoor_studio.place") + "\n" + BonusRoomData.Data[room].BonusDesc + "\n" + Loc.Tr("indoor_studio.rule");
        if (item.Id == OfficeFurniture.WorkstationId) return StoreofficeText.Current.DeskHint;
        if (GameManager.ExhibitHint(item.Id, En) is string hint) return hint;
        if (item.Effect == OfficeEffect.None) return T("纯装饰", "Decorative only");
        string rule = item.Effect switch
        {
            OfficeEffect.Satisfaction => string.Format(StoreofficeText.Current.SatisfactionRule, Employee.MonthlySatisfactionPerOfficePoint),
            OfficeEffect.Recovery => T("每点让空闲员工的每月疲劳恢复量 +1%。", "Each point adds 1% to idle staff’s monthly fatigue recovery."),
            OfficeEffect.Programming => T("每点让稳定性、线上服务产出及员工程序分 +1%。", "Each point adds 1% to stability, online services and staff programming scores."),
            OfficeEffect.Art => T("每点让视觉模块产出及员工美术分 +1%。", "Each point adds 1% to visual work and staff art scores."),
            OfficeEffect.Audio => T("每点让音频模块产出 +1%。", "Each point adds 1% to audio work."),
            OfficeEffect.Design => T("每点让核心玩法和剧情模块产出 +1%。", "Each point adds 1% to gameplay and story work."),
            OfficeEffect.Research => T("每点使研发效率提高 1%。", "Each point increases research efficiency by 1%."),
            OfficeEffect.Inspiration => T($"每点每月为全公司增加 {ResourceManager.MonthlyInspirationPerOfficePoint} 灵感。", Loc.InlineFormat($"Each point gives the studio {ResourceManager.MonthlyInspirationPerOfficePoint} inspiration per month.")),
            _ => string.Empty
        };
        string effect = item.Effect == OfficeEffect.Satisfaction ? StoreofficeText.Satisfaction : OfficeFurniture.EffectName(item.Effect, En);
        return effect + $" +{item.Points}" + StoreofficeText.Current.Points + "\n" + rule;
    }

    private void RefreshControls(string feedback = null)
    {
        var selected = _picked.HasValue ? RoomManager.PlacedItem(_rooms.FurnitureAt(_picked.Value)?.Id) : _chosen;
        _resources.TooltipText = _resources.Text = Loc.CurrentLangCode switch
        {
            "es_ES" or "es_419" => $"Fondos  ¥{_funds.Money:N0}     Personal / puestos  {_staff.Employees.Count}/{_rooms.TotalCapacity}",
            "ja" => $"資金  ¥{_funds.Money:N0}     社員 / 座席  {_staff.Employees.Count}/{_rooms.TotalCapacity}",
            "ko" => $"자금  ¥{_funds.Money:N0}     직원 / 좌석  {_staff.Employees.Count}/{_rooms.TotalCapacity}",
            _ => T($"资金  ¥{_funds.Money:N0}     员工 / 工位  {_staff.Employees.Count}/{_rooms.TotalCapacity}", Loc.InlineFormat($"Funds  ¥{_funds.Money:N0}     Staff / seats  {_staff.Employees.Count}/{_rooms.TotalCapacity}"))
        };
        _selection.Text = selected == null ? T("整理家具", "Arrange furniture") : Title(selected) + " · " + Effect(selected);
        if (selected != null && selected.Effect != OfficeEffect.None)
            _selection.Text += $"\n{StoreofficeText.Current.ActiveBonus} {_rooms.FurniturePoints(selected.Effect)}/{RoomManager.FurnitureEffectCap}{StoreofficeText.Current.Points}";
        _selection.TooltipText = _selection.Text;
        _turn.Disabled = selected == null || _boxed.Length > 0;
        _undo.Disabled = !_rooms.HasOfficeUndo;
        WorkspaceUi.ButtonStyle(_boxSelect, _choosingBox || _boxed.Length > 0);
        _turn.Text = (selected == null ? "" : Direction(_facing) + " ") + StoreofficeText.Rotate;
        _sell.Visible = _picked.HasValue;
        if (_picked.HasValue && selected != null) _sell.Text = SupporterCosmetics.IsDecoration(selected.Id) ? T("收起装饰", "Remove decoration") : T($"回收　¥{RoomManager.FurnitureResale(_rooms.FurnitureAt(_picked.Value)):N0}", Loc.InlineFormat($"Sell　¥{RoomManager.FurnitureResale(_rooms.FurnitureAt(_picked.Value)):N0}"));
        _sell.Disabled = _picked.HasValue && !_rooms.CanRemoveFurniture(_rooms.FurnitureAt(_picked.Value));
        if (_sell.Disabled) _sell.Text = T("使用中 · 可搬移", "Occupied · movable");
        _message.Text = feedback ?? (SupporterCosmetics.IsDecoration(_chosen?.Id) ? T("点击空格即可免费摆放。", "Click an empty tile to place at no cost.") : _chosen != null ? T("点击地面摆放，绿色可放，红色不可放。", "Click an empty tile to buy and place.") : _picked.HasValue ? T("点击空格搬移，或旋转、回收所选家具。", "Click an empty tile to move, or rotate or sell the selection.") : T("点击地块上的家具进行整理。", "Select a furnished tile to arrange it."));
        if (_choosingBox || _boxed.Length > 0)
        {
            _selection.Text = Loc.Tr("office_edit.box_select");
            _message.Text = feedback ?? Loc.Tr(_choosingBox ? "office_edit.box_corners" : "office_edit.box_move");
            _sell.Visible = _boxed.Length > 0;
            _sell.Disabled = !_rooms.CanSellFurniture(_boxed);
            if (_sell.Visible) _sell.Text = Loc.Tr("campus.remove") + $"　¥{_boxed.Sum(RoomManager.FurnitureResale):N0}";
        }
        _message.TooltipText = _message.Text;
        foreach (var button in _items.GetChildren().OfType<Button>()) WorkspaceUi.ButtonStyle(button, _chosen != null && button.Name == "Item_" + _chosen.Id);
        WorkspaceUi.ButtonStyle(_manage, _chosen == null);
        _defaultHint = _message.Text;
        PreviewFurniture(_hoverCell);
    }

    private static char Direction(int facing) => "↑←↓→"[facing & 3];

    private void Rotate()
    {
        if (_chosen == null && !_picked.HasValue) return;
        int facing = (_facing + 1) & 3;
        if (_picked is { } cell && !_rooms.MoveFurniture(cell, cell, facing))
        {
            RefreshControls(Loc.Tr("campus.blocked"));
            return;
        }
        _facing = facing;
        RefreshControls();
    }

    private void Sell()
    {
        if (_boxed.Length > 0)
        {
            if (_rooms.SellFurniture(_boxed)) Arrange(); else RefreshControls(Loc.Tr("campus.blocked"));
            return;
        }
        if (_picked is not { } cell) return;
        bool cosmetic = SupporterCosmetics.IsDecoration(_rooms.FurnitureAt(cell)?.Id);
        if (!_rooms.SellFurniture(cell)) { RefreshControls(T("请先摆一个空工位安置这名员工。", "Place a spare workstation for this employee first.")); return; }
        Arrange(cosmetic ? T("装饰已收起。", "Decoration removed.") : T("已回收，半价返还到资金。", "Sold for half the purchase price."));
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

    private void UseTile(Vector2I cell)
    {
        if (_choosingBox)
        {
            if (_boxStart is not { } start) _boxStart = cell;
            else
            {
                var min = new Vector2I(Math.Min(start.X, cell.X), Math.Min(start.Y, cell.Y));
                var max = new Vector2I(Math.Max(start.X, cell.X), Math.Max(start.Y, cell.Y));
                _boxed = _rooms.FurnitureIn(new(min, max - min + Vector2I.One));
                _boxStart = min;
                _choosingBox = false;
            }
            RefreshControls();
            return;
        }
        if (PreviewFurniture(cell)) return;
        if (_boxed.Length > 0 && _boxStart is { } anchor)
        {
            if (_rooms.MoveFurniture(_boxed, cell - anchor)) Arrange(); else RefreshControls(Loc.Tr("campus.blocked"));
            return;
        }
        if (_chosen != null)
        {
            bool built = _rooms.PlaceFurniture(_chosen.Id, cell, _facing);
            RefreshControls(built ? Title(_chosen) : Loc.Tr("campus.blocked"));
        }
        else if (_rooms.FurnitureAt(cell) is { } placed)
        {
            _picked = placed.Cell;
            _facing = placed.Facing;
            RefreshControls();
        }
        else if (_picked is { } from)
        {
            bool moved = _rooms.MoveFurniture(from, cell, _facing);
            if (moved) _picked = cell;
            RefreshControls(moved ? null : Loc.Tr("campus.blocked"));
        }
    }

    private void SizeSidebar()
    {
        _sidebar.OffsetRight = Mathf.Clamp(_floor.Size.X * .23f, 250, 310);
        bool compact = _floor.Size.Y < 470;
        foreach (var label in new[] { _selection, _message })
        {
            label.AutowrapMode = compact ? TextServer.AutowrapMode.Off : TextServer.AutowrapMode.WordSmart;
            label.MaxLinesVisible = compact ? 1 : -1;
            label.TextOverrunBehavior = compact ? TextServer.OverrunBehavior.TrimEllipsis : TextServer.OverrunBehavior.NoTrimming;
            label.ClipText = compact;
            label.MouseFilter = Control.MouseFilterEnum.Pass;
        }
    }

    private Vector2I? _hoverCell;
    private string _defaultHint;
}
