using Godot;
using System;
using System.Collections.Generic;

// One pair of drop targets per snapshot. Drag IDs are only valid within this view.
internal sealed class IndoorStudioTeamList
{
    private readonly Dictionary<string, (string TeamId, int Index)> _sources = new();
    private readonly Action<string, int> _edit;
    private readonly int _count;
    private readonly VBoxContainer _left, _right;
    private readonly ColorRect _line;

    internal IndoorStudioTeamList(ScrollContainer left, ScrollContainer right, int count, Action<string, int> edit)
    {
        _count = count;
        _edit = edit;
        _line = new ColorRect { Color = WorkspaceUi.Accent, MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        _left = BuildColumn(left, false);
        _right = BuildColumn(right, true);
        var overlay = new Node2D { ZIndex = 1 };
        _right.AddChild(overlay);
        overlay.AddChild(_line);
    }

    internal void ShowEmpty(bool assigned, string text)
    {
        var label = WorkspaceUi.Text(text, color: WorkspaceUi.Muted);
        label.MouseFilter = Control.MouseFilterEnum.Ignore;
        (assigned ? _right : _left).AddChild(label);
    }

    private VBoxContainer BuildColumn(ScrollContainer scroll, bool assigned)
    {
        var list = WorkspaceUi.Stack(6);
        list.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        list.MouseFilter = Control.MouseFilterEnum.Stop;
        scroll.AddChild(list);
        BindDrop(list, default, assigned);
        return list;
    }

    internal void Add(string teamId, string name, string details, int index,
        string transferText, string upText, string downText)
    {
        bool assigned = index >= 0;
        var list = assigned ? _right : _left;
        var row = new PanelContainer { MouseDefaultCursorShape = Control.CursorShape.Drag, FocusMode = Control.FocusModeEnum.All };
        row.AddThemeStyleboxOverride("panel", UiTheme.Box("card", "Fieldnotes"));
        list.AddChild(row);
        var content = WorkspaceUi.Stack(4);
        content.MouseFilter = Control.MouseFilterEnum.Ignore;
        row.AddChild(content);
        var title = WorkspaceUi.Text(assigned ? $"{index + 1}.  {name}" : name, color: assigned ? WorkspaceUi.Accent : WorkspaceUi.Ink);
        title.MouseFilter = Control.MouseFilterEnum.Ignore;
        content.AddChild(title);
        var info = WorkspaceUi.Text(details, color: WorkspaceUi.Muted);
        info.MouseFilter = Control.MouseFilterEnum.Ignore;
        info.Visible = !string.IsNullOrEmpty(details);
        content.AddChild(info);
        var actions = WorkspaceUi.Actions();
        actions.MouseFilter = Control.MouseFilterEnum.Ignore;
        content.AddChild(actions);
        void Transfer() => _edit(teamId, assigned ? -1 : _count);
        actions.AddChild(WorkspaceUi.ActionButton(transferText, Transfer, !assigned));
        if (assigned)
        {
            var up = WorkspaceUi.ActionButton(upText, () => _edit(teamId, index - 1));
            var down = WorkspaceUi.ActionButton(downText, () => _edit(teamId, index + 1));
            up.Disabled = index == 0;
            down.Disabled = index + 1 == _count;
            actions.AddChild(up);
            actions.AddChild(down);
        }
        row.GuiInput += e => {
            if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true, DoubleClick: true } ||
                e is InputEventKey { Pressed: true, Echo: false } && e.IsActionPressed("ui_accept"))
            {
                row.AcceptEvent();
                Transfer();
            }
        };
        string token = $"studio-team/{row.GetInstanceId()}";
        _sources[token] = (teamId, index);
        BindDrop(row, Callable.From<Vector2, Variant>(_ => {
            var preview = new PanelContainer { Theme = UiTheme.Current, MouseFilter = Control.MouseFilterEnum.Ignore };
            preview.AddThemeStyleboxOverride("panel", UiTheme.Box("card", "Fieldnotes"));
            var label = WorkspaceUi.Text(name);
            label.CustomMinimumSize = new(210, 0);
            preview.AddChild(label);
            row.SetDragPreview(preview);
            return token;
        }), assigned);
    }

    private void BindDrop(Control target, Callable drag, bool assigned)
    {
        bool Handle(Vector2 position, Variant data, bool commit)
        {
            if (data.VariantType != Variant.Type.String || !_sources.TryGetValue(data.AsString(), out var source)) return false;
            int destination = -1;
            if (assigned)
            {
                var scroll = _right.GetParent<ScrollContainer>();
                float y = position.Y + (target == _right ? 0 : target.Position.Y);
                float viewportY = y + _right.Position.Y;
                if (!commit && scroll.Size.Y > 80)
                {
                    if (viewportY < 24) scroll.ScrollVertical -= 8;
                    else if (viewportY > scroll.Size.Y - 24) scroll.ScrollVertical += 8;
                }
                int gap = 0;
                float lineY = 0;
                foreach (var child in _right.GetChildren())
                {
                    if (child is not PanelContainer row) continue;
                    if (y < row.Position.Y + row.Size.Y / 2) break;
                    lineY = row.Position.Y + row.Size.Y;
                    gap++;
                }
                // The backend takes a final index, not a gap in the pre-removal list.
                destination = gap - (source.Index >= 0 && source.Index < gap ? 1 : 0);
                _line.Position = new(0, lineY);
                _line.Size = new(_right.Size.X, 3);
                _line.Visible = !commit && destination != source.Index;
            }
            else _line.Hide();
            if (destination == source.Index) return false;
            if (commit) _edit(source.TeamId, destination);
            return true;
        }
        target.MouseExited += () => _line.Hide();
        target.SetDragForwarding(drag,
            Callable.From<Vector2, Variant, bool>((p, d) => Handle(p, d, false)),
            Callable.From<Vector2, Variant>((p, d) => { Handle(p, d, true); }));
    }
}
