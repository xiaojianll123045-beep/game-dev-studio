using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class ReleaseCatalogue
{
    private const int PageSize = 8;
    private int _visibleWorks = PageSize;
    private readonly Dictionary<GameProject, int> _visibleEditions = new();

    // Input order determines both group order and the order of editions within each group.
    internal void AddTo(Container parent, IEnumerable<GameProject> ordered, Action<GameProject> addRow, Action redraw)
    {
        var lineage = new EditionLineage();
        var groups = ordered.GroupBy(lineage.Root).ToArray();
        foreach (var group in groups.Take(_visibleWorks))
        {
            var root = group.Key;
            var first = group.Contains(root) ? root : group.First();
            addRow(first);
            var editions = group.Where(p => p != first).ToArray();
            if (editions.Length == 0) continue;
            bool expanded = _visibleEditions.TryGetValue(root, out int count);
            var toggle = WorkspaceUi.ActionButton(Loc.TrF(expanded ? "development.post.hide_editions" : "development.post.show_editions", editions.Length), () =>
            {
                if (expanded) _visibleEditions.Remove(root);
                else _visibleEditions[root] = PageSize;
                redraw();
            });
            parent.AddChild(toggle);
            if (!expanded) continue;
            foreach (var edition in editions.Take(count)) addRow(edition);
            AddMore(parent, editions.Length - count, () => { _visibleEditions[root] += PageSize; redraw(); });
        }
        AddMore(parent, groups.Length - _visibleWorks, () => { _visibleWorks += PageSize; redraw(); });
        if (_visibleWorks > PageSize && groups.Length > PageSize)
            parent.AddChild(WorkspaceUi.ActionButton(Loc.Tr("development.post.fewer"), () => { _visibleWorks = PageSize; redraw(); }));
    }

    private static void AddMore(Container parent, int remaining, Action click)
    {
        if (remaining > 0) parent.AddChild(WorkspaceUi.ActionButton(Loc.TrF("development.post.more", remaining), click));
    }

    internal static string ReleaseInfo(GameProject project, GameManager game)
    {
        int month = project.OriginalReleaseMonth;
        return $"{project.Platform.Name()} · {Loc.TrF("date.year_month_fmt", game.CalendarYearAt(month), month % 12 + 1)}";
    }

    internal static Label Title(GameProject project, int size)
    {
        var label = WorkspaceUi.Text(GameTitles.DisplayName(project), size);
        label.AutowrapMode = TextServer.AutowrapMode.Off;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        // Preserve the full title of legacy editions that exceed today's name limit.
        label.TooltipText = GameTitles.LimitName(project.Name) != project.Name ? project.Name : label.Text;
        label.MouseFilter = Control.MouseFilterEnum.Pass;
        return label;
    }
}
