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

    internal bool FranchiseAvailable => DlcManager.IsDlcEnabled(FranchiseSlot) &&
        _franchise != null && GodotObject.IsInstanceValid(_franchise) && !_franchise.IsQueuedForDeletion();
    internal bool MountFranchise(Node entry)
    {
        if (!DlcManager.IsDlcEnabled(FranchiseSlot) || FranchiseAvailable || entry == null ||
            entry != GetNodeOrNull<Node>("DLC_" + FranchiseSlot)) return false;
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
            if (index == ProjectFranchiseTab)
            {
                RegisterProjectFranchiseGuide(window);
                if (FranchiseAvailable) _franchise.Call("open_desk");
            }
            else if (index == 0) RegisterLesson(window, "projects", "manual.production");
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

    private string _indexedFranchiseSlot;
    private readonly HashSet<string> _franchiseWorks = new(StringComparer.Ordinal);
    private bool _franchiseIndexUnreadable;

    // The DLC owns the contracts. Read its saved terms even when the package is absent.
    private readonly Dictionary<string, double> _franchiseGamesBlockedUntil = new(StringComparer.Ordinal);

    private static double GameRightsBlockedUntil(JsonElement series)
    {
        double until = -1;
        if (!series.TryGetProperty("deals", out var deals)) return until;
        // The DLC checks a new game as worldwide and exclusive, so every region overlaps.
        foreach (var deal in deals.EnumerateArray())
        {
            if (deal.GetProperty("kind").GetString() != "games" ||
                deal.GetProperty("phase").GetString() is "returned" or "cancelled") continue;
            switch (deal.GetProperty("mode").GetString())
            {
                case "sale": return double.PositiveInfinity;
                case "license":
                case "joint":
                    until = Math.Max(until, deal.GetProperty("expiry").GetDouble());
                    break;
            }
        }
        return until;
    }

    private void IndexFranchiseRights()
    {
        var slot = ScriptSlot.GetValueOrDefault(FranchiseSlot, "");
        if (slot == _indexedFranchiseSlot) return;
        _indexedFranchiseSlot = slot;
        _franchiseWorks.Clear();
        _franchiseGamesBlockedUntil.Clear();
        _franchiseIndexUnreadable = false;
        if (string.IsNullOrEmpty(slot)) return;
        try
        {
            using var doc = JsonDocument.Parse(slot);
            foreach (var series in doc.RootElement.GetProperty("series").EnumerateArray())
            {
                double until = GameRightsBlockedUntil(series);
                foreach (var work in series.GetProperty("works").EnumerateArray())
                {
                    string id = work.GetProperty("id").GetString() ?? throw new JsonException("Missing franchise work ID");
                    _franchiseWorks.Add(id);
                    if (until >= 0 && id.StartsWith("hq/", StringComparison.Ordinal)) _franchiseGamesBlockedUntil[id[3..]] = until;
                }
            }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        { _franchiseIndexUnreadable = true; }
    }

    private bool FranchiseHoldsWork(string catalogId)
    {
        IndexFranchiseRights();
        return _franchiseIndexUnreadable || _franchiseWorks.Contains("hq/" + catalogId);
    }

    private HashSet<string> RestrictedFranchiseFamilies()
    {
        IndexFranchiseRights();
        if (_franchiseGamesBlockedUntil.Count == 0) return null;
        return CatalogueWorks().Where(p => _franchiseGamesBlockedUntil.TryGetValue(p.PlatformCatalogId, out var until) && GameMonth < until)
            .Select(CatalogueFamily).ToHashSet(StringComparer.Ordinal);
    }

    internal IEnumerable<GameProject> FranchiseGameSources(IEnumerable<GameProject> sources)
    {
        var restricted = RestrictedFranchiseFamilies();
        return restricted == null ? sources : sources.Where(p => !restricted.Contains(CatalogueFamily(p)));
    }

    internal bool HasFranchiseGameRights(GameProject source, string ipName = null)
    {
        if (source == null) return true;
        var restricted = RestrictedFranchiseFamilies();
        if (restricted == null) return true;
        return !restricted.Contains(CatalogueFamily(source));
    }

    internal Rows FranchiseCatalog()
    {
        var rows = new Rows();
        if (!FranchiseAvailable || !HasStudioClock) return rows;
        var licensed = CatalogueWorks().Where(p => p.CatalogueLicenses?.Any(Outstanding) == true).Select(CatalogueFamily).ToHashSet();
        foreach (var project in _devMgr.CompletedProjects.Concat(_devMgr.Projects).DistinctBy(project => project.PlatformCatalogId))
        {
            if (!GameDevManager.IsMarketEdition(project) || project.PostRelease is PostReleaseType.Port or PostReleaseType.GameOfTheYear || string.IsNullOrWhiteSpace(project.Name)) continue;
            if (licensed.Count > 0 && licensed.Contains(CatalogueFamily(project))) continue;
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
            OpenPending(() =>
            {
                if (OpenFranchiseDesk() != null) _franchise.Call("open_production", seriesId);
            }, Loc.Tr("franchise.task")));
    }

}

public partial class ModBridge
{
    public bool franchise_mount(Node entry) => DecisionReadOnly ? false : (_gm?.MountFranchise(entry) == true);
    public VBoxContainer franchise_open() => DecisionReadOnly ? null : (_gm?.OpenFranchiseDesk());
    public int franchise_month() => _gm?.GameMonth ?? 0;
    public long franchise_cash() => _gm?.CorporateCashAvailable ?? 0;
    public Rows franchise_catalog() => _gm?.FranchiseCatalog() ?? new();
    public bool franchise_commit(string expected, string next, long income, long expense) => DecisionReadOnly ? false : (_gm?.CommitFranchise(expected, next, income, expense) == true);
    public void franchise_notify(string seriesId, string dealId, string title, bool stock) { if (!DecisionReadOnly) _gm?.NotifyFranchise(seriesId, dealId, title, stock); }
    // Retained for already-published DLC scripts; the host no longer offers these routes.
    public void franchise_ending(string id, string detail) { }
}
