using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private int _comparisonSort;
    private bool _comparisonAscending = true;

    private sealed record ComparisonCell(double? Value, string Text);
    private sealed record ComparisonFirm(string Name, ComparisonCell[] Cells);
    private static string CompareText(string key, params object[] args) => CompetitionText("compare." + key, args);

    private double? SettledPlatformShare(IndustryRivalFirm firm, int month)
    {
        // MarketShare is the equal-weight platform demand share, before order fulfilment.
        // Only a participating platform SKU can distinguish an observed zero from an empty market book.
        var receipt = firm.Manufacturing?.RecentRetail.LastOrDefault(r => r.Month == month);
        bool platform = receipt?.Products.Any(p => {
            var board = firm.Manufacturing.Models.FirstOrDefault(m => m.Id == p.Model)?.Blueprint
                ?? firm.ModelBlueprints.GetValueOrDefault(p.Model - 1);
            return board != null && HardwareSegment(board) == 0;
        }) == true;
        return Hardware.LastMonth == month && platform ? firm.MarketShare : null;
    }

    private static double Midpoint(CompetitorIntelRange range) => range.Minimum / 2 + range.Maximum / 2;

    private static string DisplayIntelRange(CompetitorIntelRange range, string format) => range.Minimum == range.Maximum
        ? range.Minimum.ToString(format) : range.Minimum.ToString(format) + "–" + range.Maximum.ToString(format);
    private ComparisonFirm ReadComparisonFirm(IndustryRivalFirm firm, int month)
    {
        ComparisonCell Missing(int? observed = null) => new(null,
            observed is >= 0 && observed != month ? "—\n" + TargetDate(observed.Value) : "—");
        ComparisonCell Estimate(double value, double band, string format) => new(value,
            value.ToString(format) + "\n±" + band.ToString("P0"));
        var belief = ObserveCompetitorIntelligence(RivalPlayer, firm.Name);
        var cash = belief?.CashRange is {} funds ? new ComparisonCell(Midpoint(funds.Range),
            DisplayIntelRange(funds.Range, "¥#,0;−¥#,0;¥0") + "\n" + TargetDate(funds.Month)) : Missing();
        int? perfMonth = belief?.TeardownMonth ?? belief?.Expo?.Month;
        var performance = perfMonth == month && belief.EstimatedPerformance is double perf && belief.PerformanceBand is double band
            ? Estimate(perf, band, "N1") : Missing(perfMonth);

        var share = belief?.PlatformShare is {} observedShare ? new ComparisonCell(Midpoint(observedShare.Range),
            DisplayIntelRange(observedShare.Range, "P1") + "\n" + TargetDate(observedShare.Month)) : Missing();
        var diplomacy = Industry.Diplomacy;
        int id = diplomacy?.CompanyId(firm.Name) ?? -1;
        var trust = Missing();
        if (id > 0 && diplomacy.Company(0) != null) {
            double value = diplomacy.PairById(0, id)?.Trust ?? 0;
            trust = new(value, value.ToString("F2"));
        }
        return new(firm.Name, [cash, performance, share, trust]);
    }

    private void BuildRivalComparison(VBoxContainer body)
    {
        int month = GameMonth;
        var rows = MarketRivals.Firms.Where(f => RivalStudio(f.Name) != null)
            .Select(f => ReadComparisonFirm(f, month)).ToArray();
        var card = WorkspaceUi.Card(body);
        card.AddChild(WorkspaceUi.Text(CompareText("scope", TargetDate(month))));
        if (rows.Length == 0) { RivalLine(card, "empty"); return; }
        string[] columns = [Loc.Tr("ui.company_name"), CompareText("cash"), CompareText("compute"), CompareText("share"), CompareText("trust")];
        var selected = new HashSet<string>(StringComparer.Ordinal);
        int sort = _comparisonSort, page = 0;
        bool ascending = _comparisonAscending;
        if (sort != 0 && rows.All(r => !r.Cells[sort - 1].Value.HasValue)) { sort = 0; ascending = true; }
        const int pageSize = 3;
        int pages = (rows.Length + pageSize - 1) / pageSize;
        var grid = new GridContainer { Name = "ComparisonTable", Columns = columns.Length };
        card.AddChild(grid);
        var preview = WorkspaceUi.Text("");
        preview.Name = "CompareCostPreview";
        (string Name, double Cost)[] shownCosts = [];
        double suitTotal = 0;
        var headers = new Button[columns.Length];
        var batch = new List<(Button Button, string Caption, Func<string, bool> Eligible)>();
        Button prev = null, next = null;
        var number = WorkspaceUi.Text("");
        for (int i = 0; i < headers.Length; i++) {
            int col = i;
            var button = WorkspaceUi.ActionButton(columns[i], () => {
                ascending = sort == col ? !ascending : col == 0;
                sort = _comparisonSort = col;
                _comparisonAscending = ascending;
                page = 0;
                Draw();
            });
            button.Name = "CompareSort" + i;
            button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            button.Disabled = i != 0 && rows.All(r => !r.Cells[col - 1].Value.HasValue);
            grid.AddChild(button);
            headers[i] = button;
        }
        card.AddChild(WorkspaceUi.Text(CompareText("missing")));
        var nav = new HBoxContainer();
        card.AddChild(nav);
        prev = WorkspaceUi.ActionButton(Loc.Tr("ui.prev_page"), () => { page--; Draw(); });
        next = WorkspaceUi.ActionButton(Loc.Tr("ui.next_page"), () => { page++; Draw(); });
        prev.SizeFlagsHorizontal = next.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        number.HorizontalAlignment = HorizontalAlignment.Center;
        number.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        prev.Name = "ComparePrevious"; next.Name = "CompareNext";
        nav.AddChild(prev); nav.AddChild(number); nav.AddChild(next);
        var result = WorkspaceUi.Text("");
        var actions = WorkspaceUi.Actions();
        card.AddChild(actions);
        CompetitorRelation Relation(string name) => Industry.Diplomacy?.PairById(0, Industry.Diplomacy.CompanyId(name));
        bool DiscountEligible(string name) => Relation(name) is {} pair && pair.UpperBuys.Dependency > 0 &&
            !pair.UpperBuys.Replaced && pair.DiscountUntil <= GameMonth;
        bool SuitEligible(string name) => PreviewTechnologyPatentSuit(name, false, null).Reason == null;
        (string Name, double Cost)[] SuitPreview() => selected.Where(SuitEligible).OrderBy(name => name, StringComparer.Ordinal)
            .Select(name => {
                var (frame, peer) = PlayerDiplomacySuit(name);
                return (Name: name, Quote: Empire.QuotePatentSuit(frame, peer, false));
            }).Where(r => r.Quote.Eligible).Select(r => (r.Name, r.Quote.TotalDue)).ToArray();
        bool JoinEligible(string name) => Industry.Diplomacy?.Company(Industry.Diplomacy.CompanyId(name)) is { JoinedPool: false } actor &&
            (actor.AbuseUntil > GameMonth || actor.DominantQuarters >= 2);
        bool Join(string name) {
            if (!JoinEligible(name)) return false;
            Industry.Diplomacy.Company(Industry.Diplomacy.CompanyId(name)).JoinedPool = true;
            return true;
        }
        void AddBatch(string id, string caption, Func<string, bool> eligible, Func<string, bool> execute) {
            var button = WorkspaceUi.ActionButton(caption, () => {
                if (GameMonth != month) { Eligibility(); return; }
                var paid = id == "ComparePatentSuit";
                if (paid && (!shownCosts.SequenceEqual(SuitPreview()) || suitTotal > _res.Money)) { Eligibility(); return; }
                var results = selected.OrderBy(name => name, StringComparer.Ordinal).Select(name => {
                    var cost = paid ? shownCosts.FirstOrDefault(line => line.Name == name) : default;
                    bool done = eligible(name) && (!paid || cost.Name != null) && execute(name);
                    return (Name: name, Done: done, Cost: done ? cost.Cost : 0);
                }).ToArray();
                result.Text = (id == "CompareDiscount" ? CompareText("applied", results.Count(r => r.Done), results.Length) : caption) + "\n" +
                    string.Join("\n", results.Select(r => $"{(r.Done ? "✓" : "—")} {r.Name}" + (paid ? $" · ¥{r.Cost:N2}" : ""))) +
                    (paid ? "\n" + Loc.Tr("ui.total_price") + $" ¥{results.Sum(r => r.Cost):N2}" : "");
                result.Visible = true;
                Eligibility();
            });
            button.Name = id;
            button.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            batch.Add((button, caption, eligible));
            actions.AddChild(button);
        }
        AddBatch("CompareDiscount", Loc.UiText("向客户提供长期折扣", "Offer a long-term supply discount"), DiscountEligible, DipDiscount);
        AddBatch("ComparePatentSuit", Loc.UiText("专利起诉", "File patent suit"), SuitEligible,
            name => FileDiplomacySuit(RivalPlayer, name, false, true));
        AddBatch("CompareJoinPool", Loc.UiText("参加联合申诉和开放池", "Join complaint and open-pool funding"), JoinEligible, Join);
        card.AddChild(preview);
        result.Name = "CompareResult"; result.Visible = false; card.AddChild(result);
        void Eligibility() {
            shownCosts = SuitPreview();
            suitTotal = shownCosts.Sum(r => r.Cost);
            preview.Visible = shownCosts.Length > 0;
            preview.Text = Loc.UiText("专利起诉", "File patent suit") + "\n" +
                string.Join("\n", shownCosts.Select(r => $"{r.Name} · ¥{r.Cost:N2}")) + "\n" + Loc.Tr("ui.total_price") + $" ¥{suitTotal:N2}";
            foreach (var action in batch) {
                int count = selected.Count(action.Eligible);
                action.Button.Text = action.Caption + $" ({count}/{selected.Count})";
                action.Button.Disabled = count == 0 || GameMonth != month ||
                    action.Button.Name == "ComparePatentSuit" && (shownCosts.Length == 0 || suitTotal > _res.Money);
            }
        }
        void Draw() {
            for (int j = grid.GetChildCount() - 1; j >= headers.Length; j--) {
                var node = grid.GetChild(j); grid.RemoveChild(node); node.QueueFree();
            }
            for (int j = 0; j < headers.Length; j++)
                headers[j].Text = columns[j] + (j == sort ? ascending ? " ↑" : " ↓" : "");
            IEnumerable<ComparisonFirm> sorted;
            if (sort == 0) sorted = ascending ? rows.OrderBy(r => r.Name, StringComparer.Ordinal) : rows.OrderByDescending(r => r.Name, StringComparer.Ordinal);
            else {
                double? Key(ComparisonFirm r) => r.Cells[sort - 1].Value;
                var known = rows.OrderBy(r => !Key(r).HasValue);
                sorted = (ascending ? known.ThenBy(Key) : known.ThenByDescending(Key)).ThenBy(r => r.Name, StringComparer.Ordinal);
            }
            int n = 0;
            foreach (var row in sorted.Skip(page * pageSize).Take(pageSize)) {
                var check = new CheckBox { Name = "CompareFirm" + n, Text = row.Name, ButtonPressed = selected.Contains(row.Name),
                    AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                check.Toggled += on => { if (on) selected.Add(row.Name); else selected.Remove(row.Name); Eligibility(); };
                grid.AddChild(check);
                for (int col = 0; col < row.Cells.Length; col++) {
                    var label = WorkspaceUi.Text(row.Cells[col].Text);
                    label.Name = $"CompareCell{n}_{col}"; label.HorizontalAlignment = HorizontalAlignment.Center;
                    grid.AddChild(label);
                }
                n++;
            }
            number.Text = $"{page + 1} / {pages}";
            prev.Disabled = page == 0; next.Disabled = page == pages - 1;
            Eligibility();
        }
        Draw();
    }
}
