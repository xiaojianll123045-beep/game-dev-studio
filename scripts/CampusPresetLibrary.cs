using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

public partial class GameManager
{
    private sealed record PresetDestination(string Region, string Division, CampusFloor Floor, bool NewBuild, Vector2? DropPoint = null, int ConstructionSite = 0);
    private sealed record PresetQuote(double CapitalCost, double MonthlyRent, Rect2? DropArea, string Reason = null);
    private sealed record PresetChoice(string Key, CampusBlueprint Package, bool BuiltIn = false)
    {
        public string Name => BuiltIn ? Loc.Tr("campus_presets.title." + Package.Id) : PresetName(Package.Preset);
    }

    // Chapter 8 implements these using the same command as manual construction. Inspection is read-only.
    partial void InspectCampusPreset(CampusBlueprint package, PresetDestination target, CampusPresetStage[] stages, ref PresetQuote quote);
    partial void OrderCampusPreset(CampusBlueprint package, PresetDestination target, CampusPresetStage[] stages, ref bool applied, ref int focusFloor, ref string reason);
    partial void AddCampusPresetDestination(Container row, ref PresetDestination target);
    partial void AddCampusPresetExports(Container row);
    partial void CaptureCampusPreset(CampusFloor floor, string scope, int selectedRoom, ref CampusPresetConfiguration configuration);

    private bool _browseCampusPresets;
    private string _campusPresetSelection;
    private CampusPresetLocation? _campusPresetLocation;
    private CampusPresetScale? _campusPresetScale;
    private CampusPresetUse? _campusPresetUse;
    private int? _campusPresetDecade;

    private const long MaxBlueprintBytes = 2_000_000;
    private readonly Dictionary<string, (long Bytes, DateTime Written, CampusBlueprint Package)> _campusPresetPackages = new(StringComparer.Ordinal);

    private static CampusBlueprint ReadBlueprintPackage(string path)
    {
        using var stream = System.IO.File.OpenRead(path);
        if (stream.Length > MaxBlueprintBytes) return null;
        return JsonSerializer.Deserialize<CampusBlueprint>(stream);
    }

    private IEnumerable<PresetChoice> CampusPresetChoices()
    {
        foreach (var entry in CampusPresetData.All)
            yield return new("catalog/" + entry.Id, new(CampusPresetData.Schema, entry.Scope, null, null) {
                Id = entry.Id, Preset = entry.Configuration
            }, BuiltIn: true);
        var paths = BlueprintFiles().Distinct(StringComparer.Ordinal).ToArray();
        var present = paths.ToHashSet(StringComparer.Ordinal);
        foreach (string path in _campusPresetPackages.Keys.Where(path => !present.Contains(path)).ToArray())
            _campusPresetPackages.Remove(path);
        foreach (string path in paths) {
            CampusBlueprint package = null;
            try {
                var info = new FileInfo(path);
                if (!_campusPresetPackages.TryGetValue(path, out var stamp) || stamp.Bytes != info.Length || stamp.Written != info.LastWriteTimeUtc) {
                    var read = ReadBlueprintPackage(path);
                    package = ValidPresetPackage(read) ? read : null;
                    _campusPresetPackages[path] = (info.Length, info.LastWriteTimeUtc, package);
                } else package = stamp.Package;
            } catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) {
                _campusPresetPackages.Remove(path);
            }
            if (package != null) yield return new(path, package);
        }
    }

    private static bool ValidPresetPackage(CampusBlueprint package) => package?.Version == CampusPresetData.Schema &&
        package.Preset?.Valid(package.Scope) == true;

    private CampusBlueprint ExportCampusPreset(CampusFloor floor, string scope)
    {
        CampusPresetConfiguration configuration = null;
        CaptureCampusPreset(floor, scope, _blueprintRoom, ref configuration);
        if (configuration == null) return null;
        if (!configuration.Valid(scope)) throw new JsonException("Campus preset capture produced an invalid configuration.");
        return new(CampusPresetData.Schema, scope, null, null) {
            Id = Guid.NewGuid().ToString("N"), Author = Founder.CompanyName, Preset = configuration
        };
    }

    private string CampusPresetPermission(CampusBlueprint package, PresetDestination target)
    {
        if (target.Division == CampusEstate.Vacant || (target.Floor != null &&
            (!Estate.Floors.Contains(target.Floor) || target.Floor.Region != target.Region || target.Floor.Division != target.Division)))
            return CText("blocked");
        var configuration = package.Preset;
        if (target.NewBuild && (package.Scope == "SINGLE_ROOM" ||
            package.Scope == "SINGLE_FLOOR" && configuration.Tenure != CampusPresetTenure.LeaseFitout))
            return Loc.Tr("campus_presets.reason.existing_floor");
        var technologies = configuration.Devices.SelectMany(d => new[] { d.RequiredTechnology, CampusFacilityAccess.RequiredTechnology(d.CatalogId) })
            .Concat(configuration.Buildings.SelectMany(b => b.Systems).Where(s => !s.ReserveOnly).Select(s => s.RequiredTechnology));
        var missing = technologies.Where(id => !string.IsNullOrEmpty(id) && !WorldTechnology.IsAvailable(id))
            .Distinct(StringComparer.Ordinal).Select(id => WorldTechCatalog.BuiltIn.Find(id)?.LocKey is { } key ? Loc.Tr(key) : id).ToArray();
        return missing.Length == 0 ? null : Loc.TrF("campus_presets.reason.required_technology", string.Join(" · ", missing));
    }

    private PresetQuote QuoteCampusPreset(CampusBlueprint package, PresetDestination target, CampusPresetStage[] stages)
    {
        PresetQuote quote = null;
        InspectCampusPreset(package, target, stages, ref quote);
        if (quote == null) return new(0, 0, null, Loc.Tr("campus_presets.reason.quote"));
        if (!double.IsFinite(quote.CapitalCost) || quote.CapitalCost < 0 || !double.IsFinite(quote.MonthlyRent) || quote.MonthlyRent < 0)
            return new(0, 0, null, Loc.Tr("campus_presets.reason.quote"));
        return quote;
    }

    private string PresetOrderReason(CampusBlueprint package, PresetDestination target, PresetQuote quote) =>
        CampusPresetPermission(package, target) ?? quote.Reason ?? (GovernanceCash < quote.CapitalCost ?
            Loc.Tr("campus_presets.reason.cash") : null);

    private bool SubmitCampusPreset(CampusBlueprint package, PresetDestination target)
    {
        if (!ValidPresetPackage(package) || !_campusInspect || _campusGallery || target.Region != _campusRegion ||
            (target.NewBuild ? _campusPage != CampusShelf.Property || target.Division != _campusOwner :
                _campusPage != CampusShelf.Blueprints || target.Floor != SelectedFloor)) {
            Feedback(false, CText("blocked"));
            return false;
        }
        var stages = package.Preset.Stages(package.Scope).ToArray();
        var quote = QuoteCampusPreset(package, target, stages);
        string reason = PresetOrderReason(package, target, quote);
        if (reason != null) { Feedback(false, reason); return false; }
        int focus = 0;
        bool applied = false;
        OrderCampusPreset(package, target, stages, ref applied, ref focus, ref reason);
        if (applied && focus > 0 && Estate.Floors.Any(f => f.Id == focus && f.Region == target.Region)) _campusFloor = focus;
        Feedback(applied, reason);
        return applied;
    }

    private static string PresetDecadeName(int year) => Loc.TrF("campus_presets.decade", year);
    private static string PresetName(CampusPresetConfiguration preset) =>
        Loc.IsChineseVariant && !string.IsNullOrWhiteSpace(preset.NameZh) ? preset.NameZh : preset.NameEn;
    private static string PresetTagName(Enum tag) => tag switch {
        CampusPresetLocation.Rural => Loc.Tr("campus_presets.location.rural"),
        CampusPresetLocation.Town => Loc.Tr("campus_presets.location.town"),
        CampusPresetLocation.Suburb => Loc.Tr("campus_presets.location.suburb"),
        CampusPresetLocation.Downtown => Loc.Tr("campus_presets.location.downtown"),
        CampusPresetLocation.TechnologyPark => Loc.Tr("campus_presets.location.technology_park"),
        CampusPresetScale.Garage => Loc.Tr("campus_presets.scale.garage"),
        CampusPresetScale.SmallBuilding => Loc.Tr("campus_presets.scale.small_building"),
        CampusPresetScale.OfficeTower => Loc.Tr("campus_presets.scale.office_tower"),
        CampusPresetScale.Campus => Loc.Tr("campus_presets.scale.campus"),
        CampusPresetUse.Office => Loc.Tr("campus_presets.use.office"),
        CampusPresetUse.Research => Loc.Tr("campus_presets.use.research"),
        CampusPresetUse.Hardware => Loc.Tr("campus_presets.use.hardware"),
        CampusPresetUse.Mixed => Loc.Tr("campus_presets.use.mixed"),
        CampusPresetStage.Foundation => Loc.Tr("campus_presets.stage.foundation"),
        CampusPresetStage.Structure => Loc.Tr("campus_presets.stage.structure"),
        CampusPresetStage.Fitout => Loc.Tr("campus_presets.stage.fitout"),
        _ => tag.ToString()
    };

    private void AddCampusPresetBrowser(Container body, CampusFloor floor, bool newBuild, Action<Container,string,Action,bool> button)
    {
        var toolbar = WorkspaceUi.Actions();
        body.AddChild(toolbar);
        button(toolbar, Loc.Tr("campus_presets.library"), () => {
            _browseCampusPresets = !_browseCampusPresets;
            DrawCampusTools();
        }, true);
        if (!_browseCampusPresets) return;
        AddCampusPresetExports(body);

        var filters = WorkspaceUi.Actions();
        body.AddChild(filters);
        void Filter<T>(string label, T[] values, T? selected, Func<T, string> name, Action<T?> change) where T : struct
        {
            var picker = new OptionButton { TooltipText = label };
            Theme.StyleOptionButton(picker);
            picker.AddItem(label);
            foreach (var value in values) picker.AddItem(name(value));
            picker.Select(selected.HasValue ? Array.IndexOf(values, selected.Value) + 1 : 0);
            picker.ItemSelected += index => { change(index == 0 ? null : values[(int)index - 1]); DrawCampusTools(); };
            filters.AddChild(picker);
        }
        Filter(Loc.Tr("campus_presets.filter.location"), Enum.GetValues<CampusPresetLocation>(), _campusPresetLocation, tag => PresetTagName(tag), v => _campusPresetLocation = v);
        Filter(Loc.Tr("campus_presets.filter.decade"), Enumerable.Range(196, 8).Select(i => i * 10).ToArray(), _campusPresetDecade,
            PresetDecadeName, v => _campusPresetDecade = v);
        Filter(Loc.Tr("campus_presets.filter.scale"), Enum.GetValues<CampusPresetScale>(), _campusPresetScale, tag => PresetTagName(tag), v => _campusPresetScale = v);
        Filter(Loc.Tr("campus_presets.filter.use"), Enum.GetValues<CampusPresetUse>(), _campusPresetUse, tag => PresetTagName(tag), v => _campusPresetUse = v);

        PresetChoice[] choices;
        try {
            choices = CampusPresetChoices().Where(choice => {
                var tags = choice.Package.Preset.Tags;
                return (!_campusPresetLocation.HasValue || tags.Location == _campusPresetLocation) &&
                    (!_campusPresetDecade.HasValue || tags.StyleDecade == _campusPresetDecade) &&
                    (!_campusPresetScale.HasValue || tags.Scale == _campusPresetScale) &&
                    (!_campusPresetUse.HasValue || tags.Use == _campusPresetUse) &&
                    (!newBuild || choice.Package.Scope == "WHOLE_BUILDING" || choice.Package.Preset.Tenure == CampusPresetTenure.LeaseFitout);
            }).ToArray();
        } catch (Exception error) when (error is IOException or UnauthorizedAccessException) {
            body.AddChild(WorkspaceUi.Text(Loc.Tr("campus_presets.reason.read_failed")));
            return;
        }
        if (choices.Length == 0) {
            body.AddChild(WorkspaceUi.Text(Loc.Tr("campus_presets.empty")));
            return;
        }
        var list = new OptionButton { FitToLongestItem = false, CustomMinimumSize = new(230, 0) };
        Theme.StyleOptionButton(list);
        foreach (var choice in choices) list.AddItem(choice.Name);
        int index = Math.Max(0, Array.FindIndex(choices, choice => choice.Key == _campusPresetSelection));
        list.Select(index);
        list.ItemSelected += selected => { _campusPresetSelection = choices[(int)selected].Key; DrawCampusTools(); };
        toolbar.AddChild(list);
        var chosen = choices[index];
        var draft = EditPresetBeforeOrder(body, chosen);
        AddCampusPresetOrder(body, draft, new(_campusRegion, newBuild ? _campusOwner : floor.Division, floor, newBuild), button, chosen.Name);
    }

    private void AddCampusPresetOrder(Container container, CampusBlueprint package, PresetDestination target, Action<Container,string,Action,bool> button, string displayName = null)
    {
        var preset = package.Preset;
        var stages = preset.Stages(package.Scope).ToArray();
        int buildings = preset.Buildings.Length;
        int levels = preset.Buildings.Sum(b => b.Floors.Length);
        string levelLabel = Loc.TrF("campus_presets.size_summary", buildings, levels);
        if (preset.Tenure == CampusPresetTenure.LeaseFitout)
            levelLabel = Loc.TrF("campus_presets.lease_summary", preset.LeaseLevel, preset.LeaseHostStoreys);
        string detail = string.Join(" · ", PresetTagName(preset.Tags.Location), PresetDecadeName(preset.Tags.StyleDecade), PresetTagName(preset.Tags.Scale),
            PresetTagName(preset.Tags.Use), levelLabel) + "\n" + string.Join(" → ", stages.Select(stage => PresetTagName(stage)));
        container.AddChild(WorkspaceUi.Text(detail));
        var actions = WorkspaceUi.Actions();
        container.AddChild(actions);
        if (package.Scope == "WHOLE_BUILDING") AddCampusPresetDestination(actions, ref target);
        target = AddPresetPlacementMap(container, target);
        var quote = QuoteCampusPreset(package, target, stages);
        var reason = PresetOrderReason(package, target, quote);
        if (quote.Reason == null && quote.MonthlyRent > 0)
            actions.AddChild(WorkspaceUi.Text(Loc.TrF("campus_presets.monthly_rent", quote.MonthlyRent)));
        string label = preset.Tenure == CampusPresetTenure.LeaseFitout ? Loc.Tr("campus_presets.action.lease_fitout") : target.NewBuild ? Loc.Tr("campus_presets.action.build") : CText("loadbp");
        button(actions, label + (quote.Reason == null ? $" · ¥{quote.CapitalCost:N0}" : ""), () => SubmitCampusPreset(package, target), reason == null);
        if (reason != null) container.AddChild(WorkspaceUi.Text(reason, 14, WorkspaceUi.Muted));
    }
}
