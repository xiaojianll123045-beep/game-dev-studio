using Godot;
using System;
using System.Linq;
using System.Collections.Generic;

public partial class GameManager
{
    private static string U06Text(string key) => Loc.Tr("r2.u06." + key);

    // Each form owns its draft. Editing a field only refreshes its quote.
    private sealed class U06Form
    {
        internal readonly VBoxContainer Box;
        private event Action Changed;
        internal U06Form(Container parent, string title)
        {
            Box = WorkspaceUi.Stack(); parent.AddChild(Box);
            WorkspaceUi.Heading(Box, title);
        }
        internal void Update() => Changed?.Invoke();
        private void Field(string title, Control control)
        {
            var row = WorkspaceUi.Actions(); Box.AddChild(row);
            var label = WorkspaceUi.Text(title); label.AutowrapMode = TextServer.AutowrapMode.Off;
            row.AddChild(label); row.AddChild(control);
            control.AccessibilityName = title;
        }
        internal SpinBox Number(string title, double value, double min, double max, double step = 1)
        {
            var field = new SpinBox { MinValue = min, MaxValue = max, Step = step, Value = value, UpdateOnTextChanged = true };
            StyleBusinessNumber(field); Field(title, field); field.ValueChanged += _ => Update(); return field;
        }
        internal OptionButton Pick(string title, IEnumerable<string> names, int selected = 0)
        {
            var field = HardwareEngineeringPicker(); foreach (var name in names) field.AddItem(name);
            if (field.ItemCount > 0) field.Select(selected);
            Field(title, field); field.ItemSelected += _ => Update(); return field;
        }
        internal CheckButton Toggle(string title, bool value)
        {
            var field = new CheckButton { Text = title, ButtonPressed = value }; Box.AddChild(field);
            field.Toggled += _ => Update(); return field;
        }
        internal void Offer(string title, Func<(string Detail, string Reason)> preview, Func<bool> execute, Action refresh)
        {
            var label = WorkspaceUi.Text(""); Box.AddChild(label);
            var button = WorkspaceUi.ActionButton(title, () => {
                if (string.IsNullOrEmpty(preview().Reason) && execute()) refresh();
                else { Update(); if (string.IsNullOrEmpty(preview().Reason)) label.Text = Loc.Tr("industry.gov.unavailable"); }
            });
            Box.AddChild(button);
            void Show() {
                var quote = preview(); button.Disabled = !string.IsNullOrEmpty(quote.Reason);
                label.Text = string.Join("\n", new[]{quote.Detail, quote.Reason}.Where(s => !string.IsNullOrEmpty(s)));
                label.Visible = label.Text.Length > 0;
            }
            Changed += Show; Show();
        }
    }

    private static string U06Cash(double value) => $"¥{value:N2}";
    private static string U06Count(long count) => Loc.TrF("industry.hardware.units", count);
    private static string U06Months(int count) => $"{count} {Loc.Tr("devmenu.months_unit")}";
    private static string U06Fixed => U06Text("fixed");

    private void U06CutPrice(VBoxContainer card, IndustryHardwareProduct model)
    {
        var form = new U06Form(card, EngineeringLabel("降级款独立售价", "Cut-down retail price"));
        var field = form.Number(Loc.Tr("ui.price"), Math.Ceiling(EffectiveHardwareCutPrice(model) * 100) / 100, 1, HardwareRetailPriceMaximum, .01);
        field.Name = "CutRetailPrice"; field.Prefix = "¥";
        form.Offer(Loc.Tr("set.apply"), () => {
            var q = PreviewHardwareCutPrice(model.Id, field.Value);
            return ($"{U06Text("floor")} {U06Cash(Math.Ceiling(q.Floor * 100) / 100)} · {Loc.Tr("ui.price")} {U06Cash(EffectiveHardwareCutPrice(model))}", q.Reason);
        }, () => SetHardwareCutPrice(model.Id, field.Value), form.Update);
    }

    private void U06Peripheral(Container panel, Action refresh)
    {
        var form = new U06Form(panel, U06Text("compat"));
        var models = Hardware.Products.Where(p => PreviewPeripheralCompatibility(p.Id).Allowed).ToArray();
        var choice = form.Pick(Loc.Tr("industry.hardware.select.model"), models.Select(p => p.Name).Prepend(Loc.Tr("ui.public")),
            Array.FindIndex(models, p => p.Id == Hardware.Draft.F13PeripheralTarget) + 1);
        int Target() => choice.Selected == 0 ? 0 : models[choice.Selected - 1].Id;
        form.Offer(Loc.Tr("set.apply"), () => {
            string id = "hw/" + Target();
            var active = Empire.Markets.Values.SelectMany(area => area.Models).Where(row => Target() == 0 || row.Key == id || row.Key == EngineeringCutId(id)).Sum(row => row.Value.Owned);
            return (U06Text("installed") + " · " + U06Count((long)Math.Round(active)), PreviewPeripheralCompatibility(Target()).Reason);
        }, () => SetPeripheralCompatibility(Target()), refresh);
    }

    private void U06Components(Container panel, IndustryHardwareProduct model, Action refresh)
    {
        var parts = model.F13Components;
        var form = new U06Form(panel, model.Name + " · " + HardwareText("buffer"));
        string Memory(bool memory) => memory ? Loc.Tr("computer.part.ram") : HardwareText("medium");
        foreach (bool memory in new[]{true,false}) {
            int stock = parts.Stock(memory);
            int ordered = memory ? parts.MemoryOrdered : parts.MediaOrdered;
            form.Box.AddChild(WorkspaceUi.Text($"{Memory(memory)} · {U06Count(stock)} · {U06Text("shortage")} {Math.Max(0, parts.Desired - stock):N0}\n" +
                $"{U06Text("arrivals")} {(memory ? parts.MemoryArrived : parts.MediaArrived):N0} / {(memory ? parts.MemoryContractArrived : parts.MediaContractArrived):N0}" +
                (ordered > 0 ? $" · {EngineeringDate(parts.Due)} → {U06Count(ordered)}" : "")));
        }
        foreach (var c in parts.Contracts) form.Box.AddChild(WorkspaceUi.Text($"{Memory(c.Memory)} · {U06Count(c.Monthly)} · {EngineeringDate(c.NextDelivery)} · {U06Months(c.RemainingMonths)}"));
        var months = form.Number(HardwareText("buffer"), parts.TargetMonths, 1, 3);
        var auto = form.Toggle(Loc.Tr("world_economy.division.automatic"), parts.AutoReplenish);
        form.Offer(Loc.Tr("set.apply"), () => (U06Months((int)months.Value), PreviewHardwareComponentBuffer(model.Id,(int)months.Value).Reason),
            () => SetHardwareComponentBuffer(model.Id,(int)months.Value) && SetHardwareComponentAutomation(model.Id,auto.ButtonPressed), refresh);
        var kind = form.Pick(HardwareText("medium"), new[]{Memory(true),Memory(false)});
        var units = form.Number(Loc.Tr("economy_finance.units"), 1, 1, int.MaxValue);
        form.Offer(U06Text("sign"), () => {
            var q = PreviewHardwareComponentContract(model.Id,kind.Selected == 0,(int)units.Value);
            return ($"{U06Cash(q.Cost)} · {EngineeringDate(q.Start)} · {U06Months(q.Months)}", q.Reason);
        }, () => SignHardwareComponentContract(model.Id, kind.Selected == 0, (int)units.Value), refresh);
        var sources = Hardware.Products.Where(p => p.Id != model.Id).ToArray();
        if (sources.Length == 0) return;
        var source = form.Pick(U06Text("transfer"), sources.Select(p => p.Name));
        form.Offer(U06Text("transfer"), () => {
            var q = PreviewHardwareComponentTransfer(sources[source.Selected].Id,model.Id,kind.Selected == 0,(int)units.Value);
            return ($"{sources[source.Selected].Name} → {model.Name} · {Loc.Tr("ui.available")} {U06Count(q.Available)}",q.Reason);
        }, () => TransferHardwareComponents(sources[source.Selected].Id,model.Id,kind.Selected == 0,(int)units.Value),refresh);
    }
}
