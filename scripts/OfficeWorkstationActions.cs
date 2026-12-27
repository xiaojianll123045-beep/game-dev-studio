using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    internal void OpenOfficeSeatAssignment(Control parent, WorkplaceSeat seat)
    {
        if (_workplace == null || !_workSeats.TryGetValue(seat, out var location)) return;
        var candidates = _empMgr.Employees.Where(e => _workplace.People.TryGetValue(e.Id, out var work) &&
            CanAssignFixedWorkplace(work, e.Id, seat, location.Campus)).ToArray();
        OpenOfficeSelection(parent, "workplace.action.assign_seat", candidates.Select(TalentRosterName).ToArray(), index =>
            AssignFixedWorkplace(candidates[index], seat));
    }

    internal void OpenOfficeComputerMove(Control parent, WorkplaceSeat seat)
    {
        string source = WorkplaceSocket(seat);
        var candidates = _workSeats.Keys.Where(target => target != seat && CanMoveWorkplaceComputer(source, WorkplaceSocket(target)) &&
            WorkplaceAutoEquip(new ComputerSeat(WorkplaceSocket(target), 0, "office", null))).ToArray();
        OpenOfficeSelection(parent, "office_edit.move_computer", candidates.Select(target => {
            string location = target.Floor < 0 ? Loc.TrF("campus_presets.parcel", -target.Floor) : Loc.TrF("insurance.site.floor", target.Floor);
            return $"{location} · {target.Room}/{target.Number}";
        }).ToArray(), index => WorkplaceMoveComputer(seat, candidates[index]));
    }

    internal void QuoteOfficeEmptyComputers(Control parent, int floor)
    {
        var targets = WorkplaceEmptyComputerSockets(floor);
        if (targets.Length == 0 || _computers == null) return;
        var order = BestComputerOrder(targets, SeatRole(targets[0]), double.MaxValue, eligible: o => o.Source is "assembly" or "retail" or "used" or "refurb");
        if (order == null) { OfficeActionFailure(parent); return; }
        var dialog = new ConfirmationDialog { Title = Loc.Tr("office_edit.equip_empty"),
            DialogText = targets.Length + " × " + ComputerModelLabel(PC.Model(order.Offer.Build.Model)) + "\n" + Loc.TrF("campus_build.quote", order.Cash),
            OkButtonText = Loc.Tr("ui.confirm"), CancelButtonText = Loc.Tr("ui.cancel") };
        int month = GameMonth;
        string signature = ComputerSignature(order, month);
        parent.AddChild(dialog);
        dialog.Confirmed += () => {
            dialog.QueueFree();
            if (month != GameMonth || !WorkplaceEmptyComputerSockets(floor).SequenceEqual(targets, StringComparer.Ordinal) ||
                PlanComputers(targets, order.Offer, double.MaxValue) is not { } current || ComputerSignature(current, month) != signature ||
                !CommitComputers(current)) { OfficeActionFailure(parent); return; }
            WorkplaceInventoryChanged();
        };
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered();
    }

    private static void OpenOfficeSelection(Control parent, string title, string[] entries, Func<int, bool> apply)
    {
        if (entries.Length == 0) { OfficeActionFailure(parent); return; }
        var dialog = new ConfirmationDialog { Title = Loc.Tr(title), OkButtonText = Loc.Tr("ui.confirm"), CancelButtonText = Loc.Tr("ui.cancel") };
        var choices = new OptionButton();
        Theme.StyleOptionButton(choices);
        foreach (string entry in entries) choices.AddItem(entry);
        choices.Select(0);
        dialog.AddChild(choices);
        parent.AddChild(dialog);
        dialog.Confirmed += () => {
            dialog.QueueFree();
            if (!apply(choices.Selected)) OfficeActionFailure(parent);
        };
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered();
    }

    private static void OfficeActionFailure(Control parent)
    {
        var dialog = new AcceptDialog { DialogText = Loc.Tr("campus.blocked"), OkButtonText = Loc.Tr("ui.confirm") };
        parent.AddChild(dialog);
        dialog.Confirmed += dialog.QueueFree;
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered();
    }
}
