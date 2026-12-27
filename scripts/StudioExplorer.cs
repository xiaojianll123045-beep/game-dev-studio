using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

public partial class GameManager
{
    private DragPanel _explorer;
    private StudioFileTree _fileList;
    private StudioExplorerView _fileView;
    private ScrollContainer _tilesScroll;
    private HFlowContainer _fileTiles;
    private LineEdit _address, _fileSearch;
    private Label _fileStatus;
    private Button _backButton, _forwardButton, _viewButton, _filterArchive;
    private OptionButton _productFilter;
    private string _folder, _folderPath, _fileSelection;
    private bool _archives, _buildingRows;
    private readonly HashSet<string> _explorerPicked = new(), _desktopPicked = new();
    private readonly List<string> _rowOrder = new();
    private Button _copyFiles, _cutFiles, _pasteFiles;
    private string _folderStatus;
    private Label _dragAction;
    private (int day, int gameCount, int softwareCount) _catalogueVersion;
    private readonly Stack<string> _back = new(), _forward = new();
    private readonly HashSet<string> _expandedWorks = new();
    private readonly Dictionary<string, DragPanel> _notes = new();
    private void RefreshFiles()
    {
        if (Alive(_iconGrid))
            RenderDesktopIcons();
        if (Alive(_explorer))
        {
            if (_files.Kind(_folder) == null || _folder != "trash" && _files.Inside(_folder, "trash"))
                Navigate("desktop", false);
            else
            {
                string path = _files.Path(_folder);
                if (path != _folderPath) _address.Text = _folderPath = path;
                RenderFolder();
            }
        }
    }

    private static bool IsProductKey(string id) => id?.StartsWith("game:") == true || id?.StartsWith("soft:") == true;
    private void OpenFile(string id)
    {
        if (!CanUseDeskWindows || id == null)
            return;
        var visited = new HashSet<string>();
        while (_files.Kind(id) == "link")
        {
            if (_files.Inside(id, "trash") || !visited.Add(id))
            {
                FileMessage(T("请先还原文件或修复快捷方式。", "Restore the file or repair its shortcut first."));
                return;
            }

            id = _files.Get(id).Target;
            if (id == null)
                break;
        }

        if (id == null || _files.Inside(id, "trash") && id != "trash")
        {
            FileMessage(T("目标已移入回收站或不存在。", "The target is in the Recycle Bin or is missing."));
            return;
        }

        if (IsProductKey(id))
        {
            OpenProduct(id);
            return;
        }

        if (id.StartsWith("team:") && _teamMgr.Teams.FirstOrDefault(t => t.DesktopId == id[5..]) is { } team)
        {
            ShowTeamEmployeeDetail(team);
            return;
        }

        if (id.StartsWith("app:") && _deskApps.TryGetValue(id[4..], out var app) && AppDisclosed(app))
        {
            if (AppTechLocked(app.Id))
                FileMessage(FileTechnology(id).Detail, app.DisplayName);
            else
                app.Open();
            return;
        }

        switch (_files.Kind(id))
        {
            case "locked":
                Denied();
                break;
            case "text":
            case "read":
            case "log":
                OpenNote(id);
                break;
            case "pc":
            case "disk":
            case "folder":
            case "library":
            case "trash":
                OpenExplorer(id);
                break;
            default:
                FileMessage(T("找不到这个项目。", "This item could not be found."));
                break;
        }
    }

    private void OpenExplorer(string id)
    {
        if (Alive(_explorer))
        {
            _explorer.ShowOrRestore();
            RaiseManagementPanel(_explorer);
            Navigate(id);
            return;
        }

        _folder = null;
        _back.Clear();
        _forward.Clear();
        _archives = false;
        _fileSelection = null;
        _explorerPicked.Clear();
        _explorer = MakeWorkspaceWindow(T("资源管理器", "File Explorer"), new(920, 560), new(410, 300));
        _explorer.Name = "FileExplorer";
        TrackFileWindow(_explorer, "explorer");
        var timer = new Timer
        {
            WaitTime = .5,
            Autostart = true
        };
        _explorer.AddChild(timer);
        timer.Timeout += () =>
        {
            if (_folder == "projects" && _explorer.IsVisibleInTree() && _catalogueVersion != (BusinessDay, _devMgr.CompletedProjects.Count, _software.Library.Count))
                RenderFolder();
        };
        var body = WorkspaceUi.Body(_explorer);
        _fileView = new StudioExplorerView(body, "FileList", multiple: true);
        var addressRow = _fileView.Navigation;
        Button Tool(Container parent, string text, Action action, string hint = null)
        {
            var b = WorkspaceUi.ActionButton(text, action);
            b.TooltipText = hint ?? text;
            parent.AddChild(b);
            return b;
        }

        _backButton = Tool(addressRow, Loc.IsRTL ? "›" : "‹", () => Travel(_back, _forward), T("后退", "Back"));
        _forwardButton = Tool(addressRow, Loc.IsRTL ? "‹" : "›", () => Travel(_forward, _back), T("前进", "Forward"));
        var upButton = Tool(addressRow, "↑", () =>
        {
            if (_files.Parent(_folder) is { } parent)
                Navigate(parent);
        }, T("上一级", "Up one level"));
        BindFileDrop(upButton, () => _files.Parent(_folder));
        _address = _fileView.Address;
        _address.TextSubmitted += value =>
        {
            string found = _files.Resolve(value, _folder);
            if (found == null)
                FileMessage(T("找不到这个路径。", "This path could not be found."));
            else
                OpenFile(found);
            _address.Text = _folderPath;
        };
        var actions = _fileView.Commands;
        void Location(string name, string folder, string symbol)
        {
            var button = _fileView.AddPlace(folder, name, symbol, () => Navigate(folder));
            BindFileDrop(button, () => folder);
        }
        Location(T("此电脑", "This PC"), "pc", "pc");
        Location(T("桌面", "Desktop"), "desktop", "office");
        Location(T("文档", "Documents"), "documents", "folder");
        Location(T("已有项目", "Released projects"), "projects", "library");
        Tool(actions, T("操作 ▾", "Actions ▾"), () =>
        {
            string selected = _explorerPicked.Contains(_fileSelection) ? _fileSelection : _explorerPicked.FirstOrDefault();
            FileMenu(selected, _folder);
        });
        _viewButton = Tool(actions, "", () =>
        {
            _files.Tiles = !_files.Tiles;
            RenderFolder();
        });
        _cutFiles = Tool(actions, T("剪切", "Cut"), () => CopyFiles(SelectedFiles(false), true), "Ctrl+X");
        _copyFiles = Tool(actions, T("复制", "Copy"), () => CopyFiles(SelectedFiles(false), false), "Ctrl+C");
        _pasteFiles = Tool(actions, T("粘贴", "Paste"), () => PasteFile(_folder), "Ctrl+V");
        _fileSearch = _fileView.Search;
        _productFilter = new OptionButton();
        StyleBusinessPicker(_productFilter);
        foreach (var n in new[]
        {
            T("全部作品", "All products"),
            T("游戏", "Games"),
            T("软件", "Software")
        })
            _productFilter.AddItem(n);
        actions.AddChild(_productFilter);
        _productFilter.ItemSelected += _ => RenderFolder();
        _filterArchive = Tool(actions, "", () =>
        {
            _archives = !_archives;
            RenderFolder();
        });
        _fileList = _fileView.List;
        _fileList.MultiSelected += (item, col, selected) =>
        {
            if (_buildingRows) return;
            string key = item.GetMetadata(0).AsString();
            if (selected) { _explorerPicked.Add(key); _fileSelection = key; }
            else if (!Enumerable.Range(0, _fileList.Columns).Any(i => i != col && item.IsSelected(i)))
            {
                _explorerPicked.Remove(key);
                if (_fileSelection == key) _fileSelection = _explorerPicked.FirstOrDefault();
            }
            PaintFileRow(item, _explorerPicked.Contains(key));
            UpdateFileActions();
        };
        _fileList.ItemSelected += () =>
        {
            if (_buildingRows || _fileList.GetSelected() is not { } item) return;
            _fileSelection = item.GetMetadata(0).AsString();
        };
        _fileList.ItemActivated += () => OpenFile(_fileList.GetSelected()?.GetMetadata(0).AsString());
        _fileList.ItemCollapsed += item =>
        {
            if (_folder != "projects" || _buildingRows) return;
            string key = item.GetMetadata(0).AsString();
            if (item.Collapsed)
            {
                _expandedWorks.Remove(key);
                PruneCollapsedSelections(item);
                UpdateFileActions();
            }
            else _expandedWorks.Add(key);
        };
        _fileList.ColumnTitleClicked += (col, mouse) =>
        {
            if (_folder == "projects" && mouse == (long)MouseButton.Left)
                SetProjectSort(SortKeys[(int)col]);
        };
        _fileList.Context = pos =>
        {
            var item = _fileList.GetItemAtPosition(pos);
            string key = item?.GetMetadata(0).AsString();
            if (key == null || !_explorerPicked.Contains(key))
            {
                for (var old = _fileList.GetNextSelected(null); old != null; old = _fileList.GetNextSelected(old))
                    PaintFileRow(old, false);
                _fileList.DeselectAll();
                _explorerPicked.Clear();
                if (item != null) { item.Select(0); _explorerPicked.Add(key); PaintFileRow(item, true); }
            }
            _fileSelection = key;
            UpdateFileActions();
            FileMenuAt(key, _folder, _fileList.GetGlobalTransformWithCanvas() * pos);
        };
        _fileList.DragSelection = key => SelectedFiles(false, key);
        _fileList.DragPreview = FileDragPreview;
        _fileList.AcceptDrop = (src, to) => !src.Ids.Contains(to) && CanDropFiles(src, DropTarget(to, _folder));
        _fileList.Dropped = (src, to) => DropFiles(src, DropTarget(to, _folder));
        _tilesScroll = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        _fileView.AddView(_tilesScroll);
        _fileTiles = WorkspaceUi.Actions();
        _fileTiles.Name = "FileTiles";
        _fileTiles.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _fileTiles.SizeFlagsVertical = Control.SizeFlags.ExpandFill;
        _tilesScroll.AddChild(_fileTiles);
        BindFileDrop(_fileTiles, () => _folder);
        BindFileDrop(_tilesScroll, () => _folder);
        _fileTiles.GuiInput += e =>
        {
            if (e is not InputEventMouseButton { Pressed: true } m) return;
            PickTile(false, null, false, false, false);
            if (m.ButtonIndex == MouseButton.Right) FileMenu(null, _folder);
        };
        _fileStatus = _fileView.Status;
        _fileSearch.TextChanged += _ => RenderFolder();
        Navigate(id);
        RegisterPageTutorial(_explorer, "studio_explorer", T("资源管理器", "File Explorer"), T(
            "1. 先点左侧「文档」；窗口较窄时，从工具栏的列表图标中选「文档」。双击打开文件夹或文档。用后退、前进切换访问记录，点 ↑ 回到上一级。搜索框只筛选当前目录，找不到时先清空搜索。地址栏接受游戏内路径，输入后按 Enter。文档编辑随当前生涯存档写入，保存游戏进度后，下次读取该档时才能看到这些改动。\n\n" +
            "2. 建个练习文件夹：在「文档」点工具栏「操作 ▾」或右键空白处，选「新建文件夹」，输入名称后点「确定」。新文件夹会出现在列表。进去后用同样的方法选「新建文本文档」，双击新文档即可编辑。名称无效或重复时，换个名称再确认。\n\n" +
            "3. 移动或复制：单击选中项目，Ctrl 可逐个多选，Shift 可连续选取。点「剪切」或「复制」，看到底部显示「待移动」或「已复制」后，再打开可写的目标文件夹点「粘贴」。确认项目出现在目标中，剪切的项目应从原处消失。也可拖动普通文件，按住 Ctrl 拖动可复制。按钮为灰色时，检查是否选中了可操作的项目、是否已剪切或复制，以及目标是否可写。不能移入自身、子目录或受保护目录，移动遇到同名项要先改名。\n\n" +
            "4. 删除与还原：对可删除的项目右键选「删除」，它会移到游戏内桌面的「回收站」。打开回收站后右键选「还原」，原位置不能写入时会还原到桌面。「永久删除…」和「清空回收站…」确认后无法撤销，文件夹里的内容也会一并删除。\n\n" +
            "5. 查发售作品：点「已有项目」，按游戏或软件筛选，切到「详细信息」后点列名排序。右键「归档」可把作品移到「已归档」视图，也可在那里「取消归档」。复制到文件夹或发送到桌面只会生成作品快捷方式。",
            "Double-click to open. Ctrl-click to pick multiple items or Shift-click for a range. Drag to a folder to move, or Ctrl-drag to copy. Cut, Copy and Paste are also on the toolbar. Click a heading to sort released projects."));
    }

    private void Travel(Stack<string> from, Stack<string> to)
    {
        while (from.Count > 0)
        {
            string next = from.Pop();
            if (next == _folder || _files.Kind(next) == null || next != "trash" && _files.Inside(next, "trash"))
                continue;
            to.Push(_folder);
            Navigate(next, false);
            return;
        }
        _backButton.Disabled = _back.Count == 0;
        _forwardButton.Disabled = _forward.Count == 0;
    }

    private void Navigate(string next, bool remember = true)
    {
        if (remember && _folder != null && next != _folder)
        {
            _back.Push(_folder);
            _forward.Clear();
        }

        if (next != _folder)
        {
            _fileSelection = null;
            _explorerPicked.Clear();
            _fileSearch.Text = "";
            _archives = false;
        }

        _folder = next;
        _address.Text = _folderPath = _files.Path(_folder);
        RenderFolder();
    }

    private static readonly string[] SortKeys =
    {
        "name",
        "type",
        "date",
        "sales",
        "rating"
    };
    private string[] ColumnNames() => new[]
    {
        T("名称", "Name"),
        T("类型", "Type"),
        T("发售时间", "Released"),
        T("销量 / 用户", "Sales / users"),
        T("评分", "Rating")
    };
    private void SetProjectSort(string key)
    {
        if (_files.Sort == key)
            _files.Descending = !_files.Descending;
        else
        {
            _files.Sort = key;
            _files.Descending = key is "date" or "sales" or "rating";
        }

        RenderFolder();
    }

    private void RenderFolder()
    {
        if (!Alive(_explorer) || _folder == null)
            return;
        _catalogueVersion = (BusinessDay, _devMgr.CompletedProjects.Count, _software.Library.Count);
        bool library = _folder == "projects";
        string focusedFile = GetViewport().GuiGetFocusOwner() is StudioFileTile tile && tile.GetParent() == _fileTiles
            ? tile.FileId : null;
        _buildingRows = true;
        _rowOrder.Clear();
        _fileList.Clear();
        WorkspaceUi.Clear(_fileTiles);
        _fileView.MarkPlace(_folder);
        _backButton.Disabled = _back.Count == 0;
        _forwardButton.Disabled = _forward.Count == 0;
        _fileSearch.PlaceholderText = T("搜索 ", "Search ") + FileName(_folder);
        _productFilter.Visible = _filterArchive.Visible = library;
        _filterArchive.Text = _archives ? T("返回作品库", "Back to library") : T("已归档", "Archived");
        _viewButton.Text = _files.Tiles ? T("详细信息", "Details") : T("大图标", "Large icons");
        _fileList.Visible = !_files.Tiles;
        _tilesScroll.Visible = _files.Tiles;
        _fileList.HideFolding = !library;
        _fileList.Columns = library ? 5 : 2;
        _fileList.ColumnTitlesVisible = true;
        var cols = ColumnNames();
        for (int i = 0; i < _fileList.Columns; i++)
        {
            _fileView.Column(i, cols[i] + (library && _files.Sort == SortKeys[i] ? (_files.Descending ? " ▾" : " ▴") : ""), i == 0 ? 3 : 1);
        }

        var root = _fileList.CreateItem();
        int count = 0;
        TreeItem Row(TreeItem parent, string id, string name, string type, string date = "", string sales = "", string rating = "", bool tile = true)
        {
            count++;
            _rowOrder.Add(id);
            var row = _fileList.CreateItem(parent);
            row.SetMetadata(0, id);
            row.SetText(0, name);
            var tech = FileTechnology(id);
            row.SetTooltipText(0, tech.Detail == null ? name : name + "\n" + tech.Detail);
            row.SetIcon(0, FileIcon(Symbol(id), tech.Locked));
            row.SetIconMaxWidth(0, 24);
            if (tech.Locked || _clipboardCut && _clipboardFiles.Contains(id)) row.SetCustomColor(0, DeskMuted);
            row.SetText(1, tech.Locked ? TopologyText("requires", tech.Title) : type);
            if (tech.Detail != null) row.SetTooltipText(1, tech.Detail);
            if (library)
            {
                row.SetText(2, date);
                row.SetText(3, sales);
                row.SetText(4, rating);
            }

            if (_explorerPicked.Contains(id))
            {
                row.Select(0);
                PaintFileRow(row, true);
            }
            if (_files.Tiles && tile)
            {
                var icon = MakeTile(id, name, Symbol(id), () => OpenFile(id), point => FileMenuAt(id, _folder, point), false);
                icon.CustomMinimumSize = new(112, 85);
                string dest = DropTarget(id, _folder);
                icon.CanDrop = drag => !drag.Ids.Contains(id) && CanDropFiles(drag, dest);
                icon.Drop = drag => DropFiles(drag, dest);
                _fileTiles.AddChild(icon);
            }

            return row;
        }

        if (library)
        {
            RenderProductRows(root, Row);
            if (!_files.Tiles) PruneCollapsedSelections(root);
        }
        else
            foreach (string id in _files.Children(_folder).Where(VisibleFile).Where(id => FileName(id).Contains(_fileSearch.Text, StringComparison.OrdinalIgnoreCase)).OrderBy(id => _files.Kind(id) is "folder" or "disk" or "locked" ? 0 : 1).ThenBy(FileName, StringComparer.CurrentCultureIgnoreCase))
                Row(root, id, FileName(id), FileType(id));
        _buildingRows = false;
        _explorerPicked.IntersectWith(_rowOrder);
        if (!_explorerPicked.Contains(_fileSelection)) _fileSelection = _explorerPicked.FirstOrDefault();
        _folderStatus = T($"{count} 个项目", Loc.InlineFormat($"{count} items"));
        _fileView.SetEmpty(count > 0 ? null : _fileSearch.Text.Length > 0 ? T("没有匹配的项目。", "No matching items.") :
            library ? T("发售的游戏和软件会出现在这里。", "Released games and software appear here.") : T("此文件夹为空。", "This folder is empty."));
        UpdateFileActions();
        if (focusedFile != null && _files.Tiles)
            _fileTiles.GetChildren().OfType<StudioFileTile>().FirstOrDefault(tile => tile.FileId == focusedFile)?.GrabFocus();
    }

    private string FileType(string id) => _files.Kind(id) switch
    {
        "locked" => T("受保护的目录", "Protected folder"),
        "disk" => T("本地磁盘", "Local disk"),
        "link" => T("快捷方式", "Shortcut"),
        "text" => T("文本文档", "Text document"),
        "read" => T("系统文件", "System file"),
        "log" => Loc.Tr("modui.file.log"),
        _ => T("文件夹", "Folder")};
    private void FileMenu(string id, string folder, bool desktop = false) => FileMenuAt(id, folder, GetViewport().GetMousePosition(), desktop);

    private void FileMenuAt(string id, string folder, Vector2 position, bool desktop = false)
    {
        if (!CanUseDeskWindows)
            return;
        var menu = new PopupMenu();
        _uiLayer.AddChild(menu);
        string[] picked = id == null ? Array.Empty<string>() : SelectedFiles(desktop, id);
        var actions = new List<Action>();
        void Add(string text, Action a)
        {
            menu.AddItem(text, actions.Count);
            actions.Add(a);
        }

        if (id == null && folder == "desktop")
            Add(T("打开桌面文件夹", "Explore Desktop"), () => OpenExplorer("desktop"));
        if (picked.Length == 1 && folder != "trash")
            Add(T("打开", "Open"), () => OpenFile(id));
        if (picked.Length == 1 && IsProductKey(id))
        {
            Add(T("发送到桌面", "Send to desktop"), () => PinFile(id));
            bool archived = _files.Archived.Contains(id);
            Add(archived ? T("取消归档", "Unarchive") : T("归档", "Archive"), () =>
            {
                if (archived)
                    _files.Archived.Remove(id);
                else
                    _files.Archived.Add(id);
                RefreshFiles();
            });
        }
        else if (folder == "trash" && id != null)
        {
            Add(T("还原", "Restore"), () =>
            {
                _files.RestoreTogether(picked);
                RefreshFiles();
            });
            Add(T("永久删除…", "Delete permanently…"), () => ConfirmFile(T("永久删除所选项目及其内容？", "Permanently delete this item and its contents?"), () =>
            {
                foreach (string key in picked) _files.Purge(key);
                RefreshFiles();
            }));
        }
        else if (id != null)
        {
            if (picked.Length == 1)
            {
                Add(T("发送快捷方式到桌面", "Send shortcut to desktop"), () => PinFile(id));
                if (_files.Get(id) != null) Add(T("重命名", "Rename"), () => NameDialog(folder, id, null));
            }
        }
        if (CanCopyFiles(picked, false)) Add(T("复制", "Copy"), () => CopyFiles(picked, false));
        if (CanCopyFiles(picked, true))
        {
            Add(T("剪切", "Cut"), () => CopyFiles(picked, true));
            Add(T("删除", "Delete"), () => RecycleFiles(picked));
        }
        string targetFolder = id == null ? folder : Target(id);
        if (id != null && targetFolder != folder && _clipboardFiles.Length > 0 && _files.Writable(targetFolder))
            Add(T("粘贴到此文件夹", "Paste into this folder"), () => PasteFile(targetFolder));

        if (_files.Writable(folder))
        {
            menu.AddSeparator();
            Add(T("新建文件夹", "New folder"), () => NameDialog(folder, null, "folder"));
            Add(T("新建文本文档", "New text document"), () => NameDialog(folder, null, "text"));
            Add(T("新建快捷方式…", "New shortcut…"), () => ShortcutDialog(folder));
            if (_clipboardFiles.Length > 0 && (id == null || targetFolder == folder || !_files.Writable(targetFolder)))
                Add(T("粘贴", "Paste"), () => PasteFile(folder));
        }

        if (folder == "trash" && _files.Children("trash").Any())
            Add(T("清空回收站…", "Empty Recycle Bin…"), () => ConfirmFile(T("永久删除回收站中的所有项目？", "Permanently delete all items in the Recycle Bin?"), () =>
            {
                foreach (var key in _files.Children("trash").ToArray())
                    _files.Purge(key);
                RefreshFiles();
            }));
        if (folder == "projects")
        {
            menu.AddSeparator();
            var names = ColumnNames();
            for (int i = 0; i < SortKeys.Length; i++)
            {
                string key = SortKeys[i];
                Add(T("排序：", "Sort by ") + names[i], () => SetProjectSort(key));
            }
        }

        if (actions.Count == 0)
        {
            menu.QueueFree();
            return;
        }

        menu.IdPressed += n => actions[(int)n]();
        menu.PopupHide += () => menu.QueueFree();
        UiContextMenu.Open(menu, _uiLayer, position);
    }

    private string[] SelectedFiles(bool desktop, string fallback = null)
    {
        var picked = desktop ? _desktopPicked : _explorerPicked;
        if (fallback != null && !picked.Contains(fallback)) return new[] { fallback };
        return picked.ToArray();
    }

    private void PickTile(bool desktop, string id, bool toggle, bool range, bool preserve)
    {
        var picked = desktop ? _desktopPicked : _explorerPicked;
        ref string anchor = ref (desktop ? ref _desktopSelection : ref _fileSelection);
        if (id == null) { picked.Clear(); anchor = null; }
        else if (range && anchor != null)
        {
            var order = desktop ? _iconGrid.GetChildren().OfType<StudioFileTile>().OrderBy(t => DesktopIndex(t.Position)).Select(t => t.FileId).ToList() : _rowOrder;
            int first = order.IndexOf(anchor), last = order.IndexOf(id);
            if (!toggle) picked.Clear();
            if (first >= 0 && last >= 0) picked.UnionWith(order.GetRange(Math.Min(first, last), Math.Abs(first - last) + 1));
            else picked.Add(id);
        }
        else if (toggle)
        {
            if (!picked.Remove(id)) picked.Add(id);
            anchor = id;
        }
        else if (!preserve || !picked.Contains(id))
        {
            picked.Clear();
            picked.Add(id);
            anchor = id;
        }
        UpdateFileActions();
    }

    private void PruneCollapsedSelections(TreeItem row, bool hidden = false)
    {
        if (hidden)
        {
            string key = row.GetMetadata(0).AsString();
            if (_explorerPicked.Remove(key))
            {
                for (int col = 0; col < _fileList.Columns; col++) row.Deselect(col);
                PaintFileRow(row, false);
                if (_fileSelection == key) _fileSelection = null;
            }
        }
        foreach (var child in row.GetChildren()) PruneCollapsedSelections(child, hidden || row.Collapsed);
    }

    private void PaintFileRow(TreeItem row, bool selected)
    {
        for (int col = 0; col < _fileList.Columns; col++)
        {
            if (selected) row.SetCustomBgColor(col, new Color("b7ddd1"));
            else row.ClearCustomBgColor(col);
        }
    }

    private void PaintTile(StudioFileTile tile, HashSet<string> picked)
    {
        bool selected = picked.Contains(tile.FileId);
        if (tile.Picked != selected)
        {
            tile.Picked = selected;
            tile.AddThemeStyleboxOverride("normal", selected ? tile.SelectedStyle : tile.IdleStyle);
            tile.AddThemeStyleboxOverride("hover", selected ? tile.SelectedStyle : tile.HoverStyle);
        }
        tile.Modulate = _clipboardCut && _clipboardFiles.Contains(tile.FileId) ? new Color(1, 1, 1, .55f) : Colors.White;
    }

    private bool CanCopyFiles(string[] ids, bool cut) => ids.Length > 0 && ids.All(id => !_files.Inside(id, "trash") &&
        (_files.Get(id) != null || !cut && (_files.Kind(id) == "read" || IsProductKey(id))));

    private void UpdateFileActions()
    {
        if (Alive(_iconGrid))
            foreach (var tile in _iconGrid.GetChildren().OfType<StudioFileTile>()) PaintTile(tile, _desktopPicked);
        if (!Alive(_explorer) || !Alive(_fileStatus) || _buildingRows) return;
        var selected = SelectedFiles(false);
        _copyFiles.Disabled = !CanCopyFiles(selected, false);
        _cutFiles.Disabled = !CanCopyFiles(selected, true);
        _pasteFiles.Disabled = _clipboardFiles.Length == 0 || !_files.Writable(_folder);
        foreach (var tile in _fileTiles.GetChildren().OfType<StudioFileTile>()) PaintTile(tile, _explorerPicked);
        _fileStatus.Text = _folderStatus;
        if (selected.Length > 0) _fileStatus.Text += T($"  ·  已选 {selected.Length} 项", Loc.InlineFormat($"  ·  {selected.Length} selected"));
        if (_clipboardFiles.Length > 0)
        {
            int count = _clipboardFiles.Length;
            _fileStatus.Text += _clipboardCut ? T($"  ·  待移动 {count} 项", Loc.InlineFormat($"  ·  {count} ready to move")) : T($"  ·  已复制 {count} 项", Loc.InlineFormat($"  ·  {count} copied"));
        }
    }

    private void CopyFiles(string[] ids, bool cut)
    {
        if (!CanCopyFiles(ids, cut)) return;
        _clipboardFiles = ids.ToArray();
        _clipboardCut = cut;
        if (Alive(_explorer)) RenderFolder();
        UpdateFileActions();
    }

    private string DropTarget(string hovered, string folder)
    {
        string target = Target(hovered);
        return _files.Kind(target) is "folder" or "pc" or "disk" or "locked" or "library" or "trash" ? target : folder;
    }

    private bool DragCopies(string[] ids) => Input.IsKeyPressed(Key.Ctrl) ||
        !Input.IsKeyPressed(Key.Shift) && ids.Any(id => _files.Kind(id) == "read");

    private Control FileDragPreview(Texture2D texture, int count)
    {
        var preview = new Control { Name = "FileDragPreview", MouseFilter = Control.MouseFilterEnum.Ignore };
        var icon = new TextureRect
        {
            Name = "DraggedIcon", Position = new(-18, -20),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            Texture = texture, Size = new(40, 40),
            SelfModulate = new Color(1, 1, 1, .86f), MouseFilter = Control.MouseFilterEnum.Ignore
        };
        preview.AddChild(icon);
        if (count > 1)
        {
            var badge = new Label
            {
                Name = "SelectionCount", Text = count.ToString(), Position = new(11, -23),
                HorizontalAlignment = HorizontalAlignment.Center, CustomMinimumSize = new(19, 18),
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            Theme.ApplyLabel(badge, 12, Colors.White);
            badge.AddThemeStyleboxOverride("normal", BusinessSurface(DeskTeal, 4, 1, 8));
            preview.AddChild(badge);
        }
        _dragAction = new Label
        {
            Name = "DropHint", Visible = false, Position = new(12, 20), ClipText = true,
            AutowrapMode = TextServer.AutowrapMode.Off, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        Theme.ApplyLabel(_dragAction, 12, DeskInk);
        _dragAction.AddThemeStyleboxOverride("normal", BusinessSurface(WorkspaceUi.Paper, 6, 2, 4));
        preview.AddChild(_dragAction);
        return preview;
    }

    private static bool CreatesShortcut(string id, bool shortcutsOnly) => shortcutsOnly || id == "disk" || IsProductKey(id);

    private bool CanPlaceFile(string id, string dest, bool copy, bool shortcutsOnly)
    {
        if (IsProductKey(id)) return FindProduct(id) != null;
        if (!CreatesShortcut(id, shortcutsOnly)) return _files.CanTransfer(id, dest, copy);
        if (id.StartsWith("app:")) return _deskApps.TryGetValue(id[4..], out var app) && AppDisclosed(app);
        return _files.Kind(id) != null && (id == StudioFiles.Trash || !_files.Inside(id, StudioFiles.Trash));
    }

    private bool CanDropFiles(StudioFileDrag drag, string dest)
    {
        var ids = drag.Ids;
        bool copy = DragCopies(ids);
        bool trash = dest == StudioFiles.Trash;
        bool allowed = ids.Length > 0 && (trash ? !drag.ShortcutsOnly && CanCopyFiles(ids, true) && !Input.IsKeyPressed(Key.Ctrl) :
            _files.Writable(dest) && ids.All(id => CanPlaceFile(id, dest, copy, drag.ShortcutsOnly)));
        if (allowed && !trash && !copy && !drag.ShortcutsOnly)
            allowed = _files.CanMoveTogether(ids.Where(id => !CreatesShortcut(id, false)).ToArray(), dest);
        if (Alive(_dragAction))
        {
            bool rearranging = allowed && !drag.ShortcutsOnly && !copy && dest == StudioFiles.Desktop && ids.All(id => _files.Parent(id) == StudioFiles.Desktop);
            _dragAction.Visible = !rearranging;
            if (rearranging) return allowed;
            string name = _files.Name(dest, Loc.CurrentLang == 0);
            string hint = !allowed ? T("无法放在这里", "Cannot drop here") : trash ? T("移入回收站", "Move to Recycle Bin") :
                ids.All(id => CreatesShortcut(id, drag.ShortcutsOnly)) ? T($"在{name}创建快捷方式", Loc.InlineFormat($"Create shortcut in {name}")) :
                copy ? T($"复制到{name}", Loc.InlineFormat($"Copy to {name}")) : T($"移动到{name}", Loc.InlineFormat($"Move to {name}"));
            if (_dragAction.Text != hint)
            {
                _dragAction.Text = hint;
                var font = _dragAction.GetThemeFont("font");
                float width = font.GetStringSize(hint, fontSize: _dragAction.GetThemeFontSize("font_size")).X;
                _dragAction.Size = new(Math.Min(216, Mathf.Ceil(width) + 14), 23);
            }
            var viewport = GetViewport();
            var mouse = viewport.GetMousePosition();
            var bounds = viewport.GetVisibleRect().End;
            _dragAction.Position = new(mouse.X + 12 + _dragAction.Size.X > bounds.X ? -_dragAction.Size.X - 10 : 12,
                mouse.Y + 20 + _dragAction.Size.Y > bounds.Y ? -24 - _dragAction.Size.Y : 20);
        }
        return allowed;
    }

    private void BindFileDrop(Control surface, Func<string> destination)
    {
        surface.SetDragForwarding(default,
            Callable.From<Vector2, Variant, bool>((_, data) => StudioFileDrag.TryRead(data, out var drag) && CanDropFiles(drag, destination())),
            Callable.From<Vector2, Variant>((_, data) => { if (StudioFileDrag.TryRead(data, out var drag)) DropFiles(drag, destination()); }));
    }

    private void DropFiles(StudioFileDrag drag, string dest, int slot = -1)
    {
        if (!CanDropFiles(drag, dest)) return;
        var ids = drag.Ids;
        bool copy = DragCopies(ids);
        // Godot finishes dispatching the drop to the current widgets before rebuilding either view.
        Callable.From(() =>
        {
            if (dest == "trash") RecycleFiles(ids);
            else TransferFiles(ids, dest, copy, slot, false, drag.ShortcutsOnly);
        }).CallDeferred();
    }

    private void PasteFile(string dest) => TransferFiles(_clipboardFiles, dest, !_clipboardCut, -1, true);

    private void TransferFiles(string[] ids, string dest, bool copy, int slot, bool fromClipboard, bool shortcutsOnly = false)
    {
        if (ids.Length == 0) return;
        if (!_files.Writable(dest) || ids.Any(id => !CanPlaceFile(id, dest, copy, shortcutsOnly)))
        {
            FileMessage(T("无法将所选项目放到这里。请选择可写的文件夹，并避开所选文件夹自身及其子目录。", "Choose a writable folder outside the selected folders and their contents."));
            return;
        }
        var files = ids.Where(id => !CreatesShortcut(id, shortcutsOnly)).ToArray();
        if (!copy && !_files.CanMoveTogether(files, dest))
        {
            FileMessage(T("目标文件夹有同名项目。请先重命名，再移动所选文件。", "An item with the same name already exists. Rename it before moving the selection."));
            return;
        }
        var placed = new List<string>();
        foreach (string id in files) placed.Add(_files.TransferItem(id, dest, copy, Loc.CurrentLang == 0).Id);
        foreach (string id in ids.Where(id => CreatesShortcut(id, shortcutsOnly))) placed.Add(CreateShortcut(id, dest).Id);
        if (slot >= 0 && dest == StudioFiles.Desktop) PlaceDesktopFiles(placed.ToArray(), slot);
        if (fromClipboard && _clipboardCut) _clipboardFiles = Array.Empty<string>();
        if (dest == StudioFiles.Desktop) { _desktopPicked.Clear(); _desktopPicked.UnionWith(placed); _desktopSelection = placed[0]; }
        if (dest == _folder) { _explorerPicked.Clear(); _explorerPicked.UnionWith(placed); _fileSelection = placed[0]; }
        RefreshFiles();
    }

    private void RecycleFiles(string[] ids)
    {
        if (!CanCopyFiles(ids, true)) return;
        foreach (var id in ids) _files.Recycle(id);
        foreach (var key in _notes.Keys.Where(k => _files.Inside(k, "trash")).ToArray())
            if (Alive(_notes[key])) CloseManagementPanel(_notes[key]);
        _clipboardFiles = _clipboardFiles.Where(id => !_files.Inside(id, "trash")).ToArray();
        _desktopPicked.ExceptWith(ids);
        _explorerPicked.ExceptWith(ids);
        _fileSelection = _desktopSelection = null;
        RefreshFiles();
    }

    private string ShortcutName(string id)
    {
        if (IsProductKey(id))
            return FindProduct(id)?.Name ?? _devMgr.Projects.FirstOrDefault(p => "game:" + p.DesktopId == id)?.Name
                ?? SoftwareWorkbenchProjects().FirstOrDefault(p => "soft:" + p.DesktopId == id)?.Name;
        if (id.StartsWith("team:"))
            return _teamMgr.Teams.FirstOrDefault(t => t.DesktopId == id[5..])?.Name;
        if (id.StartsWith("app:") && _deskApps.TryGetValue(id[4..], out var app))
            return app.DisplayName;
        return FileName(id);
    }

    private StudioFiles.Entry CreateShortcut(string id, string dest)
    {
        string target = Target(id);
        string name = ShortcutName(id);
        if (name == null || target == null)
            return null;
        if (id == "disk") name = name.Replace(":", "");
        name = new string(name.Select(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c) ? ' ' : c).ToArray()).Trim();
        if (name.Length == 0 || name is "." or "..")
            name = T("项目", "Project");
        name = string.Concat(name.EnumerateRunes().Take(90));
        return _files.Create(dest, "link", _files.AvailableName(dest, name), target);
    }

    private void PinFile(string id, string dest = "desktop")
    {
        if (CreateShortcut(id, dest) != null) RefreshFiles();
    }

    private void ShortcutDialog(string dest)
    {
        var p = MakeWorkspaceWindow(T("新建快捷方式", "Create shortcut"), new(450, 420), new(290, 230));
        var body = WorkspaceUi.Body(p);
        var input = new LineEdit
        {
            PlaceholderText = T("输入游戏内路径或搜索应用", "Enter a studio path or search apps")
        };
        StyleBusinessInput(input);
        body.AddChild(input);
        var sc = new ScrollContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        body.AddChild(sc);
        var rows = WorkspaceUi.Stack(2);
        sc.AddChild(rows);
        void Select(string key)
        {
            if (_files.Kind(key) == "locked")
            {
                Denied();
                return;
            }

            PinFile(key, dest);
            CloseManagementPanel(p);
        }

        void Render()
        {
            WorkspaceUi.Clear(rows);
            foreach (var a in _deskApps.Values.Where(AppDisclosed).Where(a => (a.Zh + a.En + a.DisplayName).Contains(input.Text, StringComparison.OrdinalIgnoreCase)))
            {
                string key = "app:" + a.Id;
                var tech = FileTechnology(key);
                string text = tech.Locked ? a.DisplayName + " · " + TopologyText("requires", tech.Title) : a.DisplayName;
                var button = WorkspaceUi.ActionButton(text, () => Select(key));
                if (tech.Detail != null) button.AccessibilityDescription = button.TooltipText = tech.Detail;
                rows.AddChild(button);
            }
        }

        _refreshGarageSearch += Render;
        p.TreeExiting += () => _refreshGarageSearch -= Render;
        input.TextChanged += _ => Render();
        input.TextSubmitted += s =>
        {
            var key = string.IsNullOrWhiteSpace(s) ? null : _files.Resolve(s, dest);
            if (key != null)
                Select(key);
            else
                FileMessage(T("找不到目标。", "Target not found."));
        };
        Render();
        input.GrabFocus();
    }

    private void NameDialog(string folder, string id, string kind)
    {
        var p = MakeWorkspaceWindow(id != null ? T("重命名", "Rename") : T("新建项目", "New item"), new(440, 210), new(285, 180));
        var body = WorkspaceUi.Body(p);
        var input = new LineEdit
        {
            MaxLength = StudioFiles.MaxNameLength,
            Text = id != null ? FileName(id) : _files.AvailableName(folder, kind == "text" ? T("新建文本文档.txt", "New document.txt") : T("新建文件夹", "New folder"))
        };
        StyleBusinessInput(input);
        body.AddChild(input);
        var error = WorkspaceUi.Text("", 13, WorkspaceUi.Warn);
        body.AddChild(error);
        void Save()
        {
            string name = input.Text.Trim();
            bool ok = id != null ? _files.Rename(id, name) : _files.Create(folder, kind, name) != null;
            if (!ok)
            {
                error.Text = T("名称无效或已被使用。", "That name is invalid or already in use.");
                return;
            }

            if (id != null && _notes.TryGetValue(id, out var note) && Alive(note))
                note.SetWorkspaceTitle(name);
            CloseManagementPanel(p);
            RefreshFiles();
        }

        body.AddChild(WorkspaceUi.ActionButton(Loc.Tr("ui.ok"), Save, true));
        input.TextSubmitted += _ => Save();
        input.GrabFocus();
        input.SelectAll();
    }

    internal string SaveStudioTestReport(string report)
    {
        if (_files == null) return null;
        var file = _files.WriteTestReport(report);
        if (_folder == "logs" && Alive(_explorer)) RenderFolder();
        return _files.Path(file.Id);
    }

    private void OpenNote(string id)
    {
        if (_notes.TryGetValue(id, out var old) && Alive(old))
        {
            old.ShowOrRestore();
            RaiseManagementPanel(old);
            return;
        }

        var p = CreateFileWindow(FileName(id), id, new(560, 365));
        _notes[id] = p;
        p.TreeExiting += () =>
        {
            if (_notes.GetValueOrDefault(id) == p)
                _notes.Remove(id);
        };
        var body = WorkspaceUi.Body(p);
        var edit = new TextEdit
        {
            Editable = _files.Kind(id) == "text",
            Text = _files.Read(id, Loc.CurrentLang == 0) ?? "",
            WrapMode = TextEdit.LineWrappingMode.Boundary,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        body.AddChild(edit);
        edit.AddThemeStyleboxOverride("normal", BusinessSurface(WorkspaceUi.Paper, 10, 8));
        edit.AddThemeStyleboxOverride("read_only", BusinessSurface(WorkspaceUi.Paper, 10, 8));
        edit.AddThemeColorOverride("font_color", DeskInk);
        edit.AddThemeColorOverride("font_readonly_color", DeskInk);
        edit.AddThemeColorOverride("caret_color", DeskTeal);
        bool log = _files.Kind(id) == "log";
        body.AddChild(WorkspaceUi.Text(log ? Loc.Tr("modui.file.log") : edit.Editable ? T("随游戏存档保存", "Saved with this career") : T("系统文件 · 只读", "System file · Read only"), 12, DeskMuted));
        if (log)
        {
            var refresh = new Timer { WaitTime = 1, Autostart = true };
            p.AddChild(refresh);
            refresh.Timeout += () =>
            {
                if (!p.IsVisibleInTree()) return;
                string text = _files.Read(id, Loc.CurrentLang == 0) ?? "";
                if (edit.Text != text)
                {
                    double scroll = edit.ScrollVertical;
                    edit.Text = text;
                    edit.ScrollVertical = scroll;
                }
            };
        }
        if (edit.Editable)
            edit.TextChanged += () =>
            {
                if (_files.Get(id) is { } e)
                    e.Text = edit.Text;
            };
        edit.GrabFocus();
    }

    private DragPanel CreateFileWindow(string title, string id, Vector2 size)
    {
        var p = MakeWorkspaceWindow("file/" + id, size, new(315, 210));
        p.SetWorkspaceTitle(title);
        p.SetMeta("file_id", id);
        TrackFileWindow(p, id);
        return p;
    }

    private void TrackFileWindow(DragPanel panel, string id)
    {
        var saved = _files;
        if (saved.WindowBounds.TryGetValue(id, out var b) && b is { Length: 4 } && b.All(float.IsFinite))
        {
            var screen = GetViewport().GetVisibleRect().Size;
            panel.Size = new Vector2(b[2], b[3]).Clamp(panel.MinimumWindowSize.Min(screen), screen);
            panel.Position = new Vector2(b[0], b[1]).Clamp(Vector2.Zero, (screen - panel.Size).Max(Vector2.Zero));
        }

        void Remember()
        {
            saved.WindowBounds[id] = new[]
            {
                panel.Position.X,
                panel.Position.Y,
                panel.Size.X,
                panel.Size.Y
            };
        }

        panel.FitToAvailableBounds();
        panel.ItemRectChanged += Remember;
    }

    private void FileMessage(string text, string title = null)
    {
        var p = MakeWorkspaceWindow(title ?? T("资源管理器提示", "Explorer message"), new(410, 198), new(265, 160));
        var body = WorkspaceUi.Body(p);
        body.AddChild(WorkspaceUi.Text(text, 15));
        body.AddChild(WorkspaceUi.ActionButton(Loc.Tr("ui.ok"), () => CloseManagementPanel(p), true));
    }

    private void Denied() => FileMessage(T("此位置需要管理员权限。当前工作室账户没有访问权限。", "Administrator permission is required to open this location. Your studio account does not have access."), T("拒绝访问", "Access denied"));
    private void ConfirmFile(string text, Action action)
    {
        var p = MakeWorkspaceWindow(T("确认删除", "Confirm deletion"), new(420, 198), new(280, 160));
        var body = WorkspaceUi.Body(p);
        body.AddChild(WorkspaceUi.Text(text));
        var row = WorkspaceUi.Actions();
        body.AddChild(row);
        row.AddChild(WorkspaceUi.ActionButton(Loc.Tr("ui.cancel"), () => CloseManagementPanel(p)));
        row.AddChild(WorkspaceUi.ActionButton(T("永久删除", "Delete permanently"), () =>
        {
            CloseManagementPanel(p);
            action();
        }, caution: true));
    }

    private bool HandleDesktopKey(InputEvent e)
    {
        if (!Alive(_desktopShell) || !CanUseDeskWindows || e is not InputEventKey { Pressed: true, Echo: false } k || UiKeyboard.IsTextInput(GetViewport().GuiGetFocusOwner()))
            return false;
        var focus = GetViewport().GuiGetFocusOwner();
        bool desktop = _dockPane is 1 or 2 && (!IsUIPanelOpen || focus != null && (focus == _iconGrid || _iconGrid.IsAncestorOf(focus)));
        bool explorer = !desktop && Alive(_explorer) && IsTopManagementPanel(_explorer);
        if (!explorer && !desktop) return false;
        var picked = desktop ? _desktopPicked : _explorerPicked;
        var ids = SelectedFiles(desktop);
        string id = ids.Length == 1 ? ids[0] : null, folder = desktop ? "desktop" : _folder;
        if (k.Keycode == Key.Escape && _clipboardCut && _clipboardFiles.Length > 0)
        {
            _clipboardFiles = Array.Empty<string>();
            _clipboardCut = false;
            if (Alive(_explorer)) RenderFolder();
            UpdateFileActions();
        }
        else if (k.CtrlPressed && !k.AltPressed && k.Keycode == Key.A)
        {
            picked.Clear();
            if (desktop) picked.UnionWith(_files.Children("desktop").Where(VisibleFile));
            else if (_files.Tiles) picked.UnionWith(_fileTiles.GetChildren().OfType<StudioFileTile>().Select(t => t.FileId));
            else for (var item = _fileList.GetRoot()?.GetFirstChild(); item != null; item = item.GetNextVisible()) picked.Add(item.GetMetadata(0).AsString());
            if (explorer) RenderFolder(); else UpdateFileActions();
        }
        else if (k.Keycode == Key.F2 && _files.Get(id) != null && folder != "trash") NameDialog(folder, id, null);
        else if (k.Keycode == Key.Delete && CanCopyFiles(ids, true)) RecycleFiles(ids);
        else if (k.CtrlPressed && k.Keycode is Key.C or Key.X) CopyFiles(ids, k.Keycode == Key.X);
        else if (k.CtrlPressed && k.Keycode == Key.V && _files.Writable(folder)) PasteFile(folder);
        else if (k.CtrlPressed && k.ShiftPressed && k.Keycode == Key.N && _files.Writable(folder)) NameDialog(folder, null, "folder");
        else if (k.AltPressed && k.Keycode == Key.Up && explorer && _files.Parent(folder) is { } parent) Navigate(parent);
        else if (k.AltPressed && k.Keycode == Key.Left && explorer) Travel(_back, _forward);
        else if (k.AltPressed && k.Keycode == Key.Right && explorer) Travel(_forward, _back);
        else if (k.CtrlPressed && k.Keycode == Key.L && explorer) { _address.GrabFocus(); _address.SelectAll(); }
        else if (k.CtrlPressed && k.Keycode == Key.F && explorer) { _fileSearch.GrabFocus(); _fileSearch.SelectAll(); }
        else return false;
        GetViewport().SetInputAsHandled();
        return true;
    }
}
