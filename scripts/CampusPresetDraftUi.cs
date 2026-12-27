using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private string _presetDraftKey, _presetDraftBuilding, _presetDraftRoom;
    private CampusBlueprint _presetDraft;
    private (string Region, int Parcel, Vector2 Point)? _presetMapPoint;

    private PresetDestination AddPresetPlacementMap(Container body, PresetDestination target)
    {
        var site = Estate.Sites(target.Region).FirstOrDefault(s => s.Id == target.ConstructionSite);
        var lots = LegacyConstructionLots(target.Region).Concat(Estate.Sites(target.Region).Select(s => s.Boundary)).ToArray();
        Vector2? selected = _presetMapPoint is { } place && place.Region == target.Region && place.Parcel == target.ConstructionSite
            ? place.Point : null;
        var center = selected ?? (site != null ? new Vector2((float)site.Boundary.Average(p => p.X), (float)site.Boundary.Average(p => p.Z)) :
            new Vector2((float)lots.SelectMany(l => l).Select(p => p.X).DefaultIfEmpty(0).Max() + 16, 12));
        string region = target.Region;
        int parcel = target.ConstructionSite;
        var map = new CampusConstructionMap { Name = "PresetPlacementMap", CustomMinimumSize = new(350, 190), ClipContents = true,
            MouseFilter = Control.MouseFilterEnum.Stop, Center = new(center.X, center.Y), ScaleM = 5, Title = site, Lots = lots,
            Cursor = selected is { } at ? new CampusPoint(at.X, at.Y) : null };
        map.Pick = point => { _presetMapPoint = (region, parcel, new((float)point.X, (float)point.Z)); DrawCampusTools(); };
        body.AddChild(WorkspaceUi.Text(Loc.Tr("campus_presets.pick_placement")));
        body.AddChild(map);
        return target with { DropPoint = selected };
    }

    private CampusBlueprint EditPresetBeforeOrder(Container body, PresetChoice choice)
    {
        if (_presetDraftKey != choice.Key || _presetDraft?.Id != choice.Package.Id)
        {
            _presetDraftKey = choice.Key;
            _presetDraft = choice.Package;
            _presetDraftBuilding = _presetDraftRoom = null;
            _presetMapPoint = null;
        }
        var config = _presetDraft.Preset;
        var row = WorkspaceUi.Actions();
        body.AddChild(row);
        if (_presetDraft.Scope == "WHOLE_BUILDING")
        {
            var building = config.Buildings.FirstOrDefault(b => b.Id == _presetDraftBuilding) ?? config.Buildings[0];
            PickDraft(row, config.Buildings.Select(b => b.Id).ToArray(),
                config.Buildings.Select((b, i) => "#" + (i + 1)).ToArray(),
                building.Id, key => { _presetDraftBuilding = key; _presetDraftRoom = null; DrawCampusTools(); });
            int count = building.Floors.Count(f => f.Level > 0);
            var levels = new SpinBox { MinValue = 1, MaxValue = 256 - building.Floors.Length + count, Value = count,
                Prefix = CText("floor") + " ", Suffix = "", Step = 1, CustomMinimumSize = new(125, 0) };
            row.AddChild(levels);
            row.AddChild(WorkspaceUi.ActionButton(Loc.Tr("ui.confirm"), () => Change(() => CampusPresetDraft.ChangeStoreys(config, building.Id, (int)levels.Value))));
            if (config.Buildings.Length > 1)
                row.AddChild(WorkspaceUi.ActionButton(Loc.Tr("campus_presets.remove_building"), () => Change(() => CampusPresetDraft.RemoveBuilding(config, building.Id)), caution: true));
            AddRoomPurpose(building);
        }
        else AddRoomPurpose(config.Buildings[0]);

        if (!ReferenceEquals(_presetDraft, choice.Package))
            row.AddChild(WorkspaceUi.ActionButton(Loc.Tr("campus_build.action.reload"), () => { _presetDraft = choice.Package; DrawCampusTools(); }));
        if (!choice.BuiltIn && IsLocalPreset(choice.Key)) AddLocalPresetActions(body, choice, _presetDraft);
        return _presetDraft;

        void Change(Func<CampusPresetConfiguration> edit)
        {
            try {
                var candidate = _presetDraft with { Preset = edit() };
                if (!ValidPresetPackage(candidate)) throw new CampusPlanError("blueprint");
                _presetDraft = candidate;
                DrawCampusTools();
            } catch (CampusPlanError error) { Feedback(false, PresetConstructionError(error)); }
        }
        void AddRoomPurpose(CampusPresetBuilding building)
        {
            var rooms = building.Floors.SelectMany(f => f.Zones.Select((z, i) => (Floor: f, Zone: z, Number: i + 1))).ToArray();
            if (rooms.Length == 0) return;
            var selectedRoom = rooms.FirstOrDefault(r => r.Zone.Id == _presetDraftRoom).Zone ?? rooms[0].Zone;
            var kinds = BuildRules.Rooms.Keys.ToArray();
            PickDraft(row, rooms.Select(r => r.Zone.Id).ToArray(), rooms.Select(r =>
                $"{r.Floor.Level} · #{r.Number} · {PresetRoomCaption(r.Zone.Use)}").ToArray(), selectedRoom.Id,
                key => { _presetDraftRoom = key; DrawCampusTools(); });
            PickDraft(row, kinds, kinds.Select(PresetRoomCaption).ToArray(), selectedRoom.Use,
                key => Change(() => CampusPresetDraft.ChangeUse(config, selectedRoom.Id, key)));
        }
    }

    private static string PresetRoomCaption(string kind) => Loc.Tr("campus_build.room." + (BuildRules.Rooms.ContainsKey(kind) ? kind : kind switch {
        "office" => "open_studio", "circulation" => "corridor", "mechanical" => "plant", "collaboration" => "small_meeting",
        "research_lab" => "scope_lab", "machine_room" => "server", "acoustic_lab" => "recording", "workshop" => "prototype", _ => "archive"
    }));

    private static void PickDraft(Container row, string[] keys, string[] labels, string selected, Action<string> change)
    {
        var menu = new OptionButton { FitToLongestItem = false, CustomMinimumSize = new(125, 0) };
        Theme.StyleOptionButton(menu);
        foreach (var label in labels) menu.AddItem(label);
        menu.Select(Array.IndexOf(keys, selected));
        row.AddChild(menu);
        menu.ItemSelected += i => change(keys[(int)i]);
    }

    private static bool IsLocalPreset(string path) => Directory.Exists(ProjectSettings.GlobalizePath(CampusLibrary)) &&
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(ProjectSettings.GlobalizePath(CampusLibrary)).TrimEnd(Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase) && Path.GetExtension(path) == ".campus_bp";

    private void AddLocalPresetActions(Container body, PresetChoice choice, CampusBlueprint draft)
    {
        var row = WorkspaceUi.Actions();
        body.AddChild(row);
        var name = new LineEdit { Text = PresetName(draft.Preset), MaxLength = 120, CustomMinimumSize = new(160, 0) };
        row.AddChild(name);
        row.AddChild(WorkspaceUi.ActionButton(Loc.Tr("campus_presets.rename"), () => Execute(() => Write(choice.Package, name.Text.Trim()))));
        row.AddChild(WorkspaceUi.ActionButton(Loc.Tr("campus_presets.overwrite"), () => Confirm("campus_presets.overwrite", () => Write(draft, name.Text.Trim()))));
        row.AddChild(WorkspaceUi.ActionButton(Loc.Tr("campus.remove"), () => Confirm("campus.remove", () => {
            System.IO.File.Move(choice.Key, choice.Key + ".removed-" + Guid.NewGuid().ToString("N"));
            _campusPresetSelection = null;
        }), caution: true));

        void Confirm(string title, Action action)
        {
            var dialog = new ConfirmationDialog { OkButtonText = Loc.Tr("ui.confirm"), CancelButtonText = Loc.Tr("ui.cancel"), Title = Loc.Tr(title), DialogText = choice.Name };
            AddChild(dialog);
            dialog.Confirmed += () => { dialog.QueueFree(); Execute(action); };
            dialog.Canceled += dialog.QueueFree;
            dialog.PopupCentered();
        }
        void Execute(Action operation)
        {
            try {
                if (!IsLocalPreset(choice.Key) || ReadBlueprintPackage(choice.Key)?.Id != choice.Package.Id)
                    throw new IOException("Blueprint changed.");
                operation();
                _campusPresetPackages.Remove(choice.Key);
                _presetDraftKey = null;
                Feedback(true);
            } catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) {
                Feedback(false, Loc.Tr("campus_presets.reason.read_failed"));
            }
        }
        void Write(CampusBlueprint content, string title)
        {
            if (title.Length == 0) throw new JsonException("Blueprint name is empty.");
            var edited = content with { Preset = content.Preset with { NameEn = title, NameZh = title } };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(edited);
            if (!ValidPresetPackage(edited) || bytes.Length > MaxBlueprintBytes) throw new JsonException("Invalid blueprint.");
            string draftPath = choice.Key + ".pending-" + Guid.NewGuid().ToString("N");
            System.IO.File.WriteAllBytes(draftPath, bytes);
            System.IO.File.Move(draftPath, choice.Key, overwrite: true);
        }
    }
}
