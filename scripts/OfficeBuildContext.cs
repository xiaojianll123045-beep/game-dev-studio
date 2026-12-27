using Godot;
using System.Linq;

public partial class OfficeBuildEditor
{
    private PanelContainer _contextMenu;
    private Button _copyAction, _deleteAction, _useAction, _employeeAction;
    private Vector2I _contextCell;
    private Button _computerAction, _assignAction, _moveComputerAction, _equipEmptyAction;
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
        _computerAction=WorkspaceUi.ActionButton(Loc.Tr("computer.title"),()=>{
            HideContextMenu();
            _game.OpenComputerContext(_floor, _rooms.DeskSocket(_contextCell), 1, _floor.GetViewport().GetMousePosition(), _close);
        });
        actions.AddChild(_computerAction);
        _assignAction = WorkspaceUi.ActionButton(Loc.Tr("workplace.action.assign_seat"), () => {
            if (_rooms.FurnitureAt(_contextCell) is not { Seat: > 0 } desk) return;
            HideContextMenu();
            _game.OpenOfficeSeatAssignment(_floor, new(1, 0, desk.Seat));
        });
        _moveComputerAction = WorkspaceUi.ActionButton(Loc.Tr("office_edit.move_computer"), () => {
            if (_rooms.FurnitureAt(_contextCell) is not { Seat: > 0 } desk) return;
            HideContextMenu();
            _game.OpenOfficeComputerMove(_floor, new(1, 0, desk.Seat));
        });
        _equipEmptyAction = WorkspaceUi.ActionButton(Loc.Tr("office_edit.equip_empty"), () => {
            HideContextMenu();
            _game.QuoteOfficeEmptyComputers(_floor, 1);
        });
        actions.AddChild(_assignAction);
        actions.AddChild(_moveComputerAction);
        actions.AddChild(_equipEmptyAction);
        actions.AddChild(_copyAction);
        actions.AddChild(WorkspaceUi.ActionButton(T("旋转", "Rotate"), () => {
            if (SelectContextFurniture()) Rotate();
        }));
        _deleteAction = WorkspaceUi.ActionButton(T("删除", "Delete"), () => {
            if (SelectContextFurniture()) Sell();
        }, caution: true);
        actions.AddChild(_deleteAction);
        _contextMenu.Hide();

        _employeeAction = WorkspaceUi.ActionButton(Loc.Tr("desk.nav_employees"), () => {
            if (Occupant(_contextCell) is not { } employee) return;
            _close();
            _game.OnCharacterClicked(employee);
        });
        _employeeAction.Name = "ManageOccupant";
        actions.AddChild(_employeeAction);
        _useAction = WorkspaceUi.ActionButton("", () => {
            var id = _rooms.FurnitureAt(_contextCell)?.Id;
            _close();
            _game.UseOfficeExhibit(id);
        });
        actions.AddChild(_useAction);
    }

    private Employee Occupant(Vector2I cell) => _rooms.FurnitureAt(cell)?.EmployeeId is int id
        ? _staff.Employees.Find(e => e.Id == id) : null;

    private void ShowContextMenu(Vector2I cell, Vector2 pointer)
    {
        var placed = _rooms.FurnitureAt(cell);
        if (placed == null) return;
        _contextCell = cell;
        string seat = _rooms.DeskSocket(cell);
        _computerAction.Visible = seat != null;
        _assignAction.Visible = placed.Seat > 0;
        _moveComputerAction.Visible = seat != null && _game.CurrentComputer(seat) is { Owner: null };
        _equipEmptyAction.Visible = seat != null;
        _equipEmptyAction.Disabled = seat != null && _game.WorkplaceEmptyComputerSockets(1).Length == 0;
        _copyAction.Disabled = OfficeFurniture.Find(placed.Id) == null;
        _deleteAction.Disabled = !_rooms.CanRemoveFurniture(placed);
        _deleteAction.TooltipText = _deleteAction.Disabled ? T("先摆一个空工位安置这名员工。", "Place a spare workstation for this employee first.") :
            T($"删除并回收 ¥{RoomManager.FurnitureResale(placed):N0}。", Loc.InlineFormat($"Remove for ¥{RoomManager.FurnitureResale(placed):N0}."));
        if(placed.Seat>0 && _game.HasInstalledComputer(_rooms.DeskSocket(cell))) _deleteAction.TooltipText=Loc.Tr("computer.removefirst");
        _employeeAction.Visible = Occupant(cell) != null;
        string action = OfficeFurniture.Find(placed.Id) == null ? null : _game.ExhibitAction(placed.Id);
        _useAction.Visible = action != null;
        _useAction.Text = action ?? "";
        _contextMenu.Show();
        _contextMenu.ResetSize();
        _contextMenu.Position = FitOverlay(pointer + new Vector2(-3, 3) - _contextMenu.Size, _contextMenu.Size);
    }

    private void HideContextMenu()
    {
        _contextMenu.Hide();
    }

    private bool SelectContextFurniture()
    {
        HideContextMenu();
        if (_rooms.FurnitureAt(_contextCell) is not { } placed) return false;
        ClearBox();
        _chosen = null;
        _picked = placed.Cell;
        _facing = placed.Facing;
        RefreshControls();
        return true;
    }

    private Vector2 FitOverlay(Vector2 at, Vector2 size) => at.Clamp(Vector2.Zero, (_floor.Size - size).Max(Vector2.Zero));

    private void RefreshLayoutTools()
    {
        HideContextMenu();
        _game.RefreshPlacedFurniture();
        PreviewFurniture(_hoverCell);
    }

    private string WorldTip(Vector2I cell)
    {
        var placement = _rooms.FurnitureAt(cell);
        var item = RoomManager.PlacedItem(placement?.Id);
        var employee = Occupant(cell);
        var floorCovering = _rooms.FloorCoveringAt(cell);
        string title = item == null ? "·" : Title(item);
        if (floorCovering != null && placement != floorCovering) title += " · " + Title(RoomManager.PlacedItem(floorCovering.Id));
        if(placement?.Seat>0) title += " · " + Loc.Tr(_game.ComputerAtWorkstation(_rooms.DeskSocket(cell))!=null ? "computer.installed" : "computer.vacant");
        string name = employee == null ? "" : GameManager.TalentRosterName(employee);
        string tip = $"{title}\n{name}".TrimEnd();
        if (_rooms.CrowdedDesks().Any(entry => entry.Key == cell))
            tip += "\n" + T($"工位太密集：普通员工每月额外损失{RoomManager.CrowdedDeskMonthlyLoss}点满意度。",
                Loc.InlineFormat($"Crowded workstation: staff lose {RoomManager.CrowdedDeskMonthlyLoss} extra satisfaction per month."));
        int index = employee == null ? -1 : _staff.Employees.IndexOf(employee);
        if (employee != null && EmployeePortraitMods.Caption(employee, index) is string caption) tip += "\n" + caption;
        return tip;
    }

    public override void _ExitTree()
    {
        DetachWorld();
        if (IsInstanceValid(_rooms)) _rooms.LayoutChanged -= RefreshLayoutTools;
    }
}
