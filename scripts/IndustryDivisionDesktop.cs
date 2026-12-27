using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class GameManager
{
    private const ulong DivisionInstallMs = 1400;
    private readonly Dictionary<string, ulong> _divisionInstalls = new();
    private StudioFiles _divisionDesktopFiles;
    private readonly Dictionary<EmpireKind, EmpireDivision> _desktopDivisions = new();

    private static readonly (EmpireKind Kind, string Icon)[] DivisionIcons =
    {
        (EmpireKind.Engine, "tools"), (EmpireKind.OS, "pc"), (EmpireKind.Hardware, "dev"),
        (EmpireKind.Fab, "project"), (EmpireKind.Cloud, "disk"), (EmpireKind.Store, "market"),
        (EmpireKind.Legal, "text"), (EmpireKind.Software, "library"), (EmpireKind.AdvancedPackaging, "tools"), (EmpireKind.ArchitectureLab, "tools"), (EmpireKind.Compiler, "tools")
    };

    private bool SyncDivisionDesktopApps(bool rebuild = false)
    {
        // Slots load fresh files. A language change rebuilds the shell on the same files.
        bool restoring = !ReferenceEquals(_divisionDesktopFiles, _files);
        if (restoring)
        {
            _divisionDesktopFiles = _files;
            _divisionInstalls.Clear();
            _desktopDivisions.Clear();
        }
        var owned = EmpireDesktopDivisions();
        ulong now = Time.GetTicksMsec();
        bool changed = false;
        foreach (var (target, started) in _divisionInstalls)
        {
            if (now - started < DivisionInstallMs) continue;
            _divisionInstalls.Remove(target);
            changed = true;
        }
        foreach (var (kind, icon) in DivisionIcons)
        {
            var unit = owned.Contains(kind) ? Empire.Find(kind) : null;
            var previous = _desktopDivisions.GetValueOrDefault(kind);
            if (!restoring && !rebuild && ReferenceEquals(unit, previous)) continue;
            string id = "division/" + kind;
            string target = "app:" + id;
            changed = true;
            // A sale and re-foundation of the same kind can both happen between HUD refreshes.
            if (unit == null || previous != null && !ReferenceEquals(unit, previous))
            {
                _desktopDivisions.Remove(kind);
                _deskApps.Remove(id);
                _divisionInstalls.Remove(target);
                _files.KnownExtensions.Remove(id);
                _files.Items.RemoveAll(e => e.Kind == "link" && e.Target == target);
                if (unit == null) continue;
            }
            _desktopDivisions[kind] = unit;
            _deskApps[id] = new DeskApp(id, EmpireName(kind), EmpireEnglishName(kind), icon, "division", () => ShowEmpireDivision(kind),
                () => HasIndustryCampaign && ReferenceEquals(unit, Empire.Find(kind)) && !_divisionInstalls.ContainsKey(target))
                { LocalizedTitle = () => EmpireName(kind) };

            // The install receipt survives a manual move, rename, or deletion of the shortcut.
            if (!_files.KnownExtensions.Add(id) || _files.Items.Any(e => e.Kind == "link" && e.Target == target)) continue;
            var link = _files.Create(StudioFiles.Desktop, "link", _files.AvailableName(StudioFiles.Desktop, EmpireChineseName(kind)), target);
            // A restored shortcut can already own an ID ahead of the legacy save's desktop stream.
            // Preserve that entry and give only the newly installed link an unused address.
            while (_files.Get(link.Id) != link)
                link.Id = IndustryReplay.Id("desktop-file").ToString("N");
            link.EnglishName = _deskApps[id].En;
            if (!restoring) _divisionInstalls.Add(target, now);
        }
        return changed;
    }

    private bool RenderDivisionInstallProgress(string id)
    {
        if (_divisionInstalls.Count == 0 || _files.Get(id)?.Target is not {} target || !_divisionInstalls.TryGetValue(target, out ulong start))
            return false;
        string name = FileName(id);
        var tile = MakeTile(id, name, Symbol(id), null, null, true);
        tile.Name = "Installing_" + id;
        tile.Icon = null;
        tile.MouseFilter = Control.MouseFilterEnum.Ignore;
        tile.FocusMode = Control.FocusModeEnum.None;
        var caption = tile.GetNode<Label>("FileCaption");
        caption.Text = T("正在安装", "Installing") + "\n" + name;
        double elapsed = Math.Min(Time.GetTicksMsec() - start, DivisionInstallMs);
        var bar = WorkspaceUi.Progress(elapsed / DivisionInstallMs);
        bar.Name = "InstallProgress";
        tile.AddChild(bar);
        bar.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopWide);
        bar.OffsetLeft = 9;
        bar.OffsetRight = -9;
        bar.OffsetTop = 29;
        bar.OffsetBottom = 36;
        _iconGrid.AddChild(tile);
        bar.CreateTween().TweenProperty(bar, "value", 100.0, (DivisionInstallMs - elapsed) / 1000.0);
        return true;
    }
}
