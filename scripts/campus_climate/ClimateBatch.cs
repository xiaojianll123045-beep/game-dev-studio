using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private sealed record ClimateOrder(ThermalEquipment Equipment, int Existing)
    {
        internal double Cost => Equipment.Install + Equipment.Purchase;
    }
    private sealed record ClimateBatchRoom(ClimateSpace Room, ClimateOrder[] Orders);
    private static readonly (string Scope, string Group)[] ClimateSlots = [
        ("building", "heat"), ("building", "cool"), ("room", "heat"), ("room", "cool"),
        ("room", "emitter"), ("room", "vent"), ("room", "damper") ];
    private static bool SameClimateFloor(ClimateSpace a, ClimateSpace b) =>
        a.Seat.Floor == b.Seat.Floor && a.PlanLevel == b.PlanLevel;

    private ClimateBatchRoom[] PlanClimateBatch(IEnumerable<ClimateSpace> rooms, Func<ClimateSpace,IEnumerable<ThermalEquipment>> choices, bool managed = false)
    {
        var plantOrders = new HashSet<(int Building,string Group)>();
        var plan = new List<ClimateBatchRoom>();
        foreach (var room in rooms.OrderBy(r => r.Seat.Floor).ThenBy(r => r.PlanLevel).ThenBy(r => r.Seat.Ordinal))
        {
            var orders = new List<ClimateOrder>();
            foreach (var equipment in choices(room))
            {
                if (ClimateRejection(room, equipment, managed, checkFunds: false) != null) continue;
                var old = ActiveClimateAsset(room, equipment.Scope, equipment.Group);
                if (old?.Item == equipment.Id) continue;
                if (equipment.Scope == "building" && !plantOrders.Add((room.Building, equipment.Group))) continue;
                orders.Add(new(equipment, old?.Id ?? 0));
            }
            if (orders.Count != 0) plan.Add(new(room, orders.ToArray()));
        }
        return plan.ToArray();
    }

    private int ApplyClimateBatch(ClimateBatchRoom[] plan, bool managed = false, Action<double> onPayment = null)
    {
        if (!HasIndustryCampaign || ModDecisionReadOnly || (_closingMonth && !managed) || plan.Length == 0) return 0;
        var current = ClimateSpaces(true).Where(s => s.Operating).ToDictionary(s => s.Id);
        int installed = 0;
        foreach (var item in plan)
        {
            if (!current.TryGetValue(item.Room.Id, out var room) || room.Building != item.Room.Building) continue;
            var orders = item.Orders.Select(order => (Order: order, Old: ActiveClimateAsset(room, order.Equipment.Scope, order.Equipment.Group))).ToArray();
            if (orders.Any(x => (x.Old?.Id ?? 0) != x.Order.Existing || ClimateRejection(room, x.Order.Equipment, managed, false) != null)) continue;
            double total = item.Orders.Sum(o => o.Cost);
            int revision = _res.CashbookRevision;
            if (total > 0 && !PayCampus(total)) break;
            double paid = _res.CashbookRevision != revision ? -(double)_res.Cashbook[^1].Amount : 0;
            foreach (var (order, old) in orders)
            {
                if (old != null) old.Retired = GameMonth + 1;
                RecordClimateInstallation(room, order.Equipment, total > 0 ? paid * order.Cost / total : 0);
            }
            onPayment?.Invoke(paid);
            installed++;
        }
        if (installed > 0) CampusChanged();
        return installed;
    }

    private string DescribeClimateBatch(ClimateBatchRoom[] plan, List<ClimateSpace> rooms)
    {
        double monthly = 0;
        bool comfortable = true;
        var affected = new HashSet<int>();
        foreach (var group in plan.GroupBy(t => t.Room.Building))
        {
            var building = rooms.Where(s => s.Building == group.Key).ToArray();
            var installed = ClimateInstalled(group.Key);
            var stopped = StoppedClimateSlots(group.Key);
            bool plant = false;
            foreach (var item in group)
            foreach (var order in item.Orders)
            {
                var eq = order.Equipment;
                plant |= eq.Scope == "building";
                var slot = (eq.Scope == "building" ? 0 : item.Room.Id, eq.Group);
                installed[slot] = eq;
                stopped.Remove(slot);
            }
            var targets = plant ? building.Select(r => r.Id).ToHashSet() : group.Select(t => t.Room.Id).ToHashSet();
            affected.UnionWith(targets);
            var estimate = EstimateClimate(building, targets, installed, GameMonth, stopped);
            monthly += estimate.Monthly;
            comfortable &= estimate.Comfortable;
        }
        if (plan.Length == 0) return H("no_orders");
        double total = plan.Sum(r => r.Orders.Sum(o => o.Cost));
        return HF("batch_total", affected.Count, total) + " · " + HF("estimate", monthly, H(comfortable ? "comfortable" : "uncomfortable"));
    }

    private void ShowClimateBatchConfirmation(ClimateBatchRoom[] plan, List<ClimateSpace> rooms, Action refresh)
    {
        var dialog = new ConfirmationDialog { OkButtonText = Loc.Tr("ui.confirm"), CancelButtonText = Loc.Tr("ui.cancel"), Title = H("batch"), DialogText = DescribeClimateBatch(plan, rooms) };
        dialog.GetOkButton().Disabled = plan.Length == 0;
        dialog.Confirmed += () => { ApplyClimateBatch(plan); refresh(); dialog.QueueFree(); };
        dialog.Canceled += dialog.QueueFree;
        AddChild(dialog);
        dialog.PopupCentered();
    }

    private void AddClimateBatchDesk(VBoxContainer sheet, ClimateSpace selected, List<ClimateSpace> rooms, Action refresh)
    {
        var card = StudioSurfaces.Section(sheet, StudioSurfaces.Ivory, 8);
        var panel = WorkspaceUi.Stack(6);
        panel.Hide();
        card.AddChild(WorkspaceUi.ActionButton(H("batch"), () => panel.Visible = !panel.Visible));
        card.AddChild(panel);
        var selectors = WorkspaceUi.Actions(); panel.AddChild(selectors);
        OptionButton Picker(Container parent)
        {
            var picker = new OptionButton(); StyleBusinessPicker(picker); parent.AddChild(picker); return picker;
        }
        var scope = Picker(selectors);
        foreach (var label in new[] { "this_floor", "this_building", "all_sites" }) scope.AddItem(H(label));
        scope.Select(0);
        var type = Picker(selectors);
        var types = rooms.Select(r => (r.Use, r.Facility)).Distinct().ToArray();
        type.AddItem(H("all_types"));
        foreach (var (use, facility) in types) type.AddItem(CampusFacilityCatalog.RoomName(facility, use));
        type.Select(0);
        var equipment = new List<(OptionButton Picker,ThermalEquipment[] Options)>();
        foreach (var (itemScope, group) in ClimateSlots)
        {
            var row = WorkspaceUi.Actions(); panel.AddChild(row);
            row.AddChild(WorkspaceUi.Text(H(itemScope + "." + group), 13, DeskInk));
            var picker = Picker(row); picker.AddItem(H("leave_unchanged"));
            var options = ThermalData.Equipment.Values.Where(e => e.Scope == itemScope && e.Group == group && WorldTechnology.IsAvailable(e.Tech)).ToArray();
            foreach (var eq in options) picker.AddItem(H("item." + eq.Id));
            picker.Select(0);
            equipment.Add((picker, options));
        }
        var preview = WorkspaceUi.Text(H("no_orders"), 13, DeskMuted); panel.AddChild(preview);
        ClimateBatchRoom[] plan = [];
        var apply = WorkspaceUi.ActionButton(H("apply"), () => {
            int completed = ApplyClimateBatch(plan);
            refresh();
            ShowToast(H("batch"), HF("batch_result", completed), DeskTeal);
        });
        apply.Disabled = true;
        panel.AddChild(apply);
        var managed = Picker(panel);
        managed.AddItem(H("lowest_purchase")); managed.AddItem(H("lowest_lifecycle"));
        managed.Select(HeatBook.ManagedPurchaseLifecycle ? 1 : 0);
        managed.ItemSelected += index => {
            if (ModDecisionReadOnly || _closingMonth) return;
            HeatBook.ManagedPurchaseLifecycle = index == 1; CampusChanged();
        };
        void Preview()
        {
            var choices = equipment.Where(x => x.Picker.Selected > 0).Select(x => x.Options[x.Picker.Selected - 1]).ToArray();
            var targets = rooms.Where(r => (scope.Selected == 2 || (scope.Selected == 1 ? r.Building == selected.Building : SameClimateFloor(selected, r))) &&
                (type.Selected <= 0 || (r.Use,r.Facility) == types[type.Selected - 1]));
            plan = PlanClimateBatch(targets, _ => choices);
            preview.Text = DescribeClimateBatch(plan, rooms);
            apply.Disabled = plan.Length == 0;
        }
        scope.ItemSelected += _ => Preview();
        type.ItemSelected += _ => Preview();
        foreach (var (picker, _) in equipment) picker.ItemSelected += _ => Preview();
    }
}
