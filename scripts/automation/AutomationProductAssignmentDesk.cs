using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string CrewText(string zh, string en, string ar) => Loc.CurrentLangCode == "ar" ? ar : Loc.UiText(zh, en);

    private void BuildProductAssignmentDesk(Container parent)
    {
        var fold = AutomationFold(parent, "details");
        fold.Name = "U07ProductFold";
        void Refresh()
        {
            WorkspaceUi.Clear(fold);
            var demands = ProductCrewDemands().ToArray();
            if (demands.Length == 0) return;
            WorkspaceUi.Heading(fold, CrewText("非游戏项目派工", "Product assignments", "تعيينات مشاريع المنتجات"));
            foreach (var demand in demands)
            {
                var crew = _empMgr.Employees.Where(e => ProductAssignment(e) == demand.Id)
                    .Select(e => Automation.ProductPins.ContainsKey(e.Id)
                        ? $"{e.Name} · {CrewText("玩家指定", "Manually assigned", "مُعيّن يدويًا")}"
                        : e.Name).ToArray();
                if (crew.Length > 0) fold.AddChild(WorkspaceUi.Text($"{demand.Name} · {string.Join(", ", crew)}"));
            }
            var row = WorkspaceUi.Actions();
            fold.AddChild(row);
            var people = new OptionButton { AccessibilityName = CrewText("员工", "Employee", "الموظف") };
            var project = new OptionButton { AccessibilityName = CrewText("项目", "Project", "المشروع") };
            var candidates = _empMgr.Employees.Where(e => (CanJoinProductCrew(e) || e.IsFounder && Automation.ProductPins.ContainsKey(e.Id)) && !Automation.Pins.ContainsKey(e.Id))
                .OrderBy(e => e.Id).ToArray();
            foreach (var demand in demands) U07StaffingDesk(fold, demand, candidates, () => Callable.From(Refresh).CallDeferred());
            foreach (var employee in candidates) people.AddItem(employee.Name);
            row.AddChild(people);
            project.AddItem(CrewText("取消手动指定", "Clear manual assignment", "إلغاء التعيين اليدوي"));
            foreach (var demand in demands) project.AddItem(demand.Name);
            row.AddChild(project);
            void Fill()
            {
                if (people.Selected < 0) return;
                var employee = candidates[people.Selected];
                int selection = Array.FindIndex(demands, d => d.Id == Automation.ProductPins.GetValueOrDefault(employee.Id));
                for (int i = 0; i < demands.Length; i++) project.SetItemDisabled(i + 1,
                    PreviewProductPin(employee, demands[i].Id) != null && i != selection);
                project.Select(selection + 1);
            }
            people.ItemSelected += _ => Fill();
            Fill();
            var pinPreview = WorkspaceUi.Text("");
            fold.AddChild(pinPreview);
            var pin = BusinessButton(fold, Loc.Tr("ui.confirm"), null);
            string SelectedId() => project.Selected <= 0 ? null : demands[project.Selected - 1].Id;
            void PreviewPin()
            {
                var person = people.Selected >= 0 ? candidates[people.Selected] : null;
                string block = PreviewProductPin(person, SelectedId());
                pin.Disabled = block != null;
                pinPreview.Text = block ?? $"{person?.DisplayName} · {project.GetItemText(project.Selected)} · ¥0";
            }
            people.ItemSelected += _ => PreviewPin();
            project.ItemSelected += _ => PreviewPin();
            PreviewPin();
            pin.Pressed += () =>
            {
                if (people.Selected < 0) return;
                PinProductCrew(candidates[people.Selected], SelectedId());
                Callable.From(Refresh).CallDeferred();
            };
        }
        fold.VisibilityChanged += () => { if (fold.Visible) Refresh(); };
        if (fold.Visible) Refresh();
    }

    private void BuildHardwareResearchProjects(Container parent, Action refresh)
    {
        var card = WorkspaceUi.Card(parent);
        WorkspaceUi.Heading(card, CrewText("硬件研发", "Hardware research", "أبحاث العتاد"));
        var input = new LineEdit { MaxLength = 60, PlaceholderText = CrewText("项目名称", "Project name", "اسم المشروع") };
        card.AddChild(input);
        var ownChips = HardwareDevelopment.Chips.Where(p => p.Spec.OwnerId == PlayerTechCompany).ToArray();
        U06ChipPlan(card,input,refresh);
        U06IpMarket(card,refresh);
        U06SystemSource(card,input,refresh);
        var status = WorkspaceUi.Text(""); card.AddChild(status);
        void Rejected() => status.Text = Loc.Tr("industry.gov.unavailable");
        foreach (var published in ownChips.Where(p => p.PublishedMonth.HasValue)) U06ChipSales(card,published,refresh);
        foreach (var chip in ownChips.Where(p => !p.PublishedMonth.HasValue))
        {
            card.AddChild(WorkspaceUi.Text($"{chip.Spec.Name} · {chip.DesignPersonYears - chip.RemainingPersonYears:0.00} / {chip.DesignPersonYears:0.00}"));
            if (chip.RemainingPersonYears <= 0 && !chip.TapeoutDueMonth.HasValue)
                U06Tapeout(card,chip,refresh);
            else if (chip.TapeoutDueMonth is int due) card.AddChild(WorkspaceUi.Text(EngineeringDate(due)));
        }
        foreach (var board in HardwareDevelopment.Systems.Where(p => p.OwnerId == PlayerTechCompany && !p.ProductId.HasValue))
        {
            card.AddChild(WorkspaceUi.Text($"{board.Name} · {board.WorkDone:0.00} / {board.WorkDone + board.RemainingPersonYears:0.00}"));
            if (board.RemainingPersonYears <= 0)
                card.AddChild(WorkspaceUi.ActionButton(CrewText("投产整机", "Commission system", "إطلاق تصنيع النظام"), () =>
                { if (TryPublishHardwareSystem(board)) refresh(); else Rejected(); }));
        }
    }
}
