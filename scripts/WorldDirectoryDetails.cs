using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

public partial class GameManager
{
    private static string DirectoryStatus(string key) => DirectoryLabel(key switch {
        "active" => "world_dir.status.active",
        "bankrupt" => "world_dir.status.bankrupt",
        "acquired" => "world_dir.status.acquired",
        "restructuring" => "world_dir.status.restructuring",
        "controlled" => "world_dir.status.controlled",
        "archived" or "historical" or "regional_history" => "world_dir.status.archived",
        "on_sale" => "world_dir.status.on_sale",
        _ => "mod_risk.unknown"
    });

    private static string DirectoryUnit(string key) => DirectoryLabel(key switch {
        "copies" => "world_dir.unit.copies",
        "downloads" => "world_dir.unit.downloads",
        "users" => "world_dir.unit.users",
        "active_users" => "world_dir.unit.active_users",
        "devices" => "world_dir.unit.devices",
        "shipments" => "world_dir.unit.shipments",
        "installs" => "world_dir.unit.installs",
        "active_devices" => "world_dir.unit.active_devices",
        "adoption_index" => "world_dir.unit.adoption_index",
        "deployed_companies" => "world_dir.unit.deployed_companies",
        "sales" => "misc.sales",
        _ => "world_dir.coverage"
    });

    private static string DirectoryActive(WorldProductRow p) => p.ActiveCount is double count
        ? count.ToString("N0") + " " + DirectoryUnit(p.Category == WorldProductCategory.Hardware ? "active_devices" : "active_users") : "—";

    private static string DirectoryKind(string key) => DirectoryLabel(key?.ToLowerInvariant() switch {
        "full" => "world_dir.type.full",
        "specialist" => "world_dir.type.specialist",
        "balanced" => "world_dir.type.balanced",
        "aggressive" => "world_dir.type.aggressive",
        "copycat" => "world_dir.type.copycat",
        "nichehunter" => "world_dir.type.nichehunter",
        "enterprise" => "world_dir.type.enterprise",
        "console_system" => "world_dir.type.console_system",
        "runtime" => "tech_history.kind.runtime",
        "hardware" => "industry.tab.hardware",
        "chip" => "rival.research.chip",
        "operating_system" or "os" => "industry.tab.os",
        "language" => "rival.research.language",
        "game" or "games" => "development.project.kind_game",
        "software" => "development.project.kind_software",
        _ => "mod_risk.unknown"
    });

    private static bool DirectoryEnum<T>(string value, out T result) where T : struct, Enum =>
        Enum.TryParse(value, true, out result) && Enum.IsDefined(result);

    private static string DirectorySubtype(WorldProductRow p)
    {
        string key = p.SubcategoryKey;
        if (string.IsNullOrEmpty(key)) return DirectoryCategory(p.Category);
        if (p.Category == WorldProductCategory.Game && DirectoryEnum(key, out GameGenre genre)) return genre.Name();
        if (p.Category == WorldProductCategory.Software && DirectoryEnum(key, out SoftwareCategory software))
            return DirectoryLabel("software.line.category." + software);
        if (p.Category == WorldProductCategory.Hardware && DirectoryEnum(key, out IndustryDevice device))
            return DirectoryLabel("industry.hardware.IndustryDevice." + device);
        if (p.Category == WorldProductCategory.Software && !key.Equals("enterprise", StringComparison.OrdinalIgnoreCase))
            return DirectoryValue(key);
        return key == "device" ? DirectoryCategory(p.Category) : DirectoryKind(key);
    }

    private static string DirectoryValue(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "—";
        string key = value.ToLowerInvariant() switch {
        "studio_statement" => "world_dir.value.studio_statement",
        "studio_book" => "world_dir.value.studio_book",
        "received" => "world_dir.value.received",
        "net_revenue" => "world_dir.value.net_revenue",
        "external_supply" => "world_dir.value.external_supply",
        "observed_history" => "world_dir.value.observed_history",
        "firstpartypreinstall" or "first_party_preinstall" => "world_dir.value.firstpartypreinstall",
        "oemlicense" => "world_dir.value.oemlicense",
        "retail" => "world_dir.value.retail",
        "opensource" => "world_dir.value.opensource",
        "teaching" => "world_dir.value.teaching",
        "system" => "world_dir.value.system",
        "business" => "world_dir.value.business",
        "objectoriented" => "world_dir.value.objectoriented",
        "scripting" => "world_dir.value.scripting",
        "functional" => "world_dir.value.functional",
        "memorysafe" => "world_dir.value.memorysafe",
            _ => null
        };
        if (key != null) return DirectoryLabel(key);
        // Unknown mod IDs are display values, never translation keys.
        return System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(value.Replace('_', ' '));
    }

    private static string DirectoryOfficeSource(string source)
    {
        if (source.StartsWith("division/", StringComparison.OrdinalIgnoreCase) &&
            DirectoryEnum(source["division/".Length..], out EmpireKind division))
            return DirectoryLabel("campus_build.field.division") + " · " + EmpireName(division);

        string key = source switch {
            "entry-region-rule" => "world_dir.value.office_entry_region",
            "regional-register" => "world_dir.value.office_regional_register",
            "player-office" => "opening.region",
            _ => null
        };
        return key != null && Loc.HasKey(key) ? DirectoryLabel(key) : "—";
    }

    private static string DirectoryPlatform(string value)
    {
        if (string.Equals(value, "computer", StringComparison.OrdinalIgnoreCase)) return DirectoryLabel("plat.PC");
        if (DirectoryEnum(value, out Platform platform)) return platform.Name();
        if (DirectoryEnum(value, out IndustryDevice device)) return DirectoryLabel("industry.hardware.IndustryDevice." + device);
        return value?.Replace('_', ' ') ?? "—";
    }

    private static string DirectoryFactKey(string key) => key switch {
        "architectures" => "world_dir.fact.architectures",
        "asset" => "world_dir.fact.asset",
        "base_product" => "world_dir.fact.base_product",
        "business_divisions" => "world_dir.fact.business_divisions",
        "business_model" => "world_dir.fact.business_model",
        "cash_scope" => "world_dir.fact.cash_scope",
        "closed_or_migrated_month" => "world_dir.fact.closed_or_migrated_month",
        "compatibility" => "world_dir.fact.compatibility",
        "controller" => "world_dir.fact.controller",
        "departments" => "world_dir.fact.departments",
        "device_type" => "world_dir.fact.device_type",
        "distribution" => "world_dir.fact.distribution",
        "drivers" => "world_dir.fact.drivers",
        "ease_of_use" => "world_dir.fact.ease_of_use",
        "edition" => "world_dir.fact.edition",
        "first_sale_month" => "world_dir.fact.first_sale_month",
        "founder_parent_id" => "world_dir.fact.founder_parent_id",
        "gross_revenue" => "world_dir.fact.gross_revenue",
        "hardware_targets" => "world_dir.fact.hardware_targets",
        "inventory" => "world_dir.fact.inventory",
        "investor_id" => "world_dir.fact.investor_id",
        "last_period_costs" => "world_dir.fact.last_period_costs",
        "last_period_gross" => "world_dir.fact.last_period_gross",
        "last_period_sales" => "world_dir.fact.last_period_sales",
        "last_quarter_profit" => "world_dir.fact.last_quarter_profit",
        "last_quarter_revenue" => "world_dir.fact.last_quarter_revenue",
        "license_policy" => "world_dir.fact.license_policy",
        "mask_revision" => "world_dir.fact.mask_revision",
        "orders" => "world_dir.fact.orders",
        "orientation" => "world_dir.fact.orientation",
        "performance" => "world_dir.fact.performance",
        "private_funding_month" => "world_dir.fact.private_funding_month",
        "process" => "world_dir.fact.process",
        "production_start_month" => "world_dir.fact.production_start_month",
        "quality" => "world_dir.fact.quality",
        "quarter_revenue_scope" => "world_dir.fact.quarter_revenue_scope",
        "receivable" => "world_dir.fact.receivable",
        "received" => "world_dir.fact.received",
        "refunds" => "world_dir.fact.refunds",
        "registered_office_source" => "world_dir.fact.registered_office_source",
        "retail_count_scope" => "world_dir.fact.retail_count_scope",
        "retired_day" => "world_dir.fact.retired_day",
        "revenue_scope" => "world_dir.fact.revenue_scope",
        "revenue_through_month" => "world_dir.fact.revenue_through_month",
        "sales_history_from_month" => "world_dir.fact.sales_history_from_month",
        "security" => "world_dir.fact.security",
        "shipped_units" => "world_dir.fact.shipped_units",
        "staff_at_closure" => "world_dir.fact.staff_at_closure",
        "store_opened_month" => "world_dir.fact.store_opened_month",
        "support_end_month" => "world_dir.fact.support_end_month",
        "support_notice_month" => "world_dir.fact.support_notice_month",
        "supported_systems" => "world_dir.fact.supported_systems",
        "unpaid_debt" => "world_dir.fact.unpaid_debt",
        "usability" => "world_dir.fact.usability",
        "version" => "world_dir.fact.version",
        "deployed_companies" => "world_dir.unit.deployed_companies",
        "region" or "regions" => "economy_finance.region",
        "franchise" => "misc.series",
        "contracts" => "desk.nav_contracts",
        "price_model" => "world_economy.division.product_price",
        "theme" => "world_economy.division.product_theme",
        "stability" => "compcat.Stability",
        "reliability" => "server.reliability",
        "reputation" => "misc.reputation",
        "tooling" => "workui.dev.tools",
        _ => "world_dir.details"
    };

    private string DirectoryFactValue(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "—";
        if (key.EndsWith("_month", StringComparison.Ordinal) && int.TryParse(value, out int month)) return DirectoryMonth(month);
        switch (key) {
            case "asset" when value == "software": return DirectoryKind(value);
            case "region": case "regions":
                return string.Join(", ", value.Split(',', StringSplitOptions.TrimEntries).Select(DirectoryRegion));
            case "theme" when DirectoryEnum(value, out GameTheme theme): return theme.Name();
            case "edition" when DirectoryEnum(value, out PostReleaseType edition): return ProjectKind(edition);
            case "business_model" when DirectoryEnum(value, out SoftwareMode mode): return SoftwareName(SoftwareModes[(int)mode]);
            case "price_model" when DirectoryEnum(value, out PriceModel price):
                return SoftwareName(SoftwareModes[(int)(price == PriceModel.Free ? SoftwareMode.Free : SoftwareMode.Buyout)]);
            case "departments":
                return string.Join(", ", value.Split(',', StringSplitOptions.TrimEntries).Select(part => {
                    var pair = part.Split(':', 2);
                    return DirectoryEnum(pair[0], out EmpireKind kind) && pair.Length == 2 ? EmpireName(kind) + ":" + pair[1] : DirectoryValue(part);
                }));
            case "registered_office_source": return DirectoryOfficeSource(value);
            case "business_model": case "asset": case "device_type": case "distribution": case "license_policy":
            case "orientation": case "cash_scope": case "quarter_revenue_scope":
            case "revenue_scope": case "retail_count_scope": return DirectoryValue(value);
            default: return value;
        }
    }

    private static GridContainer DirectoryGrid(VBoxContainer body)
    {
        var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        body.AddChild(scroll);
        var grid = new GridContainer { Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        scroll.AddChild(grid);
        void Fit() => grid.Columns = scroll.Size.X >= 620 ? 2 : 1;
        scroll.Resized += Fit;
        Fit();
        return grid;
    }

    private static void DirectoryField(GridContainer grid, string key, string value)
    {
        var cell = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        grid.AddChild(cell);
        var label = key is "world_dir.coverage" or "world_dir.rank" or "world_dir.category_rank"
            ? WorkspaceUi.HintText(DirectoryLabel(key), Loc.Tr("tut.tooltip.world_rank"), 13, WorkspaceUi.Muted)
            : WorkspaceUi.Text(DirectoryLabel(key), 13, WorkspaceUi.Muted);
        var text = WorkspaceUi.Text(value ?? "—", 13, WorkspaceUi.Ink);
        label.SizeFlagsHorizontal = text.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        text.SizeFlagsStretchRatio = 1.35f;
        cell.AddChild(label);
        cell.AddChild(text);
    }

    private void DirectoryFacts(GridContainer grid, IReadOnlyList<(string Key, string Value)> facts)
    {
        foreach (var (key, value) in facts) DirectoryField(grid, DirectoryFactKey(key), DirectoryFactValue(key, value));
    }

    private static string DirectoryCompanyCaption(WorldCompanyRow company) =>
        company.TypeKey == "software" || company.DetailFacts.Any(f => f.Key == "asset" && f.Value == "software")
            ? company.Name + " · " + DirectoryKind("software") : company.Name;

    private void ShowWorldCompanyDetails(WorldDirectorySnapshot snapshot, string id)
    {
        var detail = FindCompanyDetail(snapshot, id);
        if (detail == null) return;
        var c = detail.Company;
        var window = MakeWorkspaceWindow(DirectoryLabel("world_dir.company_details"), new(960, 610), new(480, 350));
        window.Name = "WorldCompanyDetails";
        RegisterWorldCompanyDetailGuide(window);
        var body = WorkspaceUi.Body(window);
        WorkspaceUi.Heading(body, (c.IsPlayer ? "★ " : "") + DirectoryCompanyCaption(c),
            $"{DirectoryLabel("world_dir.rank")} {DirectoryRank(c.Rank)}   ·   {DirectoryRegion(c.RegionKey ?? c.Region)}   ·   {DirectoryStatus(c.StatusKey)}");
        var grid = DirectoryGrid(body);
        void Field(string label, string value) => DirectoryField(grid, label, value);
        Field("world_dir.coverage", DirectoryCount(c.CoverageCount));
        Field("world_dir.trailing", DirectoryAmount(c.Trailing12Revenue));
        Field("world_dir.cash", DirectoryEstimate(c, false, true));
        Field("world_dir.valuation", DirectoryEstimate(c, true, true));
        Field("world_dir.monthly", DirectoryAmount(c.MonthlyRevenue));
        Field("world_dir.revenue", DirectoryAmount(c.LifetimeRevenue));
        Field("ui.market_cap", DirectoryAmount(c.MarketCap));
        Field("comp.detail_listed", Loc.Tr(c.IsListed ? "modui.yes" : "modui.no"));
        Field("newgame.ui.genre", DirectoryKind(c.TypeKey));
        Field("world_dir.founded", DirectoryMonth(c.FoundedMonth));
        Field("ui.employee_count", DirectoryCount(c.StaffCount));
        Field("world_dir.teams", DirectoryCount(c.TeamCount));
        Field("ui.fans", DirectoryCount(c.Fans));
        Field("misc.reputation", DirectoryScore(c.Reputation));
        Field("event.delta.trust", DirectoryScore(c.Trust));
        Field("world_dir.flagship", c.FlagshipName == null ? "—" : c.FlagshipName + " · " + DirectoryScore(c.FlagshipRating));
        Field("development.project.kind_game", DirectoryCount(c.GameCount));
        Field("development.project.kind_software", DirectoryCount(c.SoftwareCount));
        Field("industry.tab.hardware", DirectoryCount(c.HardwareCount));
        Field("world_dir.systems", DirectoryCount(c.SystemCount));
        DirectoryFacts(grid, c.DetailFacts);
        body.AddChild(WorkspaceUi.Title($"{DirectoryLabel("world_dir.portfolio")} [{detail.Products.Count}]"));
        var portfolio = WorkspaceUi.Stack(3);
        portfolio.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        body.AddChild(portfolio);
        DirectoryProducts(portfolio, snapshot, () => detail.Products.Select(DirectoryLanguageRow), "WorldCompanyProducts")();
    }

    private void ShowWorldProductDetails(WorldDirectorySnapshot snapshot, string id)
    {
        var p = FindProductDetail(snapshot, id);
        if (p == null) return;
        var window = MakeWorkspaceWindow(DirectoryLabel("world_dir.product_details"), new(790, 510), new(440, 320));
        window.Name = "WorldProductDetails";
        RegisterWorldProductDetailGuide(window, p.SubcategoryKey == "language");
        var body = WorkspaceUi.Body(window);
        if (p.SubcategoryKey == "language")
        {
            var scroller = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
            body.AddChild(scroller);
            var card = WorkspaceUi.Card(scroller);
            string language = id["language:".Length..];
            var overview = LanguageOverviewUi.Read(this, new(language, p.Name));
            card.AddChild(WorkspaceUi.Text((p.IsPlayer ? "★ " : "") + overview.Option.Label, 21));
            card.AddChild(WorkspaceUi.Text($"{DirectoryRank(p.WorldRank)} · {DirectoryMetric(p)} · {DirectoryStatus(p.StatusKey)}"));
            overview.Draw(card);
            if (overview.Publisher != null && snapshot.Companies.Any(c => c.StableId == p.CompanyStableId))
            {
                var publisher = WorkspaceUi.ActionButton(overview.Publisher, () => ShowWorldCompanyDetails(snapshot, p.CompanyStableId));
                publisher.ClipText = true;
                publisher.TooltipText = overview.Publisher;
                card.AddChild(publisher);
            }
            return;
        }
        WorkspaceUi.Heading(body, (p.IsPlayer ? "★ " : "") + p.Name,
            $"{DirectoryCategory(p.Category)} · {DirectorySubtype(p)} · {DirectoryStatus(p.StatusKey)}");
        var actions = WorkspaceUi.Actions();
        body.AddChild(actions);
        if (snapshot.Companies.Any(c => c.StableId == p.CompanyStableId))
            actions.AddChild(WorkspaceUi.ActionButton(p.CompanyName, () => ShowWorldCompanyDetails(snapshot, p.CompanyStableId)));
        else if (!string.IsNullOrWhiteSpace(p.CompanyName))
            actions.AddChild(new Label { Text = p.CompanyName });
        if (p.IsPlayer && !string.IsNullOrWhiteSpace(p.JumpDesktopId) && p.Category is WorldProductCategory.Game or WorldProductCategory.Software)
            actions.AddChild(WorkspaceUi.ActionButton(DirectoryLabel("world_dir.manage"), () =>
                OpenProduct((p.Category == WorldProductCategory.Game ? "game:" : "soft:") + p.JumpDesktopId), true));
        var grid = DirectoryGrid(body);
        DirectoryField(grid, "world_dir.rank", DirectoryRank(p.WorldRank));
        DirectoryField(grid, "world_dir.category_rank", DirectoryRank(p.CategoryRank));
        DirectoryField(grid, "world_dir.coverage", DirectoryMetric(p));
        if (p.Category == WorldProductCategory.Software && p.DetailFacts.Any(f => f.Key == "business_model" && f.Value == "buyout") &&
            long.TryParse(p.DetailFacts.FirstOrDefault(f => f.Key == "orders").Value, out long orders) &&
            long.TryParse(p.DetailFacts.FirstOrDefault(f => f.Key == "refunds").Value, out long refunds))
            DirectoryField(grid, "ui.sales", DirectoryCount(orders - refunds));
        if (p.ActiveCount.HasValue && p.MetricUnitKey is not ("active_users" or "active_devices"))
            DirectoryField(grid, "world_dir.active", DirectoryActive(p));
        if (p.AdoptionIndex.HasValue && p.MetricUnitKey != "adoption_index")
            DirectoryField(grid, "world_dir.unit.adoption_index", DirectoryScore(p.AdoptionIndex));
        DirectoryField(grid, "world_dir.revenue", DirectoryAmount(p.Revenue));
        DirectoryField(grid, "ui.score", DirectoryScore(p.Rating));
        DirectoryField(grid, "world_dir.release", DirectoryMonth(p.ReleaseMonth));
        DirectoryField(grid, "dev.platform", DirectoryPlatform(p.PlatformOrTarget));
        DirectoryFacts(grid, p.DetailFacts);
    }
}
