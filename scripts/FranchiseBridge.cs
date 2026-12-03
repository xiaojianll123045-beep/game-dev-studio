using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Map = Godot.Collections.Dictionary;
using Rows = Godot.Collections.Array<Godot.Collections.Dictionary>;

public partial class GameManager
{
    internal const string FranchiseSlot = "franchise_legacy";
    private Node _franchise;

    internal bool FranchiseAvailable => _franchise != null && GodotObject.IsInstanceValid(_franchise) && !_franchise.IsQueuedForDeletion();
    internal bool MountFranchise(Node entry)
    {
        if (FranchiseAvailable || entry == null || entry != GetNodeOrNull<Node>("DLC_" + FranchiseSlot)) return false;
        _franchise = entry;
        return true;
    }

    private ScrollContainer AddProjectTabs(DragPanel window)
    {
        var tabs = _projectTabs = new TabContainer { Name = "ProjectWorkspaceTabs", ClipContents = true };
        window.AddChild(tabs);
        tabs.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        tabs.OffsetLeft = UIScale * 15;
        tabs.OffsetRight = -UIScale * 15;
        tabs.OffsetTop = UIScale * (ManagementHeaderHeight + 8f);
        tabs.OffsetBottom = -UIScale * 12;
        tabs.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        tabs.AddThemeStyleboxOverride("tab_selected", ProjectTabStyle(WorkspaceUi.Accent));
        tabs.AddThemeStyleboxOverride("tab_unselected", ProjectTabStyle(WorkspaceUi.Soft));
        tabs.AddThemeStyleboxOverride("tab_hovered", ProjectTabStyle(WorkspaceUi.Soft.Lerp(WorkspaceUi.Accent, .1f)));
        tabs.AddThemeColorOverride("font_selected_color", Colors.White);
        tabs.AddThemeColorOverride("font_unselected_color", WorkspaceUi.Ink);
        tabs.AddThemeColorOverride("font_hovered_color", WorkspaceUi.Ink);
        tabs.AddThemeFontSizeOverride("font_size", 14);

        var scroll = new ScrollContainer { Name = "ProjectList" };
        tabs.AddChild(scroll);
        tabs.SetTabTitle(0, Loc.Tr("franchise.project_tab"));
        _projectFranchisePage = new VBoxContainer { Name = "FranchisePage" };
        tabs.AddChild(_projectFranchisePage);
        tabs.SetTabTitle(ProjectFranchiseTab, Loc.Tr("franchise.title"));
        tabs.TabChanged += index =>
        {
            if (index == ProjectFranchiseTab && FranchiseAvailable) _franchise.Call("open_desk");
            else if (index == 0) RegisterLesson(scroll, "projects", "manual.production");
        };
        return scroll;
    }

    private static StyleBoxFlat ProjectTabStyle(Color fill)
    {
        var style = Theme.Panel(fill, null, 5);
        style.ContentMarginLeft = style.ContentMarginRight = 12;
        style.ContentMarginTop = style.ContentMarginBottom = 6;
        return style;
    }

    internal VBoxContainer OpenFranchiseDesk()
    {
        if (!FranchiseAvailable || !HasStudioClock) return null;
        if (!IsInstanceValid(_projectWindow) || _projectWindow.IsQueuedForDeletion() ||
            !IsInstanceValid(_projectTabs) || _projectTabs.CurrentTab != ProjectFranchiseTab ||
            !IsTopManagementPanel(_projectWindow))
            ShowProjectPanel();
        if (_projectTabs.CurrentTab != ProjectFranchiseTab) _projectTabs.CurrentTab = ProjectFranchiseTab;
        return _projectFranchisePage;
    }

    private void RestoreExpansionProgress()
    {
        if (FranchiseAvailable) _franchise.Call("restore_slot");
        if (FoundryAvailable) GetNodeOrNull<Node>("DLC_" + FoundrySlot)?.Call("restore_achievements");
    }

    private void SettleFranchiseMonth()
    {
        if (FranchiseAvailable && HasStudioClock) _franchise.Call("close_month", GameMonth);
    }

    internal double FranchiseMarketDemand(GameProject project, string corporateId, int age, int month)
    {
        if (!FranchiseAvailable) return 1;
        string id = corporateId == null ? "hq/" + project.PlatformCatalogId : "group/" + corporateId;
        var result = _franchise.Call("sales_factor", id, age, month);
        double factor = result.VariantType is Variant.Type.Float or Variant.Type.Int ? result.AsDouble() : 1;
        return double.IsFinite(factor) ? Math.Clamp(factor, .72, 1.55) : 1;
    }

    internal Rows FranchiseCatalog()
    {
        var rows = new Rows();
        if (!FranchiseAvailable || !HasStudioClock) return rows;
        foreach (var project in _devMgr.CompletedProjects.Concat(_devMgr.Projects).DistinctBy(project => project.PlatformCatalogId))
        {
            if (!GameDevManager.IsMarketEdition(project) || project.PostRelease == PostReleaseType.Port || string.IsNullOrWhiteSpace(project.Name)) continue;
            rows.Add(new Map { ["id"] = "hq/" + project.PlatformCatalogId, ["title"] = GameTitles.DisplayName(project), ["source"] = "",
                ["ready"] = project.IsReleased, ["month"] = project.OriginalReleaseMonth, ["score"] = project.ReleaseReviewScore,
                ["genre"] = (int)project.Genre, ["sales"] = project.Sales, ["revenue"] = (long)project.Revenue,
                ["cost"] = project.DevelopmentCost, ["active"] = !project.IsReleased || project.MonthsOnMarket < project.SalesLifetimeMonths });
        }
        AppendGroupCatalog(rows);
        return rows;
    }

    internal bool CommitFranchise(string expected, string next, long income, long expense)
    {
        if (!FranchiseAvailable || !HasStudioClock || ScriptSlot.GetValueOrDefault(FranchiseSlot, "") != expected ||
            next.Length is < 2 or > 750_000 || income is < 0 or > 100_000_000 || expense is < 0 or > 100_000_000 ||
            expense > CorporateCashAvailable + income) return false;
        try
        {
            using var json = JsonDocument.Parse(next);
            if (json.RootElement.ValueKind != JsonValueKind.Object) return false;
        }
        catch (JsonException) { return false; }

        ScriptSlot[FranchiseSlot] = next;
        string label = Loc.Tr("franchise.title");
        if (income > 0) _res.EarnMoney(income, "franchise_receipts", label);
        if (expense > 0) _res.SpendMoney(expense, "franchise_operations", label);
        return true;
    }

    internal void NotifyFranchise(string seriesId, string dealId, string series, bool stock)
    {
        if (!FranchiseAvailable || !HasStudioClock) return;
        string valid = stock ? "defect" : "review";
        QueueStudioEvent($"franchise:{seriesId}:{dealId}:{valid}",
            () => FranchiseAvailable && _franchise.Call("pending_decision", seriesId, dealId, stock).AsBool(),
            Loc.Tr("franchise.title"), Loc.TrF(stock ? "franchise.task_goods" : "franchise.task_review", series), DeskTeal,
            StudioOption(Loc.Tr("franchise.task"), () =>
            {
                if (OpenFranchiseDesk() != null) _franchise.Call("open_production", seriesId);
            }));
    }

    internal void OfferFranchiseEnding(string id, string detail)
    {
        if (FranchiseAvailable && VictoryManager.IsFranchiseEnding(id)) Endings.OfferExpansionEnding(id, detail);
    }
}

public partial class ModBridge
{
    public bool franchise_mount(Node entry) => _gm?.MountFranchise(entry) == true;
    public VBoxContainer franchise_open() => _gm?.OpenFranchiseDesk();
    public int franchise_month() => _gm?.GameMonth ?? 0;
    public long franchise_cash() => _gm?.CorporateCashAvailable ?? 0;
    public Rows franchise_catalog() => _gm?.FranchiseCatalog() ?? new();
    public bool franchise_commit(string expected, string next, long income, long expense) => _gm?.CommitFranchise(expected, next, income, expense) == true;
    public void franchise_notify(string seriesId, string dealId, string title, bool stock) => _gm?.NotifyFranchise(seriesId, dealId, title, stock);
    public void franchise_ending(string id, string detail) => _gm?.OfferFranchiseEnding(id, detail);
}
