using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private sealed record StudioProduct(string Id, string Name, string Type, int Day, int Month, long? Sales, double? Rating, GameProject Game, SoftwareRelease Software);
    private IEnumerable<StudioProduct> StudioProducts()
    {
        foreach (var p in _devMgr.CompletedProjects.Concat(_devMgr.Projects).DistinctBy(p => p.DesktopId).Where(p => p.IsReleased))
        {
            bool market = GameDevManager.IsMarketEdition(p);
            int month = p.DesktopLaunchDay > 0 ? _calendar.MonthOf(p.DesktopLaunchDay) : p.OriginalReleaseMonth;
            int day = p.DesktopLaunchDay > 0 ? p.DesktopLaunchDay : market ? _calendar.Start(month) + 1 : 0;
            yield return new("game:" + p.DesktopId, GameTitles.DisplayName(p), ProjectKind(p.PostRelease), day, month, market ? p.Sales : null, market ? p.ReleaseReviewScore : null, p, null);
        }

        foreach (var r in _software.Library)
            yield return new("soft:" + r.Plan.DesktopId, r.Plan.Name, T("软件", "Software"), r.Plan.LaunchDay, _calendar.MonthOf(r.Plan.LaunchDay), r.Users, r.Rating, null, r);
    }

    private StudioProduct FindProduct(string id) => StudioProducts().FirstOrDefault(x => x.Id == id);
    private delegate TreeItem ProductRow(TreeItem parent, string id, string name, string type, string date, string sales, string rating, bool tile);
    private void RenderProductRows(TreeItem root, ProductRow row)
    {
        var catalogue = StudioProducts().Where(p => _archives == _files.Archived.Contains(p.Id) && (_productFilter.Selected != 1 || p.Game != null) && (_productFilter.Selected != 2 || p.Software != null));
        IOrderedEnumerable<StudioProduct> Sort<TValue>(Func<StudioProduct, TValue> key) => _files.Descending ? catalogue.OrderByDescending(key) : catalogue.OrderBy(key);
        var ordered = (_files.Sort switch
        {
            "name" => Sort(p => p.Name),
            "type" => Sort(p => p.Type),
            "sales" => Sort(p => p.Sales),
            "rating" => Sort(p => p.Rating),
            _ => Sort(p => p.Day)}).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var available = ordered.Select(p => p.Id).ToHashSet();
        string Parent(StudioProduct p) => p.Game is { BaseProject: { } source } g && !GameDevManager.UsesFullProduction(g) && available.Contains("game:" + source.DesktopId) ? "game:" + source.DesktopId : null;
        var children = ordered.Where(p => Parent(p) != null).ToLookup(Parent);
        var seen = new HashSet<string>();
        bool Matches(StudioProduct p) => p.Name.Contains(_fileSearch.Text, StringComparison.OrdinalIgnoreCase);
        var wanted = ordered.Where(Matches).Select(p => p.Id).ToHashSet();
        var byId = ordered.ToDictionary(p => p.Id);
        foreach (var p in ordered.Where(Matches))
        {
            var chain = new HashSet<string>();
            string up = Parent(p);
            while (up != null && chain.Add(up))
            {
                wanted.Add(up);
                up = Parent(byId[up]);
            }
        }

        void Add(StudioProduct p, TreeItem parent, bool showTile)
        {
            if (!wanted.Contains(p.Id) || !seen.Add(p.Id))
                return;
            string date = p.Day == 0 ? "—" : Loc.TrF("date.year_month_fmt", CalendarYearAt(p.Month), p.Month % 12 + 1);
            var item = row(parent, p.Id, p.Name, p.Type, date, p.Sales?.ToString("N0") ?? "—", p.Rating?.ToString("0") ?? "—", showTile);
            foreach (var child in children[p.Id])
                Add(child, item, true);
            if (item.GetFirstChild() != null)
                item.Collapsed = string.IsNullOrEmpty(_fileSearch.Text) && !_expandedWorks.Contains(p.Id);
        }

        foreach (var p in ordered.Where(p => Parent(p) == null))
            Add(p, root, true);
    }

    private void OpenProduct(string id)
    {
        if (FindProduct(id) is not { } product)
        {
            if (_devMgr.Projects.FirstOrDefault(p => "game:" + p.DesktopId == id && !p.IsReleased) is { } active)
            {
                OpenProjectWorkspace(active);
                return;
            }

            if (SoftwareWorkbenchProjects().FirstOrDefault(p => "soft:" + p.DesktopId == id) is { } app)
            {
                if (app == _software.Current)
                    ShowSoftwareProduction(app);
                else
                    ShowSoftwareLaunch(app);
                return;
            }

            FileMessage(T("这部作品已经不在当前存档中。", "This product is no longer in this career."));
            return;
        }

        if (_openPanels.OfType<DragPanel>().FirstOrDefault(w => Alive(w) && w.HasMeta("file_id") && w.GetMeta("file_id").AsString() == id) is { } existing)
        {
            existing.ShowOrRestore();
            RaiseManagementPanel(existing);
            return;
        }

        var p = CreateFileWindow(product.Name, id, new(765, 530));
        var body = WorkspaceUi.Stack();
        AddScroll(p).AddChild(body);
        var head = WorkspaceUi.Card(body, WorkspaceUi.Soft);
        head.AddChild(WorkspaceUi.Title(product.Type, size: "section"));
        var actions = WorkspaceUi.Actions();
        head.AddChild(actions);
        actions.AddChild(WorkspaceUi.ActionButton(T("发送到桌面", "Send to desktop"), () => PinFile(id)));
        if (product.Software is { } r)
        {
            int displayedDay = BusinessDay;
            var launchSummary = WorkspaceUi.Text(SoftwareSalesSummary(r, displayedDay));
            var customerSummary = WorkspaceUi.Text(SoftwareCustomerReport(r));
            head.AddChild(launchSummary);
            head.MoveChild(launchSummary, 1);
            head.AddChild(customerSummary);
            var softwareRefresh = new Timer { WaitTime = .3, Autostart = true };
            softwareRefresh.Timeout += () =>
            {
                if (!p.IsVisibleInTree() || displayedDay == BusinessDay) return;
                displayedDay = BusinessDay;
                launchSummary.Text = SoftwareSalesSummary(r, displayedDay);
                customerSummary.Text = SoftwareCustomerReport(r);
            };
            p.AddChild(softwareRefresh);
            var maintenance = WorkspaceUi.ActionButton(T("销量与维护", "Sales & maintenance"), () => ShowSoftwareRelease(r), true);
            actions.AddChild(maintenance);
            actions.MoveChild(maintenance, 0);
            actions.AddChild(WorkspaceUi.ActionButton(T("开发续作", "Develop sequel"), () =>
            {
                if (EnterStudioPack("software"))
                    ShowSideOrder(r);
            }));
            return;
        }

        var game = product.Game;
        if (game.BaseProject is { } parent)
            actions.AddChild(WorkspaceUi.ActionButton(T("打开原作", "Open predecessor"), () => OpenProduct("game:" + parent.DesktopId)));
        AddReleasePricingEntry(actions, game);
        if (!GameDevManager.IsMarketEdition(game))
        {
            body.AddChild(WorkspaceUi.Text(FollowupEffect(game.PostRelease)));
            return;
        }

        string SalesSummary() => $"{ReleaseCatalogue.ReleaseInfo(game, this)}   ·   {T("销量", "Sales")} {game.Sales:N0}   ·   {T("评分", "Rating")} {game.ReleaseReviewScore:0}/100";
        var salesSummary = WorkspaceUi.Text(SalesSummary(), 15);
        head.AddChild(salesSummary);
        head.MoveChild(salesSummary, 1);
        if (game.IncludedContent != null) body.AddChild(WorkspaceUi.Text(game.AnnualEditionContents()));
        var refreshInfluence = AddProjectInfluenceHistory(body, game);
        var derivatives = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(derivatives, T("开发衍生作品", "Develop a follow-up"));
        var buttons = new GridContainer { Columns = 1 };
        buttons.AddThemeConstantOverride("h_separation", UiTheme.Metric("gap"));
        buttons.AddThemeConstantOverride("v_separation", UiTheme.Metric("gap_card"));
        derivatives.AddChild(buttons);
        buttons.Resized += () => buttons.Columns = buttons.Size.X >= 480 ? 2 : 1;
        var followups = new List<(PostReleaseType Type, Button Button, Label Requirement)>();
        foreach (var type in new[]
        {
            PostReleaseType.Sequel,
            PostReleaseType.Remaster,
            PostReleaseType.GameOfTheYear,
            PostReleaseType.Expansion,
            PostReleaseType.ModKit,
            PostReleaseType.Port,
            PostReleaseType.ContentUpdate,
            PostReleaseType.SkinDLC,
            PostReleaseType.BugFixPatch
        })
        {
            var b = WorkspaceUi.ActionButton(ProjectKind(type), () =>
            {
                if (_devMgr.ActiveFollowup(game, type) is { } active)
                {
                    OpenProjectWorkspace(active);
                    return;
                }

                if (!GameDevManager.CanCreatePostRelease(type, game)) return;
                if (type == PostReleaseType.Sequel)
                {
                    OpenSequelWizard(game);
                    return;
                }

                _openPopup?.Close();
                _openPopup = new DevMenu(this);
                _openPopup.OpenDesktopFollowup(game, type);
            });
            var option = WorkspaceUi.Stack(UiTheme.Metric("gap_tight"));
            buttons.AddChild(option);
            b.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            option.AddChild(b);
            var requirement = WorkspaceUi.Text("", UiTheme.Size("caption"), DeskMuted);
            option.AddChild(requirement);
            followups.Add((type, b, requirement));
        }
        void RefreshFollowups()
        {
            foreach (var (type, button, requirement) in followups)
            {
                bool inProduction = _devMgr.ActiveFollowup(game, type) != null;
                var option = button.GetParent<Control>();
                option.Visible = inProduction || EraFollowup(type);
                if (!option.Visible) continue;
                button.Disabled = !inProduction && !GameDevManager.CanCreatePostRelease(type, game);
                string kind = ProjectKind(type);
                button.Text = inProduction ? kind + T(" · 查看进度", " · View progress") : kind;
                button.TooltipText = button.Disabled ? GameDevManager.GetPostReleaseUnlockReq(type, game) : "";
                requirement.Visible = button.Disabled;
                if (button.Disabled) requirement.Text = button.TooltipText;
            }
        }
        RefreshFollowups();
        AddCatalogueLicenses(body, game);
        var statement = GameSalesReport.AddTo(body, game, this);
        var salesSnapshot = SalesValues();
        var timer = new Timer { WaitTime = .3, Autostart = true };
        timer.Timeout += () => {
            if (!p.IsVisibleInTree()) return;
            refreshInfluence();
            if (IsTopManagementPanel(p) && !WorkspaceUi.HasPendingButtonPress(buttons)) RefreshFollowups();
            var current = SalesValues();
            if (salesSnapshot == current) return;
            salesSnapshot = current;
            salesSummary.Text = SalesSummary();
            statement.Text = GameSalesReport.Details(game);
        };
        p.AddChild(timer);

        (int Units, int Rating, float Revenue, GameSalesAccount Market, double? Gross, int? Receipts) SalesValues() =>
            (game.Sales, game.ReleaseReviewScore, game.Revenue, game.Market, game.Market?.Gross, game.Market?.Receipts.Count);
    }
}
