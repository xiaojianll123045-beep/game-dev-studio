using Godot;
using System;

public partial class GameManager
{
    private Action AddDmUnitFirmUi(VBoxContainer overview, bool isPlayer, AIStudio studio)
    {
        const string prefix = "dm_units.firm.";
        string TextFor(string key) => Loc.Tr(prefix + key);
        string Date(int? month) => month is int m && m >= 0 && m < int.MaxValue
            ? UnitNumber($"{_calendar.YearAt(m):D4}/{m % 12 + 1:D2}") : TextFor("missing");

        var header = new HBoxContainer { Name = "DmUnitFirmHeader" };
        overview.AddChild(header);
        var toggle = new Button
        {
            Name = "DmUnitFirmToggle", ToggleMode = true, ClipText = true,
            Alignment = HorizontalAlignment.Left, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 2
        };
        WorkspaceUi.ButtonStyle(toggle);
        header.AddChild(toggle);
        var status = WorkspaceUi.Text("", 14);
        status.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        status.VerticalAlignment = VerticalAlignment.Center;
        status.HorizontalAlignment = HorizontalAlignment.Right;
        header.AddChild(status);

        var report = WorkspaceUi.Card(overview, WorkspaceUi.Paper, DeskTeal);
        var surface = report.GetParent<PanelContainer>();
        surface.Name = "DmUnitFirmReport";
        surface.Visible = false;
        var period = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        report.AddChild(period);
        var amounts = new BoxContainer();
        report.AddChild(amounts);
        amounts.Resized += () => amounts.Vertical = amounts.Size.X < 560;

        Label Metric(string key)
        {
            var tile = WorkspaceUi.Stack(2);
            tile.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            amounts.AddChild(tile);
            tile.AddChild(WorkspaceUi.Text(TextFor(key), 13, WorkspaceUi.Muted));
            var value = WorkspaceUi.Text("", 17);
            tile.AddChild(value);
            return value;
        }
        var revenue = Metric("revenue");
        var profit = Metric("profit");
        var flow = Metric("flow");
        report.AddChild(new HSeparator());
        var dates = WorkspaceUi.Text("", 14);
        report.AddChild(dates);

        void Refresh()
        {
            string id = isPlayer ? TechAvailabilityState.PlayerCompanyId : IndustryReplay.StudioKey(studio.Name);
            var snapshot = isPlayer ? GetDmUnitCompanySnapshot()
                : string.IsNullOrWhiteSpace(id) || id == TechAvailabilityState.PlayerCompanyId
                    ? null : GetDmUnitCompanySnapshot(id);
            if (snapshot is not { } row || row.CompanyId != id)
            {
                // Revoke any previously displayed report, including hidden text.
                toggle.SetPressedNoSignal(false);
                toggle.Disabled = true;
                toggle.Text = TextFor("title");
                surface.Visible = false;
                period.Text = revenue.Text = profit.Text = flow.Text = dates.Text = "";
                status.Text = TextFor(isPlayer ? "missing" : "private");
                Theme.ApplyLabel(status, 14, WorkspaceUi.Muted);
                return;
            }

            toggle.Disabled = false;
            surface.Visible = toggle.ButtonPressed;
            toggle.Text = (surface.Visible ? "−  " : "+  ") + TextFor("title");
            var (key, ink) = row.Risk switch
            {
                DmUnitRisk.Safe => ("safe", DeskTeal),
                DmUnitRisk.Warning => ("warning", WorkspaceUi.Warn),
                DmUnitRisk.Exhausted => ("exhausted", WorkspaceUi.Warn),
                DmUnitRisk.Defaulted => ("defaulted", WorkspaceUi.Warn),
                _ => ("missing", WorkspaceUi.Muted)
            };
            status.Text = $"{Date(row.Month)}  ·  {TextFor(key)}";
            Theme.ApplyLabel(status, 14, ink);
            period.Text = Loc.TrF(prefix + "period", Date(row.Month));
            if (!string.IsNullOrWhiteSpace(row.Currency)) period.Text += "  ·  " + UnitNumber(row.Currency);
            void Amount(Label label, long? minor)
            {
                label.Text = minor is long value
                    ? UnitNumber($"{value / 100m:#,##0.00;−#,##0.00;0.00}") : TextFor("missing");
                Theme.ApplyLabel(label, 17, minor is null ? WorkspaceUi.Muted : minor < 0 ? WorkspaceUi.Warn : WorkspaceUi.Ink);
            }
            Amount(revenue, row.RevenueMinor);
            Amount(profit, row.ProfitMinor);
            Amount(flow, row.NetCashFlowMinor);
            bool noDebt = row.DebtCoverage == DmUnitCoverage.Complete && row.HasUpcomingDebt == false;
            bool bankOrBondOnly = row.DebtCoverage == DmUnitCoverage.Partial ||
                (!noDebt && row.NextDueMonth == null && row.NextBankOrBondDueMonth.HasValue);
            string dueLabel = TextFor(bankOrBondOnly ? "due_partial" : "due");
            string due = noDebt ? TextFor("none") : Date(row.NextDueMonth ?? row.NextBankOrBondDueMonth);
            dates.Text = $"{dueLabel}   {due}\n{TextFor("runway")}   {Date(row.RunwayMonth)}";
        }

        toggle.TooltipText = TextFor("title");
        toggle.Toggled += _ => Refresh();
        IndustryMonthPresentation += Refresh;
        overview.TreeExiting += () => IndustryMonthPresentation -= Refresh;
        return Refresh;
    }
}
