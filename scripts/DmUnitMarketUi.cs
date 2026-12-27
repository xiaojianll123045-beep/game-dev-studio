using Godot;
using System;
using System.Linq;

public partial class GameManager
{
    private sealed class UnitMarketView
    {
        public string Region, Country;
    }

    private static string UnitMarketText(string key) => Loc.Tr("dm_units.market." + key);
    private static string UnitNumber(string value) => $"\u2066{value}\u2069";

    private static void UnitSelector(Container row, string key, string[] names, int index, Action<int> select)
    {
        var field = WorkspaceUi.Stack(2);
        field.CustomMinimumSize = new(214, 0);
        row.AddChild(field);
        field.AddChild(WorkspaceUi.Text(UnitMarketText(key), color: WorkspaceUi.Muted));
        var picker = new OptionButton
        {
            Name = "UnitMarket_" + key, FitToLongestItem = false, AccessibilityName = UnitMarketText(key),
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, TooltipText = names[index]
        };
        StyleBusinessPicker(picker);
        foreach (var name in names) picker.AddItem(name);
        picker.Select(index);
        picker.ItemSelected += i => { if (picker.IsInsideTree()) select((int)i); };
        field.AddChild(picker);
    }

    private void DrawUnitMarket(VBoxContainer host, UnitMarketView view, Action redraw)
    {
        static string T(string key) => UnitMarketText(key);
        var regions = EconomicRegionCatalog.ActiveIds.ToArray();
        int region = Math.Max(0, Array.IndexOf(regions, view.Region ?? HomeRegion));
        view.Region = regions[region];
        var countries = EconomicRegionCatalog.Economies(view.Region).ToArray();
        int country = Array.FindIndex(countries, e => e.Code == view.Country);
        view.Country = country < 0 ? null : countries[country].Code;
        var filters = WorkspaceUi.Actions();
        host.AddChild(filters);
        UnitSelector(filters, "region", regions.Select(EconomicRegionCatalog.Label).ToArray(), region, i =>
        {
            view.Region = regions[i];
            view.Country = null;
            redraw();
        });
        var names = countries.Select(e => AtlasTime.Name(e, CalendarYearAt(GameMonth), MonthInYear))
            .Prepend(T("all")).ToArray();
        UnitSelector(filters, "country", names, country + 1, i =>
        {
            view.Country = i == 0 ? null : countries[i - 1].Code;
            redraw();
        });

        var summary = WorkspaceUi.Card(host, rail: WorkspaceUi.Accent);
        string scope = EconomicRegionCatalog.Label(view.Region) + "  ·  " + names[country + 1];
        string Amount(string key, decimal? value) => T(key) + "  " +
            (value.HasValue ? UnitNumber(value.Value.ToString("N0")) : T("missing"));
        void Heading(int? month, string source)
        {
            string date = month is int m && m >= 0 ? UnitNumber($"{CalendarYearAt(m)}-{m % 12 + 1:00}") : T("missing");
            WorkspaceUi.Heading(summary, scope, $"{T("as_of")}  {date}    ·    {T("source")}  {T(source)}");
        }
        bool Visible(Container card, DmUnitCoverage coverage, string key, string partial = "incomplete")
        {
            if (coverage == DmUnitCoverage.Complete) return true;
            string status = coverage switch
            {
                DmUnitCoverage.Unauthorized => "restricted",
                DmUnitCoverage.Partial => partial,
                _ => "missing"
            };
            card.AddChild(WorkspaceUi.Text(T(key) + "  ·  " + T(status), color: WorkspaceUi.Warn));
            return coverage == DmUnitCoverage.Partial;
        }
        void Population(Container card, long? people, long? users, decimal? rate)
        {
            card.AddChild(WorkspaceUi.Text(Amount("users", users) + "    ·    " + Amount("population", people)));
            string label = T("penetration") + "  ";
            if (rate is decimal ratio) MarketBar(card, label + UnitNumber(ratio.ToString("P1")), (double)ratio, 1);
            else card.AddChild(WorkspaceUi.Text(label + T("missing"), color: WorkspaceUi.Muted));
        }

        // Regional household flows have no country allocation. Never use them as country estimates.
        if (country < 0)
        {
            var area = GetDmUnitRegionSnapshot(view.Region) ?? new DmUnitRegionSnapshot(view.Region);
            Heading(area.Month, "region_snapshot");
            if (Visible(summary, area.PopulationCoverage, "population", "partial"))
            {
                if (area.CoveredEconomies is int covered)
                    summary.AddChild(WorkspaceUi.Text(T("covered") + "  " + UnitNumber($"{covered}/{area.TotalEconomies}")));
                Population(summary, area.Population, area.ComputerUsers, area.CoveredPenetration);
            }
            var funds = WorkspaceUi.Card(host);
            if (Visible(funds, area.SavingsCoverage, "hardware"))
            {
                string Money(string key, long? minor) => T(key) + "  " +
                    (minor.HasValue && !string.IsNullOrWhiteSpace(area.Currency)
                        ? UnitNumber($"{minor.Value / 100m:N2} {area.Currency}") : T("missing"));
                funds.AddChild(WorkspaceUi.Text(Money("budget", area.HouseholdBudgetMinor) + "    ·    " +
                    Money("spent", area.HouseholdSpentMinor)));
                WorkspaceUi.Heading(funds, T("hardware"));
                funds.AddChild(WorkspaceUi.Text(Money("opening", area.HardwareSavingsOpeningMinor) + "    ·    " +
                    Money("deposited", area.HardwareSavingsDepositedMinor)));
                funds.AddChild(WorkspaceUi.Text(Money("withdrawn", area.HardwareSavingsSpentMinor) + "    ·    " +
                    Money("closing", area.HardwareSavingsClosingMinor), color: WorkspaceUi.Accent));
            }
            host.AddChild(WorkspaceUi.Text(T("drill"), color: WorkspaceUi.Muted));
            return;
        }

        var snapshot = GetDmUnitCountrySnapshot(view.Country) ?? new DmUnitCountrySnapshot(view.Country);
        Heading(snapshot.Month, "snapshot");
        if (Visible(summary, snapshot.PopulationCoverage, "population"))
        {
            Population(summary, snapshot.Population, snapshot.ComputerUsers,
                snapshot.Population > 0 ? snapshot.ComputerUsers / (decimal?)snapshot.Population : null);
            summary.AddChild(WorkspaceUi.Text(Amount("potential", snapshot.Potential)));
        }
        var sales = WorkspaceUi.Card(host);
        if (Visible(sales, snapshot.MarketCoverage, "sales"))
        {
            sales.AddChild(WorkspaceUi.Title(Amount("paid", snapshot.Purchased), WorkspaceUi.Accent, "section"));
            sales.AddChild(WorkspaceUi.Text(Amount("blocked", snapshot.Blocked) + "    ·    " +
                Amount("stockout", snapshot.Stockout)));
        }
        var savings = WorkspaceUi.Card(host);
        if (snapshot.Reference is { } annual && snapshot.PopulationCoverage != DmUnitCoverage.Unauthorized)
        {
            var card = WorkspaceUi.Card(host);
            string caption = T("reference") + "  ·  " + UnitNumber(annual.Year.ToString());
            if (annual.Estimated) caption += "  ·  " + T("estimated");
            WorkspaceUi.Heading(card, caption);
            Population(card, annual.Population, annual.ComputerUsers,
                annual.Population > 0 ? annual.ComputerUsers / (decimal)annual.Population : null);
        }
        if (!Visible(savings, snapshot.SpendingCoverage, "savings")) return;
        var bands = snapshot.SpendingBands?.OrderBy(b => b.LowerMinor).ToArray();
        if (bands == null || bands.Length == 0 || string.IsNullOrWhiteSpace(snapshot.Currency))
        {
            WorkspaceUi.Heading(savings, T("savings"), T("missing"));
            return;
        }
        decimal total = bands.Sum(b => (decimal)b.Count);
        WorkspaceUi.Heading(savings, T("savings") + "  ·  " + UnitNumber(snapshot.Currency) + "    ·    " + Amount("households", total), T("hint"));
        foreach (var band in bands)
        {
            decimal low = (decimal)band.LowerMinor / 100m;
            string range = band.UpperExclusiveMinor is long upper
                ? UnitNumber($"{low:N2} – {(upper - 1m) / 100m:N2}")
                : UnitNumber($"≥ {low:N2}");
            string label = range + "    ·    " + Amount("households", band.Count);
            if (total > 0)
                MarketBar(savings, label + "  " + UnitNumber($"{band.Count / total:P1}"), band.Count, (double)total);
            else savings.AddChild(WorkspaceUi.Text(label));
        }
    }
}
