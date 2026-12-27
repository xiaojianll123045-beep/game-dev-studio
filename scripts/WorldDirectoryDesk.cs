using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using CompanyColumn = WorldCompanySortColumn;
using ProductColumn = WorldProductSortColumn;

public partial class GameManager
{
    private static string DirectoryLabel(string key) => Loc.HasKey(key) ? Loc.Tr(key) : Loc.Tr("mod_risk.unknown");
    private static string DirectoryRank(int? rank) => rank.HasValue ? "#" + rank.Value : "—";
    private static string DirectoryCount(long? count) => count?.ToString("N0") ?? "—";
    private static string DirectoryAmount(decimal? amount) => amount?.ToString("#,0.##") ?? "—";
    // The snapshot also stores midpoints for sorting. Never print those as reported balances.
    private string DirectoryEstimate(WorldCompanyRow company, bool valuation, bool details = false)
    {
        if (company.IsPlayer) return DirectoryAmount(valuation ? company.Valuation : company.Cash);
        var estimate = valuation ? company.ValuationRange : company.CashRange;
        if (estimate is not {} report || report.Available > GameMonth || report.Month > GameMonth) return "—";
        string range = $"{report.Range.Minimum:N0}–{report.Range.Maximum:N0}";
        if (!details) return range;
        string source = Loc.Tr("industry.market_analysis.source." + report.Source);
        return range + " · " + AnalysisText("observed", source, DirectoryMonth(report.Month), DirectoryMonth(report.Available));
    }
    private static string DirectoryScore(double? value) => value?.ToString("#,0.##") ?? "—";
    private string DirectoryMonth(int? month) => month is int m ? $"{_calendar.YearAt(m):0000}-{((m % 12 + 12) % 12 + 1):00}" : "—";
    private static string DirectoryRegion(string region) => string.IsNullOrWhiteSpace(region) ? "—" : CampusRegionName(region);
    private static string DirectoryCategory(WorldProductCategory category) => DirectoryLabel(category switch {
        WorldProductCategory.Game => "development.project.kind_game",
        WorldProductCategory.Software => "development.project.kind_software",
        WorldProductCategory.Hardware => "industry.tab.hardware",
        _ => "world_dir.systems"
    });

    private static string DirectoryMetric(WorldProductRow product)
    {
        string amount = product.MetricUnitKey switch {
            "active_users" or "active_devices" => product.ActiveCount?.ToString("N0"),
            "adoption_index" => product.AdoptionIndex?.ToString("N2"),
            _ => product.CoverageCount?.ToString("N0")
        };
        return amount == null ? "—" : amount + " " + DirectoryUnit(product.MetricUnitKey);
    }

    private sealed record DirectoryColumn<TRow, TKey>(TKey Key, string Label, int Width, Func<TRow, string> Text,
        bool Numeric = false, bool Descending = false, bool Expand = false);

    // Each view owns its selection and sort state. Only its rows change on sort/filter.
    private static Action DirectoryTable<TRow, TKey>(VBoxContainer body, string name,
        DirectoryColumn<TRow, TKey>[] columns, Func<TKey, bool, IReadOnlyList<TRow>> rows,
        Func<TRow, string> id, Func<TRow, bool> mine, Action<string> open)
    {
        var tree = new Godot.Tree {
            Name = name, HideRoot = true, HideFolding = true, Columns = columns.Length, ColumnTitlesVisible = true,
            SelectMode = Godot.Tree.SelectModeEnum.Row, FocusMode = Control.FocusModeEnum.All,
            ScrollHorizontalEnabled = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        // A flat list has no expander gutter. Use the same inset for every cell and header state.
        const int inset = 9, cellSize = 13, titleSize = 14;
        tree.AddThemeConstantOverride("item_margin", 0);
        tree.AddThemeConstantOverride("h_separation", 0);
        tree.AddThemeConstantOverride("inner_item_margin_left", inset);
        tree.AddThemeConstantOverride("inner_item_margin_right", inset);
        tree.AddThemeConstantOverride("v_separation", 3);
        tree.AddThemeFontSizeOverride("font_size", cellSize);
        tree.AddThemeFontSizeOverride("title_button_font_size", titleSize);
        StyleBoxFlat RowStyle(float weight) => new() { BgColor = WorkspaceUi.Paper.Lerp(WorkspaceUi.Accent, weight) };
        tree.AddThemeStyleboxOverride("panel", RowStyle(0));
        tree.AddThemeStyleboxOverride("hovered", RowStyle(.12f));
        foreach (string state in new[] { "selected", "selected_focus", "hovered_selected", "hovered_selected_focus" })
            tree.AddThemeStyleboxOverride(state, RowStyle(.26f));
        var outline = new StyleBoxFlat { DrawCenter = false, BorderColor = WorkspaceUi.Accent };
        outline.SetBorderWidthAll(1);
        tree.AddThemeStyleboxOverride("focus", outline);
        foreach (string state in new[] { "font_color", "font_selected_color", "font_hovered_color", "font_hovered_selected_color" })
            tree.AddThemeColorOverride(state, WorkspaceUi.Ink);
        // Tree owns both scrollbars so the header and rows share the visible area even when filtering.
        body.AddChild(tree);
        foreach (string state in new[] { "title_button_normal", "title_button_hover", "title_button_pressed" }) {
            var style = (StyleBox)tree.GetThemeStylebox(state).Duplicate();
            style.ContentMarginLeft = style.ContentMarginRight = inset;
            tree.AddThemeStyleboxOverride(state, style);
        }
        var widths = new int[columns.Length];
        var cellFont = tree.GetThemeFont("font");
        int sort = 0;
        bool ascending = true;
        var titles = columns.Select(c => DirectoryLabel(c.Label).ReplaceLineEndings(" ").Trim()).ToArray();
        var font = tree.GetThemeFont("title_button_font");
        // Put the arrow opposite the aligned edge so sorting leaves the title text in place.
        string SortedTitle(int i, bool up) {
            string arrow = up ? "▲" : "▼";
            return columns[i].Numeric ? arrow + "\u00a0" + titles[i] : titles[i] + "\u00a0" + arrow;
        }
        int HeaderWidth(string text) => (int)Math.Ceiling(font.GetStringSize(text, fontSize: titleSize).X);
        for (int i = 0; i < columns.Length; ++i) {
            int header = Math.Max(HeaderWidth(titles[i]), Math.Max(HeaderWidth(SortedTitle(i, true)), HeaderWidth(SortedTitle(i, false))));
            widths[i] = Math.Max(columns[i].Width, header + 2 * inset + 4);
            tree.SetColumnTitleAlignment(i, columns[i].Numeric ? HorizontalAlignment.Right : HorizontalAlignment.Left);
            tree.SetColumnExpand(i, columns[i].Expand);
            tree.SetColumnClipContent(i, true);
        }
        var footer = new HBoxContainer();
        footer.AddThemeConstantOverride("separation", 18);
        body.AddChild(footer);
        var hint = WorkspaceUi.Text("", 13, WorkspaceUi.Muted);
        hint.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        hint.AutowrapMode = TextServer.AutowrapMode.Off;
        hint.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        hint.ClipText = true;
        footer.AddChild(hint);
        string Selected() => tree.GetSelected()?.GetMetadata(0).AsString();
        void Activate() { if (Selected() is string key) open(key); }
        var details = WorkspaceUi.ActionButton(DirectoryLabel("world_dir.details"), Activate, true);
        details.Disabled = true;
        footer.AddChild(details);
        tree.ItemSelected += () => details.Disabled = tree.GetSelected() == null;
        tree.ItemActivated += Activate;
        void Draw()
        {
            string previous = Selected();
            tree.Clear();
            for (int i = 0; i < columns.Length; ++i)
                tree.SetColumnTitle(i, i == sort ? SortedTitle(i, ascending) : titles[i]);
            var root = tree.CreateItem();
            var result = rows(columns[sort].Key, ascending);
            int ordinal = 0;
            Color stripe = new Color(WorkspaceUi.Accent, .045f);
            foreach (var row in result) {
                var item = tree.CreateItem(root);
                string key = id(row);
                item.SetMetadata(0, key);
                bool player = mine(row);
                bool alternate = ordinal++ % 2 != 0;
                for (int i = 0; i < columns.Length; i++) {
                    var column = columns[i];
                    string text = (player && i == 0 ? "★ " : "") + (column.Text(row) ?? "—");
                    item.SetText(i, text);
                    item.SetTooltipText(i, text);
                    int measured = (int)Math.Ceiling(cellFont.GetStringSize(text, fontSize: cellSize).X) + 2 * inset + 2;
                    widths[i] = Math.Max(widths[i], column.Expand ? Math.Min(320, measured) : measured);
                    item.SetTextAlignment(i, column.Numeric ? HorizontalAlignment.Right : HorizontalAlignment.Left);
                    if (alternate) item.SetCustomBgColor(i, stripe);
                }
                if (key == previous) item.Select(0);
            }
            for (int i = 0; i < columns.Length; i++) tree.SetColumnCustomMinimumWidth(i, widths[i]);
            details.Disabled = tree.GetSelected() == null;
            hint.TooltipText = hint.Text = result.Count == 0 ? DirectoryLabel("world_dir.empty")
                : result.Count.ToString("N0") + "   ·   " + DirectoryLabel("world_dir.hint");
        }
        tree.ColumnTitleClicked += (index, mouse) => {
            if (mouse != (long)MouseButton.Left || index < 0 || index >= columns.Length) return;
            ascending = sort == index ? !ascending : !columns[(int)index].Descending;
            sort = (int)index;
            Draw();
        };
        return Draw;
    }

    private WorldProductRow DirectoryLanguageRow(WorldProductRow row)
    {
        if (row.SubcategoryKey != "language") return row;
        string id = row.StableId["language:".Length..];
        return row with { Name = LanguageOverviewUi.Name(this, id, row.Name),
            CompanyName = LanguageOverviewUi.PublisherName(this, id) };
    }

    private Action DirectoryProducts(VBoxContainer body, WorldDirectorySnapshot snapshot,
        Func<IEnumerable<WorldProductRow>> source, string name)
    {
        DirectoryColumn<WorldProductRow, ProductColumn>[] columns = [
            new(ProductColumn.WorldRank, "world_dir.rank", 64, p => DirectoryRank(p.WorldRank), true),
            new(ProductColumn.Name, "world_dir.product", 120, p => p.Name, Expand: true),
            new(ProductColumn.Category, "newgame.ui.genre", 72, p => DirectoryCategory(p.Category)),
            new(ProductColumn.CompanyName, "world_dir.company", 104, p => p.CompanyName, Expand: true),
            new(ProductColumn.CoverageCount, "world_dir.coverage", 148, DirectoryMetric, true, true),
            new(ProductColumn.Revenue, "world_dir.revenue", 104, p => DirectoryAmount(p.Revenue), true, true),
            new(ProductColumn.Rating, "ui.score", 55, p => DirectoryScore(p.Rating), true, true),
            new(ProductColumn.ReleaseMonth, "world_dir.release", 78, p => DirectoryMonth(p.ReleaseMonth), true, true),
            new(ProductColumn.Status, "panel.col_status", 90, p => DirectoryStatus(p.StatusKey)),
            new(ProductColumn.CategoryRank, "world_dir.category_rank", 88, p => DirectoryRank(p.CategoryRank), true),
            new(ProductColumn.ActiveCount, "world_dir.active", 128, DirectoryActive, true, true)
        ];
        return DirectoryTable(body, name, columns, (key, asc) => SortProducts(source(), key, asc),
            p => p.StableId, p => p.IsPlayer, id => ShowWorldProductDetails(snapshot, id));
    }

    private DragPanel _worldDirectoryWindow;

    private void ToggleWorldDirectoryDesk()
    {
        var window = _worldDirectoryWindow;
        if (!Alive(window) || window.IsQueuedForDeletion() || !_openPanels.Contains(window))
            ShowWorldDirectoryDesk();
        else if (window.IsMinimized)
        {
            window.ShowOrRestore();
            RaiseManagementPanel(window);
        }
        else CloseManagementPanel(window);
    }

    internal void ShowWorldDirectoryDesk(bool startOnProducts = false)
        => OpenWorldDirectory(startOnProducts, null);

    private void OpenWorldDirectory(bool startOnProducts, WorldProductCategory? initialCategory)
    {
        var snapshot = BuildWorldDirectorySnapshot();
        var window = MakeWorkspaceWindow(DirectoryLabel("world_dir.title"), new(1260, 720), new(540, 360));
        window.Name = "WorldDirectoryDesk";
        _worldDirectoryWindow = window;
        var body = WorkspaceUi.Body(window);
        body.AddThemeConstantOverride("separation", 9);
        body.OffsetBottom = Math.Min(body.OffsetBottom, -16);
        window.QueueWorkspaceFit();
        var tabs = new HBoxContainer();
        body.AddChild(tabs);
        long backgroundCount = Industry?.Background?.ActiveCount ?? 0;
        bool products = startOnProducts, background = false;
        var companiesTab = new Button { Text = $"{DirectoryLabel("world_dir.companies")} [{snapshot.Companies.Count}]" };
        var productsTab = new Button { Text = $"{DirectoryLabel("world_dir.products")} [{snapshot.Products.Count}]" };
        var backgroundTab = new Button { Text = $"{DirectoryLabel("l3.background")} [{backgroundCount:N0}]" };
        foreach (var tab in new[] { companiesTab, productsTab, backgroundTab }) {
            tab.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            tab.ClipText = true;
            tab.TooltipText = tab.Text;
            tabs.AddChild(tab);
        }
        var summary = snapshot.Summary;
        var best = summary.PlayerBestProductStableId is string bestId ? FindProductDetail(snapshot, bestId) : null;
        var banner = WorkspaceUi.HintText($"★ {DirectoryLabel("world_dir.mine")} {DirectoryRank(summary.PlayerCompanyRank)}  ·  " +
            $"{DirectoryLabel("world_dir.coverage")} {DirectoryCount(summary.PlayerCoverageCount)}     |     " +
            $"{DirectoryLabel("world_dir.best")} {DirectoryRank(summary.PlayerBestProductRank)}" +
            (best == null ? "" : $"  ·  {DirectoryMetric(best)}  ·  {best.Name}"), Loc.Tr("tut.tooltip.world_rank"), 14, WorkspaceUi.Accent);
        banner.SetHint(banner.Text + "\n\n" + Loc.Tr("tut.tooltip.world_rank"));
        banner.MaxLinesVisible = 2;
        banner.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        body.AddChild(banner);
        long players = snapshot.Companies.LongCount(c => c.IsOperating && c.IsPlayer);
        long ai = snapshot.Companies.LongCount(c => c.IsOperating && !c.IsPlayer && c.StatusKey != "controlled");
        long active = snapshot.Companies.LongCount(c => c.IsOperating) + backgroundCount;
        var totals = WorkspaceUi.Text($"{DirectoryLabel("l3.player")} {players:N0}   ·   {DirectoryLabel("l3.ai")} {ai:N0}   ·   " +
            $"{DirectoryLabel("l3.background")} {backgroundCount:N0}   ·   {DirectoryLabel("l3.active")} {active:N0}",
            14, WorkspaceUi.Ink);
        body.AddChild(totals);
        var bar = new HFlowContainer();
        bar.AddThemeConstantOverride("h_separation", 10);
        bar.AddThemeConstantOverride("v_separation", 6);
        body.AddChild(bar);
        var search = new LineEdit { Name = "WorldSearch", PlaceholderText = DirectoryLabel("world_dir.search"),
            ClearButtonEnabled = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        StyleBusinessInput(search);
        search.CustomMinimumSize = new(135, search.CustomMinimumSize.Y);
        bar.AddChild(search);
        var categories = Enum.GetValues<WorldProductCategory>();
        var picker = new OptionButton { Name = "WorldCategory", FitToLongestItem = false, CustomMinimumSize = new(130, 0) };
        StyleBusinessPicker(picker);
        picker.AddItem(Loc.Tr("social.filter.all"));
        foreach (var category in categories) picker.AddItem(DirectoryCategory(category));
        int languageIndex = picker.ItemCount;
        picker.AddItem(Loc.Tr("rival.research.language"));
        if (initialCategory is { } selectedCategory) picker.Select(Array.IndexOf(categories, selectedCategory) + 1);
        bar.AddChild(picker);
        var status = new OptionButton { Name = "WorldProductStatus", FitToLongestItem = false, CustomMinimumSize = new(120, 0) };
        StyleBusinessPicker(status);
        status.AddItem(DirectoryLabel("panel.col_status") + " · " + Loc.Tr("social.filter.all"));
        status.AddItem(DirectoryStatus("on_sale"));
        status.AddItem(DirectoryStatus("archived"));
        bar.AddChild(status);
        var mine = new CheckBox { Name = "WorldMineOnly", Text = DirectoryLabel("world_dir.mine_only") };
        bar.AddChild(mine);
        var companyPage = WorkspaceUi.Stack(3);
        var productPage = WorkspaceUi.Stack(3);
        var backgroundPage = WorkspaceUi.Stack(6);
        foreach (var page in new[] { companyPage, productPage, backgroundPage }) {
            page.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
            body.AddChild(page);
        }
        DirectoryColumn<WorldCompanyRow, CompanyColumn>[] columns = [
            new(CompanyColumn.Rank, "world_dir.rank", 64, c => DirectoryRank(c.Rank), true),
            new(CompanyColumn.Name, "world_dir.company", 142, DirectoryCompanyCaption, Expand: true),
            new(CompanyColumn.Region, "economy_finance.region", 90, c => DirectoryRegion(c.RegionKey ?? c.Region)),
            new(CompanyColumn.CoverageCount, "world_dir.coverage", 112, c => DirectoryCount(c.CoverageCount), true, true),
            new(CompanyColumn.Trailing12Revenue, "world_dir.trailing", 112, c => DirectoryAmount(c.Trailing12Revenue), true, true),
            new(CompanyColumn.Cash, "world_dir.cash", 180, c => DirectoryEstimate(c, false), true, true),
            new(CompanyColumn.ProductCount, "world_dir.product_count", 68, c => DirectoryCount(c.ProductCount), true, true),
            new(CompanyColumn.StaffCount, "ui.employee_count", 68, c => DirectoryCount(c.StaffCount), true, true),
            new(CompanyColumn.Status, "panel.col_status", 95, c => DirectoryStatus(c.StatusKey)),
            new(CompanyColumn.Valuation, "world_dir.valuation", 180, c => DirectoryEstimate(c, true), true, true)
        ];
        string query = "";
        bool Match(string text) => query.Length == 0 || text?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
        var drawCompanies = DirectoryTable(companyPage, "WorldCompanies", columns,
            (key, asc) => SortCompanies(snapshot.Companies.Where(c => (!mine.ButtonPressed || c.IsPlayer) && Match(c.Name)), key, asc),
            c => c.StableId, c => c.IsPlayer, id => ShowWorldCompanyDetails(snapshot, id));
        var languageSummary = LanguageOverviewUi.Summary(this);
        productPage.AddChild(languageSummary);
        var displayProducts = snapshot.Products.Select(DirectoryLanguageRow).ToArray();
        var drawProducts = DirectoryProducts(productPage, snapshot, () => displayProducts.Where(p =>
            (!mine.ButtonPressed || p.IsPlayer) && (picker.Selected == languageIndex ? p.SubcategoryKey == "language" :
                picker.Selected <= 0 || categories[picker.Selected - 1] == p.Category)
            && (status.Selected <= 0 || p.StatusKey == (status.Selected == 1 ? "on_sale" : "archived"))
            && (Match(p.Name) || Match(p.CompanyName))), "WorldProducts");
        Action drawBackground = null;
        var debounce = new Godot.Timer { OneShot = true, WaitTime = .15 };
        window.AddChild(debounce);
        void Draw() {
            debounce.Stop();
            if (background) {
                drawBackground ??= DirectoryBackground(backgroundPage);
                drawBackground();
                return;
            }
            query = search.Text.Trim();
            picker.TooltipText = picker.Text;
            languageSummary.Visible = picker.Selected == languageIndex && languageSummary.Text.Length > 0;
            if (products) drawProducts(); else drawCompanies();
        }
        void Switch(bool next, bool showBackground = false) {
            products = next;
            background = showBackground;
            backgroundPage.Visible = background;
            bar.Visible = banner.Visible = !background;
            companyPage.Visible = !products && !background;
            status.Visible = picker.Visible = productPage.Visible = products;
            WorkspaceUi.ButtonStyle(companiesTab, companyPage.Visible);
            WorkspaceUi.ButtonStyle(backgroundTab, background);
            WorkspaceUi.ButtonStyle(productsTab, products);
            Draw();
            RegisterWorldDirectoryGuide(window, products, background);
        }
        companiesTab.Pressed += () => Switch(false);
        productsTab.Pressed += () => Switch(true);
        backgroundTab.Pressed += () => Switch(false, true);
        debounce.Timeout += Draw;
        search.TextChanged += _ => debounce.Start();
        search.TextSubmitted += _ => Draw();
        mine.Toggled += _ => Draw();
        status.ItemSelected += _ => Draw();
        picker.ItemSelected += _ => Draw();
        Switch(products);
    }
}
