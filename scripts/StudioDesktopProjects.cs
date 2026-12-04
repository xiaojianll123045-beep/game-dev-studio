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
            string date = p.Day == 0 ? "—" : Loc.TrF("date.year_month_fmt", p.Month / 12 + 1, p.Month % 12 + 1);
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
        WorkspaceUi.Heading(head, product.Name, product.Type);
        var actions = WorkspaceUi.Actions();
        head.AddChild(actions);
        actions.AddChild(WorkspaceUi.ActionButton(T("发送到桌面", "Send to desktop"), () => PinFile(id)));
        if (product.Software is { } r)
        {
            head.AddChild(WorkspaceUi.Text(SoftwareSalesSummary(r, BusinessDay)));
            head.AddChild(WorkspaceUi.Text(SoftwareCustomerReport(r)));
            actions.AddChild(WorkspaceUi.ActionButton(T("销量与维护", "Sales & maintenance"), () => ShowSoftwareRelease(r), true));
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
        if (!GameDevManager.IsMarketEdition(game))
        {
            body.AddChild(WorkspaceUi.Text(FollowupEffect(game.PostRelease)));
            return;
        }

        head.AddChild(WorkspaceUi.Text($"{ReleaseCatalogue.ReleaseInfo(game)}   ·   {T("销量", "Sales")} {game.Sales:N0}   ·   {T("评分", "Rating")} {game.ReleaseReviewScore:0}/100", 15));
        var derivatives = WorkspaceUi.Card(body);
        WorkspaceUi.Heading(derivatives, T("开发衍生作品", "Develop a follow-up"));
        var buttons = WorkspaceUi.Actions();
        derivatives.AddChild(buttons);
        foreach (var type in new[]
        {
            PostReleaseType.Sequel,
            PostReleaseType.Remaster,
            PostReleaseType.Expansion,
            PostReleaseType.ModKit,
            PostReleaseType.Port,
            PostReleaseType.ContentUpdate,
            PostReleaseType.SkinDLC,
            PostReleaseType.BugFixPatch
        })
        {
            var active = _devMgr.Projects.FirstOrDefault(x => x.BaseProject == game && x.PostRelease == type && !x.IsReleased);
            var b = WorkspaceUi.ActionButton(ProjectKind(type) + (active == null ? "" : T(" · 查看进度", " · View progress")), () =>
            {
                if (active != null)
                {
                    OpenProjectWorkspace(active);
                    return;
                }

                if (type == PostReleaseType.Sequel)
                {
                    OpenSequelWizard(game);
                    return;
                }

                _openPopup?.Close();
                _openPopup = new DevMenu(this);
                _openPopup.OpenDesktopFollowup(game, type);
            });
            buttons.AddChild(b);
            if (active == null && !GameDevManager.CanCreatePostRelease(type, game))
            {
                b.Disabled = true;
                b.TooltipText = GameDevManager.GetPostReleaseUnlockReq(type, game);
                derivatives.AddChild(WorkspaceUi.Text(ProjectKind(type) + " · " + b.TooltipText, 12, DeskMuted));
            }
        }

        GameSalesReport.AddTo(body, game, this);
    }
}
