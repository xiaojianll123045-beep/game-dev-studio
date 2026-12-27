using Godot;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

public partial class DragPanel
{
    internal static readonly Dictionary<string, float[]> WindowLayouts = new();
    internal static void LoadLayouts(JsonElement root)
    {
        WindowLayouts.Clear();
        if (!root.TryGetProperty(nameof(WindowLayouts), out var layouts) || layouts.ValueKind != JsonValueKind.Object) return;
        foreach (var entry in layouts.EnumerateObject())
        {
            if (entry.Value.ValueKind != JsonValueKind.Array || entry.Value.GetArrayLength() != 5) continue;
            var values = entry.Value.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out float x) ? x : float.NaN).ToArray();
            if (values.All(float.IsFinite) && values[2] > 0 && values[3] > 0) WindowLayouts[entry.Name] = values;
        }
    }

    private Button _minimizeAction, _closeAction;
    private Rect2 _restoreRect;
    private bool _maximized;
    internal string PageLayoutId { get; set; }
    internal System.Func<IEnumerable<string>> LegacyPageTitles { get; set; }
    private string LayoutKey => HasMeta("file_id") ? "file/" + GetMeta("file_id").AsString() :
        PageLayoutId != null ? "window/" + PageLayoutId :
        Name.ToString().StartsWith('@') ? null : Name.ToString();

    private void RememberLayout()
    {
        if (_compact || LayoutKey is not { } key) return;
        var rect = _maximized ? _restoreRect : new Rect2(Position, Size);
        WindowLayouts[key] = [rect.Position.X, rect.Position.Y, rect.Size.X, rect.Size.Y, _maximized ? 1 : 0];
        GlobalSettings.Save();
    }
    private void RestoreLayout()
    {
        if (!IsInstanceValid(this) || !IsInsideTree() || IsQueuedForDeletion() || _compact || LayoutKey is not { } key) return;
        if (!WindowLayouts.TryGetValue(key, out var v))
        {
            if (HasMeta("file_id") || LegacyPageTitles == null || !WindowLayouts.Keys.Any(k => k.StartsWith("page/"))) return;
            foreach (string title in LegacyPageTitles())
            {
                if (!WindowLayouts.Remove("page/" + title, out v)) continue;
                WindowLayouts[key] = v;
                GlobalSettings.Save();
                break;
            }
            if (v == null) return;
        }
        _restoreRect = new Rect2(v[0], v[1], v[2], v[3]);
        _maximized = v[4] == 1 && Resizable;
        Size = _restoreRect.Size.Min(ParentViewportBounds().Size);
        Position = _restoreRect.Position;
        FitToAvailableBounds();
    }
    private void ToggleMaximized()
    {
        if (!Resizable || _compact) return;
        if (!_maximized) _restoreRect = new Rect2(Position, Size);
        else { Size = _restoreRect.Size; Position = _restoreRect.Position; }
        _maximized = !_maximized;
        _dockX = _dockY = 0;
        _dragging = _resizing = false;
        FitToAvailableBounds();
        RememberLayout();
    }
    private void TitleMenu(Vector2 point)
    {
        var menu = new PopupMenu();
        AddChild(menu);
        void Action(string label, System.Action run, bool enabled = true)
        {
            int id = menu.ItemCount;
            menu.AddItem(label, id);
            menu.SetItemDisabled(id, !enabled);
            menu.IdPressed += selected => { if (selected == id) run(); };
        }
        void Dock(int side)
        {
            if (_maximized) ToggleMaximized();
            _dockX = side;
            FitToAvailableBounds();
            RememberLayout();
        }
        void Opacity(float alpha)
        {
            _openingFade?.Kill();
            _deskOpacity = Mathf.Clamp(alpha, .45f, 1);
            Modulate = new Color(Modulate, _deskOpacity);
        }
        Action(Loc.Tr("interface.window.minimize"), () => _minimizeAction.EmitSignal(BaseButton.SignalName.Pressed), IsInstanceValid(_minimizeAction));
        Action(Loc.Tr(_maximized ? "interface.window.restore" : "interface.window.maximize"), ToggleMaximized, Resizable);
        Action(Loc.Tr("menu.close"), () => UiEscape.Dismiss(this), HasMeta("ui_escape_close") && (!IsInstanceValid(_closeAction) || !_closeAction.Disabled));
        Action(Loc.Tr("interface.window.dock_left"), () => Dock(-1));
        Action(Loc.Tr("interface.window.dock_right"), () => Dock(1));
        string opacity = Loc.Tr("interface.window.opacity");
        Action(opacity + " −", () => Opacity(_deskOpacity - .1f));
        Action(opacity + " +", () => Opacity(_deskOpacity + .1f));
        Action(opacity + " 100%", () => Opacity(1));
        menu.PopupHide += menu.QueueFree;
        UiContextMenu.Open(menu, this, GetGlobalTransformWithCanvas() * point);
    }
}
