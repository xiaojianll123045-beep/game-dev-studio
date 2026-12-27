using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

// All addresses and file contents belong to the current career. IDs survive moves and renames.
internal sealed class StudioFiles
{
    internal const int MaxNameLength = 100;
    internal const string Desktop = "desktop", Documents = "documents", Computer = "pc", Projects = "projects", Trash = "trash";
    internal sealed class Entry
    {
        public string Id { get; set; }
        public string Parent { get; set; }
        public string Name { get; set; }
        public string EnglishName { get; set; }
        public string Kind { get; set; }
        public string Target { get; set; }
        public string Text { get; set; }
        public string RestoreTo { get; set; }
        public int Column { get; set; } = -1;
        public int Row { get; set; } = -1;
    }

    public List<Entry> Items { get; set; } = new();
    public Dictionary<string, float[]> WindowBounds { get; set; } = new();
    public HashSet<string> KnownExtensions { get; set; } = new();
    public string Sort { get; set; } = "date";
    public bool Descending { get; set; } = true;
    public bool Tiles { get; set; }
    public List<string> Archived { get; set; } = new();
    public bool LogsInitialized { get; set; }
    private bool _sessionLogged;
    public bool FullIndustryDesktop { get; set; }
    public bool OfficeOpen { get; set; }
    public bool OfficeVisible { get; set; }
    public bool CompactOffice { get; set; }
    public float[] OfficeBounds { get; set; }

    private sealed record Location(string Id, string Parent, string Zh, string En, string Kind, string FileName, string ZhText = null, string EnText = null);
    private static readonly Location[] Map =
    {
        new(Computer, null, "此电脑", "This PC", "pc", ""),
        new("disk", Computer, "本地磁盘 (C:)", "Local Disk (C:)", "disk", "C:"),
        new("users", "disk", "用户", "Users", "folder", "Users"),
        new("studio", "users", "工作室", "Studio", "folder", "Studio"),
        new(Desktop, "studio", "桌面", "Desktop", "folder", "Desktop"),
        new(Documents, "studio", "我的文档", "Documents", "folder", "Documents"),
        new(Projects, "studio", "已有项目", "Released projects", "library", "Projects"),
        new(Trash, "disk", "回收站", "Recycle Bin", "trash", "Recycle Bin"),
        new("os", "disk", "StudioOS", "StudioOS", "folder", "StudioOS"),
        new("logs", "os", "日志", "Logs", "folder", "Logs"),
        new("readme", "os", "Readme.txt", "Readme.txt", "read", "Readme.txt", "StudioOS 工作站手册\n\n个人文件存放在工作室用户目录。项目交付后，档案会自动出现在「已有项目」。", "StudioOS workstation handbook\n\nKeep personal files in the Studio user folder. Shipped products appear automatically under Released projects."),
        new("theme", "os", "desktop.theme", "desktop.theme", "read", "desktop.theme", "[桌面]\n主题 = 海松绿\n强调色 = 蜂蜜金", "[Desktop]\nTheme = Sea pine\nAccent = Honey gold"),
        new("core", "os", "System32", "System32", "locked", "System32"),
        new("admin", "users", "Administrator", "Administrator", "locked", "Administrator"),
        new("volume", "disk", "System Volume Information", "System Volume Information", "locked", "System Volume Information")
    };
    private static Location Fixed(string id) => Array.Find(Map, x => x.Id == id);
    internal Entry Get(string id) => Items.Find(x => x.Id == id);
    internal string Kind(string id) => Fixed(id)?.Kind ?? Get(id)?.Kind;
    internal string Parent(string id) => Fixed(id)?.Parent ?? Get(id)?.Parent;
    internal string Name(string id, bool zh) => Fixed(id) is { } place ? (zh ? place.Zh : Loc.Inline(place.En)) : (zh ? Get(id)?.Name : Loc.Inline(Get(id)?.EnglishName) ?? Get(id)?.Name);
    internal string Read(string id, bool zh)
    {
        if (Fixed(id) is { } place) return zh ? place.ZhText : Loc.Inline(place.EnText);
        var entry = Get(id);
        if (entry?.Kind == "log" && !Inside(id, Trash))
        {
            if (id == "mod-log") return Tail(DlcManager.ReadLog());
            if (id == "diagnostics-log") return Tail(ModConsole.DiagnosticLog());
        }
        return entry?.Text;
    }

    private static string Tail(string text) => text?.Length > 32768 ? text[^32768..] : text ?? "";

    internal void OpenSessionLogs(string bootMessage)
    {
        if (_sessionLogged) return;
        _sessionLogged = true;
        if (!LogsInitialized)
        {
            foreach (var (id, name) in new[] { ("boot", "boot.log"), ("mod-log", "mod.log"), ("diagnostics-log", "diagnostics.log") })
                Items.Add(new Entry { Id = id, Kind = "log", Name = AvailableName("logs", name), Parent = "logs" });
            LogsInitialized = true;
        }
        if (Get("boot") is { } boot && !Inside(boot.Id, Trash))
            boot.Text = Tail($"{boot.Text}[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {bootMessage}\n");
    }

    internal Entry WriteTestReport(string report)
    {
        var file = Items.Find(e => e.Parent == "logs" && e.Kind == "log" && e.Id.StartsWith("test-report:", StringComparison.Ordinal));
        if (file == null)
        {
            file = new Entry { Id = "test-report:" + IndustryReplay.Id("desktop-report").ToString("N"), Kind = "log", Parent = "logs", Name = AvailableName("logs", "test.log") };
            Items.Add(file);
        }
        file.Text = Tail(report);
        return file;
    }
    internal IEnumerable<string> Children(string id) => Map.Where(x => x.Parent == id).Select(x => x.Id).Concat(Items.Where(x => x.Parent == id).Select(x => x.Id));
    internal bool Inside(string id, string ancestor)
    {
        var seen = new HashSet<string>();
        while (id != null && seen.Add(id))
        {
            if (id == ancestor)
                return true;
            id = Parent(id);
        }

        return false;
    }

    internal bool Writable(string id) => (id == Desktop || id == Documents || id == "logs" || Get(id)?.Kind == "folder") && !Inside(id, Trash);
    internal string Path(string id)
    {
        if (id == Computer)
            return "PC";
        var parts = new Stack<string>();
        var seen = new HashSet<string>();
        while (id != null && id != Computer && seen.Add(id))
        {
            parts.Push(Fixed(id)?.FileName ?? Get(id)?.Name ?? "?");
            id = Parent(id);
        }

        return string.Join("\\", parts) + (parts.Count == 1 ? "\\" : "");
    }

    // Resolve one component at a time. Even a path continuing below a protected folder stops at that folder.
    internal string Resolve(string path, string from)
    {
        var parts = (path ?? "").Trim().Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        string at = from;
        for (int index = 0; index < parts.Length; index++)
        {
            if (Kind(at) == "locked")
                return at;
            string part = parts[index];
            if (index == 0 && part.Equals("C:", StringComparison.OrdinalIgnoreCase))
            {
                at = "disk";
                continue;
            }

            if (part == ".")
                continue;
            if (part == "..")
            {
                at = Parent(at) ?? Computer;
                continue;
            }

            bool pcRoot = index == 0 && part.Equals("PC", StringComparison.OrdinalIgnoreCase);
            if (pcRoot && parts.Length > 1 && parts[1].Equals("C:", StringComparison.OrdinalIgnoreCase))
            {
                at = Computer;
                continue;
            }

            var children = Children(at).ToArray();
            at = children.FirstOrDefault(id => string.Equals(Fixed(id)?.FileName ?? Get(id)?.Name, part, StringComparison.OrdinalIgnoreCase))
                ?? children.FirstOrDefault(id => MatchesName(id, part));
            if (at == null && pcRoot)
                at = Computer;
            if (at == null)
                return null;
        }

        return at;
    }

    internal static bool ValidName(string value) => !string.IsNullOrWhiteSpace(value) && value.EnumerateRunes().Take(MaxNameLength + 1).Count() <= MaxNameLength && value is not ("." or "..") && !value.Any(c => char.IsControl(c) || "\\/:*?\"<>|".Contains(c));
    private bool MatchesName(string id, string name) =>
        string.Equals(Name(id, true), name, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Name(id, false), name, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Fixed(id)?.En ?? Get(id)?.EnglishName, name, StringComparison.OrdinalIgnoreCase);
    private bool Taken(string parent, string name, string except = null) => Children(parent).Any(id => id != except && MatchesName(id, name));
    internal string AvailableName(string parent, string name)
    {
        if (!Taken(parent, name))
            return name;
        for (int n = 2;; n++)
        {
            int dot = name.LastIndexOf('.');
            string extension = dot > 0 && name[dot..].EnumerateRunes().Take(17).Count() <= 16 ? name[dot..] : "";
            string stem = name[..(name.Length - extension.Length)];
            string suffix = $" ({n})";
            int limit = MaxNameLength - suffix.Length - extension.EnumerateRunes().Count();
            var candidate = string.Concat(stem.EnumerateRunes().Take(limit)) + suffix + extension;
            if (!Taken(parent, candidate))
                return candidate;
        }
    }

    internal Entry Create(string parent, string kind, string name, string target = null)
    {
        if (!Writable(parent) || !ValidName(name) || Taken(parent, name) || kind is not ("folder" or "text" or "link"))
            return null;
        var item = new Entry
        {
            Id = IndustryReplay.Id("desktop-file").ToString("N"),
            Parent = parent,
            Kind = kind,
            Name = name,
            Target = target
        };
        Items.Add(item);
        return item;
    }

    internal bool Rename(string id, string name)
    {
        if (Get(id) is not { } e || Inside(id, Trash) || !ValidName(name) || Taken(e.Parent, name, id))
            return false;
        if (name == Name(id, Loc.CurrentLang == 0)) return true;
        e.Name = name;
        e.EnglishName = null;
        return true;
    }

    internal bool CanTransfer(string id, string dest, bool copy) => Get(id) != null && Writable(dest) && !Inside(dest, id) && !Inside(id, Trash)
        || copy && Kind(id) == "read" && Writable(dest);

    internal bool Transfer(string id, string dest, bool copy) => TransferItem(id, dest, copy, true) != null;

    internal Entry TransferItem(string id, string dest, bool copy, bool zh)
    {
        if (!CanTransfer(id, dest, copy)) return null;
        if (Kind(id) == "read" || copy && Kind(id) == "log")
        {
            var document = Create(dest, "text", AvailableName(dest, Name(id, zh)));
            document.Text = Read(id, zh);
            return document;
        }
        var source = Get(id);
        if (!copy)
        {
            if (source.Parent == dest) return source;
            if (Taken(dest, source.Name) || source.EnglishName != null && Taken(dest, source.EnglishName)) return null;
            source.Parent = dest;
            source.Column = source.Row = -1;
            return source;
        }
        string englishName = source.EnglishName == null ? null : AvailableName(dest, source.EnglishName);
        var clone = Create(dest, source.Kind, AvailableName(dest, source.Name), source.Target);
        clone.EnglishName = englishName;
        clone.Text = source.Text;
        foreach (var child in Children(id).ToArray())
            TransferItem(child, clone.Id, true, zh);
        return clone;
    }

    internal bool CanMoveTogether(string[] ids, string dest)
    {
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string id in ids)
        {
            var item = Get(id);
            if (item == null || !CanTransfer(id, dest, false)) return false;
            if (item.Parent == dest) continue;
            foreach (string name in new[] { item.Name, item.EnglishName }.Where(n => n != null).Distinct(StringComparer.OrdinalIgnoreCase))
                if (Taken(dest, name) || !reserved.Add(name)) return false;
        }
        return true;
    }

    internal bool Recycle(string id)
    {
        if (Get(id) is not { } item || Inside(id, Trash))
            return false;
        if (item.Kind == "log") item.Text = Read(id, true);
        item.RestoreTo = item.Parent;
        item.Parent = Trash;
        return true;
    }

    internal void RestoreTogether(IEnumerable<string> ids)
    {
        var selection = ids.Where(id => Get(id)?.Parent == Trash).ToArray();
        var pending = selection.ToHashSet();
        foreach (string id in selection)
            RestoreSelected(id);

        void RestoreSelected(string id)
        {
            if (!pending.Remove(id)) return;
            for (string ancestor = Get(id).RestoreTo; ancestor != null && ancestor != Trash; ancestor = Parent(ancestor))
            {
                if (!pending.Contains(ancestor)) continue;
                RestoreSelected(ancestor);
                break;
            }
            Restore(id);
        }
    }

    internal void Restore(string id)
    {
        if (Get(id) is not { } item || item.Parent != Trash)
            return;
        string dest = Writable(item.RestoreTo) ? item.RestoreTo : Desktop;
        item.Name = AvailableName(dest, item.Name);
        if (item.EnglishName != null)
            item.EnglishName = AvailableName(dest, item.EnglishName);
        item.Parent = dest;
        item.RestoreTo = null;
    }

    internal void Purge(string id)
    {
        if (Get(id)?.Parent != Trash)
            return;
        var removed = Items.Where(e => Inside(e.Id, id)).ToHashSet();
        Items.RemoveAll(removed.Contains);
    }

    internal static StudioFiles Load(JsonElement root)
    {
        if (!root.TryGetProperty("studioDesktop", out var json))
            return null;
        try
        {
            var files = json.Deserialize<StudioFiles>();
            if (files?.Items == null || files.Items.Any(e => e?.Id == null || Fixed(e.Id) != null || !ValidName(e.Name) || e.Kind is not ("text" or "folder" or "link" or "log")) || files.Items.Select(e => e.Id).Distinct().Count() != files.Items.Count)
                return null;
            var unreachable = files.Items.Where(e => !files.Inside(e.Id, Desktop) && !files.Inside(e.Id, Documents) && !files.Inside(e.Id, "logs") && !files.Inside(e.Id, Trash)).ToHashSet();
            files.Items.RemoveAll(unreachable.Contains);
            if (files.OfficeBounds is not { Length: 4 } bounds || !bounds.All(float.IsFinite))
                files.OfficeBounds = null;
            files.KnownExtensions ??= new();
            files.WindowBounds ??= new();
            files.Archived ??= new();
            return files;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
