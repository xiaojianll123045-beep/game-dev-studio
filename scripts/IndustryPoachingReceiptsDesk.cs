using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private string PoachingReceiptText(WorldTechPoachingCredit credit, Dictionary<string, string> names)
    {
        string person = _empMgr?.Employees.Find(e => e.Id == credit.EmployeeId)?.Name;
        if (person == null && Industry.PoachedStaff != null) {
            foreach (var staff in Industry.PoachedStaff) {
                if (staff.Person.TryGetProperty("id", out var id) && id.GetInt32() == credit.EmployeeId &&
                    staff.Person.TryGetProperty("name", out var name)) { person = name.GetString(); break; }
            }
        }
        string employee = string.IsNullOrEmpty(person) ? Loc.TrF("industry.poaching.employee", credit.EmployeeId) : Loc.DisplayName(person);
        string gain = credit.Fraction < .0001 ? Loc.Tr("industry.poaching.small_gain") : credit.Fraction > .9999
            ? Loc.Tr("industry.poaching.large_gain") : credit.Fraction.ToString("0.##%");
        return Loc.TrF("industry.poaching.transfer", TargetDate(credit.Month), employee,
            names.GetValueOrDefault(credit.Seller, credit.Seller), names.GetValueOrDefault(credit.Buyer, credit.Buyer),
            TechnologyMarketTitle(credit.TechId), gain);
    }

    private void DrawPoachingReceipts(VBoxContainer parent)
    {
        if (Industry.PoachingResearchCredits is not { Count: > 0 } credits) return;
        var history = credits.Where(c => c.Seller == PlayerTechCompany || c.Buyer == PlayerTechCompany)
            .Reverse().OrderByDescending(c => c.Month).ToArray();
        if (history.Length == 0) return;
        WorkspaceUi.Heading(parent, Loc.Tr("industry.poaching.history"));
        var names = TopologyCompanyNames(out _);
        var detail = WorkspaceUi.Text("");
        detail.Name = "PoachingReceiptDetail";
        if (history.Length > 1) {
            var picker = new OptionButton { Name = "PoachingReceiptPicker", FitToLongestItem = false,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AccessibilityName = Loc.Tr("industry.poaching.history") };
            foreach (var credit in history)
                picker.AddItem(Loc.TrF("industry.poaching.choice", TargetDate(credit.Month), TechnologyMarketTitle(credit.TechId), credit.EmployeeId));
            picker.ItemSelected += index => detail.Text = PoachingReceiptText(history[(int)index], names);
            parent.AddChild(picker);
        }
        detail.Text = PoachingReceiptText(history[0], names);
        parent.AddChild(detail);
    }
}
