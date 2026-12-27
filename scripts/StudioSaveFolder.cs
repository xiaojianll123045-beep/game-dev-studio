using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal partial class StudioSaveFolder : DragPanel
{
    private StudioExplorerView _view;
    private StudioFileTree _files;
    private Button _emptyCreate, _newFile;
    private readonly List<StudioSaveLibrary.Entry> _ordered = new();
    private bool _allowDraft, _saving;
    private Label _status;
    private LineEdit _editor;
    private TreeItem _editingRow;
    private Button _rename, _open, _delete;
    private Action<StudioSaveLibrary.Entry, Action<string>, Action> _deleteEntry;
    private readonly Dictionary<string, StudioSaveLibrary.Entry> _entries = new();
    private Action<StudioSaveLibrary.Entry> _activate;
    private string _lastClick;
    private ulong _clickTime;
    private string Selected => _files.GetSelected()?.GetMetadata(0).AsString();
    internal bool Editing => IsInstanceValid(_editor);

    internal void Build(Action<StudioSaveLibrary.Entry> activate, Action close, bool canCreate = true, bool saving = false, Action numberedSlots = null,
        Action<StudioSaveLibrary.Entry, Action<string>, Action> deleteEntry = null)
    {
        _deleteEntry = deleteEntry;
        _activate = activate; _allowDraft = canCreate; _saving = saving;
        string title = Loc.Tr(saving ? "ui.save_title" : "home.saves");
        var body = WorkspaceUi.SheetBody(this, title, close, out _);
        body.SizeFlagsVertical = SizeFlags.ExpandFill;
        _view = new StudioExplorerView(body, "SaveFiles", multiple: false);
        _view.Address.Text = Loc.UiText("桌面", "Desktop") + (Loc.IsRTL ? "   ‹   " : "   ›   ") + Loc.Tr("home.saves");
        _view.Address.Editable = false;
        _view.Address.AddThemeColorOverride("font_uneditable_color", WorkspaceUi.Ink);
        _view.Search.PlaceholderText = Loc.UiText("搜索 ", "Search ") + Loc.Tr("home.saves");
        _view.Search.TextChanged += _ => Render(Selected);
        var tools = _view.Commands;
        if (canCreate)
        {
            _newFile = WorkspaceUi.ActionButton(Loc.Tr("home.new_file"), CreateFile, true); tools.AddChild(_newFile);
            _emptyCreate = _view.AddEmptyAction(Loc.Tr("home.new_file"), CreateFile);
        }
        if (numberedSlots != null) tools.AddChild(WorkspaceUi.ActionButton(Loc.Tr("set.save_slot"), numberedSlots));
        _open = WorkspaceUi.ActionButton(Loc.Tr(saving ? "ui.save_btn" : "ui.load_btn"), Open); tools.AddChild(_open);
        _rename = WorkspaceUi.ActionButton(Loc.Tr("menu.rename"), BeginRename); tools.AddChild(_rename);
        _delete = WorkspaceUi.ActionButton(Loc.Tr("interface.save.delete_career"), () =>
        {
            if (Selected is string path && _entries.TryGetValue(path, out var entry)) ConfirmDelete(entry);
        }, caution: true);
        tools.AddChild(_delete);
        _files = _view.List; _files.Columns = 2;
        _view.Column(0, Loc.Tr("home.filename"), 3); _view.Column(1, Loc.Tr("home.recent") + " ▾", 2);
        _files.SetColumnCustomMinimumWidth(1, 134);
        _files.ItemSelected += () => {
            if (Selected != _lastClick) _lastClick = null;
            UpdateButtons();
        };
        _files.Context = pos => {
            var item = _files.GetItemAtPosition(pos);
            if (item != null) item.Select(0);
            ShowContext(item?.GetMetadata(0).AsString(), canCreate, _files.GetGlobalTransformWithCanvas() * pos);
        };
        if (!saving) _files.ItemActivated += Open;
        _files.GuiInput += ev => {
            if (ev is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F2 }) { BeginRename(); _files.AcceptEvent(); }
            if (ev is not InputEventMouseButton { Pressed: true } m) return;
            if (m.ButtonIndex != MouseButton.Left) { _lastClick = null; return; }
            if (_files.GetColumnAtPosition(m.Position) != 0) { _lastClick = null; return; }
            var item = _files.GetItemAtPosition(m.Position);
            string path = item?.GetMetadata(0).AsString();
            ulong now = Time.GetTicksMsec();
            if (!m.DoubleClick && path != null && path == _lastClick && now - _clickTime > 550)
                Callable.From(() => {
                    if (IsInstanceValid(this) && IsVisibleInTree() && Selected == path) BeginRename();
                }).CallDeferred();
            _lastClick = path; _clickTime = now;
        };
        _status = _view.Status;
        _status.AutowrapMode = TextServer.AutowrapMode.Off;
        _status.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        tools.Resized += FitCommands;
        _files.Resized += UpdateEditorGeometry;
        foreach (var bar in _files.GetChildren(includeInternal: true).OfType<ScrollBar>())
            bar.ValueChanged += _ => UpdateEditorGeometry();
        Refresh(saving ? StudioSaveLibrary.ActivePath : null);
    }

    internal void Refresh(string select = null)
    {
        select ??= Selected;
        _ordered.Clear(); _ordered.AddRange(StudioSaveLibrary.List());
        Render(select);
    }
    private void Render(string select)
    {
        CancelRename(); _files.Clear(); _entries.Clear(); _lastClick = null;
        var root = _files.CreateItem();
        TreeItem preferred = null;
        foreach (var entry in _ordered.Where(e => e.Name.Contains(_view.Search.Text, StringComparison.OrdinalIgnoreCase)))
        {
            _entries.Add(entry.Path, entry);
            var item = _files.CreateItem(root);
            bool ironman = StudioSaveLibrary.IsIronmanPath(entry.Path);
            item.SetText(0, ironman ? Loc.TrF("ironman.entry", entry.Name) : entry.Name); item.SetMetadata(0, entry.Path);
            item.SetIcon(0, StudioExplorerView.Icon(entry.Draft ? "text" : "disk")); item.SetIconMaxWidth(0, 23);
            item.SetText(1, new DateTime(entry.Time, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            for (int col = 0; col < 2; col++) item.SetTooltipText(col, entry.Name + "\n" + entry.Summary);
            if (!entry.Valid && !entry.Draft) item.SetCustomColor(0, WorkspaceUi.Warn);
            if (entry.Path == select || preferred == null && (entry.Valid || _allowDraft && entry.Draft)) preferred = item;
        }
        (preferred ?? root.GetFirstChild())?.Select(0);
        bool empty = _ordered.Count == 0;
        _view.SetEmpty(_entries.Count > 0 ? null : empty ? Loc.UiText("此文件夹为空。", "This folder is empty.") : Loc.UiText("没有匹配的项目。", "No matching items."));
        if (_allowDraft) { _emptyCreate.Visible = empty; _newFile.Visible = !empty; }
        _open.Visible = _rename.Visible = !empty;
        _delete.Visible = !empty;
        FitCommands();
        UpdateButtons();
    }
    private void FitCommands()
    {
        var tools = _view.Commands;
        var buttons = new[] { _newFile, _open, _rename, _delete }.Where(b => b != null && b.Visible).ToArray();
        if (buttons.Length == 0 || tools.Size.X <= 0) return;
        float perButton = Mathf.Floor((tools.Size.X - tools.GetThemeConstant("h_separation") * (buttons.Length - 1)) / buttons.Length);
        var widths = buttons.Select(button => Mathf.Ceil(button.GetThemeFont("font")
            .GetStringSize(button.Text, fontSize: button.GetThemeFontSize("font_size")).X +
            button.GetThemeStylebox("normal").GetMinimumSize().X)).ToArray();
        bool compact = widths.Sum() > perButton * buttons.Length;
        for (int i = 0; i < buttons.Length; i++)
        {
            var button = buttons[i];
            button.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            button.TooltipText = compact ? button.Text : "";
            button.CustomMinimumSize = new(compact ? Mathf.Min(perButton, widths[i]) : widths[i], button.CustomMinimumSize.Y);
        }
    }

    private void UpdateButtons()
    {
        var entry = Selected is string path ? _entries.GetValueOrDefault(path) : null;
        _rename.Disabled = entry == null || StudioSaveLibrary.B10IsAcquisitionCheckpoint(entry.Path); _open.Disabled = !CanOpen(entry);
        _delete.Disabled = entry == null;
        string count = Loc.UiText($"{_entries.Count} 个项目", Loc.InlineFormat($"{_entries.Count} items"));
        ShowError(entry == null ? count : $"{count}    ·    {entry.Summary}");
    }
    internal void ShowError(string message) => _status.Text = _status.TooltipText = message;

    internal void CreateFile()
    {
        try { string path = StudioSaveLibrary.Create(); _view.Search.Text = ""; Refresh(path); _files.GrabFocus(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { ShowError(Loc.Tr("save.write_failed")); }
    }
    private bool CanOpen(StudioSaveLibrary.Entry entry) => entry != null && (_saving
        ? entry.Slot != 0 && !StudioSaveLibrary.IsIronmanPath(entry.Path) && !StudioSaveLibrary.B10IsAcquisitionCheckpoint(entry.Path)
        : entry.Valid || (_allowDraft && entry.Draft));

    private void Open()
    {
        if (!Editing && Selected is string path && _entries.TryGetValue(path, out var entry) && CanOpen(entry)) _activate(entry);
    }
    private void ShowContext(string path, bool canCreate, Vector2 point)
    {
        var menu = new PopupMenu(); AddChild(menu);
        if (path != null) { menu.AddItem(_open.Text, 0); menu.SetItemDisabled(0, _open.Disabled); menu.AddItem(Loc.Tr("menu.rename"), 1); menu.SetItemDisabled(1, _rename.Disabled); }
        if (path != null) menu.AddItem(Loc.Tr("interface.save.delete_career"), 3);
        if (canCreate) menu.AddItem(Loc.Tr("home.new_file"), 2);
        if (menu.ItemCount == 0) { menu.QueueFree(); return; }
        menu.IdPressed += id => { if (id == 0) Open(); else if (id == 1) BeginRename(); else if (id == 3) { if (_entries.TryGetValue(path, out var entry)) ConfirmDelete(entry); } else CreateFile(); };
        menu.PopupHide += menu.QueueFree;
        UiContextMenu.Open(menu, this, point, _files);
    }
    private void ConfirmDelete(StudioSaveLibrary.Entry entry)
    {
        CancelRename();
        void Deleted() { Refresh(); _files.GrabFocus(); }
        if (_deleteEntry != null) _deleteEntry(entry, ShowError, Deleted);
        else CareerDeleteDialog.Show(this, entry.Name, entry.Month, current: false, () =>
        {
            if (CareerDeleteDialog.TryDelete(entry, ShowError)) Deleted();
        });
    }

    private void BeginRename()
    {
        if (Editing || _rename.Disabled || _files.GetSelected() is not { } row || !_entries.TryGetValue(row.GetMetadata(0).AsString(), out var entry)) return;
        var field = new LineEdit { Name = "SaveFileName", Text = entry.Name };
        GameManager.StyleBusinessInput(field); field.CustomMinimumSize = Vector2.Zero;
        _editor = field;
        _editingRow = row;
        _files.AddChild(field); UpdateEditorGeometry(); field.GrabFocus(); field.SelectAll();
        void Commit(bool submitted)
        {
            if (_editor != field || !IsVisibleInTree()) return;
            try
            {
                string select = submitted ? entry.Path : Selected;
                string name = field.Text.Trim();
                string newPath = StudioSaveLibrary.Rename(entry, name);
                if (select == null || select == entry.Path)
                {
                    select = newPath;
                    if (!name.Contains(_view.Search.Text, StringComparison.OrdinalIgnoreCase)) _view.Search.Text = "";
                }
                Refresh(select);
                if (submitted) _files.GrabFocus();
            }
            catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
            {
                row.Select(0);
                _files.ScrollToItem(row);
                UpdateButtons();
                UpdateEditorGeometry();
                ShowError(Loc.Tr("home.bad_name"));
                field.GrabFocus();
                field.SelectAll();
            }
        }
        field.TextSubmitted += _ => Commit(submitted: true);
        field.FocusExited += () => Callable.From(() => {
            if (IsInstanceValid(this) && IsVisibleInTree() && !IsQueuedForDeletion() &&
                _editor == field && IsInstanceValid(field) && !field.HasFocus() &&
                field.GetFocusModeWithOverride() != FocusModeEnum.None) Commit(submitted: false);
        }).CallDeferred();
        field.GuiInput += ev => {
            if (ev is not InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false }) return;
            field.AcceptEvent();
            CancelRename();
        };
    }
    private void UpdateEditorGeometry()
    {
        if (!Editing || !IsInstanceValid(_editingRow)) return;
        var rect = _files.GetItemAreaRect(_editingRow, 0);
        _editor.Size = new(rect.Size.X, Math.Max(30, rect.Size.Y));
        _editor.Position = rect.Position;
    }
    internal bool CancelRename()
    {
        if (!Editing) return false;
        var field = _editor;
        bool restoreFocus = field.HasFocus();
        _editor = null;
        _editingRow = null;
        field.Hide();
        field.QueueFree();
        if (restoreFocus) _files.GrabFocus();
        return true;
    }
}
